using UnityEngine;
using UnityEngine.UI;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 선체에 무언가 닿는 순간 화면 가장자리를 붉게 물들인다.
    ///
    /// 상단 내구도 숫자는 시선이 거기 있을 때만 읽힌다. 들이받는 순간에는 시선이 보트에 가 있으므로,
    /// 가운데를 비워 둔 가장자리 신호로 알린다 — 주변시로 잡히면서 선체를 가리지 않는다.
    /// </summary>
    public class ContactFlash : MonoBehaviour
    {
        public PirateSquad squad;

        [Tooltip("화면 전체를 덮는 비네트. 가운데는 비어 있다")]
        public Image vignette;

        [Tooltip("번쩍임이 이어지는 시간 (초)")]
        public float flashSeconds = 0.15f;

        [Tooltip("가장 밝을 때의 알파")]
        public float peakAlpha = 0.55f;

        public Color flashColor = new Color(0.761f, 0.227f, 0.227f, 1f); // #C23A3A

        private int lastImpactCount = -1;
        private float timer;

        private void LateUpdate()
        {
            Advance(Time.deltaTime);
        }

        public void ResetFlash()
        {
            lastImpactCount = squad != null ? squad.ImpactCount : 0;
            timer = 0f;
            Apply();
        }

        /// <summary>한 스텝 진행한다. 재생 없이 화면을 뽑을 때도 쓴다.</summary>
        public void Advance(float deltaTime)
        {
            if (squad == null)
            {
                return;
            }

            if (lastImpactCount < 0)
            {
                lastImpactCount = squad.ImpactCount;
            }

            // 접촉이 새로 시작된 횟수가 늘면 그 순간이다. 여러 척이 동시에 닿아도 한 번만 친다.
            if (squad.ImpactCount > lastImpactCount)
            {
                lastImpactCount = squad.ImpactCount;
                timer = flashSeconds;
            }
            else
            {
                timer = Mathf.Max(0f, timer - deltaTime);
            }

            Apply();
        }

        private void Apply()
        {
            if (vignette == null)
            {
                return;
            }

            if (timer <= 0f)
            {
                vignette.gameObject.SetActive(false);
                return;
            }

            vignette.gameObject.SetActive(true);

            Color color = flashColor;
            color.a = peakAlpha * (flashSeconds <= 0f ? 1f : timer / flashSeconds);
            vignette.color = color;
        }
    }
}
