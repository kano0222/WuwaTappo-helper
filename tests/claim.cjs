// Transaction/recovery checks use an isolated fake app, never a desktop app or account.
const assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const transport=fs.readFileSync(path.join(__dirname,'../src/Bridge/claim-transport.js'),'utf8');
const source=fs.readFileSync(path.join(__dirname,'../src/Bridge/claim.js'),'utf8').replace('__CLAIM_TRANSPORT__',transport)
  .replace('__CLAIM_EVIDENCE__',fs.readFileSync(path.join(__dirname,'../src/Bridge/claim-evidence.js'),'utf8'));
const selection=fs.readFileSync(path.join(__dirname,'../src/Bridge/state.js'),'utf8').split('const claimClickNum=')[1];
const drain=async()=>{for(let i=0;i<25;i++)await Promise.resolve()};
function fixture(kind='success',side='left',quiet=false,receiptFields={}){
  let time=5000,calls=0,reads=0,applies=0,folds=0,saves=0,local=0,release,bagReads=0,emits=0;
  const startingLocal=['cumulative-lag','server-poor','report-before','old-report','report-after'].includes(kind)?15:0;
  let persistedLocal=local=startingLocal;
  let server={total_click_count:3000,total_click_consume:1000,left_treasure_chest:3000,right_treasure_chest:2000};
  const initial={...server},other=side==='left'?'right':'left';
  const store={isLoggedIn:true,serverClickSpend:0,userInfo:{cuid:'test',total_click_count:3000,total_click_consume:1000,left_treasure_chest:1000,right_treasure_chest:2000,appearance:'keep'},
    applyChestClickConsume(){folds++;throw Error('claim folded local clicks');},
    updateUserInfo(value){
      const debit=value.total_click_consume!==this.userInfo.total_click_consume;
      this.userInfo={...value};this.serverClickSpend=0;
      if(debit){applies++;if(kind==='bad-action')this.userInfo.total_click_consume--;}
      else if(kind==='bad-refresh')this.userInfo.total_click_count++;
    }};
  if(Object.keys(receiptFields).length)store.userInfo.left_treasure_chest=initial.left_treasure_chest;
  if(kind==='server-poor')store.userInfo.total_click_consume=server.total_click_consume=2010;
  if(kind==='query-ahead')store.userInfo.total_click_count=2900;
  if(kind==='spend-before')store.serverClickSpend=10;
  if(kind==='future')server[side+'_treasure_chest']=9000;
  if(['older-query-count','reported-query-count'].includes(kind))store.userInfo.total_click_count=3006;
  let context,toasts=0;
  const cooldowns=[];
  const report=total=>{server.total_click_count=total;store.userInfo.total_click_count=total;local=persistedLocal=0;};
  const takeSnapshot=()=>({time,loggedIn:store.isLoggedIn,accountKey:store.userInfo.cuid==='test'?'test-key':null,
    locked:kind==='locked',claimBusy:!!context?.__TAPPO_HELPER_TX__?.busy,available:store.userInfo.total_click_count+local-store.userInfo.total_click_consume-store.serverClickSpend,
    local,serverTotal:store.userInfo.total_click_count,reportedClickTotal:kind==='reported-query-count'?3006:null,
    cumulative:kind==='invalid-count'?NaN:store.userInfo.total_click_count+local,consumed:store.userInfo.total_click_consume,
    left:store.userInfo.left_treasure_chest,right:store.userInfo.right_treasure_chest});
  const consoleStub={warn(){}};
  const api={decode(value){if(value.code!==0)throw Object.assign(Error('business'),{code:value.code});return value.data},
    cookie:()=> 'test-token',toast(){toasts++},
    async bag(){bagReads++;
      if(kind==='bad-inventory')return {code:0,data:[{asset_id:123,quantity:null}]};
      if(kind==='bag-account'&&bagReads===2)store.userInfo.cuid='other';
      if(kind==='spend-before-sync'&&bagReads===2)store.serverClickSpend=10;
      if(kind==='bag-error'&&bagReads===2)throw Error('inventory temporarily unavailable');
      if(kind==='bag-preflight-error'&&bagReads===1)throw Error('inventory preflight unavailable');
      return {code:0,data:[{asset_id:123,quantity:5+(calls&&kind!=='bag-unchanged'&&!(kind==='bag-delayed'&&bagReads<4)?1:0),
        ...(kind==='bag-details'?{asset_name:'bag-item',asset_type:'emote',rarity:'rare'}:{})}]};
    },async open(payload){calls++;assert.deepEqual(JSON.parse(JSON.stringify(payload)),{place:side,click_num:kind==='reported-query-count'?3006:3000});
      if(kind==='reject-local'){store.userInfo[side+'_treasure_chest']=990000;return {code:70006};}
      if(kind.startsWith('reject'))return {code:Number(kind.slice(6))};
      if(kind==='long')await new Promise(r=>release=r);
      if(kind==='timeout')throw Error('request timeout');
      if(kind==='account')store.userInfo.cuid='other';
      if(kind==='counter-race')store.userInfo.total_click_consume+=1000;
      if(kind==='clicks')local+=5;
      if(kind==='report-before')report(3015);
      if(kind==='old-report')report(3000);
      if(kind==='spend')store.serverClickSpend=10;
      if(kind!=='unchanged')server={...server,total_click_consume:2000,[side+'_treasure_chest']:9000};
      if(kind==='cooldown-first')server.total_click_consume=1000;
      if(kind==='timeout-after-server')throw Error('response lost');
      if(kind==='other')server[other+'_treasure_chest']=9500;
      if(['expired-other','early-clear','local-change'].includes(kind))server[other+'_treasure_chest']=0;
      if(kind==='local-change')store.userInfo[other+'_treasure_chest']=12000;
      if(kind==='excess')server.total_click_consume=3000;
      if(kind==='server-regressed')server.total_click_count=2999;
      if(kind==='missing-time')server[side+'_treasure_chest']=null;
      const details=['missing-reward','bag-details'].includes(kind)?{}:{asset_name:'test-item',asset_type:'accessory',rarity_type:'uncommon'};
      return {code:0,data:{click_consume:kind==='bad-cost'?500:1000,asset_id:kind==='missing-asset-id'?0:123,...details,...receiptFields}};
    }};
  context=vm.createContext({store,api,console:consoleStub,takeSnapshot,AbortSignal,
    __TAPPO_HELPER_NATIVE_COOLDOWN__:{apply:(bound,cuid,slot,deadline)=>cooldowns.push([bound===store,cuid,slot,deadline,store.userInfo[slot+'_treasure_chest']])},
    localStorage:{getItem:()=>''},crypto:{randomUUID:()=> '11111111-1111-4111-8111-111111111111'},
    fetch:async(url,options)=>{const reply=await api.open(JSON.parse(options.body));return {ok:true,status:200,json:async()=>reply};},
    window:{__TAURI_INTERNALS__:{async invoke(command,payload){emits++;assert.equal(command,'plugin:event|emit');assert.equal(payload.payload.type,'ready');if(kind==='ui-error'||kind==='ui-transient'&&emits===1)throw Error('UI not ready');}}},
    persistence:{async save(){saves++;throw Error('claim wrote to native click storage');}},
    observeBudget:p=>p,
    read:async()=>{reads++;
      if((kind==='query-error'&&reads===2)||(kind==='preflight-error'&&reads===1))throw Object.assign(Error('read failed'),{status:503,retryAfterMs:7000});
      const data=['delayed','report-after'].includes(kind)&&calls&&reads<4?initial:server;
      const [total,consumed,left,right]=['total_click_count','total_click_consume','left_treasure_chest','right_treasure_chest'].map(key=>data[key]);
      if(![total,consumed,left,right].every(Number.isSafeInteger))throw Error('invalid query');
      return {accountKey:'test-key',total,consumed,left,right,observedAt:kind==='early-clear'?1999:time};
    },Date:{now:()=>time},setTimeout,clearTimeout});
  const injected='const s=store,m=api,snapshot=takeSnapshot,readServer=read,account="test",accountKey="test-key",sameAccount=()=>store.isLoggedIn&&store.userInfo.cuid==="test",locked=()=>snapshot().locked;const freshClaimRead=s=>Date.now()-s.observedAt<5000;const bounded=observeBudget;const failure=(e,stage)=>({failureStage:stage,errorType:e.name??"Error",httpStatus:e.status??0,code:e.code??0,retryAfterMs:e.retryAfterMs??0,requiredRetryAfterMs:e.retryAfterMs??0});\nconst claimClickNum='+selection;
  async function evaluate(recover=false,id='op-1',saved=null){
    const script=source.replace('__STATE__',injected).replace('__SIDE__',JSON.stringify(side)).replaceAll('__RECOVER__',String(recover))
      .replace('await import(__CLICKMODULE__)','persistence').replaceAll('__SAVECLICKS__','"save"').replaceAll('__OPENCHEST__','"open"').replaceAll('__DECODE__','"decode"')
      .replaceAll('__BAGLIST__','"bag"').replaceAll('__REFRESHPANEL__','"ready"')
      .replaceAll('__CHESTHOST__',JSON.stringify(quiet?'https://api-mc-wuwatappo.kurogames-global.com':'')).replaceAll('__CHESTCOOKIE__','"cookie"').replaceAll('__CHESTTOAST__','"toast"').replaceAll('__CHESTRENEW__','""')
      .replaceAll('__BEFORE_OPERATIONID__',JSON.stringify(id)).replaceAll('__BEFORE_ACCOUNTKEY__','"test-key"')
      .replace('__CLAIM_SERVER__',kind==='lower-query'?'{total:3015}':saved?JSON.stringify({total:3000,consumed:1000,left:3000,right:2000}):'null')
      .replace('__CLAIM_RECOVERY__',JSON.stringify(saved))
      .replace('__BEFORE_BLOCKEDCLICKNUM__',kind==='blocked-click'?'3000':'null')
      .replaceAll('__BEFORE_LEFT__','3000').replaceAll('__BEFORE_RIGHT__','2000').replaceAll('__BEFORE_CONSUMED__',kind==='server-poor'?'2010':'1000');
    let timer;
    try{return await Promise.race([vm.runInContext(script,context),new Promise((_,reject)=>{timer=setTimeout(()=>reject(Error('observer blocked on a remote request')),1000)})]);}
    finally{clearTimeout(timer);}
  }
  return {evaluate,drain,store,context,report,cooldowns,release:()=>release?.(),stats:()=>({calls,reads,applies,folds,saves,bagReads,emits,toasts,state:takeSnapshot()}),
    restartTotal:()=>server.total_click_count+persistedLocal,
    advance:ms=>{time+=ms},
    clearOther:()=>{server[other+'_treasure_chest']=0;},
    reflectDebit:()=>{server.total_click_consume=2000;},
    reflectCooldown:value=>{server[side+'_treasure_chest']=value;},
    async settle(){let result;for(let i=0;i<12;i++){await drain();time+=10000;result=await evaluate(true);if(['confirmed','rejected','skipped','unknown'].includes(result.outcome))return result;}return result;}};
}
(async()=>{
  let checks=0;
  // Exercise the real request wrapper without a desktop, token, or network.
  const requestSource=transport+'return requestChest;';
  for(const host of ['https://api-mc-wuwatappo.kurogames-global.com','https://api-wutheringwaves-wuwatappo.kurogames-global.com']){
    for(const kind of ['success','cooldown','insufficient','expired','expired-old-token','sleep-old-token','http-expired-old-account','http-limit','http-cooldown','network','bad-json','renew-error','account','missing-token','private-renew']){
      let calls=0,toasts=0,renews=0,native=0,decodes=0;
      const script=requestSource.replaceAll('__CHESTHOST__',JSON.stringify(host)).replaceAll('__OPENCHEST__','"open"')
        .replaceAll('__CHESTCOOKIE__','"cookie"').replaceAll('__CHESTTOAST__','"toast"').replaceAll('__CHESTRENEW__','"renew"').replaceAll('__DECODE__','"decode"');
      const requestScript=kind==='private-renew'?script.replaceAll('"renew"','""'):script;
      const code=['cooldown','http-cooldown'].includes(kind)?70006:kind==='insufficient'?70005:kind.includes('expired')?10002:kind==='sleep-old-token'?12002:0;
      const stale=kind.endsWith('-old-token')||kind==='http-expired-old-account';
      const module={open(){native++;throw Error('native auto-toast path used')},cookie:()=>kind==='missing-token'?'':kind.endsWith('-old-token')&&calls?'new-token':'test-token',
        toast(){toasts++},async renew(){renews++;if(kind==='renew-error')throw Error('renew failed')},
        decode(e){decodes++;if(e.code!==0)throw Object.assign(Error('business'),{code:e.code});return e.data}};
      const request=await vm.runInNewContext('(async()=>{'+requestScript+'})()',{
        m:module,bounded:p=>p,sameAccount:()=>kind!=='account'&&!(kind==='http-expired-old-account'&&calls),locked:()=>false,AbortSignal,
        localStorage:{getItem:()=>''},crypto:{randomUUID:()=> '11111111-1111-4111-8111-111111111111'},
        fetch:async(url,options)=>{calls++;assert.equal(url,host+'/api/frontend/chests/open');assert.equal(options.method,'POST');
          assert.equal(options.headers.Authorization,'Bearer test-token');assert.equal(options.redirect,'error');
          assert.equal(options.credentials,'omit');assert.equal(options.body,'{"place":"right","click_num":3000}');
          if(kind==='network')throw Error('connection lost');
          const status=kind==='http-expired-old-account'?401:kind.startsWith('http-')?429:200;
          return {ok:status===200,status,headers:{get:()=> '120'},
            async json(){if(kind==='bad-json')throw Error('invalid JSON');return {code,data:{click_consume:1000}}}};
        }});
      if(['success','private-renew'].includes(kind))assert.equal((await request({place:'right',click_num:3000})).code,0);
      else await assert.rejects(request({place:'right',click_num:3000}),e=>{
        if(['cooldown','insufficient','expired'].includes(kind))assert.equal(e.code,code);
        if(['http-limit','http-cooldown'].includes(kind)){assert.equal(e.httpStatus,429);assert.equal(e.retryAfter,'120');}
        if(stale){assert.equal(e.code,code);assert.equal(e.staleSession,true);assert.equal(decodes,0);}
        if(kind==='http-expired-old-account')assert.equal(e.httpStatus,401);
        return true;
      });
      assert.equal(calls,['renew-error','account','missing-token'].includes(kind)?0:1);
      assert.equal(toasts,stale||['success','private-renew','cooldown','http-cooldown','renew-error','account','missing-token'].includes(kind)?0:1);
      assert.equal(renews,kind==='private-renew'?0:1);assert.equal(native,0);checks++;
    }
  }
  for(const kind of ['early-clear','local-change']){
    const f=fixture(kind);await f.evaluate();
    assert.notEqual((await f.settle()).outcome,'confirmed',kind);
    assert.equal(f.store.userInfo.right_treasure_chest,kind==='local-change'?12000:2000);
    assert.equal(f.stats().calls,1);checks++;
  }
  for(const side of ['left','right']){
    const f=fixture('expired-other',side);
    f.store.userInfo.left_treasure_chest=3000;
    await f.evaluate();const result=await f.settle();
    assert.equal(result.outcome,'confirmed');assert.equal(result[side==='left'?'right':'left'],0);
    assert.equal(result.rewardVerified,true);assert.equal(f.stats().calls,1);checks++;
  }
  for(const [kind,side]of [['success','left'],['success','right'],['clicks','left'],['delayed','left'],['query-ahead','left'],['query-error','left'],['report-before','left'],['bag-error','left'],['bag-delayed','left'],['ui-error','left'],['ui-transient','left']]){
    const f=fixture(kind,side);await f.evaluate();const result=await f.settle(),stats=f.stats();
    assert.equal(result.outcome,'confirmed',kind);assert.equal(result.confirmedServer.accountKey,'test-key');assert.equal(result[side],9000);
    assert.deepEqual(f.cooldowns,[[true,'test',side,9000,9000]],kind+' native cooldown projection');
    assert.equal(stats.calls,1);assert.equal(stats.applies,1);assert.equal(result.available,kind==='clicks'?1005:kind==='report-before'?1015:kind==='query-ahead'?900:1000);assert.equal(f.store.userInfo.appearance,'keep');
    assert.equal(stats.state.local,kind==='clicks'?5:0);assert.equal(stats.folds,0);assert.equal(stats.saves,0);assert(!stats.state.claimBusy);checks++;
    assert.equal(result.rewardVerified,true);assert.equal(result.reward.assetId,123);assert.equal(result.reward.quantityBefore,5);assert.equal(result.reward.quantityAfter,6);assert.equal(stats.emits,1);assert.equal(result.uiRefreshRequested,!kind.startsWith('ui-'));
  }
  for(const kind of ['preflight-error','bag-preflight-error']){
    const f=fixture(kind);await f.evaluate();await drain();
    f.advance(10000);
    assert.equal((await f.evaluate(true)).outcome,'skipped');
    await drain();assert.equal(f.stats().calls,0,'recovery sent a proven unsent claim');checks++;
  }
  for(const [kind,name,rarity] of [['success','test-item','uncommon'],['missing-reward',null,null],['bag-details','bag-item','rare']]){
    const f=fixture(kind);await f.evaluate();const result=await f.settle();
    assert.equal(result.outcome,'confirmed');assert.equal(result.reward.assetName,name);assert.equal(result.reward.rarity,rarity);
    assert.equal(result.claimReceivedAt,5000);assert.equal(f.stats().bagReads,2);checks++;
  }
  for(const kind of ['other','excess','account','timeout','timeout-after-server','bad-cost','bad-action','bad-refresh','counter-race','reject12345','spend','spend-before-sync','old-report','missing-asset-id','bag-account']){
    const f=fixture(kind);await f.evaluate();const result=await f.settle();assert.equal(result.outcome,'unknown',kind);await f.evaluate(true);await drain();
    assert.equal(f.stats().calls,1,kind+' resent a request');assert(f.stats().applies<=1);
    if(kind==='spend'||kind==='spend-before-sync')assert.equal(f.store.serverClickSpend,10,'unsettled spend was reset');
    if(kind==='spend'||kind==='counter-race'||kind==='old-report')assert.equal(f.stats().applies,0);
    if(['other','excess','account','timeout-after-server','bad-cost','missing-asset-id'].includes(kind))assert.equal(f.stats().emits,0,kind);
    checks++;
  }
  {
    const f=fixture('report-after');await f.evaluate();await drain();
    const waiting=await f.evaluate(true);assert.equal(waiting.waitReason,'consumption.cooldown');
    assert(Number.isSafeInteger(waiting.claimReceivedAt));
    assert.equal(f.stats().state.local,15);
    f.report(3015);const result=await f.settle();
    assert.equal(result.outcome,'confirmed');assert.equal(result.consumed,2000);assert.equal(result.cumulative,3015);
    assert.equal(result.claimReceivedAt,waiting.claimReceivedAt);
    assert.equal(f.stats().calls,1);assert.equal(f.stats().applies,1);assert.equal(f.stats().saves,0);checks++;
  }
  for(const kind of ['unchanged','cooldown-first','server-regressed','reported-query-count']){
    const f=fixture(kind);await f.evaluate();await drain();
    const first=await f.evaluate(true);await drain();
    assert.equal(first.syncWaiting,true,kind);
    f.advance(300000);
    const reads=f.stats().reads;
    const due=()=>f.evaluate(true,'op-1',{reviewDue:true});
    assert.equal((await due()).verificationStopped,undefined);await drain();
    const held=await due();await drain();
    assert.equal(held.syncWaiting,true);assert.equal(held.verificationStopped,true);
    assert.equal(f.stats().reads,reads+1);assert.equal(f.stats().calls,1);
    f.reflectDebit();f.reflectCooldown(9000);f.report(kind==='reported-query-count'?3006:3000);
    assert.equal((await f.settle()).outcome,'confirmed');assert.equal(f.stats().calls,1);checks++;
  }
  for(const mode of ['restart-spend','restart-slot','debit-spend']){
    const f=fixture('cooldown-first');await f.evaluate();await drain();
    const first=await f.evaluate(true);await drain();
    const saved={reward:first.reward,clickNum:first.clickNum,receivedAt:first.claimReceivedAt};
    if(mode.startsWith('restart')){
      vm.runInContext('globalThis.__TAPPO_HELPER_TX__=null',f.context);
      f.store.userInfo.total_click_consume=1000;
      if(mode==='restart-slot')f.store.userInfo.left_treasure_chest=1000;
      f.reflectDebit();
    }
    if(mode.endsWith('spend'))f.store.serverClickSpend=10;
    const recover=async reviewDue=>{
      f.advance(61000);
      const result=await f.evaluate(true,'op-1',{...saved,reviewDue});await drain();
      return result;
    };
    await recover(false);
    const waiting=await recover(false);
    assert.equal(mode==='debit-spend'?waiting.syncWaiting:waiting.verificationFailed,true,mode);
    f.advance(300000);
    assert.equal((await recover(true)).verificationStopped,undefined);
    assert.equal((await recover(true)).verificationStopped,true,mode);
    assert.equal(f.store.serverClickSpend,mode.endsWith('spend')?10:0);
    assert.equal(f.store.userInfo.total_click_consume,mode==='debit-spend'?2000:1000);
    f.store.serverClickSpend=0;f.reflectDebit();
    if(mode==='restart-slot')f.store.userInfo.left_treasure_chest=9000;
    assert.equal((await f.settle()).outcome,'confirmed',mode);
    assert.equal(f.stats().calls,1);assert.equal(f.store.userInfo.total_click_consume,2000);checks++;
  }
  for(const cleared of [false,true])for(const blocked of [false,true]){
    const f=fixture('cooldown-first');await f.evaluate();await drain();
    f.store.userInfo.total_click_consume=1000;
    if(cleared)f.clearOther();
    if(blocked)f.store.serverClickSpend=10;
    f.reflectDebit();
    const result=await f.settle();
    assert.equal(f.store.userInfo.total_click_consume,blocked?1000:2000);
    assert.equal(result.outcome,blocked?'unknown':'confirmed');
    assert.equal(f.store.userInfo.right_treasure_chest,cleared&&!blocked?0:2000);
    assert.equal(f.stats().calls,1);assert.equal(f.stats().saves,0);checks++;
  }
  {
    const f=fixture('bad-inventory');await f.evaluate();await f.settle();assert.equal(f.stats().calls,0,'invalid inventory baseline allowed a claim');checks++;
  }
  {
    const f=fixture('bag-unchanged');await f.evaluate();const result=await f.settle();assert.equal(result.outcome,'unknown');
    f.advance(70000);await f.evaluate(true);await drain();const unverified=await f.evaluate(true);
    assert.equal(unverified.outcome,'unknown');assert.equal(unverified.failureStage,'reward-verify');assert.equal(unverified.waitReason,'reward');
    await drain();
    const before=f.stats(),checking=await f.evaluate(true,'op-1',{reviewDue:true});
    assert.equal(checking.outcome,'pending');
    await drain();
    const held=await f.evaluate(true,'op-1',{reviewDue:true});
    await drain();
    assert.equal(held.verificationFailed,true);assert.equal(held.verificationStopped,true);
    assert.equal(f.stats().reads,before.reads+1);assert.equal(f.stats().bagReads,before.bagReads+1);
    await f.evaluate(true);await drain();assert.equal(f.stats().reads,before.reads+2);
    assert.equal(f.stats().calls,1);assert.equal(f.stats().emits,0);checks++;
  }
  {
    const f=fixture('bag-unchanged');await f.evaluate();await f.settle();await drain();
    f.advance(60000);
    let deliver,requests=0;
    f.context.api.bag=()=>new Promise(resolve=>{requests++;deliver=resolve;});
    const due=()=>f.evaluate(true,'op-1',{reviewDue:true});
    assert.equal((await due()).outcome,'pending');await drain();
    assert.equal((await due()).outcome,'pending');
    deliver({code:0,data:[{asset_id:123,quantity:6}]});await drain();
    const late=await due();
    assert.equal(late.outcome,'confirmed');assert.equal(late.reward.quantityAfter,6);
    assert.equal(requests,1);assert.equal(f.stats().calls,1);assert.equal(f.stats().emits,1);checks++;
  }
  {
    const f=fixture('bag-unchanged');await f.evaluate();await f.settle();await drain();
    f.advance(60000);
    f.context.api.bag=async()=>{throw Object.assign(Error('rate limited'),{status:429,retryAfterMs:60000});};
    const due=()=>f.evaluate(true,'op-1',{reviewDue:true});
    assert.equal((await due()).outcome,'pending');await drain();
    const limited=await due(),reads=f.stats().reads;
    assert.equal(limited.httpStatus,429);assert.equal(limited.verificationStopped,undefined);
    f.advance(30000);await due();await drain();
    assert.equal(f.stats().reads,reads);assert.equal(f.stats().calls,1);checks++;
  }
  for(const side of ['left','right']){
    const f=fixture('spend-before-sync',side);
    await f.evaluate();await drain();
    const due=()=>f.evaluate(true,'op-1',{reviewDue:true});
    // No account progress means normal synchronization, even with a blocked local update.
    f.reflectCooldown(0);
    await f.evaluate(true);await drain();
    assert.equal((await f.evaluate(true)).verificationFailed,undefined);
    await drain();f.reflectCooldown(9000);
    await f.evaluate(true);await drain();
    for(let i=0;i<11;i++){
      f.advance(31000);
      const conflict=await f.evaluate(true);
      assert.equal(conflict.failureStage,'local-sync');
      assert.equal(conflict.verificationFailed,true);
      assert.equal(conflict.verificationStopped,undefined);
      await drain();
    }
    const reads=f.stats().reads;
    assert.equal((await due()).outcome,'pending');await drain();
    const held=await due();await drain();
    assert.equal(held.verificationStopped,true);
    assert.equal(f.stats().reads,reads+1);
    assert.equal(f.store.serverClickSpend,10);
    f.store.serverClickSpend=0;
    assert.equal((await f.settle()).outcome,'confirmed');
    assert.equal(f.stats().calls,1);checks++;
  }
  {
    const f=fixture('spend-before-sync');
    await f.evaluate();await drain();f.advance(310000);
    f.store.serverClickSpend=0;
    const late=await f.evaluate(true,'op-1',{reviewDue:true});await drain();
    assert.equal(late.verificationStopped,undefined);
    assert.equal((await f.evaluate(true)).outcome,'confirmed');
    assert.equal(f.stats().calls,1);checks++;
  }
  for(const kind of ['bag-unchanged','other']){
    const f=fixture(kind);await f.evaluate();await f.settle();await drain();
    // A surviving pre-upgrade page never sets verificationFailed on tx.result.
    const tx=f.context.__TAPPO_HELPER_TX__;
    const strip=()=>{if(tx.result)delete tx.result.verificationFailed;};
    strip();
    const start=tx.start;
    tx.start=()=>{start();tx.task.then(strip);};
    const old=await f.evaluate(true);
    assert.equal(old.verificationFailed,true);await drain();
    assert.equal((await f.evaluate(true,'op-1',{reviewDue:true})).outcome,'pending');await drain();
    const held=await f.evaluate(true,'op-1',{reviewDue:true});await drain();
    assert.equal(held.verificationStopped,true);assert.equal(held.verificationFailed,true);
    assert.equal(tx.busy,false);assert.equal(f.stats().calls,1);checks++;
  }
  for(const [kind,wait] of [['cooldown-first','consumption'],['bag-delayed','reward']]){
    const f=fixture(kind);await f.evaluate();await drain();
    const pending=await f.evaluate(true),early=f.stats();
    assert.equal(pending.outcome,'pending');assert.equal(pending.waitReason,wait);
    assert.equal(pending.confirmedServer,undefined);assert.equal(pending.rewardVerified,undefined);
    assert.equal(pending.observedServer.left,9000);assert.equal(pending.serverObservedAt,5000);
    assert.equal(early.state.left,9000);assert.equal(early.state.right,2000);
    assert.equal(early.state.consumed,2000);assert.equal(early.emits,0);
    if(kind==='cooldown-first') {
      assert.equal(early.bagReads,2);assert.equal(pending.observedServer.consumed,1000);
      assert.equal(pending.bagSatisfiedAt,5000);assert.equal(pending.accountSatisfiedAt,null);
      f.reflectDebit();
    }
    const confirmed=await f.settle();
    assert.equal(confirmed.outcome,'confirmed');
    if(kind==='cooldown-first')assert(confirmed.accountSatisfiedAt>confirmed.bagSatisfiedAt);
    const final=f.stats();
    assert.equal(final.emits,1);assert.equal(final.calls,1);assert.equal(final.applies,1);
    assert.equal(final.folds,0);assert.equal(final.saves,0);checks++;
  }
  {
    const f=fixture('cooldown-first');await f.evaluate();await drain();
    assert.equal(f.stats().state.left,9000);
    vm.runInContext('globalThis.__TAPPO_HELPER_TX__=null',f.context);
    const result=await f.evaluate(true);
    assert.equal(result.outcome,'unknown');assert.equal(result.failureStage,'receipt-missing');
    assert.equal(f.stats().calls,1);assert.equal(f.stats().emits,0);checks++;
  }
  {
    const f=fixture('cumulative-lag');await f.evaluate();const final=await f.settle();
    assert.equal(final.outcome,'confirmed');assert.equal(final.waitReason,null);
    assert.equal(final.confirmedServer.total,3000);assert.equal(final.cumulative,3015);assert.equal(final.local,15);
    assert.equal(f.restartTotal(),3015);assert.equal(f.stats().calls,1);assert.equal(f.stats().folds,0);assert.equal(f.stats().saves,0);
    vm.runInContext('globalThis.__TAPPO_HELPER_TX__=null',f.context);
    assert.equal((await f.evaluate(true)).failureStage,'receipt-missing');assert.equal(f.stats().calls,1);assert.equal(f.restartTotal(),3015);checks++;
  }
  for(const kind of ['unchanged','server-regressed','missing-time']){
    const f=fixture(kind);await f.evaluate();const result=await f.settle();assert.equal(result.outcome,'pending');assert.equal(f.stats().calls,1);assert.equal(f.stats().applies,1);checks++;
    if(kind==='unchanged'){
      assert.equal(result.waitReason,'consumption.cooldown');assert.equal(result.observedServer.left,3000);
      assert.equal(f.stats().state.left,1000);assert.equal(f.stats().emits,0);
    }
    if(kind==='server-regressed')assert.equal(result.waitReason,'cumulative');
  }
  for(const side of ['left','right']){
    const f=fixture('reject-local',side);await f.evaluate();const result=await f.settle();
    assert.equal(result.outcome,'rejected');assert.equal(result.rejectionLocalObserved,true);assert.equal(result[side],990000);
    assert.equal(result.confirmedServer[side],side==='left'?3000:2000);
    assert.equal((await f.evaluate(true))[side],990000);assert.equal(f.stats().calls,1);checks+=6;
  }
  {
    const blocked=fixture('blocked-click');await blocked.evaluate();
    assert.equal((await blocked.settle()).outcome,'skipped');assert.equal(blocked.stats().calls,0);
    const lower=fixture('lower-query');await lower.evaluate();
    assert.equal((await lower.settle()).outcome,'skipped');assert.equal(lower.stats().calls,0);
    const f=fixture('reject70003');await f.evaluate();const result=await f.settle();
    assert.equal(result.failureStage,'receipt-missing');assert.equal(result.code,70003);
    assert.equal(result.clickNum,3000);assert.equal(f.stats().calls,1);checks++;
  }
  for(const code of [70004,70005,70006]){
    const f=fixture('reject'+code);await f.evaluate();const result=await f.settle();assert.equal(result.outcome,'rejected');assert.equal(result.code,code);assert.equal(f.stats().calls,1);assert.equal(f.stats().applies,0);checks++;
  }
  for(const kind of ['success','reject70006']){
    const f=fixture(kind,'right',true);await f.evaluate();const result=await f.settle();
    assert.equal(result.outcome,kind==='success'?'confirmed':'rejected');
    assert.equal(f.stats().toasts,0);assert.equal(f.stats().calls,1);
    if(kind==='reject70006'){assert.equal(result.code,70006);assert.equal(f.stats().applies,0);assert.equal(f.stats().saves,0);}
    await f.evaluate(true);await drain();assert.equal(f.stats().calls,1,'silent request replayed');checks++;
  }
  for(const side of ['left','right']){
    const f=fixture('success',side);
    // The pet accepted a receipt while preflight was reading the account.
    f.store.userInfo[side+'_treasure_chest']=9000;
    await f.evaluate();await drain();
    assert.equal((await f.evaluate(true)).outcome,'skipped');
    assert.equal(f.stats().calls,0);checks++;
  }
  for(const kind of ['future','server-poor','spend-before','locked','invalid-count','older-query-count']){
    const f=fixture(kind);const result=await f.evaluate();await drain();const final=kind==='locked'?result:await f.evaluate(true);
    assert(['skipped','unknown'].includes(final.outcome),kind);assert.equal(f.stats().calls,0);checks++;
    if(kind==='spend-before')assert.equal(f.store.serverClickSpend,10);
    if(kind==='older-query-count')assert.equal(final.reason,'等待服务器同步点击数');
  }
  {
    const f=fixture('reported-query-count','left',false,{left_next_time:10000});
    await f.evaluate();await drain();
    const pending=await f.evaluate(true);
    assert.equal(pending.clickNum,3006);assert.equal(pending.outcome,'pending');assert.equal(pending.waitReason,'cumulative');
    assert.equal(pending.receiptCooldown,10000);
    f.reflectCooldown(10000);
    f.report(3006);
    assert.equal((await f.settle()).outcome,'confirmed');
    assert.equal(f.stats().calls,1);assert.equal(f.stats().folds,0);assert.equal(f.stats().saves,0);checks++;
  }
  {
    const f=fixture();await f.evaluate();await drain();vm.runInContext('globalThis.__TAPPO_HELPER_TX__=null',f.context);
    const result=await f.evaluate(true);assert.equal(result.outcome,'unknown');assert.equal(result.failureStage,'receipt-missing');assert.equal(f.stats().calls,1);checks++;
  }
  {
    const f=fixture();await f.evaluate();
    const result=await f.settle();
    const saved={reward:result.reward,clickNum:result.clickNum,receivedAt:result.claimReceivedAt,cooldown:result.receiptCooldown};
    vm.runInContext('globalThis.__TAPPO_HELPER_TX__=null',f.context);
    await f.evaluate(true,'op-1',saved);await drain();
    const recovered=await f.evaluate(true,'op-1',saved);
    assert.equal(recovered.outcome,'confirmed');
    assert.equal(recovered.reward.quantityAfter,recovered.reward.quantityBefore+1);
    assert.equal(f.stats().calls,1);checks++;
  }
  {
    const f=fixture('long');const first=await f.evaluate();await drain();assert.equal(first.outcome,'pending');
    assert.equal((await f.evaluate(false,'op-2')).outcome,'skipped');for(let i=0;i<5;i++)await f.evaluate(true);
    f.advance(60000);const slow=await f.evaluate(true);assert.equal(slow.outcome,'unknown');assert.equal(slow.errorType,'TimeoutError');
    assert.equal(f.stats().calls,1);f.release();const final=await f.settle();assert.equal(final.outcome,'confirmed');assert.equal(f.stats().calls,1);checks++;
  }
  {
    const f=fixture('long');await f.evaluate();await drain();f.store.userInfo.cuid='other';
    assert.equal((await f.evaluate(true)).failureStage,'account');f.release();await drain();assert.equal(f.stats().applies,0);assert.equal(f.stats().calls,1);checks++;
  }
  for(const side of ['left','right']){
    const other=side==='left'?'right':'left';
    const f=fixture('unchanged',side,false,{[side+'_next_time']:10000,[other+'_next_time']:11000});
    await f.evaluate();await drain();
    let result=await f.evaluate(true);
    assert.equal(result.outcome,'pending');assert.equal(result.receiptCooldown,10000);
    assert.equal(result[side],10000);assert.equal(result[other],side==='left'?2000:3000);
    f.reflectCooldown(9000);
    await drain();
    result=await f.evaluate(true);assert.equal(result[side],10000);
    f.reflectDebit();
    const final=await f.settle();
    assert.equal(final.outcome,'confirmed');assert.equal(final[side],9000);
    assert.equal(f.stats().calls,1);assert.equal(f.stats().folds,0);assert.equal(f.stats().saves,0);checks++;
  }
  {
    const f=fixture('unchanged','left',false,{left_next_time:0,right_next_time:10000});
    await f.evaluate();await drain();
    const pending=await f.evaluate(true);
    assert.equal(pending.receiptCooldown,null);assert.equal(pending.left,3000);assert.equal(pending.right,2000);
    f.reflectCooldown(9000);f.reflectDebit();
    assert.equal((await f.settle()).left,9000);checks++;
  }
  console.log('PASS: '+checks+' transaction/recovery scenarios; no duplicate submissions, DOM dependency or account access.');
})().catch(e=>{console.error(e);process.exitCode=1});
