using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 항로 진행도가 지정 지점을 지나면 해적 이벤트를 발동한다.
    /// 발동 지점을 시간이 아니라 진행도로 잡는 이유는, 배속을 바꿔도 같은 위치에서 나야 하기 때문이다.
    /// </summary>
    public class PirateEventScheduler : MonoBehaviour
    {
        public ShipController ship;
        public VoyageRoute route;
        public VoyageEventHub eventHub;
        public CombatSession combatSession;

        [Tooltip("항로 진행도(0~1) 기준 발동 지점")]
        public float[] triggerProgress = { 0.25f, 0.5f, 0.75f };

        private bool[] fired;

        /// <summary>지금까지 발동한 횟수.</summary>
        public int FiredCount { get; private set; }

        private void Start()
        {
            ResetTriggers();
        }

        private void Update()
        {
            Evaluate();
        }

        /// <summary>발동 기록을 지운다. 검증 코드가 항해를 되돌릴 때도 쓴다.</summary>
        public void ResetTriggers()
        {
            fired = new bool[triggerProgress.Length];
            FiredCount = 0;
        }

        /// <summary>진행도를 확인하고 필요하면 이벤트를 발동한다. Update와 분리해 재생 없이도 돌린다.</summary>
        public void Evaluate()
        {
            if (fired == null || fired.Length != triggerProgress.Length)
            {
                ResetTriggers();
            }

            // 전투 중에는 항해가 멈춰 있지만, 상태가 확실할 때만 다음 발동을 허용한다.
            if (combatSession != null && combatSession.Phase != VoyagePhase.Sailing)
            {
                return;
            }

            if (route.Distance <= 0f)
            {
                return;
            }

            float progress = ship.TraveledDistance / route.Distance;

            for (int i = 0; i < triggerProgress.Length; i++)
            {
                if (fired[i] || progress < triggerProgress[i])
                {
                    continue;
                }

                fired[i] = true;
                FiredCount++;

                string reason = $"해적 조우 #{i + 1} (진행도 {triggerProgress[i] * 100f:F0}%)";

                // 허브가 배속을 1x로 되돌리고, 그다음 전투로 들어간다.
                if (eventHub != null)
                {
                    eventHub.RaiseEvent(reason);
                }

                if (combatSession != null)
                {
                    combatSession.BeginCombat(reason);
                }

                // 한 프레임에 하나만 발동시킨다. 진행도가 크게 뛰어도 전투가 겹치지 않는다.
                return;
            }
        }
    }
}
