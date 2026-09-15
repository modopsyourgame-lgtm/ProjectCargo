using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 배가 지날 수 없는 땅. 볼록 폴리곤 여럿의 합집합으로 잡는다.
    ///
    /// 육지의 일차 목적은 균형 지렛대가 아니라 <b>지도가 지도답게 되는 것</b>이다.
    /// 목(해협)을 만드는 데 쓰이면 그건 덤이다.
    ///
    /// 원이 아니라 폴리곤인 이유가 있다. 원 여섯 개로 반도를 흉내 내 봤더니 항로가 원 사이로
    /// 빠져나갔다 — 반도는 오목한데 원으로는 오목을 못 만들기 때문이다. 볼록 폴리곤 하나도
    /// 오목을 못 만들지만, <b>둘을 나란히 두면 그 사이가 해협이 된다.</b> 그게 원으로는 안 되는 것이고,
    /// 지금 말레이 반도와 수마트라 사이에 있는 것이 정확히 그것이다.
    ///
    /// 오목한 해안이 필요한 자리는 폴리곤을 쪼개서 만든다. 하나로 묶어 볼록 껍질을 씌우면
    /// 껍질이 바다를 메운다 — 안다만해가 통째로 육지가 되고 그 앞의 원들이 먹힌다.
    /// 말레이 반도와 인도차이나를 따로 둔 것이 그 대가를 치르지 않으려는 것이다.
    ///
    /// 셈은 <see cref="DangerZone.UnionInside"/>와 같은 꼴이다 — 선분마다 각 도형이 덮는 구간을
    /// 0~1로 내고, 구간을 합쳐 겹친 자리를 두 번 세지 않는다. 원이 볼록 폴리곤으로 바뀌었을 뿐이다.
    /// </summary>
    public class LandMass : MonoBehaviour
    {
        /// <summary>볼록 폴리곤 하나. 꼭짓점은 반시계로 감겨 있어야 한다.</summary>
        [Serializable]
        public class Polygon
        {
            public string name = "육지";
            public List<Vector3> vertices = new List<Vector3>();
        }

        public VoyageRoute route;

        [Tooltip("육지들. 각각 볼록이고 반시계로 감겨 있어야 한다 — LandCheck가 확인한다")]
        public List<Polygon> polygons = new List<Polygon>();

        /// <summary>
        /// 육지 통과 거리에 곱할 배수. 이만큼 부풀리면 어떤 한계값 안에 머무르려 해도
        /// 육지를 아예 안 지나는 수밖에 없다.
        ///
        /// RouteOptimizer에 "지날 수 없는 곳" 개념을 따로 넣지 않으려고 이렇게 쓴다.
        /// 제약 슬롯을 새로 만들면 최적화가 재는 대상이 둘이 되고, 그러면 지금까지 잰
        /// 균형값과 같은 자로 잰 것인지 알 수 없게 된다.
        ///
        /// 1e6인 이유는 <b>가장 큰 한계값보다 훨씬 커야</b> 하기 때문이다. 배수가 1000이면
        /// 한계 2740 km(조우 5회)에서 육지를 2.7 km 지나는 항로가 조용히 통과한다.
        /// 1e6이면 2.7 m만 걸쳐도 걸린다. 실제로 모든 측정에서 결과 항로의 육지 통과가
        /// 0.000 km로 나오는지를 LandCheck가 판정으로 확인한다.
        /// </summary>
        public const float ImpassablePenalty = 1e6f;

        /// <summary>
        /// <b>배를 해안에서 띄우는 거리 (unit). 한 자리다.</b>
        ///
        /// 둘이 같은 수를 써야 한다 — 되미는 쪽(<see cref="PushToSea"/>: 육지에 걸린 배를 경계 밖 이만큼에 놓는다)과
        /// <b>바닥 항로를 굽는 쪽</b>(VoyageSceneBuilder: 해안에서 이만큼 안쪽을 육지로 치고 최단을 찾는다).
        /// 굽는 쪽이 0이었을 때 바닥 항로는 기하학적 최단이라 해안에 <b>접해</b> 있었고, 1x 의 잔걸음(0.017 unit)이
        /// 부동소수 오차로 육지에 걸릴 때마다 배가 0.5 unit 씩 되밀렸다 — Singapore–Colombo 1x 에서 9번, 도착이
        /// 2.27 unit 일찍(VoyageSimulationCheck 2026-09-15). 바닥이 이 거리만큼 떨어져 있으면 그 되밀림이 없다.
        /// 값이 0.5 인 근거는 되미는 쪽에 있다 — "부동소수 오차로 다시 걸리지 않게" 넉넉한 값이고, 바닥 항로는
        /// 꺾이는 점마다 이만큼 밖으로 나가 쌍당 1~2 km 길어진다(균형 자료에는 표시 자리에서 안 닿는다).
        /// </summary>
        public const float CoastClearance = 0.5f;

        /// <summary>
        /// ── 왜 육지에 "값"을 안 매기는가 (6-4 항목, 2026-09-02 판단) ──────
        ///
        /// 이 저장소는 지금까지 못 하게 막는 대신 <b>값을 매겨</b> 왔다. 위험 구역은 지나면
        /// 조우가 늘고, 폭풍은 지나면 선체가 상한다. 플레이어는 그 값을 보고 고른다.
        /// 같은 언어로 하면 육지도 "통과 km당 좌초 손상"으로 두는 게 자연스러워 보인다.
        /// 실제로 그 안이 나왔고, 검토했고, <b>안 하기로 정했다.</b>
        ///
        /// <b>육지는 다르다.</b> 위험 구역과 폭풍은 "바다인데 위험한 곳"이라 값을 매기는 것이
        /// 사실과 맞는다 — 배는 거기를 지날 수 있고, 지나면 대가가 있다.
        /// 육지는 <b>배가 갈 수 없는 곳</b>이다. 값을 매기면 "돈을 내면 화물선이 반도를
        /// 가로지른다"가 되고, 그건 균형 이전에 세계가 안 맞는다.
        /// 균형이 맞아도 세계가 안 맞으면 플레이어는 그 세계를 안 믿는다.
        ///
        /// 그래서 육지는 <b>막는다.</b> 지금 막는 자리는 최적화 하나뿐이고
        /// (<see cref="ImpassablePenalty"/>), 항로 편집과 수동 조타는 아직 안 막는다 —
        /// 그게 6-4에 남은 일이다. 값을 매기는 쪽으로 되돌리자는 말이 다시 나오면
        /// 이 문단을 먼저 읽을 것.
        /// </summary>
        public const string WhyNotPriced =
            "육지는 값을 매기지 않고 막는다 — 갈 수 없는 곳에 값을 매기면 세계가 안 맞는다";

        /// <summary>
        /// 바운딩 원 선거르기를 쓸지. <b>값을 바꾸지 않고 시간만 바꾼다.</b>
        ///
        /// 직렬화하지 않고 static으로 둔 이유가 있다 — 씬에 체크박스로 있으면 누가 꺼 둔 채로
        /// 균형을 재도 값이 같아서 아무도 모른다. 시간만 재고 싶은 도구가 잠깐 끄는 자리다.
        /// LandCheck가 켰을 때와 껐을 때의 통과 거리가 같은지를 판정으로 확인한다.
        /// </summary>
        public static bool BoundingCirclePrefilter = true;

        /// <summary>지금 항로가 육지 안을 지나는 거리 (km). 0이 아니면 갈 수 없는 항로다.</summary>
        public float InsideDistance => route == null ? 0f : MeasureInside(route.Points);

        /// <summary>
        /// 지금 항로가 육지를 지나면 한계값을 넘게 만드는 벌점.
        /// 최저 우회를 재는 쪽은 전부 이걸 통과 거리에 더해서 쓴다.
        /// </summary>
        public float RoutePenalty => InsideDistance * ImpassablePenalty;

        /// <summary>폴리라인이 육지 안을 지나는 총 길이 (km).</summary>
        /// <param name="clearance">해안에서 이만큼 안쪽까지를 육지로 친다 — 바닥 항로를 굽는 쪽이
        /// <see cref="CoastClearance"/>를 넘긴다. 0이면 진짜 해안이다(배·경유점·플레이어 항로가 쓰는 자).</param>
        public float MeasureInside(IReadOnlyList<Vector3> points, float clearance = 0f)
        {
            EnsureBounds();

            float total = 0f;
            for (int i = 0; i < points.Count - 1; i++)
            {
                total += UnionInside(points[i], points[i + 1], clearance);
            }

            return total;
        }

        /// <summary>선분 하나가 모든 육지의 합집합 안에 있는 길이.</summary>
        public float UnionInside(Vector3 from, Vector3 to, float clearance = 0f)
        {
            EnsureBounds();

            float length = Vector3.Distance(
                new Vector3(from.x, 0f, from.z), new Vector3(to.x, 0f, to.z));
            if (length < 1e-6f || polygons.Count == 0)
            {
                return 0f;
            }

            spans ??= new List<Vector2>();
            spans.Clear();

            for (int i = 0; i < polygons.Count; i++)
            {
                // 바운딩 원부터 본다. 선분이 원에도 안 닿으면 변을 하나도 안 본다.
                // 원 판정은 DangerZone이 쓰는 것과 같은 식이다 — 자를 두 개 두지 않는다.
                // 띄움(clearance)만큼 원도 키운다. 부풀린 폴리곤의 뾰족한 모서리(반평면 교점)는 원래 꼭짓점에서
                // clearance / sin(반각) 까지 나가므로 이 원이 그 끝을 조금 놓칠 수 있다 — 그러면 그 모서리 근처에서
                // 띄움이 0.5 보다 살짝 얇아질 뿐, 진짜 해안(clearance 0)의 판정은 예전 그대로 정확하다.
                if (BoundingCirclePrefilter
                    && !DangerZone.SegmentSpan(
                        boundCentres[i], boundRadii[i] + clearance, from, to, out Vector2 _))
                {
                    continue;
                }

                if (SegmentSpan(polygons[i], from, to, out Vector2 span, clearance))
                {
                    spans.Add(span);
                }
            }

            if (spans.Count == 0)
            {
                return 0f;
            }

            spans.Sort(CompareSpans);

            float covered = 0f;
            float low = spans[0].x;
            float high = spans[0].y;

            for (int i = 1; i < spans.Count; i++)
            {
                if (spans[i].x > high)
                {
                    covered += high - low;
                    low = spans[i].x;
                    high = spans[i].y;
                }
                else if (spans[i].y > high)
                {
                    high = spans[i].y;
                }
            }

            covered += high - low;
            return covered * length;
        }

        // 합집합 계산에서 매 프레임 새 리스트를 만들지 않도록 재사용한다. DangerZone과 같은 이유다.
        private List<Vector2> spans;

        // 정렬 비교자도 한 번만 만든다. 람다를 그때그때 넘기면 호출마다 델리게이트가 생긴다 —
        // 최저 우회 탐색이 이 함수를 수천만 번 부르는 자리라 그게 그대로 시간이 된다.
        private static readonly Comparison<Vector2> CompareSpans = (a, b) => a.x.CompareTo(b.x);

        // ── 바운딩 원 ───────────────────────────────────────────────────
        private Vector3[] boundCentres;
        private float[] boundRadii;

        /// <summary>
        /// 바운딩 원을 다시 만든다. 꼭짓점을 코드에서 건드렸으면 이걸 불러야 한다.
        /// 폴리곤 수가 바뀌면 알아서 다시 만들지만, 개수가 그대로인 채 좌표만 바뀐 것은 못 본다.
        /// </summary>
        public void Rebuild()
        {
            boundCentres = new Vector3[polygons.Count];
            boundRadii = new float[polygons.Count];

            for (int i = 0; i < polygons.Count; i++)
            {
                List<Vector3> v = polygons[i].vertices;
                if (v.Count == 0)
                {
                    boundCentres[i] = Vector3.zero;
                    boundRadii[i] = 0f;
                    continue;
                }

                var sum = Vector3.zero;
                foreach (Vector3 point in v)
                {
                    sum += new Vector3(point.x, 0f, point.z);
                }

                Vector3 centre = sum / v.Count;
                float radius = 0f;
                foreach (Vector3 point in v)
                {
                    radius = Mathf.Max(
                        radius, Vector3.Distance(new Vector3(point.x, 0f, point.z), centre));
                }

                boundCentres[i] = centre;

                // 조금 키운다. 꼭짓점에 정확히 닿는 선분이 부동소수 오차로 걸러지면
                // 통과 거리가 0으로 나와 육지를 뚫고 지나가는 항로가 통과해 버린다.
                boundRadii[i] = radius + 1f;
            }
        }

        private void EnsureBounds()
        {
            if (boundCentres == null || boundCentres.Length != polygons.Count)
            {
                Rebuild();
            }
        }

        private void Awake()
        {
            Rebuild();
        }

        /// <summary>
        /// 선분이 볼록 폴리곤을 지나는 구간을 0~1 매개변수로. 지나지 않으면 false.
        ///
        /// 변마다 반평면으로 잘라 나간다. 볼록이라 남는 것이 언제나 한 구간이고,
        /// 그래서 원과 똑같이 (들어간 t, 나온 t) 한 쌍으로 낼 수 있다.
        /// 반시계로 감겨 있다는 전제 위에 서 있다 — 시계로 감기면 안팎이 뒤집혀
        /// 육지 밖이 전부 육지가 된다. LandCheck가 감김을 판정으로 확인한다.
        /// </summary>
        /// <param name="clearance">변마다 반평면을 이만큼 바깥으로 민다 — 볼록 폴리곤이라 그 교집합이 곧
        /// 해안에서 이만큼 부풀린 폴리곤이다(모서리는 뾰족하게 남아 넉넉한 쪽으로 어긋난다).</param>
        public static bool SegmentSpan(Polygon polygon, Vector3 from, Vector3 to, out Vector2 span,
                                       float clearance = 0f)
        {
            span = Vector2.zero;
            List<Vector3> v = polygon.vertices;
            if (v.Count < 3)
            {
                return false;
            }

            var a = new Vector2(from.x, from.z);
            var d = new Vector2(to.x - from.x, to.z - from.z);
            if (Vector2.Dot(d, d) < 1e-12f)
            {
                return false;
            }

            float enter = 0f;
            float exit = 1f;

            for (int i = 0; i < v.Count; i++)
            {
                Vector3 vi = v[i];
                Vector3 vj = v[(i + 1) % v.Count];
                var edge = new Vector2(vj.x - vi.x, vj.z - vi.z);

                // 반시계로 감겨 있으면 이 법선이 안쪽을 향한다.
                var normal = new Vector2(-edge.y, edge.x);

                float denominator = Vector2.Dot(normal, d);
                // 법선이 정규화돼 있지 않아 거리(clearance)를 법선 길이만큼 늘려 더한다.
                float numerator = Vector2.Dot(normal, new Vector2(a.x - vi.x, a.y - vi.z))
                                  + clearance * normal.magnitude;

                if (denominator > -1e-9f && denominator < 1e-9f)
                {
                    // 변과 나란하다. 바깥에 있으면 영영 안 들어온다.
                    if (numerator < 0f)
                    {
                        return false;
                    }

                    continue;
                }

                float t = -numerator / denominator;
                if (denominator > 0f)
                {
                    if (t > enter) { enter = t; }
                }
                else
                {
                    if (t < exit) { exit = t; }
                }

                if (enter >= exit)
                {
                    return false;
                }
            }

            span = new Vector2(enter, exit);
            return true;
        }

        /// <summary>
        /// 이 항로가 육지를 지나는지. <b>선분까지 본다.</b>
        ///
        /// 경유점이 전부 바다여도 그 사이 선분이 육지를 지날 수 있다. 6-3에
        /// "경유점을 육지 위에 못 찍게"만 적어 뒀던 것이 그래서 좁았다.
        ///
        /// 배·경유점·선분이 <b>같은 자</b>를 써야 한다. 이 덩어리에서 "같은 것을 두 곳에서
        /// 정한" 자리를 여섯 번 찾았고, 그중 하나는 내가 지도 경계에 2096을 박아서 만든 것이었다.
        /// 그래서 선분 판정도 여기 하나로 모은다 — <see cref="MeasureInside"/>가 그 자다.
        /// </summary>
        public bool RouteCrossesLand(IReadOnlyList<Vector3> points, float tolerance = 0.001f) =>
            MeasureInside(points) > tolerance;

        /// <summary>
        /// 육지를 지나는 <b>첫 구간의 번호</b>. 안 지나면 −1.
        /// 화면이 그 구간만 색을 달리 그리는 데 쓴다 — 거부만 하면 어디가 걸리는지 모른다.
        /// </summary>
        public int FirstCrossingSegment(IReadOnlyList<Vector3> points)
        {
            for (int i = 0; i < points.Count - 1; i++)
            {
                if (UnionInside(points[i], points[i + 1]) > 0.001f)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>이 점이 육지 안인지.</summary>
        public bool Contains(Vector3 point)
        {
            foreach (Polygon polygon in polygons)
            {
                if (SignedDepth(polygon, point) >= 0f)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 가장 가까운 변까지의 거리. 육지 안이면 0 이상, 바다면 음수다.
        /// 바다 쪽 값은 반평면 기준이라 실제 거리보다 작게 나올 수 있다 — 여유를 볼 때는 안전한 쪽이다.
        /// </summary>
        public static float SignedDepth(Polygon polygon, Vector3 point)
        {
            List<Vector3> v = polygon.vertices;
            float depth = float.PositiveInfinity;

            for (int i = 0; i < v.Count; i++)
            {
                Vector3 vi = v[i];
                Vector3 vj = v[(i + 1) % v.Count];
                var edge = new Vector2(vj.x - vi.x, vj.z - vi.z);
                var normal = new Vector2(-edge.y, edge.x);
                float length = normal.magnitude;
                if (length < 1e-9f)
                {
                    continue;
                }

                float signed = Vector2.Dot(
                    normal, new Vector2(point.x - vi.x, point.z - vi.z)) / length;
                depth = Mathf.Min(depth, signed);
            }

            return depth;
        }

        /// <summary>어느 육지에서든 가장 얕은 깊이. 바다면 가장 가까운 해안까지의 거리(음수)다.</summary>
        public float DepthAt(Vector3 point)
        {
            float depth = float.NegativeInfinity;
            foreach (Polygon polygon in polygons)
            {
                depth = Mathf.Max(depth, SignedDepth(polygon, point));
            }

            return depth;
        }

        /// <summary>
        /// 육지 안의 점을 <b>가장 가까운 바다로 밀어낸다.</b> 바다면 그대로 돌려준다.
        ///
        /// 막는 방식으로 "미끄러짐"을 골랐다(2026-09-02). 벽에 코를 박고 멈추는 대신
        /// 해안을 따라 스치게 한다. 그 편이 "왜 안 가지"를 안 만들기 때문이다.
        ///
        /// <b>왜 이 방법이 곧 미끄러짐인가</b> — 한 걸음을 옮긴 뒤 육지 안이면 가장 가까운
        /// 경계로 되민다. 되미는 방향은 그 변의 법선이므로, 움직임의 <b>법선 성분만 지워지고
        /// 접선 성분은 남는다.</b> 걸음이 작으면 그게 정확히 벽을 따라 미끄러지는 것이다.
        ///
        /// <b>지름길이 안 생기는 근거는 값에 있다.</b> 해안에 딱 붙는 항로가 바닥 항로보다
        /// 싸다면 미끄러짐이 새 지름길을 만드는 셈인데, 기하로 정확히 재 보니 차이가 0이었다
        /// (Tools/landprobe --taut: 바닥이 진짜 최단보다 긴 최대치 0.0 km).
        /// 바닥 항로는 이미 기하학적 최단이라 해안에 붙어도 더 못 줄인다.
        ///
        /// 볼록 폴리곤이라 가장 얕은 변 하나만 보면 된다 — 그 변의 법선이 곧 나가는 방향이다.
        /// </summary>
        /// <param name="clearance">경계에서 이만큼 더 바깥으로. 부동소수 오차로 다시 걸리지 않게.</param>
        public Vector3 PushToSea(Vector3 point, float clearance = CoastClearance)
        {
            if (DepthAt(point) < 0f)
            {
                return point;
            }

            // ── 한 폴리곤씩 밀어낸다 ────────────────────────────────────
            //
            // <b>가장 깊이 박힌 폴리곤부터</b> 민다. 처음에는 "먼저 찾은 것"부터 밀었는데,
            // 이 지도의 육지 셋(말레이 반도·인도차이나 남부·아시아 본토)은 서로 <b>겹쳐 있다.</b>
            // 겹친 자리에서 A 밖으로 밀면 B 안으로 들어가고, B 밖으로 밀면 다시 A 안으로 들어가
            // <b>진동한다.</b> 실제로 훑은 자리 100개 중 34개가 육지에 남았고,
            // LandCheck가 그걸 잡았다. 깊은 쪽부터 밀면 매번 가장 큰 위반이 줄어든다.
            Vector3 moving = point;
            for (int guard = 0; guard < 32; guard++)
            {
                Polygon deepest = null;

                // <b>경계 위(깊이 0)도 민다.</b> 처음에는 깊이가 0보다 커야 밀었는데,
                // 꼭짓점은 자기 폴리곤의 경계라 깊이가 정확히 0이라서 그대로 남았다 —
                // 훑은 자리 100개 중 17개가 "깊이 0.000"으로 육지에 남았고 LandCheck가 잡았다.
                // 해안에 코를 정확히 대고 있는 것도 바다는 아니다.
                float worst = -0.0001f;

                foreach (Polygon polygon in polygons)
                {
                    float depth = SignedDepth(polygon, moving);
                    if (depth > worst)
                    {
                        worst = depth;
                        deepest = polygon;
                    }
                }

                if (deepest == null)
                {
                    return moving;
                }

                moving = PushOut(deepest, moving, clearance);
            }

            // ── 그래도 못 나가면 방사로 찾는다 ──────────────────────────
            //
            // 겹침이 복잡해 진동이 안 끝나는 자리가 있을 수 있다. 그때는 사방으로 뻗어
            // <b>가장 가까운 바다</b>를 고른다. 느리지만 이 자리는 드물고,
            // "조용히 육지에 남는" 것보다는 느린 편이 낫다.
            Vector3 nearest = moving;
            float nearestDistance = float.PositiveInfinity;

            for (int spoke = 0; spoke < 72; spoke++)
            {
                float angle = spoke * Mathf.PI * 2f / 72f;
                float dx = Mathf.Cos(angle);
                float dz = Mathf.Sin(angle);

                for (float reach = clearance; reach <= 2000f; reach *= 1.35f)
                {
                    var probe = new Vector3(point.x + dx * reach, point.y, point.z + dz * reach);
                    if (DepthAt(probe) >= 0f)
                    {
                        continue;
                    }

                    if (reach < nearestDistance)
                    {
                        nearestDistance = reach;
                        nearest = probe;
                    }

                    break;
                }
            }

            return nearest;
        }

        /// <summary>이 폴리곤 밖으로 가장 가깝게 내보낸다. 가장 얕은 변의 법선 방향이다.</summary>
        private static Vector3 PushOut(Polygon polygon, Vector3 point, float clearance)
        {
            List<Vector3> v = polygon.vertices;
            float shallowest = float.PositiveInfinity;
            Vector2 exit = Vector2.zero;

            for (int i = 0; i < v.Count; i++)
            {
                Vector3 vi = v[i];
                Vector3 vj = v[(i + 1) % v.Count];
                var edge = new Vector2(vj.x - vi.x, vj.z - vi.z);
                var normal = new Vector2(-edge.y, edge.x);
                float length = normal.magnitude;
                if (length < 1e-9f)
                {
                    continue;
                }

                // 반시계 감김에서 (-dy, dx)는 <b>안쪽</b>을 본다. SignedDepth가 같은 것을 쓰고
                // 안에서 양수를 내는 것이 그 증거다. 나가는 방향은 그 반대다.
                var unit = new Vector2(normal.x / length, normal.y / length);
                float inward = Vector2.Dot(unit, new Vector2(point.x - vi.x, point.z - vi.z));

                if (inward < shallowest)
                {
                    shallowest = inward;
                    exit = new Vector2(-unit.x, -unit.y);
                }
            }

            if (float.IsInfinity(shallowest))
            {
                return point;
            }

            // shallowest는 가장 가까운 변까지의 깊이(안이면 양수). 그만큼 나가고 여유를 더 준다.
            float push = shallowest + clearance;
            return new Vector3(point.x + exit.x * push, point.y, point.z + exit.y * push);
        }

        /// <summary>
        /// 배치가 볼록하고 반시계로 감겨 있는지. 틀리면 통과 거리가 통째로 거짓말이 된다.
        /// 어긋난 자리를 문장으로 내고, 맞으면 null이다.
        /// </summary>
        public static string Verify(Polygon polygon)
        {
            List<Vector3> v = polygon.vertices;
            if (v.Count < 3)
            {
                return $"{polygon.name}: 꼭짓점이 {v.Count}개다 — 셋은 있어야 한다";
            }

            for (int i = 0; i < v.Count; i++)
            {
                Vector3 a = v[i];
                Vector3 b = v[(i + 1) % v.Count];
                Vector3 c = v[(i + 2) % v.Count];
                float cross = (b.x - a.x) * (c.z - b.z) - (b.z - a.z) * (c.x - b.x);
                if (cross <= 0f)
                {
                    return $"{polygon.name}: 꼭짓점 {i + 2}번에서 볼록하지 않거나 " +
                           $"감김이 시계 방향이다 (외적 {cross:F0})";
                }
            }

            return null;
        }
    }
}
