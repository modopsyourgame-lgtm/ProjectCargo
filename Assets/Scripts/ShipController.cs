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

        [Header("자동 항해 조타")]
        [Tooltip("앞을 내다볼 거리를 선회 반경의 몇 배로 잡을지. 짧으면 코너에서 흔들리고 길면 지름길로 샌다")]
        public float lookaheadRadii = 2f;

        [Tooltip("이만큼 벗어나면 타를 끝까지 잡는다 (도)")]
        public float fullRudderAngle = 25f;

        /// <summary>
        /// 지금 속도로 타를 끝까지 잡았을 때의 선회 반경 (unit).
        ///
        /// 속도와 선회 각속도가 둘 다 배속에 비례하므로 이 값은 배속과 무관하다 —
        /// 같은 코너는 1x에서 보든 8x로 넘기든 같은 거리를 먹는다.
        /// </summary>
        public float TurningRadius
        {
            get
            {
                float turnRate = helm != null ? helm.maxTurnRate : 3f;
                return turnRate <= 0f ? 0f : baseSpeed / (turnRate * Mathf.Deg2Rad);
            }
        }

        /// <summary>자동 항해가 겨누는 앞선 지점까지의 거리 (unit).</summary>
        public float LookaheadDistance => Mathf.Max(1f, TurningRadius * lookaheadRadii);

        /// <summary>수동 조종 중인지. 항로를 따르지 않고 뱃머리 방향으로 나아간다.</summary>
        public bool IsManual { get; private set; }

        [Tooltip("육지. 배가 못 들어가게 막는다 — 없으면 관통한다")]
        public LandMass land;

        [Tooltip("지도 경계를 읽을 곳. 경유점 편집과 같은 값을 써야 한다")]
        public TopDownCameraController mapController;

        /// <summary>
        /// 지도 반경 (km). <b>씬에서 읽는다.</b>
        ///
        /// 처음에는 여기 2096을 박아 뒀다. RouteEditor는 같은 값을 mapController에서 읽는데
        /// 이쪽만 사본을 든 것이다 — 이 덩어리에서 <b>여섯 번째</b>로 같은 모양이었고,
        /// LandCheck가 "배와 경유점이 같은 자를 쓴다"에서 어긋난 자리 2개로 잡아냈다.
        ///
        /// 어긋나면 무슨 일이 생기나 — 배는 못 가는데 경유점은 찍히면 그리지 못하는 항로를
        /// 배가 따라가게 되고, 반대면 갈 수 있는 자리에 점을 못 찍는다.
        /// </summary>
        public float MapHalfSize =>
            mapController != null ? mapController.mapHalfSize : float.PositiveInfinity;

        /// <summary>
        /// 한 걸음 뒤의 자리를 <b>바다 안으로</b> 되민다. 육지든 지도 밖이든 같은 자리에서 막는다.
        ///
        /// 막는 방식은 <b>미끄러짐</b>이다 — 벽에 코를 박고 멈추는 대신 해안을 따라 스친다.
        /// 되미는 방향이 그 변의 법선이라 움직임의 법선 성분만 지워지고 접선 성분은 남는다.
        /// 걸음이 작으면 그게 정확히 벽을 따라 미끄러지는 것이다.
        ///
        /// 왜 이제 와서 막는가 — 5-5 전에는 런타임 코드 어디에도 육지를 보는 자리가 없었다.
        /// 배는 반도를 그냥 지났고, 균형은 전부 "육지를 못 지난다"를 깔고 잰 값이었다.
        /// 검사가 재는 세계와 플레이어가 사는 세계가 달랐다.
        ///
        /// 지도 경계를 같이 두는 이유 — 둘 다 "갈 수 없는 곳"이고 막는 방식이 같다.
        /// 따로 두면 한쪽만 고쳐지는 자리가 하나 더 생긴다.
        /// </summary>
        public Vector3 KeepAtSea(Vector3 position)
        {
            float x = Mathf.Clamp(position.x, -MapHalfSize, MapHalfSize);
            float z = Mathf.Clamp(position.z, -MapHalfSize, MapHalfSize);
            var clamped = new Vector3(x, position.y, z);

            return land != null ? land.PushToSea(clamped) : clamped;
        }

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
        /// 배가 물을 가르는 속도(unit/초). 배속과 무관하다. 정박·일시정지·조타 정지이면 0.
        ///
        /// 시간 가속은 시간이 빨리 흐르는 것이지 배가 빨라지는 게 아니다.
        /// 8x에서 "8.0 unit/s"라고 적으면 배가 여덟 배 빨라진 것처럼 읽힌다 —
        /// 빨라진 것은 시계이고, 그건 배속 표시(8x)가 이미 말하고 있다.
        /// </summary>
        public float CruiseSpeed => IsDocked || IsPaused || IsHelmStopped ? 0f : baseSpeed;

        /// <summary>
        /// 배속이 반영된 지도 위 이동 속도(unit/초). 정지 조건은 선속과 같다.
        /// 남은 시간처럼 "실제로 얼마나 기다리는가"를 셀 때만 쓴다.
        /// </summary>
        public float CurrentSpeed => CruiseSpeed * Multiplier;

        // 정지 명령 뒤 감속이 끝났을 때만 지도도 멈춘다. 양의 순항 속도와 배속은 유지한다.
        // 무대만 0 m/s인데 지도는 1 km/s로 계속 움직여 해안선이 흐르던 원인이었다.
        //
        // 조타가 <b>물린 뒤의</b> 0만 정지로 본다 (IsEngaged). 초기화도 안 된 조타는 값이 같아도
        // 정지가 아니다 — 배치에서 Start 가 안 돌아 조타가 0인 채 남고, 그걸 정지로 읽어
        // 지도 배가 얼어붙은 채 계약이 3,600초 상한에 닿았다 (ae33ac8, 2026-09-07 ~ 09-09).
        private bool IsHelmStopped =>
            helm != null && helm.IsEngaged && helm.CurrentSpeed <= 0f && helm.TargetSpeed <= 0f;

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

            if (helm != null)
            {
                helm.HeadingDrivenExternally = false;
            }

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
                // 멈춘 동안에는 조타를 돌려주지 않는다. 잡아 둔 채로 두면 전투 중에 타가 얼어붙는다.
                if (helm != null)
                {
                    helm.HeadingDrivenExternally = false;
                }

                return;
            }

            float step = CurrentSpeed * deltaTime;
            ElapsedVoyageTime += deltaTime;

            if (step <= 0f)
            {
                if (helm != null)
                {
                    helm.HeadingDrivenExternally = !IsManual;
                    if (!IsManual)
                    {
                        // 정지 중 항로를 겨누며 제자리 선회하면 카메라와 해안선도 돌아 보인다.
                        // 자동 조타는 타를 중앙으로 돌리되 뱃머리를 돌리지 않는다.
                        helm.SetRudderInput(0f);
                        helm.AdvanceRudder(deltaTime * Multiplier);
                    }
                }

                return;
            }

            // ── 두 거리를 가른다 ────────────────────────────────────────
            //
            // <b>TraveledDistance</b>는 <b>항로 위 진행</b>이다. 남은 거리·조우 눈금·폭풍·
            // 전투 복귀·항로 그리기가 전부 이걸 본다. 항로를 기준으로 세는 값이라
            // 배가 옆으로 밀려도 늘면 안 된다.
            //
            // <b>TotalSailedDistance</b>는 <b>실제로 지나간 거리</b>다. 연료와 운항비가 이걸 본다.
            //
            // 예전에는 뒤엣것을 <b>걸음 크기</b>로 셌다. 그런데 배가 육지에 되밀리면 실제 이동이
            // 한 걸음보다 <b>커진다</b> — PushToSea가 배를 밖으로 밀어내기 때문이다.
            // 그래서 연료를 실제보다 <b>덜</b> 물렸다: 해안을 긁으며 가면 최대 13.6%,
            // 계약 하나에 $2,597까지 덜 냈다. 이제 실제 변위로 센다.
            //
            // 육지에 안 닿는 항로에서는 되밀림이 없어 두 셈이 같다(측정 +0.00%).
            // 그래서 균형값은 안 움직인다 — SceneDefaultsCheck가 그걸 판정으로 잡는다.
            Vector3 before = transform.position;

            if (IsManual)
            {
                AdvanceManual(step);
            }
            else
            {
                AdvanceAuto(step, deltaTime * Multiplier);
            }

            TotalSailedDistance += Vector3.Distance(before, transform.position);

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
        /// 자동 항해. 항로를 겨누되 방향은 조타를 거쳐 바뀐다.
        ///
        /// 전에는 항로에서 되짚은 좌표에 배를 놓고 뱃머리만 항로 방향으로 갈아 끼웠다.
        /// 그러면 경유점에서 배가 도는 게 아니라 순간회전한다 — 아무리 급하게 꺾어도 그대로 따라가서,
        /// 물리적으로 불가능한 각도의 V자 탈출이 공짜가 됐다.
        ///
        /// 이제는 앞선 지점을 겨눠 타를 잡고, 도는 데 시간이 걸린다. 급하게 꺾으면 크게 돌게 되고
        /// 그만큼 거리와 연료가 더 든다 — "이 각도로 꺾이나?"가 항로를 그릴 때의 판단으로 들어온다.
        ///
        /// 직선 항로에서는 오차가 0이라 타가 중앙에 머물고 진척도 step 그대로다. 기존과 같은 값이 나온다.
        /// </summary>
        /// <returns>
        /// 항로 위로 나아간 거리. <b>연료는 이 값으로 안 센다</b> —
        /// 연료는 Advance가 실제 변위로 따로 센다. 되밀림이 여기 안 잡히기 때문이다.
        /// </returns>
        private float AdvanceAuto(float step, float gameSeconds)
        {
            SteerTowardsRoute(gameSeconds);

            Vector3 forward = Flatten(transform.forward);

            // 항로 진척은 항로 방향 성분만 센다. 크게 돌면 진척이 느려지는데,
            // 지나간 거리(TotalSailedDistance)는 그대로 늘어난다 — 그 차이가 곧 추가 연료다.
            Vector3 routeDirection = Flatten(route.DirectionAtDistance(TraveledDistance));
            float projection = Mathf.Max(0f, Vector3.Dot(forward, routeDirection));

            // 마지막 한 걸음이 항로 끝을 넘지 않게 자른다. 넘어간 만큼 도착 좌표가 어긋난다 —
            // 전에는 좌표를 항로에서 되짚어 냈기에 없던 오차다.
            float remainingRoute = Mathf.Max(0f, route.Distance - TraveledDistance);
            if (projection > 1e-4f && step * projection > remainingRoute)
            {
                step = remainingRoute / projection;
            }

            // 자동도 육지와 지도 밖에서 막는다. <b>수동만 막으면 구멍이 남는다</b> —
            // 처음에 AdvanceManual에만 넣었더니 자동 항행이 그대로 관통했고,
            // 표류 측정에서 "배 자취가 지나는 육지 81.8 km"로 드러났다.
            Vector3 position = KeepAtSea(transform.position + forward * step);
            transform.position = new Vector3(position.x, shipHeight, position.z);
            TraveledDistance = Mathf.Min(route.Distance, TraveledDistance + projection * step);

            // 정박은 항로를 끝까지 왔을 때다. 항구 반경(수동 정박 기준)을 여기에 함께 쓰면
            // 직선 항로에서 52 unit 일찍 정박해 계약 시간이 통째로 줄어든다 — 실제로 6초 줄었다.
            //
            // 크게 돌아 진척이 밀린 경우에도 결국 여기서 끝난다. 항로 끝에서는 겨누는 지점이
            // 도착지 하나로 수렴해 뱃머리와 항로 방향이 같아지고, 그러면 진척이 다시 제 속도로 붙는다.
            if (TraveledDistance >= route.Distance)
            {
                IsDocked = true;
            }

            return step;
        }

        /// <summary>앞선 지점을 겨눠 타를 잡고, 그 타로 뱃머리를 돌린다.</summary>
        private void SteerTowardsRoute(float gameSeconds)
        {
            if (helm == null && !Application.isPlaying)
            {
                // 배치 검증은 SeaStageLoader.Bind를 거치지 않는다. 두 씬을 다 열어 두고도
                // 조타가 비어 있으면 재생과 다른 경로를 타게 되고, 그러면 "배치는 통과,
                // 재생은 실패"가 또 생긴다. 있으면 찾아 쓴다.
                helm = FindFirstObjectByType<ProjectCargo.Combat.CombatShipController>(
                    FindObjectsInactive.Include);
            }

            if (helm == null)
            {
                // 바다 무대가 아예 없는 경우에만 예전처럼 항로 방향을 그대로 쓴다.
                transform.rotation = Quaternion.LookRotation(
                    Flatten(route.DirectionAtDistance(TraveledDistance)), Vector3.up);
                return;
            }

            helm.HeadingDrivenExternally = true;

            Vector3 target = route.PointAtDistance(TraveledDistance + LookaheadDistance);
            Vector3 toTarget = Flatten(target - transform.position);

            if (toTarget.sqrMagnitude > 1e-8f)
            {
                float error = Vector3.SignedAngle(
                    Flatten(transform.forward), toTarget.normalized, Vector3.up);
                helm.SetRudderInput(fullRudderAngle <= 0f
                    ? 0f
                    : Mathf.Clamp(error / fullRudderAngle, -1f, 1f));
            }

            // 배속이 붙으면 시계가 빨라진다. 조타도 같은 시계로 돌아야 같은 코너가 같은 거리를 먹는다.
            helm.AdvanceRudder(gameSeconds);
            transform.Rotate(0f, helm.CurrentRudder * helm.maxTurnRate * gameSeconds, 0f);

            // 방향의 주인은 하나다. 3인칭 뱃머리를 지도와 같은 값으로 맞춘다.
            helm.transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        }

        private static Vector3 Flatten(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude < 1e-8f ? Vector3.forward : v.normalized;
        }

        /// <summary>
        /// 수동 조종. 항로를 따르지 않고 뱃머리 방향으로 나아간다.
        ///
        /// 방향은 바다 무대의 조타가 들고 있다. 방향 주인을 둘로 두면 3인칭에서 본 뱃머리와
        /// 지도 위 항적이 어긋난다 — 같은 배가 두 곳에 그려지는 구조라 특히 티가 난다.
        /// </summary>
        private void AdvanceManual(float step)
        {
            // 수동에서는 조타가 방향의 주인으로 돌아간다.
            if (helm != null)
            {
                helm.HeadingDrivenExternally = false;
            }

            Vector3 heading = helm != null ? helm.transform.forward : transform.forward;
            heading.y = 0f;
            if (heading.sqrMagnitude < 1e-8f)
            {
                heading = transform.forward;
            }

            heading.Normalize();

            // 육지와 지도 밖으로는 못 간다. 되밀리면 해안을 따라 미끄러진다.
            Vector3 position = KeepAtSea(transform.position + heading * step);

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
            // 여기도 막는다. 이 자리는 배를 <b>항로 위에 직접</b> 놓으므로,
            // 항로가 육지를 가로지르면 배가 육지 한가운데로 순간이동한다 —
            // 걸음이 아니라 배치라서 미끄러짐이 안 걸린다.
            //
            // 세 자리가 전부 KeepAtSea를 지나야 한다는 것을 이번에 두 번 놓쳤다:
            // 처음에 AdvanceManual만 막았고(자동이 뚫렸다), 그다음 AdvanceAuto를 막았는데
            // 여기가 남아 있었다. 판정 이름이 "수동으로 육지에 처박아도"였던 탓에
            // 자동도 배치도 아무도 안 봤다.
            Vector3 point = KeepAtSea(route.PointAtDistance(TraveledDistance));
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
