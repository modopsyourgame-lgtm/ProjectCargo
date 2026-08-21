using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 폭풍 한 번. 배가 구역을 가로질러 나갈 때까지 이어진다.
    ///
    /// 날씨는 실력 게임이 아니다. 손상은 조작과 무관하게 통과 거리에 비례해 정해지고,
    /// 그 거리는 지도에서 항로를 그릴 때 이미 확정된다 — 여기서 바꿀 수 있는 것이 없다.
    /// 즉 폭풍의 질문은 "어떻게 대처할까"가 아니라 "지나갈까 피할까"이고, 그 판단은 지도에서 끝난다.
    ///
    /// 한 번은 각도와 속도로 손상을 줄이는 최적화 게임으로 만들었다가 걷어냈다.
    /// 그렇게 하면 폭풍이 해적과 같은 종류의 게임이 되어 두 이벤트의 성격이 구분되지 않는다.
    ///
    /// 대신 폭풍은 다른 방식으로 불편하게 만든다 — 속도가 눌리고, 앞이 안 보이고,
    /// 그 안에서 해적을 만나면 전투가 불리해진다. 전부 조작으로 되돌릴 수 없는 것들이다.
    /// </summary>
    public class StormRun : MonoBehaviour
    {
        public CombatShipController helm;

        [Header("구역")]
        [Tooltip("빠져나가는 데 필요한 전진 거리 (m). 진입할 때 항로에 맞춰 채워진다")]
        public float crossingDistance = 382f;

        [Tooltip("이번 폭풍에서 입을 손상 총량. 진입할 때 통과 거리로 정해진다")]
        public float totalDamage = 10f;

        [Header("속도")]
        [Tooltip("폭풍 안에서의 최고 속도 비율. 느려지는 대가는 시간뿐이고 손상은 줄지 않는다")]
        [Range(0.1f, 1f)]
        public float speedFactor = 0.75f;

        /// <summary>폭풍에 들어선 순간의 뱃머리. 이 방향으로 나아가야 빠져나간다.</summary>
        public float ExitHeading { get; private set; }

        /// <summary>폭풍에 들어온 뒤 흐른 시간 (초).</summary>
        public float Elapsed { get; private set; }

        /// <summary>나갈 방향으로 나아간 거리 (m).</summary>
        public float Crossed { get; private set; }

        /// <summary>0~1. 화면 표시가 쓴다.</summary>
        public float Progress => crossingDistance <= 0f ? 1f : Mathf.Clamp01(Crossed / crossingDistance);

        /// <summary>이번 폭풍에서 지금까지 입은 손상.</summary>
        public float Damage { get; private set; }

        public bool IsRunning { get; private set; }
        public bool IsFinished { get; private set; }

        /// <summary>뱃머리와 나갈 방향 사이의 각 (도). 엉뚱한 쪽으로 가면 느리게 빠져나간다.</summary>
        public float AngleToExit =>
            Mathf.Abs(Mathf.DeltaAngle(helm != null ? helm.transform.eulerAngles.y : 0f, ExitHeading));

        /// <summary>지금 나가는 속도 (m/s).</summary>
        public float ExitSpeed =>
            helm == null ? 0f : helm.CurrentSpeed * Mathf.Cos(AngleToExit * Mathf.Deg2Rad);

        /// <summary>폭풍을 시작한다. 지금 뱃머리가 나갈 방향이 된다.</summary>
        public void Begin()
        {
            ExitHeading = helm != null ? helm.transform.eulerAngles.y : 0f;
            Elapsed = 0f;
            Crossed = 0f;
            Damage = 0f;
            IsRunning = true;
            IsFinished = false;

            // 폭풍 안에서는 최고 속도가 눌린다. 손상은 거리 비례라 느려도 줄지 않는다 —
            // 느리게 가는 대가는 오직 폭풍 안에 오래 머무는 시간이다.
            helm?.SetSpeedCap(speedFactor);

            Debug.Log($"[폭풍] 시작 — 통과 거리 {crossingDistance:F0} m / 손상 총량 {totalDamage:F1} / " +
                      $"최고 속도 {speedFactor * 100f:F0}%");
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

            // 나갈 방향 성분만 쌓인다. 뒤로 가면 깎이지 않고 멈춰 있을 뿐이다.
            float step = Mathf.Max(0f, ExitSpeed) * deltaTime;

            // 손상은 "남은 거리에 남은 손상을 나눠 준다"로 센다.
            // 폭풍 중에 항로를 다시 그려 남은 통과 거리가 줄면 남은 손상도 함께 줄어야 하기 때문이다.
            // 항로를 건드리지 않으면 이 비율은 진입 때의 totalDamage/crossingDistance와 정확히 같다 —
            // Damage = totalDamage x Crossed/crossingDistance 이므로 약분된다.
            float remainingCrossing = crossingDistance - Crossed;
            float remainingDamage = Mathf.Max(0f, totalDamage - Damage);
            float share = remainingCrossing <= 1e-4f
                ? remainingDamage
                : Mathf.Min(remainingDamage, remainingDamage * step / remainingCrossing);

            Crossed += step;

            if (share > 0f)
            {
                Damage += share;
                helm?.TakeHullDamage(share);
            }

            if (Crossed >= crossingDistance)
            {
                Finish();
            }
        }

        /// <summary>
        /// 폭풍 중에 항로가 바뀌었을 때 남은 통과 거리와 손상 총량을 다시 잡는다.
        ///
        /// 이미 건넌 거리와 이미 입은 손상은 되돌리지 않는다 — 지나온 몫은 이미 치른 것이다.
        /// 그래서 새 계획이 이미 치른 것보다 짧으면 그 자리에서 폭풍이 끝난다.
        ///
        /// 진입 순간에 못 박아 두면 "앞이 안 보인다 → 지도를 본다 → 탈출 경로를 그린다"가
        /// 성립하지 않는다. 지도에서 그린 것이 결과를 바꿔야 지도를 볼 이유가 생긴다.
        /// </summary>
        public void Replan(float crossing, float total)
        {
            if (!IsRunning || IsFinished)
            {
                return;
            }

            crossingDistance = Mathf.Max(0f, crossing);
            totalDamage = Mathf.Max(total, Damage);

            if (Crossed >= crossingDistance)
            {
                Finish();
            }
        }

        private void Finish()
        {
            Crossed = crossingDistance;
            IsRunning = false;
            IsFinished = true;

            Debug.Log($"[폭풍] 통과 — {Elapsed:F0}초 / 손상 {Damage:F1} / 총량 {totalDamage:F1} / " +
                      $"선체 {(helm != null ? helm.HullIntegrity : 0f):F0}");
        }

        /// <summary>폭풍을 끝낸다. 중간에 끊을 때도 쓴다.</summary>
        public void Stop()
        {
            IsRunning = false;
            helm?.SetSpeedCap(1f);
        }
    }
}
