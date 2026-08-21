using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 폭풍 중에 규칙을 화면으로 옮긴다.
    ///
    /// 이 프로젝트에서 반복된 문제가 "규칙은 맞는데 보이지 않는 것"이었다.
    /// 폭풍은 특히 그렇다 — 파도 방향이 흔들리고, 0도가 최선이 아니고, 최적권이 여러 개다.
    /// 그 셋 다 화면에 없으면 플레이어는 내구도가 줄어드는 것만 보고 이유를 모른다.
    ///
    /// 손상률 표시가 핵심이다. 최적권이 다섯 칸인데 지금 어디에 있는지 모르면 고를 수가 없다.
    /// 조작을 바꾼 순간 값이 움직여야 더듬어 찾을 수 있다.
    /// </summary>
    public class StormIndicator : MonoBehaviour
    {
        public StormRun storm;

        [Header("파도 방향")]
        [Tooltip("뱃머리를 위로 둔 방위판. 파도가 오는 쪽에 표가 선다")]
        public RectTransform waveMarker;

        [Tooltip("방위판 반지름 (px). 표를 이 거리에 놓는다")]
        public float dialRadius = 34f;

        [Header("글자")]
        public TMP_Text angleText;
        public TMP_Text rateText;

        [Header("막대")]
        [Tooltip("손상률. 지금 초당 얼마나 깎이는지")]
        public RectTransform rateFill;

        [Tooltip("폭풍 진행. 얼마나 빠져나왔는지")]
        public RectTransform progressFill;

        public float barWidth = 220f;

        [Header("색")]
        [Tooltip("날씨 계열. 손상률이 낮을 때")]
        public Color calmColor = new Color(0.478f, 0.561f, 0.651f, 1f);   // #7A8FA6

        [Tooltip("손실 계열. 손상률이 높을 때")]
        public Color severeColor = new Color(0.761f, 0.227f, 0.227f, 1f); // #C23A3A

        [Tooltip("플레이어가 나아간 몫. 정보 계열")]
        public Color progressColor = new Color(0.639f, 0.855f, 1f, 1f);   // #A3DAFF

        public Color textColor = new Color(0.949f, 0.949f, 0.949f, 1f);

        /// <summary>손상률 막대가 가득 차는 기준. 가장 나쁜 조작에서의 초당 손상이다.</summary>
        public float WorstRate
        {
            get
            {
                if (storm == null || storm.helm == null)
                {
                    return 1f;
                }

                float top = storm.helm.maxSpeed;
                return (storm.baseDamageRate + storm.speedDamageFactor * top * top)
                       * storm.sideMultiplier;
            }
        }

        private void LateUpdate()
        {
            Refresh();
        }

        /// <summary>지금 상태를 표시에 옮긴다. 재생 없이 화면을 뽑을 때도 쓴다.</summary>
        public void Refresh()
        {
            if (storm == null || storm.helm == null)
            {
                return;
            }

            // 방위판은 뱃머리를 위로 둔다. 배가 돌면 파도 표가 도는 것으로 보여야
            // "내가 돌린 결과"로 읽힌다 — 세계 기준으로 두면 무엇이 움직였는지 알 수 없다.
            float relative = Mathf.DeltaAngle(storm.helm.transform.eulerAngles.y, storm.WaveHeading);

            if (waveMarker != null)
            {
                float radians = relative * Mathf.Deg2Rad;
                waveMarker.anchoredPosition = new Vector2(
                    Mathf.Sin(radians) * dialRadius, Mathf.Cos(radians) * dialRadius);

                // 표는 안쪽(배)을 가리킨다. 파도가 배로 밀려오는 방향이다.
                waveMarker.localRotation = Quaternion.Euler(0f, 0f, -relative + 180f);
            }

            float rate = storm.DamageRate;
            float severity = Mathf.Clamp01(rate / Mathf.Max(0.0001f, WorstRate));
            Color rateColour = Color.Lerp(calmColor, severeColor, severity);

            if (angleText != null)
            {
                angleText.color = textColor;
                angleText.text = $"파도 {storm.AngleToWaves:F0}°";
            }

            if (rateText != null)
            {
                // 숫자는 흰색으로 둔다. 심할수록 붉게 물들이면 정작 가장 급할 때
                // 어두운 붉은 글자가 검은 패널에 묻혀 읽히지 않는다.
                // 심각도는 바로 아래 막대가 색으로 말한다.
                rateText.color = textColor;
                rateText.text = $"손상 {rate:F2}/초";
            }

            if (rateFill != null)
            {
                rateFill.sizeDelta = new Vector2(barWidth * severity, rateFill.sizeDelta.y);

                Image image = rateFill.GetComponent<Image>();
                if (image != null)
                {
                    image.color = rateColour;
                }
            }

            if (progressFill != null)
            {
                progressFill.sizeDelta =
                    new Vector2(barWidth * storm.Progress, progressFill.sizeDelta.y);

                Image image = progressFill.GetComponent<Image>();
                if (image != null)
                {
                    image.color = progressColor;
                }
            }
        }
    }
}
