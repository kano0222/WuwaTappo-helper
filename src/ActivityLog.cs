using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Tappo {
    internal sealed class ActivityRecord : INotifyPropertyChanged {
        public DateTimeOffset at,loggedAt;
        public string message,operationId;
        public string Module {get;set;}
        public bool confirming,resolvesPending;
        bool accountSync;
        public bool error;
        public string Level {get {return error?"WARN":"INFO";}}
        internal static string FormatTime(DateTime local) {return local.ToString("MM-dd HH:mm:ss");}
        public string Time {get {return FormatTime(at.LocalDateTime);}}
        public event PropertyChangedEventHandler PropertyChanged;
        internal void RefreshLanguage() {
            if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs(null));
        }
        public string ModuleLabel {get {return "["+UiText.Get(Module)+"]";}}
        internal bool SetAccountSync(bool syncing) {
            syncing=syncing&&confirming&&message.EndsWith(" · 确认中",StringComparison.Ordinal);
            if(accountSync==syncing)return false;
            accountSync=syncing;
            if(PropertyChanged!=null) {
                PropertyChanged(this,new PropertyChangedEventArgs("Message"));
                PropertyChanged(this,new PropertyChangedEventArgs("Line"));
            }
            return true;
        }
        public string Message {get {return UiText.Display(accountSync?
            message.Substring(0,message.Length-"确认中".Length)+"奖励已到账，等待账号同步":message);}}
        public System.Windows.Media.Brush Marker {get {return error?System.Windows.Media.Brushes.IndianRed:
            confirming||Module=="次数补充"?System.Windows.Media.Brushes.Peru:
            Module=="领取核验"?System.Windows.Media.Brushes.SeaGreen:System.Windows.Media.Brushes.DarkGray;}}
        public string Line { get {return at.ToLocalTime().ToString("MM-dd HH:mm:ss")+"    "+Message.Replace('\r',' ').Replace('\n',' ');} }
    }
    // Keep the UI to user-facing messages; technical diagnostics remain in the log file.
    internal sealed class ActivityLog {
        readonly string path;
        readonly int capacity;
        long length=-1;DateTime written;
        public List<ActivityRecord> Recent=new List<ActivityRecord>();
        public string ReadError;
        public ActivityLog(string path,int capacity=3) {this.path=path;this.capacity=capacity;}
        internal bool NeedsRead() {
            var info=new FileInfo(path);
            return ReadError!=null||(info.Exists?info.Length!=length||info.LastWriteTimeUtc!=written:
                length!=-1||Directory.Exists(path));
        }
        internal sealed class ReadResult {
            internal List<ActivityRecord> records;
            internal string error;
            internal long length;
            internal DateTime written;
        }
        public void Refresh() {Publish(Read());}
        internal bool Publish(ReadResult snapshot) {
            if(snapshot==null)return false;
            if(snapshot.records!=null)Recent=snapshot.records;
            ReadError=snapshot.error;
            if(ReadError==null) {length=snapshot.length;written=snapshot.written;}
            return true;
        }
        internal ReadResult Read() {
            try {
                var info=new FileInfo(path);
                if(!info.Exists) {
                    if(Directory.Exists(path))return Failure("日志暂时无法读取：日志路径是文件夹。");
                    return length==-1&&Recent.Count==0&&ReadError==null?null:
                        new ReadResult {records=new List<ActivityRecord>(),length=-1};
                }
                if(info.Length==length&&info.LastWriteTimeUtc==written&&ReadError==null)return null;
                var recent=new List<ActivityRecord>();
                var seenClaims=new HashSet<string>();
                bool pendingResolved=false;
                foreach(var row in Rows(path)) {
                    ActivityRecord record;
                    try {record=Parse(row);}catch {continue;}
                    if(record==null)continue;
                    // Confirmation is appended later but the activity keeps the original claim time.
                    if(recent.Count==capacity&&record.loggedAt<=recent[capacity-1].at)break;
                    if(!string.IsNullOrEmpty(record.operationId)&&!seenClaims.Add(record.operationId))continue;
                    if(record.resolvesPending)pendingResolved=true;
                    if(record.confirming&&pendingResolved)record.message=record.message.Replace("确认中","结果未确认");
                    int index=recent.FindIndex(item=>item.at<record.at);
                    recent.Insert(index<0?recent.Count:index,record);
                    if(recent.Count>capacity)recent.RemoveAt(capacity);
                }
                return new ReadResult {records=recent,length=info.Length,written=info.LastWriteTimeUtc};
            } catch(Exception error) {
                if(!(error is IOException)&&!(error is UnauthorizedAccessException))throw;
                return Failure("日志暂时无法读取："+error.Message);
            }
        }
        ReadResult Failure(string error) {return error==ReadError?null:new ReadResult {error=error};}
        static string Field(Dictionary<string,object> ev,string key) {object value;return ev.TryGetValue(key,out value)&&value!=null?Convert.ToString(value):null;}
        internal static ActivityRecord Parse(string row) {
            var ev=Json.Decode<Dictionary<string,object>>(row);var name=Field(ev,"event");string text=null;bool error=false;
            var reason=Field(ev,"message");var stage=Field(ev,"stage");var kind=Field(ev,"errorType");
            bool confirming=name=="claim-received"||name=="claim-pair-slot"&&Field(ev,"outcome")=="success";
            bool claim=confirming||name=="claim-confirmed";
            bool synthesis=name!=null&&name.StartsWith("synthesis-",StringComparison.Ordinal);
            var operationId=claim||synthesis?Field(ev,"operationId"):null;
            var side=claim?Field(ev,"side"):null;
            if(name=="started")text="后台已连接";
            else if(name=="program-selected")text="已更改桌宠程序位置";
            else if(name=="mode-selected")text="模式已切换为"+(Field(ev,"mode")=="brute"?"暴力模式":Field(ev,"mode")=="clicker"?"连点器模式":"人类模式");
            else if(name=="reserve-target-selected")text="储备目标已改为 "+Convert.ToInt32(ev["target"]).ToString("N0")+" 次";
            else if(name=="clicker-rate-selected")text="补充速度已改为 "+Convert.ToInt32(ev["rate"]).ToString("N0")+" 次/秒";
            else if(claim&&(side=="left"||side=="right")&&(!confirming||!string.IsNullOrEmpty(operationId)))
                text="已领取"+(side=="left"?"宝箱一":"宝箱二")+(confirming?" · 确认中":" · 消耗 1,000 次");
            else if(name=="boost-confirmed")text="已补充 "+ev["delta"]+" 次";
            else if(name=="synthesis-started")text="开始升阶合成";
            else if(name=="synthesis-confirmed")text="升阶合成已确认";
            else if(name=="synthesis-rejected") {error=true;text="服务端拒绝本次合成";}
            else if(name=="synthesis-skipped")text="合成条件已变化";
            else if(name=="synthesis-unconfirmed") {error=true;text="合成结果未确认，已保留记录并暂停";}
            else if(name=="synthesis-preflight-failed") {error=true;text="未能复核合成库存";}
            else if(name=="synthesis-observation-failed") {error=true;text="未能读取原合成回执";}
            else if(name=="synthesis-refresh-failed") {error=true;text="合成已入账，原版背包刷新失败";}
            else if(name=="boost-recovered") {
                var after=ev.ContainsKey("after")?Json.Convert<Snapshot>(ev["after"]):null;
                text=after!=null&&after.boostOverwritten?"本次补数被旧上报覆盖，按最新计数继续":"已补充 "+ev["delta"]+" 次";
            }
            else if(name=="manual-paused")text="手动停止运行";
            else if(name=="manual-resumed")text="手动恢复运行";
            else if(name=="paused-on-error") {error=true;text="异常暂停："+(reason??"旧记录未保存具体原因");}
            else if(name=="stopped-on-error") {error=true;text="后台异常退出："+(reason??"旧记录未保存具体原因");}
            else if(name=="cleanup-needs-attention") {error=true;text="停止后需要检查桌宠："+(reason??"旧记录未保存具体原因");}
            else if(name=="pending-resolved")text=Field(ev,"disabledUpgrade")==bool.TrueString
                ?"已归档合成记录，已关闭自动升阶合成":"已保留记录，未重发上次操作";
            else if(name=="read-query-retry") {
                error=true;text=Connection.RetryMessage(stage,Field(ev,"connectionFailure"));
                var operation=Field(ev,"operation");
                if(!string.IsNullOrWhiteSpace(reason))text+="："+reason;
                else if(!string.IsNullOrWhiteSpace(operation))text+="（"+operation+"）";
            }
            else if(name=="operation-state"&&!string.IsNullOrEmpty(kind)) {
                error=true;text=stage=="local-save"?"计数保存失败，正在重试":stage=="request"?"领取结果尚未确认，正在核对":stage=="verify"?"领取结果查询失败，正在重试":"领取结果仍在核对中";
            }
            else if(name=="read-query-recovered")text="状态查询已恢复";
            else if(name=="connection-restored")text="桌宠连接已恢复";
            else if(name=="app-version-validated")text="已校验桌宠 "+ev["version"]+" 接口";
            else if(name=="boost-overwritten")text="本次补数被旧上报覆盖，按最新计数继续";
            if(text==null)return null;
            var loggedAt=DateTimeOffset.Parse(Field(ev,"at"));var at=loggedAt;
            long receivedAt;
            if((claim||synthesis)&&long.TryParse(Field(ev,"receivedAt"),out receivedAt)&&receivedAt>0&&receivedAt<=loggedAt.ToUnixTimeMilliseconds())
                at=DateTimeOffset.FromUnixTimeMilliseconds(receivedAt);
            var resolvedAction=name=="pending-resolved"?Field(ev,"action"):null;
            var module=resolvedAction=="boost"?"次数补充":SynthesisPlan.IsPendingKind(resolvedAction)||synthesis?"合成":claim||name=="pending-resolved"?"领取核验":
                name.StartsWith("boost-",StringComparison.Ordinal)?"次数补充":
                name.StartsWith("read-query-",StringComparison.Ordinal)||name=="connection-restored"?"桌宠连接":"运行控制";
            return new ActivityRecord {at=at,loggedAt=loggedAt,message=text,Module=module,error=error,operationId=operationId,
                confirming=confirming,resolvesPending=name=="pending-resolved"};
        }
        static IEnumerable<string> Rows(string path) {
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                long position=stream.Length;var block=new byte[4096];var row=new List<byte>();
                while(position>0) {
                    var count=(int)Math.Min(position,block.Length);position-=count;stream.Position=position;
                    int read=0,n;while(read<count&&(n=stream.Read(block,read,count-read))>0)read+=n;
                    for(int i=read-1;i>=0;i--) {
                        if(block[i]==10) {
                            if(row.Count>0) {row.Reverse();yield return Encoding.UTF8.GetString(row.ToArray()).TrimEnd('\r');row.Clear();}
                        } else row.Add(block[i]);
                    }
                }
                if(row.Count>0) {row.Reverse();yield return Encoding.UTF8.GetString(row.ToArray()).TrimStart('\uFEFF').TrimEnd('\r');}
            }
        }
    }
}
