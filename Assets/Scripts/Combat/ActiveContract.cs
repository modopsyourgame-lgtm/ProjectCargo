using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 지금 수행 중인 계약. 항로와 수지가 여기서 읽는다.
    ///
    /// 계약을 담는 그릇이 따로 있는 이유는 Unity가 [Serializable] 클래스를 참조가 아니라 값으로
    /// 직렬화하기 때문이다. 수지와 흐름과 항로가 각자 Contract를 필드로 들면 셋이 서로 다른
    /// 사본을 보게 된다 — 하나가 계약을 바꿔도 나머지 둘은 옛 계약을 그대로 든다.
    ///
    /// 계약을 목록에서 고르는 일은 5-2c 이후다. 지금은 계약이 하나뿐이라
    /// 다음 계약을 같은 항로의 반대 방향으로 둔다.
    /// </summary>
    public class ActiveContract : MonoBehaviour
    {
        [Tooltip("지금 계약")]
        public Contract current = new Contract();

        /// <summary>이송비 배수. 계약이 없을 수 없는 자리지만, 그릇이 비면 거리 기준액 그대로다.</summary>
        public float ShippingMultiplier => current != null ? current.shippingMultiplier : 1f;

        /// <summary>약탈 1회당 손실.</summary>
        public float RaidLossPerEvent => current != null ? current.raidLossPerEvent : 0f;

        /// <summary>화면과 로그에 적을 한 줄.</summary>
        public string Label =>
            $"{(current.origin != null ? current.origin.portName : "?")} → " +
            $"{(current.destination != null ? current.destination.portName : "?")} · " +
            $"{current.cargoName}";

        /// <summary>계약을 갈아 끼운다. 다섯 개가 한꺼번에 바뀐다 — 셋만 바꾸면 조건이 어긋난다.</summary>
        public void Set(PortMarker origin, PortMarker destination,
                        string cargoName, float shippingMultiplier, float raidLossPerEvent)
        {
            current.origin = origin;
            current.destination = destination;
            current.cargoName = cargoName;
            current.shippingMultiplier = shippingMultiplier;
            current.raidLossPerEvent = raidLossPerEvent;
        }

        /// <summary>방향을 뒤집는다. 계약을 고르는 화면이 없는 동안의 다음 일감이다.</summary>
        public void Reverse()
        {
            PortMarker origin = current.origin;
            current.origin = current.destination;
            current.destination = origin;
        }

        /// <summary>
        /// 계약을 항로에 반영한다. 계약이 주인이고 항로는 그 기하를 받는 쪽이다.
        /// 둘을 각자 고치면 "계약은 Colombo행인데 배는 Singapore로 간다"가 생긴다.
        /// </summary>
        public void ApplyToRoute(VoyageRoute route)
        {
            if (route == null || current.origin == null || current.destination == null)
            {
                return;
            }

            route.origin = current.origin;
            route.destination = current.destination;
            route.Invalidate();
        }
    }
}
