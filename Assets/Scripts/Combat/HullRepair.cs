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
            && Helm != null && Helm.HullIntegrity < Helm.maxHullIntegrity;

        public Quote QuotePort(float requested) => CanOfferPortRepair
            ? QuoteFor(requested, flow.ledger.repairPerHullDamage)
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

        public bool TryPortRepair(float requested) => TryApply(QuotePort(requested), emergency: false);

        public bool TryEmergencyRepair() => TryApply(QuoteEmergency(), emergency: true);

        private Quote QuoteFor(float requested, float unitPrice)
        {
            if (!float.IsFinite(requested) || requested <= 0f || !float.IsFinite(unitPrice) || unitPrice <= 0f
                || !float.IsFinite(Balance) || Balance <= 0f)
            {
                return default;
            }

            float amount = Mathf.Min(requested, Mathf.Min(Helm.maxHullIntegrity - Helm.HullIntegrity, Balance / unitPrice));
            if (amount <= 0f || Helm.HullIntegrity + amount <= Helm.HullIntegrity)
            {
                return default;
            }

            return new Quote(amount, Mathf.Min(Balance, amount * unitPrice));
        }

        private bool TryApply(Quote quote, bool emergency)
        {
            if (quote.Amount <= 0f || !flow.funds.TryRepairHull(Helm, quote.Amount, quote.Cost, emergency))
            {
                return false;
            }

            flow.summary.BindHelm(Helm);
            Debug.Log($"[수리] {(emergency ? "응급" : "정상")} +{quote.Amount:F2} / " +
                      $"{ContractLedger.FormatAmount(-quote.Cost)} / 선체 {Helm.HullIntegrity:F2}");
            return true;
        }
    }
}
