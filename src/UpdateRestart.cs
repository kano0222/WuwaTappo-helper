using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Tappo {
    internal static partial class UpdateInstaller {
        const string RestartVariable="TAPPO_UPDATE_RESTART",RestoreVariable="TAPPO_UPDATE_RESTORE_ERROR_MODE";
        const uint FailCriticalErrors=1;
        [DllImport("kernel32.dll")] static extern uint GetErrorMode();
        [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
        static readonly object launchLock=new object();

        static Process StartDirect(string path,string arguments,string directory,string ticket) {
            var start=new ProcessStartInfo(path,arguments) {UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=directory};
            if(ticket!=null)start.EnvironmentVariables[RestartVariable]=ticket;
            // Protect the loader before Main. Restore the caller immediately and the child on entry.
            lock(launchLock) {
                uint mode=GetErrorMode();
                if((mode&FailCriticalErrors)!=0)return Process.Start(start);
                start.EnvironmentVariables[RestoreVariable]="1";
                SetErrorMode(mode|FailCriticalErrors);
                try {return Process.Start(start);}
                finally {SetErrorMode(mode);}
            }
        }

        internal static string TakeRestartTicket() {
            if(Environment.GetEnvironmentVariable(RestoreVariable)=="1") {
                Environment.SetEnvironmentVariable(RestoreVariable,null);
                SetErrorMode(GetErrorMode()&~FailCriticalErrors);
            }
            var ticket=Environment.GetEnvironmentVariable(RestartVariable);
            if(ticket==null)return null;
            Environment.SetEnvironmentVariable(RestartVariable,null);
            Guid id;
            return Guid.TryParseExact(ticket,"N",out id)?ticket:null;
        }

        static string SignalName(string ticket,bool existing) {
            return @"Local\TappoRestart-"+ticket+(existing?"-existing":"-ready");
        }

        internal static void ConfirmRestart(string ticket,bool existing=false) {
            if(ticket==null)return;
            // A slow but successful start must survive the updater's timeout.
            try {using(var signal=EventWaitHandle.OpenExisting(SignalName(ticket,existing)))signal.Set();}
            catch(WaitHandleCannotBeOpenedException) { }
            catch(UnauthorizedAccessException) { }
        }

        internal static bool Restart(string root,string stage,bool installed,Action<string,string> reportError,int timeoutMs=20000) {
            string ticket=Guid.NewGuid().ToString("N");
            int? pid=null,code=null;
            string outcome="failed";
            try {
                using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,SignalName(ticket,false)))
                using(var existing=new EventWaitHandle(false,EventResetMode.ManualReset,SignalName(ticket,true)))
                using(var process=StartDirect(Path.Combine(root,Files[0]),"",root,ticket)) {
                    if(process==null)throw new InvalidOperationException(UiText.Get("助手未能启动。"));
                    pid=process.Id;
                    UpdateEvidence.Record(root,stage,"restart","spawned",processId:pid);
                    ObserveRestart(process,root);
                    var clock=Stopwatch.StartNew();
                    var signals=new WaitHandle[]{ready,existing};
                    while(!process.HasExited) {
                        int remaining=timeoutMs-(int)clock.ElapsedMilliseconds;
                        if(remaining<=0||WaitHandle.WaitAny(signals,Math.Min(remaining,100))!=WaitHandle.WaitTimeout)break;
                    }
                    // Acknowledgement and exit may race, especially on an existing-window handoff.
                    if(process.HasExited)code=process.ExitCode;
                    if(code.GetValueOrDefault()==0&&ready.WaitOne(0))outcome="ready";
                    else if(code.GetValueOrDefault()==0&&existing.WaitOne(0))outcome="already-open";
                    else outcome=code.HasValue?"early-exit":"timeout";
                    UpdateEvidence.Record(root,stage,"restart",outcome,processId:pid,exitCode:code);
                    if(outcome=="ready"||outcome=="already-open")return true;
                }
            } catch(Exception error) {
                UpdateEvidence.Record(root,stage,"restart","failed",error,processId:pid);
            }
            string title=UiText.Get(installed?"更新已安装":"更新未完成");
            string message=outcome=="timeout"
                ?UiText.Get("助手可能还在启动。请先查看任务栏和托盘，确认助手已退出后再打开 WuwaTappoHelper.exe。")
                :UiText.Get("助手没有自动打开。请从原目录运行 WuwaTappoHelper.exe。");
            if(code.HasValue)message+="\n"+UiText.Format("退出码：0x{0}",unchecked((uint)code.Value).ToString("X8"));
            reportError(message,title);
            return false;
        }
    }
}
