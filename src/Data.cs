using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Tappo {
    internal static class Json {
        static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = 8000000 }; }
        public static string Encode(object value) { return Serializer().Serialize(value); }
        public static T Decode<T>(string text) { return Serializer().Deserialize<T>(text.TrimStart('\uFEFF')); }
        public static T Convert<T>(object value) { return Serializer().ConvertToType<T>(value); }
    }
    internal static class Resources {
        public static string Text(string name) {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) {
                if (stream == null) throw new InvalidOperationException("缺少内嵌资源：" + name);
                using (var reader = new StreamReader(stream, Encoding.UTF8)) return reader.ReadToEnd();
            }
        }
    }
    internal class RewardDetails {
        public string assetName,assetType,rarity;
        public long assetId;
        internal bool HasIdentity {get{return assetId>0||HasResource;}}
        internal bool HasResource {get {return !string.IsNullOrWhiteSpace(assetName)&&assetName.Length<=200&&
            !string.IsNullOrWhiteSpace(assetType)&&assetType.Length<=100;}}
        internal bool HasRarity {get {return !string.IsNullOrWhiteSpace(rarity)&&rarity.Length<=50;}}
        internal bool Complete {get {return HasResource&&HasRarity;}}
    }
    internal sealed class RewardReceipt : RewardDetails {
        public long quantityBefore,quantityAfter;
    }
    internal sealed class Snapshot {
        public string petLocale;
        public string appVersion;
        public string accountKey, operationId, outcome, failureStage, errorType, waitReason, environment;
        public int httpStatus, retryAfterMs, requiredRetryAfterMs;
        public ServerState confirmedServer;
        public ServerState observedServer;
        public long? serverObservedAt, receiptCooldown, clickNum, reportedClickTotal, claimReceivedAt;
        public long? recentReportTotal, blockedClickNum;
        public long? bagSatisfiedAt, accountSatisfiedAt;
        public bool verificationFailed, verificationStopped;
        public RewardReceipt reward; public bool rewardVerified,uiRefreshRequested;
        public string nativeCooldownProbe;
        public ClickReportTiming clickReportTiming;
        public long time; public bool loggedIn, locked, claimBusy, skipped, rejected;
        public long? available, cumulative, local, consumed, serverTotal, left, right;
        public bool rejectionLocalObserved;
        public bool boostReceiptLost,boostOverwritten; public long? boostAppliedTotal,boostReportTotal;
        public int code; public string reason;
        public Dictionary<string, bool> buttons = new Dictionary<string, bool>();
        public long? Slot(string side) { return side == "left" ? left : right; }
        public bool Button(string side) { return buttons != null && buttons.ContainsKey(side) && buttons[side]; }
    }
    internal sealed class ClickReportTiming {
        public long? observedFrom,loginAt,listenerAt,accountStoreReadyAt,firstNativeSuccessAt,firstStoreSuccessAt,evidenceAt,evidenceLostAt;
        public bool loggedInAtRegistration,nativeSuccessAccountKnown;
        public string evidenceLostReason;
        internal void Sanitize() {
            if(Array.IndexOf(new[]{"store-reset","manual-consume","account-change","store-total-changed","new-report-action"},evidenceLostReason)<0)
                evidenceLostReason=null;
        }
    }
    internal sealed class ServerState {
        public string accountKey;
        public long? total, consumed, left, right, observedAt;
        public long? queryStartedAt;
        public long? Slot(string side) { return side == "left" ? left : right; }
        public void Validate() {
            if (!new[] {total,consumed,left,right}.All(v => v.HasValue && v >= 0 && v <= 9007199254740991L)) throw new InvalidOperationException("服务端状态格式异常");
        }
    }
    internal sealed class ChestTimes { public long? updatedAt, left, right; public string error; }
    internal sealed class Status {
        public string petLocale;
        public RuntimeIdentity identity;
        public string commandId;
        public int reserveTarget=2000,clickerRate=100;
        public string at, fault, mode, message, resetCommandId, resetError; public int pid, claimsThisRun;
        public bool running, paused, petClosed, automationDisconnected;
        public bool recovering,manuallyPaused,pauseSavePending; public string recoveryStage;
        public long? readRetryAt; public int readRetryCount; public string readRetryError,readRetryStage;
        public string readRetryQueryMessage;
        public long? readRetryNotBefore; public string retryCommandId; public bool retrying;
        public bool? connected; public long? disconnectedSince; public string connectionFailure;
        public bool stoppedWithoutClose;
        public Snapshot state; public ChestTimes chestTimes;
        public ClaimSync claimSync;
    }
    internal sealed class ClaimSync {
        public string operationId;
        public string[] receiptIds;
    }
    internal sealed class Preference {
        public const string DefaultMode="clicker";
        public const string UnifiedMode="fixed";
        public string mode;
        public bool autoRun,autoUpgradeSynthesis;
        public int reserveTarget=2000,clickerRate=100;
        public int bruteReserveTarget=2000,bruteRate=100;
        public const int MinBruteTarget=1000,MaxBruteTarget=99999999,MinBruteRate=1,MaxBruteRate=2000;
        public static bool ValidBruteTarget(int value) {return value>=MinBruteTarget&&value<=MaxBruteTarget;}
        public static bool ValidBruteRate(int value) {return value>=MinBruteRate&&value<=MaxBruteRate;}
        public static readonly int[] ReserveTargets={2000,5000,10000,20000,50000},ClickerRates={100,500,1000};
        public void Validate() {
            if(mode==UnifiedMode) {
                if(!ValidBruteTarget(reserveTarget)||!ValidBruteRate(clickerRate))
                    throw new InvalidOperationException("储备目标或补充速度超出范围。");
                return;
            }
            if(!Policy.Modes.Contains(mode)||!ReserveTargets.Contains(reserveTarget)||!ClickerRates.Contains(clickerRate)||!ValidBruteTarget(bruteReserveTarget)||!ValidBruteRate(bruteRate))
                throw new InvalidOperationException("增加模式或参数配置无效，请在面板重新选择。");
        }
        public Preference ForReplenishment() {
            Validate();
            if(mode==UnifiedMode)return this;
            return new Preference {mode=UnifiedMode,autoRun=autoRun,
                autoUpgradeSynthesis=autoUpgradeSynthesis,
                reserveTarget=mode=="brute"?bruteReserveTarget:reserveTarget,
                clickerRate=mode=="brute"?bruteRate:mode=="human"?1:clickerRate};
        }
    }
    internal sealed class Settings { public string appPath,claimHistoryId,retainedInstanceName; }
    internal sealed class Command { public string id, action, pendingHash, targetSession; }
    internal sealed class LauncherStatus { public string failedAt, error; }
    internal sealed class PairSlot {
        public string id, outcome;
        public long? clickNum, queryTotal, sentAt, receivedAt, receiptCooldown;
        public int code, cost;
        public long assetId;
        public bool applied;
        public RewardDetails reward;
    }
    internal sealed class PairResult {
        public string operationId, accountKey, outcome, stage;
        public PairSlot slot;
        public ServerState server;
        public Snapshot state;
        public Dictionary<string,long> bagBefore;
        public Dictionary<string,RewardDetails> rewards;
        public Dictionary<string,PairResult> recovered;
        public int retryAfterMs, requiredRetryAfterMs, httpStatus;
        public PairVerificationTiming timing;
        public long? leftQuantity, rightQuantity;
    }
    internal sealed class PairVerificationTiming {
        public long? queryStartedAt, requestStartedAt, queryFinishedAt, leftWrittenAt, rightWrittenAt, bagStartedAt, bagFinishedAt;
        public long? bagSatisfiedAt, accountSatisfiedAt;
        public bool sharedQuery;
        public bool? awaitingDebit, awaitingTotal, leftEligible, rightEligible;
        public string errorType;
    }
    internal sealed class ClaimReview {
        public long startedAt;
        public int attempts;
        public string firstStage;
        public long? firstQuantity, secondQuantity;
        public bool held,manuallyPaused;
        // Include the observation about to be delivered. Never count polling or transport errors.
        internal bool Due(long now) {return attempts>=2&&now-startedAt>=300000;}
    }
    internal sealed class Journal {
        public ClaimReview review;
        public bool boostManuallyPaused;
        internal const string ReviewAccountHint="请切回原账号并连接桌宠后再核对。";
        internal string ReviewAccount {
            get {
                return action!=null&&(action.kind=="boost"||action.kind=="claim"||action.kind=="claim-pair")&&before!=null
                    ?before.accountKey:null;
            }
        }
        internal bool ReviewBlocked(Status status,bool live) {
            var key=ReviewAccount;
            if(string.IsNullOrEmpty(key))return false;
            var current=status==null?null:status.state;
            if(live)return status==null||status.connected!=true||current==null||!current.loggedIn||current.locked||current.accountKey!=key;
            // Offline archive never resumes automation. Do not offer it on a known mismatch.
            return current!=null&&!string.IsNullOrEmpty(current.accountKey)&&current.accountKey!=key;
        }
        public string id, at;
        public Plan action;
        public Snapshot before;
        public ServerState server;
        public SynthesisPlan synthesis;
        public SynthesisResult synthesisReceipt;
        public PairSlot left, right;
        public Dictionary<string,long> bagBefore;
        public long? receiptCooldown, clickNum;
        public int claimErrorCode;
        public long? localLeftBefore,localRightBefore;
        public ClaimEntry claimReceipt;
        public RewardReceipt singleReward;
    }
    internal sealed class PendingClaimClick {
        public string operationId,accountKey;
        public long clickNum;
        public int code;
    }
    internal sealed class ClaimClickBlock {
        // Absent JSON fields must not become valid zero-valued baselines.
        public long clickNum=-1, consumed=-1, deadline=-1;
        public string side,operationId;
        public long retryAt;
        public int waitSeconds=-1;
        // A temporary account hold carries at most one known failure, never another hold.
        public ClaimClickBlock lastFailure;
        const long MaxCount=9007199254740991L;
        internal bool Valid(string key,long current) {
            if(string.IsNullOrEmpty(key)||retryAt<=0||retryAt>current+300000)return false;
            if(waitSeconds==0)return side=="left"&&clickNum==MaxCount&&consumed==MaxCount&&deadline==MaxCount&&
                (lastFailure==null||key!="*"&&lastFailure.waitSeconds>0&&lastFailure.Valid(key,current));
            return key!="*"&&lastFailure==null&&(side=="left"||side=="right")&&consumed>=0&&clickNum>=1000&&clickNum<=MaxCount&&consumed<=clickNum-1000&&
                deadline>=0&&deadline<=MaxCount&&(waitSeconds==60||waitSeconds==120||waitSeconds==240||waitSeconds==300);
        }
        internal static ClaimClickBlock Unavailable(long until) {
            return new ClaimClickBlock {side="left",clickNum=MaxCount,consumed=MaxCount,
                deadline=MaxCount,retryAt=until,waitSeconds=0};
        }

        internal bool AppliesTo(ServerState server) {
            return server.consumed<=consumed&&server.Slot(side)<=deadline;
        }
        internal void Schedule(long confirmedAt,ClaimClickBlock previous) {
            // A failed archive can be retried with different access to the same backup.
            if(previous!=null&&previous.waitSeconds==0)previous=previous.lastFailure;
            if(waitSeconds==0) {
                lastFailure=previous;
                return;
            }
            bool repeated=previous!=null&&previous.clickNum==clickNum&&previous.consumed==consumed&&
                previous.side==side&&previous.deadline==deadline;
            // The guard can survive a failed archive. Only a new request counts as another failure.
            bool sameOperation=repeated&&!string.IsNullOrEmpty(operationId)&&operationId==previous.operationId;
            waitSeconds=!repeated?60:sameOperation?previous.waitSeconds:Math.Min(300,previous.waitSeconds*2);
            retryAt=confirmedAt+waitSeconds*1000L;
        }

        internal static ClaimClickBlock From(Journal journal) {
            if(journal==null||string.IsNullOrEmpty(journal.ReviewAccount)||journal.server==null||
               journal.server.accountKey!=journal.ReviewAccount||!journal.server.consumed.HasValue)return null;
            var side=journal.action.side;
            var number=journal.clickNum;
            long consumed=journal.server.consumed.Value;
            if(journal.action.kind=="claim-pair") {
                var slot=journal.right??journal.left;
                if(slot==null||slot.code!=70003||slot.outcome!="unknown"||!slot.sentAt.HasValue)return null;
                side=journal.right==null?"left":"right";
                // The successful left debit belongs to the baseline of the failed right request.
                if(side=="right")consumed+=1000;
                number=slot.clickNum;
            } else if(journal.action.kind!="claim"||journal.claimErrorCode!=70003||journal.claimReceipt!=null)return null;
            // Older single claims can have a lower on-wire count than the worker's first query.
            if((side!="left"&&side!="right")||!journal.server.Slot(side).HasValue||
               !(number>=consumed+1000&&number<=9007199254740991L))return null;
            return new ClaimClickBlock {operationId=journal.id,side=side,deadline=journal.server.Slot(side).Value,
                consumed=consumed,clickNum=number.Value};
        }
    }
    internal sealed class RuntimeStore {
        internal event Action<string,object> DiagnosticEvent;
        public readonly string Root, Runtime, InstanceId, BaseRoot;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        public RuntimeStore(string root,string instanceId=null,string baseRoot=null) { InstanceId=instanceId; Root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar); BaseRoot=baseRoot==null?Root:Path.GetFullPath(baseRoot); Runtime = Path.Combine(Root,"runtime"); Directory.CreateDirectory(Runtime); }
        public string FilePath(string name) { return Path.Combine(Runtime,name); }
        public bool Exists(string name) { return File.Exists(FilePath(name)); }
        public static string ReadText(string path) {
            using (var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using (var reader = new StreamReader(stream,Encoding.UTF8,true)) return reader.ReadToEnd();
        }
        public T Read<T>(string name) { return File.Exists(FilePath(name)) ? Json.Decode<T>(ReadText(FilePath(name))) : default(T); }
        internal Status ReadWorkerStatus(string name) {
            var fields=Read<Dictionary<string,object>>(name);
            if(fields==null)return null;
            var status=Json.Convert<Status>(fields);
            // Node omitted these fields. An explicit null identity is still a native record.
            if(status.identity==null&&(fields.ContainsKey("identity")||fields.ContainsKey("automationDisconnected")))
                status.identity=new RuntimeIdentity();
            return status;
        }
        public static void AtomicWrite(string path, object value) {
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                using (var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    var bytes=Utf8.GetBytes(Json.Encode(value)+"\n"); stream.Write(bytes,0,bytes.Length); stream.Flush(true);
                }
                for (int attempt=0;;attempt++) {
                    try { if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path); break; }
                    catch(IOException) { if(attempt>=6) throw; Thread.Sleep(4<<attempt); }
                }
            } finally { if(File.Exists(temp)) File.Delete(temp); }
        }
        public void Write(string name, object value) { AtomicWrite(FilePath(name),value); }
        public Journal Begin(Plan action, Snapshot before, ServerState server,SynthesisPlan synthesis=null,Snapshot localBefore=null) {
            before.operationId=Guid.NewGuid().ToString("N");
            var journal=new Journal {id=before.operationId,at=DateTimeOffset.UtcNow.ToString("o"),action=action,before=before,server=server,synthesis=synthesis};
            if(action.kind=="claim"&&localBefore!=null) {
                journal.localLeftBefore=localBefore.left;journal.localRightBefore=localBefore.right;
            }
            if(action.kind=="claim-pair")journal.left=new PairSlot {id=journal.id,outcome="armed"};
            // CreateNew protects an existing journal, including records from the previous implementation.
            using(var stream=new FileStream(FilePath("pending.json"),FileMode.CreateNew,FileAccess.Write,FileShare.Read)) {
                var bytes=Utf8.GetBytes(Json.Encode(journal)+"\n");
                stream.Write(bytes,0,bytes.Length); stream.Flush(true);
            }
            return journal;
        }
        public void ClearPending() { File.Delete(FilePath("pending.json")); }
        const string PendingClickFile="pending-claim-click.json";
        internal void SaveClaimEvidence(Journal journal) {
            try {Write("pending.json",journal);return;}
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
            // Other observations remain optional. A known 70003 is required for offline confirmation too.
            if(journal.claimErrorCode==70003&&journal.clickNum.HasValue)
                Write(PendingClickFile,new PendingClaimClick {operationId=journal.id,accountKey=journal.ReviewAccount,
                    code=journal.claimErrorCode,clickNum=journal.clickNum.Value});
        }
        static bool InvalidClickData(Exception error) {
            return error is ArgumentException||error is InvalidOperationException||error is FormatException||
                error is OverflowException||error is InvalidCastException;
        }
        ClaimClickBlock PendingClickBlock(Journal pending,long current,out bool restored) {
            restored=false;
            var block=ClaimClickBlock.From(pending);
            if(block!=null||pending==null||pending.action==null||pending.action.kind!="claim"||pending.claimReceipt!=null||
               string.IsNullOrEmpty(pending.id)||string.IsNullOrEmpty(pending.ReviewAccount))return block;

            // Only an incomplete single claim can need the backup. Never assume an unreadable file is unrelated.
            var uncertain=ClaimClickBlock.Unavailable(current+300000);
            uncertain.operationId=pending.id;
            var absent=pending.claimErrorCode==70003?uncertain:null;
            PendingClaimClick saved;
            try {saved=Json.Decode<PendingClaimClick>(ReadText(FilePath(PendingClickFile)));}
            catch(FileNotFoundException) {return absent;}
            catch(Exception e) {
                if(e is IOException||e is UnauthorizedAccessException||InvalidClickData(e))return uncertain;
                throw;
            }
            if(saved==null)return uncertain;
            if(!string.IsNullOrEmpty(saved.operationId)&&saved.operationId!=pending.id||
               !string.IsNullOrEmpty(saved.accountKey)&&saved.accountKey!=pending.ReviewAccount)return absent;
            if(saved.operationId!=pending.id||saved.accountKey!=pending.ReviewAccount||saved.code!=70003||
               pending.clickNum.HasValue&&pending.clickNum!=saved.clickNum)return uncertain;
            pending.claimErrorCode=saved.code;
            pending.clickNum=saved.clickNum;
            block=ClaimClickBlock.From(pending);
            restored=block!=null;
            return block??uncertain;
        }
        const string ClickBlocksFile="claim-click-blocks.json";
        Dictionary<string,ClaimClickBlock> ReadClickBlocks(long current) {
            string contents;
            try {contents=ReadText(FilePath(ClickBlocksFile));}
            catch(FileNotFoundException) {return new Dictionary<string,ClaimClickBlock>();}
            try {
                var blocks=Json.Decode<Dictionary<string,ClaimClickBlock>>(contents);
                if(blocks!=null&&blocks.Count>0&&blocks.All(p=>p.Value!=null&&p.Value.Valid(p.Key,current)))return blocks;
            } catch(Exception e) {
                if(!InvalidClickData(e))throw;
            }
            // The damaged file may cover other accounts. Preserve it and wait one maximum interval.
            var path=FilePath(ClickBlocksFile);
            var backup=path+"."+File.GetLastWriteTimeUtc(path).Ticks+".invalid";
            if(!File.Exists(backup))File.Copy(path,backup);
            var fallback=new Dictionary<string,ClaimClickBlock>{{"*",ClaimClickBlock.Unavailable(current+300000)}};
            Write(ClickBlocksFile,fallback);
            return fallback;
        }
        internal ClaimClickBlock ClickBlock(string accountKey,long? current=null) {
            if(string.IsNullOrEmpty(accountKey))return null;
            Dictionary<string,ClaimClickBlock> blocks;
            try {blocks=ReadClickBlocks(current??Now);}
            catch(IOException) {return ClaimClickBlock.Unavailable(long.MaxValue);}
            catch(UnauthorizedAccessException) {return ClaimClickBlock.Unavailable(long.MaxValue);}
            ClaimClickBlock block,fallback;
            blocks.TryGetValue("*",out fallback);
            if(!blocks.TryGetValue(accountKey,out block))return fallback;
            return fallback!=null&&fallback.retryAt>=block.retryAt?fallback:block;
        }
        public string PendingHash() {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(FilePath("pending.json")))).Replace("-","");
        }
        public string ResolvePending(string expectedHash,long? confirmedAt=null) {
            if(string.IsNullOrEmpty(expectedHash)||!Exists("pending.json")||PendingHash()!=expectedHash)
                throw new InvalidOperationException("待确认记录已变化，请重新查看后再确认。");
            var pending=Read<Journal>("pending.json");
            bool disabledUpgrade=false;
            if(pending!=null&&pending.action!=null&&SynthesisPlan.IsPendingKind(pending.action.kind)) {
                var harvest=SynthesisResult.PendingHarvest(pending);
                if(harvest!=null) {
                    new ClaimHistory(this,Instances.SavedPath(Root)).Record(harvest);
                    ClearPending();
                    return null;
                }
                var preference=Read<Preference>("preferences.json");
                if(preference!=null&&preference.autoUpgradeSynthesis) {
                    preference.autoUpgradeSynthesis=false;
                    Write("preferences.json",preference);
                    disabledUpgrade=true;
                }
            }
            Directory.CreateDirectory(FilePath("history"));
            // Persist before removing pending.json, including when confirmed with the worker offline.
            bool restored;
            var current=confirmedAt??Now;
            var block=PendingClickBlock(pending,current,out restored);
            if(block!=null) {
                var blocks=ReadClickBlocks(current);
                ClaimClickBlock previous;
                blocks.TryGetValue(pending.ReviewAccount,out previous);
                block.Schedule(current,previous);
                blocks[pending.ReviewAccount]=block;
                Write(ClickBlocksFile,blocks);
            }
            var name="history/pending-"+DateTimeOffset.UtcNow.ToString("yyyyMMddTHHmmssfffZ")+"-"+Guid.NewGuid().ToString("N")+".json";
            Write(name+".resolution.json",new {resolvedAt=DateTimeOffset.UtcNow.ToString("o"),resolution="user-confirmed-end-without-retry",originalOutcome="unknown",originalSha256=expectedHash,replayed=false});
            File.Move(FilePath("pending.json"),FilePath(name));
            if(restored) {
                try {File.Delete(FilePath(PendingClickFile));}
                catch(IOException) {} catch(UnauthorizedAccessException) {}
            }
            Log("pending-resolved",new {archive=name,originalSha256=expectedHash,disabledUpgrade,action=pending==null||pending.action==null?null:pending.action.kind});
            return name;
        }
        public void Log(string name, object data = null) {
            try {if(DiagnosticEvent!=null)DiagnosticEvent(name,data);}catch { }
            var entry=new Dictionary<string,object> { {"at",DateTimeOffset.UtcNow.ToString("o")},{"event",name} };
            if(data!=null) foreach(var pair in Json.Decode<Dictionary<string,object>>(Json.Encode(data))) entry[pair.Key]=pair.Value;
            Append(FilePath("events.jsonl"),Json.Encode(entry)+"\n");
        }
        public static void Append(string path,string text) {
            using(var stream=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)) {
                var bytes=Utf8.GetBytes(text); stream.Write(bytes,0,bytes.Length);
            }
        }
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetExitCodeProcess(IntPtr process,out uint code);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        public static bool Alive(int pid) {
            if(pid<=0) return false;
            // Process.HasExited requests broader access on .NET Framework and can reject
            // a standard-user panel inspecting its elevated worker. Query-only access suffices.
            var handle=OpenProcess(0x1000,false,pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if(handle==IntPtr.Zero) {
                var error=Marshal.GetLastWin32Error();
                return error!=87&&error!=1168; // Unverifiable means alive; never launch a duplicate.
            }
            try {uint code;return !GetExitCodeProcess(handle,out code)||code==259;}
            finally {CloseHandle(handle);}
        }
        public static long Now { get { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); } }
    }
}
