#if UNITY_EDITOR
using System;
using System.Collections;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 폭풍과 단축키가 실제 재생 모드에서 도는지 확인한다.
    ///
    /// 배치모드 검증만으로 완료라고 보고했다가 두 번 틀렸다.
    ///   - 미니맵: IsMinimapVisible을 고쳤지만 카메라를 실제로 끄는 것은 ApplyRect 안의
    ///     별도 분기였다. 조건이 두 곳에 있었고 한쪽만 고쳤다.
    ///   - 단축키: 눌러도 아무 일이 없었다. 배치모드는 메서드를 직접 부르니 드러나지 않는다.
    ///
    /// 공통점은 "코드가 맞는가"만 봤다는 것이다. 여기서는 "재생에서 그 코드에 닿는가"를 본다.
    /// 환경변수 VOYAGE_STORM_CHECK=1 일 때만 동작한다.
    /// </summary>
    [PlayModeCheck("VOYAGE_STORM_CHECK")]
    public static class StormRuntimeCheck
    {
        /// <summary>이 검사를 켜는 환경변수 이름. 진입점이 같은 이름을 켜야 짝이 맞는다.</summary>
        public const string Flag = "VOYAGE_STORM_CHECK";

        private const float TimeoutSeconds = 180f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Environment.GetEnvironmentVariable(Flag) != "1")
            {
                return;
            }

            var host = new GameObject("StormRuntimeCheck");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Runner>();
        }

        private class Runner : MonoBehaviour
        {
            private int failures;

            private IEnumerator Start()
            {
                // 바다 무대가 additive로 올라오고 연결이 채워질 때까지 기다린다.
                float waited = 0f;
                SeaStageLoader loader = null;
                while (waited < 20f)
                {
                    loader = FindFirstObjectByType<SeaStageLoader>();
                    if (loader != null && loader.IsReady)
                    {
                        break;
                    }

                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                var shortcuts = FindFirstObjectByType<VoyageTestShortcuts>();
                var ship = FindFirstObjectByType<ShipController>();
                var minimap = FindFirstObjectByType<MinimapView>();
                var session = FindFirstObjectByType<CombatSession>();
                var trigger = FindFirstObjectByType<StormTrigger>();
                SeaStage stage = loader != null ? loader.Stage : null;

                if (shortcuts == null || ship == null || minimap == null
                    || session == null || trigger == null || stage == null)
                {
                    Fail($"컴포넌트 누락 — 단축키 {shortcuts != null} / 배 {ship != null} / " +
                         $"미니맵 {minimap != null} / 세션 {session != null} / " +
                         $"폭풍발동 {trigger != null} / 무대 {stage != null}");
                    Finish();
                    yield break;
                }

                Debug.Log($"[폭풍런타임] 시작 — 무대 준비 {loader.IsReady} / " +
                          $"단축키 켜짐 {shortcuts.enableShortcuts} / " +
                          $"폭풍 연결 {(trigger.storm != null ? "있음" : "없음")}");

                yield return CheckShortcutUpdate(shortcuts);
                yield return CheckSkip(shortcuts, ship, session, trigger);
                yield return CheckMinimapDuringStorm(minimap, session, stage, ship);

                Finish();
            }

            /// <summary>단축키 컴포넌트의 Update가 재생에서 실제로 돌고 있는지.</summary>
            private IEnumerator CheckShortcutUpdate(VoyageTestShortcuts shortcuts)
            {
                int before = shortcuts.UpdateCount;
                yield return null;
                yield return null;
                yield return null;
                int after = shortcuts.UpdateCount;

                Report($"단축키 Update 도달 — {before} → {after}회", after > before);
            }

            /// <summary>F10 경로가 실제로 배를 옮기는지. 키 대신 같은 메서드를 부른다.</summary>
            private IEnumerator CheckSkip(
                VoyageTestShortcuts shortcuts, ShipController ship,
                CombatSession session, StormTrigger trigger)
            {
                float before = ship.TraveledDistance;
                shortcuts.SkipToNextEncounter();
                yield return null;

                float after = ship.TraveledDistance;
                Report($"다음 조우까지 건너뛰기 — {before:F0} → {after:F0} unit", after > before + 1f);

                // 그 자리에서 사건이 실제로 열리는지 기다린다.
                float waited = 0f;
                while (session.Phase == VoyagePhase.Sailing && waited < 20f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                Report($"건너뛴 자리에서 사건 발동 — {session.Phase} / " +
                       $"폭풍 여부 {session.IsStorm} / {waited:F1}초", session.Phase != VoyagePhase.Sailing);
            }

            /// <summary>폭풍 중에 미니맵 카메라가 실제로 켜져 있는지.</summary>
            private IEnumerator CheckMinimapDuringStorm(
                MinimapView minimap, CombatSession session, SeaStage stage, ShipController ship)
            {
                // 무대가 실제로 폭풍 상태가 될 때까지 기다린다.
                //
                // session.IsStorm만 보면 페이드가 도는 EnteringCombat 구간을 잡는다.
                // 그때는 아직 BeginStorm이 불리기 전이라 속도 상한도 날씨도 걸려 있지 않다 —
                // 그 시점에 확인하면 "통과"가 아무것도 증명하지 않는다.
                float waited = 0f;
                while (stage.Mode != SeaMode.Storm && waited < 60f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                if (stage.Mode != SeaMode.Storm)
                {
                    Report($"폭풍 상태에 들어가지 못했다 (무대 {stage.Mode})", false);
                    yield break;
                }

                // 몇 프레임 더 돌려 ApplyRect와 손상 누적이 반영되게 한다.
                for (int i = 0; i < 5; i++)
                {
                    yield return null;
                }

                Camera camera = minimap.mapController != null
                    ? minimap.mapController.targetCamera : null;

                bool visible = minimap.IsMinimapVisible;
                bool cameraOn = camera != null && camera.enabled;

                Report($"폭풍 중 미니맵 — IsMinimapVisible {visible} / 카메라 켜짐 {cameraOn} / " +
                       $"무대 모드 {stage.Mode}", visible && cameraOn);

                bool capped = Mathf.Abs(stage.helm.SpeedCap - stage.storm.speedFactor) < 0.01f;
                Report($"폭풍 중 속도 상한 — {stage.helm.SpeedCap:0.##} " +
                       $"(설정 {stage.storm.speedFactor:0.##}) / " +
                       $"현재 속도 {stage.helm.CurrentSpeed:F1} m/s", capped);

                bool weatherOn = stage.weather != null && stage.weather.IsActive;
                Report($"폭풍 중 날씨 — 안개 {RenderSettings.fogDensity:F5} / " +
                       $"적용 {weatherOn}", weatherOn);

                bool damaging = stage.storm.Damage > 0f;
                Report($"폭풍 중 손상 누적 — {stage.storm.Damage:F2} / " +
                       $"총량 {stage.storm.totalDamage:F1} / 선체 {stage.helm.HullIntegrity:F1}", damaging);

                Debug.Log($"[폭풍런타임] 폭풍 상태 — 통과 {stage.storm.Progress * 100f:F0}% / " +
                          $"통과 거리 {stage.storm.crossingDistance:F0} m");
            }

            private void Report(string message, bool passed)
            {
                if (!passed)
                {
                    failures++;
                }

                Debug.Log($"[폭풍런타임] {message} / {(passed ? "통과" : "실패")}");
            }

            private void Fail(string message)
            {
                failures++;
                Debug.LogError($"[폭풍런타임] {message}");
            }

            private void Finish()
            {
                Debug.Log($"[폭풍런타임] 끝 — 실패 {failures}건");
                PlayCheckExit.Finish("폭풍런타임", Flag, failures);
            }
        }
    }
}
#endif
