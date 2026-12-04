(async()=>{
  __STATE__
  __SYNTHESIS_SESSION__
  const expectedAccount=__EXPECTED_SYNTHESIS_ACCOUNT__;
  if(expectedAccount!==null){
    const previous=globalThis.__TAPPO_HELPER_SYNTHESIS__;
    if(accountKey!==expectedAccount||!synthesisCurrent()||previous?.busy||previous?.result?.outcome==='unknown'||
      !await synthesisPanelClosed())return false;
  }
  const bag=await synthesisBag();
  if(!Array.isArray(bag))throw invalid();
  const best=await synthesisAtlasBest();
  const itemsById=new Map(),groups=new Map();
  for(const item of bag){
    const type=item?.asset_type;
    if(!categories.includes(type))continue;
    const id=Number(item.asset_id),quantity=Number(item.quantity),rarity=rank(item.rarity);
    if(!Number.isSafeInteger(id)||id<=0||itemsById.has(id)||item.quantity==null||
      !Number.isSafeInteger(quantity)||quantity<0||rarity<0)throw invalid();
    itemsById.set(id,item);
    if(quantity<=1)continue;
    if(!best.has(type)||rarity<=best.get(type))continue;
    const key=type+':'+rarity;
    if(!groups.has(key))groups.set(key,{type,rarity,items:[]});
    groups.get(key).items.push({id,spare:quantity-1});
  }
  const ordered=[...groups.values()].sort((a,b)=>categories.indexOf(a.type)-categories.indexOf(b.type)||a.rarity-b.rarity);
  const group=ordered.find(group=>group.items.reduce((total,item)=>total+item.spare,0)>=10);
  checkSynthesisSession();
  if(!group)return expectedAccount===null?{inventoryAccountValidated:true,upgrade:null}:null;
  const materials=[];
  for(const item of group.items.sort((a,b)=>b.spare-a.spare||a.id-b.id)){
    const take=Math.min(10-materials.length,item.spare);
    for(let i=0;i<take;i++)materials.push(item.id);
    if(materials.length===10)break;
  }
  if(expectedAccount!==null)return {
    kind:'upgrade-synthesis',accountKey,category:group.type,rarity:rarities[group.rarity],
    highestRarity:rarities[best.get(group.type)],materials,
    quantities:Object.fromEntries(materials.map(id=>[id,Number(itemsById.get(id).quantity)]))
  };
  const upgrade={category:group.type,rarity:rarities[group.rarity],materials:materials.length};
  if(__DESCRIBE_MATERIALS__===true){
    const used=new Map();
    for(const id of materials)used.set(id,(used.get(id)??0)+1);
    upgrade.items=[...used].map(([id,consume])=>{
      const item=itemsById.get(id);
      const name=typeof item.asset_name==='string'?item.asset_name.trim().slice(0,200):null;
      return {id,name,consume,available:Number(item.quantity),remaining:Number(item.quantity)-consume};
    });
  }
  return {inventoryAccountValidated:true,upgrade};
})()
