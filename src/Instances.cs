using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Tappo {
    internal static class Instances {
        const string ManagedFile="managed-instances.json";

        internal sealed class ManagedEntry {
            public string id, name;
            public bool generatedName;
            internal string DisplayName {get{return generatedName?UiText.DefaultPetName(name):name;}}
            public RuntimeStore Open(RuntimeStore install) { return Instances.Open(install.Root,id.Length==0?null:id); }
        }

        internal static ManagedEntry[] Managed(RuntimeStore install) {
            var entries=install.Read<ManagedEntry[]>(ManagedFile);
            if(entries==null) {
                if(install.Exists(ManagedFile))throw new InvalidOperationException("实例配置无法读取。");
                var previous=install.Read<Dictionary<string,string>>("instance-regions.json");
                var ids=previous==null?new List<string>():previous.Values.Where(ValidId)
                    .Select(id=>id.ToUpperInvariant()).Distinct(StringComparer.Ordinal).ToList();
                if(ids.Count==0||ids.Count==1&&!ids.Contains("")&&SavedPath(install.Root)!=null)
                    ids.Insert(0,"");
                return ids.Take(2).Select((id,index)=>new ManagedEntry {id=id,name=DefaultName(index+1),generatedName=true}).ToArray();
            }
            if(entries.Length<1||entries.Length>2||entries.Any(entry=>entry==null||!ValidId(entry.id)||!ValidName(entry.name))||
                entries.Select(entry=>entry.id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=entries.Length)
                throw new InvalidOperationException("实例配置格式无效。");
            foreach(var entry in entries)entry.id=entry.id.ToUpperInvariant();
            return entries;
        }

        static bool ValidId(string id) {return id!=null&&(id.Length==0||id.Length==64&&id.All(Uri.IsHexDigit));}
        static bool ValidName(string name) {return !string.IsNullOrWhiteSpace(name)&&name.Length<=24&&!name.Any(char.IsControl);}
        static string DefaultName(int index) {return "桌宠 "+index;}
        internal static string NextName(string existingName) {return DefaultName(existingName==DefaultName(2)?1:2);}

        internal static string NextDefaultName(ManagedEntry existing) {
            var suggested=NextName(existing.name);
            return string.Equals(UiText.DefaultPetName(suggested),existing.DisplayName,StringComparison.OrdinalIgnoreCase)?
                (suggested==DefaultName(2)?DefaultName(1):DefaultName(2)):suggested;
        }

        internal static void Rename(RuntimeStore install,RuntimeStore target,string name) {
            name=(name??"").Trim();
            if(!ValidName(name))throw new InvalidOperationException("实例名称须为 1–24 个字符。");
            using(LockBindings(install.Root)) {
                var entries=Managed(install);
                var entry=entries.Single(item=>string.Equals(item.id,target.InstanceId??"",StringComparison.OrdinalIgnoreCase));
                if(entries.Any(item=>item!=entry&&(string.Equals(item.name,name,StringComparison.OrdinalIgnoreCase)||
                    string.Equals(item.DisplayName,name,StringComparison.OrdinalIgnoreCase))))
                    throw new InvalidOperationException("已有同名实例。");
                entry.name=name;entry.generatedName=false;
                install.Write(ManagedFile,entries);
            }
        }

        internal static RuntimeStore Add(RuntimeStore install,string path,string name=null,bool generatedName=false) {
            if(!Platform.ValidPath(path))throw new InvalidOperationException("请选择已安装的 WuwaTappo.exe。");
            if(name!=null) {
                name=name.Trim();
                if(!ValidName(name))throw new InvalidOperationException("实例名称须为 1–24 个字符。");
            }
            using(LockBindings(install.Root)) {
                var entries=Managed(install);
                if(entries.Length==2)throw new InvalidOperationException("最多支持两个实例。");
                if(name!=null&&(string.Equals(entries[0].name,name,StringComparison.OrdinalIgnoreCase)||
                    string.Equals(entries[0].DisplayName,generatedName?UiText.DefaultPetName(name):name,StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("已有同名实例。");
                var stores=UpdateInstaller.Stores(install.Root);
                var owners=stores.Where(candidate=>SameSavedPath(candidate,path)).ToArray();
                if(owners.Length>1||owners.Any(candidate=>entries.Any(entry=>string.Equals(entry.id,candidate.InstanceId??"",StringComparison.OrdinalIgnoreCase))))
                    throw new InvalidOperationException("所选桌宠已由现有实例使用。");
                var id=owners.Length==1?owners[0].InstanceId??"":Key(path);
                if(owners.Length==0) {
                    while(Directory.Exists(Path.Combine(install.Root,"runtime","instances",id))||entries.Any(entry=>entry.id==id))
                        id=(Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N")).ToUpperInvariant();
                }
                var target=Open(install.Root,id.Length==0?null:id);
                var config=ReadSettings(target.Root);
                var saved=config==null?null:config.appPath;
                if(saved==null)SaveWithLedger(install,target,path);
                if(name==null) {
                    name=config==null?null:config.retainedInstanceName;
                    if(!ValidName(name)||string.Equals(entries[0].name,name,StringComparison.OrdinalIgnoreCase)) {
                        name=NextDefaultName(entries[0]);generatedName=true;
                    }
                }
                try {install.Write(ManagedFile,entries.Concat(new[]{new ManagedEntry {id=id,name=name,generatedName=generatedName}}).ToArray());}
                catch {
                    if(saved==null)File.Delete(Path.Combine(target.Root,"config.local.json"));
                    throw;
                }
                return target;
            }
        }

        internal static bool PathTaken(RuntimeStore install,RuntimeStore target,string path) {
            var managed=new HashSet<string>(Managed(install).Select(entry=>entry.id),StringComparer.OrdinalIgnoreCase);
            return UpdateInstaller.Stores(install.Root).Any(owner=>!string.Equals(owner.Root,target.Root,StringComparison.OrdinalIgnoreCase)&&
                SameSavedPath(owner,path)&&(managed.Contains(owner.InstanceId??"")||!WorkerOwnership.CanStart(owner)));
        }

        internal static RuntimeStore Remove(RuntimeStore install,RuntimeStore target,out bool cleanupComplete) {
            using(LockBindings(install.Root)) {
                var entries=Managed(install);
                if(entries.Length!=2)throw new InvalidOperationException("至少保留一个实例。");
                var removed=entries.FirstOrDefault(entry=>entry.id==(target.InstanceId??""));
                if(removed==null)
                    throw new InvalidOperationException("该实例已不在管理列表中。");
                var remaining=entries.Single(entry=>entry!=removed);
                EnsureOrdinaryPath(target.FilePath("worker.guard"));
                using(WorkerOwnership.Acquire(target)) {
                    WorkerOwnership.CheckReservation(target);
                    if(target.Exists("pending.json")||Directory.Exists(target.FilePath("pending.json")))
                        throw new InvalidOperationException("请先核对待确认操作，再删除实例。");
                    cleanupComplete=PurgeData(install,target,new[]{remaining});
                }
                return remaining.Open(install);
            }
        }

        static bool PurgeData(RuntimeStore install,RuntimeStore target,ManagedEntry[] remaining) {
            EnsureOrdinaryPath(install.Runtime);
            EnsureOrdinaryPath(target.Runtime);
            var files=new List<string>{Path.Combine(target.Root,"config.local.json")};
            foreach(var name in new[]{"preferences.json","events.jsonl","status.json","control.json","lock.json","debug-startup-session.json",
                "launcher-status.json","panel-launcher-error.log","panel-lifecycle.log"})files.Add(target.FilePath(name));

            var history=target.FilePath("history");
            EnsureOrdinaryPath(history);
            if(Directory.Exists(history))files.AddRange(Directory.GetFiles(history,"pending-*.json").Where(file=>
                Regex.IsMatch(Path.GetFileName(file),@"\Apending-[0-9]{8}T[0-9]{9}Z-[a-f0-9]{32}\.json(?:\.resolution\.json)?\z")));
            var diagnostics=target.FilePath("diagnostics");
            EnsureOrdinaryPath(diagnostics);
            if(Directory.Exists(diagnostics))foreach(var session in Directory.GetDirectories(diagnostics)) {
                Guid sessionId;
                if(!Guid.TryParseExact(Path.GetFileName(session),"N",out sessionId))continue;
                EnsureOrdinaryPath(session);
                files.Add(Path.Combine(session,"health.json"));
                files.AddRange(Directory.GetFiles(session,"fault-*.json").Where(file=>
                    Regex.IsMatch(Path.GetFileName(file),@"\Afault-[a-f0-9]{32}\.json\z")));
            }

            var ledger=ClaimHistory.FileName(target,SavedPath(target.Root));
            var shared=UpdateInstaller.Stores(install.Root).Any(owner=>!string.Equals(owner.Root,target.Root,StringComparison.OrdinalIgnoreCase)&&
                string.Equals(ledger,ClaimHistory.FileName(owner,SavedPath(owner.Root)),StringComparison.OrdinalIgnoreCase));
            if(!shared)files.Add(install.FilePath(ledger));
            foreach(var file in files)EnsureOrdinaryPath(file);
            var stage=install.FilePath(".deleted-instance-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            var moved=new List<string>();
            Func<int,string> staged=index=>Path.Combine(stage,index.ToString(CultureInfo.InvariantCulture));
            try {
                foreach(var file in files.Where(File.Exists)) {
                    File.Move(file,staged(moved.Count));
                    moved.Add(file);
                }
                install.Write(ManagedFile,remaining);
            } catch {
                for(int index=moved.Count-1;index>=0;index--)File.Move(staged(index),moved[index]);
                Directory.Delete(stage);
                throw;
            }
            try {
                for(int index=0;index<moved.Count;index++)File.Delete(staged(index));
                Directory.Delete(stage);
                return true;
            } catch(IOException) {return false;}
            catch(UnauthorizedAccessException) {return false;}
        }

        static void EnsureOrdinaryPath(string path) {
            for(var current=Path.GetFullPath(path);current!=null;current=Path.GetDirectoryName(current)) {
                try {
                    var attributes=File.GetAttributes(current);
                    if((attributes&FileAttributes.ReparsePoint)!=0)
                        throw new InvalidOperationException("实例数据路径包含重解析点，已取消删除。");
                } catch(FileNotFoundException) { }
                catch(DirectoryNotFoundException) { }
            }
        }

        internal static void ReplacePath(RuntimeStore install,RuntimeStore target,string path) {
            using(LockBindings(install.Root)) {
                if(!Managed(install).Any(entry=>string.Equals(entry.id,target.InstanceId??"",StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("实例配置已变更。");
                if(PathTaken(install,target,path))throw new InvalidOperationException("所选桌宠已由现有实例使用。");
                if(!SameSavedPath(target,path)&&target.Exists("pending.json"))throw new InvalidOperationException("请先核对待确认操作，再更换桌宠程序。");
                if(!WorkerOwnership.CanStart(target))throw new InvalidOperationException("后台尚未退出，请稍后更换程序位置。");
                SaveWithLedger(install,target,path);
            }
        }

        static void SaveWithLedger(RuntimeStore install,RuntimeStore target,string path) {
            var config=ReadSettings(target.Root);
            var key=Key(config!=null&&config.appPath!=null?config.appPath:path);
            var reserved=UpdateInstaller.Stores(install.Root).Any(owner=>{
                if(string.Equals(owner.Root,target.Root,StringComparison.OrdinalIgnoreCase))return false;
                var settings=ReadSettings(owner.Root);
                return settings!=null&&settings.claimHistoryId==key;
            });
            Platform.SavePath(target,path,retainInstance:true,initialHistoryId:reserved?Key(target.Root):null);
        }

        internal static void VerifyConnectionPath(RuntimeStore store,string appPath) {
            if(!SameSavedPath(store,appPath))
                throw new ConnectionFailureException("app-mismatch","桌宠绑定已变更，请重新连接。");
        }

        internal static string Key(string path) {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant()))).Replace("-","");
        }
        internal static string SavedPath(string root) {
            var settings=ReadSettings(root);return settings==null?null:settings.appPath;
        }
        internal static Settings ReadSettings(string root) {
            var file=Path.Combine(root,"config.local.json");
            return File.Exists(file)?Json.Decode<Settings>(RuntimeStore.ReadText(file)):null;
        }
        internal static bool SameSavedPath(RuntimeStore store,string path) {
            var saved=SavedPath(store.Root);
            return saved!=null&&Key(saved)==Key(path);
        }
        internal static RuntimeStore Open(string baseRoot,string id) {
            if(id==null)return new RuntimeStore(baseRoot);
            if(id.Length!=64||id.Any(c=>!Uri.IsHexDigit(c)))throw new InvalidOperationException("实例标识无效。");
            return new RuntimeStore(Path.Combine(baseRoot,"runtime","instances",id.ToUpperInvariant()),id.ToUpperInvariant(),baseRoot);
        }
        internal static string ForPath(string baseRoot,string path) {
            var saved=SavedPath(baseRoot);
            if(saved!=null&&Key(saved)==Key(path))return null;
            return Key(path);
        }
        internal static string Arguments(RuntimeStore store) {
            return store.InstanceId==null?"":" --instance "+store.InstanceId;
        }
        internal static IDisposable LockBindings(string root) {
            var gate=new System.Threading.Mutex(false,"Local\\TappoBindings-"+Panel.InstanceKey(Key(root)));
            bool owned=false;
            try {
                try {owned=gate.WaitOne(5000);}catch(System.Threading.AbandonedMutexException){owned=true;}
                if(!owned)throw new InvalidOperationException("另一个窗口正在保存桌宠绑定，请稍后再试。");
                return new Lease(gate);
            } catch {gate.Dispose();throw;}
        }
        internal static IDisposable Acquire(string app) {
            // Acquired and released on Program.Main while it synchronously waits for the worker.
            var gate=new System.Threading.Mutex(false,"Local\\TappoApp-"+Panel.InstanceKey(Key(app)));
            bool owned=false;
            try {try {owned=gate.WaitOne(0);}catch(System.Threading.AbandonedMutexException){owned=true;}
                if(!owned)throw new InvalidOperationException("这个桌宠已由另一个助手后台接管，请使用对应窗口。");
                return new Lease(gate);
            } catch {gate.Dispose();throw;}
        }
        sealed class Lease : IDisposable {
            readonly System.Threading.Mutex gate;
            public Lease(System.Threading.Mutex gate) {this.gate=gate;}
            public void Dispose() {gate.ReleaseMutex();gate.Dispose();}
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Entry { public uint size,usage,pid; public UIntPtr heap; public uint module,threads,parent; public int priority; public uint flags; [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string name; }
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool Process32FirstW(IntPtr handle,ref Entry entry);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool Process32NextW(IntPtr handle,ref Entry entry);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table,ref int size,bool order,int family,int tableClass,uint reserved);
        internal static HashSet<int> Descendants(int pid,Dictionary<int,int> parents) {
            var result=new HashSet<int>{pid};bool changed;
            do {changed=false;foreach(var pair in parents)if(result.Contains(pair.Value)&&result.Add(pair.Key))changed=true;}while(changed);
            return result;
        }
        internal static HashSet<int> ProcessTree(ProcessIdentity host,ProcessIdentity[] hosted) {
            if(!host.Alive)throw new ConnectionFailureException("debug-unavailable","所选桌宠进程已退出。");
            var handle=CreateToolhelp32Snapshot(2,0);
            if(handle==new IntPtr(-1))throw new InvalidOperationException("无法核实桌宠进程树。");
            try {
                var parents=new Dictionary<int,int>();var entry=new Entry {size=(uint)Marshal.SizeOf(typeof(Entry))};
                if(!Process32FirstW(handle,ref entry))throw new InvalidOperationException("无法读取桌宠进程树。");
                do {parents[(int)entry.pid]=(int)entry.parent;}while(Process32NextW(handle,ref entry));
                var tree=Descendants(host.Id,parents);
                foreach(var browser in hosted)if(browser.Alive&&parents.ContainsKey(browser.Id))tree.UnionWith(Descendants(browser.Id,parents));
                if(!host.Alive)throw new ConnectionFailureException("debug-unavailable","所选桌宠进程已退出。");
                return tree;
            } finally {CloseHandle(handle);}
        }
        internal static int PortFor(string app,Func<string,bool> trustedBrowser=null) {
            var processes=Process.GetProcessesByName("WuwaTappo");
            ProcessIdentity selected=null;
            try {
                foreach(var process in processes) {
                    var candidate=ProcessIdentity.Open(process.Id);
                    if(candidate==null)continue;
                    if(!string.Equals(candidate.Path,app,StringComparison.OrdinalIgnoreCase)) {candidate.Dispose();continue;}
                    if(selected!=null) {
                        candidate.Dispose();
                        throw new ConnectionFailureException("debug-unavailable","所选桌宠尚未运行，或无法确认唯一实例。");
                    }
                    selected=candidate;
                }
                if(selected==null)throw new ConnectionFailureException("debug-unavailable","所选桌宠尚未运行，或无法确认唯一实例。");
                return OwnedPort(selected,trustedBrowser??WebViewExecutable.IsTrusted);
            } finally {
                if(selected!=null)selected.Dispose();
                foreach(var process in processes)process.Dispose();
            }
        }
        // The explicit verifier lets isolated fixtures exercise the same native
        // ownership path without requiring an installed runtime or a signed fake.
        internal static int OwnedPort(ProcessIdentity host,Func<string,bool> trustedBrowser) {
            if(!host.Alive)throw new ConnectionFailureException("debug-unavailable","所选桌宠进程已退出。");
            var hosted=HostedWebViews.Roots(host,trustedBrowser);
            try {
                Func<HashSet<int>> tree=()=>ProcessTree(host,hosted);
                return ResolvePort(()=>DebugPortFor(host.Id,tree(),CommandLine,
                    child=>hosted.Any(browser=>browser.Id==child&&browser.Alive)),
                    port=>ProbePort(port,tree,true),
                    ()=>ListenerPorts(ReadTcpRows(),tree()),AppClient.IsPetEndpoint);
            } finally {foreach(var browser in hosted)browser.Dispose();}
        }
        internal sealed class TcpRow {
            public int state,localPort,remotePort,pid;
            public IPAddress localAddress,remoteAddress;
        }
        internal static DiagnosticPeer[] DiagnosticPeers(int port) {
            try {
                return ReadTcpRows().Where(row=>row.localPort==port&&row.localAddress.Equals(IPAddress.Loopback)&&(row.state==2||row.state==5))
                    .Select(row=>row.pid).Distinct().Take(8).Select(pid=>{
                        using(var process=ProcessIdentity.Open(pid))return new DiagnosticPeer {pid=pid,processCreated=process==null?0:process.Created,executable=process==null?null:Key(process.Path)};
                    }).ToArray();
            } catch {return null;}
        }
        static TcpRow[] ReadTcpRows() {
            // Include established connections: some systems omit the CDP listener.
            int size=0;
            GetExtendedTcpTable(IntPtr.Zero,ref size,false,2,5,0); // AF_INET, OWNER_PID_ALL
            for(int attempt=0;attempt<3;attempt++) {
                var buffer=Marshal.AllocHGlobal(size);
                try {
                    var result=GetExtendedTcpTable(buffer,ref size,false,2,5,0);
                    if(result==122)continue; // Table grew between the size query and read.
                    if(result!=0)throw new InvalidOperationException("无法核实调试端口归属。");
                    var rows=new List<TcpRow>();var count=Marshal.ReadInt32(buffer);
                    for(int i=0;i<count;i++) {
                        var row=IntPtr.Add(buffer,4+i*24);
                        rows.Add(new TcpRow {state=Marshal.ReadInt32(row),localAddress=new IPAddress((long)(uint)Marshal.ReadInt32(row,4)),
                            localPort=(int)(ushort)IPAddress.NetworkToHostOrder((short)Marshal.ReadInt32(row,8)),
                            remoteAddress=new IPAddress((long)(uint)Marshal.ReadInt32(row,12)),
                            remotePort=(int)(ushort)IPAddress.NetworkToHostOrder((short)Marshal.ReadInt32(row,16)),pid=Marshal.ReadInt32(row,20)});
                    }
                    return rows.ToArray();
                } finally {Marshal.FreeHGlobal(buffer);}
            }
            throw new InvalidOperationException("调试端口列表持续变化，请重试。");
        }
        internal static string CommandLine(int pid) {
            using(var search=new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId="+pid)) {
                search.Options.Timeout=TimeSpan.FromSeconds(2);
                using(var rows=search.Get()) foreach(ManagementObject row in rows) using(row) return row["CommandLine"] as string;
            }
            return null;
        }
        internal static int DebugPort(string commandLine) {
            var matches=Regex.Matches(commandLine??"","(?:^|[\\s\"])--remote-debugging-port(?==|[\\s\"]|$)(?:=([^\\s\"]*))?");
            if(matches.Count>1)throw new ConnectionFailureException("debug-unavailable","启动参数包含多个调试端口。","port-arguments-ambiguous");
            int port;
            if(matches.Count==0||!int.TryParse(matches[0].Groups[1].Value,NumberStyles.None,CultureInfo.InvariantCulture,out port)||port<1||port>65535)
                throw new ConnectionFailureException("debug-unavailable","无法从所选桌宠启动参数确认调试端口。","port-arguments-unavailable");
            return port;
        }
        internal static int DebugPortFor(int pid,HashSet<int> tree,Func<int,string> commandLine,Func<int,bool> isBrowser) {
            var host=CandidatePort(pid,commandLine);
            if(host.HasValue)return host.Value;
            // Elevated hosts can have no readable command line while their WebView2
            // children remain readable. A candidate still needs TCP ownership proof.
            var ports=new HashSet<int>();
            foreach(var child in tree.Where(child=>child!=pid&&isBrowser(child))) {
                var port=CandidatePort(child,commandLine);
                if(port.HasValue)ports.Add(port.Value);
            }
            if(ports.Count!=1)throw new ConnectionFailureException("debug-unavailable",
                ports.Count==0?"无法从所选桌宠及其 WebView2 启动参数确认调试端口。":"所选桌宠的 WebView2 调试端口不唯一。",
                ports.Count==0?"port-arguments-unavailable":"port-arguments-ambiguous");
            return ports.Single();
        }
        static int? CandidatePort(int pid,Func<int,string> commandLine) {
            try {return DebugPort(commandLine(pid));}
            catch(ConnectionFailureException error) {
                if(error.Reason!="port-arguments-unavailable")throw;
                return null;
            }
            catch(ManagementException) {return null;}
            catch(UnauthorizedAccessException) {return null;}
        }
        internal static bool OwnsConnection(IEnumerable<TcpRow> rows,HashSet<int> tree,int port,int clientPort) {
            return rows.Any(row=>row.state==5&&row.localAddress.Equals(IPAddress.Loopback)&&row.remoteAddress.Equals(IPAddress.Loopback)&&
                row.localPort==port&&row.remotePort==clientPort&&tree.Contains(row.pid));
        }
        internal static bool ProbePort(int port,HashSet<int> tree) {
            return ProbePort(port,()=>tree);
        }
        static bool ProbePort(int port,Func<HashSet<int>> tree,bool diagnose=false) {
            using(var client=new TcpClient(AddressFamily.InterNetwork)) {
                var connect=client.ConnectAsync(IPAddress.Loopback,port);
                if(!connect.Wait(1000)) {
                    if(diagnose)throw new InvalidOperationException("本机调试端口连接超时（端口 "+port+"）。");
                    return false;
                }
                var clientPort=((IPEndPoint)client.Client.LocalEndPoint).Port;
                if(WaitForOwner(port,clientPort,ReadTcpRows,tree,System.Threading.Thread.Sleep))return true;
                if(!diagnose)return false;
                var conflict=ForeignServer(ReadTcpRows(),tree(),port);
                if(conflict!=null)throw new InvalidOperationException(ServerConflict(port,conflict));
                throw new InvalidOperationException("未取得可核实的服务端连接记录（端口 "+port+"）。");
            }
        }
        static TcpRow ForeignServer(IEnumerable<TcpRow> rows,HashSet<int> tree,int port) {
            return rows.FirstOrDefault(row=>(row.state==2||row.state==5)&&row.localPort==port&&
                (!row.localAddress.Equals(IPAddress.Loopback)||!tree.Contains(row.pid)));
        }
        static string ServerConflict(int port,TcpRow row) {
            return "系统 TCP 记录与所选桌宠不匹配（端口 "+port+"，进程 "+row.pid+"，状态 "+row.state+"，"+
                (row.localAddress.Equals(IPAddress.Loopback)?"回环地址":"非回环地址")+"）。";
        }
        internal static bool WaitForOwner(int port,int clientPort,Func<TcpRow[]> read,Func<HashSet<int>> tree,Action<int> delay) {
            for(int attempt=0;attempt<5;attempt++) {
                // Read rows before revalidating held process identities: if a PID
                // in these rows is a replacement, its old handle is already dead.
                var rows=read();
                var currentTree=tree();
                if(OwnsConnection(rows,currentTree,port,clientPort))return true;
                if(attempt<4)delay(20);
            }
            return false;
        }
        internal static int[] ListenerPorts(IEnumerable<TcpRow> rows,HashSet<int> tree) {
            return rows.Where(row=>row.state==2&&row.localAddress.Equals(IPAddress.Loopback)&&tree.Contains(row.pid))
                .Select(row=>row.localPort).Distinct().ToArray();
        }
        internal static int ResolvePort(Func<int> candidate,Func<int,bool> probe,Func<int[]> listeners=null,Func<int,bool> endpoint=null) {
            int fallback;
            try {
                try {fallback=candidate();}
                catch(ConnectionFailureException error) {
                    if(error.Reason!="port-arguments-unavailable"||listeners==null||endpoint==null)throw;
                    var accepted=new List<int>();
                    foreach(var port in listeners().Distinct()) {
                        try {
                            Platform.CheckListeners(port,true);
                            if(probe(port)&&endpoint(port)&&probe(port))accepted.Add(port);
                        } catch { } // A closed or non-CDP listener is not a usable candidate.
                    }
                    if(accepted.Count!=1)throw new ConnectionFailureException("debug-unavailable",
                        accepted.Count==0?"未找到通过桌宠连接验证的调试端口。":"存在多个通过桌宠连接验证的调试端口。",
                        accepted.Count==0?"port-listeners-unverified":"port-listeners-ambiguous");
                    return accepted[0];
                }
                Platform.CheckListeners(fallback,true);
                if(!probe(fallback))throw new InvalidOperationException("未能核实调试端口的服务端进程归属。");
            } catch(Exception error) {
                var failure=error as ConnectionFailureException;
                throw new ConnectionFailureException("debug-unavailable","所选桌宠调试入口验证失败："+error.Message,
                    failure==null?"port-ownership-failed":failure.Reason);
            }
            return fallback;
        }
        internal static int AvailablePort() {
            var listener=new TcpListener(IPAddress.Loopback,0);
            try {listener.Start();return ((IPEndPoint)listener.LocalEndpoint).Port;}finally {listener.Stop();}
        }
    }
}
