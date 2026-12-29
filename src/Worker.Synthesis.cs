using System;
using System.IO;
using System.Threading.Tasks;

namespace Tappo {
    internal sealed partial class Worker {
        long nextSynthesisObservation;
        bool autoUpgradeEnabled,synthesisCheckPending,synthesisNeedsServerSync;
        ISynthesisClient SynthesisClient {get{return ((DiagnosticClient)client).Synthesis;}}

        static bool SynthesisSessionReady(Snapshot snapshot) {
            return snapshot!=null&&snapshot.loggedIn&&!snapshot.locked&&!string.IsNullOrEmpty(snapshot.accountKey);
        }

        void UpdateSynthesisSchedule(Preference preference,Snapshot previous) {
            bool enabled=preference!=null&&preference.autoUpgradeSynthesis;
            if(!enabled) synthesisCheckPending=false;
            else if(!autoUpgradeEnabled||SynthesisSessionReady(Status.state)&&
                (Status.disconnectedSince.HasValue||!SynthesisSessionReady(previous)||previous.accountKey!=Status.state.accountKey||
                 previous.appVersion!=Status.state.appVersion)) RequestSynthesisCheck();
            autoUpgradeEnabled=enabled;
        }

        void RequestSynthesisCheck() {
            synthesisCheckPending=true;
            synthesisNeedsServerSync=false;
        }

        void LogSynthesis(string name,object detail) {
            try {store.Log(name,detail);}
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
        }

        async Task<bool> TrySynthesis(Plan action,Snapshot decision) {
            if(!autoUpgradeEnabled||!synthesisCheckPending||synthesisNeedsServerSync||action.kind=="claim"||
                !SynthesisSessionReady(decision)||decision.claimBusy)return false;
            var synthesis=SynthesisClient;
            if(synthesis==null)return false;
            SynthesisPlan selected;
            try {
                selected=await diagnostics.Call("prepare-synthesis",()=>synthesis.PrepareSynthesis(decision.accountKey)).ConfigureAwait(false);
            } catch(Exception error) {
                // Retry after the existing server sync succeeds, without delaying chest work.
                synthesisNeedsServerSync=true;
                LogSynthesis("synthesis-preflight-failed",new {errorType=error.GetType().Name});
                return false;
            }
            if(selected==SynthesisPlan.Deferred)return false;
            if(selected==null||!selected.ValidFor(decision.accountKey)) {
                synthesisCheckPending=false;
                return false;
            }
            var before=await ReadSnapshot().ConfigureAwait(false);
            var current=store.Read<Preference>("preferences.json");
            if(current==null||!current.autoUpgradeSynthesis||before.accountKey!=selected.accountKey||before.appVersion!=decision.appVersion||
                UpdateInstaller.Requested(AppDomain.CurrentDomain.BaseDirectory))return false;
            if(!SynthesisSessionReady(before)||before.claimBusy)return true;
            if(before.available>=1000) {
                var serverDue=clock.Value.updatedAt.HasValue&&Policy.ClaimSide(before.time,clock.Value.left,clock.Value.right)!=null;
                if(serverDue)return true;
                if(Policy.ClaimSide(before.time,before.left,before.right)!=null) {
                    // The local clock changed during selection. Wait for the normal server sync to arbitrate.
                    synthesisNeedsServerSync=true;
                    return true;
                }
            }
            var journal=store.Begin(new Plan {kind=selected.kind},before,null,selected);
            synthesisCheckPending=false;
            LogSynthesis("synthesis-started",new {operationId=journal.id,source=selected.kind});
            var result=await diagnostics.Call("send-synthesis",()=>synthesis.SendSynthesis(journal)).ConfigureAwait(false);
            if(!CompleteSynthesis(journal,result))PauseSynthesis(journal,checkingReceipt:result==null);
            else {
                if(result.outcome=="not-sent")RequestSynthesisCheck();
                await RefreshSynthesis(synthesis,result).ConfigureAwait(false);
            }
            return true;
        }

        async Task RefreshSynthesis(ISynthesisClient synthesis,SynthesisResult result) {
            if(result.outcome!="confirmed"||synthesis==null)return;
            try {await diagnostics.Call("refresh-synthesis",()=>synthesis.RefreshSynthesis(result.accountKey)).ConfigureAwait(false);}
            catch(Exception error) {LogSynthesis("synthesis-refresh-failed",new {operationId=result.operationId,errorType=error.GetType().Name});}
        }

