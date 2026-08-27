using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 균형을 재는 자가 제대로 됐는지 확인한다. 세계가 아니라 **자**를 보는 검사다.
    ///
    /// 탐색이 모자라면 "가능한 최저 비용"이 아니라 "이번에 우연히 찾은 비용"을 재게 된다.
    /// 재시작 40으로 돌던 때 완전 우회를 $1,644로 보고했는데 진짜 최저는 $386이었다 — 4.3배다.
    /// 그 위에서 잡은 균형은 플레이어가 더 싼 길을 찾는 순간 통째로 무너진다.
    ///
    /// 세 가지를 본다.
    ///   수렴 — 재시작을 두 배, 네 배로 올려도 더 안 내려가는가.
    ///   단조 — 원을 하나 더했을 때 최저 우회 비용이 내려가지는 않는가.
    ///          장애물이 늘면 후보 항로 집합은 줄기만 하므로 최솟값이 내려갈 수는 없다.
    ///   격자 — 전혀 다른 방법으로 잰 값보다 나은가.
    ///
    /// 앞의 둘은 최적화를 **자기 기준으로만** 잰다 — 더 깊이 돌린 자기 자신과, 자기가 지켜야 할
    /// 불변식과. 그런데 이번 사고가 정확히 "최적화가 제 답을 최저라고 믿었는데 아니었다"였다.
    /// 그런 사고는 자기 자신에게 물어서는 안 잡힌다. 다른 자가 하나 있어야 한다.
    ///
    /// 그래서 경유점 하나를 지도 전역에 격자로 훑은 값과 견준다. 격자가 놓는 항로는
    /// 최적화의 후보 집합(경유점 1~5개)에 통째로 들어가므로 최적화가 그보다 나쁠 수 없다.
    /// 나쁘게 나오면 세계가 바뀐 게 아니라 탐색이 모자란 것이다.
    ///
    /// 이 격자는 DetourCostSweep이 하던 일이다. 그쪽은 3-6의 보고값($6,112 / $15,431)을
    /// 기준으로 못 박고 있었는데, 그 보고값 자체가 탐색 부족으로 부풀려진 값이었다 —
    /// 지금 실제 우회 비용은 그 100분의 1 수준이라 돌리면 무조건 실패하는 상태였다.
    /// 그 기준은 버리고 방법만 옮겨 왔다. 금액을 못 박는 대신 최적화와 견주므로,
    /// 균형이 바뀌어도 판정이 낡지 않는다.
    ///
    /// ── 알고 남긴 실패 (5-5, 육지 도입) ─────────────────────────────────
    ///
    /// <b>완전 우회의 수렴 판정이 실패한다.</b> 모르는 실패가 아니라 잰 실패다.
    ///   1600회 4,167.0 km / 3200회 4,166.9 km / <b>6400회 4,029.5 km</b> (허용 29.7 km)
    /// 부분 우회는 수렴한다 (2,878.9 / 2,878.7 / 2,878.7).
    ///
    /// 육지가 들어오면서 완전 우회의 지형이 바뀐 탓이다. 전에는 원 사이를 빠져나가는
    /// 얕은 골짜기 하나였는데, 지금은 <b>순다 해협으로 수마트라를 통째로 도는</b> 길이라
    /// 골짜기가 깊고 좁다 — 무작위 출발이 그 근처에 떨어져야 찾는다.
    /// 씨앗을 바꿔도 1600에서는 4,165~4,167로 같은 골짜기에 머문다.
    /// <b>씨앗 안정과 수렴은 다른 것이다</b> — 안정은 "같은 골짜기를 다시 찾았다"일 뿐이다.
    ///
    /// 값에 미치는 영향은 한 방향이다. 완전 우회가 실제보다 <b>비싸게</b> 잡히므로
    /// 세 칸 폭도 부풀려진다 — 1600 기준 0.783회, 6400의 값으로 다시 세면 약 0.69회다.
    /// 둘 다 겨냥 가능 최소(0.280)보다 훨씬 넓어 결론은 안 바뀐다.
    ///
    /// 그래서 BalanceRestarts를 6400으로 올리지 않았다. 올리면 이 검사 하나가
    /// 26분에서 100분을 넘고(육지 때문에 이미 26분이다), 균형 검사 전체가 세 시간이 된다.
    /// 값이 부풀려지는 방향이고 결론이 안 바뀌는 동안은, 비용을 아는 채로 남겨 두는 쪽이 낫다.
    /// 결론이 경계에 가까워지면 그때는 올려야 한다.
    /// </summary>
    public static class RouteOptimizerCheck
    {
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>씬의 육지. 최저 우회를 재는 자리가 같은 자를 쓰게 한다.</summary>
        private static LandMass land;

        /// <summary>수렴을 확인할 재시작 횟수. 기준값과 그 두 배·네 배.</summary>
        private static readonly int[] Steps =
            { RouteOptimizer.BalanceRestarts, RouteOptimizer.BalanceRestarts * 2,
              RouteOptimizer.BalanceRestarts * 4 };

        /// <summary>시험용 원의 반경 (km). 우회로 위에 놓이므로 걸리기만 하면 된다.</summary>
        private const float ProbeRadiusKm = 300f;

        /// <summary>
        /// 격자의 촘촘함. 항로 위 위치 99칸 x 좌우 이탈 221칸 = 21,879 표본.
        /// DetourCostSweep이 쓰던 격자를 그대로 옮긴 것이지 새로 정한 값이 아니다.
        /// </summary>
        private const int GridFractions = 99;
        private const int GridSideSteps = 220;
        private const int GridSideStride = 2;
        private const float GridSideKm = 10f;

        /// <summary>
        /// 허용 오차를 균형에서 역산할 때 쓰는 나눗수.
        ///
        /// 지금 균형이 걸린 가장 얇은 경계는 부분→직진이고, 그 자리는 부분 우회 비용을
        /// 약탈 손실로 나눈 값이다. 그 경계를 0으로 미는 데 필요한 비용 변화가 곧
        /// 부분 우회 비용 전체다 — 허용 오차는 그 1/5 아래여야 한다.
        /// 감으로 1 km(=$3.1) 같은 수를 적으면 그게 균형에 큰지 작은지 알 수 없다.
        /// </summary>
        private const float ToleranceDivisor = 5f;

        private static int failures;

        /// <summary>사다리 한 칸의 결과. 거리와 그때의 경유점을 함께 든다.</summary>
        private readonly struct Rung
        {
            public readonly float Distance;
            public readonly List<Vector3> Waypoints;

            public Rung(float distance, List<Vector3> waypoints)
            {
                Distance = distance;
                Waypoints = waypoints;
            }
        }

        [MenuItem("Tools/Voyage/Run Route Optimizer Check")]
        public static void Run()
        {
            failures = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var zone = Object.FindFirstObjectByType<DangerZone>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var editor = Object.FindFirstObjectByType<RouteEditor>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();

            if (zone == null || route == null || editor == null || ledger == null)
            {
                Debug.LogError($"[탐색검증] 구성 누락 — 구역 {zone != null} / 항로 {route != null} / " +
                               $"편집 {editor != null} / 수지 {ledger != null}");
                return;
            }

            land = SailableRoute.Require("탐색검증");
            if (land == null)
            {
                failures++;
                return;
            }

            route.ClearWaypoints();

            // 완전 우회(1회)와 부분 우회(2회). 균형이 이 두 값 위에 서 있다.
            // 먼저 재 두고 판정은 나중에 한다 — 허용 오차를 이 값들에서 역산하기 때문이다.
            // 같은 것을 두 번 재지 않는 것이기도 하다. 검사 시간의 대부분이 이 탐색이다.
            Rung[] full = Ladder(zone, route, editor, EventLimit(zone, 1));
            Rung[] partial = Ladder(zone, route, editor, EventLimit(zone, 2));

            float tolerance = DeriveTolerance(ledger, route, partial[0].Distance);

            Verdict("완전 우회", full, tolerance);
            Verdict("부분 우회", partial, tolerance);

            CheckMonotonic(zone, route, editor, full[0].Distance, full[Steps.Length - 1].Waypoints, tolerance);

            // 격자는 균형이 실제로 딛고 선 값(재시작 BalanceRestarts)과 견준다.
            // 가장 깊은 칸과 견주면 우리가 쓰지도 않는 값을 검증하는 셈이 된다.
            CheckAgainstGrid(zone, route, full[0].Distance, partial[0].Distance, tolerance);

            route.ClearWaypoints();
            Debug.Log($"[탐색검증] 끝 — 실패 {failures}건");
        }

        private static float EventLimit(DangerZone zone, int events) =>
            (events - zone.baseEvents + 1) * zone.kilometresPerEvent;

        /// <summary>
        /// 기준 재시작 수와 그 두 배·네 배에서의 최저 거리.
        ///
        /// 세 번 돌리지 않는다. 가장 깊은 것 한 번을 돌리면서 중간 지점을 적어 둔다 —
        /// 표본이 포개지므로 그 값은 따로 돌린 결과와 같고, 시간은 1400단위에서 800단위로 준다.
        /// 세 값이 같은 실행에서 나오니 "더 돌려도 안 내려간다"의 근거도 더 곧다.
        /// </summary>
        private static Rung[] Ladder(
            DangerZone zone, VoyageRoute route, RouteEditor editor, float limit)
        {
            int deepest = Steps[Steps.Length - 1];
            var best = new float[Steps.Length];

            List<Vector3> waypoints = RouteOptimizer.Minimise(
                route, SailableRoute.Measure(land, () => zone.InsideDistance), limit,
                editor.maxWaypoints,
                restarts: deepest, checkpoints: Steps, checkpointBest: best);

            var rungs = new Rung[Steps.Length];
            for (int i = 0; i < Steps.Length; i++)
            {
                // 가장 깊은 칸의 경유점만 들고 있으면 된다. 단조성 검사가 그것만 쓴다.
                rungs[i] = new Rung(best[i], i == Steps.Length - 1 ? waypoints : null);
            }

            route.ClearWaypoints();
            return rungs;
        }

        /// <summary>
        /// 허용 오차를 균형에서 역산한다. 감으로 잡지 않는다.
        ///
        /// 가장 얇은 경계는 부분→직진이고 그 자리는 (부분 우회 비용 / 약탈 1회 손실)이다.
        /// 그 경계를 0으로 밀려면 부분 우회 비용만큼의 변화가 필요하므로, 그 1/5을 넘지 않는
        /// 오차라면 경계를 뒤집지 못한다. 그 금액을 연료 단가로 나눠 거리로 되돌린다.
        /// </summary>
        private static float DeriveTolerance(
            ContractLedger ledger, VoyageRoute route, float partialKm)
        {
            float partialCost = ledger.DetourCostFor(partialKm - route.ContractDistance);
            float raidLoss = ledger.RaidLossPerEvent;
            float boundary = raidLoss > 0f ? partialCost / raidLoss : 0f;

            float toleranceMoney = partialCost / ToleranceDivisor;
            float toleranceKm = toleranceMoney / Mathf.Max(0.0001f, ledger.fuelPerKm);

            Debug.Log($"[탐색검증] 허용 오차 역산 — 부분 우회 {partialKm:N1} km / " +
                      $"추가 비용 {ContractLedger.FormatAmount(-partialCost)} / " +
                      $"약탈 1회 {ContractLedger.FormatAmount(-raidLoss)} → " +
                      $"부분→직진 경계 {boundary:F4}회");
            Debug.Log($"[탐색검증] 허용 오차 = {toleranceKm:F1} km " +
                      $"({ContractLedger.FormatAmount(-toleranceMoney)}) — " +
                      $"그 경계를 0으로 미는 비용 {ContractLedger.FormatAmount(-partialCost)}의 " +
                      $"1/{ToleranceDivisor:F0}");

            return toleranceKm;
        }

        /// <summary>재시작을 늘려도 최저 거리가 더 안 내려가는지.</summary>
        private static void Verdict(string name, Rung[] rungs, float tolerance)
        {
            var text = new List<string>();
            for (int i = 0; i < Steps.Length; i++)
            {
                text.Add($"{Steps[i]}회 {rungs[i].Distance:N1} km");
            }

            Debug.Log($"[탐색검증] {name} 수렴 — {string.Join(" / ", text)}");

            // 기준값보다 더 짧은 길을 깊은 탐색이 찾아내면, 기준값은 최저가 아니었던 것이다.
            float drop = rungs[0].Distance - Mathf.Min(rungs[1].Distance, rungs[2].Distance);

            Report($"{name} — 재시작 {Steps[0]}회가 최저다 " +
                   $"(두 배·네 배에서 {drop:F2} km 더 내려감, 허용 {tolerance:F1} km)",
                   drop <= tolerance);
        }

        /// <summary>
        /// 원을 하나 더하면 최저 우회 비용이 내려갈 수 없다.
        ///
        /// 시험용 원은 지금 찾은 최적 우회로 위에 놓는다. 아무 데나 놓으면 그 원이 항로에
        /// 걸리지도 않아 두 값이 같게 나오고, 통과했지만 아무것도 확인하지 않은 게 된다.
        /// </summary>
        private static void CheckMonotonic(
            DangerZone zone, VoyageRoute route, RouteEditor editor,
            float baselineKm, List<Vector3> baselineRoute, float tolerance)
        {
            if (baselineRoute == null || baselineRoute.Count == 0)
            {
                Report("단조성 — 기준 우회로를 찾지 못해 확인할 수 없다", false);
                return;
            }

            // 최적 우회로의 가운데 경유점 자리에 원을 하나 놓는다. 반드시 걸린다.
            Vector3 blockAt = baselineRoute[baselineRoute.Count / 2];
            var probe = new DangerZone.Circle
            {
                name = "탐색검증 임시 원",
                center = new Vector3(blockAt.x, 0f, blockAt.z),
                radius = ProbeRadiusKm,
            };

            zone.circles.Add(probe);
            float with = Measure(zone, route, editor,
                                 EventLimit(zone, 1), RouteOptimizer.BalanceRestarts).Distance;
            zone.circles.Remove(probe);

            Debug.Log($"[탐색검증] 단조성 — 원 없이 {baselineKm:N1} km / " +
                      $"({probe.center.x:F0}, {probe.center.z:F0}) r={ProbeRadiusKm:F0} 추가 후 {with:N1} km");

            Report($"원을 더하면 최저 우회가 짧아지지 않는다 — " +
                   $"차이 {with - baselineKm:+0.0;-0.0} km (허용 {tolerance:F1} km)",
                   with >= baselineKm - tolerance);
        }

        /// <summary>
        /// 경유점 하나를 지도 전역에 격자로 훑어, 최적화가 그보다 나은지 본다.
        ///
        /// 두 목표를 한 번의 훑기로 잰다. 표본마다 통과 거리를 한 번만 재고 두 한계에 견주면
        /// 되므로, 목표마다 따로 훑으면 같은 일을 두 번 하는 것이다.
        /// </summary>
        private static void CheckAgainstGrid(
            DangerZone zone, VoyageRoute route, float fullKm, float partialKm, float tolerance)
        {
            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            Vector3 axis = (end - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);
            float length = Vector3.Distance(start, end);

            float fullLimit = EventLimit(zone, 1);
            float partialLimit = EventLimit(zone, 2);
            float bestFull = float.PositiveInfinity;
            float bestPartial = float.PositiveInfinity;
            int samples = 0;

            // 경유점 하나짜리 항로를 계속 갈아 끼운다. 목록은 재사용해도 된다 —
            // SetWaypoints가 내용을 복사해 가므로 다음 표본에서 덮어써도 안전하다.
            var one = new List<Vector3> { Vector3.zero };

            for (int f = 1; f <= GridFractions; f++)
            {
                Vector3 onAxis = start + axis * (length * (f / (GridFractions + 1f)));

                for (int o = -GridSideSteps; o <= GridSideSteps; o += GridSideStride)
                {
                    Vector3 point = onAxis + side * (o * GridSideKm);
                    one[0] = new Vector3(point.x, 0f, point.z);
                    route.SetWaypoints(one);
                    samples++;

                    // 격자도 육지를 알아야 한다. 모르면 육지를 뚫고 가는 한 점짜리 항로가
                    // "최적화보다 짧은 길"로 잡히고, 최적화가 진 것처럼 보인다.
                    float inside = zone.InsideDistance + land.RoutePenalty;
                    float km = route.Distance;

                    if (km < bestFull && inside < fullLimit - RouteOptimizer.Epsilon(fullLimit))
                    {
                        bestFull = km;
                    }

                    if (km < bestPartial && inside < partialLimit - RouteOptimizer.Epsilon(partialLimit))
                    {
                        bestPartial = km;
                    }
                }
            }

            route.ClearWaypoints();

            Debug.Log($"[탐색검증] 격자 훑기 — 경유점 1개 x {samples:N0} 표본 / " +
                      $"완전 우회 {Km(bestFull)} / 부분 우회 {Km(bestPartial)}");

            CompareToGrid("완전 우회", fullKm, bestFull, tolerance);
            CompareToGrid("부분 우회", partialKm, bestPartial, tolerance);
        }

        /// <summary>최적화 값이 격자 값보다 같거나 나은지.</summary>
        private static void CompareToGrid(string name, float optimised, float grid, float tolerance)
        {
            if (float.IsInfinity(grid))
            {
                // 경유점 하나로는 못 만드는 목표다. 최적화는 다섯 개까지 쓰므로 이 자체는
                // 정상이지만, 이 목표만은 다른 방법으로 견주지 못했다는 뜻이라 그대로 적는다.
                Report($"{name} — 격자(경유점 1개)로는 이 목표를 만들 수 없어 견주지 못했다 " +
                       $"(최적화 {optimised:N1} km) — 다른 방법으로 잰 하한이 없는 자리다", true);
                return;
            }

            Report($"{name} — 최적화가 격자 전수보다 같거나 낫다 " +
                   $"(최적화 {optimised:N1} km / 격자 {grid:N1} km, " +
                   $"차이 {optimised - grid:+0.0;-0.0} km, 허용 {tolerance:F1} km) " +
                   "— 최적화를 자기 기준이 아니라 다른 방법으로 재는 자리다",
                   optimised <= grid + tolerance);
        }

        private static string Km(float value) =>
            float.IsInfinity(value) ? "못 찾음" : $"{value:N1} km";

        private static Rung Measure(
            DangerZone zone, VoyageRoute route, RouteEditor editor, float limit, int restarts)
        {
            List<Vector3> best = RouteOptimizer.Minimise(
                route, SailableRoute.Measure(land, () => zone.InsideDistance), limit,
                editor.maxWaypoints, restarts: restarts);

            if (best == null)
            {
                route.ClearWaypoints();
                return new Rung(float.PositiveInfinity, null);
            }

            route.SetWaypoints(best);
            float distance = route.Distance;
            route.ClearWaypoints();
            return new Rung(distance, best);
        }

        private static void Report(string message, bool passed)
        {
            if (!passed)
            {
                failures++;
            }

            Debug.Log($"[탐색검증] {message} / {(passed ? "통과" : "실패")}");
        }
    }
}
