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

        /// <summary>씬의 육지. 최저 우회를 재는 세 자리가 같은 자를 쓰게 한다.</summary>
        private static LandMass land;

        // 측정값. BoardingCheck 무개입 평균 전투당 약탈 1.2척.
        private const float NoInterventionRaids = 1.2f;

        // 도착 직전. 남은 폭이 0은 아니지만 거의 없는 자리라, 조우 몰림이 여기서 드러난다.
        private const float NearDockProgress = 0.9995f;

        // 설계 단계에서 계산한 목표. 실제 경유점 항로가 이 근처로 나와야 한다.
        private const float PlannedPartialCost = 654f;
        private const float PlannedFullCost = 6938f;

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

            land = SailableRoute.Require("위험구역");
            route.ClearWaypoints();

            CheckLayout(zone, route);
            CheckPortsClear(zone);
            CheckAbsolutePlacement(zone, route);
            CheckCoverage(zone);
            CheckGeometry(zone, route);
            CheckSchedule(zone, route, scheduler);
            CheckRelayout(zone, route, scheduler);

            route.ClearWaypoints();
        }

        /// <summary>
        /// 세 칸 균형. **느리다** — 최저 우회를 깊게 탐색해야 하기 때문이다.
        /// BalanceChecks가 부른다. 빠른 쪽에서는 돌지 않는다.
        /// </summary>
        public static void RunBalance()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var zone = Object.FindFirstObjectByType<DangerZone>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var editor = Object.FindFirstObjectByType<RouteEditor>();

            if (zone == null || route == null || ledger == null || editor == null)
            {
                Debug.LogError("[위험구역] 균형 — 컴포넌트를 찾지 못했다.");
                return;
            }

            land = SailableRoute.Require("위험구역");
            route.ClearWaypoints();
            CheckTiers(zone, route, ledger, editor);
            route.ClearWaypoints();
        }

        /// <summary>
        /// Singapore–Colombo 직선의 통과 거리. 지금까지 잰 균형이 전부 이 값 위에 서 있다.
        /// 왕복 표기로 못 박아 한 비트라도 움직이면 걸리게 한다.
        ///
        /// 5-3에서 1205.73486 → 1196.18225로 내려갔다(-9.55 km, -0.8%). 수마트라 앞바다 원이
        /// Penang을 52 km 삼키고 있어 남서로 200 km 옮기고 반경을 300으로 줄인 대가다.
        /// 항구가 위험 구역 안에 있으면 출항하자마자 습격당하는 상태라 그쪽을 택했다.
        ///
        /// 5-5에서 1196.18225 → 1584.48572로 올라갔다(+388 km, +32%). 「말라카 해협 북부」 하나가
        /// 말레이 반도 내륙에서 해협 안 원 셋(r=170)으로 갈아 끼워졌기 때문이다.
        /// 옛 자리는 항로가 실제로는 못 지나는 육지였고, 새 자리는 반드시 지나야 하는 목이다.
        ///
        /// <b>이 값은 이제 "직진이 겪는 위험"이 아니다.</b> 이 직선은 수마트라를 가로질러
        /// 아무도 갈 수 없다. 갈 수 있는 최단이 겪는 위험은 1,971 km다(Tools/landprobe --tiers).
        /// 그래도 이 앵커를 남기는 이유는 <b>순수 기하라서</b>다 — 최적화가 안 들어가므로
        /// 한 비트만 움직여도 걸리고, 원이나 항구가 움직였는지를 가장 싸게 잡아낸다.
        /// </summary>
        private const string AnchorInsideKm = "1584.48572";

        /// <summary>
        /// 구역이 항구를 삼키지 않는지. 삼키면 출항하자마자 위험 구역 안이다.
        /// 폭풍 원도 함께 본다 — Penang이 위험 구역에 삼켜져 있던 일이 날씨 쪽에서 되풀이되면 안 된다.
        /// </summary>
        private static void CheckPortsClear(DangerZone zone)
        {
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            var storm = Object.FindFirstObjectByType<StormZone>();
            if (registry == null)
            {
                Debug.Log("[위험구역] 항구 여유 — 항구 목록을 찾지 못했다 / 실패");
                return;
            }

            var all = new List<DangerZone.Circle>(zone.circles);
            if (storm != null)
            {
                all.AddRange(storm.circles);
            }

            float worst = float.PositiveInfinity;
            string worstPair = "?";
            int inside = 0;

            foreach (PortMarker port in registry.ports)
            {
                foreach (DangerZone.Circle circle in all)
                {
                    float clearance = Vector3.Distance(port.Position, circle.center) - circle.radius;
                    if (clearance < worst)
                    {
                        worst = clearance;
                        worstPair = $"{port.portName} ↔ {circle.name}";
                    }

                    if (clearance <= 0f)
                    {
                        inside++;
                        Debug.Log($"[위험구역] 항구 여유 — {port.portName}이 {circle.name} 안에 " +
                                  $"{-clearance:F0} km 들어가 있다");
                    }
                }
            }

            Debug.Log($"[위험구역] 항구가 구역 밖에 있다 (위험 {zone.circles.Count}개 + " +
                      $"폭풍 {(storm != null ? storm.circles.Count : 0)}개) — " +
                      $"가장 가까운 쌍 {worstPair} 여유 {worst:F0} km / " +
                      $"구역 안 {inside}건 / {(inside == 0 ? "통과" : "실패")}");
        }

        /// <summary>
        /// 구역이 계약을 따라가지 않는지.
        ///
        /// 예전에는 구역을 항로 비율로 저술했다(PlaceOnRoute). 그래서 기준 계약을 바꿔 씬을
        /// 다시 만들면 구역이 통째로 따라 옮겨갔고, 어느 항로를 골라도 위험이 똑같아졌다.
        /// 절대 좌표로 바꾼 뒤라 이제 안 움직여야 한다 — 회귀로 돌아올 자리라 여기서 붙잡는다.
        /// </summary>
        private static void CheckAbsolutePlacement(DangerZone zone, VoyageRoute route)
        {
            var contract = Object.FindFirstObjectByType<ActiveContract>();
            var registry = Object.FindFirstObjectByType<PortRegistry>();

            if (contract == null || registry == null)
            {
                Debug.Log("[위험구역] 절대 배치 — 계약이나 항구 목록을 찾지 못했다 / 실패");
                return;
            }

            var storm = Object.FindFirstObjectByType<StormZone>();

            // 위험 구역과 폭풍을 함께 본다. 위험 구역만 보면 날씨가 항로를 따라다녀도 안 걸린다.
            var watched = new List<DangerZone.Circle>(zone.circles);
            if (storm != null)
            {
                watched.AddRange(storm.circles);
            }

            var before = new List<Vector3>();
            foreach (DangerZone.Circle circle in watched)
            {
                before.Add(circle.center);
            }

            PortMarker savedOrigin = contract.current.origin;
            PortMarker savedDestination = contract.current.destination;

            // 축에서 완전히 벗어난 계약으로 갈아 끼운다. 구역이 항로를 따라오면 여기서 튄다.
            PortMarker yangon = registry.Find("Yangon");
            PortMarker kolkata = registry.Find("Kolkata");

            contract.current.origin = yangon;
            contract.current.destination = kolkata;
            contract.ApplyToRoute(route);

            float moved = 0f;
            for (int i = 0; i < watched.Count; i++)
            {
                moved = Mathf.Max(moved, Vector3.Distance(before[i], watched[i].center));
            }

            Debug.Log($"[위험구역] 계약을 {yangon.portName}→{kolkata.portName}로 바꿈 — " +
                      $"항로 {route.ContractDistance:F0} km / 통과 {zone.InsideDistance:F0} km");
            Debug.Log($"[위험구역] 구역이 계약을 따라가지 않는다 (위험 {zone.circles.Count}개 + " +
                      $"폭풍 {(storm != null ? storm.circles.Count : 0)}개) — " +
                      $"가장 많이 움직인 원 {moved:F4} km / {(moved < 0.0001f ? "통과" : "실패")}");

            contract.current.origin = savedOrigin;
            contract.current.destination = savedDestination;
            contract.ApplyToRoute(route);
            route.ClearWaypoints();
        }

        /// <summary>
        /// 항구 쌍 15개가 전부 구역에 닿는지, 그리고 기준 축의 값이 그대로인지.
        ///
        /// 닿지 않는 쌍이 있으면 그 계약은 "조우 없는 쉬운 계약"이 된다. 그건 선택지가 아니라
        /// 정답이고, 나머지 칸이 죽는다.
        /// </summary>
        private static void CheckCoverage(DangerZone zone)
        {
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            if (registry == null)
            {
                Debug.Log("[위험구역] 덮개 — 항구 목록을 찾지 못했다 / 실패");
                return;
            }

            int missing = 0;
            int pairs = 0;

            for (int i = 0; i < registry.ports.Count; i++)
            {
                for (int j = i + 1; j < registry.ports.Count; j++)
                {
                    PortMarker a = registry.ports[i];
                    PortMarker b = registry.ports[j];
                    float inside = zone.MeasureInside(new[] { a.Position, b.Position });
                    pairs++;

                    if (inside <= 0f)
                    {
                        missing++;
                    }

                    Debug.Log($"[위험구역] 덮개 {a.portName,-10}–{b.portName,-10} " +
                              $"{registry.DistanceBetween(a, b),7:N0} km / 통과 {inside,7:N0} km / " +
                              $"조우 {zone.EventsFor(inside)}회" +
                              $"{(inside <= 0f ? "  ← 구역 미배치" : string.Empty)}");
                }
            }

            Debug.Log($"[위험구역] 모든 항구 쌍이 구역에 닿는다 — 미배치 {missing}/{pairs}쌍 / " +
                      $"{(missing == 0 ? "통과" : "실패")}");

            float anchor = zone.MeasureInside(new[]
            {
                registry.Find("Singapore").Position, registry.Find("Colombo").Position,
            });

            string exact = anchor.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            Debug.Log($"[위험구역] Singapore–Colombo 통과 거리가 그대로다 — {exact} " +
                      $"(기준 {AnchorInsideKm}) / {(exact == AnchorInsideKm ? "통과" : "실패")}");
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

            // 구역은 겹쳐도 된다. 겹침을 금지하면 원을 키울 수 없고, 원이 작으면
            // 조금만 비켜도 벗어나 우회가 거의 공짜가 된다.
            // 대신 겹친 자리를 두 번 세지 않는지를 확인해야 한다.
            bool overlapping = false;
            for (int a = 0; a < zone.circles.Count; a++)
            {
                for (int b = a + 1; b < zone.circles.Count; b++)
                {
                    float gap = zone.OverlapGap(a, b);
                    if (gap < 0f)
                    {
                        overlapping = true;
                    }

                    Debug.Log($"[위험구역] {a + 1}↔{b + 1} 간격 {gap:F0} km " +
                              $"({(gap < 0f ? "겹침" : "떨어짐")})");
                }
            }

            // 원별 합이 합집합보다 크면 겹친 만큼 두 번 세고 있다는 뜻이다.
            float perCircle = 0f;
            foreach (DangerZone.Circle circle in zone.circles)
            {
                perCircle += zone.MeasureInside(circle, route.Points);
            }

            float union = zone.InsideDistance;

            // 겹치더라도 그 겹친 자리를 항로가 지나지 않으면 합집합과 원별 합이 같다.
            // 그래서 "겹치면 반드시 작아야 한다"고 단언하면 안 된다 — 커지지만 않으면 된다.
            bool unionOk = union <= perCircle + 0.5f;

            Debug.Log($"[위험구역] 통과 거리 — 합집합 {union:F0} km / 원별 합 {perCircle:F0} km / " +
                      $"겹침 {(overlapping ? "있음" : "없음")} / " +
                      $"{(unionOk ? "통과 (두 번 세지 않는다)" : "실패 (겹친 자리를 두 번 셌다)")}");

            // 직진 항로가 실제로 지나는 구역이 몇 개인지. 나머지는 우회로를 막는 벽으로만 쓰인다.
            int crossed = 0;
            foreach (DangerZone.Circle circle in zone.circles)
            {
                if (zone.MeasureInside(circle, route.Points) > 1f)
                {
                    crossed++;
                }
            }

            Debug.Log($"[위험구역] 직진이 지나는 구역 — {crossed}/{zone.circles.Count}개 " +
                      $"(나머지는 우회로를 막는 자리다)");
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
            // 운항비 식은 ContractLedger가 들고 있다. 여기서 다시 곱하면 인건이 거리에 붙는다.
            float contractKm = route.ContractDistance;
            float shipping = contractKm * ledger.shippingPerKm * ledger.ShippingMultiplier;

            // 세 칸의 값은 '가능한 최저 비용'으로 잰다.
            // 내가 그린 우회 항로의 비용을 재면 플레이어가 더 싼 길을 찾는 순간 균형이 무너진다.
            var measured = new List<(string Name, float Km, int Events, float Cost)>();

            route.ClearWaypoints();
            measured.Add(("직진", route.Distance, zone.ExpectedEvents, 0f));
            Debug.Log($"[위험구역] 직진 — 항행 {route.Distance:N0} km / " +
                      $"통과 {zone.InsideDistance:F0} km / 조우 {zone.ExpectedEvents}회");
            Debug.Log($"[위험구역] 직진 문구 — {editor.BuildReadout()}");

            var targets = new (string Name, int Events)[] { ("부분 우회", 2), ("완전 우회", 1) };
            foreach ((string name, int events) in targets)
            {
                float limit = (events - zone.baseEvents + 1) * zone.kilometresPerEvent;
                List<Vector3> best = RouteOptimizer.Minimise(
                    route, SailableRoute.Measure(land, () => zone.InsideDistance), limit,
                    editor.maxWaypoints, restarts: RouteOptimizer.BalanceRestarts);

                if (best == null)
                {
                    Debug.Log($"[위험구역] {name} — 경유점 {editor.maxWaypoints}개로 도달할 수 없다 / 실패");
                    continue;
                }

                route.SetWaypoints(best);
                float km = route.Distance;
                float cost = ledger.DetourCostFor(km - contractKm);
                measured.Add((name, km, zone.ExpectedEvents, cost));

                Debug.Log($"[위험구역] {name} (최저) — 경유점 {best.Count}개 / " +
                          $"항행 {km:N0} km (+{km - contractKm:N0}) / " +
                          $"통과 {zone.InsideDistance:F0} km / 조우 {zone.ExpectedEvents}회 / " +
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
                    float net = shipping - events * raids * ledger.RaidLossPerEvent
                                - ledger.OperatingCostFor(km);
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
            float raid = ledger.RaidLossPerEvent;
            float fullToPartial = (full - partial) / raid;
            float partialToStraight = partial / raid;

            Debug.Log($"[위험구역] 경계 — 이벤트당 약탈 {fullToPartial:F2}회에서 완전→부분, " +
                      $"{partialToStraight:F2}회에서 부분→직진");

            BalanceFindings.Record("부분 우회", $"{measured[1].Km:N0} km / " +
                                               $"{ContractLedger.FormatAmount(-partial)}");
            BalanceFindings.Record("완전 우회", $"{measured[2].Km:N0} km / " +
                                               $"{ContractLedger.FormatAmount(-full)}");
            BalanceFindings.Record("세 칸 경계",
                                   $"완전→부분 {fullToPartial:F3}회 / 부분→직진 {partialToStraight:F3}회");
            Debug.Log($"[위험구역] 의도한 갈림 — 무개입은 완전 우회 {(weakPicksFull ? "○" : "×")} / " +
                      $"완벽 방어는 직진 {(strongPicksStraight ? "○" : "×")} / " +
                      $"{(weakPicksFull && strongPicksStraight ? "통과" : "실패")}");

            BalanceFindings.Record("세 칸 갈림",
                                   $"무개입=완전 우회 {(weakPicksFull ? "○" : "×")} / " +
                                   $"완벽방어=직진 {(strongPicksStraight ? "○" : "×")}");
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

            // 우회 항로도 최저 비용으로 찾는다. 특정 구역을 감싸 도는 방식은
            // 그 구역이 애초에 항로에 걸리지 않으면 아무것도 바꾸지 못한다.
            foreach (int target in new[] { 2, 1 })
            {
                route.ClearWaypoints();
                scheduler.ResetTriggers();
                scheduler.Evaluate();

                float limit = (target - zone.baseEvents + 1) * zone.kilometresPerEvent;
                List<Vector3> best = RouteOptimizer.Minimise(
                    route, SailableRoute.Measure(land, () => zone.InsideDistance), limit);

                if (best == null)
                {
                    Debug.Log($"[위험구역] {target}회 항로를 찾지 못했다 / 실패");
                    continue;
                }

                route.SetWaypoints(best);
                scheduler.ResetTriggers();
                scheduler.Evaluate();

                int laid = scheduler.triggerProgress.Length;
                Debug.Log($"[위험구역] {target}회 항로에서 발동 지점 — {laid}개 (기대 {target}) / " +
                          $"{(laid == target ? "통과" : "실패")}");
            }

            route.ClearWaypoints();
            scheduler.ResetTriggers();
        }

        /// <summary>
        /// 항해 도중에 발동 지점을 다시 깔 때, 남은 지점이 지금 진행도보다 앞에만 놓이는지.
        ///
        /// 예전에는 남은 폭을 그대로 나눠 깔았다. 진행도 1.0에서는 그 폭이 0이라 남은 몫이
        /// 전부 도착 지점에 얹혔고, 정박과 동시에 조우가 열려 계약이 전투 도중에 끝났다.
        /// 즉시 정박 단축키에서 먼저 드러났지만 원인은 거기가 아니다 —
        /// 항해 중 항로를 다시 그려 조우 횟수가 바뀌는 길이 같은 자리로 들어온다.
        ///
        /// 그래서 정박 경로만 보지 않는다. 진행도 네 자리에서 줄어드는 경우와 늘어나는 경우를
        /// 각각 잰다. 정원이 실제로 달라져야 다시 깔리므로, 늘어나는 경우는 먼저 줄여 놓고 잰다.
        /// </summary>
        private static void CheckRelayout(
            DangerZone zone, VoyageRoute route, PirateEventScheduler scheduler)
        {
            var ship = Object.FindFirstObjectByType<ShipController>();
            if (ship == null)
            {
                Debug.Log("[위험구역] 재배치 — 배를 찾지 못했다 / 실패");
                return;
            }

            // 항해 도중 · 도착 직전 · 도착 지점. 마지막 둘이 남은 폭이 0에 닿는 자리다.
            foreach (float progress in new[] { 0.40f, NearDockProgress, 1.00f })
            {
                (float at, float[] points) = Relayout(zone, route, scheduler, ship, progress);

                if (Mathf.Approximately(progress, NearDockProgress))
                {
                    PinNearDockClustering(route, at, points);
                }
            }

            route.ClearWaypoints();
            ship.ResetToStart();
            scheduler.ResetTriggers();
            scheduler.Evaluate();
        }

        /// <summary>
        /// 배를 progress까지 보낸 뒤 조우 정원을 3→1(줄어듦), 1→3(늘어남)으로 바꿔 가며
        /// 다시 깔게 한다. 남은 지점이 전부 지금 진행도보다 앞인지, 그 자리에서 발동하지 않는지.
        /// </summary>
        /// <returns>실제 진행도와, 늘어남 단계에서 깔린 지점들.</returns>
        private static (float At, float[] Points) Relayout(
            DangerZone zone, VoyageRoute route, PirateEventScheduler scheduler,
            ShipController ship, float progress)
        {
            // 출발 상태를 직진 · 정원 3회로 맞춘다.
            route.ClearWaypoints();
            ship.ResetToStart();
            scheduler.ResetTriggers();
            scheduler.Evaluate();

            // 배를 원하는 진행도까지 흘려보낸다. 좌표를 직접 찍으면 진행도 계산이 달라진다.
            float wanted = route.Distance * progress;
            if (wanted > 0f)
            {
                ship.Advance(wanted / Mathf.Max(0.01f, ship.CurrentSpeed));
            }

            float at = ship.Progress;
            string where = $"진행도 {at * 100f:F2}%";

            Step(zone, route, scheduler, ship, $"{where} 줄어듦", at, target: 1);
            Step(zone, route, scheduler, ship, $"{where} 늘어남", at, target: 3);

            return (at, scheduler.triggerProgress);
        }

        /// <summary>
        /// 도착 근처에서 정원이 늘 때 조우가 몰리는 것 — **의도적으로 이대로 둔 상태다.**
        /// 지금 동작을 기대값으로 못 박아, 누가 바꾸면 여기서 실패가 뜨게 한다.
        ///
        /// 그냥 두기로 한 이유: 이 자리는 항구 1.4 km 앞에서 항로를 다시 그려 위험 구역 통과를
        /// **늘려야만** 나온다. 실수로 밟는 자리가 아니고, 밟아도 플레이어가 얻는 게 없다.
        ///
        /// 반면 최소 간격 규칙을 넣으면 진행도 0에서도 "몇 개가 들어가느냐"에 관여해
        /// 위험 구역 정원 계산과 겹친다. 계약이 여러 개가 된 뒤 5-4에서 정원 계산과 함께 볼 일이다.
        /// </summary>
        private static void PinNearDockClustering(VoyageRoute route, float at, float[] points)
        {
            float span = 1f - at;
            bool countOk = points.Length == 3;

            // 간격 규칙이 없으므로 남은 폭이 아무리 좁아도 셋이 균등하게 다 들어간다.
            // 규칙이 생기면 개수가 줄거나 자리가 달라져 여기서 걸린다.
            bool spacingOk = countOk;
            for (int i = 0; countOk && i < points.Length; i++)
            {
                float expected = at + span * (i + 1f) / (points.Length + 1f);
                if (Mathf.Abs(points[i] - expected) > 1e-5f)
                {
                    spacingOk = false;
                }
            }

            float gapKm = countOk
                ? (points[points.Length - 1] - points[0]) / (points.Length - 1) * route.ContractDistance
                : 0f;

            Debug.Log($"[위험구역] 재배치 도착 근처 몰림 — 남은 " +
                      $"{span * route.ContractDistance:F1} km ({span * 100f:F2}%) 에 " +
                      $"{points.Length}회가 균등하게 들어간다 (간격 {gapKm:F1} km) / " +
                      $"{(countOk && spacingOk ? "통과" : "실패")} " +
                      "— 간격 규칙 없음, 5-4에서 정원 계산과 함께 재검토 (의도된 상태)");
        }

        /// <summary>정원을 target으로 바꿔 다시 깔게 하고, 그 결과를 판정한다.</summary>
        private static void Step(
            DangerZone zone, VoyageRoute route, PirateEventScheduler scheduler,
            ShipController ship, string label, float at, int target)
        {
            // 앞 단계에서 조우가 열렸으면 Evaluate가 통째로 건너뛴다. 항해 상태로 되돌린다.
            var session = Object.FindFirstObjectByType<CombatSession>();
            session?.AbortToSailing();

            if (target < 3)
            {
                float limit = (target - zone.baseEvents + 1) * zone.kilometresPerEvent;
                List<Vector3> best = RouteOptimizer.Minimise(
                    route, SailableRoute.Measure(land, () => zone.InsideDistance), limit);
                if (best == null)
                {
                    Debug.Log($"[위험구역] 재배치 {label} — {target}회 항로를 찾지 못했다 / 실패");
                    return;
                }

                route.SetWaypoints(best);
            }
            else
            {
                route.ClearWaypoints();
            }

            int firedBefore = scheduler.FiredCount;
            scheduler.Evaluate();
            int firedNow = scheduler.FiredCount - firedBefore;

            // 남은 지점(아직 발동하지 않은 것)이 전부 지금 진행도보다 앞이어야 한다.
            int behind = 0;
            for (int i = 0; i < scheduler.triggerProgress.Length; i++)
            {
                if (scheduler.triggerProgress[i] <= at && !scheduler.HasFired(i))
                {
                    behind++;
                }
            }

            Debug.Log($"[위험구역] 재배치 {label} — 정원 {zone.ExpectedEvents}회 / " +
                      $"지점 {scheduler.triggerProgress.Length}개 " +
                      $"[{string.Join(", ", System.Array.ConvertAll(scheduler.triggerProgress, t => t.ToString("F4")))}]");
            Debug.Log($"[위험구역] 재배치 {label} — 남은 지점이 전부 진행도보다 앞이다 " +
                      $"(뒤/같은 자리 {behind}개) / {(behind == 0 ? "통과" : "실패")}");
            Debug.Log($"[위험구역] 재배치 {label} — 다시 깐 자리에서 조우가 열리지 않는다 " +
                      $"(발동 {firedNow}회) / {(firedNow == 0 ? "통과" : "실패")}");
        }
    }
}