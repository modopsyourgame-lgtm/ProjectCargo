using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 항로 진행도가 지정 지점을 지나면 해적 이벤트를 발동한다.
    /// 발동 지점을 시간이 아니라 진행도로 잡는 이유는, 배속을 바꿔도 같은 위치에서 나야 하기 때문이다.
    ///
    /// 몇 번 나올지는 위험 구역이 정한다 — 구역을 얼마나 가로지르느냐가 곧 횟수다.
    /// 위험 구역이 없으면 예전처럼 고정된 지점 목록을 그대로 쓴다.
    /// </summary>
    public class PirateEventScheduler : MonoBehaviour, IEncounterSource
    {
        public ShipController ship;
        public VoyageRoute route;
        public VoyageEventHub eventHub;
        public CombatSession combatSession;

        [Tooltip("위험 구역. 붙어 있으면 조우 횟수를 여기서 가져온다")]
        public DangerZone dangerZone;

        [Tooltip("폭풍 구역. 발동 지점이 이 안이면 해적 대신 폭풍이 된다")]
        public StormZone stormZone;

        [Tooltip("위험 구역이 없을 때 쓸 항로 진행도(0~1) 기준 발동 지점")]
        public float[] triggerProgress = { 0.25f, 0.5f, 0.75f };

        private bool[] fired;

        // 마지막으로 발동 지점을 깔았을 때의 예상 횟수. -1이면 아직 한 번도 깔지 않았다.
        private int plannedWhenLaid = -1;

        /// <summary>지금까지 발동한 횟수.</summary>
        public int FiredCount { get; private set; }

        /// <summary>지금 항로 기준으로 이번 계약에서 나올 총 횟수.</summary>
        public int PlannedEvents =>
            dangerZone != null ? dangerZone.ExpectedEvents : triggerProgress.Length;

        /// <summary>
        /// 지금 항로에서 발동 지점 중 몇 개가 폭풍인지.
        ///
        /// 폭풍은 조우를 늘리지 않고 성격만 바꾼다. 그래서 계약 시간이 늘지 않고,
        /// 폭풍을 피하려 우회하면 그 지점이 구역 밖으로 나가 해적으로 되돌아간다.
        /// </summary>
        public int PlannedStorms()
        {
            if (stormZone == null)
            {
                return 0;
            }

            // 지점이 아니라 지역이다. 항로가 구역을 지나면 폭풍 한 번을 겪는다.
            return stormZone.Avoided ? 0 : 1;
        }

        /// <summary>폭풍을 뺀 해적 조우 수.</summary>
        public int PlannedPirates() => Mathf.Max(0, triggerProgress.Length - PlannedStorms());

        /// <summary>
        /// 예정된 조우 하나를 폭풍에게 넘긴다. 발동하지 않고 쓴 것으로만 표시한다.
        ///
        /// 폭풍은 지역 상태라 구역에 들어서는 순간 시작된다. 그런데 조우 정원은 3회로 정해져 있어,
        /// 폭풍이 그냥 얹히면 총 4회가 된다. 그래서 폭풍이 시작될 때 예정된 지점 하나를 소비한다.
        ///
        /// 위치로 "구역 안 지점만 건너뛰기"를 하면 구멍이 남는다 — 구역을 얕게 스쳐서
        /// 안에 예정된 지점이 하나도 없으면 폭풍이 정원 밖에서 하나 더 생긴다.
        /// </summary>
        public bool ConsumeOneTrigger()
        {
            if (fired == null)
            {
                return false;
            }

            for (int i = 0; i < fired.Length; i++)
            {
                if (fired[i])
                {
                    continue;
                }

                fired[i] = true;
                ConsumedCount++;

                Debug.Log($"[이벤트] 발동 지점 {triggerProgress[i] * 100f:F0}%를 폭풍이 가져갔다 / " +
                          $"남은 해적 {RemainingPirates()}회");
                return true;
            }

            return false;
        }

        /// <summary>폭풍이 가져간 조우 수.</summary>
        public int ConsumedCount { get; private set; }

        /// <summary>
        /// i번째 지점이 이미 결판났는지(발동했거나 폭풍이 가져갔거나).
        /// 검증이 "남은 지점"만 골라 보려면 이 구분이 필요하다 —
        /// 이미 쓴 자리는 배 뒤에 있는 게 정상이고, 남은 자리는 앞에 있어야 한다.
        /// </summary>
        public bool HasFired(int index) =>
            fired != null && index >= 0 && index < fired.Length && fired[index];

        /// <summary>아직 남은 해적 조우 수.</summary>
        public int RemainingPirates()
        {
            if (fired == null)
            {
                return triggerProgress.Length;
            }

            int left = 0;
            foreach (bool done in fired)
            {
                if (!done)
                {
                    left++;
                }
            }

            return left;
        }

        private void Start()
        {
            ResetTriggers();
        }

        private void Update()
        {
            Evaluate();
        }

        /// <summary>
        /// 다음 해적 조우가 항로상 어디인지. 아직 발동하지도 폭풍에 넘기지도 않은 첫 지점이다.
        /// </summary>
        public bool TryGetNextEncounter(out float routeDistance, out string label)
        {
            routeDistance = 0f;
            label = null;

            if (fired == null || route == null || ship == null)
            {
                return false;
            }

            for (int i = 0; i < triggerProgress.Length && i < fired.Length; i++)
            {
                if (fired[i])
                {
                    continue;
                }

                if (!EncounterSchedule.TryFindDistanceForProgress(
                        route, route.EndPoint, route.ContractDistance,
                        triggerProgress[i], ship.TraveledDistance, out routeDistance))
                {
                    continue;
                }

                label = $"해적 조우 (진행도 {triggerProgress[i] * 100f:F0}%)";
                return true;
            }

            return false;
        }

        /// <summary>발동 기록을 지운다. 검증 코드가 항해를 되돌릴 때도 쓴다.</summary>
        public void ResetTriggers()
        {
            fired = new bool[triggerProgress.Length];
            FiredCount = 0;
            ConsumedCount = 0;
            plannedWhenLaid = -1;
        }

        /// <summary>진행도를 확인하고 필요하면 이벤트를 발동한다. Update와 분리해 재생 없이도 돌린다.</summary>
        public void Evaluate()
        {
            if (fired == null || fired.Length != triggerProgress.Length)
            {
                fired = new bool[triggerProgress.Length];
            }

            // 전투 중에는 항해가 멈춰 있지만, 상태가 확실할 때만 다음 발동을 허용한다.
            if (combatSession != null && combatSession.Phase != VoyagePhase.Sailing)
            {
                return;
            }

            if (route.ContractDistance <= 0f)
            {
                return;
            }

            // 진행도는 배에게 묻는다. 직선 항로에서는 예전과 같은 값이고,
            // 수동으로 항로를 잃은 뒤에도 뜻이 유지된다.
            float progress = ship.Progress;

            if (dangerZone != null)
            {
                RebuildFromZone(progress);
            }

            for (int i = 0; i < triggerProgress.Length; i++)
            {
                if (fired[i] || progress < triggerProgress[i])
                {
                    continue;
                }

                fired[i] = true;

                FiredCount++;
                string reason = $"해적 조우 #{FiredCount} (진행도 {triggerProgress[i] * 100f:F0}%)";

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

        /// <summary>
        /// 남은 발동 지점을 지금 항로에 맞춰 다시 깐다.
        ///
        /// 항해 도중에 항로를 바꿔도 즉시 반영된다 — 지금 우회하면 남은 조우가 줄어야
        /// "위험을 피한다"는 말이 성립한다. 계약 시작 때 한 번만 정하면, 구역에 들어간 뒤
        /// 빠져나오는 판단이 아무 의미가 없어진다.
        ///
        /// 이미 발동한 것은 건드리지 않고, 남은 몫만 지금 위치와 도착 사이에 고르게 편다.
        /// 출항 직후(진행도 0, 3회)에는 0.25 · 0.5 · 0.75가 나와 예전과 같다.
        ///
        /// 횟수가 바뀔 때만 다시 깐다. 매 프레임 다시 깔면 남은 지점이 배보다 항상 앞에 놓여
        /// 진행도가 영원히 따라잡지 못한다 — 이벤트가 한 번도 발동하지 않는다.
        /// </summary>
        private void RebuildFromZone(float progress)
        {
            int planned = dangerZone.ExpectedEvents;
            if (planned == plannedWhenLaid)
            {
                return;
            }

            plannedWhenLaid = planned;

            // 발동한 것과 폭풍이 가져간 것 둘 다 '이미 쓴 자리'다.
            // FiredCount만 세면 폭풍이 가져간 지점이 다시 살아나 정원이 늘어난다.
            int resolved = FiredCount + ConsumedCount;
            int remaining = Mathf.Max(0, planned - resolved);

            // 남은 지점은 지금 진행도보다 **앞에만** 놓는다.
            //
            // 진행도와 같거나 뒤에 놓으면 바로 다음 줄의 발동 검사(progress >= triggerProgress[i])가
            // 그 프레임에 통과해 버린다. 진행도 1.0에서는 남은 폭이 0이라 남은 몫이 전부 1.0에
            // 얹혔고, 그래서 도착과 동시에 조우가 열려 계약이 전투 도중에 끝났다.
            //
            // 앞에 자리가 없으면 버린다. 남은 항로가 없는데 조우를 치르게 할 방법은 없고,
            // 억지로 끼워 넣으면 그게 정확히 "도착 지점 발동"이 된다.
            // 진행도가 1을 넘어 폭이 음수가 되는 경우도 같은 자리에서 함께 걸린다.
            var laid = new List<float>(remaining);
            float span = 1f - progress;

            // 정박했으면 남은 항로가 없다. 진행도만 보면 이 자리를 놓친다 —
            // 배가 항로 끝에 닿아도 목적지까지의 직선 거리가 부동소수로 0이 아니라
            // 폭이 아주 조금 남고, 거기에 지점이 하나 얹혀 영원히 결판나지 않는 조우가 된다.
            bool arrived = ship != null && ship.IsDocked;

            if (span > 0f && !arrived)
            {
                for (int i = 0; i < remaining; i++)
                {
                    float at = progress + span * (i + 1f) / (remaining + 1f);

                    // 폭이 아주 좁으면 더해도 값이 그대로일 수 있다. 그건 앞에 놓은 게 아니다.
                    // 균등 배치라 뒤로 갈수록 멀어지므로, 여기서 걸리면 그 뒤도 볼 것 없다.
                    if (at <= progress)
                    {
                        break;
                    }

                    laid.Add(at);
                }
            }

            if (laid.Count < remaining)
            {
                Debug.Log($"[이벤트] 남은 조우 {remaining - laid.Count}회를 버렸다 — " +
                          $"진행도 {progress * 100f:F1}% 앞에 놓을 자리가 없다 " +
                          $"({(arrived ? "정박함" : $"남은 폭 {Mathf.Max(0f, span) * 100f:F2}%")})");
            }

            var next = new float[resolved + laid.Count];
            var nextFired = new bool[next.Length];

            for (int i = 0; i < resolved; i++)
            {
                next[i] = i < triggerProgress.Length ? triggerProgress[i] : 0f;
                nextFired[i] = true;
            }

            for (int i = 0; i < laid.Count; i++)
            {
                next[resolved + i] = laid[i];
            }

            triggerProgress = next;
            fired = nextFired;
        }
    }
}
