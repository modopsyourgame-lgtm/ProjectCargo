using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 폭풍이 부는 구역. 위험 구역과 나란히 놓이지만 셈법이 다르다.
    ///
    /// 위험 구역은 "얼마나 지나느냐"가 조우 횟수를 늘린다. 폭풍은 횟수를 늘리지 않는다 —
    /// 이미 정해진 조우 중 이 구역 안에서 터지는 것이 해적 대신 폭풍이 될 뿐이다.
    /// 그래서 폭풍은 계약 시간을 늘리지 않고, 대신 "어느 쪽 위험을 고를 것인가"를 묻는다.
    ///
    /// 못하는 사람에게는 폭풍이 싸고(손상은 조작을 안 해도 상한이 있다)
    /// 잘하는 사람에게는 해적이 싸다(완벽히 막으면 0이다).
    /// 그래서 폭풍 구역을 지날지 피할지가 실력에 따라 갈린다.
    /// </summary>
    public class StormZone : MonoBehaviour
    {
        public VoyageRoute route;

        [Tooltip("폭풍 구역들. 위험 구역과 겹쳐도 된다 — 겹치면 둘 다 겪는다")]
        public List<DangerZone.Circle> circles = new List<DangerZone.Circle>();

        /// <summary>이 점이 폭풍 구역 안인지.</summary>
        public bool Contains(Vector3 point)
        {
            foreach (DangerZone.Circle circle in circles)
            {
                float dx = point.x - circle.center.x;
                float dz = point.z - circle.center.z;
                if (dx * dx + dz * dz <= circle.radius * circle.radius)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>항로 진행도 위치가 폭풍 구역 안인지. 발동 지점을 가르는 기준이다.</summary>
        public bool ContainsProgress(float progress)
        {
            if (route == null)
            {
                return false;
            }

            // 진행도는 목적지까지의 직선 거리로 재지만, 발동 지점의 위치는
            // 실제로 지나갈 항로 위에서 봐야 한다 — 우회하면 그 지점도 함께 옮겨간다.
            return Contains(route.PointAtDistance(route.Distance * Mathf.Clamp01(progress)));
        }

        /// <summary>지금 항로가 폭풍 구역 안을 지나는 거리 (km).</summary>
        public float InsideDistance => MeasureInside(route.Points);

        /// <summary>폴리라인이 폭풍 구역 안을 지나는 총 길이.</summary>
        public float MeasureInside(IReadOnlyList<Vector3> points)
        {
            float total = 0f;
            foreach (DangerZone.Circle circle in circles)
            {
                for (int i = 0; i < points.Count - 1; i++)
                {
                    total += DangerZone.SegmentInside(circle.center, circle.radius, points[i], points[i + 1]);
                }
            }

            return total;
        }

        /// <summary>항로가 폭풍을 아예 비켜 가는지.</summary>
        public bool Avoided => InsideDistance < 0.01f;

        /// <summary>
        /// 항로를 기준으로 구역을 배치한다. 위험 구역과 같은 방식이라 값을 나란히 읽을 수 있다.
        /// </summary>
        public void PlaceOnRoute(float[] fractions, float[] offsets, float[] radii, string[] names)
        {
            if (route == null)
            {
                return;
            }

            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            Vector3 axis = (end - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);
            float length = Vector3.Distance(start, end);

            circles.Clear();
            for (int i = 0; i < fractions.Length; i++)
            {
                Vector3 point = start + axis * (length * fractions[i]) + side * offsets[i];
                circles.Add(new DangerZone.Circle
                {
                    name = names != null && i < names.Length ? names[i] : $"폭풍 {i + 1}",
                    center = new Vector3(point.x, 0f, point.z),
                    radius = radii[i],
                });
            }
        }
    }
}
