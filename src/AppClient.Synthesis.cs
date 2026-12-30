using System;
using System.Threading.Tasks;

namespace Tappo {
    internal sealed partial class AppClient : ISynthesisClient {
        internal bool SupportsAutoUpgradeSynthesis {
            get {return IsSynthesisProfileSupported(Profile);}
        }

        internal static bool IsSynthesisProfileSupported(AppProfile profile) {
            if(profile==null)return false;
            if(profile.version=="1.0.7")
                return profile.environment=="cn-cn-prod"&&profile.commonPath=="/assets/index-BgjmWemv.js"||
                       profile.environment=="global-global-prod"&&profile.commonPath=="/assets/index-BGymtiA_.js";
            return profile.version=="1.0.6"&&
                (profile.environment=="cn-cn-prod"&&profile.commonPath=="/assets/index-xsA2MGQ8.js"||
                 profile.environment=="global-global-prod"&&profile.commonPath=="/assets/index-0FdLwWnc.js");
        }

        string SynthesisScript(string name) {
            var source=Script(name,null).Replace("__SYNTHESIS_SESSION__",Resources.Text("bridge.synthesis-session.js"));
            foreach(var pair in Profile.exports)source=source.Replace("__"+pair.Key.ToUpperInvariant()+"__",Json.Encode(pair.Value));
            return source;
        }

        async Task<object> ReadSynthesis(string accountKey,bool describeMaterials) {
            await capabilities.Ensure().ConfigureAwait(false);
            if(!SupportsAutoUpgradeSynthesis)
                throw new InvalidOperationException("合成探测不支持此桌宠版本");
            return await Evaluate(SynthesisScript("synthesis-probe")
                .Replace("__EXPECTED_SYNTHESIS_ACCOUNT__",Json.Encode(accountKey))
                .Replace("__DESCRIBE_MATERIALS__",describeMaterials?"true":"false"),30000).ConfigureAwait(false);
        }

        internal Task<object> ProbeSynthesis(bool describeMaterials=false) {return ReadSynthesis(null,describeMaterials);}

        async Task<SynthesisPlan> ISynthesisClient.PrepareSynthesis(string accountKey) {
            var raw=await ReadSynthesis(accountKey,false).ConfigureAwait(false);
            if(Equals(raw,false))return SynthesisPlan.Deferred;
            return raw==null?null:Json.Convert<SynthesisPlan>(raw);
        }

        async Task<SynthesisResult> ISynthesisClient.SendSynthesis(Journal journal) {
            if(journal==null||journal.synthesis==null||journal.before==null||journal.action==null||
                string.IsNullOrEmpty(journal.id)||journal.before.operationId!=journal.id||
                journal.action.kind!=journal.synthesis.kind||!journal.synthesis.ValidFor(journal.before.accountKey))
                throw new InvalidOperationException("合成意图无效");
            await capabilities.Ensure().ConfigureAwait(false);
            if(!SupportsAutoUpgradeSynthesis)
                return new SynthesisResult {operationId=journal.id,accountKey=journal.before.accountKey,outcome="not-sent"};
            return Json.Convert<SynthesisResult>(await Evaluate(SynthesisScript("synthesis-send")
                .Replace("__SYNTHESIS_OPERATION__",Json.Encode(new {journal.id,plan=journal.synthesis})),30000).ConfigureAwait(false));
        }

        async Task<SynthesisResult> ISynthesisClient.ObserveSynthesis(Journal journal) {
            var id=Json.Encode(journal.id);
            return Json.Convert<SynthesisResult>(await Evaluate("(async()=>{"+StateSource()+
                "const tx=globalThis.__TAPPO_HELPER_SYNTHESIS__;if(!sameAccount()||locked()||accountKey!=="+
                Json.Encode(journal.before.accountKey)+"||tx?.id!=="+id+")return null;"+
                "return tx.busy?{...tx.result,outcome:'pending'}:tx.result;})()").ConfigureAwait(false));
        }

        async Task ISynthesisClient.RefreshSynthesis(string accountKey) {
            await Evaluate("(async()=>{"+StateSource()+"if(!sameAccount()||locked()||accountKey!=="+Json.Encode(accountKey)+
                ")return false;await bounded(window.__TAURI_INTERNALS__.invoke('plugin:event|emit',"+
                "{event:'cat-panel-action',payload:{type:'synthesis-success'}}),3000);return true;})()").ConfigureAwait(false);
        }
    }
}
