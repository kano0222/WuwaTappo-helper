const token=m[__CHESTCOOKIE__]?.('infoToken');
const synthesisCurrent=()=>!!__CHESTHOST__&&sameAccount()&&!locked()&&typeof token==='string'&&token.length>0&&
  m[__CHESTCOOKIE__]('infoToken')===token;
const checkSynthesisSession=()=>{
  if(!synthesisCurrent())throw new Error('合成期间账号或凭据已变化');
};
const synthesisOptions=(method,body)=>{
  const headers={Authorization:'Bearer '+token};
  if(method==='POST'){
    headers['Content-Type']='application/json';
    headers['X-BLM-CID']=localStorage.getItem('KURO_YCK_REQ_CID')||'';
    headers['X-BLM-FRID']=crypto.randomUUID().replaceAll('-','');
  }
  return {method,headers,body,credentials:'omit',cache:'no-store',redirect:'error',signal:AbortSignal.timeout(8000)};
};
const synthesisSuccess=envelope=>[0,200,'0','200'].includes(envelope?.code);
const synthesisRead=async(path,method='GET')=>{
  checkSynthesisSession();
  const response=await fetch(__CHESTHOST__+path,synthesisOptions(method,method==='POST'?'{}':undefined));
  if(!response.ok)throw new Error('合成库存读取失败');
  const envelope=await response.json();
  checkSynthesisSession();
  // Native decode must not clear a live login on an expiry reply.
  if(!synthesisSuccess(envelope))throw new Error('合成库存读取失败');
  return m[__DECODE__](envelope);
};
const synthesisBag=async()=>{
  const owner=await synthesisRead('/api/frontend/user/me');
  if(owner?.cuid==null||String(owner.cuid)!==String(account))throw new Error('合成库存账号无法核实');
  return synthesisRead('/api/frontend/bags/list','POST');
};
const synthesisPanelClosed=async()=>{
  const visible=await bounded(window.__TAURI_INTERNALS__.invoke('plugin:window|is_visible',{label:'panel'}),3000);
  checkSynthesisSession();
  return visible===false;
};
const categories=['character_skin','accessory','emote'];
const rarities=['epic','rare','uncommon','common'];
const rank=value=>rarities.indexOf(typeof value==='string'?value.trim().toLowerCase():'');
const invalid=()=>new Error('合成探测库存或图鉴格式异常');
const synthesisAtlasBest=async()=>{
  const atlas=await synthesisRead('/api/common/atlas');
  if(!Array.isArray(atlas))throw invalid();
  const best=new Map();
  for(const group of atlas){
    const entries=group?.appearances;
    const items=Array.isArray(entries)?entries:entries&&typeof entries==='object'?Object.values(entries):[group];
    for(const item of items){
      const type=typeof item?.asset_type==='string'?item.asset_type.replace(/_atlas$/,''):'';
      if(!categories.includes(type))continue;
      const rarity=rank(item.rarity);
      if(rarity<0)throw invalid();
      best.set(type,Math.min(best.get(type)??rarities.length,rarity));
    }
  }
  return best;
};
