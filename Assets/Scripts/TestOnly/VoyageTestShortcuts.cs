using System.Collections.Generic;
using ProjectCargo.Combat;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectCargo.Voyage
{
    // ─────────────────────────────────────────────────────────────────────
    //  테스트 전용. 정식 빌드에서 통째로 제거할 것.
    //
    //  이 파일 하나만 지우고 VoyageSceneBuilder의 CreateTestShortcuts 호출을
    //  빼면 끝나도록 짜 두었다. 다른 곳에 손댄 데가 없다 —
    //  전부 ShipController.Advance와 PirateEventScheduler의 기존 공개 API만 쓴다.
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 한 판 11분을 기다리지 않고 결과 패널과 전투를 확인하기 위한 단축키.
    ///
    /// F9  즉시 정박  — 남은 이벤트를 건너뛰고 목적지까지 간다. 치른 전투 기록은 남는다.
    /// F10 다음 조우 — 무엇이 먼저 오든 그 직전까지 건너뛴다. 남은 조우가 없으면 정박한다.
    ///
    /// 배를 순간이동시키지 않고 "남은 거리를 한 번에 흘려보내는" 방식이라,
    /// 정박 판정·이벤트 발동·결과 출력이 전부 평소와 같은 경로를 탄다.
    /// 좌표를 직접 찍으면 그 경로들을 건너뛰어 정작 확인하려던 것이 안 돌아간다.
    /// </summary>
    public class VoyageTestShortcuts : MonoBehaviour
    {
        public ShipController ship;
        public VoyageRoute route;
        public PirateEventScheduler scheduler;
        public CombatSession combatSession;

        [Tooltip("테스트 단축키를 켤지. 정식 빌드에서는 이 컴포넌트째 사라진다")]
        public bool enableShortcuts = true;

        [Tooltip("즉시 정박")]
        public Key dockKey = Key.F9;

        [Tooltip("다음 조우 직전까지 이동")]
        public Key nextEventKey = Key.F10;

        [Tooltip("조우 지점보다 이만큼 앞에서 멈춘다 (unit). 발동은 평소 경로로 일어나게 둔다")]
        public float stopShort = 0.5f;

        /// <summary>Update가 몇 번 돌았는지. 재생 검증이 "이 코드에 닿는가"를 볼 때 쓴다.</summary>
        public int UpdateCount { get; private set; }

        private void Update()
        {
            UpdateCount++;

            if (!enableShortcuts)
            {
                return;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            // 눌린 사실 자체를 먼저 남긴다.
            // 이게 안 찍히면 키가 앱에 도달하지 않은 것이고, 찍히는데 아무 일이 없으면
            // 그다음 조건에서 걸린 것이다 — 둘을 구분하지 못해 한 번 헤맸다.
            if (keyboard[dockKey].wasPressedThisFrame)
            {
                Debug.Log($"[테스트] {dockKey} 눌림 — 즉시 정박 시도");
                SkipToDock();
            }
            else if (keyboard[nextEventKey].wasPressedThisFrame)
            {
                Debug.Log($"[테스트] {nextEventKey} 눌림 — 다음 조우 건너뛰기 시도");
                SkipToNextEncounter();
            }
        }

        /// <summary>남은 이벤트를 버리고 목적지까지 간다.</summary>
        public void SkipToDock()
        {
            if (!CanSkip("즉시 정박"))
            {
                return;
            }

            // 남은 발동 지점을 지운다. 안 지우면 진행도가 한 번에 100%가 되면서
            // 남은 이벤트가 프레임마다 하나씩 터져 전투가 줄줄이 열린다.
            int skipped = 0;
            if (scheduler != null)
            {
                skipped = Mathf.Max(0, scheduler.triggerProgress.Length - scheduler.FiredCount);
                scheduler.triggerProgress = new float[0];
                scheduler.ResetTriggers();
            }

            float before = ship.TraveledDistance;
            AdvanceTo(route.Distance);

            Debug.Log($"[테스트] 즉시 정박 — {before:F0} → {ship.TraveledDistance:F0} unit / " +
                      $"건너뛴 이벤트 {skipped}회 / 정박 {ship.IsDocked}");
        }

        /// <summary>
        /// 다음 조우 직전까지 간다. 해적이든 폭풍이든 무엇이 먼저 오든 상관하지 않는다.
        ///
        /// 종류를 여기서 나열하지 않는 것이 요점이다. 새 이벤트가 IEncounterSource만
        /// 구현하면 이 단축키가 자동으로 그것도 본다.
        /// </summary>
        public void SkipToNextEncounter()
        {
            if (!CanSkip("다음 조우"))
            {
                return;
            }

            var sources = FindObjectsByType<MonoBehaviour>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            var encounters = new List<IEncounterSource>();
            foreach (MonoBehaviour behaviour in sources)
            {
                if (behaviour is IEncounterSource source)
                {
                    encounters.Add(source);
                }
            }

            if (!EncounterSchedule.TryGetNext(encounters, out float target, out string label))
            {
                Debug.Log("[테스트] 다음 조우 — 남은 조우가 없다. 목적지까지 간다");
                SkipToDock();
                return;
            }

            float stop = target - stopShort;
            if (stop <= ship.TraveledDistance)
            {
                Debug.Log($"[테스트] 다음 조우 — 이미 코앞이다 ({label})");
                return;
            }

            float before = ship.TraveledDistance;
            AdvanceTo(stop);

            Debug.Log($"[테스트] 다음 조우 — {before:F0} → {ship.TraveledDistance:F0} unit / " +
                      $"{label} / 다음 프레임에 발동");
        }

        /// <summary>
        /// 목표 거리까지 한 번에 흘려보낸다.
        /// 배속과 기본 속도로 나눠 필요한 시간만큼을 한 스텝에 준다 — 실제로 그 시간을
        /// 항해한 것과 같은 상태가 되므로 정박 로그의 경과 시간도 말이 된다.
        /// </summary>
        private void AdvanceTo(float distance)
        {
            float remaining = distance - ship.TraveledDistance;
            float speed = ship.CurrentSpeed;

            if (remaining <= 0f || speed <= 0f)
            {
                return;
            }

            ship.Advance(remaining / speed);
        }

        private bool CanSkip(string label)
        {
            if (ship == null || route == null)
            {
                Debug.LogWarning($"[테스트] {label} — 참조가 비어 있다");
                return false;
            }

            if (ship.IsDocked)
            {
                Debug.Log($"[테스트] {label} — 이미 정박했다");
                return false;
            }

            // 전투 중에는 항해가 멈춰 있다. 여기서 건너뛰면 전투와 항해가 동시에 돈다.
            if (combatSession != null && combatSession.Phase != VoyagePhase.Sailing)
            {
                Debug.Log($"[테스트] {label} — 전투 중({combatSession.Phase})이라 무시한다");
                return false;
            }

            return true;
        }
    }
}
