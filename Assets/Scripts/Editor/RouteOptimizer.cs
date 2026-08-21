using System;
using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 어떤 조건을 만족하는 가장 짧은 항로를 찾는다.
    ///
    /// 균형을 재는 값은 언제나 "가능한 최저 비용"이어야 한다.
    /// 내가 설계한 우회 항로의 비용을 재면 플레이어가 더 싼 길을 찾는 순간 균형이 무너진다 —
    /// 실제로 3-6에서 부분 우회를 $6,112로 보고했는데 진짜 최저는 $552였다.
    ///
    /// 플레이어가 할 수 있는 것은 경유점을 최대 다섯 개 찍는 것뿐이다. 그래서 탐색 공간도
    /// 그 좌표들이고, 여기서 찾은 최솟값이 곧 플레이어가 낼 수 있는 최저 비용이다.
    /// 격자 최단경로도 시도했지만 이산화 오차로 실제보다 비싸게 나와 쓰지 않는다.
    /// </summary>
    public static class RouteOptimizer
    {
        /// <summary>
        /// 통과 거리를 limit 아래로 내리는 가장 짧은 항로.
        /// </summary>
        /// <returns>찾지 못하면 null.</returns>
        public static List<Vector3> Minimise(
            VoyageRoute route, Func<float> insideDistance, float limit,
            int maxWaypoints = 5, int restarts = 20, int seed = 12345)
        {
            var random = new System.Random(seed);
            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            Vector3 axis = (end - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);
            float length = Vector3.Distance(start, end);
            // 여유값은 한계값에 비례시키되 한계값 자체를 넘지 않게 묶는다.
            // 고정 0.5를 더하면 "통과 거리 0.5 km 미만" 같은 작은 한계에서
            // 조건이 음수가 되어 어떤 항로도 통과하지 못한다 — 실제로 폭풍 우회가 그렇게 막혔다.
            float epsilon = Mathf.Min(limit * 0.01f, 0.5f);

            List<Vector3> best = null;
            float bestLength = float.PositiveInfinity;

            for (int count = 1; count <= maxWaypoints; count++)
            {
                for (int attempt = 0; attempt < restarts; attempt++)
                {
                    var points = new List<Vector3>();
                    for (int i = 0; i < count; i++)
                    {
                        float fraction = Mathf.Clamp(
                            (i + 1f) / (count + 1f) + (float)(random.NextDouble() - 0.5) * 0.3f,
                            0.05f, 0.95f);
                        float offset = (float)(random.NextDouble() - 0.5) * 2600f;
                        Vector3 p = start + axis * (length * fraction) + side * offset;
                        points.Add(new Vector3(p.x, 0f, p.z));
                    }

                    Refine(route, insideDistance, limit - epsilon, points);

                    route.SetWaypoints(points);
                    if (insideDistance() < limit - epsilon && route.Distance < bestLength)
                    {
                        bestLength = route.Distance;
                        best = new List<Vector3>(points);
                    }
                }
            }

            route.ClearWaypoints();
            return best;
        }

        /// <summary>
        /// 패턴 탐색. 한 점씩 네 방향으로 밀어 보고 나아지면 옮긴다.
        /// 더 못 밀면 보폭을 줄인다. 미분이 없는 목적함수라 경사법을 쓸 수 없다.
        /// </summary>
        private static void Refine(
            VoyageRoute route, Func<float> insideDistance, float limit, List<Vector3> points)
        {
            float step = 320f;

            for (int pass = 0; pass < 80 && step > 0.5f; pass++)
            {
                bool improved = false;

                for (int i = 0; i < points.Count; i++)
                {
                    for (int dim = 0; dim < 2; dim++)
                    {
                        for (int sign = -1; sign <= 1; sign += 2)
                        {
                            Vector3 original = points[i];
                            Vector3 moved = original;
                            if (dim == 0) { moved.x += sign * step; } else { moved.z += sign * step; }

                            route.SetWaypoints(points);
                            float currentPenalty = Mathf.Max(0f, insideDistance() - limit);
                            float currentLength = route.Distance;

                            points[i] = moved;
                            route.SetWaypoints(points);
                            float movedPenalty = Mathf.Max(0f, insideDistance() - limit);
                            float movedLength = route.Distance;

                            // 조건을 지키는 쪽이 먼저고, 같으면 짧은 쪽이다.
                            bool better = movedPenalty < currentPenalty - 1e-4f
                                          || (movedPenalty <= currentPenalty + 1e-4f
                                              && movedLength < currentLength - 1e-4f);

                            if (better)
                            {
                                improved = true;
                            }
                            else
                            {
                                points[i] = original;
                            }
                        }
                    }
                }

                if (!improved)
                {
                    step *= 0.55f;
                }
            }
        }
    }
}
