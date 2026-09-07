using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 3인칭 바다 무대에 <b>해안선</b>을 그린다. 배 주변에 육지가 있을 때만.
    ///
    /// ── 왜 필요한가 ────────────────────────────────────────────────
    ///
    /// 배는 이제 육지에 못 들어가고, 닿으면 해안을 따라 <b>미끄러진다.</b>
    /// 그런데 3인칭에 육지가 안 보여서 배가 저 혼자 옆으로 밀리는 것처럼 보였다 —
    /// 조작이 씹힌 것으로 읽힌다. 막는 방식으로 "경계에서 멈춤" 대신 미끄러짐을 고른 이유가
    /// "왜 안 가지가 남는다"였는데, 미끄러지는 이유가 화면에 없으면 같은 자리에 다시 선다.
    ///
    /// ── 그릴 것이 적다 ────────────────────────────────────────────
    ///
    /// 바다 평면은 8 km(무대 8,000 m)이고 지도 전체는 4,192 km다 — 무대가 덮는 몫은 0.19%다.
    /// 육지 폴리곤 변은 수백 km짜리 직선이라, 그 안에서는 <b>화면을 가로지르는 곧은 선 하나</b>다.
    /// 굽은 해안선을 그릴 일이 없다. 변이 모두 19개고 8 km 안에 걸리는 것은 보통 한둘이다.
    ///
    /// 배가 육지에서 멀면 <b>아무것도 안 그린다.</b> 평소에는 빈 메시다.
    ///
    /// ── 원래 목적은 달성됐다 (2026-09-07) ──────────────────────────
    ///
    /// 세운 이유는 "배가 미끄러질 때 왜 미끄러지는지 화면에 보이게"였다. 값으로 닿았다:
    /// <code>
    ///  색       Universal Render Pipeline/Unlit · _BaseColor 465A6E   (Lit 이라 새까맸다)
    ///  자리     지도 0.5 km → 배에서 수직 488.0 m · 선체 260 m 밖
    ///  방향     지도 배→해안과 방향 차 0.0도 · 거리 차 12.0 m (= 띠 두께의 절반)
    ///  나란히   해안을 따라 미끄러지는 59초 동안 화면 이동 0.0 m/초 (drift.log)
    ///  정지     지도 배가 멈추면 화면에서 0.00 m/프레임
    ///  범위     육지에서 396 km 면 조각 0개 · 정점 0개
    /// </code>
    ///
    /// <b>아는 상태로 남긴 것</b> — 해안을 <b>비껴</b> 지날 때는 초당 1,000 x sin(각도) m 로 흐른다.
    /// 그건 지도 배가 1x에서 1 km/초로 가기 때문이고 그리는 쪽으로는 못 고친다.
    /// 판정은 <b>나란히만</b> 붙잡는다. 뿌리는 두 곳에 적었다 —
    /// 두 속도가 143배인 것은 <see cref="MapToStage.MotionScale"/>(5-8),
    /// 무대에 움직임의 단서가 파도뿐인 것은 <c>SeaSurface.speed</c>(3-8).
    ///
    /// ── 구조를 다시 봤다 — 오픈월드 방식과 견줘서 (2026-09-07) ─────────
    ///
    /// 두 안을 값으로 견줬다. ㉠ "조각을 한 번 만들어 무대 세계에 두고 배만 지나가게",
    /// ㉡ "절대 좌표 + 부동 원점(floating origin)". 결론은 값 뒤에 있다.
    ///
    /// <b>배 기준 상대로 놓는 자리는 셋이다.</b> Rebuild() 안 — 지도 배 위치를 읽는 줄(shipAt),
    /// 홀더를 무대 배에 두는 줄, ToStage(점, shipAt) 로 (점 − 지도 배) × 1000 을 만드는 줄.
    /// 정점의 무대 좌표는 <c>무대배 + (해안점 − 지도배) × 1000</c> 이다.
    ///
    /// <b>카메라는 상대 위치만 본다.</b> 카메라 리그가 매 프레임 무대 배에서 자리를 다시 잡으므로,
    /// 어느 좌표계에 놓든 화면 픽셀은 <c>(해안점 − 지도배) × 1000</c> 로 같다 — 차이는 float
    /// 반올림뿐이다(아래 표). 흐름 1,000 × sin(각도) m/초는 지도 배가 해안에 대해 그 속도로
    /// 움직이는 데서 오고, 어느 구조에서도 남는다. 매 프레임 다시 만드는 것이 흐름의 원인이 아니다.
    ///
    /// <b>㉠ 한 번 만들어 두면</b> 무대 배(초당 8 m)와 지도 배(초당 1,000 m)가 992 m/초로 어긋난다 —
    /// 띠 두께 24 m 를 0.024초에, 선체 260 m 를 0.26초에, 무대 반경 4 km 를 4초에 넘는다.
    /// 되려면 무대 배가 지도 속도로 무대를 걸어야 하고, 그러면 ㉡의 정밀도 문제가 온다.
    /// 또 전투 중에는 지도 배가 멈추므로(<c>CombatSession</c>, IsPaused) 10분 전투에 무대 배가
    /// 최대 4.8 km 걸어 나가고, 전투가 끝나면 그 4.8 km 를 누가 무느냐가 생긴다.
    /// 지금 구조는 그 차이를 매 프레임 0으로 만든다 — 홀더가 무대 배에 있으니까.
    ///
    /// <b>㉡ 절대 좌표</b>는 육지 꼭짓점 z 최대 2,413 unit × 1000 = 2.41M m 까지 간다.
    /// <code>
    ///  |좌표| m        ULP m     배(275 m)에서 px   해안(500 m)에서 px
    ///  6,000          0.0005    0.002            0.001     ← 지금 (정점은 홀더 기준 ≤ 5,657 m)
    ///  28,800         0.002     0.007            0.004     ← 무대 배가 한 시간 걸어 나간 최대
    ///  1,000,000      0.0625    0.21             0.12
    ///  2,413,000      0.25      0.85             0.47      ← 절대 좌표, 지도 원점 그대로
    /// </code>
    /// 부동 원점이 함께 옮겨야 하는 것(무대 전수, 물리 없음): CargoShip(자식 포함) · Sea ·
    /// SeaSurface · Coastline · CombatCamera · 해적 보트 6 · Tracer 선분(0.08초). 저장된 월드 좌표는
    /// SeaSurface 파도 위상(월드 x·z로 계산 — 10 km 옮기면 파장 60/31/14 m 에서 40/16/9 m 튄다,
    /// 보정 항이 필요하다)과 Tracer 두 점뿐이다. 옮길 때 화면 점프는 float 잔차 ≤ ULP(옮기기 전 좌표),
    /// 10 km 문턱이면 1 mm. 옮기는 간격(문턱 10 km): 지도 속도 1× 10초 · 8× 1.25초 · 무대 속도 21분.
    ///
    /// <b>143배는 남는다.</b> 절대 좌표에서 배가 초당 1,000 m 로 가면 육지는 서 있고 배가 지나간다 —
    /// 카메라가 따라가므로 화면은 지금과 같다. 달라지는 것은 파도다. 월드 고정 파도(파장 60 m)를
    /// 1×에서 프레임당 0.28 파장, 8×에서 2.2 파장씩 지나쳐 흐름이 아니라 깜빡임이 된다
    /// (지금은 상대 속도 ≤ 15 m/초, 프레임당 0.004 파장). 두 속도 중 하나를 정하는 일(5-8)은
    /// 구조로 대신 못 한다.
    ///
    /// 지금 구조는 <b>원점을 매 프레임 배로 옮기는 부동 원점</b>이다. 다시 만드는 비용은 육지 변 19개
    /// 거리 검사와 조각 ≤ 몇 개(해안 500 m 에서 1개·정점 4개), 초당 60번 — 잴 만한 값이 안 나온다.
    /// 그래서 구조는 둔다.
    ///
    /// ── 왜 움직임의 자를 안 쓰는가 (2026-09-03) ────────────────────
    ///
    /// 한 번 <see cref="MapToStage.MotionScale"/>을 곱해 봤다. 두 세계의 시계가 다르니
    /// (지도 배 1 km/초 · 무대 배 7.2 m/초) 해안이 초당 1,000 m로 지나가는 것이 이상해 보였다.
    ///
    /// <b>그 걱정이 값에서 반박됐다.</b> 배가 해안과 나란히 미끄러진 40초 동안
    /// 띠는 <b>0 m/초</b>로 멈춰 있었다. 띠는 배와 해안 사이의 <b>수직</b> 거리로만 움직이므로,
    /// 해안 쪽으로 곧장 갈 때만 흐른다 (1,000 x sin(각도) m/초).
    ///
    /// <b>다만 이 측정은 정지 중 흐름을 설명하지 못한다.</b> 각도별로 배를 움직여 가며 쟀고,
    /// <b>속도 0인 경우를 안 쟀다.</b> 배가 안 움직이면 지도 오프셋도 안 변하니 띠는 멈춰야 하는데
    /// 화면에서는 움직였다 — 그건 다른 원인이고, 이 값들로는 못 짚는다.
    ///
    /// 그리고 곱해 보니 <b>띠가 배 안에 들어갔다.</b> 지도 500 m x 0.008 = 4 m 인데
    /// 선체가 260 m다. 그릴 수 있는 범위 4 km 전체가 32 m 안으로 눌렸다.
    ///
    /// 한 상수로 둘 다 못 맞춘다 — 렌더 거리와 지나가는 속도가 같은 배수로 정해지기 때문이다.
    /// 둘 중 <b>크기를 택했다.</b> 해안이 배 안에 그려지는 것은 명백한 오류로 보이지만,
    /// 해안이 빨리 지나가는 것은 "배가 빠르다"로 읽힌다.
    ///
    /// ── 크기의 자를 쓰면 범위가 저절로 맞는다 ──────────────────────
    ///
    /// 그릴 범위(<see cref="MapToStage.StageRadiusMapUnits"/> = 4 지도 unit)는
    /// 바다 평면 반경(4,000 m)을 크기의 자로 나눠 만든 값이다. 우연이 아니라 <b>같은 수</b>다.
    /// 그래서 배수 1일 때만 띠의 끝이 물의 끝과 정확히 겹친다.
    /// 다른 배수를 쓰면 띠가 물 한가운데서 끊기거나(작게) 물 밖으로 나간다(크게) —
    /// 실제로 되돌림 시험에서 6,019 m 가 나와 평면 밖이었다.
    ///
    /// ── 사본을 안 만든다 ──────────────────────────────────────────
    ///
    /// <see cref="MapToStage"/> 주석의 규칙 셋을 여기서 지킨다 —
    /// 매 프레임 <c>LandMass</c>와 배의 지도 좌표를 <b>읽고</b>, 폴리곤을 베끼지 않으며,
    /// 축척은 <c>MapToStage.MetresPerMapUnit</c> 한 자리에서만 온다.
    /// </summary>
    public class SeaCoastline : MonoBehaviour
    {
        [Tooltip("지도의 육지. 매 프레임 읽는다 — 사본을 만들지 않는다")]
        [ProjectCargo.RuntimeBound("지도가 다른 씬이라 빌드 때 연결할 수 없다. SeaStageLoader.Bind가 채운다")]
        public LandMass land;

        [Tooltip("지도의 배. 무대는 이 자리를 원점으로 삼는다")]
        [ProjectCargo.RuntimeBound("지도가 다른 씬이라 빌드 때 연결할 수 없다. SeaStageLoader.Bind가 채운다")]
        public ShipController voyageShip;

        [Tooltip("무대의 배. 띠를 여기에 매단다 — 이 배가 원점에서 걸어 나가기 때문이다")]
        [ProjectCargo.RuntimeBound("무대가 나중에 올라온다. SeaStageLoader.Bind가 채운다")]
        public CombatShipController stageShip;

        [Tooltip("해안선을 그릴 곳")]
        public MeshFilter coastFilter;

        [Tooltip("해안선 굵기 (m). 무대 좌표라 미터다")]
        public float lineWidth = 24f;

        [Tooltip("수면보다 살짝 위. 같은 높이면 어느 쪽이 보일지 정해지지 않는다")]
        public float height = 0.6f;

        /// <summary>지금 그린 해안선 조각 수. 검사가 본다.</summary>
        public int DrawnEdges { get; private set; }

        /// <summary>지금 배에서 가장 가까운 해안까지의 거리 (지도 단위). 육지가 멀면 무한대.</summary>
        public float NearestCoastMapUnits { get; private set; } = float.PositiveInfinity;

        /// <summary>
        /// 이번 프레임의 <b>움직임의 자</b>. <b>재기만 하고 안 곱한다</b> — 아래 주석을 보라.
        ///
        /// 그래도 재는 이유는, 두 세계의 시계가 얼마나 벌어져 있는지가 값으로 남아야
        /// 나중에 다시 볼 수 있기 때문이다. 1x에서 0.008쯤 나온다.
        /// </summary>
        public float MotionScale { get; private set; } = 1f;

        private Mesh coastMesh;
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<int> triangles = new List<int>();

        private void Awake()
        {
            EnsureMesh();
        }

        /// <summary>
        /// 그릴 메시를 마련한다. <b>Awake만으로는 모자라다</b> — 검사는 재생 없이 씬만 열고
        /// Rebuild를 직접 부르는데, 그때는 Awake가 안 돈다. 그래서 메시가 null이라
        /// Rebuild가 통째로 조용히 빠져나갔고, 판정이 "조각 0개"로 잡았다.
        /// </summary>
        private void EnsureMesh()
        {
            if (coastMesh != null)
            {
                return;
            }

            coastMesh = new Mesh { name = "SeaCoastline" };
            coastMesh.MarkDynamic();

            if (coastFilter != null)
            {
                coastFilter.sharedMesh = coastMesh;
            }
        }

        private void OnDestroy()
        {
            if (coastMesh != null)
            {
                Destroy(coastMesh);
            }
        }

        private void LateUpdate()
        {
            Rebuild();
        }

        /// <summary>다시 그린다. 재생 없이도 확인할 수 있게 분리했다.</summary>
        public void Rebuild()
        {
            EnsureMesh();

            vertices.Clear();
            triangles.Clear();
            DrawnEdges = 0;
            NearestCoastMapUnits = float.PositiveInfinity;

            if (coastMesh == null || land == null || voyageShip == null)
            {
                return;
            }

            // <b>높이를 지운다.</b> 지도는 평면이고 육지 꼭짓점은 y=0인데 배는 떠 있다.
            // 안 지우면 배 높이가 거리에 그대로 섞인다 — 실제로 해안 0.5 km 앞에 놓은 배가
            // 4.221 km로 나왔고(배 높이 4.19), 그래서 아무것도 안 그렸다.
            // SignedDepth가 x·z만 보는 것과 같은 자로 맞춘다.
            Vector3 shipAt = Flatten(voyageShip.transform.position);

            // <b>띠를 무대 배에 매단다.</b> 예전에는 홀더가 무대 원점에 박혀 있었다.
            // 정점은 배 기준 상대 좌표인데 홀더가 원점에 있으니, 무대 배가 원점에서
            // 걸어 나가는 만큼 띠가 뒤로 흘렀다 — 40초에 (-180,114) 까지 갔고
            // 띠는 그동안 0 m 움직였다. 부호가 뒤집힌 게 아니라 닻이 틀렸다.
            //
            // 자리만 따라간다. 회전은 안 따라간다 — 해안이 배를 따라 도는 것은 틀렸다.
            if (stageShip != null)
            {
                transform.position = stageShip.transform.position;
                transform.rotation = Quaternion.identity;
            }

            // <b>움직임의 자를 재기는 한다. 쓰지는 않는다.</b> 왜 안 쓰는지는 아래에.
            //
            // 지도 배가 멈춰 있으면(정박) CurrentSpeed 가 0이라 비율이 뜻을 잃는다.
            // 그때는 설정된 순항 속도(baseSpeed)로 갈음한다 — 상수를 박지 않으려는 것이다.
            float mapPerSecond = voyageShip.CurrentSpeed > 0.001f
                ? voyageShip.CurrentSpeed : voyageShip.baseSpeed;
            float stagePerSecond = stageShip != null ? stageShip.maxSpeed : 0f;
            MotionScale = MapToStage.MotionScale(
                mapPerSecond * MapToStage.MetresPerMapUnit, stagePerSecond);

            // 그릴 범위는 크기의 자로 정한다. 무대 평면이 덮는 실제 거리이기 때문이다.
            float reach = MapToStage.StageRadiusMapUnits;

            foreach (LandMass.Polygon polygon in land.polygons)
            {
                List<Vector3> corners = polygon.vertices;
                for (int i = 0; i < corners.Count; i++)
                {
                    Vector3 from = corners[i];
                    Vector3 to = corners[(i + 1) % corners.Count];

                    float distance = DistanceToSegment(shipAt, from, to);
                    if (distance < NearestCoastMapUnits)
                    {
                        NearestCoastMapUnits = distance;
                    }

                    if (distance > reach)
                    {
                        continue;
                    }

                    // 무대 안에 드는 몫만 잘라 그린다. 변 전체를 넘기면 수백 km짜리 사각형이 된다.
                    Clip(from, to, shipAt, reach, out Vector3 clippedFrom, out Vector3 clippedTo);

                    // <b>크기의 자를 쓴다</b> (배수 1). 움직임의 자는 재기만 하고 안 곱한다.
                    // 이유는 클래스 주석 "왜 움직임의 자를 안 쓰는가"에 값과 함께 적었다.
                    VoyageMeshFactory.AppendQuad(
                        vertices, triangles,
                        MapToStage.ToStage(clippedFrom, shipAt, 1f, height),
                        MapToStage.ToStage(clippedTo, shipAt, 1f, height),
                        lineWidth);

                    DrawnEdges++;
                }
            }

            coastMesh.Clear();
            if (vertices.Count > 0)
            {
                coastMesh.SetVertices(vertices);
                coastMesh.SetTriangles(triangles, 0);
                coastMesh.RecalculateBounds();
            }
        }

        /// <summary>
        /// 정사각 평면에서 반경 대비 반대각선의 비. 물 끝까지 자르는 데 쓴다.
        ///
        /// 평면이 8x8 km 라 반경은 4,000 m 지만 대각선 쪽 물 끝은 5,657 m 다.
        /// 반경으로 자르면 대각선 방향에서 띠가 물 위에서 끊기고,
        /// 이보다 크게 자르면 물 밖 허공에 띠가 뜬다.
        ///
        /// ── [6-4] 이건 어림이다. 오려내기로 바꿀 자리 ──────────────
        ///
        /// √2 는 <b>가장 먼 물 끝</b>에 맞춘 값이라, 대각선이 아닌 방향에서는 남는다.
        /// 지금 실제로 <b>정점이 물 밖 23 m</b>에 있다 — 측정 5,680.0 m 대 물 끝 5,657 m.
        /// 판정은 띠 두께(24 m)만큼 봐주고 있어 통과한다.
        ///
        /// 정확히 하려면 길이로 자르지 말고 <b>띠 사각형을 무대 정사각형에 대고 오려내야</b> 한다
        /// (Sutherland–Hodgman). 버퍼 둘을 번갈아 쓰며 네 변으로 차례로 자르는 방식이다.
        /// 그러면 정점이 물 밖으로 나갈 수 없어 √2 어림 자체가 없어지고,
        /// 이 상수는 <b>자르는 데</b>가 아니라 <b>정점 범위를 검사하는 데</b>만 남는다.
        ///
        /// 지금 안 하는 이유 — 화면에서 틀린 셋(색·닻·흐름) 중 어느 것도 이것이 아니다.
        /// 23 m 는 8 km 평면에서 0.3% 다. 고칠 때는 "정점이 물 끝에서 정확히 끝나는가"를
        /// 값으로 함께 낼 것.
        /// </summary>
        public static readonly float PlaneHalfDiagonal = Mathf.Sqrt(2f);

        /// <summary>높이를 지운다. 지도는 평면이라 y는 거리에 들어가면 안 된다.</summary>
        public static Vector3 Flatten(Vector3 point) => new Vector3(point.x, 0f, point.z);

        /// <summary>선분에서 점까지의 거리 (지도 단위). 평면에서 잰다.</summary>
        public static float DistanceToSegment(Vector3 point, Vector3 from, Vector3 to)
        {
            point = Flatten(point);
            from = Flatten(from);
            to = Flatten(to);

            Vector3 span = to - from;
            float length2 = span.sqrMagnitude;
            if (length2 <= 1e-9f)
            {
                return Vector3.Distance(point, from);
            }

            float t = Mathf.Clamp01(Vector3.Dot(point - from, span) / length2);
            return Vector3.Distance(point, from + span * t);
        }

        /// <summary>변을 배 주변 사각 범위 안으로 자른다. 넉넉히 잘라도 화면 밖은 안 보인다.</summary>
        private static void Clip(
            Vector3 from, Vector3 to, Vector3 centre, float reach,
            out Vector3 clippedFrom, out Vector3 clippedTo)
        {
            // 가장 가까운 자리를 가운데로 두고 좌우로 reach만큼만 남긴다.
            Vector3 span = to - from;
            float length = span.magnitude;

            if (length <= 1e-6f)
            {
                clippedFrom = from;
                clippedTo = to;
                return;
            }

            Vector3 unit = span / length;
            float middle = Mathf.Clamp(Vector3.Dot(centre - from, unit), 0f, length);

            // <b>물 끝까지만 자른다.</b> 예전에는 반경의 1.5배(6 km)로 잘라서 정점이 6,021 m 까지
            // 나갔다 — 평면은 반경 4,000 m 라 그 띠는 물 밖 허공에 떠 있었다.
            // 넓힌 판정이 잡았다("띠가 무대 평면 안에 있다").
            //
            // 반경이 아니라 <b>반대각선</b>으로 자른다. 평면이 정사각형이라 대각선 쪽 물 끝은
            // 반경의 √2배(5,657 m)다. 반경으로 자르면 대각선 방향에서 띠가 물 한가운데서 끊긴다.
            float half = reach * PlaneHalfDiagonal;

            clippedFrom = from + unit * Mathf.Max(0f, middle - half);
            clippedTo = from + unit * Mathf.Min(length, middle + half);
        }
    }
}
