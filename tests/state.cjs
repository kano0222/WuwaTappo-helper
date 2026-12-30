const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const {webcrypto,createHash}=require('node:crypto');
const reportSource=fs.readFileSync(path.join(__dirname,'../src/Bridge/report.js'),'utf8');
const stateTemplate=fs.readFileSync(path.join(__dirname,'../src/Bridge/state.js'),'utf8')
  .replace('__REPORT_OBSERVER__',reportSource);
const source=stateTemplate.replaceAll('__SLEEPING__','""');
const cooldown=fs.readFileSync(path.join(__dirname,'../src/Bridge/cooldown.js'),'utf8');
const synthesis=fs.readFileSync(path.join(__dirname,'../src/Bridge/synthesis-probe.js'),'utf8');
const synthesisSession=fs.readFileSync(path.join(__dirname,'../src/Bridge/synthesis-session.js'),'utf8');
const synthesisSend=fs.readFileSync(path.join(__dirname,'../src/Bridge/synthesis-send.js'),'utf8');

async function checkSynthesisSend() {
 for(const [environment,subdomain,useGlobalFallback] of [
   ['cn-cn-prod','api-mc-wuwatappo',false],
   ['global-global-prod','api-wutheringwaves-wuwatappo',true]
 ]) for(const scenario of ['success','lost','business-error','drift','open']){
   const quantity=11;
   const owner='fixture',token='fixture-'+subdomain;
   const accountKey=createHash('sha256').update('tappo:'+environment+':'+owner).digest('hex');
   const operation={id:'armed',plan:{kind:'upgrade-synthesis',accountKey,category:'emote',rarity:'rare',highestRarity:'epic',
     materials:Array(10).fill(31),quantities:{31:quantity}}};
   const host='https://'+subdomain+'.kurogames-global.com';
   const state=source.replace('await import(__COMMON__)','module').replaceAll('__ENVIRONMENT__','"region"')
     .replaceAll('__STORE__','"store"').replaceAll('__LOCKED__','"locked"')
     .replaceAll('__USERINFO__',useGlobalFallback?'""':'"user"').replaceAll('__COOKIE__','"cookie"');
   const script=synthesisSend.replace('__STATE__',state).replace('__SYNTHESIS_SESSION__',synthesisSession)
     .replaceAll('__CHESTHOST__',JSON.stringify(host)).replaceAll('__CHESTCOOKIE__','"cookie"').replaceAll('__DECODE__','"decode"')
     .replace('__SYNTHESIS_OPERATION__',JSON.stringify(operation));
   let writes=0;
   const module={region:true,store:{isLoggedIn:true,userInfo:{cuid:owner}},locked:()=>false,
     cookie:name=>{assert.equal(name,'infoToken');return token},decode:x=>x.data,
     user:useGlobalFallback?undefined:()=>{throw Error('send used an unbound native read')}};
   const context=vm.createContext({module,crypto:webcrypto,TextEncoder,AbortSignal,setTimeout,clearTimeout,
     window:{__TAURI_INTERNALS__:{metadata:{currentWindow:{label:'main'}},invoke:async()=>scenario==='open'}},
     localStorage:{getItem:()=>subdomain},
     fetch:async(url,options)=>{
       assert.equal(options.headers.Authorization,'Bearer '+token);
       const endpoint=new URL(url);
       assert.equal(endpoint.origin,host);
       const path=endpoint.pathname;
       if(path==='/api/frontend/assets/synthesis'){
         writes++;
         assert.equal(options.headers['X-BLM-CID'],subdomain);
         assert.match(options.headers['X-BLM-FRID'],/^[a-f0-9]{32}$/);
         assert.deepEqual(JSON.parse(options.body).asset_ids,operation.plan.materials);
         if(scenario==='lost')throw Error('connection lost after dispatch');
         if(scenario==='business-error')return {ok:true,json:async()=>({code:50002})};
         return {ok:true,json:async()=>({code:0,data:{asset_id:32,asset_name:'test',asset_type:'emote',rarity_type:'epic'}})};
       }
       const data=path==='/api/common/atlas'?[{asset_type:'emote_atlas',rarity:'epic'}]:
         path==='/api/frontend/user/me'?{cuid:owner}:
         [{asset_id:31,quantity:scenario==='drift'?quantity-1:quantity,asset_type:'emote',rarity:'rare'}];
       return {ok:true,json:async()=>({code:0,data})};
     }});
   const first=await vm.runInContext(script,context);
   const replay=await vm.runInContext(script,context);
   assert.equal(replay.outcome,first.outcome);
   const unknown=scenario==='lost'||scenario==='business-error';
   assert.equal(first.outcome,scenario==='success'?'confirmed':unknown?'unknown':'not-sent');
   assert.equal(writes,scenario==='success'||unknown?1:0);
 }
}

