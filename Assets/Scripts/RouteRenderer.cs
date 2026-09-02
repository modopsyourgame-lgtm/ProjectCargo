using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 항로를 두 개의 메시로 나눠 그린다.
    ///  - 지나온 구간: 배 뒤쪽, 실선
    ///  - 남은 구간: 배 앞쪽, 점선
    ///
    /// LineRenderer 대신 직접 메시를 만드는 이유는 점선 패턴의 대시/간격 길이를
    /// unit 단위로 정확히 지정해야 하기 때문이다. LineRenderer의 텍스처 반복으로는
    /// 명세의 "대시 2 unit / 간격 1.5 unit"을 보장할 수 없다.
    /// </summary>
    public class RouteRenderer : MonoBehaviour
    {
        public VoyageRoute route;
        public ShipController ship;

        public MeshFilter traveledFilter;
        public MeshFilter remainingFilter;

        [Tooltip("육지를 지나는 구간만 따로 그리는 곳. 없어도 동작한다")]
        public MeshFilter blockedFilter;

        [Tooltip("육지. 어느 구간이 걸리는지 여기서 본다")]
        public LandMass land;

        [Header("선 모양 (unit)")]
        public float lineWidth = 0.3f;
        public float dashLength = 2f;
        public float gapLength = 1.5f;

        private Mesh traveledMesh;
        private Mesh remainingMesh;
        private Mesh blockedMesh;

        private readonly List<Vector3> blockedPoints = new List<Vector3>();
        private readonly List<float> blockedCumulative = new List<float>();

        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<int> triangles = new List<int>();

        private void Awake()
        {
            // 에디터에서 미리보기로 구워둔 메시 에셋을 런타임에 덮어쓰면 에셋 파일이 변경되므로,
            // 재생 중에는 이 컴포넌트가 소유한 별도 메시로 갈아끼운다.
            traveledMesh = CreateRuntimeMesh("Route_Traveled", traveledFilter);
            remainingMesh = CreateRuntimeMesh("Route_Remaining", remainingFilter);

            if (blockedFilter != null)
            {
                blockedMesh = CreateRuntimeMesh("Route_Blocked", blockedFilter);
            }
        }

        private void OnDestroy()
        {
            if (traveledMesh != null) { Destroy(traveledMesh); }
            if (remainingMesh != null) { Destroy(remainingMesh); }
            if (blockedMesh != null) { Destroy(blockedMesh); }
        }

        // 배가 움직인 뒤의 좌표를 써야 선이 한 프레임 늦게 따라오지 않는다.
        private void LateUpdate()
        {
            Rebuild(ship.TraveledDistance);
        }

        private void Rebuild(float traveledDistance)
        {
            var points = route.Points;
            var cumulative = route.CumulativeDistances;
            float total = route.Distance;
            float traveled = Mathf.Clamp(traveledDistance, 0f, total);

            vertices.Clear();
            triangles.Clear();
            VoyageMeshFactory.AppendPolylineQuads(
                vertices, triangles, points, cumulative, 0f, traveled, lineWidth);
            VoyageMeshFactory.Fill(traveledMesh, vertices, triangles);

            vertices.Clear();
            triangles.Clear();
            VoyageMeshFactory.AppendPolylineDashes(
                vertices, triangles, points, cumulative, traveled, total,
                dashLength, gapLength, lineWidth);
            VoyageMeshFactory.Fill(remainingMesh, vertices, triangles);

            DrawBlocked(points);
        }

        /// <summary>
        /// 육지를 지나는 구간만 따로 그린다. <b>거부만 하면 어디가 걸리는지 모른다.</b>
        ///
        /// 새 화면을 짓지 않는다 — 이미 그리는 항로선에 구간 하나를 더 그릴 뿐이다.
        /// 끌고 있는 동안만 보인다. 놓으면 편집이 거부되어 항로가 되돌아가므로 곧 사라진다.
        /// </summary>
        private void DrawBlocked(IReadOnlyList<Vector3> points)
        {
            if (blockedMesh == null)
            {
                return;
            }

            vertices.Clear();
            triangles.Clear();

            if (land != null)
            {
                for (int i = 0; i < points.Count - 1; i++)
                {
                    if (land.UnionInside(points[i], points[i + 1]) <= 0.001f)
                    {
                        continue;
                    }

                    blockedPoints.Clear();
                    blockedCumulative.Clear();
                    blockedPoints.Add(points[i]);
                    blockedPoints.Add(points[i + 1]);
                    blockedCumulative.Add(0f);
                    blockedCumulative.Add(Vector3.Distance(points[i], points[i + 1]));

                    VoyageMeshFactory.AppendPolylineQuads(
                        vertices, triangles, blockedPoints, blockedCumulative,
                        0f, blockedCumulative[1], lineWidth * 1.6f);
                }
            }

            VoyageMeshFactory.Fill(blockedMesh, vertices, triangles);
        }

        private Mesh CreateRuntimeMesh(string meshName, MeshFilter filter)
        {
            var mesh = new Mesh { name = meshName };
            mesh.MarkDynamic();
            filter.sharedMesh = mesh;
            return mesh;
        }
    }
}
