using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 폴리라인 항로를 확인한다.
    ///
    /// 순서가 중요하다 — 먼저 "경유점이 0개면 예전 직선과 똑같은가"를 통과시키고,
    /// 그다음에 꺾인 경로를 본다. 그래야 회귀와 신규 기능이 섞이지 않는다.
    /// </summary>
    public static class RouteCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "항로검증";
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        [MenuItem("Tools/Voyage/Run Route Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var ship = Object.FindFirstObjectByType<ShipController>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            if (route == null || ship == null || ledger == null)
            {
                Debug.LogError("[항로검증] 컴포넌트를 찾지 못했다.");
                return;
            }

            CheckStraightRegression(route, ship);
            CheckPolyline(route);
            CheckCorners(route);
            CheckDashPhase(route);
            CheckLedgerSplit(route, ledger);
            CheckEditor(route);

            route.ClearWaypoints();
        }

        /// <summary>
        /// 경유점이 0개일 때 예전 직선 구현과 같은 값이 나오는지.
        /// 여기가 통과해야 아래 검증들이 의미를 가진다.
        /// </summary>
        private static void CheckStraightRegression(VoyageRoute route, ShipController ship)
        {
            route.ClearWaypoints();

            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            float straight = Vector3.Distance(start, end);
            Vector3 straightDirection = (end - start).normalized;

            bool distanceOk = Mathf.Abs(route.Distance - straight) < 0.001f;
            bool contractOk = Mathf.Abs(route.ContractDistance - straight) < 0.001f;
            bool directionOk = Vector3.Distance(route.Direction, straightDirection) < 0.0001f;
            bool segmentOk = route.SegmentCount == 1;

            Verdict.Say(Tag,
                $"직선 회귀 — 거리 {route.Distance:F3} (직선 {straight:F3}) / " +
                $"계약 거리 {route.ContractDistance:F3} / 구간 {route.SegmentCount}개",
                distanceOk && contractOk && segmentOk);
            Verdict.Say(Tag, $"직선 회귀 방향 — {route.Direction} (기대 {straightDirection})", directionOk);

            // 예전 PointAtDistance는 start + direction * clamp(d)였다. 그대로인지 대조한다.
            float worst = 0f;
            float worstAt = 0f;
            for (int i = 0; i <= 100; i++)
            {
                float d = straight * i / 100f;
                Vector3 expected = start + straightDirection * Mathf.Clamp(d, 0f, straight);
                float error = Vector3.Distance(route.PointAtDistance(d), expected);
                if (error > worst) { worst = error; worstAt = d; }
            }

            Verdict.Say(Tag, $"직선 회귀 위치 — 101개 지점 최대 오차 {worst:F6} unit ({worstAt:F0} 지점)", worst < 0.001f);

            // 경계도 예전과 같아야 한다.
            bool clampOk = Vector3.Distance(route.PointAtDistance(-100f), start) < 0.001f
                           && Vector3.Distance(route.PointAtDistance(straight + 100f), end) < 0.001f;
            Verdict.Say(Tag, "직선 회귀 경계 — 음수는 출발지, 초과는 도착지", clampOk);
        }

        /// <summary>경유점을 1~3개 넣었을 때 거리 계산이 맞는지.</summary>
        private static void CheckPolyline(VoyageRoute route)
        {
            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            Vector3 mid = (start + end) * 0.5f;

            var cases = new List<(string Label, Vector3[] Waypoints)>
            {
                ("1개 (북쪽 400)", new[] { mid + new Vector3(0f, 0f, 400f) }),
                ("2개 (남쪽 300)", new[]
                {
                    Vector3.Lerp(start, end, 0.33f) + new Vector3(0f, 0f, -300f),
                    Vector3.Lerp(start, end, 0.66f) + new Vector3(0f, 0f, -300f),
                }),
                ("3개 (지그재그)", new[]
                {
                    Vector3.Lerp(start, end, 0.25f) + new Vector3(0f, 0f, 200f),
                    mid + new Vector3(0f, 0f, -200f),
                    Vector3.Lerp(start, end, 0.75f) + new Vector3(0f, 0f, 200f),
                }),
            };

            foreach (var testCase in cases)
            {
                route.SetWaypoints(testCase.Waypoints);

                // 손으로 더한 값과 대조한다. 구현이 같은 방식으로 틀리면 못 잡으므로
                // 여기서는 꼭짓점 목록을 쓰지 않고 원본 좌표로 직접 잰다.
                float expected = 0f;
                Vector3 previous = start;
                foreach (Vector3 waypoint in testCase.Waypoints)
                {
                    Vector3 flat = new Vector3(waypoint.x, route.lineHeight, waypoint.z);
                    expected += Vector3.Distance(previous, flat);
                    previous = flat;
                }
                expected += Vector3.Distance(previous, end);

                bool ok = Mathf.Abs(route.Distance - expected) < 0.01f;
                Verdict.Say(Tag,
                    $"경유점 {testCase.Label} — 항행 {route.Distance:F1} " +
                    $"(직접 계산 {expected:F1}) / 계약 {route.ContractDistance:F1} / " +
                    $"우회 +{route.DetourDistance:F1} / 구간 {route.SegmentCount}개",
                    ok);
            }
        }

        /// <summary>
        /// 꺾이는 지점에서 위치와 방향이 어긋나지 않는지.
        /// 구간 경계는 부동소수점이 갈리는 자리라 여기서 틈이 생기면 배가 순간이동한다.
        /// </summary>
        private static void CheckCorners(VoyageRoute route)
        {
            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            Vector3 mid = (start + end) * 0.5f;

            route.SetWaypoints(new[]
            {
                Vector3.Lerp(start, end, 0.3f) + new Vector3(0f, 0f, 350f),
                Vector3.Lerp(start, end, 0.7f) + new Vector3(0f, 0f, -350f),
            });

            var cumulative = route.CumulativeDistances;
            float worstGap = 0f;
            var detail = new System.Text.StringBuilder();

            for (int i = 1; i < cumulative.Count - 1; i++)
            {
                float at = cumulative[i];
                Vector3 justBefore = route.PointAtDistance(at - 0.01f);
                Vector3 exact = route.PointAtDistance(at);
                Vector3 justAfter = route.PointAtDistance(at + 0.01f);

                float gap = Vector3.Distance(justBefore, justAfter);
                worstGap = Mathf.Max(worstGap, gap);

                // 꼭짓점 자체와도 일치해야 한다.
                float toVertex = Vector3.Distance(exact, route.Points[i]);
                detail.Append($"꼭짓점 {i} 틈 {gap:F4} · 꼭짓점 오차 {toVertex:F4}  ");
            }

            Verdict.Say(Tag, $"꺾임 지점 연속성 — {detail}", worstGap < 0.05f);

            // 방향은 구간마다 바뀌는 게 정상이다. 각 구간 안에서는 일정해야 한다.
            bool steady = true;
            for (int i = 0; i < cumulative.Count - 1; i++)
            {
                float a = cumulative[i] + (cumulative[i + 1] - cumulative[i]) * 0.25f;
                float b = cumulative[i] + (cumulative[i + 1] - cumulative[i]) * 0.75f;
                if (Vector3.Distance(route.DirectionAtDistance(a), route.DirectionAtDistance(b)) > 0.0001f)
                {
                    steady = false;
                }
            }

            Verdict.Say(Tag,
                $"구간 내 방향 일정 — 구간별 방향 {route.DirectionAtDistance(0f)} → " +
                $"{route.DirectionAtDistance(route.Distance * 0.5f)} → " +
                $"{route.DirectionAtDistance(route.Distance)}",
                steady);
        }

        /// <summary>
        /// 점선 위상이 항로 시작점부터의 호 길이로 이어지는지.
        /// 구간마다 위상을 새로 시작하면 꺾이는 곳마다 점선이 튄다.
        /// </summary>
        private static void CheckDashPhase(VoyageRoute route)
        {
            const float dash = 41.92f;
            const float gap = 31.44f;
            float period = dash + gap;

            var vertices = new List<Vector3>();
            var triangles = new List<int>();

            route.ClearWaypoints();
            VoyageMeshFactory.AppendPolylineDashes(
                vertices, triangles, route.Points, route.CumulativeDistances,
                0f, route.Distance, dash, gap, 6.29f);
            int straightDashes = triangles.Count / 6;
            float straightLength = route.Distance;

            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            route.SetWaypoints(new[] { (start + end) * 0.5f + new Vector3(0f, 0f, 400f) });

            vertices.Clear();
            triangles.Clear();
            VoyageMeshFactory.AppendPolylineDashes(
                vertices, triangles, route.Points, route.CumulativeDistances,
                0f, route.Distance, dash, gap, 6.29f);
            int bentQuads = triangles.Count / 6;

            // 직선일 때 대시 개수는 예전 구현과 같아야 한다(길이 / 주기, 올림).
            int expectedStraight = Mathf.CeilToInt(straightLength / period);
            int expectedBent = Mathf.CeilToInt(route.Distance / period);

            Verdict.Say(Tag,
                $"점선 직선 — 대시 {straightDashes}개 (기대 {expectedStraight})",
                straightDashes == expectedStraight);

            // 꺾인 경로에서는 코너를 지나는 대시가 둘로 쪼개져 사각형이 하나 더 생긴다.
            // 그래서 사각형 수는 대시 수 이상이고, 꼭짓점 수만큼만 더 많아야 한다.
            int extra = bentQuads - expectedBent;
            Verdict.Say(Tag,
                $"점선 폴리라인 — 사각형 {bentQuads}개 / 대시 기대 {expectedBent}개 / " +
                $"코너에서 쪼개진 것 {extra}개 (꼭짓점 {route.Points.Count - 2}개 이하여야)",
                extra >= 0 && extra <= route.Points.Count - 2);
        }

        /// <summary>
        /// 경유점 편집 규칙 — 자동 삽입 위치, 상한, 읽기값이 실제 수지와 맞는지.
        /// 마우스 입력은 재생 중에만 오므로 여기서는 편집기의 계산 부분만 직접 부른다.
        /// </summary>
        private static void CheckEditor(VoyageRoute route)
        {
            var editor = Object.FindFirstObjectByType<RouteEditor>();
            if (editor == null)
            {
                Debug.LogError("[항로검증] RouteEditor를 찾지 못했다.");
                return;
            }

            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;

            // ① 빈 항로에서는 어디를 찍어도 유일한 구간 0에 들어간다.
            route.ClearWaypoints();
            bool firstOk = editor.FindNearestSegment(Vector3.Lerp(start, end, 0.8f)) == 0;
            Verdict.Say(Tag, "자동 삽입 — 경유점 0개일 때 구간 0", firstOk);

            // ② 경유점이 하나 있으면 구간이 둘로 갈린다.
            //    출발지 쪽을 찍으면 앞 구간, 도착지 쪽을 찍으면 뒤 구간에 들어가야 한다.
            route.SetWaypoints(new[] { Vector3.Lerp(start, end, 0.5f) + new Vector3(0f, 0f, 400f) });

            int nearStart = editor.FindNearestSegment(Vector3.Lerp(start, end, 0.15f));
            int nearEnd = editor.FindNearestSegment(Vector3.Lerp(start, end, 0.85f));

            Verdict.Say(Tag,
                $"자동 삽입 — 출발지 쪽 찍으면 구간 {nearStart} (기대 0) / " +
                $"도착지 쪽 찍으면 구간 {nearEnd} (기대 1)",
                nearStart == 0 && nearEnd == 1);

            // ③ 실제로 삽입해 보고 순서가 항로를 따라 유지되는지 본다.
            route.ClearWaypoints();
            editor.AddWaypoint(Vector3.Lerp(start, end, 0.8f) + new Vector3(0f, 0f, 300f));
            editor.AddWaypoint(Vector3.Lerp(start, end, 0.2f) + new Vector3(0f, 0f, 300f));
            editor.AddWaypoint(Vector3.Lerp(start, end, 0.5f) + new Vector3(0f, 0f, 300f));

            // 나중에 찍었어도 항로 순서대로 0.2 → 0.5 → 0.8에 놓여야 한다.
            var order = new System.Text.StringBuilder();
            bool ordered = true;
            float previous = -1f;
            foreach (Vector3 waypoint in route.waypoints)
            {
                float t = Vector3.Distance(start, new Vector3(waypoint.x, start.y, waypoint.z))
                          / Vector3.Distance(start, end);
                order.Append($"{t:F2} ");
                if (t < previous) { ordered = false; }
                previous = t;
            }

            Verdict.Say(Tag,
                $"자동 삽입 순서 — 0.8 → 0.2 → 0.5 순으로 찍었을 때 결과 {order}/ " +
                "항로 순서 유지 ",
                ordered);

            // ④ 상한에서 막히는지 / ④-2 지도 밖은 경계에서 멈추는지
            //
            // <b>기준 쌍(Singapore–Colombo)에서는 둘 다 잴 수 없다.</b> 직선이 수마트라·스리랑카를 576.6 km
            // 지나서, 어디에 점을 찍어도 나머지 구간이 육지를 지나 40번 다 거부됐다(㉪ 뒤 실패 2줄의 원인).
            // 그러면 "상한에서 막힌다"가 아니라 "육지라서 막힌다"를 재게 된다. 지도 밖도 같다 —
            // 잘린 자리 (2096, −2096) 다음 구간이 스리랑카를 111.8 km 지났다.
            //
            // 그래서 쌍을 바꿔 잰다. 재려는 것은 상한과 경계지 어느 쌍의 기하가 아니다.
            //   상한   — Singapore–Chennai (직선 2,917 km, 육지 0). 벵골만을 가로질러 옆이 열려 있다.
            //            Chennai–Colombo 는 안 된다 — 동쪽 어느 점이든 Colombo 로 가는 구간이 스리랑카를
            //            224 km 넘게 지나고 서쪽은 인도다. SidePoint 가 ±1,600 km 를 훑어도 합법인 자리가 없었다(2026-09-15).
            //   지도 밖 — Chennai–Colombo (직선 681 km, 육지 0). 경계 (−2056, −2096)이 항로를 합법으로 둔다.
            // 앞 판정들의 AddWaypoint 가 RebaseRouteToShip 으로 출발점을 배 자리에 박아 뒀으므로, 쌍을 바꿀 때
            // 그 덮어쓰기를 걷어내고 배도 새 출발항에 세운다 — 안 그러면 이름만 바뀌고 항로는 그대로다.
            var land = Object.FindFirstObjectByType<LandMass>();
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            var shipForPair = Object.FindFirstObjectByType<ShipController>();
            PortMarker keptOrigin = route.origin;
            PortMarker keptDestination = route.destination;

            bool UsePair(string from, string to)
            {
                PortMarker a = registry != null ? registry.ports.Find(port => port.portName == from) : null;
                PortMarker b = registry != null ? registry.ports.Find(port => port.portName == to) : null;
                if (a == null || b == null)
                {
                    return false;
                }

                route.origin = a;
                route.destination = b;
                route.ClearWaypoints();
                route.ClearStartOverride();
                route.Invalidate();
                shipForPair?.ResetToStart();
                return true;
            }

            // ── 상한 (Singapore–Chennai) ─────────────────────────────────
            bool capPair = UsePair("Singapore", "Chennai");
            float capStraightLand = land != null ? land.MeasureInside(route.Points) : 0f;
            Verdict.Say(Tag,
                $"상한 시험 쌍의 직선이 육지를 안 지난다 — {route.origin.portName}–{route.destination.portName} " +
                $"{route.Distance:F0} km / 육지 {capStraightLand:F1} km",
                capPair && capStraightLand < 0.001f,
                "이 전제가 깨지면 아래 상한 판정은 상한이 아니라 육지를 재게 된다");

            int before = route.waypoints.Count;

            // 자리를 <b>찾을 때까지</b> 훑는다. 한 자리를 넣으면 항로 모양이 바뀌어
            // 다음 자리의 합법 여부가 달라지므로, 넣어 보고 안 늘면 다른 자리를 시도한다.
            // 마흔 번 시도해서 다섯이 안 차면 그건 이 쌍이 좁은 것이고, 아래 판정이 그걸 말한다.
            int tries = 0;
            while (route.waypoints.Count < editor.maxWaypoints + 2 && tries < 40)
            {
                float fraction = 0.15f + 0.08f * (tries % 9);
                float reach = 150f + 90f * (tries / 9);

                int had = route.waypoints.Count;
                editor.AddWaypoint(SeaFixture.SidePoint(route, land, fraction, reach));
                tries++;

                if (route.waypoints.Count == had && route.waypoints.Count >= editor.maxWaypoints)
                {
                    // 상한에 걸려 안 늘어난 것이면 그것으로 충분하다.
                    break;
                }
            }

            Verdict.Say(Tag,
                $"상한 — {before}개에서 {tries}번 찍음 → {route.waypoints.Count}개 " +
                $"(상한 {editor.maxWaypoints}, {route.origin.portName}–{route.destination.portName})",
                route.waypoints.Count == editor.maxWaypoints,
                value: route.waypoints.Count, tolerance: 0.5f);

            // ── 지도 밖 (Chennai–Colombo) ────────────────────────────────
            // 물음이 둘이라 줄도 둘이다 (⑦-ⓐ):
            //   (a) 지도 밖 좌표가 경계로 끌려오는가 — KeepAtSea 를 바로 본다. 육지와 무관한 성질이다.
            //   (b) 지도 밖을 찍어도 경유점이 경계 안에 남는가 — 잘린 자리가 항로를 합법으로 두는 경계 점을
            //       골라 찍는다. 경계를 8 unit 간격으로 전수 훑어 첫 합법 점을 쓴다. 없으면 없다고 말한다.
            bool edgePair = UsePair("Chennai", "Colombo");
            float edgeStraightLand = land != null ? land.MeasureInside(route.Points) : 0f;
            Verdict.Say(Tag,
                $"경계 시험 쌍의 직선이 육지를 안 지난다 — {route.origin.portName}–{route.destination.portName} " +
                $"{route.Distance:F0} km / 육지 {edgeStraightLand:F1} km",
                edgePair && edgeStraightLand < 0.001f,
                "이 전제가 깨지면 아래 경계 판정은 경계가 아니라 육지를 재게 된다");

            float half = editor.MapHalfSize;
            var farOutside = new Vector3(half * 2f, 0f, -half * 2f);
            Vector3 pulled = editor.KeepAtSea(farOutside);
            bool pulledInside = Mathf.Abs(pulled.x) <= half + 0.01f && Mathf.Abs(pulled.z) <= half + 0.01f;
            bool pulledOnEdge = Mathf.Abs(Mathf.Abs(pulled.x) - half) < 1f
                                || Mathf.Abs(Mathf.Abs(pulled.z) - half) < 1f;
            Verdict.Say(Tag,
                $"지도 밖 좌표는 경계로 끌려온다 — ({farOutside.x:F0}, {farOutside.z:F0}) → " +
                $"({pulled.x:F0}, {pulled.z:F0}) / 경계 ±{half:F0}",
                pulledInside && pulledOnEdge,
                "육지에 걸리면 PushToSea 가 0.5 unit 안쪽으로 되미므로 경계에서 1 unit 안이면 경계로 본다");

            Vector3 legalEdge = Vector3.zero;
            bool foundEdge = false;
            int scanned = 0;
            for (float t = -half; t <= half && !foundEdge; t += 8f)
            {
                foreach (Vector3 candidate in new[]
                         {
                             new Vector3(t, 0f, -half), new Vector3(t, 0f, half),
                             new Vector3(-half, 0f, t), new Vector3(half, 0f, t),
                         })
                {
                    scanned++;
                    if (SeaFixture.IsLegal(route, land, candidate))
                    {
                        legalEdge = candidate;
                        foundEdge = true;
                        break;
                    }
                }
            }

            if (foundEdge)
            {
                // 그 경계 점을 지도 밖으로 두 배 밀어낸 자리를 찍는다. 잘리면 그 경계 점으로 돌아와야 한다.
                var outside = new Vector3(
                    Mathf.Abs(legalEdge.x) >= half - 0.01f ? legalEdge.x * 2f : legalEdge.x, 0f,
                    Mathf.Abs(legalEdge.z) >= half - 0.01f ? legalEdge.z * 2f : legalEdge.z);
                editor.AddWaypoint(outside);

                Vector3 placed = route.waypoints.Count > 0 ? route.waypoints[0] : Vector3.zero;
                bool clamped = route.waypoints.Count == 1
                               && Mathf.Abs(placed.x) <= half + 0.01f && Mathf.Abs(placed.z) <= half + 0.01f;
                bool onEdge = Vector3.Distance(placed, legalEdge) < 1f;

                Verdict.Say(Tag,
                    $"지도 밖 경유점 — ({outside.x:F0}, {outside.z:F0}) 찍음 → " +
                    $"({placed.x:F0}, {placed.z:F0}) / 기대 경계 점 ({legalEdge.x:F0}, {legalEdge.z:F0}) / " +
                    $"경계 ±{half:F0} / 경유점 {route.waypoints.Count}개 / 읽기값 \"{editor.BuildReadout()}\"",
                    clamped && onEdge,
                    value: route.waypoints.Count, tolerance: 0.5f);
            }
            else
            {
                Verdict.Say(Tag,
                    $"지도 밖 경유점 — 경계 {scanned}점을 훑어도 항로를 합법으로 두는 경계 점이 없어 찍어 보지 못했다 " +
                    $"({route.origin.portName}–{route.destination.portName})",
                    false);
            }

            // 기준 쌍으로 되돌린다.
            route.origin = keptOrigin;
            route.destination = keptDestination;
            route.ClearWaypoints();
            route.ClearStartOverride();
            route.Invalidate();
            shipForPair?.ResetToStart();

            route.ClearWaypoints();
            editor.AddWaypoint(Vector3.Lerp(start, end, 0.5f) + new Vector3(0f, 0f, 400f));

            // ⑤ 읽기값이 실제 수지와 맞는지
            float expectedExtra = editor.ledger.DetourCostFor(route.DetourDistance);
            bool extraOk = Mathf.Abs(editor.ExtraCost() - expectedExtra) < 0.01f;

            Debug.Log($"[항로검증] 읽기값 — \"{editor.BuildReadout()}\"");
            Verdict.Say(Tag,
                $"추가 비용 — {ContractLedger.FormatAmount(-editor.ExtraCost())} " +
                $"(우회 {route.DetourDistance:F0} km × 연료 {editor.ledger.fuelPerKm:0.##} — " +
                "인건은 계약 고정이라 붙지 않는다)",
                extraOk);

            // 추가 비용이 순수익 감소분과 같아야 한다. 다르면 어느 한쪽이 거짓말을 하는 것이다.
            float netWithDetour = editor.ledger.Net;
            route.ClearWaypoints();
            float netStraight = editor.ledger.Net;
            float drop = netStraight - netWithDetour;

            Verdict.Say(Tag,
                $"읽기값과 실제 대조 — 순수익 감소 {ContractLedger.FormatAmount(-drop)} / " +
                $"화면에 적은 추가 비용 {ContractLedger.FormatAmount(-expectedExtra)}",
                Mathf.Abs(drop - expectedExtra) < 1f);
        }

        /// <summary>우회하면 이송비는 그대로이고 연료비·인건비만 느는지.</summary>
        private static void CheckLedgerSplit(VoyageRoute route, ContractLedger ledger)
        {
            route.ClearWaypoints();
            float baseShipping = ledger.Shipping;
            float baseFuel = ledger.Fuel;
            float baseCrew = ledger.Crew;
            float baseNet = ledger.Net;

            Debug.Log($"[항로검증] 직선 수지 — 계약 {ledger.ContractKm:F0} km · 항행 {ledger.SailedKm:F0} km / " +
                      $"이송 {ContractLedger.FormatAmount(baseShipping)} / " +
                      $"연료 {ContractLedger.FormatAmount(-baseFuel)} / " +
                      $"인건 {ContractLedger.FormatAmount(-baseCrew)} / " +
                      $"순수익 {ContractLedger.FormatAmount(baseNet)}");

            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            route.SetWaypoints(new[] { (start + end) * 0.5f + new Vector3(0f, 0f, 600f) });

            bool shippingFixed = Mathf.Abs(ledger.Shipping - baseShipping) < 0.01f;
            bool fuelGrew = ledger.Fuel > baseFuel + 0.01f;
            // 인건은 계약 고정이라 우회해도 그대로여야 한다. 늘면 우회 대가가 두 번 붙는 것이고,
            // 그러면 크게 돌아가는 순간 운항비만으로 계약이 무의미해진다.
            bool crewFixed = Mathf.Abs(ledger.Crew - baseCrew) < 0.01f;
            bool netDropped = ledger.Net < baseNet - 0.01f;

            Debug.Log($"[항로검증] 우회 수지 — 계약 {ledger.ContractKm:F0} km · 항행 {ledger.SailedKm:F0} km " +
                      $"(우회 +{ledger.DetourKm:F0} km) / " +
                      $"이송 {ContractLedger.FormatAmount(ledger.Shipping)} / " +
                      $"연료 {ContractLedger.FormatAmount(-ledger.Fuel)} / " +
                      $"인건 {ContractLedger.FormatAmount(-ledger.Crew)} / " +
                      $"순수익 {ContractLedger.FormatAmount(ledger.Net)}");

            Verdict.Say(Tag,
                $"우회 규칙 — 이송비 고정 {shippingFixed} / 연료비 증가 {fuelGrew} / " +
                $"인건비 고정 {crewFixed} / 순수익 감소 {netDropped}",
                shippingFixed && fuelGrew && crewFixed && netDropped);

            Debug.Log($"[항로검증] 우회 대가 — 순수익 {ContractLedger.FormatAmount(baseNet)} → " +
                      $"{ContractLedger.FormatAmount(ledger.Net)} " +
                      $"({ContractLedger.FormatAmount(ledger.Net - baseNet)})");
        }
    }
}
