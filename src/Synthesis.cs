using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace Tappo {
    // A sender must bind Prepare and Send to the same account, and recheck
    // inventory with the credentials used to send. Observe never submits.
    internal interface ISynthesisClient {
        Task<SynthesisPlan> PrepareSynthesis(string accountKey);
        Task<SynthesisResult> SendSynthesis(Journal journal);
        Task<SynthesisResult> ObserveSynthesis(Journal journal);
        Task RefreshSynthesis(string accountKey);
    }

    internal sealed class SynthesisPlan {
        internal const string Upgrade="upgrade-synthesis";
        internal static readonly SynthesisPlan Deferred=new SynthesisPlan();
        static readonly string[] Rarities={"common","uncommon","rare","epic"};
        public string accountKey,kind,category,rarity,highestRarity;
        public long[] materials;
        public Dictionary<string,long> quantities;

        internal static int CategoryIndex(string category) {
            if(string.Equals(category,"character_skin",StringComparison.OrdinalIgnoreCase))return 0;
            if(string.Equals(category,"emote",StringComparison.OrdinalIgnoreCase))return 1;
            return string.Equals(category,"accessory",StringComparison.OrdinalIgnoreCase)?2:-1;
        }
        // Older pending records still require review and must never reach the sender.
        internal static bool IsPendingKind(string kind) {return kind==Upgrade||kind=="same-tier-synthesis";}
        static int Rank(string rarity) {
            return Array.FindIndex(Rarities,value=>string.Equals(value,rarity,StringComparison.OrdinalIgnoreCase));
        }
        internal bool ValidFor(string account) {
            if(kind!=Upgrade||string.IsNullOrEmpty(account)||accountKey!=account||CategoryIndex(category)<0||materials==null||
                materials.Length!=10||quantities==null||
                materials.Any(id=>id<=0||id>9007199254740991L))return false;
            var rank=Rank(rarity);
            var highest=Rank(highestRarity);
            if(rank<0||rank>=highest)return false;
            foreach(var group in materials.GroupBy(id=>id)) {
                long quantity;
                if(!quantities.TryGetValue(group.Key.ToString(CultureInfo.InvariantCulture),out quantity)||
                    quantity<=group.Count()||quantity>9007199254740991L)return false;
            }
            return true;
        }
        internal bool Accepts(RewardDetails reward) {
            return reward!=null&&reward.assetId>0&&reward.assetId<=9007199254740991L&&reward.Complete&&
                string.Equals(reward.assetType,category,StringComparison.OrdinalIgnoreCase)&&
                Rank(reward.rarity)==Rank(rarity)+1;
        }
    }

    internal sealed class SynthesisResult {
        public string operationId,accountKey,outcome;
        public int code;
        public long receivedAt;
        public RewardDetails reward;

        internal bool Resolves(Journal journal) {
            var plan=journal.synthesis;
            if(plan==null||journal.before==null||journal.action==null||string.IsNullOrEmpty(journal.id)||
                operationId!=journal.id||journal.before.operationId!=journal.id||accountKey!=journal.before.accountKey||
                journal.action.kind!=plan.kind||!plan.ValidFor(accountKey))return false;
            if(outcome=="not-sent"||outcome=="rejected")return true;
            return outcome=="confirmed"&&receivedAt>0&&receivedAt<=253402300799999L&&plan.Accepts(reward);
        }

        internal static ClaimEntry PendingHarvest(Journal journal) {
            var receipt=journal.synthesisReceipt;
            return receipt!=null&&receipt.outcome=="confirmed"&&receipt.Resolves(journal)
                ? ClaimEntry.FromReceipt(journal.id,receipt.receivedAt,receipt.reward,source:journal.action.kind)
                : null;
        }
    }
}
