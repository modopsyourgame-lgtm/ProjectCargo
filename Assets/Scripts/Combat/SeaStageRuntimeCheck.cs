#if UNITY_EDITOR
using System;
using System.Collections;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 바다 무대가 상시 떠 있는 구조와 배속에 따른 시점 전환을 재생 모드에서 확인한다.
    ///
    /// 씬 로드·카메라 활성화·코루틴은 전부 재생 중에만 일어나므로 배치 검증으로는 안 잡힌다.
    /// 3단계에서 구조가 바뀐 지점이라 여기서 한 번 통째로 훑는다.
    ///
    /// 환경변수 VOYAGE_STAGE_CHECK=1 일 때만 동작한다.
    /// </summary>
    [PlayModeCheck("VOYAGE_STAGE_CHECK")]
    public static class SeaStageRuntimeCheck
    {
        /// <summary>이 검사를 켜는 환경변수 이름. 진입점이 같은 이름을 켜야 짝이 맞는다.</summary>
        public const string Flag = "VOYAGE_STAGE_CHECK";

        private const float TimeoutSeconds = 30f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Environment.GetEnvironmentVariable(Flag) != "1")
            {
                return;
            }

            var host = new GameObject("SeaStageRuntimeCheck");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Runner>();
        }

        private class Runner : MonoBehaviour
        {
            private int failures;
            private int verdicts;
            private bool done;

            private IEnumerator Start()
            {
                var loader = FindFirstObjectByType<SeaStageLoader>();
                var session = FindFirstObjectByType<CombatSession>();
                var view = FindFirstObjectByType<ViewDirector>();
                var accelerator = FindFirstObjectByType<TimeAccelerator>();

                if (loader == null || session == null || view == null || accelerator == null)
                {
                    Fail($"컴포넌트 누락 — loader {loader != null} / session {session != null} / " +
                         $"view {view != null} / accel {accelerator != null}");
                    yield break;
                }

                // ① 무대가 출항과 함께 올라오는지
                float waited = 0f;
                while (!loader.IsReady && waited < TimeoutSeconds)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                var stage = FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);
                Report($"출항 직후 — 무대 로드 {loader.IsStageLoaded} / 준비 {loader.IsReady} " +
                       $"({waited:F1}초) / 모드 {(stage != null ? stage.Mode.ToString() : "없음")}",
                       loader.IsStageLoaded && stage != null && stage.Mode == SeaMode.Sailing);

                // ② 항해 중에는 보트가 하나도 없어야 한다
                var squad = FindFirstObjectByType<PirateSquad>(FindObjectsInactive.Include);
                int awake = CountActiveBoats(squad);
                Report($"항해 중 보트가 없다 — {awake}척 / 편대 컴포넌트 켜짐 {squad.enabled}" +
                       $"{(awake == 0 && !squad.enabled ? string.Empty : " — 출항과 동시에 보트가 나온다")}",
                       awake == 0 && !squad.enabled);

                // ③ 시작 배속이 1x이고 시점이 3인칭인지
                Report($"시작 배속 {accelerator.Multiplier:0.#}x / 시점 {view.Mode}",
                       Mathf.Approximately(accelerator.Multiplier, 1f) && view.Mode == ViewMode.Sea);

                // ④ 배속을 올리면 지도로, 내리면 3인칭으로
                yield return CheckViewSwitch(view, accelerator, 3, ViewMode.Map, "8x");
                yield return CheckViewSwitch(view, accelerator, 1, ViewMode.Sea, "2x");
                yield return CheckViewSwitch(view, accelerator, 2, ViewMode.Map, "4x");
                yield return CheckViewSwitch(view, accelerator, 0, ViewMode.Sea, "1x");

                // ⑤ 전투 진입이 씬을 올리지 않고 보트만 스폰하는지
                session.BeginCombat("무대 검증");
                waited = 0f;
                while (session.Phase != VoyagePhase.Combat && waited < TimeoutSeconds)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                awake = CountActiveBoats(squad);
                Report($"전투 진입 — Phase {session.Phase} / 무대 로드 {loader.IsStageLoaded} / " +
                       $"모드 {stage.Mode} / 보트 {awake}척",
                       session.Phase == VoyagePhase.Combat && loader.IsStageLoaded && awake > 0);

                // ⑥ 복귀하면 보트가 치워지고 무대는 남는지
                session.EndCombat("무대 검증 종료");
                waited = 0f;
                while (session.Phase != VoyagePhase.Sailing && waited < TimeoutSeconds)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                awake = CountActiveBoats(squad);
                Report($"전투 복귀 — Phase {session.Phase} / 무대 로드 {loader.IsStageLoaded} / " +
                       $"모드 {stage.Mode} / 보트 {awake}척",
                       session.Phase == VoyagePhase.Sailing && loader.IsStageLoaded && awake == 0);

                yield return CheckMinimap(view, accelerator);

                Finish();
            }

            /// <summary>
            /// 미니맵 축소·확대와 조작 잠금. 배속 전환과 수동 확대를 섞어도 상태가 꼬이지 않아야 한다.
            /// </summary>
            private IEnumerator CheckMinimap(ViewDirector view, TimeAccelerator accelerator)
            {
                var minimap = FindFirstObjectByType<MinimapView>();
                var mapController = FindFirstObjectByType<TopDownCameraController>();
                if (minimap == null || mapController == null)
                {
                    Report($"미니맵을 찾았다 — 미니맵 {minimap != null} / 지도 조작 {mapController != null}",
                           false);
                    yield break;
                }

                Camera map = mapController.targetCamera;

                // ⓐ 1x 3인칭에서 미니맵이 우측 상단에 뜨고 조작이 막혀 있는지
                accelerator.SelectStep(0);
                yield return WaitForView(view, ViewMode.Sea);

                Rect pixels = map.pixelRect;
                Rect want = minimap.MinimapPixelRect;
                bool placed = Mathf.Abs(pixels.x - want.x) < 2f
                              && Mathf.Abs(pixels.y - want.y) < 2f
                              && Mathf.Abs(pixels.width - want.width) < 2f
                              && Mathf.Abs(pixels.height - want.height) < 2f;

                Report($"미니맵 위치 — 실제 ({pixels.x:F0},{pixels.y:F0}) " +
                       $"{pixels.width:F0}×{pixels.height:F0} / 기대 ({want.x:F0},{want.y:F0}) " +
                       $"{want.width:F0}×{want.height:F0}", placed);

                Report($"미니맵 조작 잠금 — inputEnabled {mapController.inputEnabled}" +
                       $"{(mapController.inputEnabled ? " — 미니맵에서 줌·패닝이 먹는다" : string.Empty)}",
                       !mapController.inputEnabled);

                // 경유점 편집은 전체 화면에서만 된다.
                var editor = FindFirstObjectByType<RouteEditor>();
                Report($"미니맵 편집 잠금 — CanEdit {editor.CanEdit}" +
                       $"{(editor.CanEdit ? " — 미니맵에서 경유점이 찍힌다" : string.Empty)}",
                       !editor.CanEdit);

                // ⓑ 클릭으로 펴면 전체 화면이 되고 조작이 풀리는지. 배속은 그대로여야 한다.
                minimap.Expand();
                yield return WaitForView(view, ViewMode.Map);

                bool full = Mathf.Approximately(map.rect.width, 1f)
                            && Mathf.Approximately(map.rect.height, 1f);
                bool speedKept = Mathf.Approximately(accelerator.Multiplier, 1f);

                Report($"확대 후 편집 가능 — CanEdit {editor.CanEdit}", editor.CanEdit);

                Report($"수동 확대 — 전체화면 {full} / 조작 {mapController.inputEnabled} / " +
                       $"시점 {view.Mode} / 배속 {accelerator.Multiplier:0.#}x",
                       full && mapController.inputEnabled && view.Mode == ViewMode.Map && speedKept);

                // 펴진 상태에서는 줌·F 리셋이 기존대로 동작해야 한다.
                float before = map.orthographicSize;
                mapController.ZoomAtViewport(new Vector2(0.5f, 0.5f), 200f);
                float zoomed = map.orthographicSize;
                mapController.FocusRoute();
                float focused = map.orthographicSize;

                Report($"확대 상태 조작 — 줌 {before:F0} → {zoomed:F0} / F 리셋 → {focused:F0}",
                       !Mathf.Approximately(before, zoomed) && focused > 0f);

                // ⓒ 다시 누르면 3인칭으로 복귀
                minimap.Collapse(instant: false);
                yield return WaitForView(view, ViewMode.Sea);

                Report($"수동 축소 — 시점 {view.Mode} / 미니맵 보임 {minimap.IsMinimapVisible}",
                       view.Mode == ViewMode.Sea && minimap.IsMinimapVisible);

                // ⓓ 가속으로 편 지도는 수동 플래그를 건드리지 않아야 한다
                accelerator.SelectStep(3);
                yield return WaitForView(view, ViewMode.Map);

                Report($"가속 지도 — 시점 {view.Mode} / 수동확대 {view.ManualExpanded}",
                       view.Mode == ViewMode.Map && !view.ManualExpanded);

                accelerator.SelectStep(0);
                yield return WaitForView(view, ViewMode.Sea);

                Report($"가속 해제 — 시점 {view.Mode} / 미니맵 보임 {minimap.IsMinimapVisible}",
                       view.Mode == ViewMode.Sea && minimap.IsMinimapVisible);
            }

            private IEnumerator WaitForView(ViewDirector view, ViewMode expected)
            {
                float waited = 0f;
                while ((view.Mode != expected || view.IsSwitching) && waited < TimeoutSeconds)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                yield return null;
            }

            /// <summary>배속을 바꾸고 시점이 따라오는지 본다. 페이드가 끝날 때까지 기다린다.</summary>
            private IEnumerator CheckViewSwitch(
                ViewDirector view, TimeAccelerator accelerator, int step, ViewMode expected, string label)
            {
                accelerator.SelectStep(step);

                float waited = 0f;
                while ((view.Mode != expected || view.IsSwitching) && waited < TimeoutSeconds)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                // 지도 카메라는 끄지 않는다. 3인칭에서는 미니맵으로 구석에 그려질 뿐이다.
                var minimap = FindFirstObjectByType<MinimapView>();
                bool seaActive = view.seaCameraObject != null && view.seaCameraObject.activeSelf;
                bool fullScreen = minimap != null && minimap.IsFullScreen;
                bool ok = view.Mode == expected
                          && seaActive == (expected == ViewMode.Sea)
                          && fullScreen == (expected == ViewMode.Map);

                Report($"{label} → 시점 {view.Mode} ({waited:F2}초) / " +
                       $"바다 카메라 {seaActive} / 지도 전체화면 {fullScreen}", ok);
            }

            private static int CountActiveBoats(PirateSquad squad)
            {
                if (squad == null)
                {
                    return 0;
                }

                int count = 0;
                foreach (PirateBoat boat in squad.boats)
                {
                    if (boat != null && boat.gameObject.activeSelf) { count++; }
                }

                return count;
            }

            private void Fail(string message)
            {
                Report(message, false);
                Finish();
            }

            /// <summary>
            /// 판정 한 줄. 다른 검사와 같은 꼴이다.
            ///
            /// 전에는 판정을 문자열 안에서 지어냈다. 화면에는 똑같이 보이지만 셀 데가 없어서,
            /// 실패가 몇 건이든 배치 종료 코드가 0이었다 — 로그에는 "실패"가 찍히는데
            /// 프로세스는 성공이라고 답하는 상태다. 종료 코드만 보는 쪽에서는 통과와 같다.
            /// </summary>
            private void Report(string message, bool passed)
            {
                verdicts++;
                if (!passed)
                {
                    failures++;
                }

                Debug.Log($"[무대검증] {message} / {(passed ? "통과" : "실패")}");
            }

            private void Finish()
            {
                if (done)
                {
                    return;
                }

                done = true;

                // 한 줄도 안 찍고 끝난 경로는 통과가 아니라 실패다 — 대상에 닿지 않았다는 뜻이다.
                if (verdicts == 0)
                {
                    Debug.LogError("[무대검증] 판정을 한 줄도 남기지 않았다 — 대상에 닿지 않았다 / 실패");
                    failures++;
                }

                Debug.Log($"[무대검증] 끝 — 판정 {verdicts}줄 / 실패 {failures}건");
                PlayCheckExit.Finish("무대검증", Flag, failures);
            }
        }
    }
}
#endif
