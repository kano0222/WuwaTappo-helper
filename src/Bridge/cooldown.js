(()=>{
  try {
    const probe=globalThis.__TAPPO_HELPER_NATIVE_COOLDOWN__;
    if(probe?.id!==__PROBE_ID__||!probe.pending||probe.apply)return false;
    const native=__NATIVE_SCOPE__;
    probe.apply=(store,cuid,side,deadline)=>{
      if(!native.ready()||store!==native.store||!store.isLoggedIn||store.userInfo?.cuid!==cuid||
         (side!=='left'&&side!=='right')||!Number.isSafeInteger(deadline)||
         Number(store.userInfo[side+'_treasure_chest'])!==deadline||deadline<=native.now())return false;
      const privateEnd=native.end(side);
      if(!Number.isFinite(privateEnd)||privateEnd>performance.now())return false;
      native.clear(side);
      native.refresh();
      return true;
    };
  } catch {}
  return false;
})()
