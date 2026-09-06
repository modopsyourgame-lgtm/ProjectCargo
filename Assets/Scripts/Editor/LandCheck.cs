using System.Collections.Generic;
using System.Linq;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 육지가 성립하는지 본다.
    ///
    /// 육지는 값을 바꾸는 게 아니라 <b>갈 수 있는 곳을 바꾼다.</b> 그래서 틀렸을 때의 모습이
    /// 다른 것들과 다르다 — 숫자가 이상해지는 게 아니라, 조용히 아무 데도 못 가게 되거나
    /// 조용히 아무 데나 갈 수 있게 된다. 둘 다 화면에서는 통과와 구별되지 않는다.
    ///
    /// 그래서 네 가지를 판정으로 남긴다.
    ///   감김    — 시계로 감기면 안팎이 뒤집혀 <b>바다가 전부 육지가 된다.</b>
    ///   항구    — 항구가 육지 안에 들어가면 그 항구는 못 쓴다.
    ///   이어짐  — 말레이 반도가 아시아 본토에 안 붙으면 크라 지협 북쪽으로 빠져나간다.
    ///             반대로 수마트라가 붙어 버리면 해협이 닫혀 서쪽으로 나갈 길이 없어진다.
    ///             둘 다 값은 그럴듯하게 나온다.
    ///   벌점    — 최저 우회 탐색이 낸 항로가 실제로 육지를 안 지나는지. 배수가 모자라면
    ///             육지를 조금 걸친 항로가 조용히 통과하고, 그 값으로 균형이 잡힌다.
    ///
    /// 바운딩 원 선거르기가 값을 안 바꾸는지도 함께 본다. 그건 시간만 줄이는 장치라
    /// 값이 달라지면 장치가 틀린 것이다.
    /// </summary>
    public static class LandCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "육지";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>항구 링 반지름 (unit). 링이 육지에 물리는지 보는 기준이다.</summary>
        private const float PortRingRadius = 52.4f;

        /// <summary>
        /// 벌점 확인에 쓸 재시작 수. 여기서 보려는 것은 "최저값이 얼마인가"가 아니라
        /// "찾아낸 항로가 육지를 지나는가"라서, 최저에 못 미쳐도 답이 같다.
        /// 100으로 돌았더니 이 검사 하나가 168초를 먹었다 — 빠른 쪽에 그만한 값은 없다.
        /// </summary>
        private const int PenaltyProbeRestarts = 30;

        private static int failures;

        [MenuItem("Tools/Voyage/Run Land Check")]
        public static void Run()
        {
            failures = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var land = Object.FindFirstObjectByType<LandMass>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var zone = Object.FindFirstObjectByType<DangerZone>();
            var storm = Object.FindFirstObjectByType<StormZone>();
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            var editor = Object.FindFirstObjectByType<RouteEditor>();

            if (land == null || route == null || zone == null
                || storm == null || registry == null || editor == null)
            {
                Debug.LogError($"[육지] 구성 누락 — 육지 {land != null} / 항로 {route != null} / " +
                               $"구역 {zone != null} / 폭풍 {storm != null} / " +
                               $"항구 {registry != null} / 편집 {editor != null}");
                return;
            }

            land.Rebuild();

            CheckShape(land);
            CheckPortsAtSea(land, registry);
            CheckConnected(land);
            CheckPrefilter(land, route, registry);
            CheckPenalty(land, route, zone, storm, registry, editor);
            CheckCircleOverlap(land, zone, storm);

            CheckNothingReachesLand();

            Debug.Log($"[육지] 끝 — 실패 {failures}건");
        }

        /// <summary>볼록하고 반시계로 감겨 있는지.</summary>
        private static void CheckShape(LandMass land)
        {
            var broken = new List<string>();
            foreach (LandMass.Polygon polygon in land.polygons)
            {
                string bad = LandMass.Verify(polygon);
                if (bad != null)
                {
                    broken.Add(bad);
                }
            }

            int vertices = 0;
            foreach (LandMass.Polygon polygon in land.polygons)
            {
                vertices += polygon.vertices.Count;
            }

            Debug.Log($"[육지] 폴리곤 {land.polygons.Count}개 / 꼭짓점 {vertices}개");
            foreach (string bad in broken)
            {
                Debug.Log($"[육지]   {bad}");
            }

            Report($"폴리곤이 전부 볼록·반시계다 — 어긋난 것 {broken.Count}개 " +
                   "(시계로 감기면 안팎이 뒤집혀 바다가 전부 육지가 된다)",
                   land.polygons.Count > 0 && broken.Count == 0);
        }

        /// <summary>항구가 바다에 있는지. 링이 해안에 물리는 것은 값이 아니라 눈으로 볼 일이라 값만 적는다.</summary>
        private static void CheckPortsAtSea(LandMass land, PortRegistry registry)
        {
            int inland = 0;
            int ringTouching = 0;

            foreach (PortMarker port in registry.ports)
            {
                float depth = land.DepthAt(port.Position);
                if (depth >= 0f)
                {
                    inland++;
                }
                else if (-depth < PortRingRadius)
                {
                    ringTouching++;
                }

                Debug.Log($"[육지]   {port.portName} — 해안까지 {-depth:F0} km" +
                          (depth >= 0f ? "   <- 육지 안이다"
                                       : -depth < PortRingRadius ? "   (링이 해안에 물린다)" : string.Empty));
            }

            Report($"항구가 전부 바다에 있다 — 육지 안 {inland}개 / " +
                   $"링이 해안에 물리는 것 {ringTouching}개 (링은 눈으로 볼 일이라 세기만 한다)",
                   inland == 0);
        }

        /// <summary>
        /// 붙어야 할 것이 붙어 있고, 떨어져야 할 것이 떨어져 있는지.
        ///
        /// 이 배치의 뜻은 두 가지고, 둘 다 이어짐으로 표현된다.
        ///   <b>말레이 반도가 아시아 본토에 붙어 있어야 한다</b> — 크라 지협에서 끊기면
        ///     항로가 반도 북쪽을 돌아 빠져나가고, 그러면 목이 목이 아니게 된다.
        ///     값은 그럴듯하게 나오므로 화면에서는 안 보인다.
        ///   <b>수마트라는 떨어져 있어야 한다</b> — 붙는 순간 해협이 닫힌다. 그러면
        ///     Singapore에서 서쪽으로 나가는 길이 아예 없어지고, 모든 우회가 "못 찾음"이 된다.
        ///
        /// "전부 한 덩어리"로 보면 안 된다. 수마트라가 섬인 것이 이 지도의 요점이다.
        /// </summary>
        private static void CheckConnected(LandMass land)
        {
            // 겹침으로 무리를 짓는다. 이름이 아니라 기하로 정한다.
            var group = new int[land.polygons.Count];
            for (int i = 0; i < group.Length; i++)
            {
                group[i] = i;
            }

            for (int i = 0; i < land.polygons.Count; i++)
            {
                for (int j = i + 1; j < land.polygons.Count; j++)
                {
                    if (!SharesGround(land.polygons[i], land.polygons[j]))
                    {
                        continue;
                    }

                    Debug.Log($"[육지]   {land.polygons[i].name} 와 {land.polygons[j].name} 가 겹친다");

                    int from = group[j];
                    int to = group[i];
                    for (int k = 0; k < group.Length; k++)
                    {
                        if (group[k] == from)
                        {
                            group[k] = to;
                        }
                    }
                }
            }

            int peninsula = IndexOf(land, "말레이 반도");
            int mainland = IndexOf(land, "아시아 본토");
            int sumatra = IndexOf(land, "수마트라");

            if (peninsula < 0 || mainland < 0 || sumatra < 0)
            {
                Report("이어짐을 볼 육지를 이름으로 찾지 못했다 — " +
                       $"말레이 반도 {peninsula >= 0} / 아시아 본토 {mainland >= 0} / 수마트라 {sumatra >= 0}",
                       false);
                return;
            }

            var groups = new HashSet<int>(group);
            Debug.Log($"[육지] 육지 무리 {groups.Count}개 — " + string.Join(", ",
                land.polygons.Select((p, i) => $"{p.name}:{group[i]}")));

            Report("말레이 반도가 아시아 본토에 붙어 있다 " +
                   "(끊기면 항로가 크라 지협 북쪽을 돌아 목을 비켜 간다)",
                   group[peninsula] == group[mainland]);

            Report("수마트라가 본토에서 떨어져 있다 — 그 사이가 해협이다 " +
                   "(붙으면 Singapore에서 서쪽으로 나가는 길이 아예 없어진다)",
                   group[sumatra] != group[mainland]);
        }

        private static int IndexOf(LandMass land, string name)
        {
            for (int i = 0; i < land.polygons.Count; i++)
            {
                if (land.polygons[i].name == name)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>두 폴리곤이 실제로 겹치는지. 한쪽 꼭짓점이 다른 쪽 안에 있으면 겹친 것이다.</summary>
        private static bool SharesGround(LandMass.Polygon a, LandMass.Polygon b)
        {
            foreach (Vector3 vertex in a.vertices)
            {
                if (LandMass.SignedDepth(b, vertex) >= 0f)
                {
                    return true;
                }
            }

            foreach (Vector3 vertex in b.vertices)
            {
                if (LandMass.SignedDepth(a, vertex) >= 0f)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 바운딩 원 선거르기가 값을 안 바꾸는지. 시간만 줄이는 장치라 값이 달라지면 장치가 틀린 것이다.
        /// 항구 쌍 전수의 직선으로 본다 — 육지에 닿는 것과 안 닿는 것이 섞여 있어야 의미가 있다.
        /// </summary>
        private static void CheckPrefilter(LandMass land, VoyageRoute route, PortRegistry registry)
        {
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;

            float worst = 0f;
            int touching = 0;

            for (int a = 0; a < registry.ports.Count; a++)
            {
                for (int b = a + 1; b < registry.ports.Count; b++)
                {
                    route.origin = registry.ports[a];
                    route.destination = registry.ports[b];
                    route.ClearWaypoints();

                    LandMass.BoundingCirclePrefilter = true;
                    float on = land.MeasureInside(route.Points);

                    LandMass.BoundingCirclePrefilter = false;
                    float off = land.MeasureInside(route.Points);

                    LandMass.BoundingCirclePrefilter = true;

                    worst = Mathf.Max(worst, Mathf.Abs(on - off));
                    if (on > 0f)
                    {
                        touching++;
                    }
                }
            }

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();

            Debug.Log($"[육지] 15쌍 중 직선이 육지를 지나는 것 {touching}개");
            Report($"바운딩 원 선거르기가 값을 안 바꾼다 — 켜고 끈 차이 최대 {worst:F6} km " +
                   "(이건 시간만 줄이는 장치다. 값이 달라지면 걸러 낸 폴리곤이 실제로 걸렸던 것이다)",
                   worst < 1e-4f && touching > 0);
        }

        /// <summary>
        /// 최저 우회 탐색이 낸 항로가 실제로 육지를 안 지나는지.
        ///
        /// <b>이 검사의 핵심이다.</b> 육지는 별도 제약이 아니라 통과 거리에 얹은 배수로만
        /// 막혀 있다. 배수가 모자라면 육지를 조금 걸친 항로가 한계값 안에 들어와 조용히
        /// 통과하고, 그 값으로 균형이 잡힌다 — 화면에서는 배가 육지를 가로지른다.
        ///
        /// 균형 검사와 같은 깊이로 돌지 않는다. 여기서 보려는 것은 "최저값이 얼마인가"가
        /// 아니라 "찾아낸 항로가 육지를 지나는가"라서, 얕게 돌아도 답이 같다.
        /// </summary>
        private static void CheckPenalty(
            LandMass land, VoyageRoute route, DangerZone zone, StormZone storm,
            PortRegistry registry, RouteEditor editor)
        {
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;

            // 직선이 육지를 지나는 쌍을 골라 쓴다. 안 지나는 쌍에서는 육지가 안 걸려
            // 통과해도 아무것도 확인하지 않은 게 된다.
            var blocked = new List<(PortMarker A, PortMarker B)>();
            for (int a = 0; a < registry.ports.Count; a++)
            {
                for (int b = a + 1; b < registry.ports.Count; b++)
                {
                    route.origin = registry.ports[a];
                    route.destination = registry.ports[b];
                    route.ClearWaypoints();
                    if (land.InsideDistance > 0f)
                    {
                        blocked.Add((registry.ports[a], registry.ports[b]));
                    }
                }
            }

            float worst = 0f;
            int measured = 0;
            string worstWhere = "없음";

            foreach ((PortMarker a, PortMarker b) in blocked)
            {
                route.origin = a;
                route.destination = b;

                // 조우 한계 셋과 폭풍 탈출까지, 실제로 균형이 쓰는 목표를 그대로 쓴다.
                var targets = new List<(string Name, System.Func<float> Inside, float Limit)>();
                for (int events = 1; events <= 3; events++)
                {
                    float limit = (events - zone.baseEvents + 1) * zone.kilometresPerEvent;
                    targets.Add(($"조우 {events}회", () => zone.InsideDistance, limit));
                }

                targets.Add(("폭풍 탈출", () => storm.InsideDistance, 1f));

                foreach ((string name, System.Func<float> inside, float limit) in targets)
                {
                    route.ClearWaypoints();
                    List<Vector3> best = RouteOptimizer.Minimise(
                        route, SailableRoute.Measure(land, inside), limit,
                        editor.maxWaypoints, restarts: PenaltyProbeRestarts);

                    if (best == null)
                    {
                        continue;
                    }

                    route.SetWaypoints(best);
                    float through = land.InsideDistance;
                    measured++;

                    if (through > worst)
                    {
                        worst = through;
                        worstWhere = $"{a.portName}–{b.portName} {name}";
                    }

                    route.ClearWaypoints();
                }
            }

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();

            Debug.Log($"[육지] 벌점 — 직선이 막힌 {blocked.Count}쌍 x 목표 4개 중 " +
                      $"항로를 찾은 것 {measured}개 / 육지 통과 최대 {worst:F3} km ({worstWhere})");

            Report($"탐색이 낸 항로가 육지를 안 지난다 — 최대 {worst:F3} km " +
                   $"({measured}개를 쟀다. 배수 {LandMass.ImpassablePenalty:0.0e0}이 " +
                   "한계값보다 훨씬 커야 이게 0이 된다)",
                   measured > 0 && worst < 0.001f);
        }

        /// <summary>
        /// 원이 육지에 얼마나 먹혔는지. <b>판정이 아니라 값이다.</b>
        ///
        /// 볼록 폴리곤이 오목한 해안을 바다 쪽으로 메우기 때문에 원 몇 개가 육지에 들어간다.
        /// 원 재배치는 아직 안 했고, 그건 이 커밋의 몫이 아니다 — 다만 얼마나 먹혔는지는
        /// 적어 두어야 나중에 "왜 이 원이 안 걸리지"를 다시 조사하지 않는다.
        /// </summary>
        private static void CheckCircleOverlap(LandMass land, DangerZone zone, StormZone storm)
        {
            int eaten = 0;
            foreach ((string kind, List<DangerZone.Circle> circles) in
                     new[] { ("위험", zone.circles), ("폭풍", storm.circles) })
            {
                foreach (DangerZone.Circle circle in circles)
                {
                    float ratio = InsideRatio(land, circle);
                    if (ratio < 1f)
                    {
                        continue;
                    }

                    eaten++;
                    Debug.Log($"[육지]   [{kind}] {circle.name} r={circle.radius:F0} — " +
                              $"육지에 {ratio:F0}% 먹힘" +
                              (ratio > 90f ? "   <- 사실상 사라진다" : string.Empty));
                }
            }

            Debug.Log($"[육지] 육지에 1% 이상 먹힌 원 {eaten}개 — 판정이 아니라 값이다 " +
                      "(볼록 껍질이 오목한 해안을 메운 대가다. 원 재배치는 아직 안 했다)");
        }

        /// <summary>원 넓이 중 육지에 든 몫 (%). 잘게 나눠 센다 — 정확한 넓이가 필요한 게 아니다.</summary>
        private static float InsideRatio(LandMass land, DangerZone.Circle circle)
        {
            const int Steps = 20;
            int inside = 0;
            int total = 0;

            for (int i = -Steps; i <= Steps; i++)
            {
                for (int j = -Steps; j <= Steps; j++)
                {
                    var point = new Vector3(
                        circle.center.x + i * circle.radius / Steps, 0f,
                        circle.center.z + j * circle.radius / Steps);

                    if ((point - circle.center).sqrMagnitude > circle.radius * circle.radius)
                    {
                        continue;
                    }

                    total++;
                    if (land.Contains(point))
                    {
                        inside++;
                    }
                }
            }

            return total > 0 ? 100f * inside / total : 0f;
        }

        private static void Report(string message, bool passed)
        {
            if (!passed)
            {
                failures++;
            }

            Verdict.Say(Tag, message, passed);
        }
        /// <summary>
        /// <b>어떤 조작으로도 배와 항로가 육지나 지도 밖에 못 간다.</b>
        ///
        /// 5-5 전에는 런타임 코드 어디에도 육지를 보는 자리가 없었다. 배는 반도를 그냥 지났고
        /// 경유점은 육지 위에 찍혔다. 균형은 전부 "육지를 못 지난다"를 깔고 잰 값이었으니,
        /// <b>검사가 재는 세계와 플레이어가 사는 세계가 달랐다.</b>
        ///
        /// 막는 방식은 미끄러짐이다 — 벽에 코를 박고 멈추는 대신 해안을 따라 스친다.
        /// 지름길이 안 생기는 근거는 기하에 있다: 바닥 항로가 이미 기하학적 최단이라
        /// 해안에 붙어도 더 못 줄인다(Tools/landprobe --taut, 차이 0.0 km).
        ///
        /// 여기서 미는 자리 셋 — 배(수동 조타), 경유점 찍기, 경유점 끌기.
        /// 셋 다 같은 자(KeepAtSea)를 쓰는지도 함께 본다. 하나만 다른 자를 쓰면
        /// 그리지 못하는 항로를 배가 따라가거나, 갈 수 있는 자리에 점을 못 찍는다.
        /// </summary>
        private static void CheckNothingReachesLand()
        {
            var land = Object.FindFirstObjectByType<LandMass>();
            var ship = Object.FindFirstObjectByType<ShipController>();
            var editor = Object.FindFirstObjectByType<RouteEditor>();

            if (land == null || ship == null || editor == null)
            {
                Report("육지에 못 간다 — 컴포넌트를 찾지 못했다", false);
                return;
            }

            Report($"배가 육지를 안다 — {(ship.land != null ? "안다" : "모른다")} " +
                   "(모르면 반도를 그냥 지난다)", ship.land != null);

            Report($"경유점 편집이 육지를 안다 — {(editor.land != null ? "안다" : "모른다")} " +
                   "(모르면 육지 위에 점이 찍힌다)", editor.land != null);

            // 육지 한가운데와 지도 밖을 훑어 되밀리는지 본다.
            int probes = 0;
            int stuckShip = 0;
            int stuckPoint = 0;
            float worstDepth = float.NegativeInfinity;
            Vector3 worstAt = default;

            foreach (LandMass.Polygon polygon in land.polygons)
            {
                Vector3 centre = Vector3.zero;
                foreach (Vector3 v in polygon.vertices) { centre += v; }
                centre /= Mathf.Max(1, polygon.vertices.Count);

                // 폴리곤 중심과 꼭짓점 사이를 훑는다 — 얕은 자리와 깊은 자리 둘 다 본다.
                foreach (Vector3 v in polygon.vertices)
                {
                    for (float t = 0f; t <= 1f; t += 0.25f)
                    {
                        Vector3 inside = Vector3.Lerp(centre, v, t);
                        probes++;

                        Vector3 pushedShip = ship.KeepAtSea(inside);
                        Vector3 pushedPoint = editor.KeepAtSea(inside);

                        if (land.DepthAt(pushedShip) >= 0f) { stuckShip++; }
                        if (land.DepthAt(pushedPoint) >= 0f) { stuckPoint++; }

                        float depth = land.DepthAt(pushedShip);
                        if (depth > worstDepth) { worstDepth = depth; worstAt = pushedShip; }
                    }
                }
            }

            // 지도 밖.
            int outside = 0;
            foreach (Vector3 far in new[]
                     {
                         new Vector3(9000f, 0f, 0f), new Vector3(-9000f, 0f, 0f),
                         new Vector3(0f, 0f, 9000f), new Vector3(0f, 0f, -9000f),
                         new Vector3(9000f, 0f, 9000f),
                     })
            {
                probes++;
                Vector3 pushed = ship.KeepAtSea(far);
                if (Mathf.Abs(pushed.x) > ship.MapHalfSize + 0.01f
                    || Mathf.Abs(pushed.z) > ship.MapHalfSize + 0.01f)
                {
                    outside++;
                }
            }

            Debug.Log($"[육지] 되밀기 — 훑은 자리 {probes}개 / 배가 육지에 남은 것 {stuckShip}개 / " +
                      $"경유점이 육지에 남은 것 {stuckPoint}개 / 지도 밖에 남은 것 {outside}개 / " +
                      $"가장 깊게 남은 자리 {worstDepth:F3} km ({worstAt.x:F0}, {worstAt.z:F0})");

            Report($"배를 육지에 놓아도 바다로 되밀린다 — 남은 것 {stuckShip}/{probes}개",
                   stuckShip == 0);

            Report($"경유점을 육지에 찍어도 바다로 되밀린다 — 남은 것 {stuckPoint}/{probes}개",
                   stuckPoint == 0);

            Report($"지도 밖으로 나가도 되밀린다 — 남은 것 {outside}개 " +
                   $"(반경 {ship.MapHalfSize:F0} km)", outside == 0);

            // 배와 경유점이 같은 자를 쓰는가.
            int disagreed = 0;
            foreach (LandMass.Polygon polygon in land.polygons)
            {
                foreach (Vector3 v in polygon.vertices)
                {
                    Vector3 a = ship.KeepAtSea(v);
                    Vector3 b = editor.KeepAtSea(v);
                    if (Vector3.Distance(a, b) > 0.01f) { disagreed++; }
                }
            }

            // ── 조작 방식별 전수 ────────────────────────────────────────
            //
            // 이번 구멍의 뿌리가 <b>판정 이름</b>이었다. 새로 세운 판정이 전부
            // "수동으로 육지에 처박아도"였고, 그래서 <b>자동 항행이 열려 있는 것을 아무도 안 봤다.</b>
            // 실제로 AdvanceManual만 막고 AdvanceAuto와 ApplyPosition을 안 막았는데
            // 판정은 전부 통과했다. 이름이 좁으면 검사가 좁아진다.
            //
            // 그래서 배 위치를 바꾸는 자리를 전수로 세고, 하나하나가 KeepAtSea를 지나는지 본다.
            CheckEveryWayShipMoves(land, ship);

            Report($"배와 경유점이 지도 경계를 같은 값으로 본다 — " +
                   $"배 {ship.MapHalfSize:F2} / 경유점 {editor.MapHalfSize:F2} km " +
                   "(사본을 들면 어긋난다. 실제로 배 쪽에 2096을 박아 뒀다가 잡혔다)",
                   Mathf.Abs(ship.MapHalfSize - editor.MapHalfSize) < 0.01f);

            Report($"배와 경유점이 같은 자를 쓴다 — 어긋난 자리 {disagreed}개 " +
                   "(다르면 그리지 못하는 항로를 배가 따라가거나 그 반대가 된다)",
                   disagreed == 0);
        }

        /// <summary>
        /// <b>배 위치를 바꾸는 자리 전부</b>가 육지·지도 경계를 지키는가. 조작 방식별로 센다.
        ///
        /// 코드에서 배 위치를 바꾸는 자리는 셋이다(2026-09-02 전수):
        ///   AdvanceAuto   — 자동 항행. 항로를 겨눠 한 걸음
        ///   AdvanceManual — 수동 조타. 뱃머리 방향으로 한 걸음
        ///   ApplyPosition — 항로 위 좌표로 <b>배치</b>. 재설정·되감기가 쓴다
        ///
        /// 셋 다 KeepAtSea를 지나야 한다. 처음에는 AdvanceManual만 지났고,
        /// 그다음 AdvanceAuto를 고쳤는데 ApplyPosition이 남아 있었다.
        /// ApplyPosition은 걸음이 아니라 배치라서, 항로가 육지를 가로지르면
        /// 배가 육지 한가운데로 <b>순간이동</b>한다 — 미끄러짐이 안 걸린다.
        /// </summary>
        private static void CheckEveryWayShipMoves(LandMass land, ShipController ship)
        {
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var sailing = Object.FindFirstObjectByType<SailingControl>();
            var helm = Object.FindFirstObjectByType<CombatShipController>();

            if (route == null || sailing == null)
            {
                Report("배 위치를 바꾸는 자리 — 구성 누락", false);
                return;
            }

            ship.helm = helm;
            // 재생 밖에서는 Start가 속도를 초기화하지 않는다. 정지한 채 관통 0회를 세지 않는다.
            helm?.ResetToCruise();

            // 육지를 가로지르는 항로를 일부러 세운다. 셋 다 이 위에서 시험한다.
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;
            route.ClearWaypoints();
            route.ClearStartOverride();

            float routeLand = land.MeasureInside(route.Points);

            Debug.Log($"[육지] 시험 항로 — {route.origin.portName}→{route.destination.portName} " +
                      $"직선이 육지를 {routeLand:F0} km 지난다 (이 위에서 셋을 다 시험한다)");

            // ① 배치 (ApplyPosition) — ResetToStart가 부른다.
            ship.ResetToStart();
            float placed = land.DepthAt(ship.transform.position);

            // ② 자동 항행.
            int autoInside = 0;
            float autoMoved = 0f;
            for (int i = 0; i < 30000 && !ship.IsDocked; i++)
            {
                Vector3 before = ship.transform.position;
                ship.Advance(0.1f);
                autoMoved += Vector3.Distance(before, ship.transform.position);
                if (land.DepthAt(ship.transform.position) >= 0f) { autoInside++; }
            }

            // ③ 수동 조타 — 육지를 겨눈다.
            ship.ResetToStart();
            sailing.GoManual();

            Vector3 target = Vector3.zero;
            foreach (Vector3 v in land.polygons[0].vertices) { target += v; }
            target /= Mathf.Max(1, land.polygons[0].vertices.Count);

            if (helm != null)
            {
                Vector3 toLand = target - ship.transform.position;
                toLand.y = 0f;
                helm.transform.rotation = Quaternion.LookRotation(toLand.normalized, Vector3.up);
            }

            int manualInside = 0;
            float manualMoved = 0f;
            for (int i = 0; i < 20000; i++)
            {
                Vector3 before = ship.transform.position;
                ship.Advance(0.1f);
                manualMoved += Vector3.Distance(before, ship.transform.position);
                if (land.DepthAt(ship.transform.position) >= 0f) { manualInside++; }
            }

            Report($"① 배치(ApplyPosition)가 육지를 지킨다 — 깊이 {placed:F3} km " +
                   "(항로가 육지를 가로지르면 배가 육지 한가운데로 순간이동한다)",
                   placed < 0f);

            Report($"② 자동 항행이 육지를 지킨다 — 실제 {autoMoved:F1} km 이동 / 육지 안에 든 걸음 {autoInside}개 " +
                   "(수동만 막으면 여기가 뚫린다. 실제로 뚫려 있었다)",
                   autoMoved > 0.01f && autoInside == 0);

            Report($"③ 수동 조타가 육지를 지킨다 — 실제 {manualMoved:F1} km 이동 / 육지 안에 든 걸음 {manualInside}개",
                   manualMoved > 0.01f && manualInside == 0);

            route.origin = savedOrigin;
            route.destination = savedDestination;
            ship.SetManual(false);
            ship.ResetToStart();
        }

    }
}
