using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 전투 무대에서의 화물선 조타. 물리를 쓰지 않고 좌표와 각도를 직접 적분한다.
    ///
    /// 이 배의 감각은 "입력이 곧바로 듣지 않는다"에 있다. 그래서 값이 두 겹으로 되어 있다.
    ///   조타 : 입력 → 목표 타각 → (2초에 걸쳐) 현재 타각 → 선회 각속도
    ///   속도 : 입력 → 목표 속도 단계 → (90초에 걸쳐) 현재 속도
    /// 목표와 현재를 모두 노출하는 이유는 화면에 둘을 같이 보여줘야 지연이 읽히기 때문이다.
    /// </summary>
    public class CombatShipController : MonoBehaviour
    {
        [Header("속도")]
        [Tooltip("최고 속도 (m/s)")]
        public float maxSpeed = 8f;

        [Tooltip("정지에서 최고 속도까지 걸리는 시간(초). 감속도 같은 비율로 처리한다")]
        public float secondsToMaxSpeed = 90f;

        [Tooltip("최고 속도에 대한 비율. 정지 / 25 / 50 / 75 / 100%")]
        public float[] speedStages = { 0f, 0.25f, 0.5f, 0.75f, 1f };

        [Tooltip("전투 시작 시 단계. 해적을 만났다고 배가 서 있을 이유는 없다")]
        public int startStage = 4;

        [Header("조타")]
        [Tooltip("최대 타각에서의 선회 각속도 (도/초)")]
        public float maxTurnRate = 3f;

        [Tooltip("타가 중앙에서 최대까지 움직이는 데 걸리는 시간(초)")]
        public float rudderTravelSeconds = 2f;

        [Tooltip("속도가 0이어도 남는 최소 선회 각속도 (도/초). 없으면 조작 불능 상태가 생긴다")]
        public float minTurnRate = 0.3f;

        [Tooltip("최대 타각에서의 속도 배율. 조타를 계속 쓰는 대가다 — " +
                 "돌면 느려지고, 선회 각속도가 속도에 비례하므로 둔해지기까지 한다")]
        public float fullRudderSpeedFactor = 0.7f;

        /// <summary>수동 조준 중에는 조타와 속도 입력이 잠긴다.</summary>
        public bool ControlsLocked { get; set; }

        [Header("선체 내구도")]
        [Tooltip("전투 시작 시 선체 내구도. 항구 수리비와 연결될 값이다")]
        public float maxHullIntegrity = 100f;

        /// <summary>
        /// 남은 선체 내구도.
        ///
        /// ── 5-6 항목: 선체가 아무 일도 안 한다 (5-4 재기 중 드러남, 2026-09-22) ──────
        ///
        /// 이 요약("0이 되면 전투가 끝나고 화물을 전부 잃는다")은 <b>전투 안</b>에서만 맞다 — 그건
        /// <c>CombatResolution.HullBreached</c> 가 잡는, 해적과 붙는 동안에만 존재하는 길이다.
        /// <c>TakeHullDamage</c> 는 0에서 클램프될 뿐 아무것도 안 부른다. 그리고 손상원인 폭풍은
        /// <b>전투 밖(항해 중)</b>에서 이 값을 깎는데, 거기엔 파손 판정 자체가 없다 — 선체가 0이어도
        /// 배는 그대로 간다.
        ///
        /// 더구나 <c>ContractFlow.BeginNextContract</c> 가 계약마다 <b>조건 없이</b>
        /// <c>helm.RestoreHull()</c> 을 부른다 — 수리비를 실제로 냈는지와 무관하게 다음 계약은 항상
        /// 선체 100에서 시작한다(<c>PlayerFunds.cs</c> 주석대로 게임 오버가 없다). 그러니 수리비는
        /// 순수하게 경제적 압박(순수익 감소·빚)이고, 선체 0은 아무것도 막는 하드 제약이 아니다.
        ///
        /// 폭풍 하나(현재 최악 쌍 기준 손상 20.1/100)로는 계약당 최대 1회뿐인 폭풍 정원 안에서
        /// 0에 닿을 길이 없다 — 지금 설계에서는 이 값이 화면(HullIndicator)에 뜨는 것 말고는
        /// 조용히 아무 일도 안 한다.
        ///
        /// 진짜 물음은 5-4가 아니다 — "선체가 아무 일도 안 하는데 왜 선체인가"(전투 중 파손과 항해 중
        /// 손상을 하나로 잇거나, 항해 중 손상에도 뜻을 줄지)는 5-6(실패와 회복) 항목이다. 5-4는 그
        /// 앞에서 수리비($260/손상, ContractLedger.cs)만 값으로 정하고 멈췄다.
        /// </summary>
        public float HullIntegrity => Mathf.Max(0f, progress.hullIntegrity);

        // 무대를 단독으로 열면 자체 상태를 쓰고, 항해 씬을 연결하면 플레이어 상태를 직접 쓴다.
        private PlayerProgress progress = new PlayerProgress();

        /// <summary>선체를 깎는다. 0에서 멈추고, 그 판정은 CombatResolution이 맡는다.</summary>
        public void TakeHullDamage(float amount)
        {
            progress.hullIntegrity = Mathf.Max(0f, HullIntegrity - amount);
        }

        /// <summary>현재 속도 (m/s).</summary>
        public float CurrentSpeed { get; private set; }

        /// <summary>선택된 속도 단계.</summary>
        public int SpeedStage { get; private set; }

        /// <summary>선택된 단계의 속도 (m/s). 타각에 따른 감속은 반영하지 않는다.</summary>
        public float TargetSpeed =>
            maxSpeed * speedStages[Mathf.Clamp(SpeedStage, 0, speedStages.Length - 1)] * SpeedCap;

        /// <summary>타각 때문에 깎이는 배율. 타를 중앙에 두면 1이다.</summary>
        public float RudderDragFactor => Mathf.Lerp(1f, fullRudderSpeedFactor, Mathf.Abs(CurrentRudder));

        /// <summary>지금 타각에서 실제로 수렴하는 속도 (m/s).</summary>
        public float EffectiveTargetSpeed => TargetSpeed * RudderDragFactor;

        /// <summary>실제로 걸려 있는 타각. -1이 좌현 최대, +1이 우현 최대.</summary>
        public float CurrentRudder { get; private set; }

        /// <summary>입력이 요구하는 타각. 현재 타각이 여기까지 따라오는 데 시간이 걸린다.</summary>
        public float TargetRudder { get; private set; }

        /// <summary>
        /// 지금 속도에서 최대 타각을 걸었을 때의 선회 각속도 (도/초).
        /// 속도에 비례하므로 느려지면 기동력도 같이 잃는다. 다만 하한이 있어 완전히 멈추지는 않는다.
        /// </summary>
        public float EffectiveMaxTurnRate =>
            Mathf.Max(maxTurnRate * (maxSpeed <= 0f ? 0f : CurrentSpeed / maxSpeed), minTurnRate);

        /// <summary>지금의 선회 각속도 (도/초).</summary>
        public float TurnRate => CurrentRudder * EffectiveMaxTurnRate;

        /// <summary>지금 속도와 각속도로 계속 돌 때의 선회 반경 (m). 직진 중이면 무한대.</summary>
        public float TurnRadius
        {
            get
            {
                float radiansPerSecond = Mathf.Abs(TurnRate) * Mathf.Deg2Rad;
                return radiansPerSecond < 1e-6f ? float.PositiveInfinity : CurrentSpeed / radiansPerSecond;
            }
        }

        private void Start()
        {
            InitializeHull();
            ResetToCruise();
        }

        private void Update()
        {
            ReadInput();
            Advance(Time.deltaTime);
        }

        /// <summary>
        /// 전투 시작 상태. 최고 속도로 항행 중이고 타는 중앙이다.
        ///
        /// 내구도는 건드리지 않는다. 선체는 계약 한 판을 통틀어 하나뿐인 자원이고,
        /// 전투마다 새것으로 돌려놓으면 폭풍이든 전투든 손상이 다음 사건에서 지워진다.
        /// 실제로 그 탓에 수리비 칸이 계약 내내 $0이었다.
        /// </summary>
        public void ResetToCruise()
        {
            SpeedStage = Mathf.Clamp(startStage, 0, speedStages.Length - 1);
            SpeedCap = 1f;
            CurrentSpeed = TargetSpeed;
            CurrentRudder = 0f;
            TargetRudder = 0f;
            IsEngaged = true;

            Debug.Log($"[조타] 전투 시작 — 속도 단계 {SpeedStage} ({CurrentSpeed:F1} m/s), " +
                      $"타 중앙 / 선체 {HullIntegrity:F0}/{maxHullIntegrity:F0}");
        }

        /// <summary>
        /// 조타가 한 번이라도 <see cref="ResetToCruise"/>로 세워졌는가.
        ///
        /// ── 왜 필요한가 (2026-09-10) ──────────────────────────────
        ///
        /// "사용자가 스로틀을 0으로 내린 것"과 "조타가 초기화조차 안 된 것"은 다른 상태인데
        /// 값으로는 같다 — 둘 다 <c>SpeedStage 0 / CurrentSpeed 0 / TargetSpeed 0</c>이다.
        /// <c>SpeedStage</c>는 직렬화되지 않아 씬을 열면 늘 0이고, 재생에서는 <see cref="Start"/>가
        /// 첫 프레임에 순항으로 세우지만 <b>배치에서는 Start가 안 돈다.</b>
        ///
        /// 그래서 지도 배가 "조타가 멈췄으니 나도 멈춘다"(<c>ShipController.IsHelmStopped</c>)를
        /// 볼 때, 초기화도 안 된 조타를 멈춘 조타로 읽었다. 무대 씬을 얹고 항해를 도는 배치 검사는
        /// 배가 한 걸음도 안 나가 3,600초 상한에 걸렸고, 그게 "계약 60분 / 전투 0분"으로
        /// 하루 반 동안 보였다(ae33ac8 이후 로그 12개). 조타가 물린 뒤의 0만 정지다.
        /// </summary>
        public bool IsEngaged { get; private set; }

        /// <summary>
        /// 최고 속도에 걸리는 상한. 1이면 제한 없음.
        /// 폭풍이 이 값을 눌러 배를 느리게 만든다 — 손상은 거리 비례라 느려도 줄지 않는다.
        /// </summary>
        public float SpeedCap { get; private set; } = 1f;

        /// <summary>속도 상한을 건다. 폭풍에 들어설 때 눌리고 빠져나올 때 풀린다.</summary>
        public void SetSpeedCap(float cap)
        {
            SpeedCap = Mathf.Clamp(cap, 0.1f, 1f);
            CurrentSpeed = Mathf.Min(CurrentSpeed, maxSpeed * SpeedCap);
        }

        /// <summary>
        /// 속도를 가감속 없이 그 값으로 세운다.
        ///
        /// 최고 속도까지 90초가 걸리는 구조라, 검증에서 "75% 속도의 손상"을 재려면
        /// 90초를 기다리는 동안의 가속 구간이 값에 섞인다. 그걸 빼고 각도나 속도의 효과만
        /// 보기 위한 진입점이다. Advance(deltaTime)를 Update와 분리해 둔 것과 같은 이유다.
        /// </summary>
        public void SetSpeedDirect(float speed)
        {
            CurrentSpeed = Mathf.Clamp(speed, 0f, maxSpeed);
        }

        internal void BindProgress(PlayerProgress playerProgress)
        {
            progress = playerProgress;
            InitializeHull();
        }

        private void InitializeHull()
        {
            if (progress.hullIntegrity < 0f)
            {
                RestoreHull();
            }
        }

        /// <summary>다음 계약 출항 시 적용하는 전량 복구.</summary>
        public void RestoreHull()
        {
            progress.hullIntegrity = maxHullIntegrity;
        }

        /// <summary>
        /// -1(좌현) ~ +1(우현). 입력을 떼면 0이 들어와 타가 중앙으로 돌아온다.
        /// 잠금은 여기서 건다. 입력을 읽는 쪽에서만 막으면 코드로 직접 호출할 때 우회된다.
        /// </summary>
        public void SetRudderInput(float input)
        {
            TargetRudder = ControlsLocked ? 0f : Mathf.Clamp(input, -1f, 1f);
        }

        public void ChangeSpeedStage(int delta)
        {
            if (ControlsLocked)
            {
                return;
            }

            int next = Mathf.Clamp(SpeedStage + delta, 0, speedStages.Length - 1);
            if (next == SpeedStage)
            {
                return;
            }

            SpeedStage = next;
            Debug.Log($"[조타] 속도 단계 {SpeedStage} → 목표 {TargetSpeed:F1} m/s (현재 {CurrentSpeed:F1} m/s)");
        }

        /// <summary>
        /// 켜면 타와 뱃머리를 스스로 돌리지 않는다.
        ///
        /// 자동 항해 중에는 지도 쪽 배가 방향의 주인이다. 배속이 붙으면 시계가 빨라지는데,
        /// 조타가 실시간으로 돌면 같은 코너가 1x와 8x에서 다른 거리를 먹는다 —
        /// 그래서 자동일 때는 지도 쪽이 가속된 시계로 타를 돌리고 여기는 손을 뗀다.
        /// 방향 주인을 둘로 두면 3인칭 뱃머리와 지도 항적이 어긋난다.
        /// </summary>
        public bool HeadingDrivenExternally { get; set; }

        /// <summary>타만 한 스텝 움직인다. 지도 항해가 자기 시계로 조타를 돌릴 때 쓴다.</summary>
        public void AdvanceRudder(float deltaTime)
        {
            // 타는 일정한 속도로 움직인다. 2초에 중앙↔최대이므로 좌현 최대에서 우현 최대까지는 4초다.
            float rudderRate = rudderTravelSeconds <= 0f ? float.MaxValue : 1f / rudderTravelSeconds;
            CurrentRudder = Mathf.MoveTowards(CurrentRudder, TargetRudder, rudderRate * deltaTime);
        }

        /// <summary>한 스텝 전진한다. 재생 없이 조타 곡선을 검증하려고 Update와 분리했다.</summary>
        public void Advance(float deltaTime)
        {
            if (!HeadingDrivenExternally)
            {
                AdvanceRudder(deltaTime);
            }

            float acceleration = secondsToMaxSpeed <= 0f ? float.MaxValue : maxSpeed / secondsToMaxSpeed;
            CurrentSpeed = Mathf.MoveTowards(CurrentSpeed, EffectiveTargetSpeed, acceleration * deltaTime);

            if (!HeadingDrivenExternally)
            {
                transform.Rotate(0f, TurnRate * deltaTime, 0f);
            }

            transform.position += transform.forward * (CurrentSpeed * deltaTime);
        }

        private void ReadInput()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            float steer = 0f;
            if (keyboard.aKey.isPressed) { steer -= 1f; }
            if (keyboard.dKey.isPressed) { steer += 1f; }
            SetRudderInput(steer);

            if (keyboard.wKey.wasPressedThisFrame) { ChangeSpeedStage(1); }
            if (keyboard.sKey.wasPressedThisFrame) { ChangeSpeedStage(-1); }
        }
    }
}
