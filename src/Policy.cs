using System;
using System.Linq;
using System.Threading.Tasks;

namespace Tappo {
    internal sealed class Plan { public string kind, side, reason; public int delta, delayMs; }
    internal static class Policy {
        public static readonly string[] Modes={"brute","clicker","human"};
        // Near-boundary requests can still receive 70006 despite the published timestamp.
        internal const int ClaimSafetyMarginMs=3000;
        public static Plan Choose(Snapshot s,string mode,bool boostDue,Func<double> random,int reserveTarget=2000,int clickerRate=100) {
            if(mode=="brute") {
                if(!Preference.ValidBruteTarget(reserveTarget)||!Preference.ValidBruteRate(clickerRate))throw new InvalidOperationException("暴力模式参数超出范围");
            } else {
                var effective=new Preference {mode=mode,reserveTarget=reserveTarget,clickerRate=clickerRate}.ForReplenishment();
                reserveTarget=effective.reserveTarget;clickerRate=effective.clickerRate;
            }
            return Choose(s,boostDue,reserveTarget,clickerRate);
        }
        internal static Plan Choose(Snapshot s,bool boostDue,int reserveTarget,int clickerRate) {
            if(s.deviceSleeping)return Wait("等待在桌宠中激活当前设备");
            if(!s.loggedIn||s.locked) return Wait("等待登录或更新完成");
            if(!new[]{s.available,s.cumulative,s.consumed}.All(v=>v.HasValue&&v>=0&&v<=9007199254740991L)) throw new InvalidOperationException("计数格式异常");
            if(!new[]{s.left,s.right}.All(v=>v.HasValue&&v>=0&&v<=9007199254740991L)) throw new InvalidOperationException("宝箱时间尚未就绪");
            if(s.claimBusy) return Wait("等待当前宝箱领取完成");
            var claimReady=ClaimSide(s.time,s.left,s.right);
            if(claimReady!=null&&s.available>=1000) return new Plan {kind="claim",side=claimReady};
            return ChooseBoost(s,boostDue,reserveTarget,clickerRate);
        }
        internal static string ClaimSide(long time,long? left,long? right) {
            if(left<=time-ClaimSafetyMarginMs)return "left";
            return right<=time-ClaimSafetyMarginMs?"right":null;
        }
        internal static Plan ChooseBoost(Snapshot s,bool boostDue,int reserveTarget,int clickerRate) {
            if(s.available<reserveTarget) {
                if(!boostDue) return Wait("按所选速率补充次数");
                return new Plan {kind="boost",delta=clickerRate,delayMs=1000};
            }
            return Wait("等待原有活跃计时及宝箱入口");
        }
        static Plan Wait(string reason) { return new Plan {kind="wait",reason=reason}; }
        public static bool BoostContextMatches(Snapshot before,Snapshot after) {
            return after.loggedIn&&!after.locked&&!after.claimBusy&&after.consumed==before.consumed&&after.left==before.left&&after.right==before.right;
        }
        public static bool BoostConfirmed(int delta,Snapshot before,Snapshot after) {
            return BoostContextMatches(before,after)&&after.cumulative.HasValue&&after.available.HasValue&&
                after.cumulative>=before.cumulative+delta&&after.available>=before.available+delta;
        }
        public static bool BoostOverwritten(int delta,Snapshot before,Snapshot after) {
            return before.cumulative.HasValue&&before.available.HasValue&&after.boostOverwritten&&BoostContextMatches(before,after)&&after.boostAppliedTotal==before.cumulative+delta&&
                after.boostReportTotal==before.cumulative&&after.cumulative==before.cumulative&&after.available==before.available&&
                after.serverTotal==before.cumulative&&after.local==0;
        }
        internal static bool UnchangedSlot(ServerState a,ServerState b,string side) {
            var previous=a.Slot(side);
            return b.Slot(side)==previous||(b.Slot(side)==0&&previous>0&&previous<=b.observedAt);
        }
        public static void Confirm(string side,Snapshot before,Snapshot after,ServerState a,ServerState b) {
            if(side!="left"&&side!="right") throw new InvalidOperationException("领取槽位无效");
            a.Validate(); b.Validate();
            var other=side=="left"?"right":"left";
            if(after.consumed!=before.consumed+1000||b.consumed!=a.consumed+1000||b.Slot(side)<=a.Slot(side)||
                after.Slot(side)!=b.Slot(side)||!UnchangedSlot(a,b,other)||
                after.Slot(other)!=(b.Slot(other)==a.Slot(other)?before.Slot(other):b.Slot(other))||after.claimBusy)
                throw new InvalidOperationException("领取结果未能按槽位确认，已暂停且不会自动重发");
        }
        internal static bool ClaimRejected(int code) {return code==70004||code==70005||code==70006;}
        internal static bool RejectionMatches(Snapshot before,Snapshot after,ServerState a,ServerState b,Journal journal=null) {
            a.Validate(); b.Validate();
            // Local cooldowns may still be at their original values or have synced to the server baseline.
            return after.consumed==before.consumed&&b.consumed==a.consumed&&b.left==a.left&&b.right==a.right&&
                (after.left==before.left||journal!=null&&journal.localLeftBefore.HasValue&&after.left==journal.localLeftBefore)&&
                (after.right==before.right||journal!=null&&journal.localRightBefore.HasValue&&after.right==journal.localRightBefore);
        }
        public static string ConfirmRejected(int code,Snapshot before,Snapshot after,ServerState a,ServerState b,Journal journal=null) {
            if(!ClaimRejected(code)||!RejectionMatches(before,after,a,b,journal))
                throw new InvalidOperationException("服务器拒绝后的状态仍不确定，保留记录且不自动重试");
            return code==70006?"服务器仍判定宝箱冷却中，已暂停；稍后可继续":code==70005?"服务器判定次数不足，已暂停":"服务器判定暂无可领取宝箱，已暂停";
        }
    }
    internal sealed class ChestClock {
        readonly Func<long> now;
        public ChestTimes Value=new ChestTimes(); public long NextPoll;
        public ChestClock(Func<long> now) { this.now=now; }
        public void Reset() { Value=new ChestTimes(); NextPoll=0; }
        public void Accept(ServerState s,long? observedAt=null) {
            if(!new[]{s.left,s.right}.All(v=>v.HasValue&&v>=0&&v<=9007199254740991L)) throw new InvalidOperationException("宝箱时间格式异常");
            var time=observedAt??now();
            Value=new ChestTimes {updatedAt=time,left=s.left,right=s.right}; NextPoll=time+30000;
        }
        public async Task Poll(Func<Task<ServerState>> read) {
            if(now()<NextPoll) return;
            try { Accept(await read()); } catch { Value.error="宝箱时间查询失败，等待重新同步"; }
            finally { NextPoll=now()+30000; }
        }
    }
}
