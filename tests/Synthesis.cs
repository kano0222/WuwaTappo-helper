using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Tappo {
    internal static class SynthesisChecks {
        static int checks;
        static void Check(bool value,string message) {if(!value)throw new Exception(message);checks++;}
        sealed class Client : FakeClient,ISynthesisClient {
            internal int prepared,sent,observed;
            internal Func<string,SynthesisPlan> prepare=account=>PlanFor(account,1);
            internal Func<Journal,SynthesisResult> send,observe;
            public Task<SynthesisPlan> PrepareSynthesis(string accountKey) {prepared++;return Task.FromResult(prepare(accountKey));}
            public Task<SynthesisResult> SendSynthesis(Journal journal) {sent++;return Task.FromResult(send(journal));}
            public Task<SynthesisResult> ObserveSynthesis(Journal journal) {observed++;return Task.FromResult(observe==null?null:observe(journal));}
            public Task RefreshSynthesis(string accountKey) {return Task.FromResult(0);}
        }
        static SynthesisPlan PlanFor(string account,long material) {
            return new SynthesisPlan {accountKey=account,kind=SynthesisPlan.Upgrade,category="emote",rarity="rare",highestRarity="epic",
                materials=Enumerable.Repeat(material,10).ToArray(),quantities=new Dictionary<string,long>{{material.ToString(),11}}};
        }
        static SynthesisResult Success(Journal journal) {
            return new SynthesisResult {operationId=journal.id,accountKey=journal.before.accountKey,outcome="confirmed",receivedAt=RuntimeStore.Now,
                reward=new RewardDetails {assetId=42,assetName="emote_fixture",assetType="emote",rarity="epic"}};
        }
        static RuntimeStore Store(string root,string name,bool upgrade=true) {
            var store=new RuntimeStore(Path.Combine(root,name));
            store.Write("preferences.json",new Preference {mode=Preference.UnifiedMode,autoUpgradeSynthesis=upgrade});
            return store;
        }
        static void RunWorker(RuntimeStore store,FakeClient client,int loops=2,bool unresolved=false,Action<Worker,int> onDelay=null,
            int leftInMs=120000,Func<Task<IAppClient>> reconnect=null,int rightInMs=120000) {
            long time=RuntimeStore.Now;
            client.State.time=time;client.State.left=time+leftInMs;client.State.right=time+rightInMs;client.State.appVersion="1.0.6";
            Worker worker=null;int calls=0;
            worker=new Worker(store,()=>Task.FromResult<IAppClient>(client),_=>Task.FromResult(0),ms=>{
                time+=ms;client.State.time=time;
                if(onDelay!=null)onDelay(worker,calls);
                if(++calls>=loops)worker.RequestDisconnect();
                return Task.FromResult(0);
            },()=>time,reconnect:reconnect);
            var code=worker.Run().GetAwaiter().GetResult();
            Check(code==(unresolved?1:0)&&(!unresolved||worker.Status.paused&&worker.Status.recoveryStage=="synthesis-receipt"),
                Path.GetFileName(store.Root)+" synthesis worker stopped unexpectedly: "+worker.Status.fault);
        }
        internal static int Run() {
            checks=0;
            var root=Path.Combine(Path.GetTempPath(),"tappo-synthesis-tests-"+Guid.NewGuid().ToString("N"));
            try {
                var cn=new AppProfile {version="1.0.6",environment="cn-cn-prod",commonPath="/assets/index-xsA2MGQ8.js"};
                var global=new AppProfile {version="1.0.6",environment="global-global-prod",commonPath="/assets/index-0FdLwWnc.js"};
                Check(AppClient.IsSynthesisProfileSupported(cn)&&AppClient.IsSynthesisProfileSupported(global),
                    "verified 1.0.6 profiles did not share the upgrade path");
                global.version="1.0.7";
                Check(!AppClient.IsSynthesisProfileSupported(global),"old bundle accepted for a new version");
                global.commonPath="/assets/index-BGymtiA_.js";
                cn.version="1.0.7";cn.commonPath="/assets/index-BgjmWemv.js";
                Check(AppClient.IsSynthesisProfileSupported(cn)&&AppClient.IsSynthesisProfileSupported(global),
                    "verified 1.0.7 profiles did not share the upgrade path");
                global.version="1.0.8";
                Check(!AppClient.IsSynthesisProfileSupported(global),"unknown version enabled automatic upgrade");
                cn.commonPath=global.commonPath;
                Check(!AppClient.IsSynthesisProfileSupported(cn),"mismatched regional bundle enabled automatic upgrade");

                var disabled=Store(root,"legacy",false);
                disabled.Write("preferences.json",new {mode="clicker",autoSameTierSynthesis=true});
                var off=new Client();RunWorker(disabled,off);
                Check(off.prepared==0&&!disabled.Exists("pending.json"),"default-off instance with old preferences prepared a synthesis");
                var gated=Store(root,"no-sender");RunWorker(gated,new FakeClient());
                Check(!gated.Exists("pending.json"),"instance without a synthesis sender created a journal");
                var store=Store(root,"upgrade");
                var client=new Client();
                client.State.available=1000;
                client.prepare=account=>client.sent<2?PlanFor(account,1):null;
                client.send=journal=>{
                    var pending=store.Read<Journal>("pending.json");
                    Check(pending.id==journal.id&&pending.before.accountKey==journal.synthesis.accountKey&&pending.action.kind==SynthesisPlan.Upgrade,
                        "send ran before the account-bound upgrade intent was saved");
                    return Success(journal);
                };
                RunWorker(store,client,4);
                var history=new ClaimHistory(store,null).Read();
                Check(client.sent==2&&client.prepared==3&&client.observed==0&&!store.Exists("pending.json")&&history.ChestTotal==0&&
                    history.receipts.Count()==2&&history.receipts.All(entry=>entry.source==SynthesisPlan.Upgrade),
                    "startup did not chain upgrades below the reserve until there was no candidate, or recorded them incorrectly");

                var events=Store(root,"events",false);
                var eventClient=new Client();
                eventClient.prepare=account=>eventClient.prepared==1?SynthesisPlan.Deferred:null;
                RunWorker(events,eventClient,70,onDelay:(worker,index)=>{
                    if(index==0) {
                        Check(eventClient.prepared==0,"disabled instance checked for candidates");
                        events.Write("preferences.json",new Preference {mode=Preference.UnifiedMode,autoUpgradeSynthesis=true});
                    }
                    if(index==1)Check(eventClient.prepared==1,"enabling did not trigger a candidate check");
                    if(index==2)Check(eventClient.prepared==2,"a temporary blocker consumed the check");
                    if(index==35) {
                        Check(eventClient.prepared==2,"no-candidate result was followed by periodic checks");
                        eventClient.Connected=false;
                    }
                },reconnect:()=>{eventClient.Connected=true;return Task.FromResult<IAppClient>(eventClient);});
                Check(eventClient.prepared==3&&eventClient.sent==0,"restoring the connection did not trigger exactly one more check");

                var offlinePreference=Store(root,"enabled-offline",false);
                var offlineClient=new Client {prepare=account=>null};
                RunWorker(offlinePreference,offlineClient,4,onDelay:(worker,index)=>{
                    if(index!=0)return;
                    offlineClient.Connected=false;
                    offlinePreference.Write("preferences.json",new Preference {mode=Preference.UnifiedMode,autoUpgradeSynthesis=true});
                },reconnect:()=>{
                    Check(offlineClient.prepared==0,"offline preference triggered a preflight before reconnecting");
                    offlineClient.Connected=true;
                    return Task.FromResult<IAppClient>(offlineClient);
                });
                Check(offlineClient.prepared==1&&offlineClient.sent==0,"offline preference did not trigger one check after reconnecting");

                var chest=Store(root,"chest-event");
                var chestClient=new Client {prepare=account=>null};
                chestClient.ClaimResult=()=>{
                    var after=Tests.Copy(chestClient.State);
                    after.available-=1000;after.consumed+=1000;after.left=after.time+120000;
                    return after;
                };
                RunWorker(chest,chestClient,10,onDelay:(worker,index)=>{
                    if(index==0)Check(chestClient.prepared==1,"startup candidate check did not run before the chest was due");
                },leftInMs:3000);
                Check(chestClient.Claims==1&&chestClient.prepared==2&&chestClient.sent==0,
                    "confirmed single chest did not trigger exactly one check");

                var pair=Store(root,"pair-event");
                var pairClient=new Client {prepare=account=>null};
                var pairCalls=new List<string>();
                pairClient.PairResult=(journal,command)=>{
                    pairCalls.Add(command);
                    Check(pairClient.prepared==1,"synthesis checked between the two chest operations");
                    var result=new PairResult {operationId=journal.id,accountKey=journal.before.accountKey};
                    if(command!="observe") {
                        var slot=command=="left"?journal.left:journal.right;
                        result.outcome="success";
                        result.slot=new PairSlot {id=slot.id,outcome="success",assetId=42,cost=1000,clickNum=4000,applied=true,
                            sentAt=pairClient.State.time,receivedAt=pairClient.State.time,
                            reward=new RewardDetails {assetName=command,assetType="emote",rarity="rare"}};
                        result.bagBefore=new Dictionary<string,long>{{"42",3}};
                    } else {
                        var state=pairClient.State=Tests.Copy(pairClient.State);
                        state.left=state.right=state.time+120000;state.available=0;state.consumed=4000;
                        result.outcome="confirmed";result.state=state;
                        result.server=new ServerState {accountKey=state.accountKey,total=4000,consumed=4000,left=state.left,right=state.right};
                    }
                    return result;
                };
                RunWorker(pair,pairClient,10,leftInMs:3000,rightInMs:3000);
                Check(string.Join(",",pairCalls)=="left,right,observe"&&pairClient.prepared==2&&
                    new ClaimHistory(pair,null).Read().ChestTotal==2,
                    "confirmed pair did not trigger one unified check");

                var scoped=Store(root,"unknown");
                var sender=new Client {send=journal=>{throw new TimeoutException("simulated lost synthesis response");}};
                RunWorker(scoped,sender,unresolved:true);
                var original=scoped.Read<Journal>("pending.json");
                Check(sender.sent==1&&original.synthesisReceipt==null&&sender.Boosts==0&&sender.Claims==0,"ambiguous send did not preserve its journal");
                var disconnected=new Client {SnapshotTask=()=>{throw new IOException("simulated unavailable snapshot");}};
                RunWorker(scoped,disconnected,1,unresolved:true,onDelay:(worker,index)=>{
                    Check(worker.Status.running&&!worker.Status.recovering&&worker.Status.fault!=null,
                        "a restarted worker unable to query the original synthesis hides manual confirmation");
                });
                var other=new Client {observe=Success};
                other.State.accountKey="another-account";other.State.available=0;
                RunWorker(scoped,other,unresolved:true);
                Check(other.prepared==0&&other.sent==0&&other.observed==0&&other.Boosts==0&&scoped.Read<Journal>("pending.json").id==original.id,
                    "different account resumed or attributed an unknown synthesis");
                var observer=new Client {observe=Success,prepare=account=>null};RunWorker(scoped,observer);
                Check(observer.sent==0&&observer.observed==1&&!scoped.Exists("pending.json")&&
                    new ClaimHistory(scoped,null).Read().receipts.Single().operationId==original.id,
                    "recovery did not use the original receipt without sending");

                var manual=Store(root,"manual");
                var manualClient=new Client {send=journal=>null};
                manualClient.observe=journal=>new SynthesisResult {operationId=journal.id,accountKey=journal.before.accountKey,
                    outcome=manualClient.observed==1?"pending":"unknown"};
                manualClient.ClaimResult=()=>{
                    var after=Tests.Copy(manualClient.State);
                    after.available-=1000;after.consumed+=1000;after.left=after.time+120000;
                    return after;
                };
                RunWorker(manual,manualClient,9,onDelay:(worker,index)=>{
                    if(index==1) {
                        Check(worker.Status.recovering,"an in-flight original receipt was treated as unconfirmable");
                        manual.Write("control.json",new Command {id="too-early",action="reset",
                            pendingHash=manual.PendingHash(),targetSession=worker.Status.identity.session});
                    }
                    if(index==2)Check(manual.Exists("pending.json")&&worker.Status.resetError!=null,
                        "manual confirmation discarded an operation under active verification");
                    if(index==6) {
                        Check(manualClient.observed==2&&!worker.Status.recovering&&worker.Status.paused&&worker.Status.fault!=null,
                            "an unknown receipt did not move to manual confirmation");
                        manual.Write("control.json",new Command {id="resolve",action="reset",
                            pendingHash=manual.PendingHash(),targetSession=worker.Status.identity.session});
                    }
                },leftInMs:3500);
                var resolved=manual.Read<Preference>("preferences.json");
                Check(!resolved.autoUpgradeSynthesis&&!manual.Exists("pending.json")&&
                    manualClient.sent==1&&Directory.GetFiles(manual.FilePath("history"),"*.resolution.json").Length==1,
                    "manual reset did not archive the journal and keep synthesis disabled");
                Check(manualClient.Claims==1&&manualClient.Boosts==1&&
                    new ClaimHistory(manual,null).Read().ChestTotal==1,
                    "normal operations did not resume after archiving the unknown synthesis");
                Check(new ClaimHistory(manual,null).Read().receipts.All(entry=>entry.source!=SynthesisPlan.Upgrade),
                    "manual archive inferred a synthesis reward");

                var offline=Store(root,"offline-resolution");
                RunWorker(offline,new Client {send=journal=>null},1,unresolved:true);
                var archive=offline.ResolvePending(offline.PendingHash());
                Check(offline.Exists(archive)&&!offline.Exists("pending.json")&&
                    !offline.Read<Preference>("preferences.json").autoUpgradeSynthesis,
                    "offline reset did not archive the original operation and disable upgrades");

                var resolution=ActivityLog.Parse(File.ReadAllLines(offline.FilePath("events.jsonl")).Last());
                Check(resolution.Module=="合成"&&resolution.message.Contains("已关闭自动升阶合成"),"synthesis archive hid its settings change");

                var protectedStore=Store(root,"protect");
                var protectedClient=new Client();
                protectedClient.prepare=account=>{
                    var invalid=PlanFor(account,3);
                    invalid.quantities["3"]=10;
                    return invalid;
                };
                RunWorker(protectedStore,protectedClient);
                Check(protectedClient.prepared==1&&protectedClient.sent==0&&!protectedStore.Exists("pending.json"),"affecting the last copy was allowed");

                var setback=Store(root,"commit");
                var retainingHistory=new ClaimHistory(setback,null);
                File.WriteAllText(retainingHistory.FullPath,"{}");
                var receipts=new Client {send=Success};
                RunWorker(setback,receipts,1,unresolved:true);
                var durable=setback.Read<Journal>("pending.json");
                Check(durable!=null&&durable.synthesisReceipt!=null,"failed history write discarded the success receipt");
                File.Delete(retainingHistory.FullPath);
                var disconnectedSender=new FakeClient();disconnectedSender.State.accountKey="new-account";
                RunWorker(setback,disconnectedSender);
                Check(retainingHistory.Read().receipts.Single().operationId==durable.id&&!setback.Exists("pending.json"),
                    "durable original receipt could not complete after switching accounts");
                return checks;
            } finally {if(Directory.Exists(root))Directory.Delete(root,true);}
        }
    }
}
