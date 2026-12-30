using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Tappo {
    internal sealed class PackageMismatchException : InvalidOperationException {
        internal PackageMismatchException(string message) : base(message) { }
    }
    internal sealed class InvalidUpdateFilesException : InvalidOperationException {
        internal InvalidUpdateFilesException(Exception inner) : base("更新文件已失效，请重新下载。",inner) { }
    }
    internal sealed class UpdatePlan { public string root,version; public Dictionary<string,string> hashes; }
    internal static partial class UpdateInstaller {
        internal const string PackageName="WuwaTappoHelper-win-x64.zip";
        internal static readonly string[] Files={"WuwaTappoHelper.exe","WuwaTappoHelper.exe.config","README.md","config.example.json","LICENSE"};
        const long MaxPackage=16*1024*1024,MaxExpanded=32*1024*1024;
        // The compiler erases this hook when the test-only implementation is absent.
        static partial void ObserveRestart(Process process,string root);
        static string Key(string root) {return Panel.InstanceKey(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar));}
        internal static string EventName(string root) {return "Local\\TappoUpdate-"+Key(root);}
        static string GateName(string root) {return "Local\\TappoUpdateGate-"+Key(root);}
        internal static bool Requested(string root) {
            try {using(var signal=EventWaitHandle.OpenExisting(EventName(root)))return signal.WaitOne(0);}
            catch(WaitHandleCannotBeOpenedException){return false;}
        }
        internal static bool Installing(string root) {
            using(var gate=new Mutex(false,GateName(root))) {
                bool owned=false;
                try {try {owned=gate.WaitOne(0);}catch(AbandonedMutexException){owned=true;}return !owned;}
                finally {if(owned)gate.ReleaseMutex();}
            }
        }
        internal static void ValidateAsset(ReleaseAsset asset,string tag) {
            if(asset==null||asset.state!="uploaded"||asset.name!=PackageName||asset.size<=0||asset.size>MaxPackage||
                asset.browser_download_url!="https://github.com/kano0222/WuwaTappo-helper/releases/download/"+tag+"/"+PackageName||
                asset.digest==null||!System.Text.RegularExpressions.Regex.IsMatch(asset.digest,@"^sha256:[a-fA-F0-9]{64}$"))
                throw new InvalidOperationException("更新包地址、大小或校验信息无效，请稍后重试。");
        }
        internal static string Hash(string file) {
            using(var sha=SHA256.Create())using(var input=File.OpenRead(file))return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();
        }
        internal static Task<string> Download(UpdateInfo info,string root,Action<int> progress,CancellationToken token) {
            return Download(info,root,progress,token,new HttpClientHandler());
        }
        internal static async Task<string> Download(UpdateInfo info,string root,Action<int> progress,CancellationToken token,HttpMessageHandler handler) {
            string stage=null,phase="validate-asset";int? httpStatus=null;
            try {
                if(info==null||!info.available)throw new InvalidOperationException("没有可下载的更新。");
                ValidateAsset(info.asset,"v"+info.version);
                phase="create-stage";
                stage=Path.Combine(Path.GetFullPath(root),"runtime","updates",Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                phase="download";
                UpdateEvidence.Record(root,stage,phase,"started");
                var zip=Path.Combine(stage,"package.zip");
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token))
                using(var http=new HttpClient(handler) {Timeout=TimeSpan.FromMinutes(5)}) {
                    deadline.CancelAfter(TimeSpan.FromMinutes(5));
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("WuwaTappoHelper/"+Updates.DisplayVersion);
                    using(var response=await http.GetAsync(info.asset.browser_download_url,HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false)) {
                        httpStatus=(int)response.StatusCode;
                        response.EnsureSuccessStatusCode();
                        if(response.Content.Headers.ContentLength.HasValue&&response.Content.Headers.ContentLength.Value!=info.asset.size)
                            throw new PackageMismatchException("更新包大小不匹配。");
                        using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using(var output=new FileStream(zip,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                            var buffer=new byte[8192];int count;long total=0;
                            while((count=await input.ReadAsync(buffer,0,buffer.Length,deadline.Token).ConfigureAwait(false))>0) {
                                total+=count;if(total>info.asset.size)throw new PackageMismatchException("更新包大小超出预期。");
                                await output.WriteAsync(buffer,0,count,deadline.Token).ConfigureAwait(false);
                                if(progress!=null)progress((int)(total*100/info.asset.size));
                            }
                            if(total!=info.asset.size)throw new PackageMismatchException("更新包下载不完整。");
                        }
                    }
                }
                token.ThrowIfCancellationRequested();
                phase="verify-download";
                if(!string.Equals(Hash(zip),info.asset.digest.Substring(7),StringComparison.OrdinalIgnoreCase))throw new PackageMismatchException("更新包校验失败，请重新下载。");
                phase="extract-and-validate";
                Prepare(zip,stage,root,info.version);
                phase="finish-staging";
                File.Delete(zip);
                UpdateEvidence.Record(root,stage,phase,"ready",httpStatus:httpStatus);
                return stage;
            } catch(Exception error) {
                UpdateEvidence.Record(root,stage,phase,token.IsCancellationRequested?"cancelled":"failed",error,httpStatus:httpStatus);
                if(stage!=null)try {Directory.Delete(stage,true);}catch { }
                throw;
            }
        }
        internal static void Prepare(string zip,string stage,string root,string version) {
            var payload=Path.Combine(stage,"payload");Directory.CreateDirectory(payload);
            var hashes=new Dictionary<string,string>(StringComparer.Ordinal);
            using(var archive=ZipFile.OpenRead(zip)) {
                long total=0;
                foreach(var entry in archive.Entries) {
                    if(!Files.Contains(entry.FullName)||hashes.ContainsKey(entry.FullName))throw new InvalidOperationException("更新包包含意外或重复文件。");
                    total+=entry.Length;if(entry.Length<=0||total>MaxExpanded)throw new InvalidOperationException("更新包解压大小异常。");
                    var target=Path.Combine(payload,entry.FullName);
                    using(var input=entry.Open())using(var output=File.Create(target)) {
                        var buffer=new byte[8192];int count;long copied=0;
                        while((count=input.Read(buffer,0,buffer.Length))>0) {copied+=count;if(copied>entry.Length)throw new InvalidOperationException("更新包解压大小异常。");output.Write(buffer,0,count);}
                        if(copied!=entry.Length)throw new InvalidOperationException("更新包文件不完整。");
                    }
                    hashes.Add(entry.FullName,Hash(target));
                }
            }
            if(hashes.Count!=Files.Length)throw new InvalidOperationException("更新包缺少必需文件。");
            if(AssemblyName.GetAssemblyName(Path.Combine(payload,Files[0])).Version.ToString(3)!=version)throw new InvalidOperationException("更新包版本不匹配。");
            RuntimeStore.AtomicWrite(Path.Combine(stage,"plan.json"),new UpdatePlan {root=Path.GetFullPath(root),version=version,hashes=hashes});
        }
        internal static UpdatePlan ValidatePlan(string stage) {
            try {return ReadPlan(stage);}
            catch(Exception error) {throw new InvalidUpdateFilesException(error);}
        }
        static UpdatePlan ReadPlan(string stage) {
            stage=Path.GetFullPath(stage);
            if(File.Exists(Path.Combine(stage,"completed")))throw new InvalidOperationException("更新已安装。");
            var plan=Json.Decode<UpdatePlan>(RuntimeStore.ReadText(Path.Combine(stage,"plan.json")));
            if(plan==null||plan.root==null||plan.hashes==null||plan.hashes.Count!=Files.Length)throw new InvalidOperationException("更新计划无效。");
            Updates.ParseVersion(plan.version);
            var parent=Path.GetDirectoryName(stage);
            if(!string.Equals(parent,Path.Combine(Path.GetFullPath(plan.root),"runtime","updates"),StringComparison.OrdinalIgnoreCase)||
                !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(stage),"^[a-f0-9]{32}$"))throw new InvalidOperationException("更新目录无效。");
            foreach(var name in Files)if(!plan.hashes.ContainsKey(name)||Hash(Path.Combine(stage,"payload",name))!=plan.hashes[name])throw new InvalidOperationException("已下载文件发生变化，请重新下载。");
            return plan;
        }
        // Before reading the plan, derive only the installation that owns this staging path.
        static string StageRoot(string stage) {
            try {
                var directory=new DirectoryInfo(Path.GetFullPath(stage));
                var updates=directory.Parent;
                if(!System.Text.RegularExpressions.Regex.IsMatch(directory.Name,"^[a-f0-9]{32}$")||
                    updates==null||!string.Equals(updates.Name,"updates",StringComparison.OrdinalIgnoreCase))return null;
                var runtime=updates.Parent;
                if(runtime!=null&&string.Equals(runtime.Name,"runtime",StringComparison.OrdinalIgnoreCase)&&runtime.Parent!=null)
                    return runtime.Parent.FullName;
            } catch(ArgumentException) { }
            catch(NotSupportedException) { }
            catch(IOException) { }
            return null;
        }
        internal static Process Launch(string stage) {
            var root=StageRoot(stage);var phase="validate-launch-plan";
            try {
                ValidatePlan(stage);
                var runner=Path.Combine(stage,"updater.exe");
                phase="copy-updater";
                File.Copy(Platform.Executable,runner,true);
                phase="copy-updater-config";
                try {File.Copy(Platform.Executable+".config",runner+".config",true);}
                catch(FileNotFoundException error) {
                    // The published config contains only the CLR startup declaration.
                    File.Delete(runner+".config");
                    UpdateEvidence.Record(root,stage,phase,"source-missing",error);
                }
                phase="start-updater";
                var process=StartDirect(runner,"--apply-update \""+stage+"\"",stage,null);
                if(process==null)throw new InvalidOperationException("更新程序未能启动，请重试。");
                UpdateEvidence.Record(root,stage,phase,"spawned",processId:process.Id);
                return process;
            } catch(Exception error) {
                UpdateEvidence.Record(root,stage,phase,"failed",error);
                throw;
            }
        }
        internal static List<RuntimeStore> Stores(string root) {
            var result=new List<RuntimeStore> {new RuntimeStore(root)};
            var instances=Path.Combine(root,"runtime","instances");
            if(Directory.Exists(instances))foreach(var path in Directory.GetDirectories(instances)) {
                var id=Path.GetFileName(path);
                if(System.Text.RegularExpressions.Regex.IsMatch(id,"^[a-fA-F0-9]{64}$"))result.Add(Instances.Open(root,id));
            }
            return result;
        }
        static bool PanelOpen(RuntimeStore store) {
            using(var gate=new Mutex(false,"Local\\TappoPanel-"+Panel.InstanceKey(store.Root))) {
                bool owned=false;
                try {try {owned=gate.WaitOne(0);}catch(AbandonedMutexException){owned=true;}return !owned;}
                finally {if(owned)gate.ReleaseMutex();}
            }
        }
        static bool ProcessesRunning(string root) {
            var exe=Path.Combine(root,Files[0]);
            var processes=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
            try {return ProcessesRunning(exe,processes,Platform.ProcessPath);}
            finally {foreach(var process in processes)process.Dispose();}
        }
        internal static bool ProcessesRunning(string exe,Process[] processes,Func<int,string> readPath) {
            foreach(var process in processes) {
                var path=readPath(process.Id);
                if(path==null) {
                    if(Platform.ConfirmedExited(process))continue;
                    throw new InvalidOperationException("无法核实助手进程归属，已停止更新。");
                }
                if(string.Equals(path,exe,StringComparison.OrdinalIgnoreCase))return true;
            }
            return false;
        }
        // Copy only distribution files. Backups remain available if rollback itself fails.
        internal static void Replace(string stage,Action<string,string> copy=null) {
            var plan=ValidatePlan(stage);var backup=Path.Combine(stage,"backup");string file=null,phase="backup";
            var existed=new HashSet<string>();var touched=new List<string>();
            if(copy==null)copy=(source,target)=>File.Copy(source,target,true);
            try {
                Directory.CreateDirectory(backup);
                foreach(var name in Files) {
                    file=name;
                    if(File.Exists(Path.Combine(plan.root,name))) {File.Copy(Path.Combine(plan.root,name),Path.Combine(backup,name),true);existed.Add(name);}
                }
                phase="replace";
                foreach(var name in Files) {file=name;touched.Add(name);copy(Path.Combine(stage,"payload",name),Path.Combine(plan.root,name));}
                phase="verify-installed";
                foreach(var name in Files) {
                    file=name;
                    if(Hash(Path.Combine(plan.root,name))!=plan.hashes[name])throw new IOException("更新后文件校验失败。");
                }
            } catch(Exception error) {
                UpdateEvidence.Record(plan.root,stage,phase,"failed",error,file);
                if(touched.Count==0)throw;
                var failures=new List<Exception> {error};
                foreach(var name in touched)try {
                    if(existed.Contains(name))File.Copy(Path.Combine(backup,name),Path.Combine(plan.root,name),true);
                    else File.Delete(Path.Combine(plan.root,name));
                } catch(Exception rollback) {
                    UpdateEvidence.Record(plan.root,stage,"rollback","failed",rollback,name);
                    failures.Add(rollback);
                }
                if(failures.Count>1)throw new AggregateException("恢复旧版未完成，备份保存在："+backup,failures);
                UpdateEvidence.Record(plan.root,stage,"rollback","restored");
                throw new IOException("更新失败，已恢复旧版。",error);
            }
        }
        internal static int Apply(string stage,Action<string,string> reportError=null) {
            if(reportError==null)reportError=(message,title)=>MessageBox.Show(message,title,MessageBoxButton.OK,MessageBoxImage.Error);
            UpdatePlan plan=null;bool reopen=false,installed=false;
            var root=StageRoot(stage);var phase="validate-apply-plan";int result=0;
            try {
                plan=ValidatePlan(stage);
                UiText.Language=AppearanceSettings.ReadInstalled(plan.root).language;
                phase="acquire-update-gate";
                using(var gate=new Mutex(false,GateName(plan.root))) {
                    bool owned=false;
                    try {
                        try {owned=gate.WaitOne(0);}catch(AbandonedMutexException){owned=true;}
                        if(!owned)throw new InvalidOperationException("另一个更新正在进行。");
                        phase="wait-for-exit";
                        using(var signal=new EventWaitHandle(false,EventResetMode.ManualReset,EventName(plan.root))) {
                            reopen=Stores(plan.root).Any(PanelOpen);
                            signal.Set();
                            UpdateEvidence.Record(root,stage,phase,"requested");
                            var until=DateTime.UtcNow.AddSeconds(100);
                            phase="verify-running-processes";
                            while(ProcessesRunning(plan.root)) {
                                if(DateTime.UtcNow>=until) {
                                    phase="wait-for-exit-timeout";
                                    throw new InvalidOperationException("助手仍有操作或窗口未退出，未替换文件。请等待操作结束后重试。");
                                }
                                Thread.Sleep(300);
                            }
                            phase="install";
                            UpdateEvidence.Record(root,stage,phase,"participants-exited");
                            try {Replace(stage);}catch(AggregateException){reopen=false;throw;}
                            installed=true;
                            phase="mark-completed";
                            File.WriteAllText(Path.Combine(stage,"completed"),"ok");
                            UpdateEvidence.Record(root,stage,phase,"completed");
                        }
                    } finally {if(owned)gate.ReleaseMutex();}
                }
            } catch(Exception error) {
                result=1;
                UpdateEvidence.Record(root,stage,phase,"aborted",error);
                reportError(UiText.Display(error.Message),UiText.Get("更新未完成"));
            }
            if(reopen&&!Restart(plan.root,stage,installed,reportError))result=1;
            return result;
        }
        internal static string Cleanup(string root) {
            string locked=null;
            var updates=Path.Combine(root,"runtime","updates");string[] stages;
            try {stages=Directory.Exists(updates)?Directory.GetDirectories(updates):new string[0];}
            catch(IOException){return null;}catch(UnauthorizedAccessException){return null;}
            foreach(var stage in stages)if(System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(stage),"^[a-f0-9]{32}$")&&File.Exists(Path.Combine(stage,"completed"))) {
                // Check before deleting anything: otherwise a locked runner could leave a directory without its completion marker.
                try {
                    if((File.GetAttributes(stage)&FileAttributes.ReparsePoint)!=0)continue;
                    // Older updaters already leave the real previous executable in a completed stage.
                    PreserveReleaseNotesUpgrade(root,stage,Updates.BuildVersion);
                    try {RemoveCompletedStage(stage);}
                    catch(IOException) {locked=stage;}
                }catch(IOException){ }catch(UnauthorizedAccessException){ }
            }
            return locked;
        }
        static void RemoveCompletedStage(string stage) {
            if(!File.Exists(Path.Combine(stage,"completed"))||(File.GetAttributes(stage)&FileAttributes.ReparsePoint)!=0)return;
            var runner=Path.Combine(stage,"updater.exe");
            if(File.Exists(runner))using(var unlocked=new FileStream(runner,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) { }
            Directory.Delete(stage,true);
        }
        // The updater keeps its image open until the new window acknowledges startup.
        internal static async Task CleanupWhenReleased(string stage) {
            for(int attempt=0;attempt<6;attempt++) {
                await Task.Delay(250<<attempt).ConfigureAwait(false);
                try {RemoveCompletedStage(stage);return;}
                catch(IOException) { }
                catch(UnauthorizedAccessException) {return;}
            }
        }
        internal static void PreserveReleaseNotesUpgrade(string root,string stage,string current) {
            var marker=Path.Combine(stage,"completed");
            if(!ReleaseNotes.Valid(current)||!File.Exists(marker))return;
            var backup=Path.Combine(stage,"backup",Files[0]);
            if(!File.Exists(backup))return;
            UpdatePlan plan;
            try {plan=Json.Decode<UpdatePlan>(RuntimeStore.ReadText(Path.Combine(stage,"plan.json")));}
            catch(ArgumentException) {return;}
            catch(InvalidOperationException) {return;}
            if(plan==null||plan.root==null||!string.Equals(plan.root.TrimEnd('\\','/'),root.TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase)||
                plan.version!=current.Split('-')[0])return;
            string numeric;
            try {numeric=AssemblyName.GetAssemblyName(backup).Version.ToString(3);}
            catch(BadImageFormatException) {return;}
            catch(System.Security.SecurityException) {return;}
            string previous;
            try {previous=FileVersionInfo.GetVersionInfo(backup).ProductVersion;}
            catch(System.ComponentModel.Win32Exception) {previous=null;}
            if(!ReleaseNotes.Valid(previous)||previous.Split('-')[0]!=numeric)previous=numeric;
            if(!ReleaseNotes.Valid(previous)||ReleaseNotes.Compare(previous,current)>=0)return;
            var store=new RuntimeStore(root);
            var known=ReleaseNotes.ReadUpgrade(store);
            var completed=File.GetLastWriteTimeUtc(marker).Ticks;
            if(known!=null&&known.to==current&&known.completed>=completed)return;
            store.Write(ReleaseNotes.UpgradeFile,new ReleaseNotesUpgrade {from=previous,to=current,completed=completed});
        }
    }
}
