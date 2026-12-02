using System;
using System.Collections.Generic;
using System.Linq;

namespace Tappo {
    internal sealed class ClaimEntry {
        public string operationId;
        public long receivedAt;
        public RewardDetails reward;
        internal static ClaimEntry FromReceipt(string operationId,long? receivedAt,RewardDetails reward) {
            return new ClaimEntry {operationId=operationId,
                receivedAt=receivedAt>0&&receivedAt<=253402300799999L?receivedAt.Value:0,
                reward=reward!=null&&reward.HasResource?new RewardDetails {
                    assetName=reward.assetName,assetType=reward.assetType,rarity=reward.HasRarity?reward.rarity:null}:null};
        }
    }
    internal sealed class ClaimHistory {
        internal sealed class Ledger {
            public string[] operations;
            public ClaimEntry[] receipts;
        }
        readonly RuntimeStore store;
        readonly string file;
        public ClaimHistory(RuntimeStore store,string appPath) {
            this.store=store.BaseRoot==store.Root?store:new RuntimeStore(store.BaseRoot);
            file=FileName(store,appPath);
        }
        internal static string FileName(RuntimeStore store,string appPath) {
            var key=appPath==null?"default":Instances.Key(appPath);
            var configured=Instances.ReadSettings(store.Root);
            if(appPath!=null&&configured!=null&&configured.appPath!=null&&configured.claimHistoryId!=null&&
                Instances.Key(configured.appPath)==key) {
                if(configured.claimHistoryId.Length!=64||!configured.claimHistoryId.All(Uri.IsHexDigit))
                    throw new InvalidOperationException("领取统计标识无效。");
                key=configured.claimHistoryId;
            }
            return "claims-"+key+".json";
        }
        internal Ledger Read() {
            var ledger=store.Read<Ledger>(file);
            if(ledger==null) {
                if(store.Exists(file))throw new InvalidOperationException("领取统计无法读取。");
                return new Ledger {operations=new string[0]};
            }
            if(ledger.operations==null||ledger.operations.Any(string.IsNullOrEmpty)||ledger.operations.Distinct().Count()!=ledger.operations.Length)
                throw new InvalidOperationException("领取统计格式异常。");
            if(ledger.receipts!=null) {
                var remaining=new HashSet<string>(ledger.operations);
                ledger.receipts=ledger.receipts.Where(entry=>entry!=null&&entry.receivedAt>0&&
                    entry.receivedAt<=253402300799999L&&remaining.Remove(entry.operationId)).ToArray();
            }
            return ledger;
        }
        public int Total {get {return Read().operations.Length;}}
        // The worker owns the instance lock. Save before clearing pending.json so recovery is idempotent.
        public void Record(string operationId) {Record(ClaimEntry.FromReceipt(operationId,null,null));}
        internal void Record(params ClaimEntry[] entries) {
            var ledger=Read();
            var known=new HashSet<string>(ledger.operations);
            if(entries.Any(entry=>string.IsNullOrEmpty(entry.operationId)))throw new InvalidOperationException("领取记录缺少操作标识。");
            var added=entries.Where(entry=>known.Add(entry.operationId)).ToArray();
            if(added.Length==0)return;
            ledger.operations=ledger.operations.Concat(added.Select(entry=>entry.operationId)).ToArray();
            ledger.receipts=(ledger.receipts??new ClaimEntry[0]).Concat(added.Where(entry=>entry.receivedAt>0)).ToArray();
            store.Write(file,ledger);
        }
    }
}
