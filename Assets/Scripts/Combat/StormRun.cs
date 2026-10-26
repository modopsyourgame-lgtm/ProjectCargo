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

        /// <summary>
        /// 아직 건너야 할 거리 (m). 항로를 다시 그리면 여기서 다시 잡힌다.
        ///
        /// 폭풍이 끝나는 기준은 이 값이 0이 되는 것 — 즉 배가 실제로 구역을 벗어나는 것이다.
        /// 한때는 "이미 건넌 거리 >= 새로 계산한 통과 거리"로 끝냈는데, 그러면 구역 한복판에서
        /// 탈출선을 그리는 순간 폭풍이 사라졌다. 항로를 고쳐 그린 것과 실제로 빠져나온 것은 다르다.
        /// </summary>
        public float RemainingCrossing { get; private set; }

        /// <summary>앞으로 더 입을 손상. 항로가 바뀌면 남은 항로가 구역을 지나는 만큼으로 다시 잡힌다.</summary>
        public float RemainingDamage { get; private set; }

        /// <summary>
        /// 0~1. 화면 표시가 쓴다.
        ///
        /// 지나온 거리와 남은 거리의 비로 낸다. 탈출선을 그려 남은 거리가 줄면 진행률이 뛰는데,
        /// 그게 맞다 — "훨씬 가까워졌다"가 플레이어가 알아야 할 소식이다.
        /// </summary>
        public float Progress
        {
            get
            {
                float span = Crossed + RemainingCrossing;
                return span <= 0f ? 1f : Mathf.Clamp01(Crossed / span);
            }
        }

        /// <summary>이번 폭풍에서 지금까지 입은 손상.</summary>
        public float Damage { get; private set; }

        /// <summary>
        /// 지금 항로대로 끝까지 가면 이 폭풍에서 입게 될 총량 — 이미 입은 몫 + 앞으로 겪을 몫.
        ///
        /// 식은 <see cref="StormDamage.Total"/> 한 곳에 있다. 항로를 다시 그리면 <see cref="Replan"/>이
        /// RemainingDamage만 갈아 끼우고 Damage는 건드리지 않으므로, 이 값은 다시 그린 순간 "입은 몫 + 새 몫"으로 뛰고
        /// 그 뒤로는 Advance가 몫을 Damage로 옮기기만 하니 끝까지 변하지 않는다.
        /// </summary>
        public float ProjectedDamage => StormDamage.Total(Damage, RemainingDamage);

        /// <summary>
        /// 폭풍에 들어선 순간의 손상 총량 — 항로를 안 건드리고 그대로 지났다면 입었을 몫.
        /// <see cref="Begin"/>이 그때의 <see cref="totalDamage"/>를 여기 박아 둔다. 도중에 항로를 다시 그려도 안 변한다.
        /// </summary>
        public float EntryDamage { get; private set; }

        /// <summary>
        /// 이 폭풍을 탈출로 지났는가 — <see cref="Finish"/>가 끝난 뒤 한 번 가려 둔다.
        ///
        /// 입은 손상이 <see cref="EntryDamage"/>보다 <see cref="StormDamage.Epsilon"/> 이상 줄었으면 탈출이다
        /// (<see cref="StormDamage.IsEscape"/>). 끝나기 전에는 항상 false다. 이 값으로 화물 투기를
        /// 정산하는 자리는 CombatSession.EndCombat 하나다.
        /// </summary>
        public bool Escaped { get; private set; }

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
            RemainingCrossing = crossingDistance;
            RemainingDamage = totalDamage;
            plannedCrossing = crossingDistance;
            plannedDamage = totalDamage;
            EntryDamage = totalDamage;
            Escaped = false;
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
            // 항로를 건드리지 않으면 이 비율은 진입 때의 totalDamage/crossingDistance와 같다.
            float share = RemainingCrossing <= 1e-4f
                ? RemainingDamage
                : Mathf.Min(RemainingDamage, RemainingDamage * step / RemainingCrossing);

            Crossed += step;
            RemainingCrossing -= step;

            if (share > 0f)
            {
                Damage += share;
                RemainingDamage -= share;
                helm?.TakeHullDamage(share);
            }

            // 끝나는 기준은 오직 이것 하나다 — 남은 거리를 실제로 다 건넜는가.
            if (RemainingCrossing <= 0f)
            {
                Finish();
            }
        }

        /// <summary>
        /// 폭풍 중에 항로가 바뀌었을 때, 여기서부터 나가는 데 필요한 거리와 손상을 다시 잡는다.
        ///
        /// 두 질문을 분리한다. "얼마나 맞을지"는 항로가 정하고, "지금 폭풍 안인지"는 위치가 정한다.
        /// 그래서 여기서는 남은 몫만 갈아 끼우고 폭풍을 끝내지 않는다 — 끝은 Advance가
        /// 남은 거리를 다 건넜을 때만 낸다. 그려 놓고도 아직 나가는 중인 상태가 그렇게 생긴다.
        ///
        /// 이미 건넌 거리와 이미 입은 손상은 그대로 둔다. 지나온 몫은 이미 치른 것이다.
        /// </summary>
        public void Replan(float crossing, float remainingDamage)
        {
            if (!IsRunning || IsFinished)
            {
                return;
            }

            // 매 프레임 같은 값이 들어온다. 그때마다 다시 잡으면 남은 거리가 줄지 않아
            // 폭풍이 영원히 끝나지 않는다 — 항로가 실제로 바뀐 순간에만 갈아 끼운다.
            if (Mathf.Abs(crossing - plannedCrossing) < 0.5f
                && Mathf.Abs(remainingDamage - plannedDamage) < 0.001f)
            {
                return;
            }

            plannedCrossing = crossing;
            plannedDamage = remainingDamage;
            RemainingCrossing = Mathf.Max(0f, crossing);
            RemainingDamage = Mathf.Max(0f, remainingDamage);

            Debug.Log($"[폭풍] 항로 변경 — 남은 거리 {RemainingCrossing:F0} m / " +
                      $"남은 손상 {RemainingDamage:F2} / 이미 입은 {Damage:F2} / " +
                      $"끝까지 가면 총 {ProjectedDamage:F2}");
        }

        // 마지막으로 갈아 끼운 계획. 같은 값이 다시 들어왔는지 가리는 데만 쓴다.
        private float plannedCrossing;
        private float plannedDamage;

        private void Finish()
        {
            RemainingCrossing = 0f;
            RemainingDamage = 0f;
            IsRunning = false;
            IsFinished = true;

            // 사후 판정. 폭풍이 끝난 뒤 입은 손상이 들어설 때의 각오보다 줄었으면 탈출이다.
            //
            // 도중에 판정하지 않는다. 항로를 고칠 때마다 "줄었나"를 물으면 경계를 드나들며 여러 번 뜯어낼 길이
            // 열린다. 끝난 뒤 한 번 물으면 몇 번을 고쳐 그렸든 마지막 결과 하나다.
            //
            // 이 함수는 폭풍당 한 번만 불린다 — Advance가 IsRunning·IsFinished를 먼저 보고 돌려보내고, 이 함수가
            // 둘을 닫으며, Begin이 아니면 다시 열리지 않는다. 그래서 중복을 막는 깃발이 따로 없다
            // (StormDamageCheck가 로그의 "[폭풍] 통과" 줄 수로 센다).
            Escaped = StormDamage.IsEscape(Damage, EntryDamage);

            Debug.Log($"[폭풍] 통과 — {Elapsed:F0}초 / 건넌 거리 {Crossed:F0} m / " +
                      $"손상 {Damage:F1} (들어설 때 각오 {EntryDamage:F1}{(Escaped ? " → 줄여서 탈출" : string.Empty)}) / " +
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
