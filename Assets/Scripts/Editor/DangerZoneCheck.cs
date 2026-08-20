using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 위험 구역을 확인한다.
    ///
    /// 통과 거리 계산이 맞는지도 보지만, 진짜 목적은 그다음이다 —
    /// 직진 · 부분 우회 · 완전 우회 세 칸이 실제로 나란히 놓이는지, 그리고
    /// 실력에 따라 어느 칸이 답인지가 갈리는지를 본다.
    ///
    /// 비용은 이론 최단(접선-호-접선)이 아니라 **경유점 5개로 실제로 그릴 수 있는 항로**에서 잰다.
    /// 플레이어가 낼 수 없는 값으로 균형을 맞추면 화면 안에서는 다른 게임이 된다.
    /// </summary>
    public static class DangerZoneCheck
    {
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        // 측정값. BoardingCheck 무개입 평균 전투당 약탈 1.2척.
        private const float NoInterventionRaids = 1.2f;

        // 설계 단계에서 계산한 목표. 실제 경유점 항로가 이 근처로 나와야 한다.
        private const float PlannedPartialCost = 4393f;
        private const float PlannedFullCost = 8786f;

        [MenuItem("Tools/Voyage/Run Danger Zone Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var zone = Object.FindFirstObjectByType<DangerZone>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var editor = Object.FindFirstObjectByType<RouteEditor>();
            var scheduler = Object.FindFirstObjectByType<PirateEventScheduler>();

            if (zone == null || route == null || ledger == null || editor == null || scheduler == null)
            {
                Debug.LogError("[위험구역] 컴포넌트를 찾지 못했다.");
                return;
            }

            route.ClearWaypoints();

            CheckLayout(zone, route);
            CheckGeometry(zone, route);
            CheckTiers(zone, route, ledger, editor);
            CheckSchedule(zone, route, scheduler);

            route.ClearWaypoints();
        }

        /// <summary>구역이 서로 겹치지 않는지, 항구를 삼키지 않는지.</summary>
        private static void CheckLayout(DangerZone zone, VoyageRoute route)
        {
            Debug.Log($"[위험구역] 구역 {zone.circles.Count}개 / km당 조우 {zone.kilometresPerEvent:F0} / " +
                      $"기본 {zone.baseEvents}회 / 상한 {zone.maxEvents}회");

            for (int i = 0; i < zone.circles.Count; i++)
            {
                DangerZone.Circle c = zone.circles[i];
                float toStart = Vector3.Distance(route.StartPoint, c.center) - c.radius;
                float toEnd = Vector3.Distance(route.EndPoint, c.center) - c.radius;
                Debug.Log($"[위험구역] {i + 1}. {c.name} — 중심 ({c.center.x:F0}, {c.center.z:F0}) / " +
                          $"반경 {c.radius:F0} km / 항구까지 여유 {toStart:F0} · {toEnd:F0} km");
            }

            // 겹치면 통과 거리가 두 번 세어져 조우 횟수가 부풀려진다.
            bool separated = true;
            for (int a = 0; a < zone.circles.Count; a++)
            {
                for (int b = a + 1; b < zone.circles.Count; b++)
                {
                    float gap = zone.OverlapGap(a, b);
                    if (gap < 0f)
                    {
                        separated = false;
                    }

                    Debug.Log($"[위험구역] {a + 1}↔{b + 1} 간격 {gap:F0} km");
                }
            }

            Debug.Log($"[위험구역] 구역끼리 겹치지 않음 — {(separated ? "통과" : "실패")}");
        }

        /// <summary>통과 거리 계산이 맞는지. 해석해를 표본 계산과 대조한다.</summary>
        private static void CheckGeometry(DangerZone zone, VoyageRoute route)
        {
            route.ClearWaypoints();

            float total = 0f;
            for (int i = 0; i < zone.circles.Count; i++)
            {
                float chord = zone.MeasureInside(zone.circles[i], route.Points);
                total += chord;
                Debug.Log($"[위험구역] {i + 1}. 직진 통과 현 {chord:F1} km");
            }

            double sampled = SampleInside(zone, route.Points, 100000);
            bool matches = System.Math.Abs(sampled - total) < 0.5;
            Debug.Log($"[위험구역] 직진 통과 거리 합 {total:F1} km / 표본 대조 {sampled:F1} km / " +
                      $"{(matches ? "통과" : "실패")}");

            int events = zone.ExpectedEvents;
            Debug.Log($"[위험구역] 직진 조우 — {events}회 (기대 3) / {(events == 3 ? "통과" : "실패")}");
        }

        /// <summary>
        /// 선분을 잘게 잘라 안쪽 길이를 센다. 해석해가 맞는지 보기 위한 독립 계산이다.
        /// float으로 수만 번 더하면 누적 오차가 km 단위로 커지므로 double로 센다.
        /// </summary>
        private static double SampleInside(DangerZone zone, IReadOnlyList<Vector3> points, int steps)
        {
            double total = 0.0;
            foreach (DangerZone.Circle circle in zone.circles)
            {
                double radiusSquared = (double)circle.radius * circle.radius;
                for (int s = 0; s < points.Count - 1; s++)
                {
                    double ax = points[s].x, az = points[s].z;
                    double bx = points[s + 1].x, bz = points[s + 1].z;
                    double length = System.Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                    double step = length / steps;

                    for (int i = 0; i < steps; i++)
                    {
                        double t = (i + 0.5) / steps;
                        double dx = ax + (bx - ax) * t - circle.center.x;
                        double dz = az + (bz - az) * t - circle.center.z;
                        if (dx * dx + dz * dz <= radiusSquared)
                        {
                            total += step;
                        }
                    }
                }
            }

            return total;
        }

        /// <summary>
        /// 구역 몇 개를 비켜 가는 항로를 경유점으로 실제로 그린다.
        ///
        /// 구역 하나당 경유점 2개를 원 바깥에 걸치게 놓고, 벌어진 각과 밀어낸 정도를
        /// 훑어 가며 "그 구역 통과 거리가 0이 되는 가장 짧은 항로"를 고른다.
        /// 이론 최단인 접선-호-접선은 경유점 5개로는 그릴 수 없다 — 낼 수 없는 값으로 재면 안 된다.
        /// </summary>
        private static bool BuildAvoidingRoute(DangerZone zone, VoyageRoute route, int[] avoid)
        {
            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            Vector3 axis = (end - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);

            float bestLength = float.PositiveInfinity;
            List<Vector3> best = null;

            for (float spread = 20f; spread <= 75f; spread += 2.5f)
            {
                for (float inflate = 1.0f; inflate <= 2.2f; inflate += 0.02f)
                {
                    var points = new List<Vector3>();

                    foreach (int index in avoid)
                    {
                        DangerZone.Circle circle = zone.circles[index];

                        // 중심이 항로에서 어느 쪽으로 어긋나 있는지. 반대쪽으로 도는 게 항상 싸다.
                        float offset = Vector3.Dot(circle.center - start, side);
                        Vector3 outward = offset >= 0f ? -side : side;

                        float radius = circle.radius * inflate;
                        for (int s = -1; s <= 1; s += 2)
                        {
                            float angle = spread * s * Mathf.Deg2Rad;
                            Vector3 p = circle.center
                                        + outward * (radius * Mathf.Cos(angle))
                                        + axis * (radius * Mathf.Sin(angle));
                            points.Add(new Vector3(p.x, 0f, p.z));
                        }
                    }

                    route.SetWaypoints(points);

                    bool cleared = true;
                    foreach (int index in avoid)
                    {
                        if (zone.MeasureInside(zone.circles[index], route.Points) > 0.01f)
                        {
                            cleared = false;
                            break;
                        }
                    }

                    if (cleared && route.Distance < bestLength)
                    {
                        bestLength = route.Distance;
                        best = new List<Vector3>(points);
                    }
                }
            }

            if (best == null)
            {
                route.ClearWaypoints();
                return false;
            }

            route.SetWaypoints(best);
            return true;
        }

        /// <summary>세 칸이 나란히 놓이는지, 그리고 실력에 따라 답이 갈리는지.</summary>
        private static void CheckTiers(
            DangerZone zone, VoyageRoute route, ContractLedger ledger, RouteEditor editor)
        {
            float perKm = ledger.fuelPerKm + ledger.crewPerKm;
            float contractKm = route.ContractDistance;
            float shipping = contractKm * ledger.shippingPerKm;

            // 바깥 두 구역(항구 앞)이 비켜 가기 비싸다. 부분 우회는 그중 하나만 피한다.
            var tiers = new (string Name, int[] Avoid)[]
            {
                ("직진", new int[0]),
                ("부분 우회", new[] { 0 }),
                ("완전 우회", new[] { 0, 2 }),
            };

            var measured = new List<(string Name, float Km, int Events, float Cost)>();

            foreach ((string name, int[] avoid) in tiers)
            {
                route.ClearWaypoints();
                if (avoid.Length > 0 && !BuildAvoidingRoute(zone, route, avoid))
                {
                    Debug.Log($"[위험구역] {name} — 경유점 {editor.maxWaypoints}개로 그릴 수 없다 / 실패");
                    continue;
                }

                float km = route.Distance;
                float cost = (km - contractKm) * perKm;
                int events = zone.ExpectedEvents;
                measured.Add((name, km, events, cost));

                Debug.Log($"[위험구역] {name} — 경유점 {route.waypoints.Count}개 / " +
                          $"항행 {km:N0} km (+{km - contractKm:N0}) / " +
                          $"통과 {zone.InsideDistance:F0} km / 조우 {events}회 / " +
                          $"추가 비용 {ContractLedger.FormatAmount(-cost)}");
                Debug.Log($"[위험구역] {name} 문구 — {editor.BuildReadout()}");
            }

            route.ClearWaypoints();

            bool countsOk = measured.Count == 3
                            && measured[0].Events == 3
                            && measured[1].Events == 2
                            && measured[2].Events == 1;
            Debug.Log($"[위험구역] 세 칸 조우 3·2·1회 — " +
                      $"{string.Join("·", measured.ConvertAll(m => m.Events.ToString()))} / " +
                      $"{(countsOk ? "통과" : "실패")}");

            if (!countsOk)
            {
                return;
            }

            float partial = measured[1].Cost;
            float full = measured[2].Cost;

            Debug.Log($"[위험구역] 설계값 대조 — 부분 {ContractLedger.FormatAmount(-partial)} " +
                      $"(계산 -${PlannedPartialCost:N0}) / 완전 {ContractLedger.FormatAmount(-full)} " +
                      $"(계산 -${PlannedFullCost:N0})");
            Debug.Log($"[위험구역] 부분/완전 비율 {partial / full:F2} (목표 0.50)");

            // 실력별로 어느 칸이 답인지.
            bool weakPicksFull = false;
            bool strongPicksStraight = false;

            foreach (float raids in new[] { NoInterventionRaids, 0.8f, 0.5f, 0.3f, 0.15f, 0f })
            {
                string bestName = null;
                float bestNet = float.NegativeInfinity;
                var line = new List<string>();

                foreach ((string name, float km, int events, float cost) in measured)
                {
                    float net = shipping - events * raids * ledger.raidLossPerEvent - km * perKm;
                    line.Add($"{name} {ContractLedger.FormatAmount(net)}");
                    if (net > bestNet)
                    {
                        bestNet = net;
                        bestName = name;
                    }
                }

                Debug.Log($"[위험구역] 이벤트당 약탈 {raids:0.00}회 — {string.Join(" / ", line)} " +
                          $"→ {bestName}");

                if (Mathf.Approximately(raids, NoInterventionRaids)) weakPicksFull = bestName == "완전 우회";
                if (Mathf.Approximately(raids, 0f)) strongPicksStraight = bestName == "직진";
            }

            // 칸과 칸 사이의 경계. 실력이 이 값을 지날 때마다 답이 한 칸씩 옮겨간다.
            float raid = ledger.raidLossPerEvent;
            float fullToPartial = (full - partial) / raid;
            float partialToStraight = partial / raid;

            Debug.Log($"[위험구역] 경계 — 이벤트당 약탈 {fullToPartial:F2}회에서 완전→부분, " +
                      $"{partialToStraight:F2}회에서 부분→직진");
            Debug.Log($"[위험구역] 의도한 갈림 — 무개입은 완전 우회 {(weakPicksFull ? "○" : "×")} / " +
                      $"완벽 방어는 직진 {(strongPicksStraight ? "○" : "×")} / " +
                      $"{(weakPicksFull && strongPicksStraight ? "통과" : "실패")}");
        }

        /// <summary>발동 지점이 예전과 같은 자리에 깔리는지. 3회일 때 25/50/75%여야 한다.</summary>
        private static void CheckSchedule(
            DangerZone zone, VoyageRoute route, PirateEventScheduler scheduler)
        {
            route.ClearWaypoints();
            scheduler.ResetTriggers();
            scheduler.Evaluate();

            float[] triggers = scheduler.triggerProgress;
            bool ok = triggers.Length == 3
                      && Mathf.Abs(triggers[0] - 0.25f) < 0.001f
                      && Mathf.Abs(triggers[1] - 0.50f) < 0.001f
                      && Mathf.Abs(triggers[2] - 0.75f) < 0.001f;

            Debug.Log($"[위험구역] 발동 지점 — " +
                      $"[{string.Join(", ", System.Array.ConvertAll(triggers, t => t.ToString("F3")))}] " +
                      $"(기대 0.250, 0.500, 0.750) / {(ok ? "통과" : "실패")}");

            if (BuildAvoidingRoute(zone, route, new[] { 0 }))
            {
                scheduler.Evaluate();
                Debug.Log($"[위험구역] 부분 우회 후 발동 지점 — {scheduler.triggerProgress.Length}개 (기대 2) / " +
                          $"{(scheduler.triggerProgress.Length == 2 ? "통과" : "실패")}");
            }

            if (BuildAvoidingRoute(zone, route, new[] { 0, 2 }))
            {
                scheduler.Evaluate();
                Debug.Log($"[위험구역] 완전 우회 후 발동 지점 — {scheduler.triggerProgress.Length}개 (기대 1) / " +
                          $"{(scheduler.triggerProgress.Length == 1 ? "통과" : "실패")}");
            }

            route.ClearWaypoints();
            scheduler.ResetTriggers();
        }
    }
}
