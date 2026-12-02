using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Tappo {
    internal sealed class StartupConfigurationException : Exception {
        public StartupConfigurationException(Exception inner) : base("桌宠启动诊断保存失败，已停止后台。请检查 runtime/ 的写入权限后再启动。",inner) { }
    }
    internal static class Platform {
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern IntPtr OpenProcess(int access,bool inherit,int processId);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool QueryFullProcessImageName(IntPtr process,int flags,StringBuilder path,ref int size);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);
        internal static string ProcessPath(int processId) {
            var handle=OpenProcess(0x1000,false,processId); // Query limited information, including elevated pets.
            if(handle==IntPtr.Zero)return null;
            try {var path=new StringBuilder(32768);int size=path.Capacity;return QueryFullProcessImageName(handle,0,path,ref size)?path.ToString():null;}
            finally {CloseHandle(handle);}
        }
        internal static bool MatchRunningApp(string app,string[] paths) {
            if(paths.Length==0)return false;
            if(paths.Any(string.IsNullOrWhiteSpace)||paths.Count(p=>string.Equals(Path.GetFullPath(app),Path.GetFullPath(p),StringComparison.OrdinalIgnoreCase))>1)
                throw new ConnectionFailureException("app-mismatch","无法确认唯一的所选桌宠实例，请检查所选程序及进程权限。");
            return paths.Any(p=>string.Equals(Path.GetFullPath(app),Path.GetFullPath(p),StringComparison.OrdinalIgnoreCase));
        }
        internal static bool CheckRunningApp(string app) {
            var processes=Process.GetProcessesByName("WuwaTappo");
            try {return MatchRunningProcesses(app,processes,ProcessPath);}
            finally {foreach(var process in processes)process.Dispose();}
        }
        internal static bool MatchRunningProcesses(string app,Process[] processes,Func<int,string> readPath) {
            var paths=new List<string>();
            foreach(var process in processes) {
                var path=readPath(process.Id);
                if(path==null) {
                    // A process may exit between enumeration and querying its image path.
                    // Unknown live processes must still fail the ownership check.
                    try {if(process.HasExited)continue;}
                    catch(InvalidOperationException) { }
                    catch(System.ComponentModel.Win32Exception) { }
                }
                paths.Add(path);
            }
            return MatchRunningApp(app,paths.ToArray());
        }
        internal static ProcessStartInfo AppStartInfo(string app,bool debug,int port=19222) {
            var info=new ProcessStartInfo(app) {WorkingDirectory=Path.GetDirectoryName(app),UseShellExecute=false,WindowStyle=ProcessWindowStyle.Hidden};
            // WebView2 reads this host command-line switch for every environment.
            // The pet does not enable CDP from the environment variable alone.
            // Preserve user environment options. Host switches are processed last,
            // so only our debug address and port override conflicting user switches.
            if(debug) info.Arguments="--edge-webview-switches=\"--remote-debugging-address=127.0.0.1 --remote-debugging-port="+port+"\"";
            return info;
        }
        internal static void SaveStartupRecord(Action persist) {
            try {persist();} catch(Exception error) {throw new StartupConfigurationException(error);}
        }
        public static string Executable { get { return System.Reflection.Assembly.GetExecutingAssembly().Location; } }
        public static bool Administrator { get { using(var identity=WindowsIdentity.GetCurrent()) return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator); } }
        public static bool ValidPath(string path) {
            if(string.IsNullOrWhiteSpace(path)||!Path.IsPathRooted(path)||Path.GetPathRoot(path).Length<=1||
                !string.Equals(Path.GetFileName(path),"WuwaTappo.exe",StringComparison.OrdinalIgnoreCase)||!File.Exists(path)) return false;
            try { var info=FileVersionInfo.GetVersionInfo(path); return info.ProductName=="Wuwa Tappo"&&info.FileDescription=="Wuwa Tappo"; } catch { return false; }
        }
        public static string InstallExecutable(string location) {
            if(string.IsNullOrWhiteSpace(location)) return null;
            var path=Environment.ExpandEnvironmentVariables(location.Trim().Trim('"','\''));
            return Path.IsPathRooted(path)&&Path.GetPathRoot(path).Length>1?Path.Combine(path,"WuwaTappo.exe"):null;
        }
        static IEnumerable<string> Candidates(RuntimeStore store) {
            Settings saved=null; try { var path=Path.Combine(store.Root,"config.local.json"); if(File.Exists(path)) saved=Json.Decode<Settings>(RuntimeStore.ReadText(path)); } catch { }
            if(saved!=null) yield return saved.appPath;
            foreach(var process in Process.GetProcessesByName("WuwaTappo")) {
                string path=null; using(process) { path=ProcessPath(process.Id); }
                if(path!=null) yield return path;
            }
            foreach(var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine}) foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32}) {
                using(var root=RegistryKey.OpenBaseKey(hive,view)) {
                    using(var key=root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\WuwaTappo.exe"))
                        if(key!=null) yield return key.GetValue("") as string;
                    using(var uninstall=root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall")) {
                        if(uninstall==null) continue;
                        foreach(var child in uninstall.GetSubKeyNames()) using(var key=uninstall.OpenSubKey(child)) {
                            if(key==null||!Regex.IsMatch(key.GetValue("DisplayName","") as string??"",@"wuwa\s*tappo",RegexOptions.IgnoreCase)) continue;
                            yield return InstallExecutable(key.GetValue("InstallLocation") as string);
                            var icon=key.GetValue("DisplayIcon") as string;
                            if(!string.IsNullOrEmpty(icon)) yield return icon.Split(',')[0].Trim('"');
                        }
                    }
                }
            }
            yield return Path.Combine(store.Root,"WuwaTappo.exe"); yield return Path.Combine(store.Root,@"WuwaTappo\WuwaTappo.exe");
            foreach(var root in new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs")}) {
                if(string.IsNullOrEmpty(root)) continue;
                yield return Path.Combine(root,@"WuwaTappo\WuwaTappo.exe"); yield return Path.Combine(root,@"Wuwa Tappo\WuwaTappo.exe");
                yield return Path.Combine(root,@"WuwaTappoGlobal\WuwaTappo.exe");
            }
        }
        public static string Discover(RuntimeStore store,Func<string,bool> available=null) {
            if(store.InstanceId!=null&&available==null) {var saved=Instances.SavedPath(store.Root);return ValidPath(saved)?saved:null;}
            foreach(var candidate in Candidates(store).Where(p=>!string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase))
                try { if(ValidPath(candidate)&&(available==null||available(candidate))) return Path.GetFullPath(candidate); } catch { }
            return null;
        }
        public static void SavePath(RuntimeStore store,string path,bool retainInstance=false,string initialHistoryId=null) {
            if(!ValidPath(path)) throw new InvalidOperationException("请选择 Wuwa Tappo 安装目录中的 WuwaTappo.exe；文件不存在或应用标识不匹配。");
            var settings=Instances.ReadSettings(store.Root)??new Settings();
            var previous=settings.appPath;
            if(!retainInstance&&store.InstanceId!=null&&Instances.Key(path)!=store.InstanceId)throw new InvalidOperationException("此窗口绑定的桌宠不可更换，请连接另一个桌宠。");
            if(previous!=null&&Instances.Key(previous)!=Instances.Key(path)&&store.Exists("pending.json"))
                throw new InvalidOperationException("请先核对当前桌宠的待确认操作，再切换程序。也可连接另一个桌宠。" );
            if(retainInstance&&previous!=null&&Instances.Key(previous)!=Instances.Key(path)&&settings.claimHistoryId==null)
                settings.claimHistoryId=initialHistoryId??Instances.Key(previous);
            if(previous==null)settings.claimHistoryId=settings.claimHistoryId??initialHistoryId;
            settings.appPath=Path.GetFullPath(path);
            RuntimeStore.AtomicWrite(Path.Combine(store.Root,"config.local.json"),settings);
        }
        public static string LoadPath(RuntimeStore store) {
            var path=Path.Combine(store.Root,"config.local.json");
            if(!File.Exists(path)) throw new InvalidOperationException("请先在控制面板选择桌宠程序。");
            var settings=Json.Decode<Settings>(RuntimeStore.ReadText(path));
            if(settings==null||!ValidPath(settings.appPath)) throw new InvalidOperationException("桌宠路径无效，请重新选择程序。");
            return settings.appPath;
        }
        public static void CheckListeners(int port=19222,bool allowMissing=false) {
            var endpoints=IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(p=>p.Port==port).ToArray();
            if(endpoints.Length==0&&!allowMissing) throw new ConnectionFailureException("debug-unavailable","调试入口不存在");
            if(endpoints.Any(p=>!IPAddress.IsLoopback(p.Address))) throw new InvalidOperationException("调试端口并非仅限本机，已停止。");
        }
        public static async Task EnsureDebugSession(RuntimeStore store,string app,bool allowRestart=false) {
            var running=CheckRunningApp(app);
            if(running) {
                try {Instances.PortFor(app);return;}
                catch(ConnectionFailureException error) {
                    if(!allowRestart||store.Exists("pending.json")||error.Reason!="port-listeners-unverified")throw;
                }
                if(!Administrator)throw new InvalidOperationException("重新启动桌宠连接需要管理员权限。");
                await CloseOwnedWindow(app).ConfigureAwait(false);
            }
            if(!Administrator) throw new InvalidOperationException("启动桌宠连接需要管理员权限。");
            var port=Instances.AvailablePort();
            var record=new Dictionary<string,object>{{"startedAt",DateTimeOffset.UtcNow.ToString("o")},{"argumentSource","host-command-line"},{"port",port}};
            SaveStartupRecord(()=>store.Write("debug-startup-session.json",record));
            try {
                using(var child=Process.Start(AppStartInfo(app,true,port))) {
                    if(child==null) throw new InvalidOperationException("桌宠启动失败。");
                    record["launched"]=true; record["processId"]=child.Id;
                }
                var until=RuntimeStore.Now+25000;
                while(true) {
                    try { if(Instances.PortFor(app)!=port) throw new InvalidOperationException("调试端口归属不匹配。"); await AppClient.LocalGet("/json/version",1000,port).ConfigureAwait(false); record["debugReady"]=true; break; }
                    catch(Exception error) { record["lastCheckError"]=error.Message;if(RuntimeStore.Now>=until) throw new InvalidOperationException("桌宠连接未就绪，请检查桌宠状态。",error); }
                    await Task.Delay(400).ConfigureAwait(false);
                }
            } catch(Exception error) {record["error"]=error.Message;throw;}
            finally {
                record["finishedAt"]=DateTimeOffset.UtcNow.ToString("o");
                SaveStartupRecord(()=>store.Write("debug-startup-session.json",record));
            }
        }
        static async Task CloseOwnedWindow(string app) {
            var processes=Process.GetProcessesByName("WuwaTappo");
            try {
                var matches=processes.Where(process=>string.Equals(ProcessPath(process.Id),app,StringComparison.OrdinalIgnoreCase)).ToArray();
                if(matches.Length!=1||!CheckRunningApp(app))
                    throw new ConnectionFailureException("app-mismatch","无法确认唯一的所选桌宠进程，未发送退出请求。");
                using(var identity=ProcessIdentity.Open(matches[0].Id)) {
                    if(identity==null||!string.Equals(identity.Path,app,StringComparison.OrdinalIgnoreCase)||!identity.Alive||!matches[0].CloseMainWindow())
                        throw new ConnectionFailureException("debug-unavailable","无法正常关闭所选桌宠，未强制结束进程。");
                    for(int index=0;index<30&&identity.Alive;index++)await Task.Delay(400).ConfigureAwait(false);
                    if(identity.Alive||CheckRunningApp(app))
                        throw new ConnectionFailureException("debug-unavailable","所选桌宠未正常退出，未重新启动。");
                }
            } finally {foreach(var process in processes)process.Dispose();}
        }
        public static async Task ClosePet(IAppClient client,string app) {
            if(client==null) throw new InvalidOperationException("无法连接桌宠，请手动退出。");
            var port=Instances.PortFor(app);
            try { await client.Quit().ConfigureAwait(false); } catch { }
            for(int i=0;i<30;i++) {
                bool open=CheckRunningApp(app)||IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(p=>p.Port==port);
                if(!open) {
                    return;
                }
                await Task.Delay(400).ConfigureAwait(false);
            }
            throw new InvalidOperationException("桌宠尚未退出，请手动关闭。");
        }
    }
}
