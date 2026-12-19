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
        internal string reconnectKind,retryTitle,retryReason;
        internal int attempt;
        internal bool partialRetry;
        internal int? queryHttpStatus;
        internal bool automaticWait;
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
        public string Message {get {
            if(retryTitle!=null&&UiText.Language=="en")
                return UiText.Get(retryTitle)+": "+UiText.Display(retryReason);
            return UiText.Display(accountSync?
            message.Substring(0,message.Length-"确认中".Length)+"奖励已到账，等待账号同步":message);}}
        public System.Windows.Media.Brush Marker {get {return automaticWait?System.Windows.Media.Brushes.Peru:error?System.Windows.Media.Brushes.IndianRed:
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
        internal const int OverviewLimit=30;
        internal const int ScanLimit=1024;
        internal List<ActivityRecord> OverviewRows=new List<ActivityRecord>();
        public string ReadError;
        public ActivityLog(string path,int capacity=3) {this.path=path;this.capacity=capacity;}
        internal bool NeedsRead() {
            var info=new FileInfo(path);
            return ReadError!=null||(info.Exists?info.Length!=length||info.LastWriteTimeUtc!=written:
                length!=-1||Directory.Exists(path));
        }
        // The overview compacts consecutive retries only. Keep the original rows for search and export.
        static bool SameRetry(ActivityRecord newer,ActivityRecord older) {
            // A timeout and an unclassified failure may alternate in one run. Keep HTTP responses distinct.
            if(newer.queryHttpStatus.HasValue)
                return newer.queryHttpStatus==older.queryHttpStatus&&older.attempt>0&&newer.attempt==older.attempt+1;
            return newer.reconnectKind!=null&&newer.reconnectKind==older.reconnectKind&&newer.message==older.message&&
                (newer.attempt==0||older.attempt==0||newer.attempt==older.attempt+1);
        }
        static bool NeedsOlderRows(List<ActivityRecord> rows) {
            int groups=1;
            for(int i=1;i<rows.Count;i++)
                if(!SameRetry(rows[i-1],rows[i])&&++groups>=OverviewLimit)return false;
            return true;
        }
        internal static IEnumerable<ActivityRecord> Overview(IEnumerable<ActivityRecord> rows) {
            ActivityRecord latest=null,previous=null;
            int count=0;
            bool mixed=false;
            foreach(var row in rows) {
                if(latest!=null&&!SameRetry(previous,row)) {
                    yield return RetrySummary(latest,count,previous.partialRetry,mixed);
                    latest=null;
                }
                if(row.reconnectKind==null&&!row.queryHttpStatus.HasValue)yield return row;
                else if(latest==null) {latest=row;count=1;mixed=false;}
                else {count++;mixed|=row.message!=latest.message;}
                previous=row;
            }
            if(latest!=null)yield return RetrySummary(latest,count,previous.partialRetry,mixed);
        }
        static ActivityRecord RetrySummary(ActivityRecord row,int count,bool partial,bool mixed) {
            var waiting=row.reconnectKind=="main-not-ready"||
                (row.reconnectKind=="debug-unavailable"||row.reconnectKind=="")&&row.retryReason=="所选桌宠尚未运行。";
            var title=waiting?UiText.Get(row.reconnectKind=="main-not-ready"?"正在等待桌宠启动":"等待桌宠启动"):row.Message;
            if(mixed)title=UiText.Get("服务器状态查询异常");
            var automatic=row.queryHttpStatus.HasValue&&row.queryHttpStatus!=401&&row.queryHttpStatus!=403;
            return new ActivityRecord {at=row.at,loggedAt=row.loggedAt,Module=row.Module,error=row.error,automaticWait=waiting||automatic,
                message=partial?UiText.Format("{0} · 至少重试 {1} 次",title,count):
                    count==1?title:UiText.Format("{0} · 重试 {1} 次",title,count)};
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
            if(snapshot.records!=null) {
                OverviewRows=snapshot.records;
                Recent=OverviewRows.Count<=capacity?OverviewRows:OverviewRows.GetRange(0,capacity);
            }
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
                int limit=capacity;
                bool reachedStart=true,truncated=false;
                foreach(var row in Rows(path)) {
                    ActivityRecord record;
                    try {record=Parse(row);}catch {continue;}
                    if(record==null)continue;
                    // Confirmation is appended later but the activity keeps the original claim time.
                    if(recent.Count==limit&&record.loggedAt<=recent[limit-1].at) {
                        // Look beyond the log page only when retries crowd out the overview.
                        if(limit<OverviewLimit||limit>=ScanLimit||!NeedsOlderRows(recent)) {
                            reachedStart=false;
                            truncated=SameRetry(recent[limit-1],record);
                            break;
                        }
                        limit=Math.Min(limit*2,ScanLimit);
                    }
                    if(!string.IsNullOrEmpty(record.operationId)&&!seenClaims.Add(record.operationId))continue;
                    if(record.resolvesPending)pendingResolved=true;
                    if(record.confirming&&pendingResolved)record.message=record.message.Replace("确认中","结果未确认");
                    int index=recent.Count==0||recent[recent.Count-1].at>=record.at?-1:recent.FindIndex(item=>item.at<record.at);
                    recent.Insert(index<0?recent.Count:index,record);
                    if(recent.Count>limit)recent.RemoveAt(limit);
                }
                // attempt spans different causes. It can detect a missing prefix but cannot supply a group count.
                if(recent.Count>0) {
                    var oldest=recent[recent.Count-1];
                    oldest.partialRetry=truncated||reachedStart&&oldest.attempt>1;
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
            string reconnect=null,retryTitle=null;
            int? queryHttpStatus=null;
            int attempt=0;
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
            else if(name=="claim-review") {error=true;text="长时间未能确认宝箱领取结果。";}
            else if(name=="manual-paused")text="手动停止运行";
            else if(name=="manual-resumed")text="手动恢复运行";
            else if(name=="paused-on-error") {error=true;text="异常暂停："+(reason??"旧记录未保存具体原因");}
            else if(name=="stopped-on-error") {error=true;text="后台异常退出："+(reason??"旧记录未保存具体原因");}
            else if(name=="cleanup-needs-attention") {error=true;text="停止后需要检查桌宠："+(reason??"旧记录未保存具体原因");}
            else if(name=="pending-resolved")text=Field(ev,"disabledUpgrade")==bool.TrueString
                ?"已归档合成记录，已关闭自动升阶合成":"已保留记录，未重发上次操作";
            else if(name=="read-query-retry") {
                error=true;text=Connection.RetryMessage(stage,Field(ev,"connectionFailure"));
                if(stage=="connect"||Field(ev,"connectionFailure")!=null)reconnect=Field(ev,"connectionFailure")??"";
                var operation=Field(ev,"operation");
                int httpStatus;
                int.TryParse(Field(ev,"httpStatus"),out httpStatus);
                var query=Connection.QueryFailure(stage,operation,Field(ev,"connectionFailure"),kind,httpStatus,reason);
                if(query!=null) {
                    text=query;
                    if(query!=Connection.QueryAccountChanged)queryHttpStatus=httpStatus;
                }
                else if(!string.IsNullOrWhiteSpace(reason)) {retryTitle=text;text+="："+reason;}
                else if(!string.IsNullOrWhiteSpace(operation))text+="（"+operation+"）";
                if(reconnect!=null||query!=null)int.TryParse(Field(ev,"attempt"),out attempt);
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
            var module=resolvedAction=="boost"?"次数补充":SynthesisPlan.IsPendingKind(resolvedAction)||synthesis?"合成":claim||name=="claim-review"||name=="pending-resolved"?"领取核验":
                name.StartsWith("boost-",StringComparison.Ordinal)?"次数补充":
                name.StartsWith("read-query-",StringComparison.Ordinal)||name=="connection-restored"?"桌宠连接":"运行控制";
            return new ActivityRecord {at=at,loggedAt=loggedAt,reconnectKind=reconnect,queryHttpStatus=queryHttpStatus,attempt=attempt,retryTitle=retryTitle,retryReason=reason,message=text,Module=module,error=error,operationId=operationId,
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
