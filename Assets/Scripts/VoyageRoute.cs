using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 출발 항구에서 도착 항구까지의 직선 항로. 거리·방향의 단일 출처 역할을 한다.
    /// 배와 항로 렌더러가 각자 좌표를 계산하면 값이 어긋날 수 있어 여기로 모았다.
    /// </summary>
    public class VoyageRoute : MonoBehaviour
    {
        public PortMarker origin;
        public PortMarker destination;

        [Tooltip("항로 선을 그릴 높이. 지도 평면(y=0)보다 살짝 위에 둬서 z-fighting을 피한다")]
        public float lineHeight = 0.05f;

        public Vector3 StartPoint => Flatten(origin.Position);

        public Vector3 EndPoint => Flatten(destination.Position);

        /// <summary>항로 전체 길이(unit).</summary>
        public float Distance => Vector3.Distance(StartPoint, EndPoint);

        /// <summary>출발 → 도착 방향의 단위 벡터.</summary>
        public Vector3 Direction
        {
            get
            {
                Vector3 delta = EndPoint - StartPoint;
                return delta.sqrMagnitude < 1e-10f ? Vector3.forward : delta.normalized;
            }
        }

        /// <summary>항로 시작점에서 distance만큼 나아간 지점.</summary>
        public Vector3 PointAtDistance(float distance)
        {
            return StartPoint + Direction * Mathf.Clamp(distance, 0f, Distance);
        }

        private Vector3 Flatten(Vector3 position)
        {
            return new Vector3(position.x, lineHeight, position.z);
        }
    }
}
