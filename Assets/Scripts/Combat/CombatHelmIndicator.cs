using TMPro;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 조타 상태를 화면 하단에 표시한다.
    ///
    /// 이 표시의 목적은 "입력이 곧바로 듣지 않는다"를 눈에 보이게 하는 것이다.
    /// 그래서 모든 항목이 목표와 현재를 나란히 보여준다.
    ///   타각 : 주황 세로선(목표) ↔ 흰 막대(현재). 둘 사이 간격이 곧 지연의 크기다.
    ///   속도 : 칸(목표 단계) ↔ 숫자(현재 속도).
    /// </summary>
    public class CombatHelmIndicator : MonoBehaviour
    {
        public CombatShipController helm;

        [Header("타각 막대")]
        public RectTransform rudderFill;
        public RectTransform rudderTargetMark;

        [Tooltip("트랙 폭의 절반(px). 타각 1.0이 이 거리에 대응한다")]
        public float trackHalfWidth = 200f;

        [Tooltip("채움 막대 높이(px)")]
        public float fillHeight = 12f;

        [Header("속도")]
        public TMP_Text speedText;


        [Tooltip("정지를 뺀 단계 수만큼 칸을 그린다")]
        public int speedBoxes = 4;

        private void LateUpdate()
        {
            Refresh();
        }

        /// <summary>표시를 지금 상태에 맞춘다. 재생 없이 화면을 뽑을 때도 쓴다.</summary>
        public void Refresh()
        {
            if (helm == null)
            {
                return;
            }

            UpdateRudder();
            UpdateSpeed();
        }

        private void UpdateRudder()
        {
            if (rudderFill != null)
            {
                float current = helm.CurrentRudder;

                // 중앙에서 좌우로 자라야 하므로 피벗을 방향에 따라 뒤집는다.
                rudderFill.pivot = new Vector2(current >= 0f ? 0f : 1f, 0.5f);
                rudderFill.anchoredPosition = Vector2.zero;
                rudderFill.sizeDelta = new Vector2(Mathf.Abs(current) * trackHalfWidth, fillHeight);
            }

            if (rudderTargetMark != null)
            {
                rudderTargetMark.anchoredPosition = new Vector2(helm.TargetRudder * trackHalfWidth, 0f);
            }
        }

        private void UpdateSpeed()
        {
            if (speedText == null)
            {
                return;
            }

            int filled = Mathf.Clamp(helm.SpeedStage, 0, speedBoxes);
            var boxes = new System.Text.StringBuilder(speedBoxes);
            for (int i = 0; i < speedBoxes; i++)
            {
                boxes.Append(i < filled ? '■' : '□');
            }

            speedText.text = $"{boxes}  {helm.CurrentSpeed:F1} / {helm.TargetSpeed:F1} m/s";
        }
    }
}