async function checkSynthesis() {
 const item=(id,quantity,type='accessory',rarity='rare')=>({asset_id:id,quantity,asset_type:type,rarity});
 const atlas=[item(100,0,'accessory_atlas','epic'),item(101,0,'accessory_atlas','rare')];
 const host='https://fixture.invalid',account='fixture-account',credential='fixture-credential';
 const state=source.replace('await import(__COMMON__)','module').replaceAll('__ENVIRONMENT__','"env"')
   .replaceAll('__STORE__','"store"').replaceAll('__LOCKED__','"locked"').replaceAll('__USERINFO__','"user"')
   .replaceAll('__DECODE__','"decode"').replaceAll('__COOKIE__','"cookie"');
 const script=synthesis.replace('__STATE__',state).replace('__SYNTHESIS_SESSION__',synthesisSession)
   .replaceAll('__CHESTHOST__',JSON.stringify(host)).replaceAll('__CHESTCOOKIE__','"cookie"').replaceAll('__DECODE__','"decode"')
   .replaceAll('__DESCRIBE_MATERIALS__','false');
 async function run(environment,bag,scenario={}) {
   let currentCredential=credential,decoded=0;
   const calls=[];
   const store={isLoggedIn:true,userInfo:{cuid:account}};
   const module={env:environment,store,locked:()=>false,cookie:()=>currentCredential,
     user:()=>{throw Error('probe used an unbound native query')},decode:x=>{decoded++;return x.data}};
   const expected=scenario.worker?createHash('sha256').update('tappo:'+environment+':'+account).digest('hex'):null;
   const result=vm.runInNewContext(script.replace('__EXPECTED_SYNTHESIS_ACCOUNT__',JSON.stringify(expected)),
     {module,crypto:webcrypto,TextEncoder,AbortSignal,setTimeout,clearTimeout,
     __TAPPO_HELPER_SYNTHESIS__:scenario.unconfirmed?{result:{outcome:'unknown'}}:undefined,
     window:{__TAURI_INTERNALS__:{metadata:{currentWindow:{label:'main'}},invoke:async()=>scenario.open===true}},localStorage:{getItem:()=>null},
     fetch:async(url,request)=>{
       assert.equal(request.headers.Authorization,'Bearer '+credential);
       assert.equal(request.redirect,'error');
       assert.equal(request.credentials,'omit');
       const route=url.slice(host.length);
       calls.push(route);
       if(route==='/api/frontend/user/me'){
         assert.equal(request.method,'GET');
         return {ok:true,json:async()=>({code:scenario.expired?10002:0,data:{cuid:scenario.foreign?'other':account}})};
       }
       if(route==='/api/frontend/bags/list'){
         assert.equal(request.method,'POST');
         assert.equal(request.body,'{}');
         if(scenario.renewal)currentCredential='new';
         if(scenario.switchAccount)store.userInfo={cuid:'another'};
         return {ok:true,json:async()=>({code:0,data:bag})};
       }
       assert.equal(route,'/api/common/atlas','probe attempted an unexpected endpoint');
       assert.equal(request.method,'GET');
       return {ok:true,json:async()=>({code:0,data:atlas})};
     }});
   if(scenario.foreign||scenario.expired||scenario.renewal||scenario.switchAccount||scenario.badBag) {
     await assert.rejects(result);
     assert.equal(calls.length,scenario.foreign||scenario.expired?1:scenario.badBag?3:2);
     if(scenario.expired)assert.equal(decoded,0,'decoder would invalidate the live session');
     return;
   }
   if(scenario.open||scenario.unconfirmed) {
     assert.equal(await result,false,'blocked worker probe was mistaken for no eligible materials');
     assert.equal(calls.length,0,'blocked worker probe queried the server');
     return;
   }
   const report=JSON.stringify(await result);
   assert(!report.includes(credential)&&!report.includes(account)&&!report.includes('asset_id'));
   assert.equal(calls.length,3);
   return JSON.parse(report);
 }
 const workerPlan=await run('cn-cn-prod',[item(1,7),item(2,5)],{worker:true});
 assert.equal(workerPlan.kind,'upgrade-synthesis');
 assert.deepEqual(workerPlan.materials,[1,1,1,1,1,1,2,2,2,2]);
 assert.deepEqual(workerPlan.quantities,{1:7,2:5});
 await run('cn-cn-prod',[],{worker:true,open:true});
 await run('cn-cn-prod',[],{worker:true,unconfirmed:true});
 for(const region of ['cn-cn-prod','global-global-prod']){
   const plan=await run(region,[item(1,7),item(2,5),item(3,1)]);
   assert.equal(plan.upgrade.materials,10,'usable duplicates across rows were not combined');
   const reserve=await run(region,[item(1,10),item(2,1)]);
   assert.equal(reserve.upgrade,null,'protected last copies were counted');
   const highest=await run(region,[item(3,12,'accessory','epic'),item(4,30,'emote','rare')]);
   assert.equal(highest.upgrade,null,'upgrade accepted the category maximum or a group without an atlas bound');
   const below=await run(region,[item(1,9),item(2,4,'accessory','common'),item(3,5,'emote','rare')]);
   assert.equal(below.upgrade,null,'mixed types or rarities reached the upgrade threshold');
 }
 await run('cn-cn-prod',[],{foreign:true});
 await run('cn-cn-prod',[],{expired:true});
 await run('global-global-prod',[],{renewal:true});
 await run('global-global-prod',[],{switchAccount:true});
 await run('cn-cn-prod',[item(1,8),item(1,5)],{badBag:true});
}

