using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 승선 게이지 전체를 굴린다. 갈고리 발생, 보안관 자동 배치, 약탈 판정을 맡는다.
    ///
    /// 배치 규칙이 이 단계의 핵심이다. 갈고리 하나에 1명이면 순 +1/초라 늦추기만 하고,
    /// 2명이면 순 -3/초라 확실히 막는다. 갈고리 넷에 넷을 1명씩 흩으면 전부 뚫리고,
    /// 둘에 2명씩 몰면 둘은 지키고 둘은 내준다. 무엇을 버릴지 고르는 구조다.
    /// </summary>
    public class BoardingSystem : MonoBehaviour
    {
        public CombatShipController ship;
        public PirateSquad squad;
        public SecurityTeam team;

        [Tooltip("미리 만들어 둔 갈고리. 개수가 곧 동시 최대치다")]
        public List<BoardingHook> hooks = new List<BoardingHook>();

        [Header("수치 (명세 지정)")]
        [Tooltip("밀착 후 갈고리가 걸리기까지 (초). 게이지가 0이나 100에 닿은 뒤 재시도에도 같은 시간이 든다")]
        public float hookDelay = 5f;

        [Tooltip("보트 한 척당 게이지 상승 (초당)")]
        public float fillPerSecond = 5f;

        [Tooltip("보안관 한 명당 억제력 (초당)")]
        public float suppressPerGuard = 4f;

        [Tooltip("갈고리 하나에 붙을 수 있는 최대 인원")]
        public int maxGuardsPerHook = 2;

        [Tooltip("갈고리가 버티는 선체 표면까지의 거리 (m). 이보다 멀어지면 줄이 끊긴다. " +
                 "이게 있어야 조타가 갈고리 대응 수단이 된다 — 반대로 틀어 뜯어내는 선택지")]
        public float hookMaxDistance = 25f;

        [Tooltip("같은 보트가 이 횟수만큼 끊기면 단념하고 물러난다. 없으면 끊음과 재시도가 " +
                 "무한히 반복된다 — 밀착 보트는 자동 사격 대상이 아니라 조타만으로는 처리되지 않기 때문이다")]
        public int hookGiveUpAttempts = 3;

        [Header("배치")]
        [Tooltip("갈고리 옆에 설 자리의 현측 좌표. 선체 반폭보다 살짝 안쪽")]
        public float defendLateralOffset = 15f;

        [Tooltip("갑판 위 보안관 높이 (배 기준 y)")]
        public float deckHeight = 12.9f;

        /// <summary>이번 전투에서 약탈당한 횟수.</summary>
        public int RaidCount { get; private set; }

        /// <summary>밀어내 갈고리를 떼어낸 횟수.</summary>
        public int SuppressedCount { get; private set; }

        /// <summary>거리가 벌어져 갈고리가 끊긴 횟수. 저지와 다르다 — 보트는 다시 접근한다.</summary>
        public int TornOffCount { get; private set; }

        /// <summary>끊기를 거듭 당해 단념하고 물러난 척수.</summary>
        public int GaveUpCount { get; private set; }

        /// <summary>가장 최근 알림 이후 흐른 시간 (초). 화면 표시가 이 값을 읽는다.</summary>
        public float SecondsSinceTornOff { get; private set; } = float.PositiveInfinity;

        /// <summary>가장 최근 알림 문구. "갈고리 끊음  좌현 선수" 같은 형태다.</summary>
        public string LastTornOffLabel { get; private set; }

        /// <summary>지금 걸려 있는 갈고리 수.</summary>
        public int ActiveHookCount
        {
            get
            {
                int count = 0;
                foreach (BoardingHook hook in hooks)
                {
                    if (hook != null && hook.IsActive) { count++; }
                }
                return count;
            }
        }

        private float clock;
        private readonly Dictionary<PirateBoat, float> readyAt = new Dictionary<PirateBoat, float>();

        // 보트마다 몇 번 끊겼는지. 단념 판정의 근거다.
        private readonly Dictionary<PirateBoat, int> tornOffPerBoat = new Dictionary<PirateBoat, int>();

        private void Update()
        {
            Advance(Time.deltaTime);
        }

        public void ResetSystem()
        {
            clock = 0f;
            RaidCount = 0;
            SuppressedCount = 0;
            TornOffCount = 0;
            GaveUpCount = 0;
            SecondsSinceTornOff = float.PositiveInfinity;
            LastTornOffLabel = null;
            readyAt.Clear();
            tornOffPerBoat.Clear();

            foreach (BoardingHook hook in hooks)
            {
                hook?.Detach();
            }

            foreach (SecurityGuard guard in team.guards)
            {
                if (guard != null)
                {
                    guard.AssignedHook = null;
                    guard.transform.localPosition = guard.postLocal;
                }
            }
        }

        /// <summary>한 스텝 진행한다. 재생 없이 돌릴 수 있게 Update와 분리했다.</summary>
        public void Advance(float deltaTime)
        {
            clock += deltaTime;
            SecondsSinceTornOff += deltaTime;

            ReleaseLostHooks();
            AttachNewHooks();
            AssignGuards();
            MoveGuards(deltaTime);
            AdvanceGauges(deltaTime);
        }

        /// <summary>
        /// 보트가 격파되거나 이탈하면 갈고리도 같이 풀린다.
        /// 거리가 벌어져도 끊긴다 — 줄에는 길이가 있고, 그래야 반대로 틀어 뜯는 수가 생긴다.
        ///
        /// 밀착 해제(슬롯 기준)만으로는 부족하다. 슬롯은 배와 함께 도는 좌표라
        /// 배가 반대로 틀어도 보트를 따라가서, 선체가 한참 멀어진 뒤에야 풀린다.
        /// </summary>
        private void ReleaseLostHooks()
        {
            foreach (BoardingHook hook in hooks)
            {
                if (hook == null || !hook.IsActive)
                {
                    continue;
                }

                PirateBoat boat = hook.boat;

                if (boat.IsDestroyed || boat.IsLeaving || boat.HasLeft)
                {
                    readyAt[boat] = clock + hookDelay;
                    hook.Detach();
                    continue;
                }

                // 밀착 여부가 아니라 거리로 판단한다.
                // 밀착 해제는 슬롯 기준(25 m)이라 선체가 이미 38 m쯤 멀어진 뒤에야 걸린다 —
                // 그때는 게이지가 다 찬 뒤라 조타가 대응이 되지 못한다.
                float distance = squad.DistanceToHull(boat.transform.position);
                if (distance <= hookMaxDistance)
                {
                    continue;
                }

                // 저지가 아니다. 사기는 그대로이고, 이 보트는 다시 붙으러 온다.
                TornOffCount++;
                SecondsSinceTornOff = 0f;

                string where = SideLabel(hook.transform.localPosition);
                int attempts = tornOffPerBoat.TryGetValue(boat, out int previous) ? previous + 1 : 1;
                tornOffPerBoat[boat] = attempts;

                Debug.Log($"[승선] 갈고리 끊김 — {boat.name} 선체에서 {distance:F0} m " +
                          $"(한계 {hookMaxDistance:F0} m), 게이지 {hook.Progress:F0} 소멸 / " +
                          $"{where}, 이 보트 {attempts}/{hookGiveUpAttempts}회 ({clock:F0}초)");

                hook.Detach();

                // 거듭 끊기면 단념한다. 그러지 않으면 끊음과 재시도가 영원히 반복된다.
                if (hookGiveUpAttempts > 0 && attempts >= hookGiveUpAttempts)
                {
                    GaveUpCount++;
                    LastTornOffLabel = $"단념하고 이탈  {where}";
                    Debug.Log($"[승선] 단념 — {boat.name} {hookGiveUpAttempts}회 끊겨 물러남 " +
                              $"(누적 {GaveUpCount}척, {clock:F0}초)");
                    boat.Leave("단념");
                    continue;
                }

                LastTornOffLabel = $"갈고리 끊음  {where}";
                readyAt[boat] = clock + hookDelay;
            }
        }

        /// <summary>배 기준 좌표를 "좌현 선수" 같은 문구로 바꾼다.</summary>
        public static string SideLabel(Vector3 local)
        {
            string side = local.x < 0f ? "좌현" : "우현";
            string along = local.z > 40f ? "선수" : local.z < -40f ? "선미" : "중앙";
            return $"{side} {along}";
        }

        /// <summary>밀착한 지 충분히 지난 보트에 갈고리를 건다. 자리가 없으면 대기한다.</summary>
        private void AttachNewHooks()
        {
            for (int i = 0; i < squad.ActiveCount; i++)
            {
                PirateBoat boat = squad.boats[i];
                if (boat == null || boat.IsDestroyed || !boat.IsAlongside || HasHook(boat))
                {
                    continue;
                }

                // 끊어낸 직후에는 아직 슬롯 근처라 밀착으로 잡힌다. 거리도 함께 봐야
                // 멀찍이 떨어진 보트가 5초 뒤에 다시 줄을 거는 일이 없다.
                if (squad.DistanceToHull(boat.transform.position) > hookMaxDistance)
                {
                    continue;
                }

                if (!readyAt.TryGetValue(boat, out float ready))
                {
                    // 처음 붙은 순간부터 재는 게 아니라, 밀착이 확인된 시점부터 센다.
                    readyAt[boat] = clock + hookDelay;
                    continue;
                }

                if (clock < ready)
                {
                    continue;
                }

                BoardingHook free = FindFreeHook();
                if (free == null)
                {
                    // 동시 최대치를 넘으면 물러나지 않고 자리가 날 때까지 기다린다.
                    continue;
                }

                Vector3 local = ship.transform.InverseTransformPoint(boat.transform.position);
                float side = Mathf.Sign(local.x);
                free.Attach(boat, new Vector3(side * squad.hullHalfWidth, deckHeight, local.z));

                Debug.Log($"[승선] {boat.name} 갈고리 — 배 기준 z {local.z:F0}, " +
                          $"{(side < 0f ? "좌현" : "우현")} ({clock:F0}초)");
            }
        }

        /// <summary>
        /// 갈고리마다 가장 가까운 보안관을 붙인다.
        /// 1명씩 먼저 흩고 남으면 2명째를 붙인다 — 자동은 고르게 나누고, 몰아주는 건 사람 몫이다.
        /// </summary>
        private void AssignGuards()
        {
            // 이미 맡은 갈고리는 유지한다. 매 프레임 처음부터 다시 뽑으면, 걷는 동안 거리 순위가
            // 바뀌어 배치가 뒤집히고 보안관이 왕복만 하다 화력을 잃는다.
            foreach (SecurityGuard guard in team.guards)
            {
                if (guard != null && guard.AssignedHook != null && !guard.AssignedHook.IsActive)
                {
                    guard.AssignedHook = null;
                }
            }

            foreach (BoardingHook hook in hooks)
            {
                if (hook == null)
                {
                    continue;
                }

                int claimed = 0;
                foreach (SecurityGuard guard in team.guards)
                {
                    if (guard != null && guard.AssignedHook == hook) { claimed++; }
                }
                hook.Defenders = claimed;
            }

            for (int pass = 0; pass < maxGuardsPerHook; pass++)
            {
                foreach (BoardingHook hook in hooks)
                {
                    if (hook == null || !hook.IsActive || hook.Defenders > pass)
                    {
                        continue;
                    }

                    SecurityGuard nearest = null;
                    float best = float.PositiveInfinity;

                    foreach (SecurityGuard guard in team.guards)
                    {
                        if (guard == null || !guard.gameObject.activeSelf || guard.AssignedHook != null)
                        {
                            continue;
                        }

                        float distance = Vector3.Distance(
                            guard.transform.localPosition, DefendPost(hook));
                        if (distance < best)
                        {
                            best = distance;
                            nearest = guard;
                        }
                    }

                    if (nearest != null)
                    {
                        nearest.AssignedHook = hook;
                        hook.Defenders++;
                    }
                }
            }
        }

        private void MoveGuards(float deltaTime)
        {
            foreach (SecurityGuard guard in team.guards)
            {
                if (guard == null || !guard.gameObject.activeSelf)
                {
                    continue;
                }

                Vector3 target = guard.AssignedHook != null
                    ? DefendPost(guard.AssignedHook)
                    : guard.postLocal;

                guard.MoveToward(target, deltaTime);
            }
        }

        /// <summary>도착하지 않은 보안관은 억제력을 내지 못한다.</summary>
        private void AdvanceGauges(float deltaTime)
        {
            foreach (BoardingHook hook in hooks)
            {
                if (hook == null || !hook.IsActive)
                {
                    continue;
                }

                int arrived = 0;
                foreach (SecurityGuard guard in team.guards)
                {
                    if (guard != null && guard.AssignedHook == hook && !guard.IsMoving)
                    {
                        arrived++;
                    }
                }

                hook.Defenders = arrived;
                bool raided = hook.Advance(deltaTime, fillPerSecond, suppressPerGuard);

                // 밀어내 게이지를 바닥낸 경우. 저지에 성과가 없으면 보안관을 모을 이유가 없다.
                if (hook.IsSuppressed)
                {
                    SuppressedCount++;
                    Debug.Log($"[승선] 저지 성공 — {hook.boat.name} 밀려남 (누적 {SuppressedCount}회, {clock:F0}초)");
                    hook.boat.Leave("저지");
                    hook.Detach();
                    continue;
                }

                if (!raided)
                {
                    continue;
                }

                RaidCount++;
                Debug.Log($"[약탈] 화물 상실 — {hook.boat.name} 승선 성공 (누적 {RaidCount}회, {clock:F0}초)");

                // 목적을 이룬 보트는 화물을 싣고 떠난다. 이게 없으면 붙은 보트가 영원히 남아
                // 20초마다 약탈을 반복하고 전투가 끝나지 않는다.
                hook.boat.Leave("약탈");
                hook.Detach();
            }
        }

        private Vector3 DefendPost(BoardingHook hook)
        {
            Vector3 local = hook.transform.localPosition;
            return new Vector3(Mathf.Sign(local.x) * defendLateralOffset, deckHeight, local.z);
        }

        private bool HasHook(PirateBoat boat)
        {
            foreach (BoardingHook hook in hooks)
            {
                if (hook != null && hook.boat == boat)
                {
                    return true;
                }
            }

            return false;
        }

        private BoardingHook FindFreeHook()
        {
            foreach (BoardingHook hook in hooks)
            {
                if (hook != null && !hook.IsActive)
                {
                    return hook;
                }
            }

            return null;
        }
    }
}
