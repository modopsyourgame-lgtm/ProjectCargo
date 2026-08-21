using System.Collections.Generic;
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

        [Tooltip("수동 조종 중 방향을 가져올 곳. 바다 무대의 조타가 유일한 방향 주인이다")]
        [RuntimeBound("바다 무대의 조타는 다른 씬에 있다. SeaStageLoader.Bind가 채운다")]
        public ProjectCargo.Combat.CombatShipController helm;

        [Tooltip("목적지 항구에 이만큼 다가가면 정박한다 (unit). 항구 링 반경쯤이다")]
        public float dockRadius = 52.4f;

        /// <summary>수동 조종 중인지. 항로를 따르지 않고 뱃머리 방향으로 나아간다.</summary>
        public bool IsManual { get; private set; }

        /// <summary>출발 후 실제로 지나온 거리(unit). 되돌아간 만큼도 더해진다 — 연료는 그렇게 든다.</summary>
        public float TotalSailedDistance { get; private set; }

        /// <summary>
        /// 계약 진행도(0~1). 목적지까지 남은 직선 거리로 잰다.
        /// 직선 항로에서는 TraveledDistance / Distance와 정확히 같은 값이고,
        /// 수동으로 항로를 잃은 뒤에도 뜻이 유지된다.
        /// </summary>
        public float Progress
        {
            get
            {
                float total = route.ContractDistance;
                if (total <= 0f)
                {
                    return 0f;
                }

                Vector3 here = new Vector3(transform.position.x, 0f, transform.position.z);
                Vector3 goal = new Vector3(route.EndPoint.x, 0f, route.EndPoint.z);
                return Mathf.Clamp01(1f - Vector3.Distance(here, goal) / total);
            }
        }

        /// <summary>목적지까지의 직선 거리(unit).</summary>
        public float DistanceToDestination
        {
            get
            {
                Vector3 here = new Vector3(transform.position.x, 0f, transform.position.z);
                Vector3 goal = new Vector3(route.EndPoint.x, 0f, route.EndPoint.z);
                return Vector3.Distance(here, goal);
            }
        }

        /// <summary>출발 후 흐른 게임 시간(초). 배속이 반영된 값이다.</summary>
        public float ElapsedVoyageTime { get; private set; }

        /// <summary>남은 거리. 자동이면 항로를 따라, 수동이면 목적지까지의 직선이다.</summary>
        public float RemainingDistance => IsManual
            ? DistanceToDestination
            : Mathf.Max(0f, route.Distance - TraveledDistance);

        /// <summary>
        /// 배가 물을 가르는 속도(unit/초). 배속과 무관하다. 정박하면 0.
        ///
        /// 시간 가속은 시간이 빨리 흐르는 것이지 배가 빨라지는 게 아니다.
        /// 8x에서 "8.0 unit/s"라고 적으면 배가 여덟 배 빨라진 것처럼 읽힌다 —
        /// 빨라진 것은 시계이고, 그건 배속 표시(8x)가 이미 말하고 있다.
        /// </summary>
        public float CruiseSpeed => IsDocked ? 0f : baseSpeed;

        /// <summary>
        /// 배속이 반영된 지도 위 이동 속도(unit/초). 정박하면 0.
        /// 남은 시간처럼 "실제로 얼마나 기다리는가"를 셀 때만 쓴다.
        /// </summary>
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
            TotalSailedDistance = 0f;
            IsDocked = false;
            IsPaused = false;
            IsManual = false;
            ElapsedVoyageTime = 0f;
            route.ClearStartOverride();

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
            ElapsedVoyageTime += deltaTime;
            TotalSailedDistance += step;

            if (IsManual)
            {
                AdvanceManual(step);
            }
            else
            {
                TraveledDistance += step;

                if (TraveledDistance >= route.Distance)
                {
                    TraveledDistance = route.Distance;
                    IsDocked = true;
                }

                ApplyPosition();
            }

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

        /// <summary>
        /// 수동 조종. 항로를 따르지 않고 뱃머리 방향으로 나아간다.
        ///
        /// 방향은 바다 무대의 조타가 들고 있다. 방향 주인을 둘로 두면 3인칭에서 본 뱃머리와
        /// 지도 위 항적이 어긋난다 — 같은 배가 두 곳에 그려지는 구조라 특히 티가 난다.
        /// </summary>
        private void AdvanceManual(float step)
        {
            Vector3 heading = helm != null ? helm.transform.forward : transform.forward;
            heading.y = 0f;
            if (heading.sqrMagnitude < 1e-8f)
            {
                heading = transform.forward;
            }

            heading.Normalize();
            Vector3 position = transform.position + heading * step;
            transform.SetPositionAndRotation(
                new Vector3(position.x, shipHeight, position.z),
                Quaternion.LookRotation(heading, Vector3.up));

            // 항로가 없어도 정박은 살아 있어야 한다. 목적지에 다가가면 닿은 것으로 본다.
            if (DistanceToDestination <= dockRadius)
            {
                IsDocked = true;
            }
        }

        /// <summary>
        /// 새 항로의 출발점을 배가 지금 있는 자리로 옮긴다. 배는 움직이지 않는다.
        ///
        /// 자동 항행 중 위치는 ApplyPosition이 항로에서 되짚어 낸다 —
        /// PointAtDistance(TraveledDistance)다. 그래서 항로가 바뀌면 같은 누적 거리가
        /// 전혀 다른 좌표로 풀려 배가 순간이동한다. 경유점을 하나 찍었을 뿐인데
        /// 배가 항구 쪽으로 튀어 돌아가는 일이 실제로 그렇게 났다.
        ///
        /// 항로를 고칠 때마다 이걸 부르면 출발점이 곧 배의 자리이고 누적 거리가 0이라,
        /// 되짚은 좌표가 언제나 지금 좌표와 같아진다 — 항로가 배를 따라가지, 배가 튀지 않는다.
        /// 반드시 항로를 바꾼 그 호출 안에서 함께 불러야 한다. 사이에 프레임이 끼면 한 프레임 튄다.
        /// </summary>
        /// <returns>항로에서 뺀 지나온 경유점 수. 화면에 알릴 거리가 되는 값이다.</returns>
        public int RebaseRouteToShip()
        {
            int dropped = DropPassedWaypoints();
            route.SetStartOverride(transform.position);
            TraveledDistance = 0f;
            RebaseCount++;
            return dropped;
        }

        /// <summary>
        /// 항로를 배 자리에서 다시 이은 횟수.
        ///
        /// 누적 거리가 0으로 돌아가므로, 이 값이 바뀌면 그 전후의 진행도를 견줄 수 없다.
        /// 전투/폭풍 중 항해가 멈춰 있었는지 확인하는 로그가 이걸 보고 판단을 접는다.
        /// </summary>
        public int RebaseCount { get; private set; }

        /// <summary>
        /// 이미 돌아 나온 경유점을 항로에서 뺀다.
        ///
        /// 빼지 않으면 새 항로가 배 뒤의 점부터 다시 잇는다 — 30% 지점을 지나 60%까지 온 배가
        /// 경유점을 하나 더 찍는 순간 항로 첫 구간이 목적지 반대편을 가리켰다(내적 −1.000).
        /// 이미 치른 우회를 한 번 더 치르라는 뜻이라 항로로서 말이 되지 않는다.
        ///
        /// 지나왔는지는 누적 거리로 가른다. 좌표로 "뒤에 있는지"를 재면 항로가 크게 꺾인 구간에서
        /// 아직 돌지 않은 점까지 뒤로 판정된다 — 순서를 아는 건 거리뿐이다.
        /// 반드시 TraveledDistance를 0으로 만들기 전에 불러야 한다.
        /// </summary>
        private int DropPassedWaypoints()
        {
            if (route.waypoints.Count == 0 || TraveledDistance <= 0f)
            {
                return 0;
            }

            IReadOnlyList<float> cumulative = route.CumulativeDistances;

            // Points는 [출발점, 경유점…, 도착점]이라 경유점 j의 누적 거리는 cumulative[j + 1]이다.
            int passed = 0;
            while (passed < route.waypoints.Count
                   && passed + 1 < cumulative.Count
                   && cumulative[passed + 1] <= TraveledDistance)
            {
                passed++;
            }

            if (passed == 0)
            {
                return 0;
            }

            route.waypoints.RemoveRange(0, passed);
            route.Invalidate();

            Debug.Log($"[항로] 지나온 경유점 {passed}개 버림 / 남은 {route.waypoints.Count}개");
            return passed;
        }

        /// <summary>수동 조종으로 넘어가거나 자동으로 돌아온다. 항로 정리는 부르는 쪽 몫이다.</summary>
        public void SetManual(bool manual)
        {
            if (IsManual == manual)
            {
                return;
            }

            IsManual = manual;

            // 자동으로 돌아올 때는 지금 자리가 새 항로의 출발점이다.
            if (!manual)
            {
                TraveledDistance = 0f;
            }
        }

        private void ApplyPosition()
        {
            Vector3 point = route.PointAtDistance(TraveledDistance);
            transform.position = new Vector3(point.x, shipHeight, point.z);

            // 경유점에서 항로가 꺾이므로 방향도 매번 다시 잡는다.
            // 직선일 때는 늘 같은 값이라 기존과 동작이 같다.
            Vector3 heading = route.DirectionAtDistance(TraveledDistance);
            if (heading.sqrMagnitude > 1e-10f)
            {
                transform.rotation = Quaternion.LookRotation(heading, Vector3.up);
            }
        }
    }
}
