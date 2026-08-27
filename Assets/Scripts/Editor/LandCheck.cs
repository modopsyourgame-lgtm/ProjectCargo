using System.Collections.Generic;
using System.Linq;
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

            Debug.Log($"[육지] {message} / {(passed ? "통과" : "실패")}");
        }
    }
}
