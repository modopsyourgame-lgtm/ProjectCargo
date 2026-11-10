using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 계약 한 판의 수지를 계산한다. 전투 결과가 돈으로 환산되는 유일한 지점이다.
    ///
    /// 배분의 의도는 "가만히 있으면 남는 게 없고, 잘 막을수록 돈이 된다"이다.
    /// 적자를 만드는 것은 약탈이어야 한다 — 전투를 잘할 이유가 거기서 생긴다.
    ///
    /// 그래서 운항비(연료 + 인건)는 아무리 크게 돌아가도 계약을 삼키지 않아야 한다.
    /// 한동안 연료 25% + 인건 20%가 둘 다 거리 비례였고, 그러면 우회 대가가 두 번 붙어
    /// 크게 돌아가는 순간 운항비만으로 이송비를 넘어섰다 — 그건 "돌아가면 손해"가 아니라
    /// "돌아가면 계약이 무의미해진다"였고, 판단이 아니라 금지였다.
    ///
    /// 지금은 인건이 계약 고정이고 연료만 거리 비례다. 경유점 다섯 개로 만들 수 있는
    /// 가장 긴 항로(지도 안 30,099 km, 계약의 11배)에서도 기본 수지가 남는다.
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

        [Tooltip("지금 계약. 이송비 배수와 약탈 손실을 여기서 읽는다")]
        public ActiveContract contract;

        // ── 전역 단가 ───────────────────────────────────────────────────
        //
        // 계약마다 달라지는 값은 여기 두지 않는다. 어디서 어디로 무엇을 옮기는지는 계약이 정하고,
        // "km당 얼마"와 "손상 1당 얼마"는 세상이 정한다. 섞으면 하나를 고칠 때 어디를 봐야 할지
        // 알 수 없게 된다.
        [Header("전역 단가 (임시 — 5단계에서 재조정)")]
        [Tooltip("이송비 기준. 거리 km당. 여기에 계약의 화물 배수가 곱해진다")]
        public float shippingPerKm = 44f;

        // 5-4에서 $3.1 → $5.5. 유지비 감각을 되돌리려고 올렸다.
        //
        // $3.1일 때 계약당 연료가 -$8,464로 이송비(+$120,137)의 7%였다. 항해가 공짜에 가까워
        // "기름값을 생각하며 항로를 정한다"는 감각이 사라졌다. $5.5면 -$15,017로 12.5%다.
        //
        // $8.0도 재 봤지만 안 골랐다. 이송비의 18%를 먹어 계약 순수익과 다른 균형을 흔드는데,
        // 얻는 것은 못 벌리는 경계뿐이었다 — 세 칸 폭이 $3.1에서 0.039회, $8.0에서도 0.10회로
        // 판별 가능한 최소 폭(0.28회)에 한참 못 미친다. 세 칸 폭은 연료로 푸는 문제가 아니다.
        // (BalanceLeverSweep이 세 값을 실제로 넣어 잰 값이다. 최적화는 돈을 안 보므로
        //  연료를 바꿔도 최적 항로는 좌표까지 같았고, 경계는 정확히 비례해서 움직였다.)
        [Tooltip("연료비. 항행 거리 km당. 계약 이송비의 12~13%가 되게 잡았다")]
        public float fuelPerKm = 5.5f;

        [Tooltip("승조원 인건비. 계약 거리 km당 — 실제로 몇 km를 달렸는지와 무관하다")]
        public float crewPerKm = 8.8f;

        // 손상원은 폭풍 하나뿐이다 — 전투는 선체를 안 깎는다(ContractRuntimeCheck가 못 박고 있다).
        //
        // 5-4에서 $600 → $260. "임시 — 5단계에서 재조정" 표시가 e01e415(2026-08-20, 폭풍이 생기기도 전)부터
        // 붙어 있었는데 5-4인 지금까지 한 번도 안 건드려졌던 값이다.
        //
        // 손상 계수(damagePerInsideKm, StormTrigger.cs)는 그대로 0.015 로 둔다 — 재 보니 선체는
        // 전투 밖에서 아무 제약이 아니다(전투 밖에는 파손 판정이 없고, 계약마다 조건 없이 100 으로
        // 되돌아간다. ContractSummary.ResetContract 참고 — 5-6 항목 "선체가 아무 일도 안 한다"). 그래서
        // "손상 몇 %가 적당한가"는 값으로 답할 질문이 아니었고, 화면에 보이는 손상량은 그대로 두고
        // <b>안 보이는 수리 단가만</b> 움직였다.
        //
        // $260 인 근거 — StormBalanceCheck 표1(폭풍 통과 vs 사전 우회)을 실력 50%에서 가르는 폭풍
        // 비용은 $5,206 이다(균형이 실제로 잰 두 갈래 값에서 역산). 표1이 쓰는 쌍(Singapore–Kolkata,
        // 구역 1,342 km)에서 손상은 1342 × 0.015 = 20.1, 그러니 수리 단가 = 5206 / 20.1 ≈ $259 → $260.
        [Tooltip("수리비. 선체 손상 1당. 폭풍만이 이 값을 걸리게 한다")]
        public float repairPerHullDamage = 260f;

        // ── 화물 투기 — 중도 탈출의 대가 (5-4 마무리 단계 2·3) ──────────────────────────
        //
        // 폭풍 안에서 항로를 다시 그려 입은 손상을 들어설 때의 각오보다 줄이고 빠져나오면(=탈출) 이송비의 이 몫을
        // 잃는다. 그동안 그 조작에 기름값 말고는 대가가 없어 표 2(계속 통과 vs 중도 탈출)가 전 구간 탈출 승이었다 —
        // 표 1을 가르는 손잡이(단가)로는 표 2를 못 가른다(탈출의 잔여 손상은 원래 작아 거의 안 움직인다).
        //
        // 왜 화물 투기인가: 실제 해운에 있는 일이고(급박할 때 화물을 버려 배를 가볍게 한다), "순수익에서 떼는
        // 벌점"보다 이름과 화면이 자연스럽다. 운임을 깎는 게 아니라 비용으로 센다 — 균형 모델
        // (StormBalanceCheck.BestEscapeNet)이 처음부터 그렇게 셌고, 게임이 모델과 같은 산수를 쓴다.
        //
        // 언제 무는가: 폭풍이 끝난 뒤 한 번 가린다(StormRun.Finish → StormDamage.IsEscape). 도중에 몇 번 고쳐
        // 그렸든 폭풍당 한 번이고, 줄였다 원래대로 돌려놓으면 안 문다. 정산은 CombatSession.EndCombat 이 하고
        // 횟수는 ContractSummary.JettisonCount 에 쌓인다.
        //
        // 0.85% 인 근거: 모델을 게임과 같은 합으로 맞춘 뒤(단계 1) 표 2 갈림이 moment 50%(폭풍을 반 건넜을 때)에
        // 놓이도록 쟀다(단계 2). 갈림 50.1%, 갈림이 moment 40~60%에 드는 J 의 폭 0.819%p. 값을 움직이면
        // StormBalanceCheck 의 "표 2 갈림이 의도한 자리에 든다"가 알려 준다 — 이 필드가 모델이 읽는 유일한 자리다.
        [Tooltip("화물 투기. 폭풍을 탈출로 지나면(들어설 때 각오보다 손상이 줄면) 이송비의 이 몫을 잃는다. 폭풍당 한 번")]
        public float jettisonFraction = 0.0085f;

        // ── 계약이 정하는 값 ────────────────────────────────────────────
        //
        // 값 자체는 계약이 들고 여기서는 읽기만 한다. 여기에도 한 벌 두면 두 곳이 생겨
        // 한쪽만 고치는 실수가 나고, 그때 화면과 검증이 서로 다른 수지를 낸다.

        /// <summary>
        /// 이송비 배수. 계약의 화물이 정한다.
        /// 계약이 없으면 1배다 — 곱하는 값이라 1이 무해하고, 그때는 거리 기준액이 그대로 나온다.
        /// </summary>
        public float ShippingMultiplier => contract != null ? contract.ShippingMultiplier : 1f;

        /// <summary>
        /// 약탈 1회당 손실. 계약의 화물이 정한다.
        ///
        /// 계약이 없으면 0이다. 여기에 임의 기본값을 주면 그 값이 조용히 수지에 섞여 들어
        /// "왜 손실이 이만큼인가"를 되짚을 수 없게 된다. 0이면 약탈이 공짜로 보여 바로 이상하다.
        /// </summary>
        public float RaidLossPerEvent => contract != null ? contract.RaidLossPerEvent : 0f;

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

            /// <summary>장부와 순수익에는 포함하고 결과 패널에서는 숨긴다.</summary>
            public readonly bool HideInResult;

            public Line(string label, float amount, bool isDivider = false, bool isTotal = false,
                        bool isBalance = false, bool hideInResult = false)
            {
                Label = label;
                Amount = amount;
                IsDivider = isDivider;
                IsTotal = isTotal;
                IsBalance = isBalance;
                HideInResult = hideInResult;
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

        public float Shipping => ContractKm * shippingPerKm * ShippingMultiplier;

        /// <summary>연료비. 실제로 지나온 거리에 붙는다 — 돌아가면 기름을 더 쓴다.</summary>
        public float Fuel => SailedKm * fuelPerKm;

        /// <summary>
        /// 승조원 인건비. 계약 거리에 붙는다 — 우회해도 늘지 않는다.
        ///
        /// 한동안 항행 거리 비례였는데, 그러면 우회 대가가 연료와 인건 양쪽으로 두 번 붙어
        /// 크게 돌아가는 순간 운항비만으로 계약이 무의미해졌다.
        /// 사람 삯은 "이 계약을 맡는 값"이지 "몇 km를 달렸는가"가 아니라, 이쪽이 뜻도 맞는다.
        /// 우회하면 기름값만 는다.
        /// </summary>
        public float Crew => ContractKm * crewPerKm;
        public float RaidLoss => (summary != null ? summary.TotalRaided : 0) * RaidLossPerEvent;
        public float Repair => (summary != null ? summary.TotalHullDamage : 0f) * repairPerHullDamage;

        /// <summary>
        /// 폭풍 하나를 탈출로 지났을 때 잃는 화물의 값. 이송비의 <paramref name="fraction"/> 몫.
        ///
        /// 정적이고 비율을 받는 이유: 균형 모델이 J 를 바꿔 가며 쓸어 보기 때문이다. 산수(이송비 x 비율)가
        /// 이 한 줄에만 있어야 모델과 장부가 갈라지지 않는다 — 장부는 <see cref="jettisonFraction"/>을 넘기고
        /// 모델은 쓸어 보는 값을 넘길 뿐이다.
        /// </summary>
        public static float JettisonCost(float shipping, float fraction) => shipping * fraction;

        /// <summary>
        /// 화물 투기. 탈출로 지난 폭풍마다 한 번씩 <see cref="JettisonCost"/> — 수리비와 같은 꼴(횟수 x 단가)이다.
        /// 탈출하지 않았으면 0이다.
        /// </summary>
        public float Jettison =>
            (summary != null ? summary.JettisonCount : 0) * JettisonCost(Shipping, jettisonFraction);

        /// <summary>
        /// 이 항행 거리로 갔을 때의 운항비 (연료 + 인건).
        ///
        /// 인건은 계약 고정이라 거리에 붙지 않는다. 이 식을 쓰는 쪽이 저마다
        /// "연료 + 인건" 한 덩어리로 곱하면 우회 대가가 실제의 네 배로 나온다 —
        /// 인건을 고정으로 바꾼 날 화면과 검증 셋이 전부 그렇게 틀렸다.
        /// </summary>
        public float OperatingCostFor(float sailedKm) => sailedKm * fuelPerKm + ContractKm * crewPerKm;

        /// <summary>우회로 더 드는 돈. 늘어난 거리에는 연료만 붙는다.</summary>
        public float DetourCostFor(float extraKm) => extraKm * fuelPerKm;

        /// <summary>순수익. 양수면 남고 음수면 적자다.</summary>
        public float Net => Shipping - RaidLoss - Fuel - Crew - Repair - Jettison;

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
                new Line("화물 투기", -Jettison, hideInResult: true),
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
            return $"계약 {ContractKm:F0} km · 항행 {SailedKm:F0} km" +
                   $"{(contract != null ? " · " + contract.Label : string.Empty)} / " +
                   $"이송 {FormatAmount(Shipping)} / 약탈 {FormatAmount(-RaidLoss)} / " +
                   $"연료 {FormatAmount(-Fuel)} / 인건 {FormatAmount(-Crew)} / " +
                   $"수리 {FormatAmount(-Repair)} / 투기 {FormatAmount(-Jettison)} → 순수익 {FormatAmount(Net)} {CurrencyCode}";
        }
    }
}
