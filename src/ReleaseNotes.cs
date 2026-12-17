using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Tappo {
    internal sealed class ReleaseNote { public string version,body,bodyEn,date; }
    internal sealed class ReleaseNotesRead { public string version; }
    internal sealed class ReleaseNotesUpgrade { public string from,to; public long completed; }
    internal sealed class ReleaseNotes : IDisposable {
        internal const string UpgradeFile="release-notes-upgrade.json";
        readonly string statePath;
        readonly bool unread;
        FileStream lease;
        public readonly string Version;
        public readonly ReleaseNote[] Entries;
        public readonly ReleaseNote[] History;
        ReleaseNotes(string path,FileStream lease,string version,ReleaseNote[] entries,ReleaseNote[] history,bool unread) {
            statePath=path;this.lease=lease;Version=version;Entries=entries;History=history;this.unread=unread;
        }
        internal static bool Valid(string version) {
            if(version==null||!Regex.IsMatch(version,@"^\d+\.\d+\.\d+(-beta\.[1-9]\d*)?$"))return false;
            var parts=version.Split('-');Version parsed;long beta;
            return System.Version.TryParse(parts[0],out parsed)&&(parts.Length==1||long.TryParse(parts[1].Substring(5),out beta));
        }
        internal static int Compare(string left,string right) {
            var a=left.Split('-');var b=right.Split('-');
            var result=Updates.ParseVersion(a[0]).CompareTo(Updates.ParseVersion(b[0]));
            if(result!=0)return result;
            if(a.Length==1)return b.Length==1?0:1;
            if(b.Length==1)return -1;
            return long.Parse(a[1].Substring(5)).CompareTo(long.Parse(b[1].Substring(5)));
        }
        static ReleaseNote[] HistoryThrough(IEnumerable<ReleaseNote> entries,string current) {
            if(!Valid(current))return new ReleaseNote[0]; // Development builds have no published release notes.
            var notes=entries.Where(n=>n!=null&&Valid(n.version)&&!string.IsNullOrWhiteSpace(n.body)&&Compare(n.version,current)<=0)
                .OrderByDescending(n=>n.version,Comparer<string>.Create(Compare)).ToArray();
            if(!notes.Any(n=>n.version==current))return new ReleaseNote[0];
            return notes;
        }
        static ReleaseNote[] Unread(ReleaseNote[] history,string current,string read,string previous) {
            if(history.Length==0||Valid(read)&&Compare(read,current)>=0)return new ReleaseNote[0];
            if(!Valid(previous)||Compare(previous,current)>=0)return history.Where(n=>n.version==current).ToArray();
            var lower=Valid(read)&&Compare(read,previous)>0?read:previous;
            bool stable=!previous.Contains("-beta.")&&!current.Contains("-beta.");
            return history.TakeWhile(n=>Compare(n.version,lower)>0)
                .Where(n=>!stable||!n.version.Contains("-beta.")).ToArray();
        }
        internal static ReleaseNote[] Select(IEnumerable<ReleaseNote> entries,string current,string read,string previous=null) {
            return Unread(HistoryThrough(entries,current),current,read,previous);
        }
        internal static ReleaseNotesUpgrade ReadUpgrade(RuntimeStore store) {
            try {return store.Read<ReleaseNotesUpgrade>(UpgradeFile);}
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
            catch(ArgumentException) { }
            catch(InvalidOperationException) { }
            return null;
        }
        internal static ReleaseNotes Open(string baseRoot,string current,ReleaseNote[] entries,bool manual=false) {
            var runtime=Path.Combine(baseRoot,"runtime");Directory.CreateDirectory(runtime);
            FileStream lease;
            try {lease=new FileStream(Path.Combine(runtime,"release-notes.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException){return null;} // Another panel is already showing the shared notice.
            try {
                var path=Path.Combine(runtime,"release-notes-read.json");ReleaseNotesRead state=null;
                if(File.Exists(path)) {
                    var text=RuntimeStore.ReadText(path);
                    try {state=Json.Decode<ReleaseNotesRead>(text);}
                    catch(ArgumentException) { }
                    catch(InvalidOperationException) { }
                }
                var history=HistoryThrough(entries,current);
                var upgrade=ReadUpgrade(new RuntimeStore(baseRoot));
                var unread=Unread(history,current,state==null?null:state.version,upgrade!=null&&upgrade.to==current?upgrade.from:null);
                var selected=manual?history:unread;
                if(selected.Length==0) {lease.Dispose();return null;}
                return new ReleaseNotes(path,lease,current,selected,history,unread.Length>0);
            } catch {lease.Dispose();throw;}
        }
        public void MarkRead() {
            if(unread)RuntimeStore.AtomicWrite(statePath,new ReleaseNotesRead {version=Version});
        }
        public void Dispose() {if(lease!=null){lease.Dispose();lease=null;}}
    }
}
