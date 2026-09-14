using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 항로 진행도가 지정 지점을 지나면 해적 이벤트를 발동한다.
    /// 발동 지점을 시간이 아니라 진행도로 잡는 이유는, 배속을 바꿔도 같은 위치에서 나야 하기 때문이다.
    ///
    /// 몇 번 나올지는 위험 구역이 정한다 — 구역을 얼마나 가로지르느냐가 곧 횟수다.
    /// 위험 구역이 없으면 예전처럼 고정된 지점 목록을 그대로 쓴다.
    /// </summary>
    public class PirateEventScheduler : MonoBehaviour, IEncounterSource
    {
        public ShipController ship;
        public VoyageRoute route;
        public VoyageEventHub eventHub;
        public CombatSession combatSession;

        [Tooltip("위험 구역. 붙어 있으면 조우 횟수를 여기서 가져온다")]
        public DangerZone dangerZone;

        [Tooltip("폭풍 구역. 발동 지점이 이 안이면 해적 대신 폭풍이 된다")]
        public StormZone stormZone;

        /// <summary>
        /// 발동 지점. 0~1이지만 <b>"목적지까지 얼마나 왔나"가 아니라 "위험을 얼마나 지났나"</b>다.
        /// 눈금의 뜻은 <see cref="EncounterMeter"/>가 정한다.
        /// </summary>
        [Tooltip("발동 지점 (0~1). 위험 구역이 있으면 '지나온 위험의 몫', 없으면 항로 거리 몫이다")]
        public float[] triggerProgress = { 0.25f, 0.5f, 0.75f };

        private bool[] fired;

        // 마지막으로 발동 지점을 깔았을 때의 예상 횟수. -1이면 아직 한 번도 깔지 않았다.
        private int plannedWhenLaid = -1;

        /// <summary>지금까지 발동한 횟수.</summary>
        public int FiredCount { get; private set; }

        /// <summary>
        /// 이번 계약에서 나올 총 횟수.
        ///
        /// <b>이월한 몫을 함께 센다.</b> 항로를 다시 그리면 남은 항로만 남으므로
        /// dangerZone.ExpectedEvents는 "여기서부터 겪을 위험"만 본다. 그것만 쓰면
        /// 항해가 진행될수록 정원이 저절로 줄어든다 — 우회하지 않았는데도 준다.
        /// 실제로 1 km마다 다시 그리며 가면 정원 3회가 2회로 줄어 조우 하나가 사라졌다.
        ///
        /// 지나온 위험도 겪은 위험이다. 그래서 이월분을 더해 계약 전체로 센다.
        /// 출항 시점(이월 0)에는 예전과 같은 값이라 화면의 "예상 조우"는 안 바뀐다.
        /// </summary>
        public int PlannedEvents => dangerZone != null
            ? dangerZone.EventsFor(retiredExposure + dangerZone.InsideDistance)
            : triggerProgress.Length;

        /// <summary>
        /// 지금 항로에서 발동 지점 중 몇 개가 폭풍인지.
        ///
        /// 폭풍은 조우를 늘리지 않고 성격만 바꾼다. 그래서 계약 시간이 늘지 않고,
        /// 폭풍을 피하려 우회하면 그 지점이 구역 밖으로 나가 해적으로 되돌아간다.
        /// </summary>
        public int PlannedStorms()
        {
            if (stormZone == null)
            {
                return 0;
            }

            // 지점이 아니라 지역이다. 항로가 구역을 지나면 폭풍 한 번을 겪는다.
            return stormZone.Avoided ? 0 : 1;
        }

        /// <summary>폭풍을 뺀 해적 조우 수.</summary>
        public int PlannedPirates() => Mathf.Max(0, triggerProgress.Length - PlannedStorms());

        /// <summary>
        /// 예정된 조우 하나를 폭풍에게 넘긴다. 발동하지 않고 쓴 것으로만 표시한다.
        ///
        /// 폭풍은 지역 상태라 구역에 들어서는 순간 시작된다. 그런데 조우 정원은 3회로 정해져 있어,
        /// 폭풍이 그냥 얹히면 총 4회가 된다. 그래서 폭풍이 시작될 때 예정된 지점 하나를 소비한다.
        ///
        /// 위치로 "구역 안 지점만 건너뛰기"를 하면 구멍이 남는다 — 구역을 얕게 스쳐서
        /// 안에 예정된 지점이 하나도 없으면 폭풍이 정원 밖에서 하나 더 생긴다.
        /// </summary>
        public bool ConsumeOneTrigger()
        {
            if (fired == null)
            {
                return false;
            }

            for (int i = 0; i < fired.Length; i++)
            {
                if (fired[i])
                {
                    continue;
                }

                fired[i] = true;
                ConsumedCount++;

                Debug.Log($"[이벤트] 발동 지점 (위험 {triggerProgress[i] * 100f:F0}%)를 폭풍이 가져갔다 / " +
                          $"남은 해적 {RemainingPirates()}회");
                return true;
            }

            return false;
        }

        /// <summary>폭풍이 가져간 조우 수.</summary>
        public int ConsumedCount { get; private set; }

        /// <summary>
        /// i번째 지점이 이미 결판났는지(발동했거나 폭풍이 가져갔거나).
        /// 검증이 "남은 지점"만 골라 보려면 이 구분이 필요하다 —
        /// 이미 쓴 자리는 배 뒤에 있는 게 정상이고, 남은 자리는 앞에 있어야 한다.
        /// </summary>
        public bool HasFired(int index) =>
            fired != null && index >= 0 && index < fired.Length && fired[index];

        /// <summary>아직 남은 해적 조우 수.</summary>
        public int RemainingPirates()
        {
            if (fired == null)
            {
                return triggerProgress.Length;
            }

            int left = 0;
            foreach (bool done in fired)
            {
                if (!done)
                {
                    left++;
                }
            }

            return left;
        }

        private void Start()
        {
            ResetTriggers();
        }

        private void Update()
        {
            Evaluate();
        }

        /// <summary>
        /// 발동 눈금 (0~1). <b>조우 수를 정하는 자와 같은 자여야 한다.</b>
        ///
        /// 조우 <b>수</b>는 이미 구역 통과 거리를 548로 나눠 나온다(<see cref="DangerZone.EventsFor"/>).
        /// 그런데 <b>자리</b>는 오랫동안 진행도(목적지까지의 직선 거리)에 깔려 있었다 —
        /// 같은 것을 두 자로 잰 것이다. 직선 항로에서는 두 눈금이 거의 겹쳐 안 걸렸다.
        ///
        /// 육지가 들어와 항로가 크게 휘자 벌어졌다. 완전 우회(순다 해협으로 수마트라를 도는 길)에서
        /// 배는 1,336 km 동안 목적지에서 멀어지고, 그동안 진행도가 0에 붙는다. 그래서 유일한 조우가
        /// 위험이 실제로 있는 자리(항로의 90%)보다 <b>963 km 앞</b>에서 터졌다.
        ///
        /// 이제 지나온 <b>위험의 몫</b>으로 잰다. 두 자가 하나가 되어 그 어긋남이 구조적으로 사라진다.
        /// (측정: 963 km -> 0 km. 직진·최단·부분 우회도 158·128·146 km에서 46·24·69 km로 함께 줄었다.)
        ///
        /// 위험에 <b>거리를 아주 조금 섞는다.</b> 그래야 눈금이 도착 전에는 절대 1에 닿지 않는다.
        ///
        ///     눈금 = (지나온 위험 + w x 지나온 거리) / (전체 위험 + w x 전체 거리),  w = 0.001
        ///
        /// 섞는 이유는 둘이고, 한 식이 둘 다 푼다.
        ///
        ///   <b>노출 0.</b> 구역을 하나도 안 지나는 항로에서는 분자·분모가 거리 항만 남아
        ///   정확히 "항로 거리 몫"이 된다. 조건 분기 없이 폴백이 된다. 15쌍 전부에서 그런 항로를
        ///   그릴 수 있고 가장 싼 곳은 +0 km / -$3이라, 이건 예외가 아니라 상시 상태다.
        ///
        ///   <b>항해 도중 다시 그리기.</b> 위험을 이미 다 지난 뒤 남은 구간을 피하도록 항로를
        ///   고치면 순수 노출 눈금은 1에 붙어 버린다. 그러면 남은 조우를 놓을 자리가 없어
        ///   <b>기저 조우가 통째로 사라진다</b> — 실제로 재배치 판정이 그걸 잡아냈다.
        ///   거리 항이 있으면 눈금이 계속 올라가므로 도착 전까지 언제나 앞자리가 남는다.
        ///
        /// w가 0.001인 근거는 잰 값이다. 순수 노출 균등과 견줘 발동 자리가 완전 우회에서 2 km,
        /// 나머지 셋에서 1 km 안쪽으로만 다르다(Tools/landprobe --reschedule).
        /// 0.01로 올리면 완전 우회에서 16 km 밀린다 — 타이를 깨는 데 필요한 만큼만 섞는다.
        /// </summary>
        public float EncounterMeter(float travelled)
        {
            if (route == null)
            {
                return 0f;
            }

            if (dangerZone == null)
            {
                // 구역이 없으면 예전 뜻 그대로. 이 경로는 검사에서만 쓴다.
                return ship != null ? ship.Progress : 0f;
            }

            float routeKm = route.Distance;
            float denominator = retiredExposure + dangerZone.InsideDistance
                                + DistanceWeight * (retiredDistance + routeKm);
            if (denominator <= 0f)
            {
                return 0f;
            }

            float numerator = retiredExposure + dangerZone.MeasureInsideUpTo(route, travelled)
                              + DistanceWeight * (retiredDistance + travelled);

            return Mathf.Clamp01(numerator / denominator);
        }

        /// <summary>
        /// 눈금에 섞는 거리의 무게. 타이를 깨는 데 필요한 만큼만이다.
        ///
        /// 공개인 이유: DangerZoneCheck 가 "노출 0" 항로에서 위 식을 <b>실제 노출</b>로 다시 세워
        /// 눈금과 견준다. 탐색이 낸 항로는 노출이 정확히 0 이 아니라 0.1 km 안팎일 수 있고,
        /// 그 몫이 중간 지점 눈금을 0.485 까지 민다 — 기대값을 0.500 으로 박아 두면 그 줄이
        /// 씨앗 자료에 따라 통과와 실패를 오간다 (2026-09-09 실패, 09-14 통과, 같은 코드).
        /// </summary>
        public const float DistanceWeight = 0.001f;

        /// <summary>
        /// 이미 지나온 위험·거리. <b>항로를 다시 그려도 살아남는다.</b>
        ///
        /// 항로를 고치면 RebaseRouteToShip이 출발점을 배 자리로 옮기고 TraveledDistance를
        /// 0으로 되돌린다. 눈금이 지나온 거리에서 나오므로, 이월이 없으면 <b>눈금도 0이 된다</b> —
        /// 남은 임계값이 "남은 위험의 몫"으로 다시 매겨지고 배는 그 앞에 선다.
        ///
        /// 그러면 경유점 하나를 항로 위에 찍었다 지우는 것만으로 조우를 넘길 수 있다.
        /// 기하가 안 바뀌니 추가 거리도 연료도 0이다. 재 봤더니 15~18번 반복하면
        /// 정원 4회짜리 계약이 1회가 됐다(무개입 기준 +$28,800). 5-5에서 눈금을 바꾸며 생긴 구멍이다.
        ///
        /// <b>재설정은 항로를 바꾸는 것이지 이미 항해한 사실을 지우는 것이 아니다.</b>
        /// 그래서 지나온 몫을 들고 간다. 기하를 안 바꾸는 재설정에서는 분자·분모에 같은 값이
        /// 들어가고 빠져서 눈금이 <b>정확히 이어진다</b>(CheckRebaseSkip이 값으로 확인한다).
        /// </summary>
        private float retiredExposure;
        private float retiredDistance;

        /// <summary>재설정을 몇 번 봤는지. 알려 주지 않고 다시 그린 자리를 잡는다.</summary>
        private int seenRebaseCount;

        /// <summary>
        /// 항로를 다시 그리기 <b>직전에</b> 부른다. 지금까지 지나온 몫을 이월한다.
        ///
        /// RouteEditor가 재설정 직전에 부르는 것이 정확하다. 그 자리를 놓친 호출은
        /// <see cref="SyncRebase"/>가 RebaseCount를 보고 뒤늦게 잡는다 — 한 프레임만큼 어긋나지만
        /// 눈금이 0으로 떨어지는 것보다는 낫다.
        /// </summary>
        public void RetireForRebase()
        {
            if (ship == null || route == null)
            {
                return;
            }

            retiredExposure += dangerZone != null
                ? dangerZone.MeasureInsideUpTo(route, ship.TraveledDistance)
                : 0f;
            retiredDistance += ship.TraveledDistance;
            seenRebaseCount = ship.RebaseCount + 1;
        }

        /// <summary>알려 주지 않고 다시 그린 재설정을 뒤늦게 잡는다.</summary>
        private void SyncRebase()
        {
            if (ship == null)
            {
                return;
            }

            if (ship.RebaseCount != seenRebaseCount)
            {
                // 이 자리는 이월할 값을 이미 잃었다(TraveledDistance가 0으로 돌아갔다).
                // 눈금이 뒤로 가지 않게 최소한 지금 값은 지킨다.
                seenRebaseCount = ship.RebaseCount;
            }
        }

        /// <summary>지금 배 위치에서의 발동 눈금.</summary>
        public float EncounterMeter() =>
            EncounterMeter(ship != null ? ship.TraveledDistance : 0f);

        /// <summary>
        /// 다음 해적 조우가 항로상 어디인지. 아직 발동하지도 폭풍에 넘기지도 않은 첫 지점이다.
        /// </summary>
        public bool TryGetNextEncounter(out float routeDistance, out string label)
        {
            routeDistance = 0f;
            label = null;

            if (fired == null || route == null || ship == null)
            {
                return false;
            }

            for (int i = 0; i < triggerProgress.Length && i < fired.Length; i++)
            {
                if (fired[i])
                {
                    continue;
                }

                if (!EncounterSchedule.TryFindDistanceForMeter(
                        route, EncounterMeter,
                        triggerProgress[i], ship.TraveledDistance, out routeDistance))
                {
                    continue;
                }

                label = $"해적 조우 (위험 {triggerProgress[i] * 100f:F0}% 지점)";
                return true;
            }

            return false;
        }

        /// <summary>발동 기록을 지운다. 검증 코드가 항해를 되돌릴 때도 쓴다.</summary>
        public void ResetTriggers()
        {
            fired = new bool[triggerProgress.Length];
            FiredCount = 0;
            ConsumedCount = 0;
            plannedWhenLaid = -1;

            // 새 계약이면 지나온 몫도 없다. 안 지우면 다음 계약의 눈금이 시작부터 올라가 있다.
            retiredExposure = 0f;
            retiredDistance = 0f;
            seenRebaseCount = ship != null ? ship.RebaseCount : 0;
        }

        /// <summary>진행도를 확인하고 필요하면 이벤트를 발동한다. Update와 분리해 재생 없이도 돌린다.</summary>
        public void Evaluate()
        {
            if (fired == null || fired.Length != triggerProgress.Length)
            {
                fired = new bool[triggerProgress.Length];
            }

            // 전투 중에는 항해가 멈춰 있지만, 상태가 확실할 때만 다음 발동을 허용한다.
            if (combatSession != null && combatSession.Phase != VoyagePhase.Sailing)
            {
                return;
            }

            if (route.ContractDistance <= 0f)
            {
                return;
            }

            SyncRebase();

            // 눈금은 "위험을 얼마나 지났나"다. 조우 수를 정하는 자와 같은 자를 쓴다.
            float progress = EncounterMeter();

            if (dangerZone != null)
            {
                RebuildFromZone(progress);
            }

            for (int i = 0; i < triggerProgress.Length; i++)
            {
                if (fired[i] || progress < triggerProgress[i])
                {
                    continue;
                }

                fired[i] = true;

                FiredCount++;
                string reason = $"해적 조우 #{FiredCount} (위험 {triggerProgress[i] * 100f:F0}% 지점)";

                // 허브가 배속을 1x로 되돌리고, 그다음 전투로 들어간다.
                if (eventHub != null)
                {
                    eventHub.RaiseEvent(reason);
                }

                if (combatSession != null)
                {
                    combatSession.BeginCombat(reason);
                }

                // 한 프레임에 하나만 발동시킨다. 진행도가 크게 뛰어도 전투가 겹치지 않는다.
                return;
            }
        }

        /// <summary>
        /// 남은 발동 지점을 지금 항로에 맞춰 다시 깐다.
        ///
        /// 항해 도중에 항로를 바꿔도 즉시 반영된다 — 지금 우회하면 남은 조우가 줄어야
        /// "위험을 피한다"는 말이 성립한다. 계약 시작 때 한 번만 정하면, 구역에 들어간 뒤
        /// 빠져나오는 판단이 아무 의미가 없어진다.
        ///
        /// 이미 발동한 것은 건드리지 않고, 남은 몫만 지금 위치와 도착 사이에 고르게 편다.
        /// 출항 직후(진행도 0, 3회)에는 0.25 · 0.5 · 0.75가 나와 예전과 같다.
        ///
        /// 횟수가 바뀔 때만 다시 깐다. 매 프레임 다시 깔면 남은 지점이 배보다 항상 앞에 놓여
        /// 진행도가 영원히 따라잡지 못한다 — 이벤트가 한 번도 발동하지 않는다.
        /// </summary>
        private void RebuildFromZone(float progress)
        {
            int planned = PlannedEvents;
            if (planned == plannedWhenLaid)
            {
                return;
            }

            plannedWhenLaid = planned;

            // 발동한 것과 폭풍이 가져간 것 둘 다 '이미 쓴 자리'다.
            // FiredCount만 세면 폭풍이 가져간 지점이 다시 살아나 정원이 늘어난다.
            int resolved = FiredCount + ConsumedCount;
            int remaining = Mathf.Max(0, planned - resolved);

            // 남은 지점은 지금 진행도보다 **앞에만** 놓는다.
            //
            // 진행도와 같거나 뒤에 놓으면 바로 다음 줄의 발동 검사(progress >= triggerProgress[i])가
            // 그 프레임에 통과해 버린다. 진행도 1.0에서는 남은 폭이 0이라 남은 몫이 전부 1.0에
            // 얹혔고, 그래서 도착과 동시에 조우가 열려 계약이 전투 도중에 끝났다.
            //
            // 앞에 자리가 없으면 버린다. 남은 항로가 없는데 조우를 치르게 할 방법은 없고,
            // 억지로 끼워 넣으면 그게 정확히 "도착 지점 발동"이 된다.
            // 진행도가 1을 넘어 폭이 음수가 되는 경우도 같은 자리에서 함께 걸린다.
            var laid = new List<float>(remaining);
            float span = 1f - progress;

            // 정박했으면 남은 항로가 없다. 진행도만 보면 이 자리를 놓친다 —
            // 배가 항로 끝에 닿아도 목적지까지의 직선 거리가 부동소수로 0이 아니라
            // 폭이 아주 조금 남고, 거기에 지점이 하나 얹혀 영원히 결판나지 않는 조우가 된다.
            bool arrived = ship != null && ship.IsDocked;

            if (span > 0f && !arrived)
            {
                for (int i = 0; i < remaining; i++)
                {
                    float at = progress + span * (i + 1f) / (remaining + 1f);

                    // 폭이 아주 좁으면 더해도 값이 그대로일 수 있다. 그건 앞에 놓은 게 아니다.
                    // 균등 배치라 뒤로 갈수록 멀어지므로, 여기서 걸리면 그 뒤도 볼 것 없다.
                    if (at <= progress)
                    {
                        break;
                    }

                    laid.Add(at);
                }
            }

            if (laid.Count < remaining)
            {
                Debug.Log($"[이벤트] 남은 조우 {remaining - laid.Count}회를 버렸다 — " +
                          $"위험 {progress * 100f:F1}% 앞에 놓을 자리가 없다 " +
                          $"({(arrived ? "정박함" : $"남은 폭 {Mathf.Max(0f, span) * 100f:F2}%")})");
            }

            var next = new float[resolved + laid.Count];
            var nextFired = new bool[next.Length];

            for (int i = 0; i < resolved; i++)
            {
                next[i] = i < triggerProgress.Length ? triggerProgress[i] : 0f;
                nextFired[i] = true;
            }

            for (int i = 0; i < laid.Count; i++)
            {
                next[resolved + i] = laid[i];
            }

            triggerProgress = next;
            fired = nextFired;
        }
    }
}
