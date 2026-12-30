using System;

namespace Tappo {
    internal sealed class ConnectionFailureException : InvalidOperationException {
        public readonly string Kind;
        public readonly string Reason;
        public ConnectionFailureException(string kind,string message,string reason=null) : base(message) {Kind=kind;Reason=reason;}
    }
    internal sealed class MainWindowNotReadyException : TimeoutException {
        public MainWindowNotReadyException() : base("桌宠还未启动完成，请稍候。") {}
    }
    internal static class Connection {
        internal const string QueryAccountChanged="查询期间账号已变化";
        internal const string QueryFailed="服务器状态查询失败";
        // Only ordinary server reads use this presentation. Pending operations have their own guidance.
        internal static string QueryFailure(string stage,string operation,string connectionFailure,string errorType,int httpStatus,string reason=null) {
            if(stage!="query"||operation!="读取服务器状态"||connectionFailure!=null)return null;
            if(reason==QueryAccountChanged)return QueryAccountChanged;
            if(!string.IsNullOrWhiteSpace(reason)&&reason!=QueryFailed)return null;
            if(errorType=="AccountChanged"&&httpStatus==0)return QueryAccountChanged;
            if(httpStatus==401)return "身份验证失败，请检查桌宠登录状态";
            if(httpStatus==403)return "服务器拒绝了本次查询";
            if(httpStatus==429)return "请求过于频繁";
            if(httpStatus>=500&&httpStatus<=599)return "服务器暂时不可用";
            if(httpStatus>=400&&httpStatus<=499)return "服务器状态查询失败（HTTP "+httpStatus+"）";
            if(errorType=="TimeoutError"||errorType=="TimeoutException")return "服务器状态查询超时";
            if(errorType=="NetworkError")return "无法连接服务器";
            if(errorType=="Error"||errorType=="TypeError")return QueryFailed;
            return null;
        }
        public static string RetryMessage(string stage,string kind=null) {
            if(kind=="incompatible")return "暂不支持当前桌宠版本";
            if(kind=="main-not-ready")return "正在等待桌宠启动";
            if(kind!=null||stage=="connect")return "正在重新连接桌宠";
            if(stage=="rejected")return "暂时无法领取，稍后重试";
            if(stage=="local-save"||stage=="boost-save")return "次数未能保存，稍后重试";
            if(stage=="verify"||stage=="reward-verify"||stage=="reward-receipt")return "正在检查宝箱是否领取成功";
            if(stage=="boost-receipt")return "正在检查次数是否补充成功";
            return "暂时无法获取桌宠信息，稍后重试";
        }
        public static string Classify(Exception error) {
            while(error is ReadQueryException&&error.InnerException!=null) error=error.InnerException;
            var failure=error as ConnectionFailureException;
            return failure!=null?failure.Kind:error is MainWindowNotReadyException?"main-not-ready":"connection-failed";
        }
        public static string Hint(Status status,long now) {
            bool needsUserAction;
            return Hint(status,now,out needsUserAction);
        }
        public static string Hint(Status status,long now,out bool needsUserAction) {
            needsUserAction=true;
            if(status.connectionFailure=="app-mismatch") return "请确认所选程序路径和桌宠进程归属后重试。";
            if(status.connectionFailure=="incompatible") return "请检查助手是否有新版本。";
            needsUserAction=false;
            if(status.connected!=false&&status.state!=null&&status.state.locked) return status.state.deviceSleeping?"请在桌宠中激活当前设备。":"更新完成后自动继续。";
            if(status.disconnectedSince.HasValue) {
                if(status.connectionFailure=="debug-unavailable"&&now-status.disconnectedSince.Value>60000) {
                    needsUserAction=true;
                    return "暂时无法连接桌宠。请先停止运行，检查所选程序和连接权限后重试。";
                }
                return status.connectionFailure=="main-not-ready"&&now-status.disconnectedSince.Value>60000?
                    "桌宠还未启动完成，请稍候。":"正在重新连接桌宠";
            }
            return null;
        }
    }
}
