(async()=>{// These checks describe capabilities, not release versions or generated aliases.
__REPORT_OBSERVER__
class ContractError extends Error {}
class MainNotReadyError extends Error {}
const deviceQuery=/async function userInfo\((\w+)=getCookie\("infoToken"\)\?\?void 0,(\w+)=\{\}\)\{const (\w+)=\{\.\.\.\2,expectedInfoToken:\1\},\w+=await \w+\.get\("api\/frontend\/user\/me",\{\},\3\),/;
const isSharedSource=source=>(source.includes('function userInfo()')||deviceQuery.test(source))&&source.includes('function isForceUpdateLocked()');
function hasBearerAuth(source) {
  const auth=source.match(/function withAuthHeader\(\w+,(\w+)\)\{(?:if\(\1\?\.deviceRemovalTicket\)\{.{0,180}?\}\})?const (\w+)=getCookie\("infoToken"\);(?:if\(\1\?\.expectedInfoToken!==void 0&&\1\.expectedInfoToken!==\2\)\{.{0,120}?throw \w+\.staleSession=!0,\w+\})?if\(!\2\)\{.{0,450}?return \1\}const (\w+)=\1\?\?\{\};return /);
  if(!auth)return source.includes('Authorization:`Bearer ${t}`');
  const [, , token, options]=auth;
  const header=options+'.headers={...'+options+'.headers??{},Authorization:`Bearer ${'+token+'}`},'+options+'}';
  return source.startsWith(header,auth.index+auth[0].length);
}
function inspectModule(m, source = '') {
  const unique = (predicate, label) => {
    const keys = Object.keys(m).filter(k => predicate(m[k]));
    if (keys.length !== 1) throw new ContractError('兼容性检查失败：' + label + '缺失或不唯一');
    return keys[0];
  };
  const fn = (name, pattern) => v => typeof v === 'function' && v.name === name && pattern.test(Function.prototype.toString.call(v));
  // New builds keep the cache environment private. Validate both region flags
  // and the cache namespace; only Global needs the private userInfo fallback.
  let globalEnvironment = null;
  let domesticEnvironment = null;
  if (!Object.values(m).some(v => v === 'cn-cn-prod' || v === 'global-global-prod')) {
    const exported = source.slice(source.lastIndexOf('export{'));
    const globalKey = exported.match(/\bisGlobalApp as (\w+)\b/)?.[1];
    const domesticKey = exported.match(/\bisDomesticApp as (\w+)\b/)?.[1];
    if (globalKey && domesticKey && m[globalKey] === false && m[domesticKey] === true &&
        source.includes('const APP_REGION="CN"') &&
        source.includes('normalizeClickCacheEnvironmentPart("cn-prod","unknown")')) {
      domesticEnvironment = domesticKey;
    } else {
      if (!globalKey || !domesticKey || m[globalKey] !== true || m[domesticKey] !== false ||
          !source.includes('const APP_REGION="GLOBAL"') ||
          !source.includes('normalizeClickCacheEnvironmentPart("global-prod","unknown")') ||
          !source.includes('ApiHost="https://api-wutheringwaves-wuwatappo.kurogames-global.com"') ||
          !/function userInfo\(\)\{return \w+\.get\("api\/frontend\/user\/me",\{\},\{\}\)\}/.test(source) ||
          !hasBearerAuth(source)) throw new ContractError('兼容性检查失败：应用环境或只读查询契约');
      globalEnvironment = globalKey;
    }
  }
  const deviceAware=Object.values(m).includes('cn-cn-prod')&&deviceQuery.test(source);
  const exports = {
    environment: domesticEnvironment || globalEnvironment || unique(v => v === 'cn-cn-prod' || v === 'global-global-prod', '应用环境'),
    cookie: globalEnvironment ? unique(v => typeof v === 'function' && /^\w+=>\{const \w+=`kuro_\$\{\w+\}=`,\w+=document\.cookie\.split\(";"\)/.test(String(v)), '登录凭据读取接口') : '',
    store: unique(v => v && typeof v === 'object' && typeof v.isLoggedIn === 'boolean' &&
      ['totalClickCount','cumulativeClickCount','localClickCount','serverClickConsume','serverClickTotal'].every(k => Number.isSafeInteger(v[k]) && v[k] >= 0) &&
      (typeof v.addLocalClickCount === 'function' || typeof v.incrementLocalClickCount === 'function') && typeof v.applyClickReportSuccess === 'function' && typeof v.applyChestClickConsume === 'function' && typeof v.updateUserInfo === 'function' && typeof v.$onAction === 'function' && 'userInfo' in v, '计数状态'),
    locked: unique(fn('isForceUpdateLocked', /^function isForceUpdateLocked\(\)\{return \w+\.value\}$/), '更新锁'),
    userInfo: globalEnvironment ? '' : unique(fn('userInfo', deviceAware?deviceQuery:/^function userInfo\(\)\{return \w+\.get\("api\/frontend\/user\/me",\{\},\{\}\)\}$/), '只读用户接口'),
    bagList: unique(fn('getBagList', /^function getBagList\(\)\{return \w+\.post\("api\/frontend\/bags\/list",\{\},\{\}\)\}$/), '背包查询接口'),
    openChest: unique(fn('openChest', /^function openChest\((\w+)\)\{return \w+\.post\("api\/frontend\/chests\/open",\{place:\1\.place,click_num:\1\.click_num\},\{\}\)\}$/), '宝箱领取接口'),
    decode: unique(fn('unwrapApiData', /Number\(\w+\?\.code\).*Number\.isFinite.*isApiSuccess.*\.data\?\?\w+\.result/s), '响应解码')
  };
  const localeKey=source.slice(source.lastIndexOf('export{')).match(/\bi18n as (\w+)\b/)?.[1];
  exports.locale=localeKey&&typeof m[localeKey]?.global?.locale?.value==='string'?localeKey:'';
  exports.chestHost='';exports.chestCookie='';exports.chestToast='';exports.chestRenew='';
  if (source.includes('function showApiErrorToast(')) {
    const domestic=domesticEnvironment || m[exports.environment]==='cn-cn-prod';
    const host=domestic?'https://api-mc-wuwatappo.kurogames-global.com':'https://api-wutheringwaves-wuwatappo.kurogames-global.com';
    if (!source.includes('ApiHost="'+host+'"') || !hasBearerAuth(source))
      throw new ContractError('兼容性检查失败：静默领取请求契约');
    exports.chestHost=host;
    exports.chestCookie=unique(v=>typeof v==='function'&&/^\w+=>\{const \w+=`kuro_\$\{\w+\}=`,\w+=document\.cookie\.split\(";"\)/.test(String(v)), '领取凭据读取接口');
    exports.chestToast=unique(fn('showApiErrorToast', deviceAware
      ? /const (\w+)=\w+\?\?resolveApiErrorMessage\(\w+\);if\(parseApiErrorCode\(\w+\)===12001\).{0,500}else showToast\(\1\)/
      : /showToast\((?:\w+\?\?)?resolveApiErrorMessage\(/), '领取错误提示接口');
    const renew=Object.keys(m).filter(k=>typeof m[k]==='function'&&m[k].name==='renewTokenIfNeeded');
    if(renew.length>1)throw new ContractError('兼容性检查失败：凭据续期接口不唯一');
    exports.chestRenew=renew[0]||'';
  }
  if(deviceAware){
    if(!exports.chestCookie||exports.chestHost!=='https://api-mc-wuwatappo.kurogames-global.com')
      throw new ContractError('兼容性检查失败：国服只读查询契约');
    exports.cookie=exports.chestCookie;
    // Native userInfo may migrate a legacy device. Use only the read-only query.
    exports.userInfo='';
  }
  // Probe only local pure functions; never call userInfo or a mutation during discovery.
  if (typeof m[exports.locked]() !== 'boolean') throw new ContractError('兼容性检查失败：更新锁返回格式');
  const sample = { probe: true };
  if (m[exports.decode]({ code: 0, data: sample }) !== sample) throw new ContractError('兼容性检查失败：响应解码格式');
  let rejected = false;
  try { m[exports.decode]({}) } catch { rejected = true; }
  if (!rejected) throw new ContractError('兼容性检查失败：无效响应未拒绝');
  return exports;
}

function inspectCountMode(sources) {
  const mains = sources.filter(([, s]) => s.includes('case"boost-local-clicks":') || s.includes('case"pet-clap":'));
  if (mains.length !== 1) throw new ContractError('兼容性检查失败：补数处理器缺失或不唯一');
  const source = mains[0][1];
  if (!sources.some(([, s]) => s.includes('"cat-panel-action"'))) {
    throw new ContractError('兼容性检查失败：补数或宝箱入口契约已变化');
  }
  if (source.includes('case"boost-local-clicks":')) {
    if (!/case"boost-local-clicks":\{const (\w+)=Math\.max\(0,Math\.floor\(Number\(\w+\.delta\)\|\|0\)\);\1>0&&\(\w+\.addLocalClickCount\(\1\)/.test(source))
      throw new ContractError('兼容性检查失败：补数入口契约已变化');
    return 'event';
  }
  const guarded=source.match(/case"pet-clap":if\((\w+)\.value\|\|\w+\(\)\)break;(\w+)\(\),\w+\(\),\w+\(\);break/);
  const guardedIncrement=guarded&&new RegExp('function '+guarded[2]+'\\(\\)\\{'+guarded[1]+
    '\\.value\\|\\|\\w+\\.incrementLocalClickCount\\(\\)\\}').test(source);
  if ((!guardedIncrement&&!/case"pet-clap":if\(\w+\(\)\)break;\w+\.incrementLocalClickCount\(\)/.test(source)) ||
      sources.filter(([, s]) => isSharedSource(s) &&
        // 1.0.5 adds a native input pause guard; keep invoking the original action
        // so a paused counter still fails the per-increment receipt check.
        ['incrementLocalClickCount(){this.localClickCount>=Number.MAX_SAFE_INTEGER||(this.localClickCount+=1)}',
         'incrementLocalClickCount(){clickInputPaused||this.localClickCount>=Number.MAX_SAFE_INTEGER||(this.localClickCount+=1)}']
          .some(contract => s.includes(contract))).length !== 1)
    throw new ContractError('兼容性检查失败：原生计数契约已变化');
  return 'increment';
}

function inspectSources(sources) {
  inspectCountMode(sources);
  const quits = sources.filter(([p, s]) => /\/quitApp-[\w-]+\.js$/.test(p) &&
    s.includes('"exit_app"') && /export\{[^}]*\bas quitApp\b/.test(s));
  if (quits.length !== 1) throw new ContractError('兼容性检查失败：正常退出能力缺失或不唯一');
  return quits[0][0];
}

function inspectClickModule(m) {
  const keys=Object.keys(m).filter(k=>typeof m[k]==='function'&&
    /\b\w+\?\.force\b/.test(String(m[k]))&&String(m[k]).includes('"save_key_press_count"')&&String(m[k]).includes('localClickCount')&&String(m[k]).includes('[localClickCount] save failed'));
  if(keys.length!==1) throw new ContractError('兼容性检查失败：本地计数保存能力缺失或不唯一');
  return keys[0];
}

async function discoverProfile() {
  if (location.hostname !== 'tauri.localhost' || window.__TAURI_INTERNALS__?.metadata?.currentWindow?.label !== 'main' ||
      typeof window.__TAURI_INTERNALS__?.invoke !== 'function') throw new Error('兼容性检查失败：非桌宠主窗口');
  let shared;
  const sources = await waitForSources((path,source)=>{
    // The socket can acknowledge its first report before the rest of discovery finishes.
    if(!shared)shared=inspectSharedModule(path,source).catch(()=>null);
  });
  const quitPath = inspectSources(sources);
  const candidates = sources.filter(([, s]) => isSharedSource(s));
  if (candidates.length !== 1) throw new ContractError('兼容性检查失败：共享状态模块缺失或不唯一');
  const commonPath = candidates[0][0];
  const {exports,store,environment}=await shared??await inspectSharedModule(commonPath,candidates[0][1]);
  exports.countMode=inspectCountMode(sources);
  exports.refreshPanel=sources.some(([,s])=>/case"ready":\w+\(\w+\.value\),\w+\(\);break/.test(s))?'ready':'';
  if(typeof store[exports.countMode==='increment'?'incrementLocalClickCount':'addLocalClickCount']!=='function')
    throw new ContractError('兼容性检查失败：计数动作缺失');
  const clickSources=sources.filter(([,s])=>s.includes('"save_key_press_count"'));
  if(clickSources.length!==1) throw new ContractError('兼容性检查失败：本地计数保存模块缺失或不唯一');
  const clickPath=clickSources[0][0];
  exports.saveClicks=inspectClickModule(await import(clickPath));
  const quit = await import(quitPath);
  if (typeof quit.quitApp !== 'function' || !Function.prototype.toString.call(quit.quitApp).includes('"exit_app"')) {
    throw new ContractError('兼容性检查失败：正常退出接口已变化');
  }
  return { commonPath, quitPath, clickPath, environment, exports };
}

async function inspectSharedModule(commonPath,source) {
  const common=await import(commonPath);
  const exports=inspectModule(common,source);
  const store=common[exports.store], value=common[exports.environment];
  const environment=value===true?(exports.userInfo?'cn-cn-prod':'global-global-prod'):value;
  observeClickReports(store,environment);
  return {exports,store,environment};
}

async function waitForSources(onSharedSource) {
  // Read the router's observed resources without importing the lazy main module.
  const cache = new Map(), deadline = Date.now() + 8000;
  for (;;) {
    const paths = [...new Set([...document.scripts].map(s => s.src).concat(performance.getEntriesByType('resource').map(e => e.name))
      .map(p => new URL(p, location.href)).filter(p => p.origin === location.origin && /^\/assets\/[\w-]+\.js$/.test(p.pathname)).map(p => p.pathname))];
    if (paths.length > 80) throw new Error('兼容性检查失败：应用资源列表异常');
    await Promise.all(paths.filter(p => !cache.has(p)).map(async p => {
      const r = await fetch(p, { signal: AbortSignal.timeout(Math.max(1, Math.min(5000, deadline - Date.now()))) });
      if (!r.ok) throw new Error('兼容性检查失败：无法读取应用资源');
      const s = await r.text();
      if (s.length > 4000000) throw new Error('兼容性检查失败：应用资源过大');
      cache.set(p, s);
      if(onSharedSource&&isSharedSource(s))onSharedSource(p,s);
    }));
    const sources = [...cache];
    if (sources.some(([, s]) => s.includes('case"boost-local-clicks":') || s.includes('case"pet-clap":')) &&
        sources.some(([, s]) => s.includes('"save_key_press_count"')) &&
        sources.some(([, s]) => isSharedSource(s)) &&
        sources.some(([p]) => /\/quitApp-[\w-]+\.js$/.test(p))) return sources;
    if (Date.now() >= deadline) throw new MainNotReadyError('兼容性检查失败：主界面资源未就绪或版本不兼容，请等待桌宠启动完成后重试');
    await new Promise(r => setTimeout(r, 250));
  }
}

function discoveryFailure(error) {
  return {failureKind:error instanceof ContractError?'incompatible':error instanceof MainNotReadyError?'main-not-ready':'connection-failed',
    error:String(error.message).startsWith('兼容性检查失败：')?error.message:'兼容性检查失败：资源或接口无法确认'};
}

try{return {profile:await discoverProfile()}}catch(error){return discoveryFailure(error)}})()
