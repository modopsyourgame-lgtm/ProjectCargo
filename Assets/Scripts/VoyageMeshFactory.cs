using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 항구 마커 · 배 · 항로 선에 쓰이는 평면 메시를 코드로 생성한다.
    /// 모든 메시는 XZ 평면에 눕혀서(법선 +Y) 만들며, 탑다운 카메라가 위에서 내려다본다.
    /// 외부 모델 에셋을 쓰지 않으므로 명세의 unit 치수가 그대로 반영된다.
    /// </summary>
    public static class VoyageMeshFactory
    {
        /// <summary>속이 빈 원(링). outerDiameter는 외곽 지름, thickness는 선 굵기.</summary>
        public static Mesh CreateRing(float outerDiameter, float thickness, int segments = 96)
        {
            float outer = outerDiameter * 0.5f;
            float inner = Mathf.Max(0f, outer - thickness);

            var vertices = new List<Vector3>(segments * 2);
            var triangles = new List<int>(segments * 6);

            for (int i = 0; i < segments; i++)
            {
                float angle = i / (float)segments * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);
                vertices.Add(new Vector3(cos * outer, 0f, sin * outer));
                vertices.Add(new Vector3(cos * inner, 0f, sin * inner));
            }

            for (int i = 0; i < segments; i++)
            {
                int next = (i + 1) % segments;
                int outerCurrent = i * 2;
                int innerCurrent = i * 2 + 1;
                int outerNext = next * 2;
                int innerNext = next * 2 + 1;

                triangles.Add(outerCurrent); triangles.Add(outerNext); triangles.Add(innerNext);
                triangles.Add(outerCurrent); triangles.Add(innerNext); triangles.Add(innerCurrent);
            }

            var mesh = new Mesh { name = "PortRing" };
            Fill(mesh, vertices, triangles);
            return mesh;
        }

        /// <summary>채워진 원(디스크).</summary>
        public static Mesh CreateDisc(float diameter, int segments = 96)
        {
            float radius = diameter * 0.5f;

            var vertices = new List<Vector3>(segments + 1) { Vector3.zero };
            var triangles = new List<int>(segments * 3);

            for (int i = 0; i < segments; i++)
            {
                float angle = i / (float)segments * Mathf.PI * 2f;
                vertices.Add(new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius));
            }

            for (int i = 0; i < segments; i++)
            {
                int current = i + 1;
                int next = (i + 1) % segments + 1;
                triangles.Add(0); triangles.Add(current); triangles.Add(next);
            }

            var mesh = new Mesh { name = "PortDot" };
            Fill(mesh, vertices, triangles);
            return mesh;
        }

        /// <summary>
        /// 진행 방향(로컬 +Z)이 뾰족한 이등변 삼각형.
        /// 무게중심이 아니라 길이의 중점을 원점으로 잡아, 배 좌표가 항로 위 위치와 일치하게 한다.
        /// </summary>
        public static Mesh CreateTriangle(float length, float baseWidth)
        {
            float half = length * 0.5f;
            float halfWidth = baseWidth * 0.5f;

            var vertices = new List<Vector3>
            {
                new Vector3(0f, 0f, half),
                new Vector3(-halfWidth, 0f, -half),
                new Vector3(halfWidth, 0f, -half),
            };
            var triangles = new List<int> { 0, 1, 2 };

            var mesh = new Mesh { name = "Ship" };
            Fill(mesh, vertices, triangles);
            return mesh;
        }

        /// <summary>
        /// 볼록 폴리곤을 채운다. 꼭짓점 하나에서 부채꼴로 펼치면 끝이다 —
        /// 볼록이라 어느 꼭짓점에서 펼쳐도 삼각형이 폴리곤 밖으로 안 나간다.
        ///
        /// 좌표는 로컬이 아니라 <b>지도 절대 좌표</b>를 그대로 넣는다. 육지는 원과 달리
        /// 중심이라 할 자리가 없어서, 오브젝트를 원점에 두고 꼭짓점을 그대로 쓰는 쪽이
        /// 씬에 적힌 값과 화면에 보이는 것을 한 자리에 둔다.
        /// </summary>
        public static Mesh CreateConvexPolygon(IReadOnlyList<Vector3> corners, string name)
        {
            var vertices = new List<Vector3>(corners.Count);
            foreach (Vector3 corner in corners)
            {
                vertices.Add(new Vector3(corner.x, 0f, corner.z));
            }

            var triangles = new List<int>((corners.Count - 2) * 3);
            for (int i = 1; i < corners.Count - 1; i++)
            {
                triangles.Add(0); triangles.Add(i); triangles.Add(i + 1);
            }

            var mesh = new Mesh { name = name };
            Fill(mesh, vertices, triangles);
            return mesh;
        }

        /// <summary>선분 하나를 지정한 굵기의 사각형으로 추가한다.</summary>
        public static void AppendQuad(List<Vector3> vertices, List<int> triangles, Vector3 from, Vector3 to, float width)
        {
            Vector3 delta = to - from;
            float length = delta.magnitude;
            if (length < 1e-5f)
            {
                return;
            }

            Vector3 direction = delta / length;
            Vector3 side = new Vector3(-direction.z, 0f, direction.x) * (width * 0.5f);

            int baseIndex = vertices.Count;
            vertices.Add(from - side);
            vertices.Add(from + side);
            vertices.Add(to + side);
            vertices.Add(to - side);

            triangles.Add(baseIndex); triangles.Add(baseIndex + 1); triangles.Add(baseIndex + 2);
            triangles.Add(baseIndex); triangles.Add(baseIndex + 2); triangles.Add(baseIndex + 3);
        }

        /// <summary>
        /// 점선 구간을 추가한다. 대시 위상은 항로 시작점(거리 0) 기준으로 계산하므로,
        /// 배가 움직여 구간이 잘려도 점선이 제자리에 머무른다.
        /// </summary>
        public static void AppendDashes(
            List<Vector3> vertices,
            List<int> triangles,
            Vector3 origin,
            Vector3 direction,
            float startDistance,
            float endDistance,
            float dashLength,
            float gapLength,
            float width)
        {
            float period = dashLength + gapLength;
            if (period <= 0f || endDistance <= startDistance)
            {
                return;
            }

            int firstDash = Mathf.FloorToInt(startDistance / period);
            for (int i = firstDash; ; i++)
            {
                float dashStart = i * period;
                if (dashStart >= endDistance)
                {
                    break;
                }

                float from = Mathf.Max(dashStart, startDistance);
                float to = Mathf.Min(dashStart + dashLength, endDistance);
                if (to > from)
                {
                    AppendQuad(vertices, triangles, origin + direction * from, origin + direction * to, width);
                }
            }
        }

        /// <summary>
        /// 폴리라인의 [startDistance, endDistance] 구간을 사각형들로 채운다.
        /// 꺾이는 지점에서 잘라 구간마다 하나씩 만든다 — 직선 하나로 이으면 코너를 가로질러 버린다.
        /// </summary>
        public static void AppendPolylineQuads(
            List<Vector3> vertices,
            List<int> triangles,
            IReadOnlyList<Vector3> points,
            IReadOnlyList<float> cumulative,
            float startDistance,
            float endDistance,
            float width)
        {
            if (points.Count < 2 || endDistance <= startDistance)
            {
                return;
            }

            for (int i = 0; i < points.Count - 1; i++)
            {
                float segStart = cumulative[i];
                float segEnd = cumulative[i + 1];
                float length = segEnd - segStart;
                if (length <= 1e-6f)
                {
                    continue;
                }

                float from = Mathf.Max(segStart, startDistance);
                float to = Mathf.Min(segEnd, endDistance);
                if (to <= from)
                {
                    continue;
                }

                Vector3 a = Vector3.Lerp(points[i], points[i + 1], (from - segStart) / length);
                Vector3 b = Vector3.Lerp(points[i], points[i + 1], (to - segStart) / length);
                AppendQuad(vertices, triangles, a, b, width);
            }
        }

        /// <summary>
        /// 폴리라인 위에 점선을 놓는다.
        /// 대시 위상은 항로 시작점부터의 호 길이로 잡는다 — 꺾여도 주기가 이어진다.
        /// </summary>
        public static void AppendPolylineDashes(
            List<Vector3> vertices,
            List<int> triangles,
            IReadOnlyList<Vector3> points,
            IReadOnlyList<float> cumulative,
            float startDistance,
            float endDistance,
            float dashLength,
            float gapLength,
            float width)
        {
            float period = dashLength + gapLength;
            if (period <= 0f || endDistance <= startDistance)
            {
                return;
            }

            int firstDash = Mathf.FloorToInt(startDistance / period);
            for (int i = firstDash; ; i++)
            {
                float dashStart = i * period;
                if (dashStart >= endDistance)
                {
                    break;
                }

                float from = Mathf.Max(dashStart, startDistance);
                float to = Mathf.Min(dashStart + dashLength, endDistance);
                if (to > from)
                {
                    AppendPolylineQuads(vertices, triangles, points, cumulative, from, to, width);
                }
            }
        }

        /// <summary>메시 내용을 교체한다. 런타임에서 매 프레임 재사용할 수 있도록 Clear부터 한다.</summary>
        public static void Fill(Mesh mesh, List<Vector3> vertices, List<int> triangles)
        {
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
        }
    }
}
