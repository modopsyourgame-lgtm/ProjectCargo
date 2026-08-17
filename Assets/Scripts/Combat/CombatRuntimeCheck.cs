#if UNITY_EDITOR
using System;
using System.Collections;
using UnityEditor;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 재생 모드에서만 확인할 수 있는 것을 자동으로 돌린다 — 전투 씬의 Additive 로드와 언로드.
    /// 에디터 상태에서는 SceneManager가 씬을 올리지 않아 dry-run으로는 검증되지 않는 구간이다.
    ///
    /// 환경변수 VOYAGE_PLAYMODE_CHECK=1 일 때만 동작하며, 끝나면 에디터를 종료한다.
    /// 전체가 UNITY_EDITOR로 막혀 있어 빌드에는 들어가지 않는다.
    /// </summary>
    public static class CombatRuntimeCheck
    {
        private const float TimeoutSeconds = 30f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Environment.GetEnvironmentVariable("VOYAGE_PLAYMODE_CHECK") != "1")
            {
                return;
            }

            var host = new GameObject("CombatRuntimeCheck");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Runner>();
        }

        private class Runner : MonoBehaviour
        {
            private IEnumerator Start()
            {
                yield return null;

                var session = FindFirstObjectByType<CombatSession>();
                if (session == null)
                {
                    Fail("CombatSession을 찾지 못했다.");
                    yield break;
                }

                Debug.Log($"[런타임] 시작 상태 — Phase {session.Phase} / 무대 로드 {session.IsStageLoaded} / " +
                          $"배속 {session.timeAccelerator.Multiplier:0.#}x");

                // 실제 흐름과 같게 만들려면 이벤트가 먼저 1x로 내리고 그다음 전투가 열려야 한다.
                float speedBefore = session.timeAccelerator.Multiplier;
                var hub = FindFirstObjectByType<ProjectCargo.Voyage.VoyageEventHub>();
                hub.RaiseEvent("런타임 검증 이벤트");
                Debug.Log($"[런타임] 이벤트 직후 배속 {session.timeAccelerator.Multiplier:0.#}x " +
                          $"(진입 전 {speedBefore:0.#}x)");

                session.BeginCombat("런타임 검증");

                float waited = 0f;
                while (session.Phase != VoyagePhase.Combat && waited < TimeoutSeconds)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                if (session.Phase != VoyagePhase.Combat)
                {
                    Fail($"전투 진입이 {TimeoutSeconds}초 안에 끝나지 않았다. Phase {session.Phase}");
                    yield break;
                }

                bool loadedDuringCombat = session.IsStageLoaded;
                int stageObjects = CountCombatStageObjects();
                Debug.Log($"[런타임] 전투 중 — Phase {session.Phase} / 무대 로드 {loadedDuringCombat} / " +
                          $"무대 오브젝트 {stageObjects}개 / 배 정지 {session.ship.IsPaused} / " +
                          $"{(loadedDuringCombat && stageObjects > 0 && session.ship.IsPaused ? "통과" : "실패")}");

                // 카메라가 실제로 갈렸는지 — 지도 카메라는 꺼지고 전투 카메라만 렌더해야 한다.
                bool mapCameraOff = !session.mapCameraObject.activeSelf;
                var rig = FindFirstObjectByType<CombatCameraRig>();
                Camera combatCamera = rig != null ? rig.GetComponent<Camera>() : null;
                Debug.Log($"[런타임] 카메라 전환 — 지도 카메라 꺼짐 {mapCameraOff} / " +
                          $"전투 카메라 활성 {(combatCamera != null && combatCamera.isActiveAndEnabled)} / " +
                          $"위치 ({rig.transform.position.x:F1}, {rig.transform.position.y:F1}, {rig.transform.position.z:F1}) / " +
                          $"{(mapCameraOff && combatCamera != null && combatCamera.isActiveAndEnabled ? "통과" : "실패")}");

                session.EndCombat("런타임 검증 종료");

                waited = 0f;
                while (session.Phase != VoyagePhase.Sailing && waited < TimeoutSeconds)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                if (session.Phase != VoyagePhase.Sailing)
                {
                    Fail($"전투 종료가 {TimeoutSeconds}초 안에 끝나지 않았다. Phase {session.Phase}");
                    yield break;
                }

                bool unloaded = !session.IsStageLoaded;
                int remaining = CountCombatStageObjects();
                float speedAfter = session.timeAccelerator.Multiplier;
                Debug.Log($"[런타임] 복귀 후 — Phase {session.Phase} / 무대 로드 {session.IsStageLoaded} / " +
                          $"남은 무대 오브젝트 {remaining}개 / 배 정지 {session.ship.IsPaused} / " +
                          $"지도 카메라 켜짐 {session.mapCameraObject.activeSelf} / " +
                          $"{(unloaded && remaining == 0 && !session.ship.IsPaused && session.mapCameraObject.activeSelf ? "통과" : "실패")}");
                Debug.Log($"[런타임] 배속 복원 — 진입 전 {speedBefore:0.#}x / 복귀 후 {speedAfter:0.#}x / " +
                          $"{(Mathf.Approximately(speedBefore, speedAfter) ? "통과" : "실패")}");

                // 두 번째 진입까지 확인해야 잔여 상태가 없다는 걸 알 수 있다.
                session.BeginCombat("런타임 재진입 검증");
                waited = 0f;
                while (session.Phase != VoyagePhase.Combat && waited < TimeoutSeconds)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                Debug.Log($"[런타임] 재진입 — Phase {session.Phase} / 무대 로드 {session.IsStageLoaded} / " +
                          $"시작 {session.CombatsStarted}회 종료 {session.CombatsFinished}회 / " +
                          $"{(session.Phase == VoyagePhase.Combat && session.IsStageLoaded ? "통과" : "실패")}");

                session.EndCombat("정리");
                waited = 0f;
                while (session.Phase != VoyagePhase.Sailing && waited < TimeoutSeconds)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                Debug.Log("[런타임] 검증 종료");
                EditorApplication.Exit(0);
            }

            private static int CountCombatStageObjects()
            {
                UnityEngine.SceneManagement.Scene stage =
                    UnityEngine.SceneManagement.SceneManager.GetSceneByName("Combat");
                return stage.isLoaded ? stage.rootCount : 0;
            }

            private static void Fail(string message)
            {
                Debug.LogError($"[런타임] 실패: {message}");
                EditorApplication.Exit(1);
            }
        }
    }
}
#endif