        bool CompleteSynthesis(Journal journal,SynthesisResult result) {
            if(result==null||!result.Resolves(journal))return false;
            if(journal.synthesisReceipt==null) {
                journal.synthesisReceipt=result;
                store.Write("pending.json",journal);
            }
            var entry=SynthesisResult.PendingHarvest(journal);
            if(entry!=null)
                new ClaimHistory(store,Instances.SavedPath(store.Root)).Record(entry);
            store.ClearPending();
            Status.fault=null;Status.recovering=false;Status.recoveryStage=null;
            nextSynthesisObservation=0;
            if(entry!=null)RequestSynthesisCheck();
            var name=entry!=null?"synthesis-confirmed":result.outcome=="rejected"?"synthesis-rejected":"synthesis-skipped";
            LogSynthesis(name,new {operationId=journal.id,source=journal.action.kind,receivedAt=entry==null?(long?)null:entry.receivedAt,result.code});
            Publish(entry!=null?"合成结果已确认":result.outcome=="rejected"?"服务端拒绝本次合成":"合成条件已变化");
            return true;
        }

        void PauseSynthesis(Journal journal,bool otherAccount=false,bool checkingReceipt=false) {
            if(Status.recoveryStage!="synthesis-receipt")
                LogSynthesis("synthesis-unconfirmed",new {operationId=journal.id,source=journal.action.kind});
            Status.recovering=checkingReceipt;Status.recoveryStage="synthesis-receipt";
            Status.fault=otherAccount?"当前账号与待确认操作不一致，已保留记录。":PendingMessage(journal);
            Publish(Status.fault);
        }

        async Task RecoverSynthesis(Journal journal) {
            if(CompleteSynthesis(journal,journal.synthesisReceipt)) {
                await RefreshSynthesis(SynthesisClient,journal.synthesisReceipt).ConfigureAwait(false);
                return;
            }
            bool otherAccount=journal.before!=null&&Status.state.loggedIn&&Status.state.accountKey!=journal.before.accountKey;
            var synthesis=SynthesisClient;
            bool canObserve=journal.synthesisReceipt==null&&synthesis!=null&&!otherAccount&&Status.state.loggedIn&&!Status.state.locked&&
                journal.before!=null&&journal.synthesis!=null&&journal.synthesis.ValidFor(Status.state.accountKey)&&
                journal.before.operationId==journal.id&&journal.action.kind==journal.synthesis.kind;
            bool checkingReceipt=canObserve&&Status.recovering;
            if(canObserve&&now()>=nextSynthesisObservation) {
                nextSynthesisObservation=now()+5000;
                SynthesisResult result=null;
                try {result=await diagnostics.Call("observe-synthesis",()=>synthesis.ObserveSynthesis(journal)).ConfigureAwait(false);}
                catch(Exception error) {LogSynthesis("synthesis-observation-failed",new {operationId=journal.id,errorType=error.GetType().Name});}
                if(CompleteSynthesis(journal,result)) {
                    await RefreshSynthesis(synthesis,result).ConfigureAwait(false);
                    return;
                }
                checkingReceipt=result!=null&&result.outcome=="pending"&&result.operationId==journal.id&&
                    result.accountKey==journal.before.accountKey;
            }
            PauseSynthesis(journal,otherAccount,checkingReceipt);
        }

        void ResolveSynthesisOrArchive(string expectedHash) {
            var journal=store.Read<Journal>("pending.json");
            if(journal!=null&&journal.action!=null&&SynthesisPlan.IsPendingKind(journal.action.kind)) {
                if(string.IsNullOrEmpty(expectedHash)||store.PendingHash()!=expectedHash)
                    throw new InvalidOperationException("待确认记录已变化，请重新查看后再确认。");
                if(Status.recovering)
                    throw new InvalidOperationException("操作仍在确认中，请等待完成后再处理。");
                if(CompleteSynthesis(journal,journal.synthesisReceipt))return;
            }
            store.ResolvePending(expectedHash,now());
        }
    }
}
