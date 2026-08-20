using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 출발 항구에서 도착 항구까지의 항로. 거리·방향의 단일 출처 역할을 한다.
    ///
    /// 경유점을 찍으면 꺾인 폴리라인이 되고, 하나도 없으면 두 항구를 잇는 직선이다.
    /// 배와 항로 렌더러가 각자 좌표를 계산하면 값이 어긋날 수 있어 여기로 모았다.
    ///
    /// 거리가 두 종류라는 점이 중요하다.
    ///   계약 거리 : 두 항구 사이 직선. 이송비의 근거라 우회해도 늘지 않는다.
    ///   항행 거리 : 실제로 지나갈 폴리라인 길이. 연료비·인건비의 근거다.
    /// 둘을 하나로 쓰면 우회할수록 수입이 늘어 "우회는 비용"이라는 의도가 뒤집힌다.
    /// </summary>
    public class VoyageRoute : MonoBehaviour
    {
        public PortMarker origin;
        public PortMarker destination;

        [Tooltip("항로 선을 그릴 높이. 지도 평면(y=0)보다 살짝 위에 둬서 z-fighting을 피한다")]
        public float lineHeight = 0.05f;

        [Tooltip("출발지와 도착지 사이를 거쳐 갈 지점들. 비어 있으면 직선이다")]
        public List<Vector3> waypoints = new List<Vector3>();

        // 매 프레임 HUD와 렌더러가 거리를 묻는다. 경유점이 바뀔 때만 다시 잰다.
        private readonly List<Vector3> points = new List<Vector3>();
        private readonly List<float> cumulative = new List<float>();
        private int cachedWaypointCount = -1;
        private int cachedPointCount = -1;
        private Vector3 cachedStart;
        private Vector3 cachedEnd;

        // 수동 조종 뒤 경유점을 다시 찍으면 항로는 항구가 아니라 배가 있는 자리에서 시작한다.
        private bool hasStartOverride;
        private Vector3 startOverride;

        public Vector3 StartPoint => hasStartOverride ? Flatten(startOverride) : Flatten(origin.Position);

        /// <summary>항로의 시작을 임의 지점으로 옮긴다. 계약 거리는 영향을 받지 않는다.</summary>
        public void SetStartOverride(Vector3 position)
        {
            hasStartOverride = true;
            startOverride = position;
            Invalidate();
        }

        public void ClearStartOverride()
        {
            hasStartOverride = false;
            Invalidate();
        }

        public bool HasStartOverride => hasStartOverride;

        public Vector3 EndPoint => Flatten(destination.Position);

        /// <summary>출발 → 경유점 → 도착 순서의 꼭짓점. 경유점이 없으면 두 개뿐이다.</summary>
        public IReadOnlyList<Vector3> Points
        {
            get
            {
                EnsureCache();
                return points;
            }
        }

        /// <summary>각 꼭짓점까지의 누적 거리. 렌더러가 구간을 자를 때 쓴다.</summary>
        public IReadOnlyList<float> CumulativeDistances
        {
            get
            {
                EnsureCache();
                return cumulative;
            }
        }

        /// <summary>실제로 지나갈 길이(unit). 연료비·인건비의 근거다.</summary>
        public float Distance
        {
            get
            {
                EnsureCache();
                return cumulative[cumulative.Count - 1];
            }
        }

        /// <summary>
        /// 두 항구 사이 직선 거리(unit). 이송비의 근거다.
        /// 시작점을 옮겨도, 우회해도 변하지 않는다 — 계약은 "두 항구를 잇는다"는 약속이다.
        /// </summary>
        public float ContractDistance => Vector3.Distance(Flatten(origin.Position), Flatten(destination.Position));

        /// <summary>우회로 늘어난 거리(unit). 0이면 직선으로 간다는 뜻이다.</summary>
        public float DetourDistance => Mathf.Max(0f, Distance - ContractDistance);

        /// <summary>꺾이는 구간 수. 경유점이 없으면 1이다.</summary>
        public int SegmentCount
        {
            get
            {
                EnsureCache();
                return points.Count - 1;
            }
        }

        /// <summary>출발 지점에서의 진행 방향. 경유점이 없으면 도착지를 곧장 가리킨다.</summary>
        public Vector3 Direction => DirectionAtDistance(0f);

        /// <summary>항로 시작점에서 distance만큼 나아간 지점.</summary>
        public Vector3 PointAtDistance(float distance)
        {
            EnsureCache();

            float total = cumulative[cumulative.Count - 1];
            float target = Mathf.Clamp(distance, 0f, total);

            int segment = FindSegment(target);
            float into = target - cumulative[segment];
            float length = cumulative[segment + 1] - cumulative[segment];

            // 길이가 0인 구간(경유점이 겹친 경우)에서 0으로 나누지 않는다.
            float t = length <= 1e-6f ? 0f : into / length;
            return Vector3.Lerp(points[segment], points[segment + 1], t);
        }

        /// <summary>그 지점에서의 진행 방향(단위 벡터).</summary>
        public Vector3 DirectionAtDistance(float distance)
        {
            EnsureCache();

            float total = cumulative[cumulative.Count - 1];
            int segment = FindSegment(Mathf.Clamp(distance, 0f, total));

            Vector3 delta = points[segment + 1] - points[segment];
            return delta.sqrMagnitude < 1e-10f ? Vector3.forward : delta.normalized;
        }

        /// <summary>경유점을 갈아 끼운다. 순서는 출발지에서 도착지 방향이다.</summary>
        public void SetWaypoints(IEnumerable<Vector3> newWaypoints)
        {
            waypoints.Clear();
            if (newWaypoints != null)
            {
                waypoints.AddRange(newWaypoints);
            }

            Invalidate();
        }

        public void ClearWaypoints()
        {
            waypoints.Clear();
            Invalidate();
        }

        /// <summary>캐시를 버린다. 경유점 목록을 직접 건드렸으면 이걸 불러야 한다.</summary>
        public void Invalidate()
        {
            cachedWaypointCount = -1;
        }

        /// <summary>distance가 속한 구간의 인덱스.</summary>
        private int FindSegment(float distance)
        {
            // 구간 수가 많지 않아 선형 탐색으로 충분하다.
            for (int i = 0; i < cumulative.Count - 2; i++)
            {
                if (distance < cumulative[i + 1])
                {
                    return i;
                }
            }

            return cumulative.Count - 2;
        }

        private void EnsureCache()
        {
            Vector3 start = StartPoint;
            Vector3 end = EndPoint;

            if (cachedWaypointCount == waypoints.Count
                && cachedStart == start && cachedEnd == end && cachedPointCount == points.Count)
            {
                return;
            }

            points.Clear();
            points.Add(start);
            foreach (Vector3 waypoint in waypoints)
            {
                points.Add(Flatten(waypoint));
            }
            points.Add(end);

            cumulative.Clear();
            cumulative.Add(0f);
            for (int i = 1; i < points.Count; i++)
            {
                cumulative.Add(cumulative[i - 1] + Vector3.Distance(points[i - 1], points[i]));
            }

            cachedWaypointCount = waypoints.Count;
            cachedPointCount = points.Count;
            cachedStart = start;
            cachedEnd = end;
        }

        private Vector3 Flatten(Vector3 position)
        {
            return new Vector3(position.x, lineHeight, position.z);
        }
    }
}
