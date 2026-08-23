using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 계약 한 판의 수지를 계산한다. 전투 결과가 돈으로 환산되는 유일한 지점이다.
    ///
    /// 배분의 의도는 "가만히 있으면 남는 게 없고, 잘 막을수록 돈이 된다"이다 —
    /// 무개입(약탈 3.3회)이면 거의 본전, 완벽 방어면 이송비의 절반쯤이 남고,
    /// 다섯 번 넘게 털리면 적자다. 전투를 잘할 이유가 여기서 처음 생긴다.
    ///
    /// 수치는 전부 임시다. 5단계에서 화물 종류·위험도가 붙으면 다시 잡는다.
    ///
    /// 순수익은 PlayerFunds로 흘러 소지금이 된다. 잔액 줄도 여기서 함께 만드는 이유는,
    /// 화면과 콘솔이 같은 목록을 읽어야 둘이 어긋나지 않기 때문이다 —
    /// 표시하는 쪽에서 줄을 따로 이어 붙이면 한쪽만 고치는 실수가 난다.
    /// </summary>
    public class ContractLedger : MonoBehaviour
    {
        // ── 통화 ────────────────────────────────────────────────────────
        // 바꿀 일이 생기면 여기만 고친다.
        public const string CurrencySymbol = "$";
        public const string CurrencyCode = "USD";

        public ContractSummary summary;
        public VoyageRoute route;

        [Tooltip("실제로 지나온 거리를 읽을 곳. 수동으로 돌아다닌 몫까지 연료가 든다")]
        public ShipController ship;

        [Tooltip("소지금. 연결하면 수지 아래에 잔액 줄이 붙는다")]
        public PlayerFunds funds;

        [Header("단가 (임시 — 5단계에서 재조정)")]
        [Tooltip("이송비. 거리 km당. 나중에 화물 종류와 위험도가 여기에 곱해진다")]
        public float shippingPerKm = 44f;

        [Tooltip("연료비. 거리 km당. 이송비의 25%")]
        public float fuelPerKm = 11f;

        [Tooltip("승조원 인건비. 거리 km당. 이송비의 20%")]
        public float crewPerKm = 8.8f;

        [Tooltip("수리비. 선체 손상 1당. 지금은 손상원이 없어 항상 0이다")]
        public float repairPerHullDamage = 600f;

        [Tooltip("약탈 1회당 손실. 이송비의 15%")]
        public float raidLossPerEvent = 18000f;

        /// <summary>수지 한 줄. 부호는 금액에 그대로 들어 있다.</summary>
        public readonly struct Line
        {
            public readonly string Label;
            public readonly float Amount;

            /// <summary>구분선인지. 금액 없이 가로줄만 그린다.</summary>
            public readonly bool IsDivider;

            /// <summary>결론 줄인지. 가장 크게 그린다.</summary>
            public readonly bool IsTotal;

            /// <summary>
            /// 잔액 줄인지. 수입도 지출도 아니라 부호를 강제로 붙이지 않는다.
            /// "+$50,000"은 5만 원을 벌었다는 뜻으로 읽힌다 — 잔액은 그런 값이 아니다.
            /// </summary>
            public readonly bool IsBalance;

            public Line(string label, float amount, bool isDivider = false, bool isTotal = false,
                        bool isBalance = false)
            {
                Label = label;
                Amount = amount;
                IsDivider = isDivider;
                IsTotal = isTotal;
                IsBalance = isBalance;
            }
        }

        /// <summary>
        /// 계약 거리 (km). 두 항구 사이 직선이라 우회해도 변하지 않는다.
        /// 이송비는 "이만큼 옮겨 주기로 한 계약"의 대가지 실제로 몇 km를 달렸는지가 아니다.
        /// </summary>
        public float ContractKm => route != null ? route.ContractDistance : 0f;

        /// <summary>
        /// 항행 거리 (km). 경유점을 찍어 우회하면 늘어난다.
        ///
        /// 실제로 지나온 거리가 있으면 그걸 쓴다 — 수동으로 헤맨 몫까지 연료가 들기 때문이다.
        /// 아직 출항 전이면 계획된 항로 길이로 대신한다(경유점을 찍는 동안의 예상치).
        /// </summary>
        public float SailedKm => ship != null && ship.TotalSailedDistance > 0f
            ? ship.TotalSailedDistance
            : (route != null ? route.Distance : 0f);

        /// <summary>우회로 늘어난 거리 (km).</summary>
        public float DetourKm => Mathf.Max(0f, SailedKm - ContractKm);

        public float Shipping => ContractKm * shippingPerKm;
        public float Fuel => SailedKm * fuelPerKm;
        public float Crew => SailedKm * crewPerKm;
        public float RaidLoss => (summary != null ? summary.TotalRaided : 0) * raidLossPerEvent;
        public float Repair => (summary != null ? summary.TotalHullDamage : 0f) * repairPerHullDamage;

        /// <summary>순수익. 양수면 남고 음수면 적자다.</summary>
        public float Net => Shipping - RaidLoss - Fuel - Crew - Repair;

        /// <summary>표시 순서대로 늘어놓은 수지. 패널과 로그가 같은 것을 읽는다.</summary>
        public List<Line> BuildLines()
        {
            int raids = summary != null ? summary.TotalRaided : 0;

            var lines = new List<Line>
            {
                new Line("이송비", Shipping),
                new Line($"약탈 손실 ({raids}회)", -RaidLoss),
                new Line(string.Empty, 0f, isDivider: true),
                new Line("연료비", -Fuel),
                new Line("승조원 인건비", -Crew),
                new Line("수리비", -Repair),
                new Line(string.Empty, 0f, isDivider: true),
                new Line("순수익", Net, isTotal: true),
            };

            // 이전 잔액 → 순수익 → 새 잔액. 순수익이 가운데 있어 셋이 한 줄기로 읽힌다.
            if (funds != null)
            {
                lines.Add(new Line(string.Empty, 0f, isDivider: true));
                lines.Add(new Line("이전 잔액", funds.PreviousBalance, isBalance: true));
                lines.Add(new Line("새 잔액", funds.Balance, isBalance: true));
            }

            return lines;
        }

        /// <summary>
        /// 금액을 부호와 함께 적는다.
        /// 0을 비교로 판단하면 -0이 +0과 같다고 나와 지출인 수리비가 +$0으로 적힌다.
        /// 부호 비트를 직접 봐야 -$0이 유지된다.
        /// </summary>
        public static string FormatAmount(float amount)
        {
            string sign = float.IsNegative(amount) ? "-" : "+";
            return $"{sign}{CurrencySymbol}{Mathf.Abs(Mathf.Round(amount)):N0}";
        }

        /// <summary>
        /// 잔액. 수지 항목과 달리 부호를 강제로 붙이지 않는다.
        /// 마이너스일 때만 붙는데, 그때는 그게 빚이라는 뜻이라 붙는 게 맞다.
        /// </summary>
        public static string FormatBalance(float amount)
        {
            float rounded = Mathf.Round(amount);
            string sign = rounded < 0f ? "-" : string.Empty;
            return $"{sign}{CurrencySymbol}{Mathf.Abs(rounded):N0}";
        }

        /// <summary>콘솔용 한 줄 요약.</summary>
        public string BuildOneLine()
        {
            return $"계약 {ContractKm:F0} km · 항행 {SailedKm:F0} km / " +
                   $"이송 {FormatAmount(Shipping)} / 약탈 {FormatAmount(-RaidLoss)} / " +
                   $"연료 {FormatAmount(-Fuel)} / 인건 {FormatAmount(-Crew)} / " +
                   $"수리 {FormatAmount(-Repair)} → 순수익 {FormatAmount(Net)} {CurrencyCode}";
        }
    }
}