function checkNativeCooldown(version, names) {
 const binding=fs.readFileSync(path.join(__dirname,'../src/Bridge/cooldown-scope-'+version+'.js'),'utf8');
 const condition=cooldown.replace('__NATIVE_SCOPE__',binding).replace('__PROBE_ID__','"fixture"');
 // Model the lexical bindings from the verified desktop bundles.
 const fixture=`(()=>{
   const FIX_STORE={isLoggedIn:true,userInfo:{cuid:'fixture',left_treasure_chest:5000,right_treasure_chest:8000}};
   const FIX_LEFT={value:0},FIX_RIGHT={value:300};
   let FIX_LEFTEND=900,FIX_RIGHTEND=1300,FIX_TIMER=1,refreshes=0;
   const FIX_READY={value:true},FIX_NOW=()=>1000,performance={now:FIX_NOW};
   const FIX_REFRESH=()=>{
     refreshes++;
     FIX_LEFT.value=FIX_LEFTEND===null?FIX_STORE.userInfo.left_treasure_chest-FIX_NOW():0;
     FIX_RIGHT.value=FIX_RIGHTEND===null?FIX_STORE.userInfo.right_treasure_chest-FIX_NOW():FIX_RIGHTEND-FIX_NOW();
   };
   const key='__TAPPO_HELPER_NATIVE_COOLDOWN__';
   const hook=globalThis[key]={id:'wrong',pending:{}};
   assert.equal(__CONDITION__,false);
   assert.equal(hook.apply,undefined);
   hook.id='fixture';
   assert.equal(__CONDITION__,false);
   const apply=hook.apply;
   assert.equal(typeof apply,'function');
   assert.equal(__CONDITION__,false);
   assert.equal(hook.apply,apply);
   assert.equal(apply(FIX_STORE,'other','left',5000),false);
   assert.equal(apply({...FIX_STORE},'fixture','left',5000),false);
   assert.equal(apply(FIX_STORE,'fixture','left',5001),false);
   assert.equal(apply(FIX_STORE,'fixture','right',8000),false);
   FIX_READY.value=false;
   assert.equal(apply(FIX_STORE,'fixture','left',5000),false);
   FIX_READY.value=true;
   assert.equal(apply(FIX_STORE,'fixture','left',5000),true);
   assert.equal(FIX_LEFTEND,null);
   assert.equal(FIX_LEFT.value,4000);
   assert.equal(FIX_RIGHTEND,1300);
   assert.equal(FIX_RIGHT.value,300);
   assert.equal(apply(FIX_STORE,'fixture','left',5000),false);
   FIX_RIGHTEND=950;
   assert.equal(apply(FIX_STORE,'fixture','right',8000),true);
   assert.equal(FIX_RIGHTEND,null);
   assert.equal(FIX_RIGHT.value,7000);
   assert.equal(FIX_LEFT.value,4000);
   FIX_LEFTEND=900;FIX_TIMER=null;
   assert.equal(apply(FIX_STORE,'fixture','left',5000),false);
   assert.equal(FIX_LEFTEND,900);
   return refreshes;
 })()`.replace(/\bFIX_([A-Z]+)\b/g,(_,name)=>names[name.toLowerCase()]);
 const script=fixture.replaceAll('__CONDITION__',condition);
 const result=vm.runInNewContext(script,{assert});
 assert.equal(result,2);
}

