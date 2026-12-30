  const requestChest=async (payload,beforeSend=()=>{},trace=null)=>{
    if(!__CHESTHOST__){beforeSend();return m[__OPENCHEST__](payload);}
    // The native bag preflight already performs token renewal, including on
    // Global builds where renewal is private. Keep credentials inside the page.
    if(__CHESTRENEW__)await bounded(m[__CHESTRENEW__](),8000);
    if(!sameAccount()||locked())throw new Error('账号或更新状态已变化');
    const token=m[__CHESTCOOKIE__]('infoToken');
    if(typeof token!=='string'||!token)throw new Error('桌宠尚未登录');
    beforeSend();
    try{
      const response=await fetch(__CHESTHOST__+'/api/frontend/chests/open',{
        method:'POST',headers:{Authorization:'Bearer '+token,'Content-Type':'application/json',
          'X-BLM-CID':localStorage.getItem('KURO_YCK_REQ_CID')||'','X-BLM-FRID':trace??crypto.randomUUID().replaceAll('-','')},
        body:JSON.stringify(payload),credentials:'omit',cache:'no-store',redirect:'error',signal:AbortSignal.timeout(10000)});
      let envelope;
      try{envelope=await response.json();}catch{throw Object.assign(new Error('领取响应格式异常'),{httpStatus:response.status,retryAfter:response.headers.get('Retry-After')});}
      const code=Number(envelope?.code);
      // A late expiry response must not clear a newer session through the native decoder.
      if((code===10002||code===10003||code===12002)&&(!sameAccount()||m[__CHESTCOOKIE__]('infoToken')!==token))
        throw Object.assign(new Error('领取请求所属登录会话已变化'),{code,staleSession:true,
          httpStatus:response.ok?0:response.status,retryAfter:response.headers.get('Retry-After')});
      if(!response.ok){
        // Preserve business rejections and Retry-After on HTTP error replies.
        let error;
        try{m[__DECODE__](envelope);}catch(cause){error=cause;}
        throw Object.assign(error||new Error('领取请求失败'),{httpStatus:response.status,retryAfter:response.headers.get('Retry-After')});
      }
      // Decode through the native contract (including login-expiry handling).
      m[__DECODE__](envelope);return envelope;
    }catch(error){
      if(!error?.staleSession&&Number(error?.code)!==70006){try{m[__CHESTTOAST__](error);}catch{}}
      throw error;
    }
  };
  const receiptDeadline=(value,baseline)=>Number.isSafeInteger(value)&&value<=253402300799999&&
    value>Math.max(baseline,Date.now())?value:null;
  const rewardField=(value,max)=>{
    const field=typeof value==='string'?value.trim():'';
    return field.length>0&&field.length<=max?field:null;
  };
  const rewardDetails=data=>({
    assetName:rewardField(data.asset_name,200),
    assetType:rewardField(data.asset_type,100),
    rarity:rewardField(data.rarity_type,50)
  });
  const verifiedReward=(details,bagItem)=>({
    assetName:details?.assetName??rewardField(bagItem?.asset_name,200),
    assetType:details?.assetType??rewardField(bagItem?.asset_type,100),
    rarity:details?.rarity??rewardField(bagItem?.rarity,50)
  });
