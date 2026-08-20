using TMPro;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 화물선 내구도 표시.
    ///
    /// 하단 구석에 숫자만 두었을 때는 아무도 찾지 못했다. 값이 조용히 변하기 때문이다.
    /// 그래서 세 가지를 함께 쓴다 — 눈이 가는 자리, 깎이는 순간의 번쩍임, 얼마나 깎였는지의 숫자.
    /// 특히 감소량은 접촉이 이어지는 동안 계속 커지므로, "지금 깎이고 있다"가 숫자로 읽힌다.
    /// </summary>
    public class HullIndicator : MonoBehaviour
    {
        public CombatShipController helm;

        [Tooltip("표시를 켤지. 지금은 깎는 쪽이 없어 100에서 고정이라 꺼 둔다 — " +
                 "변하지 않는 숫자가 떠 있으면 노이즈다. 폭풍 이벤트가 들어오면 그때 켠다")]
        public bool showIndicator;

        [Tooltip("숫자와 감소량을 함께 담은 상자. 표시를 끄면 이것만 꺼진다")]
        public RectTransform root;

        [Tooltip("내구도 숫자. 크게 둔다")]
        public TMP_Text valueText;

        [Tooltip("숫자를 담은 상자. 손상 순간 살짝 부풀린다")]
        public RectTransform punchRoot;

        [Tooltip("떠오르는 감소량 숫자")]
        public TMP_Text deltaText;

        [Tooltip("감소량이 뜰 기준 위치")]
        public RectTransform deltaRoot;

        [Header("색")]
        public Color normalColor = new Color(0.949f, 0.949f, 0.949f, 1f); // #F2F2F2
        public Color damageColor = new Color(0.761f, 0.227f, 0.227f, 1f); // #C23A3A

        [Header("손상 순간")]
        [Tooltip("숫자가 붉게 남아 있는 시간 (초). 손상이 이어지면 계속 갱신된다")]
        public float flashSeconds = 0.25f;

        [Tooltip("번쩍일 때 부풀리는 배율")]
        public float punchScale = 1.15f;

        [Header("감소량 표시")]
        [Tooltip("손상이 멎은 뒤 숫자가 사라지기까지 (초)")]
        public float deltaFadeSeconds = 0.8f;

        [Tooltip("사라지는 동안 떠오르는 높이 (px)")]
        public float deltaRise = 24f;

        [Tooltip("이 시간 동안 손상이 없으면 한 번의 타격이 끝난 것으로 본다 (초)")]
        public float burstGapSeconds = 0.2f;

        [Header("경고")]
        [Tooltip("이 아래로 떨어지면 경고로 바뀐다")]
        public float warnThreshold = 20f;

        [Tooltip("경고 점멸 주기 (초)")]
        public float warnBlinkSeconds = 0.8f;

        [Tooltip("점멸이 가장 흐려졌을 때의 알파. 0으로 두면 숫자를 못 읽는 순간이 생긴다")]
        public float warnMinAlpha = 0.35f;

        private float lastIntegrity = -1f;
        private float flashTimer;
        private float burstAmount;
        private float burstIdleTimer = float.PositiveInfinity;
        private float fadeTimer = float.PositiveInfinity;

        private void LateUpdate()
        {
            Advance(Time.deltaTime);
        }

        /// <summary>표시를 처음 상태로 돌린다.</summary>
        public void ResetIndicator()
        {
            lastIntegrity = helm != null ? helm.HullIntegrity : -1f;
            flashTimer = 0f;
            burstAmount = 0f;
            burstIdleTimer = float.PositiveInfinity;
            fadeTimer = float.PositiveInfinity;

            if (root != null)
            {
                root.gameObject.SetActive(showIndicator);
            }

            if (showIndicator)
            {
                Apply();
            }
        }

        /// <summary>한 스텝 진행한다. 재생 없이 화면을 뽑을 때도 쓴다.</summary>
        public void Advance(float deltaTime)
        {
            if (root != null && root.gameObject.activeSelf != showIndicator)
            {
                root.gameObject.SetActive(showIndicator);
            }

            if (helm == null || !showIndicator)
            {
                return;
            }

            if (lastIntegrity < 0f)
            {
                lastIntegrity = helm.HullIntegrity;
            }

            float lost = lastIntegrity - helm.HullIntegrity;
            lastIntegrity = helm.HullIntegrity;

            if (lost > 0f)
            {
                // 한 번의 타격이 이어지는 동안에는 같은 숫자를 키운다.
                // 프레임마다 새 숫자를 띄우면 -0.05가 깜빡일 뿐 아무것도 읽히지 않는다.
                if (burstIdleTimer > burstGapSeconds)
                {
                    burstAmount = 0f;
                }

                burstAmount += lost;
                burstIdleTimer = 0f;
                fadeTimer = 0f;
                flashTimer = flashSeconds;
            }
            else
            {
                burstIdleTimer += deltaTime;
                flashTimer = Mathf.Max(0f, flashTimer - deltaTime);

                // 손상이 멎은 뒤에야 사라지기 시작한다.
                if (burstIdleTimer > burstGapSeconds)
                {
                    fadeTimer += deltaTime;
                }
            }

            Apply();
        }

        private void Apply()
        {
            if (helm == null)
            {
                return;
            }

            if (valueText != null)
            {
                valueText.text = $"선체 {helm.HullIntegrity:F0}<size=55%> / {helm.maxHullIntegrity:F0}</size>";
                valueText.color = ResolveValueColor();
            }

            if (punchRoot != null)
            {
                float t = flashSeconds <= 0f ? 0f : Mathf.Clamp01(flashTimer / flashSeconds);
                punchRoot.localScale = Vector3.one * Mathf.Lerp(1f, punchScale, t);
            }

            UpdateDelta();
        }

        private Color ResolveValueColor()
        {
            // 손상 중에는 경고보다 번쩍임이 먼저다. 방금 깎였다는 게 더 급한 소식이다.
            if (flashTimer > 0f)
            {
                return damageColor;
            }

            if (helm.HullIntegrity > warnThreshold)
            {
                return normalColor;
            }

            float phase = warnBlinkSeconds <= 0f
                ? 0f
                : Mathf.PingPong(Time.unscaledTime * (2f / warnBlinkSeconds), 1f);

            Color color = damageColor;
            color.a = Mathf.Lerp(warnMinAlpha, 1f, phase);
            return color;
        }

        private void UpdateDelta()
        {
            if (deltaText == null)
            {
                return;
            }

            if (burstAmount <= 0f || fadeTimer >= deltaFadeSeconds)
            {
                deltaText.gameObject.SetActive(false);
                return;
            }

            deltaText.gameObject.SetActive(true);
            deltaText.text = $"-{burstAmount:F0}";

            float t = deltaFadeSeconds <= 0f ? 1f : Mathf.Clamp01(fadeTimer / deltaFadeSeconds);
            Color color = damageColor;
            color.a = 1f - t;
            deltaText.color = color;

            if (deltaRoot != null)
            {
                Vector2 position = deltaRoot.anchoredPosition;
                deltaRoot.anchoredPosition = new Vector2(position.x, baseDeltaY + deltaRise * t);
            }
        }

        /// <summary>감소량 숫자가 떠오르기 시작하는 높이. 처음 한 번만 기억한다.</summary>
        private float baseDeltaY
        {
            get
            {
                if (!capturedBaseY && deltaRoot != null)
                {
                    capturedDeltaY = deltaRoot.anchoredPosition.y;
                    capturedBaseY = true;
                }
                return capturedDeltaY;
            }
        }

        private bool capturedBaseY;
        private float capturedDeltaY;
    }
}
