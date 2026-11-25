using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 지도 위의 항구들. 계약이 어느 두 항구를 잇는지 고를 때 여기서 뽑는다.
    ///
    /// 좌표는 짐작하지 않고 실제 위경도에서 낸다. 항구 여섯 개를 눈대중으로 흩어 놓으면
    /// 거리 폭도 위치 관계도 임의값이 되고, 그 위에서 잡은 균형은 근거가 없다.
    ///
    /// 환산 기준은 이미 있던 두 항구(Singapore, Colombo)다. 그 둘은 한 자리도 움직이지 않는다 —
    /// 위험 구역·폭풍 구역의 배치가 그 두 점을 기준으로 잡혀 있고,
    /// 지금까지 잰 균형값이 전부 그 위에 서 있기 때문이다.
    /// </summary>
    public class PortRegistry : MonoBehaviour
    {
        [Tooltip("지도 위의 모든 항구. 빌더가 채운다")]
        public List<PortMarker> ports = new List<PortMarker>();

        /// <summary>항구 수.</summary>
        public int Count => ports.Count;

        /// <summary>이름으로 찾는다. 없으면 null.</summary>
        public PortMarker Find(string portName)
        {
            foreach (PortMarker port in ports)
            {
                if (port != null && port.portName == portName)
                {
                    return port;
                }
            }

            return null;
        }

        internal PortMarker FindNearest(Vector3 position)
        {
            PortMarker nearest = null;
            float shortest = float.PositiveInfinity;
            foreach (PortMarker port in ports)
            {
                if (port == null)
                {
                    continue;
                }

                Vector3 delta = port.Position - position;
                float distance = delta.x * delta.x + delta.z * delta.z;
                if (distance < shortest || (distance == shortest && nearest != null
                    && string.CompareOrdinal(port.portName, nearest.portName) < 0))
                {
                    shortest = distance;
                    nearest = port;
                }
            }

            return nearest;
        }

        /// <summary>두 항구 사이 직선 거리 (unit). 계약 거리의 근거가 되는 값이다.</summary>
        public float DistanceBetween(PortMarker from, PortMarker to)
        {
            if (from == null || to == null)
            {
                return 0f;
            }

            Vector3 a = new Vector3(from.Position.x, 0f, from.Position.z);
            Vector3 b = new Vector3(to.Position.x, 0f, to.Position.z);
            return Vector3.Distance(a, b);
        }
    }
}
