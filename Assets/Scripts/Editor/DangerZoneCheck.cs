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
            CheckZeroExposure(zone, route, editor, scheduler);
            CheckRepeatSkip(zone, route, scheduler);
            CheckStormWeave(scheduler, route);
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

        /// <summary>
        /// <b>항해 중 같은 조작을 반복해서 해적 조우 수를 줄일 수 있는가.</b> 15쌍 전부에서 본다.
        ///
        /// ── 이 자리에서 난 구멍 셋과 그 공통점 ──────────────────────────
        ///
        ///   눈금 리셋 — 항로를 고치면 TraveledDistance가 0으로 돌아가고, 조우 눈금이 그 거리에서
        ///               나오므로 눈금도 0이 됐다. 경유점을 항로 위에 찍었다 지우기를 15~18번 하면
        ///               정원 4회짜리가 1회가 됐다. (이월 retiredExposure로 막았다.)
        ///   정원      — PlannedEvents가 <b>남은 항로</b>의 위험만 세고 있었다. 재설정하며 가면
        ///               남은 위험이 줄어 정원이 저절로 내려갔다 — 우회하지 않았는데도.
        ///               (이월분을 더해 계약 전체를 세게 했다.)
        ///   폭풍      — 세는 쪽 PlannedStorms()는 "지나면 1번"인데 먹는 쪽 ConsumeOneTrigger()는
        ///               진입할 때마다 무제한이었다. 경계를 스치는 것만으로 해적을 지울 수 있었고,
        ///               15쌍 중 13쌍에서 이득이었다(가장 싼 쌍 +4 km / 폭풍 1 km에 순 +$9,566).
        ///               (세는 쪽을 상한으로 쓰게 했다.)
        ///
        /// 셋을 "상태 리셋"으로 묶으면 틀린다. 폭풍 건에는 리셋이 없다.
        /// <b>진짜 공통점은 "같은 것을 두 곳에서 정하고 한쪽만 고쳐져 있다"이다.</b>
        /// 정원 건도 같은 모양이다 — 세는 쪽이 쓰는 쪽과 다른 것을 보고 있었다.
        ///
        /// 이 프로젝트에서 네 번째다.
        ///   목을 이루는 원        2곳 (Census / Map — 한쪽만 고쳐 지도에 목이 넷으로 보였다)
        ///   "직진 = 계약 직선"    4곳 (CheckEventCap만 고쳐져 이미 서로 어긋나 있다)
        ///   육지 벌점 배수        15곳 (SailableRoute 하나로 모아 막았다)
        ///   폭풍 정원             2곳 (세는 쪽 / 먹는 쪽 — 위)
        ///
        /// 그래서 이 검사는 <b>세는 쪽과 쓰는 쪽의 곱</b>을 본다. 둘 다 따로 보면 멀쩡했고,
        /// 균형 값도 하나도 안 움직였고, 다른 검사는 전부 통과했다.
        ///
        /// 한 쌍만 돌고 "같은 코드 경로다"로 넘기지 않는다. 그건 논증이지 값이 아니고,
        /// 이 프로젝트에서 안 돌린 검사가 깨져 있던 적이 여러 번이다.
        /// </summary>
        private static void CheckRepeatSkip(
            DangerZone zone, VoyageRoute route, PirateEventScheduler scheduler)
        {
            var ship = Object.FindFirstObjectByType<ShipController>();
            var session = Object.FindFirstObjectByType<CombatSession>();
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            var storm = Object.FindFirstObjectByType<StormTrigger>();

            if (ship == null || registry == null)
            {
                Debug.Log("[위험구역] 반복 조작 x 조우 — 배나 항구 목록을 찾지 못했다 / 실패");
                return;
            }

            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;

            var clock = System.Diagnostics.Stopwatch.StartNew();
            int pairs = 0;
            int mismatched = 0;
            float worstJump = 0f;
            string worstPair = "없음";
            int totalRebases = 0;

            for (int a = 0; a < registry.ports.Count; a++)
            {
                for (int b = a + 1; b < registry.ports.Count; b++)
                {
                    route.origin = registry.ports[a];
                    route.destination = registry.ports[b];

                    route.ClearWaypoints();
                    route.ClearStartOverride();
                    ship.ResetToStart();
                    storm?.ResetTrigger();
                    scheduler.ResetTriggers();
                    scheduler.Evaluate();

                    int planned = scheduler.PlannedEvents;
                    float routeKm = route.Distance;

                    // 300번쯤 다시 그리도록 보폭을 잡는다. 20번이면 충분하다고 했지만
                    // 촘촘할수록 눈금이 튀는 자리를 잡을 확률이 높다.
                    float step = Mathf.Max(1f, routeKm / 300f);
                    int rebases = 0;
                    int guard = 0;

                    while (!ship.IsDocked && guard++ < 2000)
                    {
                        ship.Advance(step);
                        session?.AbortToSailing();
                        scheduler.Evaluate();

                        if (ship.DistanceToDestination > step * 2f)
                        {
                            float before = scheduler.EncounterMeter();
                            scheduler.RetireForRebase();
                            ship.RebaseRouteToShip();
                            scheduler.Evaluate();
                            float after = scheduler.EncounterMeter();

                            float jump = Mathf.Abs(after - before);
                            if (jump > worstJump)
                            {
                                worstJump = jump;
                                worstPair = $"{route.origin.portName}–{route.destination.portName}";
                            }

                            rebases++;
                        }
                    }

                    int fired = scheduler.FiredCount + scheduler.ConsumedCount;
                    pairs++;
                    totalRebases += rebases;

                    if (fired != planned)
                    {
                        mismatched++;
                        Debug.Log($"[위험구역]   {route.origin.portName}–{route.destination.portName} — " +
                                  $"정원 {planned}회인데 결판난 조우 {fired}회 " +
                                  $"(재설정 {rebases}번) / 실패");
                    }
                }
            }

            clock.Stop();

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();
            route.ClearStartOverride();
            ship.ResetToStart();
            storm?.ResetTrigger();
            scheduler.ResetTriggers();

            Debug.Log($"[위험구역] 반복 조작 x 조우 — 쌍 {pairs}개 / 재설정 합계 {totalRebases}번 / " +
                      $"{clock.Elapsed.TotalSeconds:F1}초");

            Debug.Log($"[위험구역] 재설정을 반복해도 조우 수가 정원과 같다 — " +
                      $"어긋난 쌍 {mismatched}개 / {pairs}개 " +
                      "(이월이 없으면 눈금이 0으로 돌아가 조우를 통째로 넘길 수 있다) / " +
                      $"{(pairs > 0 && mismatched == 0 ? "통과" : "실패")}");

            Debug.Log($"[위험구역] 기하를 안 바꾸는 재설정에서 눈금이 이어진다 — " +
                      $"최대 {worstJump:F6} ({worstPair}) / " +
                      $"{(worstJump < 0.01f ? "통과" : "실패")}");
        }

        /// <summary>
        /// 폭풍 경계를 여러 번 드나들어도 해적 조우가 정원보다 줄지 않는지.
        ///
        /// StormTrigger는 구역을 벗어나면 다시 장전된다. 예전에는 진입할 때마다
        /// ConsumeOneTrigger()가 해적 자리를 하나씩 먹어, 경계를 드나드는 것만으로
        /// 조우 정원 전부를 지울 수 있었다. 세는 쪽(PlannedStorms)은 "지나면 1번"이었는데
        /// 먹는 쪽만 무제한이라 두 셈이 어긋나 있었다.
        ///
        /// 여기서는 배를 옮기지 않고 트리거만 여러 번 두드린다 — 실제 항해로 경계를 드나드는
        /// 항로를 그리는 것보다 곧고, 보려는 것은 "몇 번 먹느냐"뿐이라 답이 같다.
        /// </summary>
        private static void CheckStormWeave(PirateEventScheduler scheduler, VoyageRoute route)
        {
            var storm = Object.FindFirstObjectByType<StormTrigger>();
            var ship = Object.FindFirstObjectByType<ShipController>();
            if (storm == null || ship == null)
            {
                Debug.Log("[위험구역] 폭풍 드나들기 — 폭풍 트리거나 배를 찾지 못했다 / 실패");
                return;
            }

            route.ClearWaypoints();
            route.ClearStartOverride();
            ship.ResetToStart();
            storm.ResetTrigger();
            scheduler.ResetTriggers();
            scheduler.Evaluate();

            int planned = scheduler.PlannedEvents;
            int budget = scheduler.PlannedStorms();

            // 진입 -> 이탈을 스무 번 흉내 낸다. 이탈은 재장전이므로 다시 진입할 수 있다.
            const int Weaves = 20;
            for (int i = 0; i < Weaves; i++)
            {
                storm.ConsumeTriggerForTest();
                storm.RearmForTest();
            }

            int consumed = scheduler.ConsumedCount;

            Debug.Log($"[위험구역] 폭풍 드나들기 — 정원 {planned}회 / 폭풍 정원 {budget}회 / " +
                      $"{Weaves}번 드나든 뒤 폭풍이 가져간 조우 {consumed}회");

            Debug.Log($"[위험구역] 폭풍 경계를 {Weaves}번 드나들어도 조우 자리를 정원만큼만 가져간다 — " +
                      $"{consumed}회 / 상한 {budget}회 " +
                      "(제한이 없으면 경계를 스치는 것만으로 해적을 전부 지울 수 있다) / " +
                      $"{(consumed <= budget ? "통과" : "실패")}");

            route.ClearWaypoints();
            ship.ResetToStart();
            storm.ResetTrigger();
            scheduler.ResetTriggers();
        }

        /// <summary>
        /// 구역을 하나도 안 지나는 항로에서 조우가 어디에 깔리는지.
        ///
        /// 발동 눈금은 "지나온 위험의 몫"이다. 노출이 0이면 몫을 낼 수 없어 임계값이 전부 0이 되고,
        /// 그러면 <b>출항 즉시</b> 조우가 열린다. 그래서 노출이 0일 때는 항로 거리 몫으로 되돌아간다.
        ///
        /// 이걸 판정으로 두는 이유는 <b>드문 경우가 아니기 때문이다.</b> 15쌍 전부에서 구역을
        /// 통째로 피하는 항로를 경유점 5개로 그릴 수 있고, 가장 싼 곳(Chennai–Colombo)은
        /// +0 km / -$3이다. 사실상 공짜라 플레이어가 늘 그릴 수 있다.
        /// </summary>
        private static void CheckZeroExposure(
            DangerZone zone, VoyageRoute route, RouteEditor editor, PirateEventScheduler scheduler)
        {
            route.ClearWaypoints();

            List<Vector3> clear = RouteOptimizer.Minimise(
                route, SailableRoute.Measure(land, () => zone.InsideDistance), 1f,
                editor.maxWaypoints, restarts: SailableRoute.ShallowRestarts);

            if (clear == null)
            {
                Debug.Log("[위험구역] 노출 0 — 구역을 통째로 피하는 항로를 못 찾아 확인하지 못했다 / 실패");
                return;
            }

            route.SetWaypoints(clear);
            scheduler.ResetTriggers();
            scheduler.Evaluate();

            float inside = zone.InsideDistance;
            int planned = zone.ExpectedEvents;
            float[] triggers = scheduler.triggerProgress;

            // 출항 자리(항로 거리 0)의 눈금. 여기서 이미 임계값을 넘으면 즉시 발동이다.
            float atStart = scheduler.EncounterMeter(0f);
            float half = scheduler.EncounterMeter(route.Distance * 0.5f);

            Debug.Log($"[위험구역] 노출 0 — 항행 {route.Distance:F0} km / 구역 {inside:F2} km / " +
                      $"정원 {planned}회 / 지점 {triggers.Length}개 " +
                      $"[{string.Join(", ", System.Array.ConvertAll(triggers, t => t.ToString("F3")))}] / " +
                      $"눈금 출항 {atStart:F3} · 중간 {half:F3}");

            bool countOk = inside < 1f && planned == zone.baseEvents && triggers.Length == planned;
            Debug.Log($"[위험구역] 노출 0에서도 조우 수가 그대로다 — 정원 {planned}회 / " +
                      $"지점 {triggers.Length}개 (기저 {zone.baseEvents}회는 구역과 무관하게 나온다) / " +
                      $"{(countOk ? "통과" : "실패")}");

            bool firesAtStart = triggers.Length > 0 && atStart >= triggers[0];
            Debug.Log($"[위험구역] 노출 0에서 출항 즉시 발동하지 않는다 — 출항 눈금 {atStart:F3} / " +
                      $"첫 지점 {(triggers.Length > 0 ? triggers[0].ToString("F3") : "없음")} " +
                      "(폴백이 없으면 임계값이 0이 되어 출항과 동시에 열린다) / " +
                      $"{(triggers.Length > 0 && !firesAtStart ? "통과" : "실패")}");

            Debug.Log($"[위험구역] 노출 0에서는 눈금이 항로 거리 몫이다 — " +
                      $"중간 지점에서 {half:F3} (기대 0.500) / " +
                      $"{(Mathf.Abs(half - 0.5f) < 0.01f ? "통과" : "실패")}");

            route.ClearWaypoints();
            scheduler.ResetTriggers();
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

            // 발동 지점이 깔린 눈금과 같은 자로 읽어야 한다. ship.Progress(목적지까지의 직선)로
            // 읽으면 두 자를 섞는 셈이라, 우회 항로에서 "남은 지점이 앞에 있다"가 거짓으로 걸린다.
            float at = scheduler.EncounterMeter();
            string where = $"위험 {at * 100f:F2}%";

            Step(zone, route, scheduler, ship, $"{where} 줄어듦", at, target: 1);
            Step(zone, route, scheduler, ship, $"{where} 늘어남", at, target: 3);

            // 돌려주는 눈금도 마지막 항로 기준이어야 한다. 눈금은 항로마다 분모가 다르다.
            return (scheduler.EncounterMeter(), scheduler.triggerProgress);
        }

        /// <summary>
        /// 도착 근처에서 정원이 늘 때 어떻게 되는지를 못 박는다.
        ///
        /// <b>5-5에서 동작이 바뀌었다.</b> 예전에는 남은 폭에 세 지점이 그대로 다 들어가
        /// 도착 지점에 조우가 몰렸다(그래서 "몰림"이라는 이름이 붙었다). 지금은 <b>하나도 안 깔린다.</b>
        ///
        /// 눈금이 "지나온 위험의 몫"으로 바뀐 탓이다. 항구 1.4 km 앞이면 위험은 이미 다 지나갔고,
        /// 눈금에 섞인 거리 항(w = 0.001)만 남아 눈금이 1에 아주 가깝다. 남은 폭이 1e-5 수준이라
        /// 지점을 앞에 놓을 수 없고, 스케줄러가 "놓을 자리가 없다"고 적으며 버린다.
        ///
        /// 어느 쪽이 더 나은가 — 도착과 동시에 전투 셋이 열리는 것보다는 낫다. 다만 공짜는 아니다.
        /// 이 자리에 오려면 항구 1.4 km 앞에서 항로를 다시 그려 위험 통과를 <b>늘려야</b> 하고,
        /// 그래 놓고 조우를 덜 치르게 된다. 실수로 밟는 자리는 아니지만 이득이 되는 방향이라
        /// 예전보다 눈여겨볼 자리다. 정원 계산과 함께 6-4에서 다시 본다.
        ///
        /// 지금 동작을 기대값으로 못 박아, 누가 바꾸면 여기서 실패가 뜨게 한다.
        /// </summary>
        private static void PinNearDockClustering(VoyageRoute route, float at, float[] points)
        {
            float span = 1f - at;

            // 위험이 다 지나간 자리라 남은 눈금 폭이 사실상 0이다. 지점을 앞에 놓을 수 없어
            // 하나도 안 깔린다. 개수 규칙이 생기거나 눈금이 바뀌면 여기서 걸린다.
            bool countOk = points.Length == 0;

            Debug.Log($"[위험구역] 재배치 도착 근처 — 남은 눈금 폭 {span * 100f:F4}% 에 " +
                      $"지점 {points.Length}개가 깔렸다 (기대 0개) / " +
                      $"{(countOk ? "통과" : "실패")} " +
                      "— 5-5에서 몰림이 사라졌다. 대신 다시 그리면 조우를 덜 치른다 (6-4에서 재검토)");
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

            // 눈금을 <b>항로를 바꾼 뒤에</b> 다시 읽는다.
            //
            // 눈금이 "지나온 위험의 몫"이라 분모가 항로마다 다르다 — 항로를 다시 그리면
            // 배가 그대로 서 있어도 눈금이 달라진다. 바꾸기 전에 읽은 값으로 견주면
            // 두 항로의 자를 섞는 셈이고, 실제로 그 상태에서 "뒤에 남은 지점 1개"가 나왔다.
            // (ship.Progress는 항로와 무관해서 이 자리가 문제되지 않았다.)
            at = scheduler.EncounterMeter();

            // 남은 지점(아직 발동하지 않은 것)이 전부 지금 눈금보다 앞이어야 한다.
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
            Debug.Log($"[위험구역] 재배치 {label} — 남은 지점이 전부 눈금(위험 {at * 100f:F2}%)보다 앞이다 " +
                      $"(뒤/같은 자리 {behind}개) / {(behind == 0 ? "통과" : "실패")}");
            Debug.Log($"[위험구역] 재배치 {label} — 다시 깐 자리에서 조우가 열리지 않는다 " +
                      $"(발동 {firedNow}회) / {(firedNow == 0 ? "통과" : "실패")}");
        }
    }
}