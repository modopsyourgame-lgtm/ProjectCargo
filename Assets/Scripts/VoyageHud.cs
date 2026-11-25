using ProjectCargo.Combat;
using TMPro;
using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 좌상단 항해 정보 패널과 우상단 배속 표시를 갱신한다.
    /// 값 계산은 전부 ShipController가 들고 있고 여기서는 표시만 한다.
    /// </summary>
    public class VoyageHud : MonoBehaviour
    {
        public ShipController ship;
        public TimeAccelerator timeAccelerator;

        [Header("표시 대상")]
        public TMP_Text bodyText;
        public TMP_Text speedMultiplierText;

        [Tooltip("소지금 줄. 자동/수동 바로 아래에 둔다")]
        public TMP_Text fundsText;

        [Tooltip("소지금. 없으면 그 줄을 숨긴다")]
        public PlayerFunds funds;

        [Header("소지금 색")]
        public Color fundsColor = new Color(1f, 1f, 1f, 1f);

        [Tooltip("빚일 때")]
        public Color debtColor = new Color(0.761f, 0.227f, 0.227f, 1f); // #C23A3A

        private void Update()
        {
            if (ship != null && bodyText != null)
            {
                bodyText.text = BuildBody();
            }

            if (timeAccelerator != null && speedMultiplierText != null)
            {
                speedMultiplierText.text = $"{timeAccelerator.Multiplier:0.#}x";
            }

            RefreshFunds();
        }

        /// <summary>
        /// 소지금 줄.
        ///
        /// 지도에서 경유점을 끌면 하단에
        /// "추가 비용 -$8,044"가 뜨는데, 그걸 감당할 수 있는지 알려면 잔액이 같은 화면에 있어야 한다.
        /// 결과 화면에서 본 숫자를 외우고 있으라고 할 수는 없다.
        ///
        /// 그래서 지도를 펴도 이 패널은 남는다. 조타 표시는 하단 항로 문구와 겹쳐 숨기지만
        /// 이 값은 지도에서 오히려 더 필요하다.
        /// </summary>
        public void RefreshFunds()
        {
            if (fundsText == null)
            {
                return;
            }

            bool show = funds != null;
            if (fundsText.gameObject.activeSelf != show)
            {
                fundsText.gameObject.SetActive(show);
            }

            if (!show)
            {
                return;
            }

            fundsText.color = funds.InDebt ? debtColor : fundsColor;
            fundsText.text = BuildFunds();
        }

        /// <summary>소지금 줄의 문자열. 검증 코드가 같은 것을 읽는다.</summary>
        public string BuildFunds()
        {
            if (funds == null)
            {
                return string.Empty;
            }

            string cash = $"소지금   {ContractLedger.FormatBalance(funds.Balance)}";
            return funds.InDebt ? $"{cash} / 빚 {ContractLedger.FormatBalance(funds.Debt)}" : cash;
        }

        /// <summary>HUD 본문 문자열. 서식이 깨지지 않았는지 검증 코드에서 직접 확인한다.</summary>
        public string BuildBody()
        {
            string remainingTime = ship.IsDocked
                ? "정박 완료"
                : FormatDuration(ship.EstimatedSecondsRemaining);

            // 속도는 선속만 적는다. 남은 시간은 배속이 반영된 값이라 실제로 줄어든다.
            return $"남은 거리   {ship.RemainingDistance:F1} unit\n" +
                   $"남은 시간   {remainingTime}\n" +
                   $"현재 속도   {ship.CruiseSpeed:F1} unit/s";
        }

        /// <summary>초를 분:초로 표시한다. 1x에서 139초가 나오므로 초만 쓰면 읽기 불편하다.</summary>
        private static string FormatDuration(float seconds)
        {
            int total = Mathf.CeilToInt(seconds);
            return $"{total / 60:00}:{total % 60:00}";
        }
    }
}
