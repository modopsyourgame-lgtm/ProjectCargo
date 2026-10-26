using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 폭풍을 지역 상태로 다룬다. 배가 폭풍 구역에 들어서는 그 순간 시작된다.
    ///
    /// 처음에는 해적과 같은 "진행도상의 지점 이벤트"로 만들었는데 그게 틀렸다.
    /// 구역에 들어갔다가 V자로 급히 꺾어 나오면 발동 지점이 구역 밖으로 밀려나
    /// 폭풍이 아예 사라졌다 — 규칙의 구멍이지 전략이 아니었다.
    ///
    /// 지역 상태로 바꾸면 같은 조작이 유효한 전략이 된다. 구역을 얕게 스치면
    /// 폭풍도 짧다. 대신 항로를 크게 벗어난 만큼 연료와 시간을 쓴다.
    /// 그것이 원래 의도한 "통과 방식의 문제"에 맞는다.
    ///
    /// 폭풍의 길이는 항로가 구역 안을 얼마나 더 지나는지로 정해진다.
    /// 한동안 그 값을 진입 순간에 못 박아 두었는데, 그러면 폭풍 안에서 할 수 있는 일이 없어진다 —
    /// 앞을 안개로 막아 놓고 지도를 보게 하는 설계인데 지도에서 그린 것이 결과를 바꾸지 않았다.
    /// 지금은 폭풍이 도는 동안 항로가 바뀌면 남은 몫을 다시 잰다(UpdateRunningStorm).
    /// 이미 건넌 거리와 이미 입은 손상은 되돌리지 않으므로, 늦게 그릴수록 덜 줄어든다.
    /// </summary>
    public class StormTrigger : MonoBehaviour, IEncounterSource
    {
        public PirateEventScheduler scheduler;
        public ShipController ship;
        public VoyageRoute route;
        public StormZone stormZone;
        public VoyageEventHub eventHub;
        public CombatSession combatSession;

        [Tooltip("무대의 폭풍. 통과 거리를 여기에 넣어 준다")]
        [RuntimeBound("바다 무대가 다른 씬이라 SeaStageLoader.Bind가 채운다")]
        public StormRun storm;

        [Tooltip("직진으로 구역을 지날 때의 항로상 통과 거리 (km). 길이 환산의 기준점이다")]
        public float referenceInsideKm = 669f;

        [Tooltip("그때 바다 무대에서 건너야 할 거리 (m)")]
        public float referenceCrossing = 382f;

        [Tooltip("아무리 얕게 스쳐도 이보다 짧아지지는 않는다 (m)")]
        public float minimumCrossing = 60f;

        [Tooltip("구역 안을 1 km 지날 때마다 깎이는 내구도. 조작과 무관한 고정값이다")]
        public float damagePerInsideKm = 0.015f;

        /// <summary>이번 계약에서 겪은 폭풍 횟수.</summary>
        public int StormCount { get; private set; }

        // 한 번 겪은 구역은 빠져나갈 때까지 다시 발동하지 않는다.
        // 폭풍 동안 항해가 멈춰 있어 배는 여전히 구역 안이기 때문이다.
        private bool armed = true;

        /// <summary>이번 계약에서 폭풍이 가져간 조우 자리 수. 정원을 넘겨 먹지 않게 센다.</summary>
        private int consumedTriggers;

        /// <summary>지금 배가 폭풍 구역 안인지.</summary>
        public bool InsideZone =>
            stormZone != null && ship != null && stormZone.Contains(ship.transform.position);

        /// <summary>
        /// 폭풍을 이미 겪은 것으로 표시한다. 구역을 벗어나기 전까지 다시 발동하지 않는다.
        /// 검증이 실제 진입 없이 순서만 훑을 때 쓴다.
        /// </summary>
        public void MarkConsumedForTest()
        {
            armed = false;
        }

        /// <summary>진입 한 번이 조우 자리를 가져가는 몫만 흉내 낸다. 검증용.</summary>
        public void ConsumeTriggerForTest()
        {
            ConsumeStormBudget();
        }

        /// <summary>구역을 벗어난 것으로 표시해 다시 장전한다. 검증용.</summary>
        public void RearmForTest()
        {
            armed = true;
        }

        /// <summary>
        /// 폭풍이 조우 자리를 가져간다 — <b>계약당 폭풍 정원만큼만.</b>
        ///
        /// 이 트리거는 구역을 벗어나면 다시 장전되므로, 제한이 없으면 경계를 드나드는 것만으로
        /// 조우 정원 전부를 지울 수 있다. 재 봤더니 15쌍 중 13쌍에서 이득이었고, 가장 싼 쌍
        /// (Penang–Chennai)은 항로를 4 km 늘리고 폭풍 1 km만 스쳐 해적 하나($9,600)를 지웠다.
        ///
        /// 세는 쪽(PlannedStorms)은 처음부터 "지나면 1번"이었다. 먹는 쪽만 무제한이라
        /// 두 셈이 어긋나 있었던 것이고, 이제 세는 쪽을 상한으로 쓴다.
        /// </summary>
        private void ConsumeStormBudget()
        {
            int budget = scheduler != null ? scheduler.PlannedStorms() : 0;
            if (consumedTriggers < budget && scheduler.ConsumeOneTrigger())
            {
                consumedTriggers++;
            }
        }

        public void ResetTrigger()
        {
            StormCount = 0;
            consumedTriggers = 0;
            armed = true;
        }

        private void Update()
        {
            Evaluate();
            UpdateRunningStorm();
        }

        /// <summary>
        /// 폭풍이 도는 동안 항로가 바뀌면 남은 통과 거리와 손상을 다시 잰다.
        ///
        /// 배는 멈춰 있으므로 여기서 재는 값은 언제나 "지금 자리에서 앞으로 겪을 몫"이다.
        /// 항로를 건드리지 않으면 같은 값이 다시 들어가 아무 일도 일어나지 않는다.
        /// </summary>
        public void UpdateRunningStorm()
        {
            if (storm == null || !storm.IsRunning)
            {
                return;
            }

            storm.Replan(CrossingForCurrentRoute(),
                         StormDamage.ForInsideKm(RemainingInsideKm(), damagePerInsideKm));
        }

        /// <summary>진입을 확인하고 필요하면 폭풍을 시작한다. 재생 없이도 돌린다.</summary>
        public void Evaluate()
        {
            if (stormZone == null || ship == null || combatSession == null)
            {
                return;
            }

            if (combatSession.Phase != VoyagePhase.Sailing)
            {
                return;
            }

            bool inside = InsideZone;

            // 구역을 벗어나면 다음 진입을 위해 다시 장전한다.
            if (!inside)
            {
                armed = true;
                return;
            }

            if (!armed || ship.IsDocked)
            {
                return;
            }

            armed = false;
            StormCount++;

            float insideKm = RemainingInsideKm();
            float crossing = CrossingForCurrentRoute();
            float damage = StormDamage.ForInsideKm(insideKm, damagePerInsideKm);

            if (storm != null)
            {
                storm.crossingDistance = crossing;

                // 진입 시점의 각오. 폭풍 안에서 항로를 다시 그리면 남은 몫이 다시 계산된다.
                // 조타(A/D)로는 바뀌지 않는다 — 각도를 틀면 느려질 뿐 손상은 거리 비례 그대로다.
                storm.totalDamage = damage;
            }

            string reason = $"폭풍 #{StormCount} (진행도 {ship.Progress * 100f:F0}%)";
            Debug.Log($"[폭풍] 구역 진입 — 남은 항로가 구역 안을 {insideKm:F0} km 지난다 / " +
                      $"바다 무대 통과 거리 {crossing:F0} m / " +
                      $"손상 {damage:F1}");

            // 조우 정원 안에서 처리한다. 폭풍이 예정된 지점 하나를 가져간다.
            //
            // <b>계약당 폭풍 정원만큼만 가져간다.</b> 예전에는 진입할 때마다 무조건 하나씩 먹었는데,
            // 이 트리거는 구역을 벗어나면 다시 장전되므로 경계를 드나들면 몇 번이든 먹을 수 있었다.
            // 재 봤더니 15쌍 중 13쌍에서 이득이었고, 가장 싼 쌍(Penang–Chennai)은
            // 항로를 4 km 늘리고 폭풍 1 km만 스치면 해적 하나(무개입 $9,600)가 지워졌다 —
            // 순 +$9,566. 조우 정원 전부를 그렇게 지울 수 있었다.
            //
            // 세는 쪽(PlannedStorms)은 처음부터 "지나면 1번"이었다. 먹는 쪽만 무제한이라
            // 두 셈이 어긋나 있었던 것이다. 이제 세는 쪽을 상한으로 쓴다.
            ConsumeStormBudget();

            eventHub?.RaiseEvent(reason);
            combatSession.BeginStorm(reason);
        }

        /// <summary>
        /// 폭풍 구역에 들어서는 지점이 항로상 어디인지.
        ///
        /// 지점 이벤트가 아니라 지역이라 진행도로 물을 수 없다. 남은 항로를 앞에서부터
        /// 훑어 처음으로 구역 안에 드는 자리를 찾는다. 우회해서 지나지 않으면 없다고 답한다.
        /// </summary>
        public bool TryGetNextEncounter(out float routeDistance, out string label)
        {
            routeDistance = 0f;
            label = null;

            if (stormZone == null || route == null || ship == null || !armed)
            {
                return false;
            }

            const int steps = 600;
            float from = ship.TraveledDistance;
            float span = route.Distance - from;
            if (span <= 0f)
            {
                return false;
            }

            for (int i = 1; i <= steps; i++)
            {
                float distance = from + span * i / steps;
                if (!stormZone.Contains(route.PointAtDistance(distance)))
                {
                    continue;
                }

                routeDistance = distance;
                label = "폭풍 구역 진입";
                return true;
            }

            return false;
        }

        /// <summary>
        /// 지금 위치부터 도착까지, 항로가 폭풍 구역 안을 지나는 거리 (km).
        /// 이미 지나온 부분은 세지 않는다 — 앞으로 겪을 몫만이 폭풍의 길이다.
        /// </summary>
        public float RemainingInsideKm()
        {
            if (route == null || stormZone == null)
            {
                return 0f;
            }

            var points = new System.Collections.Generic.List<Vector3>
            {
                new Vector3(ship.transform.position.x, 0f, ship.transform.position.z),
            };

            // 배 앞에 남은 경유점과 도착지만 잇는다.
            float traveled = ship.TraveledDistance;
            System.Collections.Generic.IReadOnlyList<Vector3> routePoints = route.Points;
            System.Collections.Generic.IReadOnlyList<float> cumulative = route.CumulativeDistances;

            for (int i = 1; i < routePoints.Count; i++)
            {
                if (i < cumulative.Count && cumulative[i] <= traveled)
                {
                    continue;
                }

                points.Add(routePoints[i]);
            }

            return stormZone.MeasureInside(points);
        }

        /// <summary>남은 통과 거리를 바다 무대의 건널 거리로 바꾼다.</summary>
        public float CrossingForCurrentRoute()
        {
            float insideKm = RemainingInsideKm();
            if (referenceInsideKm <= 0f)
            {
                return referenceCrossing;
            }

            return Mathf.Max(minimumCrossing, referenceCrossing * insideKm / referenceInsideKm);
        }
    }
}
