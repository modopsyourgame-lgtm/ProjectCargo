using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 항로를 따라 일정 속도로 나아가는 배. 물리를 쓰지 않고 이동 거리 누적 + 좌표 보간으로만 처리한다.
    /// 진행도를 0~1 비율이 아니라 "누적 이동 거리(unit)"로 들고 있는 이유는,
    /// HUD의 남은 거리·예상 시간이 항로 길이와 무관하게 같은 식으로 나오게 하기 위해서다.
    /// </summary>
    public class ShipController : MonoBehaviour
    {
        public VoyageRoute route;
        public TimeAccelerator timeAccelerator;

        [Tooltip("정박 같은 사건을 알릴 곳. 이벤트 시스템이 들어오기 전까지 훅 검증용으로 쓴다")]
        public VoyageEventHub eventHub;

        [Tooltip("1x 기준 속도 (unit/초)")]
        public float baseSpeed = 1f;

        [Tooltip("배를 그릴 높이. 항로 선과 항구 마커보다 위에 둔다")]
        public float shipHeight = 0.2f;

        /// <summary>출발점부터 지금까지 나아간 거리(unit).</summary>
        public float TraveledDistance { get; private set; }

        /// <summary>도착해서 정박했는지 여부.</summary>
        public bool IsDocked { get; private set; }

        /// <summary>전투 중에는 항해가 멈춘다. 멈춘 동안에는 경과 시간도 쌓이지 않는다.</summary>
        public bool IsPaused { get; set; }

        /// <summary>출발 후 흐른 게임 시간(초). 배속이 반영된 값이다.</summary>
        public float ElapsedVoyageTime { get; private set; }

        public float RemainingDistance => Mathf.Max(0f, route.Distance - TraveledDistance);

        /// <summary>현재 배속이 반영된 실제 속도(unit/초). 정박하면 0.</summary>
        public float CurrentSpeed => IsDocked ? 0f : baseSpeed * Multiplier;

        /// <summary>현재 배속을 유지했을 때 도착까지 남은 실시간 초. 정박했으면 0.</summary>
        public float EstimatedSecondsRemaining
        {
            get
            {
                float speed = CurrentSpeed;
                return speed <= 0f ? 0f : RemainingDistance / speed;
            }
        }

        private float Multiplier => timeAccelerator != null ? timeAccelerator.Multiplier : 1f;

        private void Start()
        {
            ResetToStart();
        }

        private void Update()
        {
            Advance(Time.deltaTime);
        }

        /// <summary>배를 출발 항구에 되돌린다.</summary>
        public void ResetToStart()
        {
            TraveledDistance = 0f;
            IsDocked = false;
            IsPaused = false;
            ElapsedVoyageTime = 0f;

            transform.rotation = Quaternion.LookRotation(route.Direction, Vector3.up);
            ApplyPosition();

            Debug.Log($"[출항] {route.origin.portName} → {route.destination.portName} / " +
                      $"항로 {route.Distance:F1} unit / 1x 기준 {route.Distance / baseSpeed:F1}초");
        }

        /// <summary>
        /// 한 스텝 전진한다. Update와 분리해 둔 이유는 재생 없이도 항해 전체를 돌려
        /// 도착 시점과 소요 시간을 검증할 수 있게 하기 위해서다.
        /// </summary>
        public void Advance(float deltaTime)
        {
            if (IsDocked || IsPaused)
            {
                return;
            }

            float step = baseSpeed * Multiplier * deltaTime;
            TraveledDistance += step;
            ElapsedVoyageTime += deltaTime;

            if (TraveledDistance >= route.Distance)
            {
                TraveledDistance = route.Distance;
                IsDocked = true;
            }

            ApplyPosition();

            if (IsDocked)
            {
                Debug.Log($"[정박] {route.destination.portName} 도착 / " +
                          $"항해 {route.Distance:F1} unit / 실제 경과 {ElapsedVoyageTime:F1}초");

                if (eventHub != null)
                {
                    eventHub.RaiseEvent($"{route.destination.portName} 정박");
                }
            }
        }

        private void ApplyPosition()
        {
            Vector3 point = route.PointAtDistance(TraveledDistance);
            transform.position = new Vector3(point.x, shipHeight, point.z);
        }
    }
}
