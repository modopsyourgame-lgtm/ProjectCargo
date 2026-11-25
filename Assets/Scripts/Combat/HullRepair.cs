using UnityEngine;

namespace ProjectCargo.Combat
{
    public sealed class HullRepair
    {
        public readonly struct Quote
        {
            public readonly float Amount;
            public readonly float Cost;

            internal Quote(float amount, float cost)
            {
                Amount = amount;
                Cost = cost;
            }
        }

        private readonly ContractFlow flow;

        internal HullRepair(ContractFlow flow)
        {
            this.flow = flow;
        }

        public CombatShipController Helm => flow.summary != null ? flow.summary.helm : null;
        public float Balance => flow.funds != null ? flow.funds.Balance : 0f;

        public bool CanOfferPortRepair =>
            flow.ship != null && flow.ship.IsDocked && flow.ledger != null && flow.funds != null
            && !flow.funds.HasPendingForcedRepair && Helm != null && Helm.HullIntegrity < Helm.maxHullIntegrity;

        public bool CanOfferCreditRepair => CanOfferPortRepair && flow.funds.CanRepairOnCredit;

        public Quote QuotePort(float requested, bool onCredit = false) =>
            (onCredit ? CanOfferCreditRepair : CanOfferPortRepair)
            ? QuoteFor(requested, flow.ledger.repairPerHullDamage, onCredit)
            : default;

        public Quote QuoteEmergency()
        {
            if (flow.ship == null || flow.ship.IsDocked || flow.ship.IsPaused
                || flow.session == null || flow.session.Phase != VoyagePhase.Sailing
                || Helm == null || !Helm.IsHullLow || flow.funds == null || flow.ledger == null
                || flow.funds.EmergencyRepairUses >= flow.emergencyRepairLimit
                || !(flow.emergencyRepairPriceMultiplier > 1f))
            {
                return default;
            }

            return QuoteFor(flow.emergencyRepairAmount,
                            flow.ledger.repairPerHullDamage * flow.emergencyRepairPriceMultiplier);
        }

        public bool TryPortRepair(float requested, bool onCredit = false) =>
            TryApply(QuotePort(requested, onCredit), emergency: false, onCredit);

        public bool TryEmergencyRepair() => TryApply(QuoteEmergency(), emergency: true);

        internal bool TryForcedRepair(out float charge)
        {
            charge = 0f;
            if (flow.ship == null || !flow.ship.IsDocked || flow.funds == null || !flow.funds.HasPendingForcedRepair
                || flow.ledger == null || Helm == null || !(flow.forcedRepairPriceMultiplier > 1f))
            {
                return false;
            }

            float normalPrice = flow.ledger.RepairCost(flow.forcedRepairHull);
            float price = normalPrice * flow.forcedRepairPriceMultiplier;
            if (!(price > normalPrice) || !flow.funds.TryCompleteForcedRepair(Helm, flow.forcedRepairHull, price, out charge))
            {
                return false;
            }

            flow.summary.BindHelm(Helm);
            return true;
        }

        private Quote QuoteFor(float requested, float unitPrice, bool onCredit = false)
        {
            if (!float.IsFinite(requested) || requested <= 0f || !float.IsFinite(unitPrice) || unitPrice <= 0f
                || (!onCredit && (!float.IsFinite(Balance) || Balance <= 0f)))
            {
                return default;
            }

            float amount = Mathf.Min(requested, Helm.maxHullIntegrity - Helm.HullIntegrity);
            if (!onCredit)
            {
                amount = Mathf.Min(amount, Balance / unitPrice);
            }
            if (amount <= 0f || Helm.HullIntegrity + amount <= Helm.HullIntegrity)
            {
                return default;
            }

            float cost = amount * unitPrice;
            return onCredit ? new Quote(amount, cost) : new Quote(amount, Mathf.Min(Balance, cost));
        }

        private bool TryApply(Quote quote, bool emergency, bool onCredit = false)
        {
            if (quote.Amount <= 0f || !flow.funds.TryRepairHull(Helm, quote.Amount, quote.Cost, emergency, onCredit))
            {
                return false;
            }

            flow.summary.BindHelm(Helm);
            Debug.Log($"[수리] {(emergency ? "응급" : onCredit ? "외상" : "정상")} +{quote.Amount:F2} / " +
                      $"{ContractLedger.FormatAmount(-quote.Cost)} / 선체 {Helm.HullIntegrity:F2}");
            return true;
        }
    }
}
