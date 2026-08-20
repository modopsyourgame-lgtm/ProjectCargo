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
