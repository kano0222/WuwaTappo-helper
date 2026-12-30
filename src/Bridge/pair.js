(async()=>{ __STATE__
  __CLAIM_TRANSPORT__
  __CLAIM_EVIDENCE__
  const journal=__PAIR_JOURNAL__, command=__PAIR_COMMAND__, base=journal.server;
  const slots=['left','right'], due=side=>base[side]<=Date.now()-3000;
  const context=()=>sameAccount()&&!locked()&&accountKey===base.accountKey;
  const spendClear=()=>s.serverClickSpend===undefined||s.serverClickSpend===0;
  const timing={};
  let evidence;
  let attempt;
  const answer=(outcome,stage,extra={})=>{
    const result={operationId:journal.id,accountKey,outcome,stage,
      timing:{...timing,bagSatisfiedAt:evidence?.bagSatisfiedAt,accountSatisfiedAt:evidence?.accountSatisfiedAt},...extra};
    if(attempt)attempt.result=result;
    return result;
  };
  const readAccount=async(baseline)=>{
    timing.queryStartedAt=Date.now();
    let server;
    try{server=await readServer(timing,baseline);}
    finally{timing.queryFinishedAt=Date.now();}
    if(!context())throw Error('账号或查询异常');
    return server;
  };
  const readBag=async()=>{
    const items=m[__DECODE__](await bounded(m[__BAGLIST__](),8000));
    if(!context()||!Array.isArray(items))throw Error('背包查询异常');
    const quantities={}, assets={};
    for(const item of items){
      const id=Number(item?.asset_id),q=item?.quantity==null?NaN:Number(item.quantity);
      if(!Number.isSafeInteger(id)||id<1||!Number.isSafeInteger(q)||q<0||
         !Number.isSafeInteger((quantities[id]??0)+q))throw Error('背包数量异常');
      quantities[id]=(quantities[id]??0)+q;
      if(q>0&&!assets[id])assets[id]=item;
    }
    return {quantities,assets};
  };
  const mutateLocal=(fields,expectedConsumed)=>{
    const before=snapshot();
    const debit=expectedConsumed-before.consumed;
    if(!context()||!spendClear()||![before.consumed,before.available,before.local,before.serverTotal,before.cumulative,expectedConsumed]
      .every(n=>Number.isSafeInteger(n)&&n>=0)||debit<0||debit>before.available)throw Error('本地消费状态已变化');
    if(Object.keys(fields).length)s.updateUserInfo({...s.userInfo,...fields});
    const after=snapshot();
    if(!spendClear()||after.consumed!==expectedConsumed||after.local!==before.local||
       after.serverTotal!==before.serverTotal||after.cumulative!==before.cumulative||
       after.available!==before.available-debit)throw Error('本地计数异常');
    for(const side of slots)
      if(fields[side+'_treasure_chest']===after[side])syncNativeCooldown(side,before[side],after[side]);
    return after;
  };
  const validReceipt=slot=>slot?.outcome==='success'&&slot.cost===1000&&
    Number.isSafeInteger(slot.assetId)&&slot.assetId>0;
  let live=globalThis.__TAPPO_HELPER_PAIR__;
  const ownedWrites=()=>live?.id===journal.id&&live.store===s?live.writtenCooldowns:null;
  const wroteCooldown=(side,local)=>ownedWrites()?.[side]?.value===local[side];
  const syncReceiptSlots=right=>{
    const written=ownedWrites();
    if(!written||!context()||!spendClear())return;
    const local=snapshot(), fields={};
    for(const [side,slot] of [['left',journal.left],['right',right]]){
      if(validReceipt(slot)&&slot.id===live[side+'Id']&&slot.applied&&local[side]===journal.before[side]&&
         receiptDeadline(slot.receiptCooldown,base[side])!==null)
        fields[side+'_treasure_chest']=slot.receiptCooldown;
    }
    if(!Object.keys(fields).length)return;
    const synced=mutateLocal(fields,local.consumed);
    for(const side of slots){
      if(fields[side+'_treasure_chest']!==undefined&&fields[side+'_treasure_chest']===synced[side])
        written[side]={value:synced[side]};
    }
  };
  let stage='account', sent=false, request, observed;
  try{
    if(!context())return answer('unknown',stage);
    if(command==='observe'){
      const last=journal.right??journal.left;
      const invalidClick=last?.outcome==='unknown'&&last.code===70003&&last.sentAt>0;
      if(!invalidClick&&!spendClear())return answer('unknown',stage);
      if(live?.id===journal.id&&live.store===s&&live.accountKey===accountKey){
        const recovered={};
        for(const side of slots){
          const slot=journal[side], saved=live.attempts?.[side];
          if(!slot||!['armed','unknown'].includes(slot.outcome)||saved?.id!==slot.id)continue;
          if(live.busy)return answer('pending','slot-in-flight');
          if(saved.result&&(['success','skipped','rejected'].includes(saved.result.outcome)||
             slot.outcome==='armed'&&saved.result.slot?.sentAt))
            recovered[side]=saved.result;
        }
        if(Object.keys(recovered).length)return answer('recovered','slot-result',{recovered});
      }
      // A balance query cannot supply a missing reward receipt. Keep the original slot for manual review.
      if(invalidClick)return answer('unknown','receipt-missing');
      stage='local-sync';
      syncReceiptSlots(journal.right);
      stage='verify';
      const query=readAccount();
      const selected=[journal.left,...(journal.right&&!['skipped','rejected'].includes(journal.right.outcome)?[journal.right]:[])];
      const verifiable=selected.every(validReceipt)&&journal.bagBefore;
      const needed={};
      for(const slot of selected)if(validReceipt(slot))needed[slot.assetId]=(needed[slot.assetId]??0)+1;
      const qualifies=bag=>Object.entries(needed).every(([id,n])=>(bag.quantities[id]??0)-(journal.bagBefore[id]??0)>=n);
      let bagAttempt;
      if(verifiable){
        evidence=globalThis.__TAPPO_HELPER_PAIR_EVIDENCE__;
        if(evidence?.id!==journal.id||evidence.store!==s||evidence.accountKey!==accountKey)
          evidence=globalThis.__TAPPO_HELPER_PAIR_EVIDENCE__={id:journal.id,store:s,accountKey};
        if(!evidence.bagSatisfiedAt)bagAttempt=observeClaimBag(evidence,readBag,qualifies);
      }
      // Observe runs only after the worker has decided whether to submit the right box.
      const server=observed=await query;
      if(journal.left.outcome==='rejected'&&!journal.right){
        const local=snapshot();
        if(server.consumed===base.consumed&&server.left===base.left&&server.right===base.right&&
           local.consumed===base.consumed&&local.left===base.left&&local.right===base.right)
          return answer('rejected',stage,{server,state:local});
        return answer('unknown','conflict',{server});
      }
      if(!verifiable)return answer('unknown','receipt-missing',{server});
      const expectedDebit=1000*selected.length, debit=server.consumed-base.consumed;
      const local=snapshot(), localDebit=local.consumed-base.consumed;
      if(![0,1000,2000].includes(debit)||debit>expectedDebit||![0,1000,2000].includes(localDebit)||
         localDebit>expectedDebit||server.total<Math.max(...selected.map(slot=>slot.queryTotal??slot.clickNum))||
         server.left<base.left||(selected.length===1?!unchangedSlot(base,server,'right'):server.right<base.right))
        return answer('unknown','conflict',{server});
      const complete=debit===expectedDebit&&server.left>base.left&&(selected.length===1||server.right>base.right);
      const fields={};
      for(const side of slots)
        if(server[side]>base[side]&&local[side]!==server[side]){
          if(local[side]>server[side]){
            if(wroteCooldown(side,local))continue;
            return answer('unknown','local-slot-conflict',{server});
          }
          fields[side+'_treasure_chest']=server[side];
        }
      if(complete&&localDebit<expectedDebit)fields.total_click_consume=server.consumed;
      timing.awaitingDebit=debit!==expectedDebit;
      timing.awaitingTotal=server.total<Math.max(...selected.map(slot=>slot.clickNum));
      if(complete&&!timing.awaitingTotal)evidence.accountSatisfiedAt??=server.observedAt;
      timing.leftEligible=server.left>base.left;
      timing.rightEligible=selected.length===2&&server.right>base.right;
      stage='local-sync';
      const synced=mutateLocal(fields,complete?server.consumed:local.consumed);
      for(const side of slots){
        const written=fields[side+'_treasure_chest'];
        if(written!==undefined&&written===synced[side])timing[side+'WrittenAt']=Date.now();
      }
      if(!complete||timing.awaitingTotal)return answer('pending','verify',{server,state:synced});
      stage='reward-verify';
      timing.bagStartedAt=Date.now();
      let bag;
      try{bag=await finalClaimBag(evidence,readBag,qualifies,bagAttempt,server.observedAt);}
      finally{timing.bagFinishedAt=Date.now();}
      if(!qualifies(bag))
        return answer('pending',stage,{server,state:synced,leftQuantity:bag.quantities[selected[0].assetId]??0,
          rightQuantity:selected.length===2?(bag.quantities[selected[1].assetId]??0):null});
      let final=snapshot();
      const reconcile={};
      if(!context()||!spendClear()||final.consumed!==server.consumed)return answer('unknown','local-sync',{server});
      for(const side of slots){
        if(final[side]===server[side])continue;
        if(side==='right'&&selected.length===1&&server.right===0&&final.right===base.right){
          reconcile.right_treasure_chest=0;
          continue;
        }
        if(!wroteCooldown(side,final)||final[side]<=server[side])return answer('unknown','local-sync',{server});
        reconcile[side+'_treasure_chest']=server[side];
      }
      if(Object.keys(reconcile).length){
        stage='local-sync';
        final=mutateLocal(reconcile,final.consumed);
        if(final.left!==server.left||final.right!==server.right)return answer('unknown',stage,{server});
      }
      const rewards=Object.fromEntries(selected.map(slot=>[slot.id,verifiedReward(slot.reward,bag.assets[slot.assetId])]));
      if(!evidence.uiRefreshRequested)evidence.uiRefreshRequested=await refreshClaimPanel();
      if(!context())return answer('unknown','account',{server});
      return answer('confirmed','reward-verify',{server,state:final,rewards});
    }
    const side=command, slot=journal[side], first=side==='left';
    if(!slots.includes(side)||slot?.outcome!=='armed')return answer('unknown','intent-missing');
    if(first){
      if(live?.id===journal.id)return answer('unknown','pair-context');
      if(snapshot().claimBusy||live?.busy)return answer('skipped','active');
      live=globalThis.__TAPPO_HELPER_PAIR__={id:journal.id,accountKey,store:s,busy:false,sent:{},attempts:{},writtenCooldowns:{}};
    }
    if(live?.id!==journal.id||live.store!==s||live.busy||live.sent[side]||
       (!first&&(!validReceipt(journal.left)||!journal.left.applied||live.leftId!==journal.left.id)))
      return answer('unknown','pair-context');
    const owned=()=>context()&&globalThis.__TAPPO_HELPER_PAIR__===live&&spendClear();
    attempt=live.attempts[side]={id:slot.id};
    live.busy=true;
    let received;
    try{
      stage='preflight';
      if(!owned())return answer('skipped',stage);
      attempt.bagBefore=first?(await readBag()).quantities:null;
      const server=observed=await readAccount(first?base:null);
      const local=snapshot(), expected=base.consumed+(first?0:1000);
      const clickNum=claimClickNum(server.total,local,journal.before.blockedClickNum);
      if(clickNum===null||!first&&clickNum<journal.left.clickNum)return answer('skipped','click-baseline',{server});
      if(!owned()||!due('left')||!due('right')||server.total<base.total||
         server.right!==base.right||server.left<base.left||
         (first?server.left!==base.left||server.consumed!==base.consumed:
           server.consumed!==base.consumed&&server.consumed!==expected)||
         server.total-expected<(first?2000:1000)||local.consumed!==expected||
         local.left!==journal.before.left||local.right!==journal.before.right||
         !Number.isSafeInteger(local.available)||local.available<1000)
        return answer('skipped',stage,{server});
      stage='request';
      request={id:slot.id,outcome:'unknown',clickNum,queryTotal:server.total};
      let data,invalidated=false;
      const payload={place:side,click_num:clickNum};
      try{data=m[__DECODE__](await requestChest(payload,()=>{
        const current=snapshot();
        const selected=claimClickNum(server.total,current);
        if(!owned()||current.consumed!==expected||
           current.left!==local.left||current.right!==local.right||!Number.isSafeInteger(current.available)||
           current.available<1000||selected===null||selected<clickNum){
          invalidated=true;throw Error('请求发送前条件已变化');
        }
        request.clickNum=payload.click_num=selected;
        live.sent[side]=sent=true;request.sentAt=Date.now();
      },slot.id));}
      catch(e){
        if(invalidated)return answer('skipped','request-context',{server});
        const info=failure(e,stage);
        if(sent&&info.httpStatus===0&&[70004,70005,70006].includes(info.code)&&owned())
          return answer('rejected',stage,{slot:{...request,outcome:'rejected',code:info.code,receivedAt:Date.now()},server});
        if(sent)request.code=info.code;
        throw e;
      }
      const assetId=Number(data?.asset_id);
      if(!owned()||Number(data?.click_consume)!==1000||!Number.isSafeInteger(assetId)||assetId<1)
        return answer('unknown','receipt',{slot:request});
      const receipt={...request,outcome:'success',receivedAt:Date.now(),cost:1000,assetId,reward:rewardDetails(data),applied:false};
      // Preserve the reply before attempting any local reconciliation or returning across CDP.
      answer('success','receipt',{slot:receipt,bagBefore:attempt.bagBefore,server});
      live[side+'Id']=slot.id;
      stage='local-apply';
      if(snapshot().consumed===expected){
        try{
          mutateLocal({total_click_consume:expected+1000},expected+1000);
          receipt.applied=true;
          receipt.receiptCooldown=receiptDeadline(data[side+'_next_time'],base[side]);
        }
        catch{}
      }
      received=receipt;
      return answer('success',stage,{slot:receipt,bagBefore:attempt.bagBefore,server});
    }finally{
      // Right-side preflight and dispatch still see the original shared slots.
      if(!first){try{syncReceiptSlots(received);}catch{}}
      live.busy=false;
    }
  }catch(error){
    const info=failure(error,stage);
    timing.errorType=info.errorType;
    if(attempt?.result?.outcome==='success')return attempt.result;
    return answer(command==='observe'||sent?'unknown':'skipped',stage,{server:observed,slot:sent?request:null,
      retryAfterMs:info.retryAfterMs,requiredRetryAfterMs:info.requiredRetryAfterMs,httpStatus:info.httpStatus});
  }
})()
