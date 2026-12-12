using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Tappo {
    internal sealed class UpdateEvent {
        public string at,version,stageId,phase,outcome,errorType,file;
        public int? hresult,nativeCode,httpStatus,processId,exitCode;
    }

    internal static class UpdateEvidence {
        internal const string FileName="update-diagnostics.json";
        const int Limit=64;

        // The installer has its own process and the download stage can be deleted on failure.
        internal static void Record(string root,string stage,string phase,string outcome,Exception error=null,
                                    string file=null,int? httpStatus=null,int? processId=null,int? exitCode=null) {
            if(root==null)return;
            try {
                using(var gate=new Mutex(false,UpdateInstaller.EventName(root)+"-diagnostics")) {
                    bool owned=false;
                    try {
                        try {owned=gate.WaitOne(250);}catch(AbandonedMutexException){owned=true;}
                        if(!owned)return;
                        var path=Path.Combine(root,"runtime",FileName);
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        UpdateEvent[] previous;
                        try {previous=Read(root);} catch {previous=new UpdateEvent[0];}
                        var cause=error==null?null:error.GetBaseException();
                        var win32=cause as Win32Exception;
                        var entry=new UpdateEvent {at=DateTimeOffset.UtcNow.ToString("o"),version=Updates.DisplayVersion,
                            stageId=stage==null?null:Path.GetFileName(stage),phase=phase,outcome=outcome,file=file,
                            errorType=cause==null?null:cause.GetType().Name,hresult=cause==null?(int?)null:cause.HResult,
                            nativeCode=win32==null?(int?)null:win32.NativeErrorCode,httpStatus=httpStatus,processId=processId,exitCode=exitCode};
                        RuntimeStore.AtomicWrite(path,previous.Skip(Math.Max(0,previous.Length-Limit+1)).Concat(new[]{entry}).ToArray());
                    } finally {if(owned)gate.ReleaseMutex();}
                }
            } catch { } // Diagnostics must never prevent an update or its recovery.
        }

        internal static UpdateEvent[] Read(string root) {
            var entries=DiagnosticSession.ReadBounded<UpdateEvent[]>(Path.Combine(root,"runtime",FileName))??new UpdateEvent[0];
            return entries.Skip(Math.Max(0,entries.Length-Limit)).Where(entry=>entry!=null).Select(entry=>{
                DateTimeOffset at;
                entry.at=DateTimeOffset.TryParse(entry.at,out at)?at.ToUniversalTime().ToString("o"):null;
                entry.version=DiagnosticSession.Label(entry.version);
                entry.stageId=Regex.IsMatch(entry.stageId??"", "^[a-f0-9]{32}$")?entry.stageId:null;
                entry.phase=DiagnosticSession.Label(entry.phase);
                entry.outcome=DiagnosticSession.Label(entry.outcome);
                entry.errorType=DiagnosticSession.Label(entry.errorType);
                entry.file=DiagnosticSession.Label(entry.file);
                return entry;
            }).ToArray();
        }
    }
}