checkNativeCooldown('105',{store:'A',left:'Xo',right:'zo',leftend:'xr',rightend:'Or',timer:'Xr',ready:'St',now:'ys',refresh:'oo'});
checkNativeCooldown('106',{store:'S',left:'Qt',right:'Zt',leftend:'Wr',rightend:'Yr',timer:'aa',ready:'Bn',now:'Us',refresh:'lo'});
checkNativeCooldown('107',{store:'A',left:'Kt',right:'Xt',leftend:'cr',rightend:'ur',timer:'_a',ready:'Kn',now:'ii',refresh:'Jn'});
const drain=async()=>{for(let i=0;i<20;i++)await Promise.resolve()};
(async()=>{
 await checkSynthesis();
 await checkSynthesisSend();
 let now=0,calls=0,nextId=0,mode='success';const timers=new Map();
 let listener;
 const store={isLoggedIn:true,userInfo:{cuid:'private-test-id'},totalClickCount:2000,cumulativeClickCount:3000,localClickCount:0,serverClickConsume:1000,serverClickTotal:3000,
   $onAction(fn,detached){assert.equal(detached,true);assert.equal(listener,undefined);listener=fn;return ()=>{listener=undefined;};}};
 const action=(name,args,apply)=>{let done;listener({name,args,after:fn=>{done=fn;}});apply();done?.();};
 const module={env:'cn-cn-prod',store,locked:()=>false,decode:x=>x,
   async user(){calls++;if(mode==='hang')return new Promise(()=>{});if(mode==='offline')throw Object.assign(Error('offline'),{name:'NetworkError'});
     if(mode==='limited'||mode==='retry-after')throw Object.assign(Error('limited'),{status:mode==='limited'?429:503,retryAfterMs:120000});
     return {cuid:store.userInfo.cuid,total_click_count:3000,total_click_consume:1000,left_treasure_chest:50000,right_treasure_chest:60000};}};
 const math=Object.create(Math);math.random=()=>0.5;
 const context=vm.createContext({module,crypto:webcrypto,TextEncoder,Uint8Array,Math:math,Date:{now:()=>now,parse:Date.parse},
   window:{__TAURI_INTERNALS__:{metadata:{currentWindow:{label:'main'}}}},
   document:new Proxy({},{get(){throw Error('DOM access forbidden')}}),
   setTimeout(fn,ms){const id=++nextId;timers.set(id,{fn,at:now+ms});return id},clearTimeout:id=>timers.delete(id)});
 const script=source.replace('await import(__COMMON__)','module').replaceAll('__ENVIRONMENT__','"env"').replaceAll('__STORE__','"store"')
  .replaceAll('__LOCKED__','"locked"').replaceAll('__USERINFO__','"user"').replaceAll('__DECODE__','"decode"').replaceAll('__COOKIE__','"cookie"');
 let api=await vm.runInContext('(async()=>{'+script+'return {snapshot,readServer,failure,retryQuery,claimClickNum}})()',context);
 const state=api.snapshot();assert.equal(state.accountKey,createHash('sha256').update('tappo:cn-cn-prod:private-test-id').digest('hex'));
 assert.equal(state.environment,'cn-cn-prod');
 module.env='global-global-prod';
 assert.equal(api.snapshot().accountKey,null,'environment change retained old account');
 await assert.rejects(api.readServer());assert.equal(calls,0,'environment change sent a query');
 const globalApi=await vm.runInContext('(async()=>{'+script+'return {snapshot,readServer}})()',context);
 const globalKey=globalApi.snapshot().accountKey;
 assert.equal(globalApi.snapshot().environment,'global-global-prod');
 assert.equal(globalKey,createHash('sha256').update('tappo:global-global-prod:private-test-id').digest('hex'));
 assert.notEqual(globalKey,state.accountKey,'servers share account identity');
 store.isLoggedIn=false;assert.equal(globalApi.snapshot().accountKey,null);await assert.rejects(globalApi.readServer());assert.equal(calls,0);
 store.isLoggedIn=true;
 module.env='unknown';await assert.rejects(vm.runInContext('(async()=>{'+script+'})()',context),/应用环境/);
 module.env='cn-cn-prod';
 // Domestic builds with a private cache namespace still use the native query.
 module.env=true;
 const domesticApi=await vm.runInContext('(async()=>{'+script+'return {snapshot,readServer,queryUser}})()',context);
 assert.equal(domesticApi.snapshot().accountKey,state.accountKey,'region flags changed persisted account identity');
 assert.equal(domesticApi.snapshot().environment,state.environment,'region flags changed the normalized environment');
 await domesticApi.queryUser();assert.equal(calls,1);calls=0;
 module.env=false;assert.equal(domesticApi.snapshot().accountKey,null);
 await assert.rejects(domesticApi.readServer());assert.equal(calls,0);
 module.env='cn-cn-prod';
 // Global release has no exported userInfo: only the fixed read endpoint is permitted.
 const globalScript=script.replaceAll('"user"','""');
 let requests=0,token='test-token',status=200;
 const fallbackModule={...module,store:{...store,$onAction:undefined},env:true,cookie:()=>token};
 const fallbackContext=vm.createContext({module:fallbackModule,crypto:webcrypto,TextEncoder,Uint8Array,AbortSignal,
   window:{__TAURI_INTERNALS__:{metadata:{currentWindow:{label:'main'}}}},setTimeout,clearTimeout,
   fetch:async(url,options)=>{requests++;assert.equal(url,'https://api-wutheringwaves-wuwatappo.kurogames-global.com/api/frontend/user/me');
     assert.equal(options.method,'GET');assert.equal(options.headers.Authorization,'Bearer test-token');assert.equal(options.redirect,'error');
     return {ok:status===200,status,headers:{get:()=> '120'},json:async()=>({cuid:'private-test-id',total_click_count:3000,
       total_click_consume:1000,left_treasure_chest:50000,right_treasure_chest:60000})};}});
 const deviceScript=stateTemplate.replaceAll('__SLEEPING__','"sleeping"')
   .replaceAll('__CHESTHOST__','"https://api-mc-wuwatappo.kurogames-global.com"')
   .replace('await import(__COMMON__)','module').replaceAll('__ENVIRONMENT__','"env"').replaceAll('__STORE__','"store"')
   .replaceAll('__LOCKED__','"locked"').replaceAll('__USERINFO__','"user"').replaceAll('__DECODE__','"decode"').replaceAll('__COOKIE__','"cookie"');
 let asleep=true,changed=false;
 const deviceContext={...fallbackContext,module:{...fallbackModule,sleeping:()=>asleep,user(){throw Error('unexpected device migration')}},
   fetch:async(url,options)=>{
     assert.equal(url,'https://api-mc-wuwatappo.kurogames-global.com/api/frontend/user/me');
     assert.equal(options.method,'GET');
     return {ok:true,json:async()=>{if(changed)token='new';return {code:0}}};
   }};
 const device=await vm.runInNewContext('(async()=>{'+deviceScript+'return {snapshot,readServer,queryUser}})()',deviceContext);
 assert(device.snapshot().deviceSleeping&&device.snapshot().locked);
 await assert.rejects(device.readServer(),/账号或更新状态/);
 asleep=false;assert(!device.snapshot().locked);
 assert.equal(device.snapshot().accountKey,state.accountKey);
 assert.equal((await device.queryUser()).code,0);
 changed=true;await assert.rejects(device.queryUser(),{name:'AccountChanged'});token='test-token';
 const fallback=await vm.runInContext('(async()=>{'+globalScript+'return {snapshot,readServer,queryUser,failure}})()',fallbackContext);
 assert.equal(fallback.snapshot().accountKey,globalKey);await fallback.readServer();assert.equal(requests,1);
 assert(!JSON.stringify(fallback.snapshot()).includes(token));
 token='';await assert.rejects(fallback.queryUser());assert.equal(requests,1);token='test-token';
 status=429;await assert.rejects(fallback.queryUser(),error=>{const info=fallback.failure(error,'query');assert.equal(info.httpStatus,429);assert.equal(info.retryAfterMs,120000);return true});
 status=401;await assert.rejects(fallback.queryUser(),error=>error.httpStatus===401);
 fallbackModule.env=false;await assert.rejects(fallback.readServer());assert.equal(requests,3);
 assert(!JSON.stringify(state).includes('private-test-id'));assert.equal(state.claimBusy,false);
 vm.runInContext('globalThis.__TAPPO_HELPER_TX__={busy:true,accountKey:'+JSON.stringify(state.accountKey)+'}',context);assert.equal(api.snapshot().claimBusy,true);
 vm.runInContext('globalThis.__TAPPO_HELPER_TX__=null',context);
 const dated=api.failure({response:{status:429,headers:{get:()=>new Date(now+3600000).toUTCString()}}},'query');assert(dated.retryAfterMs>=3599000,'long Retry-After was shortened');
 const first=api.readServer();now=1;
 const joined=api.readServer();const [baseline,shared]=await Promise.all([first,joined]);assert.equal(calls,1,'parallel reads were not joined');
 assert.equal(shared.queryStartedAt,0,'joined query inherited the later caller timestamp');
 assert.equal(shared.observedAt,1);
 now=1000;const reused=await api.readServer(undefined,baseline);
 assert.equal(reused.observedAt,baseline.observedAt);assert.equal(calls,1,'valid claim baseline caused a second query');
 const delayed=api.readServer();await drain();assert.equal(calls,1,'query spacing ignored');
 now=2000;for(const [id,t]of [...timers])if(t.at<=now){timers.delete(id);t.fn()};await delayed;assert.equal(calls,2);
 now=4000;mode='limited';let error;try{await api.readServer()}catch(e){error=e};assert(error);assert.equal(api.failure(error,'query').httpStatus,429);
 assert(error.retryAfterMs>=120000);const count=calls;await assert.rejects(api.readServer());assert.equal(calls,count,'retry-after ignored');
 const limitedFailure=api.failure(error,'query');assert(limitedFailure.retryAfterMs>=limitedFailure.requiredRetryAfterMs,'required wait exceeds automatic query delay');
 await assert.rejects(api.readServer(),e=>{const waitingFailure=api.failure(e,'query');assert(waitingFailure.retryAfterMs>=waitingFailure.requiredRetryAfterMs,'cached query wait omitted required deadline');return true});
 assert.equal(api.retryQuery(),120000,'manual retry bypassed rate limit');await assert.rejects(api.readServer());assert.equal(calls,count);
 now=124000;mode='success';await api.readServer();assert.equal(calls,count+1);
 now=130000;mode='hang';const hung=api.readServer(undefined,baseline);const rejected=assert.rejects(hung);await drain();const hangingCalls=calls;
 now=138000;for(const [id,t]of [...timers])if(t.at<=now){timers.delete(id);t.fn()};await rejected;await drain();
 mode='success';now=144000;await api.readServer();assert.equal(calls,hangingCalls+1,'permanent pending read prevented recovery');
 now=146000;mode='offline';await assert.rejects(api.readServer(),error=>{
   const info=api.failure(error,'query');
   assert.equal(info.errorType,'NetworkError');
   assert.equal(info.retryAfterMs,5500);assert.equal(info.requiredRetryAfterMs,2000);
   for(const stage of ['request','verify','reward-verify'])assert.equal(api.failure(error,stage).errorType,'Error');
   return true;
 });
 const failedCalls=calls;
 for(const name of ['Error','TypeError','TimeoutError','AbortError'])assert.equal(api.failure({name},'query').errorType,name);
 assert.equal(api.failure({name:'UnknownError'},'query').errorType,'Error');
 assert.equal(api.retryQuery(),2000,'manual retry bypassed minimum query spacing');now=148000;
 assert.equal(api.retryQuery(),0);mode='success';await api.readServer();assert.equal(calls,failedCalls+1,'manual retry retained ordinary backoff');
 now=150000;mode='retry-after';await assert.rejects(api.readServer());assert.equal(api.retryQuery(),120000,'manual retry bypassed non-429 Retry-After');
 mode='success';now=270000;await api.readServer();
 const originalUser=module.user;
 for(const scenario of ['foreign','switch','missing']){
   now+=65000;
   module.user=async()=>{
     const data=await originalUser();
     if(scenario==='switch')store.userInfo.cuid='other';
     if(scenario==='foreign')data.cuid='other';
     if(scenario==='missing')delete data.cuid;
     return data;
   };
   await assert.rejects(api.readServer(),error=>{
     const info=api.failure(error,'query');
     assert.equal(info.errorType,scenario==='missing'?'Error':'AccountChanged');
     assert.equal(api.failure(error,'verify').errorType,'Error');
     assert.equal(info.requiredRetryAfterMs,2000);
     assert(!JSON.stringify(info).includes('other'));
     return true;
   });
   store.userInfo.cuid='private-test-id';
 }
 module.user=originalUser;
 // Reopening the state view must share the listener and must not infer an ACK from a gross count.
 api=await vm.runInContext('(async()=>{'+script+'return {snapshot,readServer,claimClickNum,beginNativeCooldown,syncNativeCooldown}})()',context);
 assert.equal(api.claimClickNum(3000,api.snapshot()),3000);
 store.serverClickTotal=3006;assert.equal(api.claimClickNum(3000,api.snapshot()),null);
 action('applyClickReportSuccess',[3006],()=>{store.serverClickTotal=3006;store.localClickCount=0;});
 assert.equal(api.claimClickNum(3000,api.snapshot()),3006);
 action('updateUserInfo',[],()=>{store.serverClickConsume=2000;});
 assert.equal(api.claimClickNum(3000,api.snapshot()),3006);
 action('applyChestClickConsume',[],()=>{store.serverClickTotal=3012;});
 assert.equal(api.claimClickNum(3000,api.snapshot()),null);
 action('applyClickReportSuccess',[3012],()=>{});
 assert.equal(api.claimClickNum(3000,api.snapshot()),3012);
 const reportKey='__TAPPO_HELPER_CLICK_REPORT__';
 delete context[reportKey].observerVersion;
 delete context[reportKey].regressedTotal;
 api=await vm.runInContext('(async()=>{'+script+'return {snapshot,readServer,claimClickNum,beginNativeCooldown,syncNativeCooldown}})()',context);
 assert.equal(api.claimClickNum(3000,api.snapshot()),3012,'listener upgrade lost valid evidence');
 action('updateUserInfo',[],()=>{store.serverClickTotal=3000;});
 assert.equal(api.claimClickNum(3000,api.snapshot()),null,'regressed store reused stale query');
 const legacy=context[reportKey];delete legacy.observerVersion;
 api=await vm.runInContext('(async()=>{'+script+'return {snapshot,readServer,claimClickNum,beginNativeCooldown,syncNativeCooldown}})()',context);
 assert.notEqual(context[reportKey],legacy,'listener upgrade retained old invalidation behavior');
 assert.equal(api.snapshot().recentReportTotal,3012,'upgrade dropped active regression guard');
 action('applyClickReportSuccess',[3017],()=>{store.localClickCount=1;});
 assert.equal(api.claimClickNum(3000,api.snapshot()),null,'unusable report released regression guard');
 store.localClickCount=0;
 assert.equal(api.claimClickNum(3012,api.snapshot()),3012,'caught-up query was blocked');
 const lostAt=now;
 now+=29999;assert.equal(api.claimClickNum(3000,api.snapshot()),null);
 now++;assert.equal(api.claimClickNum(3000,api.snapshot()),3000);
 now=lostAt;
 action('applyClickReportSuccess',[3015],()=>{store.serverClickTotal=3015;});
 assert.equal(api.claimClickNum(3000,api.snapshot()),3015);
 assert.equal(api.snapshot().recentReportTotal,null);
 delete context[reportKey].observerVersion;
 delete context[reportKey].regressedTotal;
 store.serverClickTotal=3016;
 api=await vm.runInContext('(async()=>{'+script+'return {snapshot,readServer,claimClickNum,beginNativeCooldown,syncNativeCooldown}})()',context);
 assert.equal(api.snapshot().reportedClickTotal,null,'upgrade migrated stale evidence');
 now=271000;const beforeChange=calls,changedWhileWaiting=api.readServer();
 action('updateUserInfo',[],()=>{store.userInfo.cuid='other';});
 now=272000;for(const [id,t]of [...timers])if(t.at<=now){timers.delete(id);t.fn()};await assert.rejects(changedWhileWaiting);
 assert.equal(api.snapshot().accountKey,null);await assert.rejects(api.readServer());
 assert.equal(calls,beforeChange,'query sent after account change');
 action('updateUserInfo',[],()=>{store.userInfo.cuid='private-test-id';});
 assert.equal(api.claimClickNum(3000,api.snapshot()),null);
 const key='__TAPPO_HELPER_NATIVE_COOLDOWN__',applied=[];
 const capture=(owner='worker')=>{
   assert.ok(api.beginNativeCooldown(owner));
   const probe=context[key];
   probe.apply=(bound,cuid,side,deadline)=>applied.push([bound,cuid,side,deadline]);
   return probe;
 };
 let probe=capture();
 assert.equal(api.beginNativeCooldown('worker'),null);
 store.userInfo.left_treasure_chest=300000;
 api.syncNativeCooldown('left',200000,300000);
 store.userInfo.left_treasure_chest=310000;
 api.syncNativeCooldown('left',300000,310000);
 store.userInfo.right_treasure_chest=320000;
 api.syncNativeCooldown('right',200000,320000);
 assert.equal(applied.length,0,'native scope was used before debugger cleanup');
 store.userInfo.right_treasure_chest=330000;
 probe.complete(true);
 probe.complete(true);
 assert.deepEqual(applied,[[store,'private-test-id','left',310000]],'queued refresh replayed an obsolete or duplicate deadline');
 api.syncNativeCooldown('right',320000,330000);
 assert.deepEqual(applied[1],[store,'private-test-id','right',330000]);
 vm.runInContext('globalThis.'+key+'=undefined',context);
 probe=capture();
 api.syncNativeCooldown('left',300000,310000);
 action('updateUserInfo',[],()=>{store.userInfo.cuid='other';});
 probe.complete(true);
 assert.equal(applied.length,2,'queued cooldown crossed an account change');
 action('updateUserInfo',[],()=>{store.userInfo.cuid='private-test-id';});
 vm.runInContext('globalThis.'+key+'=undefined',context);
 probe=capture();
 api.syncNativeCooldown('left',300000,310000);
 probe=capture('reconnected-worker');
 probe.complete(false);
 probe.complete(true);
 api.syncNativeCooldown('left',300000,310000);
 assert.equal(applied.length,2,'failed capture applied or replayed a cooldown');
 // The native notification listener can see a success before Pinia is discovered.
 const nativeEvents=new Map();
 let clock=100, observeAction;
 const startupStore={isLoggedIn:true,userInfo:{cuid:'first-account'},serverClickTotal:3000,localClickCount:0,
   $onAction(cb){observeAction=cb;return ()=>{};}};
 const timings=vm.runInNewContext(reportSource+';observeClickReportTiming();({observeClickReports,clickReportTiming})',{
   Date:{now:()=>clock},window:{addEventListener(name,fn){nativeEvents.set(name,fn);}}
 });
 clock=110;nativeEvents.get('cat-auth-login-success')();
 clock=120;nativeEvents.get('cat-click-report-success')();
 clock=130;const startup=timings.observeClickReports(startupStore,'fixture');
 const before=timings.clickReportTiming(startup,'first-account');
 assert.equal(before.loginAt,110);
 assert.equal(before.firstNativeSuccessAt,120);
 assert.equal(before.listenerAt,130);
 assert.equal(before.nativeSuccessAccountKnown,false);
 assert.equal(before.firstStoreSuccessAt,null);
 assert.equal(startup.total,null,'passive timing fabricated claim evidence');
 let callback;
 clock=140;observeAction({name:'applyClickReportSuccess',args:[3000],after:fn=>{callback=fn;}});
 callback();nativeEvents.get('cat-click-report-success')();
 assert.equal(timings.clickReportTiming(startup,'first-account').firstStoreSuccessAt,140);
 clock=150;observeAction({name:'applyChestClickConsume',args:[1000],after(){}});
 assert.equal(timings.clickReportTiming(startup,'first-account').evidenceLostReason,'manual-consume');
 assert.equal(startup.total,null);
 clock=160;nativeEvents.get('cat-auth-logout')();
 clock=170;observeAction({name:'updateUserInfo',args:[],after:fn=>{callback=fn;}});
 startupStore.userInfo={cuid:'second-account'};callback();
 clock=180;nativeEvents.get('cat-auth-login-success')();
 const switched=timings.clickReportTiming(startup,'second-account');
 assert.equal(switched.loginAt,180);
 assert.equal(switched.accountStoreReadyAt,170);
 assert.equal(switched.firstStoreSuccessAt,null);
 assert.equal(switched.evidenceLostAt,null);
 assert.equal(switched.firstNativeSuccessAt,null);
 assert.ok(!JSON.stringify(switched).includes('second-account'));
 console.log('PASS: state/query checks; account hashing, shared reads, and retry.');
})().catch(e=>{console.error(e);process.exitCode=1});
