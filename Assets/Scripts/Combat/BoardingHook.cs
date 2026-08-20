using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 선체에 걸린 갈고리 하나와 그 위의 승선 게이지.
    /// 게이지가 차오르면 약탈이 성공하고, 0으로 내려가면 갈고리가 떨어진다.
    /// </summary>
    public class BoardingHook : MonoBehaviour
    {
        [Tooltip("이 갈고리를 건 보트")]
        [RuntimeBound("걸린 보트가 없으면 비어 있는 게 정상이다. Attach가 채운다")]
        public PirateBoat boat;

        /// <summary>0~100. 100이 되면 약탈 성공.</summary>
        public float Progress { get; private set; }

        /// <summary>지금 이 갈고리를 막고 있는 보안관 수.</summary>
        public int Defenders { get; set; }

        /// <summary>갈고리가 걸린 뒤 흐른 시간 (초).</summary>
        public float SecondsSinceAttach { get; private set; }

        public bool IsActive => boat != null;

        /// <summary>
        /// 저지당해 게이지가 바닥났는지.
        /// 걸린 직후의 0과 구분하려고 경과 시간과 방어 인원을 함께 본다 —
        /// 막는 사람이 붙어 있는데 0이면 밀어낸 것이고, 아무도 없는데 0이면 이제 막 걸린 것이다.
        /// </summary>
        public bool IsSuppressed => IsActive && Progress <= 0f && Defenders > 0 && SecondsSinceAttach > 1f;

        public void Attach(PirateBoat owner, Vector3 localPosition)
        {
            boat = owner;
            Progress = 0f;
            Defenders = 0;
            SecondsSinceAttach = 0f;
            transform.localPosition = localPosition;
            gameObject.SetActive(true);
        }

        public void Detach()
        {
            boat = null;
            Progress = 0f;
            Defenders = 0;
            gameObject.SetActive(false);
        }

        /// <summary>게이지를 진행시킨다. 반환값은 100에 도달했는지 여부.</summary>
        public bool Advance(float deltaTime, float fillPerSecond, float suppressPerGuard)
        {
            SecondsSinceAttach += deltaTime;
            float rate = fillPerSecond - suppressPerGuard * Defenders;
            Progress = Mathf.Clamp(Progress + rate * deltaTime, 0f, 100f);
            return Progress >= 100f;
        }

    }
}
