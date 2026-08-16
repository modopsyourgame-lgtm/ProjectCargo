using System;
using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 항해 중 발생하는 이벤트의 알림 지점.
    ///
    /// 2단계에서 이벤트 시스템이 들어오면 RaiseEvent를 호출하기만 하면 된다.
    /// C# event 구독 대신 직접 참조로 시간 가속을 되돌리는 이유는,
    /// OnEnable이 돌지 않는 에디터 상태에서도 이 연결을 검증할 수 있어야 하기 때문이다.
    /// </summary>
    public class VoyageEventHub : MonoBehaviour
    {
        [Tooltip("이벤트가 나면 실시간(1x)으로 되돌릴 대상")]
        public TimeAccelerator timeAccelerator;

        /// <summary>이벤트 발생을 함께 듣고 싶은 쪽을 위한 구독 지점.</summary>
        public event Action<string> EventOccurred;

        /// <summary>
        /// 이벤트 발생을 알린다. 아직 이벤트 시스템이 없어 호출 지점이 비어 있고,
        /// 지금은 정박 도착에서만 한 번 호출해 연결이 살아 있는지 확인한다.
        /// </summary>
        public void RaiseEvent(string eventName)
        {
            Debug.Log($"[이벤트] {eventName}");

            if (timeAccelerator != null)
            {
                timeAccelerator.ReturnToRealtime(eventName);
            }

            EventOccurred?.Invoke(eventName);
        }
    }
}
