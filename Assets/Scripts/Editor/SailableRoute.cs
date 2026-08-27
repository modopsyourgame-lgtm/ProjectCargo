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
    }
}
