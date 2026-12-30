// Keep one inventory read in flight per operation. Early evidence is diagnostic;
// confirmation still uses a read from the account verification round.
const observeClaimBag=(evidence,read,qualifies)=>{
  if(evidence.bagTask)return evidence.bagTask;
  if(Date.now()<(evidence.bagRetryAt??0))return Promise.resolve({error:evidence.bagError});
  const task=(async()=>{
    try{
      const bag=await read();
      const sampledAt=Date.now();
      if(qualifies(bag))evidence.bagSatisfiedAt??=sampledAt;
      return {bag,sampledAt};
    }catch(error){
      const info=failure(error,'reward-verify');
      evidence.bagError=error;
      evidence.bagRetryAt=Date.now()+Math.max(5000,info.retryAfterMs,info.requiredRetryAfterMs,
        [403,429].includes(info.httpStatus)?60000:0);
      return {error};
    }
  })();
  evidence.bagTask=task;
  task.then(()=>{if(evidence.bagTask===task)evidence.bagTask=null;});
  return task;
};
const finalClaimBag=async(evidence,read,qualifies,attempt,accountAt)=>{
  let result=await (attempt??observeClaimBag(evidence,read,qualifies));
  if(result.bag&&result.sampledAt<accountAt)result=await observeClaimBag(evidence,read,qualifies);
  if(result.error)throw result.error;
  return result.bag;
};
const refreshClaimPanel=async()=>{
  if(__REFRESHPANEL__!=='ready')return false;
  try{
    await bounded(window.__TAURI_INTERNALS__.invoke('plugin:event|emit',{event:'cat-panel-action',payload:{type:'ready'}}),3000);
    return true;
  }catch{return false;}
};
// An untouched slot can be cleared by the server once its deadline passes.
// Use the observation time, never a later retry's clock.
const unchangedSlot=(before,server,side)=>server[side]===before[side]||
  (server[side]===0&&before[side]>0&&Number.isSafeInteger(server.observedAt)&&before[side]<=server.observedAt);
