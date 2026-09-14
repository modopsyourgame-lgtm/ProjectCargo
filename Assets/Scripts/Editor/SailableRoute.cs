using System;
using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 육지를 아는 자. 최저 우회를 재는 쪽이 전부 여기를 지난다.
    ///
    /// 육지가 들어온 뒤로 "가장 싼 항로"는 더 이상 두 항구를 잇는 직선이 아니다.
    /// 15쌍 중 4쌍은 직선이 육지를 가로지르고, 그 직선은 아무도 갈 수 없다.
    /// 갈 수 없는 길로 잰 값은 균형의 근거가 못 된다.
    ///
    /// 식을 검사마다 따로 쓰지 않고 여기 모은 이유가 있다. 배수를 한 군데서만 고치면
    /// 검사 열한 자리가 같은 자로 재게 된다 — 하나만 빠뜨리면 그 검사는 육지 없는 세계를
    /// 재면서 통과한다. 그건 실패보다 나쁘다.
    /// </summary>
    internal static class SailableRoute
    {
        /// <summary>
        /// 씬의 육지. 없으면 <b>실패로 알린다</b> — 조용히 육지 없는 세계를 재면 안 된다.
        /// </summary>
        public static LandMass Require(string tag)
        {
            var land = UnityEngine.Object.FindFirstObjectByType<LandMass>();
            if (land == null)
            {
                Debug.Log($"[{tag}] 육지 — 씬에 LandMass가 없다 / 실패 " +
                          "(육지 없이 잰 우회 비용은 균형의 근거가 못 된다)");
                return null;
            }

            land.Rebuild();
            return land;
        }

        /// <summary>
        /// 통과 거리에 육지 벌점을 얹은 자. RouteOptimizer는 이걸 그대로 받는다 —
        /// "지날 수 없는 곳"이라는 제약 슬롯을 따로 만들지 않는다.
        /// </summary>
        public static Func<float> Measure(LandMass land, Func<float> inside)
        {
            if (land == null)
            {
                return inside;
            }

            return () => inside() + land.RoutePenalty;
        }

        /// <summary>육지만 피하는, 갈 수 있는 가장 짧은 항로. 못 찾으면 null.</summary>
        public static List<Vector3> Shortest(
            VoyageRoute route, LandMass land, int maxWaypoints, int restarts)
        {
            return RouteOptimizer.Minimise(
                route, Measure(land, () => 0f), 1f, maxWaypoints, restarts: restarts);
        }

        /// <summary>
        /// 이 쌍에서 <b>갈 수 있는</b> 가장 짧은 항로가 구역 안을 지나는 거리.
        ///
        /// 직선이 육지에 안 닿으면 직선이 곧 최단이라 최적화를 돌리지 않는다.
        /// 15쌍 중 11쌍이 그렇고, 나머지 넷만 실제로 탐색한다.
        ///
        /// 탐색을 얕게 도는 것은 근거가 있다. 네 쌍 다 "곶 하나를 돌아 나가는" 단순한 항로라
        /// 재시작 100·200·400·1600이 <b>한 자리도 다르지 않았다</b>(2026-08-27 전수 측정).
        /// 균형 검사에 최적화 열다섯 번을 얹으면 검사가 통째로 느려지므로 얕게 돈다.
        /// </summary>
        public static float ShortestInside(
            VoyageRoute route, DangerZone zone, LandMass land, int maxWaypoints, int restarts)
        {
            route.ClearWaypoints();
            if (land == null || land.InsideDistance <= 0f)
            {
                return zone.InsideDistance;
            }

            List<Vector3> best = Shortest(route, land, maxWaypoints, restarts);
            if (best == null)
            {
                // 갈 수 있는 길을 못 찾았다. 직선 값으로 되돌리면 "육지를 뚫고 간 위험"을
                // 쓰는 셈이라, 못 찾았다는 사실이 드러나게 무한대를 낸다.
                route.ClearWaypoints();
                return float.PositiveInfinity;
            }

            route.SetWaypoints(best);
            float inside = zone.InsideDistance;
            route.ClearWaypoints();
            return inside;
        }

        /// <summary>얕은 탐색의 재시작 수. 위 주석의 측정이 근거다.</summary>
        public const int ShallowRestarts = 100;

        /// <summary>씬에 구워 둔 바닥 항로. 없으면 실패로 알린다.</summary>
        public static ContractBaseline Baseline(string tag)
        {
            var baseline = UnityEngine.Object.FindFirstObjectByType<ContractBaseline>();
            if (baseline == null)
            {
                Debug.Log($"[{tag}] 바닥 항로 — 씬에 ContractBaseline이 없다 / 실패 " +
                          "(씬을 다시 구워야 한다)");
            }

            return baseline;
        }

        /// <summary>
        /// 지금 계약의 <b>바닥 항로</b>를 route에 세운다. "직진"이 놓일 자리다.
        ///
        /// 예전에는 이 자리마다 <c>route.ClearWaypoints()</c>를 불러 두 항구를 잇는 직선을 썼다.
        /// 네 곳이 각자 그렇게 하고 있었고, 육지가 들어온 뒤로 그 직선은 15쌍 중 4쌍에서
        /// 아무도 갈 수 없는 길이다. 이제 네 곳이 여기를 지난다.
        ///
        /// 탐색하지 않는다 — 굽는 자리에서 이미 구해 담아 뒀다. 캐시가 낡았는지는
        /// SceneDefaultsCheck가 지문으로 잡는다.
        /// </summary>
        public static ContractBaseline.Entry ApplyFloor(
            VoyageRoute route, ContractBaseline baseline, string tag)
        {
            route.ClearWaypoints();
            route.ClearStartOverride();

            if (baseline == null || route.origin == null || route.destination == null)
            {
                return null;
            }

            ContractBaseline.Entry entry =
                baseline.Find(route.origin.portName, route.destination.portName);

            if (entry == null)
            {
                Debug.Log($"[{tag}] 바닥 항로 — {route.origin.portName}–{route.destination.portName} " +
                          "가 캐시에 없다 / 실패");
                return null;
            }

            if (!entry.IsStraight)
            {
                route.SetWaypoints(entry.WaypointsFrom(route.origin.portName));
            }

            return entry;
        }

        /// <summary>
        /// 이 쌍에서 최저 우회 탐색이 출발점으로 쓸 항로들.
        ///
        /// 둘을 준다 — 바닥 항로와, 무작위로는 잘 안 걸리는 깊은 골짜기 안의 완전 우회 씨앗.
        /// 없으면 null. RouteOptimizer는 씨앗 없이도 똑같이 돈다.
        ///
        /// <b>"바닥 항로는 언제나 합법이라 손해가 없다"고 적어 뒀는데 틀렸다.</b>
        /// 합법인지는 <b>그 탐색의 한계값</b>에 달렸다. 바닥 항로는 구역을 1,971 km 지나므로
        /// 조우 4회 탐색에서는 합법이지만, 완전 우회 탐색(한계 548 km)에서는 <b>언제나 탈락</b>한다.
        /// 균형에서 제일 비싼 탐색이 바로 그 완전 우회이고, 거기서 이 씨앗은 아무 일도 안 한다.
        ///
        /// 그래도 넘기는 이유는 낮은 칸(조우 3회·2회) 탐색에서는 합법이고 실제로 도움이 되기
        /// 때문이다. 어느 탐색에서 몇 개가 합격했는지는 <see cref="RouteOptimizer.LastSeeds"/>가
        /// 값으로 낸다 — 추론하지 말고 그 계수를 볼 것.
        /// </summary>
        public static IReadOnlyList<List<Vector3>> Seeds(
            ContractBaseline baseline, VoyageRoute route, int events = 1)
        {
            if (baseline == null || route.origin == null || route.destination == null)
            {
                return null;
            }

            ContractBaseline.Entry entry =
                baseline.Find(route.origin.portName, route.destination.portName);

            if (entry == null)
            {
                return null;
            }

            var seeds = new List<List<Vector3>>();

            // <b>기하가 낸 모양을 맨 앞에 넣는다.</b> 무작위 재시작이 못 넘던 자리를 넘는다 —
            // Singapore–Colombo 완전 우회에서 씨앗 없이 4,167 km, 이 모양에서 출발하면 3,656 km 다.
            // 이건 자료를 베낀 것이 아니라 기하로 따로 계산한 것이라,
            // "탐색이 알려진 최선을 되찾는가"라는 물음이 그대로 살아 있다.
            SeedShapes.Entry shape =
                SeedShapes.Find(route.origin.portName, route.destination.portName, events);

            if (shape != null && shape.Waypoints.Count > 0)
            {
                seeds.Add(shape.WaypointsFrom(route.origin.portName));
            }

            // 알려진 최선이 있으면 그다음에 넣는다. 이게 오늘 탐색이 그 골짜기를 다시
            // 찾아내는지와 무관하게 균형이 아는 최선 위에 서게 하는 자리다.
            KnownRoutes.Entry known =
                KnownRoutes.Find(route.origin.portName, route.destination.portName, events);

            if (known != null && known.Waypoints.Count > 0)
            {
                seeds.Add(known.WaypointsFrom(route.origin.portName));
            }

            if (entry.waypoints != null && entry.waypoints.Count > 0)
            {
                seeds.Add(entry.WaypointsFrom(route.origin.portName));
            }

            if (entry.fullDetourSeed != null && entry.fullDetourSeed.Count > 0)
            {
                seeds.Add(entry.FullDetourSeedFrom(route.origin.portName));
            }

            return seeds.Count > 0 ? seeds : null;
        }
    }
}
