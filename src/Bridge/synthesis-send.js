(async()=>{
  __STATE__
  __SYNTHESIS_SESSION__
  const operation=__SYNTHESIS_OPERATION__;
  const {id,plan}=operation;
  const result={operationId:id,accountKey:plan.accountKey};
  if(plan.kind!=='upgrade-synthesis')return {...result,outcome:'not-sent'};
  const slot='__TAPPO_HELPER_SYNTHESIS__';
  const previous=globalThis[slot];
  if(previous?.id===id)return previous.result;
  // An earlier dispatched operation remains authoritative while its outcome is unknown.
  if(previous?.busy||previous?.result?.outcome==='unknown')return {...result,outcome:'not-sent'};
  const tx={id,busy:true,result:{...result,outcome:'unknown'}};
  globalThis[slot]=tx;
  const settled=(outcome,details={})=>tx.result={...result,outcome,...details};
  let dispatched=false;
  try{
    if(accountKey!==plan.accountKey||!await synthesisPanelClosed())return settled('not-sent');
    const best=await synthesisAtlasBest();
    if(best.get(plan.category)!==rank(plan.highestRarity))return settled('not-sent');
    const bag=await synthesisBag();
    if(!Array.isArray(bag))return settled('not-sent');
    const used=new Map();
    for(const id of plan.materials)used.set(id,(used.get(id)??0)+1);
    for(const [id,count] of used){
      const rows=bag.filter(item=>Number(item?.asset_id)===id);
      const item=rows[0];
      const quantity=Number(item?.quantity);
      if(rows.length!==1||item.asset_type!==plan.category||String(item.rarity).toLowerCase()!==plan.rarity||
        !Number.isSafeInteger(quantity)||quantity!==plan.quantities[id]||quantity<=count)return settled('not-sent');
    }
    if(!await synthesisPanelClosed())return settled('not-sent');
    checkSynthesisSession();
    const options=synthesisOptions('POST',JSON.stringify({asset_ids:plan.materials}));
    dispatched=true;
    const reply=await fetch(__CHESTHOST__+'/api/frontend/assets/synthesis',options);
    if(!reply.ok)return settled('unknown');
    const envelope=await reply.json();
    if(!synthesisSuccess(envelope))return settled('unknown',{code:Number.isSafeInteger(Number(envelope?.code))?Number(envelope.code):0});
    const reward=m[__DECODE__](envelope);
    const assetId=Number(reward?.asset_id);
    if(!Number.isSafeInteger(assetId)||assetId<1||typeof reward.asset_name!=='string'||
      typeof reward.asset_type!=='string'||typeof reward.rarity_type!=='string')return settled('unknown');
    // The response belongs to the pinned request even if the window logs in again while it is in flight.
    return settled('confirmed',{receivedAt:Date.now(),
      reward:{assetId,assetName:reward.asset_name,assetType:reward.asset_type,rarity:reward.rarity_type.trim().toLowerCase()}});
  }catch{
    return settled(dispatched?'unknown':'not-sent');
  }finally{
    tx.busy=false;
  }
})()
