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
        /// 이번 프레임에 쓴 <b>움직임의 자</b>. 검사가 본다.
        ///
        /// 1이면 크기의 자만 쓴 것이다 — 두 속도 중 하나가 0이라 비율이 뜻을 잃은 경우.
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

            // <b>움직임의 자를 여기서 정한다.</b> 크기의 자만 쓰면 해안이 초당 1,000 m로
            // 지나가는데 화면의 배는 초당 7.2 m로 간다. 이유는 MapToStage.MotionScale 주석에.
            //
            // 지도 배가 멈춰 있으면(정박) CurrentSpeed 가 0이라 비율이 뜻을 잃는다.
            // 그때는 설정된 순항 속도(baseSpeed)로 갈음한다 — 상수를 박지 않으려는 것이다.
            float mapPerSecond = voyageShip.CurrentSpeed > 0.001f
                ? voyageShip.CurrentSpeed : voyageShip.baseSpeed;
            float stagePerSecond = stageShip != null ? stageShip.maxSpeed : 0f;
            MotionScale = MapToStage.MotionScale(
                mapPerSecond * MapToStage.MetresPerMapUnit, stagePerSecond);

            // 그릴 범위는 <b>크기의 자</b>로 정한다. 무대 평면이 덮는 실제 거리이기 때문이다.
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

                    VoyageMeshFactory.AppendQuad(
                        vertices, triangles,
                        MapToStage.ToStage(clippedFrom, shipAt, MotionScale, height),
                        MapToStage.ToStage(clippedTo, shipAt, MotionScale, height),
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
            float half = reach * 1.5f;

            clippedFrom = from + unit * Mathf.Max(0f, middle - half);
            clippedTo = from + unit * Mathf.Min(length, middle + half);
        }
    }
}
