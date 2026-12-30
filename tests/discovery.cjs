// Run with Node.js for development checks; the distributed helper needs no Node runtime.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const source = fs.readFileSync(path.join(__dirname, '../src/Bridge/discover.js'), 'utf8')
  .replace('__REPORT_OBSERVER__',fs.readFileSync(path.join(__dirname,'../src/Bridge/report.js'),'utf8'));
const boundary = source.lastIndexOf('try{return {profile:await discoverProfile()}');
assert(boundary > 0);
const testSource = source.slice(0, boundary).replaceAll('await import(', 'await loadModule(') +
  'return {discoverProfile,waitForSources,inspectSources,inspectCountMode,inspectModule,inspectClickModule,discoveryFailure};})()';
const main = 'case"boost-local-clicks":{const t=Math.max(0,Math.floor(Number(e.delta)||0));t>0&&(R.addLocalClickCount(t),Sn())}' +
  ' "cat-panel-action"';
const common = 'function userInfo(){} function isForceUpdateLocked(){}';
const quit = 'function q(){invoke("exit_app")}export{q as quitApp}';
const assets = { '/assets/common-A.js': common, '/assets/main-A.js': main, '/assets/quitApp-A.js': quit, '/assets/count-A.js':'"save_key_press_count"' };
const paths = Object.keys(assets);
let checks = 0;
function check(value) { assert(value); checks++; }
async function fixture(resources, overrides = {}, modules = {}) {
  let now = 0, ticks = 0;
  const reads = [];
  const context = {
    URL, AbortSignal,
    Date: { now: () => now },
    location: new URL('http://tauri.localhost/'),
    window: { __TAURI_INTERNALS__: { metadata: { currentWindow: { label: 'main' } }, invoke() { throw Error('unexpected native call'); } } },
    loadModule: async p => { if(!modules[p])throw Error('unexpected module: '+p);return modules[p]; },
    document: { scripts: [] },
    performance: { getEntriesByType: () => resources(ticks).map(name => ({ name })) },
    setTimeout: (callback, ms) => { ticks++; now += ms; callback(); },
    fetch: async p => { reads.push(p); return { ok: true, text: async () => (overrides[p] ?? assets[p]) }; },
  };
  const api = await vm.runInNewContext(testSource, context);
  return { api, reads, ticks: () => ticks, observedReport:()=>context.__TAPPO_HELPER_CLICK_REPORT__?.total };
}
(async () => {
  let f = await fixture(() => paths);
  check(f.api.inspectSources(await f.api.waitForSources()) === '/assets/quitApp-A.js');
  check(f.ticks() === 0);
  check(f.api.inspectCountMode(Object.entries(assets))==='event');
  const nativeMain='case"pet-clap":if(locked())break;store.incrementLocalClickCount(),animate(); "cat-panel-action"';
  const nativeCommon=common+' incrementLocalClickCount(){this.localClickCount>=Number.MAX_SAFE_INTEGER||(this.localClickCount+=1)}';
  const nativeAssets={...assets,'/assets/main-A.js':nativeMain,'/assets/common-A.js':nativeCommon};
  f=await fixture(()=>paths,nativeAssets);
  check(f.api.inspectSources(await f.api.waitForSources())==='/assets/quitApp-A.js');
  check(f.api.inspectCountMode(Object.entries(nativeAssets))==='increment');
  const pausedCommon=nativeCommon.replace('(){this.localClickCount>=','(){clickInputPaused||this.localClickCount>=');
  const pausedAssets={...nativeAssets,'/assets/common-A.js':pausedCommon};
  check(f.api.inspectSources(Object.entries(pausedAssets))==='/assets/quitApp-A.js');
  check(f.api.inspectCountMode(Object.entries(pausedAssets))==='increment');
  for(const invalid of [pausedCommon.replace('+=1','+=2'),pausedCommon.replace('clickInputPaused||','clickInputPaused&&'),pausedCommon.replace('Number.MAX_SAFE_INTEGER','100')]) {
    assert.throws(()=>f.api.inspectSources(Object.entries({...pausedAssets,'/assets/common-A.js':invalid})),/原生计数契约/);checks++;
  }
  assert.throws(()=>f.api.inspectSources(Object.entries({...nativeAssets,'/assets/common-A.js':common})),/原生计数契约/);checks++;
  assert.throws(()=>f.api.inspectSources(Object.entries({...nativeAssets,'/assets/common-A.js':nativeCommon.replace('+=1','+=2')})),/原生计数契约/);checks++;
  assert.throws(()=>f.api.inspectSources(Object.entries({...nativeAssets,'/assets/main-A.js':nativeMain.replace('incrementLocalClickCount()','setLocalClickCount(1)')})),/原生计数契约/);checks++;

  const module=vm.runInNewContext(`(()=>{
    const transport={get(){throw Error('must not request')},post(){throw Error('must not claim')}};
    const lock={value:false};
    function userInfo(){return transport.get("api/frontend/user/me",{},{})}
    function getBagList(){return transport.post("api/frontend/bags/list",{},{})}
    function openChest(e){return transport.post("api/frontend/chests/open",{place:e.place,click_num:e.click_num},{})}
    function isForceUpdateLocked(){return lock.value}
    function isApiSuccess(c){return c===0}
    function unwrapApiData(e){const c=Number(e?.code);if(!Number.isFinite(c)||!isApiSuccess(c))throw Error('invalid');return e.data??e.result}
    return {a:'cn-cn-prod',b:{isLoggedIn:true,totalClickCount:0,cumulativeClickCount:0,localClickCount:0,serverClickConsume:0,serverClickTotal:0,
      userInfo:{},addLocalClickCount(){},applyClickReportSuccess(){},applyChestClickConsume(){},updateUserInfo(){},$onAction(){}},
      c:userInfo,d:openChest,e:isForceUpdateLocked,f:unwrapApiData,g:getBagList};
  })()`);
  check(f.api.inspectModule(module).openChest==='d');
  check(f.api.inspectModule({...module,a:'global-global-prod'}).environment==='a');
  const globalSource='const APP_REGION="GLOBAL";normalizeClickCacheEnvironmentPart("global-prod","unknown");'+
    'ApiHost="https://api-wutheringwaves-wuwatappo.kurogames-global.com";'+String(module.c)+';Authorization:`Bearer ${t}`;export{isGlobalApp as region,isDomesticApp as domestic}';
  const globalModule={...module,a:undefined,c:undefined,region:true,domestic:false,
    cookie:vm.runInNewContext('(e=>{const t=`kuro_${e}=`,n=document.cookie.split(";");return null})')};
  const mapping=f.api.inspectModule(globalModule,globalSource);
  check(mapping.environment==='region'&&mapping.userInfo===''&&mapping.cookie==='cookie');
  const domesticSource='const APP_REGION="CN";normalizeClickCacheEnvironmentPart("cn-prod","unknown");'+
    'export{isGlobalApp as region,isDomesticApp as domestic}';
  const domesticModule={...module,a:undefined,region:false,domestic:true};
  const domesticMapping=f.api.inspectModule(domesticModule,domesticSource);
  check(domesticMapping.environment==='domestic'&&domesticMapping.userInfo==='c'&&domesticMapping.cookie==='');
  assert.throws(()=>f.api.inspectModule({...domesticModule,region:true},domesticSource),/应用环境/);checks++;
  assert.throws(()=>f.api.inspectModule({...domesticModule,domestic:false},domesticSource),/应用环境/);checks++;
  assert.throws(()=>f.api.inspectModule(domesticModule,domesticSource.replace('cn-prod','cn-test')),/应用环境/);checks++;
  assert.throws(()=>f.api.inspectModule({...domesticModule,c:undefined},domesticSource),/只读用户接口/);checks++;
  const toastModule=vm.runInNewContext(`({
    cookie:e=>{const t=\`kuro_\${e}=\`,n=document.cookie.split(";");return null},
    toast:function showApiErrorToast(e){return showToast(resolveApiErrorMessage(e))},
    renew:async function renewTokenIfNeeded(){}
  })`);
  const quietSource=domesticSource+';function showApiErrorToast('; // Source contracts are inspected, never executed.
  const quietContract=quietSource+'ApiHost="https://api-mc-wuwatappo.kurogames-global.com";Authorization:`Bearer ${t}`';
  const quietMapping=f.api.inspectModule({...domesticModule,...toastModule},quietContract);
  check(quietMapping.chestHost==='https://api-mc-wuwatappo.kurogames-global.com'&&quietMapping.chestCookie==='cookie'&&quietMapping.chestToast==='toast'&&quietMapping.chestRenew==='renew');
  assert.throws(()=>f.api.inspectModule({...domesticModule,...toastModule},quietContract.replace('api-mc-wuwatappo','other')),/静默领取/);checks++;
  assert.throws(()=>f.api.inspectModule({...domesticModule,...toastModule,toast:undefined},quietContract),/领取错误提示/);checks++;
  assert.throws(()=>f.api.inspectModule({...domesticModule,...toastModule,cookie:undefined},quietContract),/领取凭据/);checks++;
  const currentAuth='function withAuthHeader(e,t){const n=getCookie("infoToken");if(!n){const o=toApiLogPath(e);if(o.startsWith("api/frontend/")){const r=new ApiBusinessError(10002);throw r}return t}const s=t??{};return s.headers={...s.headers??{},Authorization:`Bearer ${n}`},s}';
  const deviceUser=vm.runInNewContext('(async function userInfo(e=getCookie("infoToken")??void 0,t={}){const n={...t,expectedInfoToken:e},s=await client.get("api/frontend/user/me",{},n);return s})');
  const deviceAuth=currentAuth.replace('{const n=', '{if(t?.deviceRemovalTicket){return{headers:{Authorization:`Bearer ${o}`}}}const n=')
    .replace('if(!n)', 'if(t?.expectedInfoToken!==void 0&&t.expectedInfoToken!==n){const o=new ApiBusinessError(10002);throw o.staleSession=!0,o}if(!n)');
  const deviceModule={...domesticModule,...toastModule,c:deviceUser,
    sleep:vm.runInNewContext('(function isDeviceSessionSleeping(){return!!getCookie("infoToken")&&getCookie("deviceSleeping")==="1"})'),
    toast:vm.runInNewContext('(function showApiErrorToast(e,t){const n=t??resolveApiErrorMessage(e);if(parseApiErrorCode(e)===12001){limit()}else showToast(n)})')};
  const deviceSource=quietContract.replace('Authorization:`Bearer ${t}`',deviceAuth)+deviceUser;
  const cn=f.api.inspectModule(deviceModule,deviceSource);
  check(cn.sleeping==='sleep'&&cn.cookie==='cookie'&&cn.environment==='domestic');
  const overseas=globalSource.replace(String(module.c),String(deviceUser)).replace('Authorization:`Bearer ${t}`',deviceAuth);
  const intl=f.api.inspectModule({...deviceModule,region:true,domestic:false},overseas);
  check(intl.sleeping==='sleep'&&intl.environment==='region'&&intl.userInfo==='');
  assert.throws(()=>f.api.inspectModule({...deviceModule,sleep:undefined},deviceSource),/设备休眠/);checks++;
  assert.throws(()=>f.api.inspectModule(deviceModule,deviceSource.replace('Bearer ${n}','Bearer ${o}')),/静默领取/);checks++;
  const guarded='function xt(){me.value||A.incrementLocalClickCount()}case"pet-clap":if(me.value||Oe())break;xt(),Oo(),gt();break';
  const count=s=>f.api.inspectCountMode([['main',s+' "cat-panel-action"'],['shared',pausedCommon.replace('function userInfo(){}',String(deviceUser))]]);
  check(count(guarded)==='increment');
  assert.throws(()=>count(guarded.replace('me.value||A','other.value||A')),/原生计数/);checks++;
  const currentToast=vm.runInNewContext('(function showApiErrorToast(e,t){return isSilentApiError(e)||typeof e==="object"&&e!==null&&API_ERROR_TOASTED in e?!1:(showToast(t??resolveApiErrorMessage(e)),typeof e==="object"&&e!==null&&Object.defineProperty(e,API_ERROR_TOASTED,{value:!0}),!0)})');
  const currentContract=quietContract.replace('Authorization:`Bearer ${t}`',currentAuth);
  const currentModule={...domesticModule,...toastModule,toast:currentToast};
  check(f.api.inspectModule(currentModule,currentContract).chestToast==='toast');
  assert.throws(()=>f.api.inspectModule(currentModule,currentContract.replace('getCookie("infoToken")','getCookie("other")')),/静默领取/);checks++;
  assert.throws(()=>f.api.inspectModule(currentModule,currentContract.replace('Bearer ${n}','Bearer ${t}')),/静默领取/);checks++;
  assert.throws(()=>f.api.inspectModule({...currentModule,toast:vm.runInNewContext('(function showApiErrorToast(e,t){return showToast(t)})')},currentContract),/领取错误提示/);checks++;
  assert.throws(()=>f.api.inspectModule({...globalModule,region:false},globalSource),/应用环境/);checks++;
  assert.throws(()=>f.api.inspectModule(globalModule,globalSource.replace('global-prod','global-test')),/应用环境/);checks++;
  assert.throws(()=>f.api.inspectModule({...globalModule,cookie:undefined},globalSource),/登录凭据/);checks++;
  for(const environment of ['global-prod','global-test','cn-cn-test','unknown',undefined]) {
    assert.throws(()=>f.api.inspectModule({...module,a:environment}),/应用环境/);checks++;
  }
  assert.throws(()=>f.api.inspectModule({...module,otherEnvironment:'global-global-prod'}),/应用环境/);checks++;
  assert.throws(()=>f.api.inspectModule({...module,g:undefined}),/背包查询接口/);checks++;
  check(f.api.inspectModule({...module,g:undefined,bagAlias:module.g}).bagList==='bagAlias');
  check(f.api.inspectModule({...module,b:{...module.b,addLocalClickCount:undefined,incrementLocalClickCount(){}}}).store==='b');
  assert.throws(()=>f.api.inspectModule({...module,b:{...module.b,addLocalClickCount:undefined}}),/计数状态/);checks++;
  check(f.api.inspectModule({...module,d:undefined,newAlias:module.d}).openChest==='newAlias');
  assert.throws(()=>f.api.inspectModule({...module,d:undefined}),error=>{check(f.api.discoveryFailure(error).failureKind==='incompatible');return /宝箱领取接口/.test(error.message)});checks++;
  check(f.api.discoveryFailure(new Error('fetch timed out')).failureKind==='connection-failed');
  assert.throws(()=>f.api.inspectModule({...module,duplicate:module.d}),/宝箱领取接口/);checks++;
  assert.throws(()=>f.api.inspectModule({...module,b:{...module.b,applyChestClickConsume:undefined}}),/计数状态/);checks++;
  assert.throws(()=>f.api.inspectModule({...module,b:{...module.b,updateUserInfo:undefined}}),/计数状态/);checks++;
  const persistence=vm.runInNewContext(`({async save(e,n){const count=e??store.localClickCount;try{if(n?.force)await invoke("save_key_press_count",{count})}catch(e){console.warn('[localClickCount] save failed',e)}}})`);
  check(f.api.inspectClickModule(persistence)==='save');
  assert.throws(()=>f.api.inspectClickModule({}),/保存能力/);checks++;
  assert.throws(()=>f.api.inspectClickModule({...persistence,duplicate:persistence.save}),/保存能力/);checks++;

  let listener, subscriptions=0;
  const store={...module.b,userInfo:{cuid:'fixture'},
    $onAction(fn,detached){check(detached);listener=fn;subscriptions++;return ()=>{};}};
  f=await fixture(t=>{
    if(t<2)return [paths[0]];
    if(t===2){
      check(typeof listener==='function');
      let after;
      listener({name:'applyClickReportSuccess',args:[123],after:fn=>{after=fn;}});
      store.serverClickTotal=123;
      after();
    }
    return paths;
  },{}, {
    [paths[0]]:{...module,b:store},
    [paths[2]]:{quitApp(){invoke("exit_app");}},
    [paths[3]]:persistence
  });
  const profile=await f.api.discoverProfile();
  check(profile.commonPath===paths[0]&&profile.environment==='cn-cn-prod');
  check(subscriptions===1&&f.observedReport()===123);

  // CDP is ready but the lazy main module and its dependencies arrive later.
  f = await fixture(t => t < 4 ? [paths[0]] : paths);
  check(f.api.inspectSources(await f.api.waitForSources()) === '/assets/quitApp-A.js');
  check(f.ticks() === 4 && f.reads.length === 4);

  f = await fixture(() => paths.flatMap(p => [p, 'http://tauri.localhost' + p + '?cached=1'])
    .concat('http://other.local/assets/main-A.js', '/api/account'));
  check((await f.api.waitForSources()).length === 4 && f.reads.length === 4);

  f = await fixture(() => [paths[0]]);
  await assert.rejects(f.api.waitForSources(), error=>{check(f.api.discoveryFailure(error).failureKind==='main-not-ready');return /主界面资源未就绪或版本不兼容/.test(error.message)}); checks++;
  check(f.ticks() === 32 && f.reads.length === 1);

  f = await fixture(() => []);
  await assert.rejects(f.api.waitForSources(), error=>{check(f.api.discoveryFailure(error).failureKind==='main-not-ready');return /主界面资源未就绪或版本不兼容/.test(error.message)}); checks++;
  check(f.reads.length === 0);

  f = await fixture(() => paths.concat('/assets/other-A.js'), { '/assets/other-A.js': main });
  assert.throws(() => f.api.inspectSources([...Object.entries(assets), ['/assets/other-A.js', main]]), /补数处理器缺失或不唯一/); checks++;
  assert.throws(() => f.api.inspectSources(Object.entries({...assets, '/assets/main-A.js': main.replace('Math.floor', 'Math.round')})), /入口契约已变化/); checks++;
  assert.throws(() => f.api.inspectSources(Object.entries({...assets, '/assets/quitApp-A.js': 'unsupported'})), /正常退出能力/); checks++;

  f = await fixture(() => Array.from({length: 81}, (_, i) => '/assets/a' + i + '.js'));
  await assert.rejects(f.api.waitForSources(), /应用资源列表异常/); checks++;
  check(f.reads.length === 0);
  console.log('PASS: ' + checks + ' discovery checks; no desktop app or account access.');
})().catch(error => { console.error(error); process.exitCode = 1; });
