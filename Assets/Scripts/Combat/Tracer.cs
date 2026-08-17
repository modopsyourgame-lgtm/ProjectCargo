using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 사격 궤적선. 즉시 명중이므로 날아가는 연출 없이 잠깐 그었다 지운다.
    /// 여기서는 LineRenderer를 쓴다 — 항로 점선과 달리 대시 길이를 맞출 필요가 없는 직선 하나다.
    /// </summary>
    public class Tracer : MonoBehaviour
    {
        public LineRenderer line;

        [Tooltip("궤적선이 보이는 시간 (초)")]
        public float duration = 0.08f;

        private float remaining;

        public bool IsVisible => remaining > 0f;

        public void Show(Vector3 from, Vector3 to)
        {
            if (line == null)
            {
                return;
            }

            line.positionCount = 2;
            line.SetPosition(0, from);
            line.SetPosition(1, to);
            line.enabled = true;
            remaining = duration;
        }

        public void Advance(float deltaTime)
        {
            if (remaining <= 0f)
            {
                return;
            }

            remaining -= deltaTime;
            if (remaining <= 0f && line != null)
            {
                line.enabled = false;
            }
        }

        public void Hide()
        {
            remaining = 0f;
            if (line != null)
            {
                line.enabled = false;
            }
        }
    }
}
