using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Tappo {
    internal sealed class AppEvaluationException : InvalidOperationException {
        public readonly string Category;
        public AppEvaluationException(string category,string message=null)
            : base(message??"应用调用失败，结果可能不确定") {Category=category;}
    }
    internal interface IAppClient : IDisposable {
        bool Connected { get; }
        Task<string> CheckVersion();
        Task<Snapshot> Snapshot(); Task<ServerState> Server(); Task<Snapshot> Boost(int delta,Snapshot before);
        Task<Snapshot> Claim(Journal journal); Task Quit();
        Task<Snapshot> Recover(Journal journal);
        bool SupportsClaimPair {get;}
        Task<PairResult> ClaimPair(Journal journal,string command);
        Task<int> RetryQuery();
    }
    internal sealed class AppProfile { public string version, commonPath, quitPath, clickPath, environment; public Dictionary<string,string> exports; }
    internal sealed class DiscoveryResult { public AppProfile profile; public string error,failureKind; }
    internal sealed class Target { public string type,url,webSocketDebuggerUrl; }
    internal sealed class QueryReply { public ServerState state; public string errorType; public int httpStatus,code,retryAfterMs,requiredRetryAfterMs; }
    internal sealed class AppQueryException : Exception {
        public readonly string ErrorType; public readonly int HttpStatus,Code,RetryAfterMs,RequiredRetryAfterMs;
        public AppQueryException(QueryReply reply):base(Connection.QueryFailed) {ErrorType=reply.errorType;HttpStatus=reply.httpStatus;Code=reply.code;RetryAfterMs=reply.retryAfterMs;RequiredRetryAfterMs=reply.requiredRetryAfterMs;}
    }
    internal sealed partial class AppClient : IAppClient {
        internal int DiagnosticPort;
        internal string DiagnosticConnectionAt; internal DiagnosticPeer[] DiagnosticPeers;
        readonly ClientWebSocket socket;
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        readonly Dictionary<int,TaskCompletionSource<Dictionary<string,object>>> pending=new Dictionary<int,TaskCompletionSource<Dictionary<string,object>>>();
        readonly SemaphoreSlim sends=new SemaphoreSlim(1,1);
        readonly string cooldownOwner=Guid.NewGuid().ToString("N");
        Uri debugAddress;
        sealed class NativeCooldownScript {
            public readonly string Path, Hash, Entry, ScopeResource;
            public NativeCooldownScript(string path,string hash,string entry,string scopeResource) {
                Path=path;Hash=hash;Entry=entry;ScopeResource=scopeResource;
            }
        }
        static readonly Dictionary<string,NativeCooldownScript[]> NativeCooldownScripts=new Dictionary<string,NativeCooldownScript[]> {
            {"1.0.5",new[] {
                new NativeCooldownScript("/assets/index-BGIVWra7.js","CD6CB8311DBA684923C3DDD3D0DD5365F97CE1293670C6F94E4F370A0E3351DE",
                    "function oo(){","bridge.cooldown-scope-105.js")
            }},
            {"1.0.6",new[] {
                new NativeCooldownScript("/assets/index-BIjyJvO4.js","292EBEAF2F64492B6B5FF442FA12063210B3D3CD31055914236FBA41586AC212",
                    "function lo(){","bridge.cooldown-scope-106.js"),
                new NativeCooldownScript("/assets/index-Cacuf2dR.js","AB45775174B103E19B5B8677FD15789BBC3D3CA2C5411EA586DDA64A800831EA",
                    "function lo(){","bridge.cooldown-scope-106.js")
            }},
            {"1.0.7",new[] {
                new NativeCooldownScript("/assets/index-D6nMp6kH.js","70E865F3C5B21908851604DB153AEC17AD66E34807BB1982564B6F125F1C98C0",
                    "function Jn(){","bridge.cooldown-scope-107.js"),
                new NativeCooldownScript("/assets/index-B5s3Sf1C.js","A9C9FED00D2644A10AAFAA6FDC1B3D4B3B26A94A6B4A682736DB7349A1A0104A",
                    "function Jn(){","bridge.cooldown-scope-107.js")
            }}
        };
        readonly NativeCooldownScript[] cooldownScripts;
        volatile TaskCompletionSource<Tuple<NativeCooldownScript,string>> cooldownScript;
        int sequence; bool disposed; volatile bool disconnected;
        public bool Connected { get {return !disposed&&!disconnected&&socket.State==WebSocketState.Open;} }
        readonly Capabilities capabilities;
        public AppProfile Profile { get {return capabilities.Profile;} }
        static readonly string[] KnownErrors={"未确认领取结果，不自动重试","领取期间出现其他计数或槽位变化，已暂停且不会自动重发","补数期间账号变化，结果未确认，不自动重发"};
        AppClient(ClientWebSocket socket):this(socket,null) {}
        AppClient(ClientWebSocket socket,NativeCooldownScript[] cooldownScripts) {
            this.socket=socket;this.cooldownScripts=cooldownScripts;capabilities=new Capabilities(Evaluate,()=>RuntimeStore.Now);
        }
        public static async Task<string> LocalGet(string suffix,int timeout,int port=19222) {
            using(var handler=new HttpClientHandler {UseProxy=false,AllowAutoRedirect=false})
            using(var http=new HttpClient(handler) {Timeout=TimeSpan.FromMilliseconds(timeout)})
                return await http.GetStringAsync("http://127.0.0.1:"+port+suffix).ConfigureAwait(false);
        }
        internal static async Task<T> WaitForMain<T>(Func<Task<T>> inspect,Func<int,Task> delay,Func<long> now,int timeoutMs) where T:class {
            var deadline=now()+timeoutMs;
            while(true) {
                var result=await inspect().ConfigureAwait(false);
                if(result!=null) return result;
                if(now()>=deadline) throw new MainWindowNotReadyException();
                await delay(400).ConfigureAwait(false);
            }
        }
        public static async Task<AppClient> Connect(int mainWaitMs=25000,string appPath=null) {
            if(appPath!=null&&!Platform.CheckRunningApp(appPath))throw new ConnectionFailureException("debug-unavailable","所选桌宠尚未运行。");
            var port=appPath==null?19222:Instances.PortFor(appPath);
            var selected=await WaitForMain(()=> {
                if(appPath==null)Platform.CheckListeners(port);
                else if(Instances.PortFor(appPath)!=port)throw new InvalidOperationException("桌宠调试端口已变化，请重新连接。");
                return FindMain(port);
            },Task.Delay,()=>RuntimeStore.Now,mainWaitMs).ConfigureAwait(false);
            try {
                if(appPath!=null&&!Platform.CheckRunningApp(appPath))throw new ConnectionFailureException("debug-unavailable","所选桌宠已退出。");
                if(appPath!=null&&Instances.PortFor(appPath)!=port)throw new InvalidOperationException("桌宠调试端口已变化。");
                await selected.capabilities.Ensure().ConfigureAwait(false);
                selected.DiagnosticConnectionAt=DateTimeOffset.UtcNow.ToString("o");
                selected.DiagnosticPeers=Instances.DiagnosticPeers(port);
                return selected;
            } catch {selected.Dispose();throw;}
        }
        internal static bool IsPetEndpoint(int port) {
            // Called only after native TCP ownership verification. Inspect the
            // actual main window through CDP; no account or game operations.
            var version=Json.Decode<Dictionary<string,object>>(LocalGet("/json/version",1000,port).GetAwaiter().GetResult());
            if(version==null||!version.ContainsKey("Browser")||!version.ContainsKey("Protocol-Version"))return false;
            using(var main=FindMain(port).GetAwaiter().GetResult())return main!=null;
        }
        static async Task<AppClient> FindMain(int port) {
            var targets=Json.Decode<Target[]>(await LocalGet("/json/list",5000,port).ConfigureAwait(false));
            AppClient selected=null;
            try {
                foreach(var target in targets.Where(t=>t.type=="page")) {
                    Uri page,address;
                    if(!Uri.TryCreate(target.url,UriKind.Absolute,out page)||page.Host!="tauri.localhost") continue;
                    if(!Uri.TryCreate(target.webSocketDebuggerUrl,UriKind.Absolute,out address)||address.Scheme!="ws"||
                        !new[]{"127.0.0.1","localhost","[::1]","::1"}.Contains(address.Host)||address.Port!=port)
                        throw new InvalidOperationException("调试地址超出本机范围");
                    var ws=new ClientWebSocket(); ws.Options.Proxy=null;
                    using(var timeout=new CancellationTokenSource(5000)) {
                        try { await ws.ConnectAsync(address,timeout.Token).ConfigureAwait(false); }
                        catch { ws.Dispose(); throw new InvalidOperationException("连接超时或失败"); }
                    }
                    var client=new AppClient(ws) {DiagnosticPort=port,debugAddress=address};
                    client.StartReceive();
                    try {
                        var label=await client.Evaluate("window.__TAURI_INTERNALS__?.metadata?.currentWindow?.label").ConfigureAwait(false) as string;
                        if(label!="main") { client.Dispose(); continue; }
                        if(selected!=null) { client.Dispose(); throw new InvalidOperationException("主窗口不唯一"); }
                        selected=client;
                    } catch { client.Dispose(); throw; }
                }
                return selected;
            } catch { if(selected!=null) selected.Dispose(); throw; }
        }
        async void StartReceive() {
            var buffer=new byte[32768];
            try {
                while(!lifetime.IsCancellationRequested) {
                    using(var message=new MemoryStream()) {
                        WebSocketReceiveResult frame;
                        do {
                            frame=await socket.ReceiveAsync(new ArraySegment<byte>(buffer),lifetime.Token).ConfigureAwait(false);
                            if(frame.MessageType==WebSocketMessageType.Close) throw new IOException("连接关闭");
                            message.Write(buffer,0,frame.Count);
                            if(message.Length>8000000) throw new IOException("调试响应过大");
                        } while(!frame.EndOfMessage);
                        var response=Json.Decode<Dictionary<string,object>>(Encoding.UTF8.GetString(message.ToArray()));
                        if(!response.ContainsKey("id")) {
                            var script=cooldownScript;
                            if(script!=null)ObserveCooldownScript(script,response);
                            continue;
                        }
                        var id=Convert.ToInt32(response["id"]); TaskCompletionSource<Dictionary<string,object>> waiter;
                        lock(pending) { if(!pending.TryGetValue(id,out waiter)) continue; pending.Remove(id); }
                        try {
                            if(response.ContainsKey("error")) throw new AppEvaluationException("cdp-protocol-error");
                            waiter.TrySetResult((Dictionary<string,object>)response["result"]);
                        } catch(Exception error) { waiter.TrySetException(error); }
                    }
                }
            } catch {
                disconnected=true;
                try {socket.Abort();} catch(ObjectDisposedException) { }
                FailPending();
            }
        }
        void FailPending() {
            lock(pending) {
                foreach(var waiter in pending.Values) waiter.TrySetException(new IOException("后台连接断开，禁止自动重发操作"));
                pending.Clear();
            }
        }
        public async Task<object> Evaluate(string expression,int timeout=8000) {
            var result=await SendCommand("Runtime.evaluate",new {expression=expression,awaitPromise=true,returnByValue=true,timeout=timeout},timeout).ConfigureAwait(false);
            if(result.ContainsKey("exceptionDetails")) {
                var raw=Json.Encode(result["exceptionDetails"]);
                throw new AppEvaluationException("page-evaluation-error",KnownErrors.FirstOrDefault(raw.Contains));
            }
            var value=(Dictionary<string,object>)result["result"];
            return value.ContainsKey("value")?value["value"]:null;
        }
        async Task<Dictionary<string,object>> SendCommand(string method,object parameters,int timeout) {
            if(!Connected) throw new IOException("桌宠连接已断开，等待重新连接；不会自动重发操作。");
            var id=Interlocked.Increment(ref sequence);
            var waiter=new TaskCompletionSource<Dictionary<string,object>>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock(pending) pending.Add(id,waiter);
            try {
                var message=Json.Encode(new Dictionary<string,object>{{"id",id},{"method",method},{"params",parameters}});
                var bytes=Encoding.UTF8.GetBytes(message);
                using(var deadline=new CancellationTokenSource(timeout+2000)) {
                    await sends.WaitAsync(deadline.Token).ConfigureAwait(false);
                    try { await socket.SendAsync(new ArraySegment<byte>(bytes),WebSocketMessageType.Text,true,deadline.Token).ConfigureAwait(false); }
                    finally { sends.Release(); }
                    var finished=await Task.WhenAny(waiter.Task,Task.Delay(timeout+2000)).ConfigureAwait(false);
                    if(finished!=waiter.Task) throw new TimeoutException("调用超时，禁止自动重发操作");
                    return await waiter.Task.ConfigureAwait(false);
                }
            } finally { lock(pending) pending.Remove(id); }
        }
        void ObserveCooldownScript(TaskCompletionSource<Tuple<NativeCooldownScript,string>> script,Dictionary<string,object> message) {
            object method,parameters,url,id;
            if(!message.TryGetValue("method",out method)||!Equals(method,"Debugger.scriptParsed")||
               !message.TryGetValue("params",out parameters))return;
            var parsed=parameters as Dictionary<string,object>;
            Uri address;
            if(parsed==null||!parsed.TryGetValue("url",out url)||!Uri.TryCreate(url as string,UriKind.Absolute,out address)||
               (address.Scheme!="http"&&address.Scheme!="https")||address.Host!="tauri.localhost"||
               !parsed.TryGetValue("scriptId",out id)||!(id is string))return;
            var match=cooldownScripts.FirstOrDefault(candidate=>candidate.Path==address.AbsolutePath);
            if(match!=null)script.TrySetResult(Tuple.Create(match,(string)id));
        }
        async void InstallNativeCooldown(string probeId,NativeCooldownScript[] scripts) {
            var id=Json.Encode(probeId);
            bool ready=false;
            try {
                // Detaching or aborting this optional debugger must leave the claim socket alone.
                using(var debugger=new AppClient(new ClientWebSocket(),scripts)) {
                    debugger.socket.Options.Proxy=null;
                    using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token)) {
                        timeout.CancelAfter(1500);
                        await debugger.socket.ConnectAsync(debugAddress,timeout.Token).ConfigureAwait(false);
                    }
                    debugger.StartReceive();
                    var samePage=await debugger.Evaluate("location.hostname==='tauri.localhost'&&window.__TAURI_INTERNALS__?.metadata?.currentWindow?.label==='main'&&globalThis.__TAPPO_HELPER_NATIVE_COOLDOWN__?.id==="+id,1500).ConfigureAwait(false);
                    if(Equals(samePage,true))
                        ready=await debugger.CaptureNativeCooldown(id,lifetime.Token).ConfigureAwait(false);
                }
            } catch(Exception) {
                // The shared-slot update still works without this optional UI capability.
            }
            try {
                if(Connected)await Evaluate("(()=>{const probe=globalThis.__TAPPO_HELPER_NATIVE_COOLDOWN__;if(probe?.id==="+id+")probe.complete("+(ready?"true":"false")+")})()",1500).ConfigureAwait(false);
            } catch(Exception) {
                // The page may have navigated or the worker may have stopped.
            }
        }
        async Task<bool> CaptureNativeCooldown(string probeId,CancellationToken cancelled) {
            var script=new TaskCompletionSource<Tuple<NativeCooldownScript,string>>(TaskCreationOptions.RunContinuationsAsynchronously);
            cooldownScript=script;
            bool ready=false;
            try {
                await SendCommand("Debugger.enable",new {},1500).ConfigureAwait(false);
                if(await Task.WhenAny(script.Task,Task.Delay(250,cancelled)).ConfigureAwait(false)==script.Task) {
                    var match=await script.Task.ConfigureAwait(false);
                    ready=await ReadNativeCooldownScope(match.Item1,match.Item2,probeId,cancelled).ConfigureAwait(false);
                }
            } catch(Exception) {
                // Still disable the debugger before completing a failed capture.
            }
            cooldownScript=null;
            await SendCommand("Debugger.disable",new {},1500).ConfigureAwait(false);
            return ready;
        }
        async Task<bool> ReadNativeCooldownScope(NativeCooldownScript script,string scriptId,string probeId,CancellationToken cancelled) {
            var response=await SendCommand("Debugger.getScriptSource",new {scriptId=scriptId},1500).ConfigureAwait(false);
            var source=response["scriptSource"] as string;
            if(source==null)return false;
            using(var sha=SHA256.Create())
                if(BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(source))).Replace("-","")!=script.Hash)return false;
            var offset=source.IndexOf(script.Entry,StringComparison.Ordinal);
            if(offset<0)return false;
            offset+=script.Entry.Length;
            var lineNumber=source.Take(offset).Count(c=>c=='\n');
            var columnNumber=offset-source.LastIndexOf('\n',offset-1)-1;
            await SendCommand("Debugger.setBreakpoint",new {location=new {scriptId=scriptId,lineNumber=lineNumber,columnNumber=columnNumber},
                condition=Resources.Text("bridge.cooldown.js").Replace("__NATIVE_SCOPE__",Resources.Text(script.ScopeResource))
                    .Replace("__PROBE_ID__",probeId)},1500).ConfigureAwait(false);
            await Task.Delay(1250,cancelled).ConfigureAwait(false);
            return true;
        }
        string StateSource() {
            if(Profile==null) throw new InvalidOperationException("尚未校验应用能力");
            var source=Resources.Text("bridge.state.js").Replace("__COMMON__",Json.Encode(Profile.commonPath))
                .Replace("__REPORT_OBSERVER__",Resources.Text("bridge.report.js"));
            foreach(var pair in Profile.exports) source=source.Replace("__"+pair.Key.ToUpperInvariant()+"__",Json.Encode(pair.Value));
            return source;
        }
        string Script(string name,Snapshot before) {
            var text=Resources.Text("bridge."+name+".js");
            if(name=="claim"||name=="pair")
                text=text.Replace("__CLAIM_TRANSPORT__",Resources.Text("bridge.claim-transport.js"))
                    .Replace("__CLAIM_EVIDENCE__",Resources.Text("bridge.claim-evidence.js"));
            text=text.Replace("__STATE__",StateSource());
            text=text.Replace("__CLICKMODULE__",Json.Encode(Profile.clickPath));
            foreach(var pair in Profile.exports) text=text.Replace("__"+pair.Key.ToUpperInvariant()+"__",Json.Encode(pair.Value));
            if(before!=null) foreach(var pair in Json.Decode<Dictionary<string,object>>(Json.Encode(before)))
                text=text.Replace("__BEFORE_"+pair.Key.ToUpperInvariant()+"__",Json.Encode(pair.Value));
            return text;
        }
        public async Task<Snapshot> Snapshot() {
            await capabilities.Ensure().ConfigureAwait(false);
            NativeCooldownScript[] scripts;
            NativeCooldownScripts.TryGetValue(Profile.version,out scripts);
            var read="const state=snapshot();";
            string locale;
            if(Profile.exports.TryGetValue("locale",out locale)&&!string.IsNullOrEmpty(locale))
                read+="try{state.petLocale=m["+Json.Encode(locale)+"]?.global?.locale?.value??null}catch{}";
            if(scripts!=null&&debugAddress!=null)
                read+="try{state.nativeCooldownProbe=beginNativeCooldown("+Json.Encode(cooldownOwner)+")}catch{}";
            read+="return state;";
            var state=Json.Convert<Snapshot>(await Evaluate("(async()=>{"+StateSource()+read+"})()").ConfigureAwait(false));
            if(scripts!=null&&!string.IsNullOrEmpty(state.nativeCooldownProbe))InstallNativeCooldown(state.nativeCooldownProbe,scripts);
            state.appVersion=Profile.version;return state;
        }
        public async Task<string> CheckVersion() {
            await capabilities.Ensure(true).ConfigureAwait(false);return Profile.version;
        }
        public async Task<ServerState> Server() {
            var reply=Json.Convert<QueryReply>(await Evaluate("(async()=>{"+StateSource()+"try{return {state:await readServer()}}catch(e){return failure(e,'query')}})()",12000).ConfigureAwait(false));
            if(reply==null||reply.state==null)throw new AppQueryException(reply??new QueryReply {errorType="InvalidReply"});
            return reply.state;
        }
        public async Task<int> RetryQuery() {
            return Convert.ToInt32(await Evaluate("(async()=>{"+StateSource()+"return retryQuery();})()").ConfigureAwait(false));
        }
        public async Task<Snapshot> Boost(int delta,Snapshot before) {
            if(delta<1||delta>2000) throw new InvalidOperationException("补充次数超出范围");
            return Json.Convert<Snapshot>(await Evaluate(Script("boost",before).Replace("__DELTA__",delta.ToString()).Replace("__RECOVER__","false")).ConfigureAwait(false));
        }
        string ClaimScript(Journal journal,bool recover) {
            return Script("claim",journal.before).Replace("__SIDE__",Json.Encode(journal.action.side))
                .Replace("__CLAIM_SERVER__",Json.Encode(journal.server))
                .Replace("__CLAIM_RECOVERY__",Json.Encode(recover?new {reward=journal.singleReward, journal.clickNum,
                    reviewDue=journal.review!=null&&journal.review.Due(RuntimeStore.Now),
                    receivedAt=journal.claimReceipt==null?(long?)null:journal.claimReceipt.receivedAt,cooldown=journal.receiptCooldown}:null))
                .Replace("__RECOVER__",recover?"true":"false");
        }
        public async Task<Snapshot> Claim(Journal journal) {
            if(journal.action.side!="left"&&journal.action.side!="right") throw new InvalidOperationException("槽位不匹配");
            return Json.Convert<Snapshot>(await Evaluate(ClaimScript(journal,false),12000).ConfigureAwait(false));
        }
        public bool SupportsClaimPair {get{
            return Profile!=null&&Profile.exports.ContainsKey("chestHost")&&!string.IsNullOrEmpty(Profile.exports["chestHost"]);
        }}
        public async Task<PairResult> ClaimPair(Journal journal,string command) {
            if(journal.action.kind!="claim-pair"||Array.IndexOf(new[]{"left","right","observe"},command)<0)
                throw new InvalidOperationException("双箱操作不匹配");
            var script=Script("pair",null)
                .Replace("__PAIR_COMMAND__",Json.Encode(command)).Replace("__PAIR_JOURNAL__",Json.Encode(journal));
            return Json.Convert<PairResult>(await Evaluate(script,command=="observe"?22000:30000).ConfigureAwait(false));
        }
        public async Task<Snapshot> Recover(Journal journal) {
            if(journal==null||journal.action==null||(journal.action.kind!="claim"&&journal.action.kind!="boost")||journal.before==null||string.IsNullOrEmpty(journal.id)||journal.before.operationId!=journal.id||string.IsNullOrEmpty(journal.before.accountKey)||
               (journal.action.kind=="claim"&&(journal.action.side!="left"&&journal.action.side!="right")))
                return new Snapshot {outcome="unknown",failureStage="legacy-journal"};
            if(journal.action.kind=="boost")return Json.Convert<Snapshot>(await Evaluate(Script("boost",journal.before).Replace("__DELTA__",journal.action.delta.ToString()).Replace("__RECOVER__","true")).ConfigureAwait(false));
            return Json.Convert<Snapshot>(await Evaluate(ClaimScript(journal,true),12000).ConfigureAwait(false));
        }
        public async Task Quit() { await Evaluate("(async()=>{await(await import("+Json.Encode(Profile.quitPath)+")).quitApp();return true;})()",15000).ConfigureAwait(false); }
        public void Dispose() {
            if(disposed) return; disposed=true; lifetime.Cancel(); socket.Abort(); socket.Dispose(); FailPending();
        }
    }
}
