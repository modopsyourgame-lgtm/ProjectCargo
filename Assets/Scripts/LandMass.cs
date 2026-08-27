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
        public float MeasureInside(IReadOnlyList<Vector3> points)
        {
            EnsureBounds();

            float total = 0f;
            for (int i = 0; i < points.Count - 1; i++)
            {
                total += UnionInside(points[i], points[i + 1]);
            }

            return total;
        }

        /// <summary>선분 하나가 모든 육지의 합집합 안에 있는 길이.</summary>
        public float UnionInside(Vector3 from, Vector3 to)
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
                if (BoundingCirclePrefilter
                    && !DangerZone.SegmentSpan(
                        boundCentres[i], boundRadii[i], from, to, out Vector2 _))
                {
                    continue;
                }

                if (SegmentSpan(polygons[i], from, to, out Vector2 span))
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
        public static bool SegmentSpan(Polygon polygon, Vector3 from, Vector3 to, out Vector2 span)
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
                float numerator = Vector2.Dot(normal, new Vector2(a.x - vi.x, a.y - vi.z));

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
