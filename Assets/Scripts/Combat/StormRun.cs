using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 폭풍 한 번. 배가 구역을 가로질러 나갈 때까지 이어진다.
    ///
    /// 해적 전투가 사격·배치의 문제라면 폭풍은 "어느 쪽을 향하고 얼마나 빨리 갈 것인가"의 문제다.
    /// 조타는 같은 키를 쓰지만 목적이 다르다 — 적을 겨누는 게 아니라 파도를 받는 각을 고른다.
    ///
    /// 뱃머리를 파도로 돌리면 손상률은 내려가지만 나가는 속도가 줄어 더 오래 갇힌다.
    /// 그래서 완전 정면이 답이 되지 않고 어중간한 각에 최적이 생긴다.
    ///
    /// 파도 방향은 고정이 아니라 천천히 흔들린다. 그래야 속도가 "손상 대 시간"이 아니라
    /// "손상 대 조타 여유"의 문제가 된다 — 느린 배는 선회가 굼떠 최적 각을 따라가지 못한다.
    /// 선회율이 속도에 비례한다는 것은 이미 조타에 들어 있는 성질이라, 여기서 새로 만들 것이 없다.
    /// </summary>
    public class StormRun : MonoBehaviour
    {
        public CombatShipController helm;

        [Header("구역")]
        [Tooltip("빠져나가는 데 필요한 전진 거리 (m). 최선 조작으로 90초쯤 걸리게 잡았다")]
        public float crossingDistance = 382f;

        [Header("파도")]
        [Tooltip("나갈 방향에서 파도가 어긋난 각 (도). 0이면 판단이 없고 90이면 정면이 곧 정지다")]
        public float waveOffsetDegrees = 60f;

        [Tooltip("파도 방향이 좌우로 흔들리는 폭 (도)")]
        public float swingDegrees = 40f;

        [Tooltip("한 번 흔들리는 데 걸리는 시간 (초). 폭과 함께 최대 각속도를 정한다")]
        public float swingSeconds = 186f;

        [Header("손상")]
        [Tooltip("가만히 있어도 깎이는 초당 손상. 이 항이 없으면 '무조건 느리게'가 정답이 된다")]
        public float baseDamageRate = 0.0396f;

        [Tooltip("속도의 제곱에 붙는 계수. 빠를수록 파도를 세게 받는다")]
        public float speedDamageFactor = 0.001545f;

        [Tooltip("옆구리로 받을 때의 배수. 정면 대비 이만큼 아프다")]
        public float sideMultiplier = 3.5f;

        /// <summary>파도 방향이 도는 최대 각속도 (도/초). 이 값이 속도 선택을 가른다.</summary>
        public float MaxWaveTurnRate => swingDegrees * 2f * Mathf.PI / Mathf.Max(1f, swingSeconds);

        /// <summary>폭풍에 들어선 순간의 뱃머리. 이 방향으로 나아가야 빠져나간다.</summary>
        public float ExitHeading { get; private set; }

        /// <summary>지금 파도가 오는 방향 (월드 yaw, 도).</summary>
        public float WaveHeading { get; private set; }

        /// <summary>폭풍에 들어온 뒤 흐른 시간 (초).</summary>
        public float Elapsed { get; private set; }

        /// <summary>나갈 방향으로 나아간 거리 (m).</summary>
        public float Crossed { get; private set; }

        /// <summary>0~1. 화면 표시가 쓴다.</summary>
        public float Progress => crossingDistance <= 0f ? 1f : Mathf.Clamp01(Crossed / crossingDistance);

        public bool IsRunning { get; private set; }
        public bool IsFinished { get; private set; }

        /// <summary>뱃머리와 파도 사이의 각 (도, 0~180). 0이 정면이고 90이 옆구리다.</summary>
        public float AngleToWaves =>
            Mathf.Abs(Mathf.DeltaAngle(helm != null ? helm.transform.eulerAngles.y : 0f, WaveHeading));

        /// <summary>뱃머리와 나갈 방향 사이의 각 (도). 클수록 느리게 빠져나간다.</summary>
        public float AngleToExit =>
            Mathf.Abs(Mathf.DeltaAngle(helm != null ? helm.transform.eulerAngles.y : 0f, ExitHeading));

        /// <summary>지금 나가는 속도 (m/s). 뱃머리를 돌린 만큼 줄어든다.</summary>
        public float ExitSpeed =>
            helm == null ? 0f : helm.CurrentSpeed * Mathf.Cos(AngleToExit * Mathf.Deg2Rad);

        /// <summary>
        /// 각도에 따른 손상 배수. 정면(0도)이 1이고 옆구리(90도)가 sideMultiplier다.
        /// sin 제곱을 쓰는 이유는 뱃머리를 조금 돌렸을 때 효과가 완만하게 붙게 하기 위해서다 —
        /// 선형이면 1도만 틀어도 값이 즉시 움직여 조타가 신경질적으로 느껴진다.
        /// </summary>
        public float AngleFactor
        {
            get
            {
                float sine = Mathf.Sin(AngleToWaves * Mathf.Deg2Rad);
                return 1f + (sideMultiplier - 1f) * sine * sine;
            }
        }

        /// <summary>
        /// 지금 초당 깎이는 내구도.
        ///
        /// 상수항과 속도 제곱항을 함께 두는 것이 핵심이다. 속도 항만 있으면 총 손상이
        /// 속도에 비례해 줄어들어 '가장 느리게'가 언제나 정답이 되고, 속도 선택이 사라진다.
        /// 상수항이 있으면 느릴수록 오래 갇혀 그 대가를 치르므로 중간에 최적이 생긴다.
        /// </summary>
        public float DamageRate
        {
            get
            {
                float speed = helm != null ? helm.CurrentSpeed : 0f;
                return (baseDamageRate + speedDamageFactor * speed * speed) * AngleFactor;
            }
        }

        /// <summary>이번 폭풍에서 지금까지 입은 손상.</summary>
        public float Damage { get; private set; }

        /// <summary>폭풍을 시작한다. 지금 뱃머리가 나갈 방향이 된다.</summary>
        public void Begin()
        {
            ExitHeading = helm != null ? helm.transform.eulerAngles.y : 0f;
            Elapsed = 0f;
            Crossed = 0f;
            Damage = 0f;
            IsRunning = true;
            IsFinished = false;
            UpdateWave();

            Debug.Log($"[폭풍] 시작 — 나갈 방향 {ExitHeading:F0}° / 파도 {WaveHeading:F0}° " +
                      $"(어긋남 {waveOffsetDegrees:F0}°) / 통과 거리 {crossingDistance:F0} m / " +
                      $"파도 최대 각속도 {MaxWaveTurnRate:F2}°/초");
        }

        private void Update()
        {
            Advance(Time.deltaTime);
        }

        /// <summary>한 스텝 진행한다. 재생 없이도 폭풍 한 번을 돌릴 수 있게 분리했다.</summary>
        public void Advance(float deltaTime)
        {
            if (!IsRunning || IsFinished)
            {
                return;
            }

            Elapsed += deltaTime;
            UpdateWave();

            float lost = DamageRate * deltaTime;
            Damage += lost;
            helm?.TakeHullDamage(lost);

            // 나갈 방향 성분만 쌓인다. 뒤로 가면 깎이지 않고 멈춰 있을 뿐이다 —
            // 폭풍에서 되돌아 나가는 것은 선택지가 아니라 사고다.
            Crossed += Mathf.Max(0f, ExitSpeed) * deltaTime;

            if (Crossed >= crossingDistance)
            {
                Crossed = crossingDistance;
                IsRunning = false;
                IsFinished = true;

                Debug.Log($"[폭풍] 통과 — {Elapsed:F0}초 / 평균 나가는 속도 " +
                          $"{crossingDistance / Mathf.Max(0.01f, Elapsed):F1} m/s / " +
                          $"손상 {Damage:F1} / 선체 " +
                          $"{(helm != null ? helm.HullIntegrity : 0f):F0}");
            }
        }

        private void UpdateWave()
        {
            float swing = swingDegrees * Mathf.Sin(Elapsed * 2f * Mathf.PI / Mathf.Max(1f, swingSeconds));
            WaveHeading = ExitHeading + waveOffsetDegrees + swing;
        }

        /// <summary>폭풍을 끝낸다. 중간에 끊을 때도 쓴다.</summary>
        public void Stop()
        {
            IsRunning = false;
        }
    }
}
