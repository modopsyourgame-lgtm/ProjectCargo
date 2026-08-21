using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 폭풍을 어떻게 상대할지가 실력에 따라 갈리는지 잰다.
    ///
    /// 갈래가 셋이다.
    ///   폭풍 통과 — 그냥 지난다. 손상을 다 맞고, 폭풍 구역 안에서 붙은 싸움은 사거리가 깎인다.
    ///   사전 우회 — 지도에서 미리 피해 간다. 손상은 0이지만 거리와 해적 조우가 는다.
    ///   중도 탈출 — 들어간 뒤 지도를 열어 다시 그린다. 이미 건넌 몫은 되돌아오지 않는다.
    ///
    /// 셋째 갈래는 나중에 생겼다. 폭풍 중 항로 편집을 열면서 손상 총량이 진입 순간에
    /// 확정되지 않게 됐기 때문이다. 균형표에 없으면 우리가 모르는 답이 하나 있는 셈이라 함께 잰다.
    ///
    /// 특히 "진입 직후 탈출"이 언제나 최선이면 폭풍 구역을 지날지 말지를 고르는 일 자체가 사라진다.
    /// 그것만은 반드시 아니어야 한다.
    ///
    /// 우회와 탈출 경로는 RouteOptimizer로 잰다. 내가 그린 항로가 아니라 낼 수 있는 최저 비용이다.
    ///
    /// 어느 싸움이 폭풍 중인지도 가정하지 않고 잰다. 항로를 균등 표본으로 훑어
    /// "위험 구역 노출 중 폭풍 구역과 겹치는 몫"을 구하고, 조우를 그 비율로 나눈다.
    /// 순서는 언제나 정확한 값이 먼저이고 균형은 그 위에서 잡는다.
    /// </summary>
    public static class StormBalanceCheck
    {
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";
        // 6판으로 재던 값이 30판에서 평상시 1.17 → 1.27척으로 움직였다.
        // 그 차이 하나가 실력 80% 구간의 주인을 바꿨다 — 표본이 모자라면 균형표가 한 칸씩 틀린다.
        private const int Trials = 30;

        /// <summary>탈출 경로를 찾을 때 걸어 볼 "폭풍 구역 통과 거리" 한계값 (km).</summary>
        private static readonly float[] EscapeLimits = { 1f, 5f, 20f, 50f, 100f, 200f };

        /// <summary>언제 그리느냐. 폭풍을 이만큼 건넌 뒤에 지도를 연다.</summary>
        private static readonly float[] EscapeMoments = { 0f, 0.25f, 0.5f };

        [MenuItem("Tools/Voyage/Run Storm Balance Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Additive);

            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var zone = Object.FindFirstObjectByType<DangerZone>();
            var stormZone = Object.FindFirstObjectByType<StormZone>();
            var trigger = Object.FindFirstObjectByType<StormTrigger>();
            var stage = Object.FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);

            if (route == null || ledger == null || zone == null || stormZone == null
                || trigger == null || stage == null)
            {
                Debug.LogError("[폭풍균형] 컴포넌트를 찾지 못했다.");
                return;
            }

            float calmRaids = MeasureRaids(stage, stormy: false);
            float stormRaids = MeasureRaids(stage, stormy: true);

            Debug.Log($"[폭풍균형] 전투 약탈 — 평상시 {calmRaids:F2}척 / " +
                      $"폭풍 중 {stormRaids:F2}척 / 차이 {stormRaids - calmRaids:+0.00;-0.00}");

            Compare(route, ledger, zone, stormZone, trigger, calmRaids, stormRaids);
            route.ClearWaypoints();
            route.ClearStartOverride();
        }

        /// <summary>
        /// 전투 한 판의 약탈 척수. 폭풍 날씨를 걸고/풀고 각각 여러 판 돌려 평균을 낸다.
        /// 무개입 기준이다 — 플레이어가 아무것도 하지 않았을 때의 값.
        /// </summary>
        private static float MeasureRaids(SeaStage stage, bool stormy)
        {
            var resolution = Object.FindFirstObjectByType<CombatResolution>(FindObjectsInactive.Include);
            if (resolution == null)
            {
                return 0f;
            }

            int total = 0;

            for (int trial = 0; trial < Trials; trial++)
            {
                stage.EndCombat();
                stage.helm.RestoreHull();
                stage.helm.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                stage.squad.sectorSeed = trial;
                stage.team.randomSeed = trial + 100;

                stage.BeginCombat();
                stage.helm.ResetToCruise();
                stage.SetStormWeather(stormy);
                resolution.ResetResolution();

                int guard = 0;
                while (!resolution.IsFinished && guard++ < 40000)
                {
                    stage.helm.Advance(0.05f);
                    stage.squad.Advance(0.05f);
                    stage.team.Advance(0.05f);
                    stage.boarding.Advance(0.05f);
                    resolution.Advance(0.05f);
                }

                total += resolution.RaidedCount;
                stage.SetStormWeather(false);
            }

            stage.EndCombat();
            return total / (float)Trials;
        }

        /// <summary>폭풍에 들어간 뒤 지도에서 다시 그린 항로 하나.</summary>
        private class Escape
        {
            public float Limit;

            /// <summary>출발 항구부터 도착까지 실제로 지나갈 거리 (km).</summary>
            public float SailedKm;

            /// <summary>그 항로가 폭풍 구역 안을 지나는 거리 (km).</summary>
            public float StormKm;

            public int Events;

            /// <summary>위험 구역 노출 중 폭풍 구역과 겹치는 몫. 어느 싸움이 폭풍 중인지를 가른다.</summary>
            public float StormShare;
        }

        /// <summary>세 갈래를 실력별로 견준다.</summary>
        private static void Compare(
            VoyageRoute route, ContractLedger ledger, DangerZone zone, StormZone stormZone,
            StormTrigger trigger, float calmRaids, float stormRaids)
        {
            float perKm = ledger.fuelPerKm + ledger.crewPerKm;
            float contractKm = route.ContractDistance;
            float shipping = contractKm * ledger.shippingPerKm;
            float raidLoss = ledger.raidLossPerEvent;
            float repair = ledger.repairPerHullDamage;

            // ── 1. 폭풍 통과 — 직진 ────────────────────────────────────────
            route.ClearWaypoints();
            route.ClearStartOverride();

            int throughEvents = zone.ExpectedEvents;
            int throughPirates = throughEvents - 1;
            float insideKm = stormZone.InsideDistance;
            float throughDamage = insideKm * trigger.damagePerInsideKm;
            float stormRepair = throughDamage * repair;
            float throughShare = StormShareOfDanger(new List<Vector3>(route.Points), zone, stormZone);

            Debug.Log($"[폭풍균형] 폭풍 통과 — 구역 {insideKm:F0} km / 손상 {throughDamage:F1} = " +
                      $"{ContractLedger.FormatAmount(-stormRepair)} / " +
                      $"조우 {throughEvents}회 (해적 {throughPirates} · 폭풍 1) / " +
                      $"위험 노출 중 폭풍 몫 {throughShare * 100f:F0}%");

            // 한동안 통과 쪽 해적을 "전부 폭풍 중"으로 계산했다. 근거는 "폭풍 구역이 위험 구역에
            // 잠겨 있어 통과 항로의 해적은 대체로 구역 안에서 붙는다"였는데, 실제로 재 보니
            // 위험 구역 노출 중 폭풍과 겹치는 몫은 26%였다. 근거가 틀린 위에서 맞춘 균형은
            // 애초에 틀린 값을 맞춘 것이라, 지금은 세 갈래 모두 실측 몫으로 가른다.
            float throughStormy = throughPirates * throughShare;
            float throughCalm = throughPirates - throughStormy;

            Debug.Log($"[폭풍균형] 통과 쪽 해적 {throughPirates}판 — " +
                      $"폭풍 중 {throughStormy:0.00} · 평상시 {throughCalm:0.00} (실측 몫 {throughShare * 100f:F0}%)");

            // ── 2. 사전 우회 — 낼 수 있는 최저 비용 ────────────────────────
            List<Vector3> avoid = RouteOptimizer.Minimise(
                route, () => stormZone.InsideDistance, 0.5f, maxWaypoints: 5, restarts: 40);

            if (avoid == null)
            {
                Debug.Log("[폭풍균형] 폭풍 우회 — 경유점 5개로 피할 수 없다 / 실패");
                return;
            }

            route.SetWaypoints(avoid);
            float avoidKm = route.Distance;
            int avoidPirates = zone.ExpectedEvents;
            route.ClearWaypoints();

            Debug.Log($"[폭풍균형] 사전 우회 (최저) — 경유점 {avoid.Count}개 / " +
                      $"+{avoidKm - contractKm:F0} km = " +
                      $"{ContractLedger.FormatAmount(-(avoidKm - contractKm) * perKm)} / " +
                      $"조우 {avoidPirates}회 (전부 해적)");

            // ── 3. 중도 탈출 ───────────────────────────────────────────────
            List<Escape> escapes = BuildEscapes(route, zone, stormZone, trigger, perKm, repair, contractKm);
            if (escapes.Count == 0)
            {
                Debug.Log("[폭풍균형] 중도 탈출 — 진입 지점에서 빠져나갈 항로를 찾지 못했다 / 실패");
                return;
            }

            // ── 실력별 비교 ────────────────────────────────────────────────
            Debug.Log("[폭풍균형] 실력별 순수익 (실력 0 = 무개입, 1 = 완벽 방어)");

            var winners = new List<string>();
            var winnerAt = new Dictionary<string, List<int>>();

            for (int i = 0; i <= 10; i++)
            {
                float skill = i / 10f;

                float through = shipping - contractKm * perKm - stormRepair
                                - (throughStormy * stormRaids + throughCalm * calmRaids)
                                  * (1f - skill) * raidLoss;
                float around = shipping - avoidKm * perKm
                               - avoidPirates * calmRaids * (1f - skill) * raidLoss;

                var moments = new float[EscapeMoments.Length];
                for (int m = 0; m < EscapeMoments.Length; m++)
                {
                    moments[m] = BestEscapeNet(
                        escapes, EscapeMoments[m], skill, shipping, perKm, repair, raidLoss,
                        throughDamage, trigger.damagePerInsideKm, calmRaids, stormRaids);
                }

                // 플레이어가 낼 수 있는 최선의 탈출은 "즉시"다. 나머지 시점은 늦었을 때의 값이다.
                string pick = "폭풍 통과";
                float bestNet = through;
                if (around > bestNet) { bestNet = around; pick = "사전 우회"; }
                if (moments[0] > bestNet) { bestNet = moments[0]; pick = "중도 탈출"; }

                winners.Add(pick);
                if (!winnerAt.TryGetValue(pick, out List<int> list))
                {
                    list = new List<int>();
                    winnerAt[pick] = list;
                }

                list.Add(i * 10);

                Debug.Log($"[폭풍균형]   실력 {skill * 100f:F0}% — " +
                          $"통과 {ContractLedger.FormatAmount(through)} / " +
                          $"우회 {ContractLedger.FormatAmount(around)} / " +
                          $"탈출 즉시 {ContractLedger.FormatAmount(moments[0])} · " +
                          $"25% {ContractLedger.FormatAmount(moments[1])} · " +
                          $"50% {ContractLedger.FormatAmount(moments[2])} → {pick}");
            }

            foreach (KeyValuePair<string, List<int>> pair in winnerAt)
            {
                Debug.Log($"[폭풍균형] 최적 구간 — {pair.Key}: 실력 {string.Join("·", pair.Value)}%");
            }

            // ── 판정 ───────────────────────────────────────────────────────
            bool escapeAlways = !winners.Contains("폭풍 통과") && !winners.Contains("사전 우회");
            Debug.Log($"[폭풍균형] 진입 직후 탈출이 항상 답인가 — {(escapeAlways ? "예" : "아니오")} / " +
                      $"{(escapeAlways ? "실패 (폭풍 구역을 지날지 고르는 일이 사라졌다)" : "통과")}");

            int kinds = winnerAt.Count;
            Debug.Log($"[폭풍균형] 의미 있는 구간을 가진 갈래 — {kinds}가지 " +
                      $"({string.Join(", ", winnerAt.Keys)}) / " +
                      $"{(kinds >= 2 ? "통과" : "실패 (한 갈래가 나머지를 덮는다)")}");

            if (kinds < 3)
            {
                Debug.Log("[폭풍균형] 참고 — 세 갈래가 모두 최적 구간을 갖지는 않는다. " +
                          "덮인 갈래가 무엇인지 위 표에서 확인할 것.");
            }
        }

        /// <summary>그 시점에 그린 탈출 중 가장 나은 순수익.</summary>
        private static float BestEscapeNet(
            List<Escape> escapes, float moment, float skill, float shipping, float perKm,
            float repair, float raidLoss, float throughDamage, float damagePerInsideKm,
            float calmRaids, float stormRaids)
        {
            float best = float.NegativeInfinity;

            foreach (Escape escape in escapes)
            {
                // 이미 건넌 몫은 되돌아오지 않는다. 늦게 그릴수록 덜 줄어든다.
                float damage = Mathf.Max(moment * throughDamage, escape.StormKm * damagePerInsideKm);

                // 폭풍이 조우 하나를 가져갔으므로 나머지가 해적이다.
                float pirates = Mathf.Max(0, escape.Events - 1);
                float stormy = pirates * escape.StormShare;
                float calm = pirates - stormy;

                float net = shipping - escape.SailedKm * perKm - damage * repair
                            - (stormy * stormRaids + calm * calmRaids) * (1f - skill) * raidLoss;

                if (net > best)
                {
                    best = net;
                }
            }

            return best;
        }

        /// <summary>
        /// 폭풍 진입 지점에서 다시 그린 항로들. 한계값을 여러 개 걸어 각각의 최단 경로를 얻는다.
        ///
        /// 배는 폭풍 동안 지도에서 멈춰 있으므로, 다시 그리는 출발점은 언제나 진입 지점이다.
        /// 그래서 "언제 그리느냐"는 경로를 바꾸지 않고 이미 치른 손상만 바꾼다.
        /// </summary>
        private static List<Escape> BuildEscapes(
            VoyageRoute route, DangerZone zone, StormZone stormZone, StormTrigger trigger,
            float perKm, float repair, float contractKm)
        {
            var result = new List<Escape>();

            route.ClearWaypoints();
            route.ClearStartOverride();

            Vector3 origin = route.StartPoint;
            Vector3 entry = StormEntryPoint(route, stormZone);
            float prefixKm = Vector3.Distance(origin, entry);

            route.SetStartOverride(entry);

            foreach (float limit in EscapeLimits)
            {
                List<Vector3> waypoints = RouteOptimizer.Minimise(
                    route, () => stormZone.InsideDistance, limit, maxWaypoints: 5, restarts: 30);

                if (waypoints == null)
                {
                    continue;
                }

                route.SetWaypoints(waypoints);

                var polyline = new List<Vector3> { origin };
                polyline.AddRange(route.Points);

                var escape = new Escape
                {
                    Limit = limit,
                    SailedKm = prefixKm + route.Distance,
                    StormKm = stormZone.MeasureInside(polyline),
                    Events = zone.EventsFor(zone.MeasureInside(polyline)),
                    StormShare = StormShareOfDanger(polyline, zone, stormZone),
                };

                result.Add(escape);

                Debug.Log($"[폭풍균형] 중도 탈출 후보 — 구역 한계 {limit:F0} km / " +
                          $"경유점 {waypoints.Count}개 / 항행 {escape.SailedKm:F0} km " +
                          $"(+{escape.SailedKm - contractKm:F0}) / " +
                          $"구역 {escape.StormKm:F0} km / 조우 {escape.Events}회 / " +
                          $"폭풍 몫 {escape.StormShare * 100f:F0}%");

                route.ClearWaypoints();
            }

            route.ClearStartOverride();

            Debug.Log($"[폭풍균형] 폭풍 진입 지점 — ({entry.x:F0}, {entry.z:F0}) / " +
                      $"출발에서 {prefixKm:F0} km / 탈출 후보 {result.Count}개");

            return result;
        }

        /// <summary>직진 항로가 처음으로 폭풍 구역에 드는 지점.</summary>
        private static Vector3 StormEntryPoint(VoyageRoute route, StormZone stormZone)
        {
            const int steps = 2000;
            float total = route.Distance;

            for (int i = 0; i <= steps; i++)
            {
                Vector3 point = route.PointAtDistance(total * i / steps);
                if (stormZone.Contains(point))
                {
                    return point;
                }
            }

            return route.StartPoint;
        }

        /// <summary>
        /// 위험 구역 안을 지나는 길 중 폭풍 구역과 겹치는 몫.
        ///
        /// 조우는 위험 구역 노출에 비례해 생기므로, 이 비율이 곧 "몇 판이 폭풍 중인가"다.
        /// 겹침이 있어 길이 합산으로는 이중으로 세어진다 — 그래서 균등 표본으로 센다.
        /// </summary>
        private static float StormShareOfDanger(
            IReadOnlyList<Vector3> points, DangerZone zone, StormZone stormZone)
        {
            const int samples = 4000;

            float total = 0f;
            for (int i = 0; i < points.Count - 1; i++)
            {
                total += Vector3.Distance(points[i], points[i + 1]);
            }

            if (total <= 0f)
            {
                return 0f;
            }

            int inDanger = 0;
            int inBoth = 0;

            for (int i = 0; i < samples; i++)
            {
                Vector3 point = PointOn(points, total * (i + 0.5f) / samples);
                if (!InDanger(zone, point))
                {
                    continue;
                }

                inDanger++;
                if (stormZone.Contains(point))
                {
                    inBoth++;
                }
            }

            return inDanger == 0 ? 0f : inBoth / (float)inDanger;
        }

        private static bool InDanger(DangerZone zone, Vector3 point)
        {
            foreach (DangerZone.Circle circle in zone.circles)
            {
                float dx = point.x - circle.center.x;
                float dz = point.z - circle.center.z;
                if (dx * dx + dz * dz <= circle.radius * circle.radius)
                {
                    return true;
                }
            }

            return false;
        }

        private static Vector3 PointOn(IReadOnlyList<Vector3> points, float distance)
        {
            float walked = 0f;

            for (int i = 0; i < points.Count - 1; i++)
            {
                float length = Vector3.Distance(points[i], points[i + 1]);
                if (walked + length >= distance)
                {
                    float t = length <= 1e-6f ? 0f : (distance - walked) / length;
                    return Vector3.Lerp(points[i], points[i + 1], t);
                }

                walked += length;
            }

            return points[points.Count - 1];
        }
    }
}
