#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 계약이 실제로 이어지는지 확인한다. 정산 → 결과 화면 → 닫기 → 다음 계약.
    ///
    /// 소지금은 판을 이어야 뜻이 생긴다. 그런데 "닫으면 다음 계약이 열린다"는 조작이 필요한 일이라
    /// 배치 검증으로는 증명되지 않는다 — 여기서는 가상 키보드로 실제로 눌러 닫는다.
    ///
    /// 값이 화면보다 먼저여야 한다는 것도 함께 본다. 정산과 패널이 둘 다 Update에서 도는데
    /// 순서가 정해져 있지 않아, 잘못하면 정산 전 잔액이 그려진다.
    ///
    /// 환경변수 VOYAGE_CHAIN_CHECK=1 일 때만 동작한다.
    ///
    /// 배치 쪽 짝은 <c>ContractChainSimulationCheck</c>(2026-09-15)다 — 같은 흐름을 부품들의 <c>Advance</c> 로 키 없이
    /// 셋 이어 돈다. 여기가 여전히 재는 것은 <b>실제 Input System 이 "아무 키"를 받는 길</b>과 지도 위 소지금 HUD 다.
    /// </summary>
    [PlayModeCheck("VOYAGE_CHAIN_CHECK", windowOnly: true)]
    public static class ContractChainCheck
    {
        /// <summary>이 검사를 켜는 환경변수 이름. 진입점이 같은 이름을 켜야 짝이 맞는다.</summary>
        public const string Flag = "VOYAGE_CHAIN_CHECK";

        /// <summary>
        /// 이 검사가 닿는 파일들. 하나라도 바뀌면 창에서 다시 돌려야 한다.
        ///
        /// 배치에서는 건너뛰므로, 이 목록과 도장이 "언제 재 봤는지"를 대신 답한다.
        /// 목록이 좁으면 바뀌었는데도 도장이 멀쩡해 보이고, 넓으면 상관없는 수정마다
        /// 창을 켜게 된다. 판정이 실제로 무는 것들만 든다 — 결과 화면을 가상 키로 닫고 항구 화면을 눌러 계약을 고른다.
        /// </summary>
        public static readonly string[] WatchedFiles =
        {
            "Assets/Scripts/Combat/ContractChainCheck.cs",
            "Assets/Scripts/Combat/ContractResultPanel.cs",
            "Assets/Scripts/Combat/ContractSelectPanel.cs",
            "Assets/Scripts/Combat/ContractFlow.cs",
            "Assets/Scripts/Combat/ContractSummary.cs",
            "Assets/Scripts/Combat/ContractBoard.cs",
            "Assets/Scripts/Combat/PlayerFunds.cs",
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Environment.GetEnvironmentVariable(Flag) != "1")
            {
                return;
            }

            var host = new GameObject("ContractChainCheck");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Runner>();
        }

        private class Runner : MonoBehaviour
        {
            /// <summary>
            /// 전체 시간 제한. 이 검사만 없었다 — SeaStage 30초, Storm 180초, ContractRuntime 300초.
            /// 없으면 어딘가에서 멈췄을 때 배치가 영영 안 끝나고, 밖에서 죽여야 한다.
            /// </summary>
            private const float TimeoutSeconds = 300f;

            private int failures;
            private int verdicts;
            private bool done;
            private float elapsed;

            /// <summary>지금 어디까지 왔는지. 멈췄을 때 어느 자리에서 멈췄는지 알려면 필요하다.</summary>
            private string stage = "시작 전";

            private Keyboard keyboard;

            private VoyageTestShortcuts shortcuts;
            private PlayerFunds funds;
            private ContractLedger ledger;
            private ContractResultPanel panel;
            private ContractFlow flow;
            private ContractSummary summary;
            private VoyageRoute route;
            private ShipController ship;
            private ContractSelectPanel port;

            /// <summary>
            /// 본체를 직접 굴린다. 예외로 죽어도 종료가 불리는 길이다.
            ///
            /// 실제로 여기서 죽었다. 항구 화면에 계약이 0개인데 Offers[1]을 집어
            /// ArgumentOutOfRangeException이 났고, 코루틴이 그 자리에서 멈추면서 Finish에
            /// 못 갔다. 아무도 종료를 안 부르니 배치가 420초를 태우고 밖에서 죽었다.
            /// 판정 0줄과 같은 계열이다 — 죽은 검사와 아직 도는 검사가 화면에서 구별되지 않는다.
            ///
            /// try 안에서는 yield return을 못 쓴다. 그래서 MoveNext를 직접 부르고,
            /// 중첩 코루틴(yield return PressAnyKey() 같은 것)은 쌓아서 같은 자리에서 굴린다 —
            /// 유니티에 맡기면 그쪽 예외는 이 try를 그냥 지나간다.
            /// </summary>
            private IEnumerator Start()
            {
                var stack = new Stack<IEnumerator>();
                stack.Push(Body());

                while (stack.Count > 0)
                {
                    bool moved;
                    object current = null;

                    try
                    {
                        moved = stack.Peek().MoveNext();
                        if (moved)
                        {
                            current = stack.Peek().Current;
                        }
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[계약연결] 검사가 예외로 멈췄다 — {stage} / " +
                                       $"{e.GetType().Name}: {e.Message}" + Environment.NewLine + e.StackTrace);
                        failures++;
                        Finish();
                        yield break;
                    }

                    if (!moved)
                    {
                        stack.Pop();
                        continue;
                    }

                    if (current is IEnumerator nested)
                    {
                        stack.Push(nested);
                        continue;
                    }

                    yield return current;
                }

                // 본체가 끝났는데 종료를 안 불렀으면 여기서 잡는다.
                if (!done)
                {
                    Debug.LogError($"[계약연결] 본체가 끝났는데 종료를 부르지 않았다 — {stage} / 실패");
                    failures++;
                    Finish();
                }
            }

            /// <summary>
            /// 시간 안에 안 끝나면 여기서 끝낸다.
            ///
            /// 위의 예외 잡기는 죽은 경우를 잡고, 이쪽은 살아서 무언가를 영영 기다리는 경우를 잡는다.
            /// 둘 다 밖에서 보면 "안 끝난다"로 같아 보이지만 원인이 다르므로 다르게 적는다.
            /// </summary>
            private void Update()
            {
                if (done)
                {
                    return;
                }

                elapsed += Time.unscaledDeltaTime;
                if (elapsed < TimeoutSeconds)
                {
                    return;
                }

                Debug.LogError($"[계약연결] {TimeoutSeconds:F0}초 안에 끝나지 않았다 — " +
                               $"{stage} / 판정 {verdicts}줄까지 / 실패");
                failures++;
                Finish();
            }

            private IEnumerator Body()
            {
                // 배치에서는 가상 키가 게임 코드에 닿지 않는다. 돌리면 거짓 실패만 쌓인다 —
                // 실제로 여기서 실패 4건이 났는데, 창에서 같은 코드가 실패 0건이었다.
                if (Application.isBatchMode)
                {
                    done = true;
                    PlayCheckExit.Skip("계약연결", Flag,
                        "배치에서는 Input System이 재생용 이벤트를 처리하지 않는다 — " +
                        "창 있는 에디터에서 Tools/Voyage/Run Contract Chain Check (Play)로 돌릴 것");
                    yield break;
                }

                stage = "무대 준비 기다림";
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

                shortcuts = FindFirstObjectByType<VoyageTestShortcuts>();
                funds = FindFirstObjectByType<PlayerFunds>();
                ledger = FindFirstObjectByType<ContractLedger>();
                panel = FindFirstObjectByType<ContractResultPanel>();
                flow = FindFirstObjectByType<ContractFlow>();
                summary = FindFirstObjectByType<ContractSummary>();
                route = FindFirstObjectByType<VoyageRoute>();
                ship = FindFirstObjectByType<ShipController>();
                port = FindFirstObjectByType<ContractSelectPanel>();

                if (shortcuts == null || funds == null || ledger == null || panel == null
                    || flow == null || summary == null || route == null || ship == null)
                {
                    Debug.LogError($"[계약연결] 컴포넌트 누락 — 단축키 {shortcuts != null} / " +
                                   $"소지금 {funds != null} / 수지 {ledger != null} / " +
                                   $"패널 {panel != null} / 흐름 {flow != null} / " +
                                   $"집계 {summary != null} / 항로 {route != null} / 배 {ship != null}");
                    failures++;
                    Finish();
                    yield break;
                }

                keyboard = InputSystem.AddDevice<Keyboard>();
                yield return null;

                float startBalance = funds.Balance;
                string originBefore = route.origin.portName;
                string destinationBefore = route.destination.portName;

                Debug.Log($"[계약연결] 시작 — 계약 #{flow.ContractNumber} " +
                          $"{originBefore} → {destinationBefore} / " +
                          $"소지금 {ContractLedger.FormatBalance(startBalance)}");

                Report($"시작 소지금 — {ContractLedger.FormatBalance(startBalance)}",
                       Mathf.Approximately(startBalance, funds.startingFunds));

                // ── 계약을 끝낸다 ──────────────────────────────────────────
                stage = "정박까지 진행";
                shortcuts.SkipToDock();

                waited = 0f;
                while (!panel.IsShowing && waited < 30f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                if (!panel.IsShowing)
                {
                    Debug.LogError($"[계약연결] 결과 화면이 뜨지 않았다 — 정박 {ship.IsDocked} / " +
                                   $"집계 끝 {summary.IsFinished}");
                    failures++;
                    Finish();
                    yield break;
                }

                float net = funds.LastNet;
                Debug.Log($"[계약연결] 정산 — 이전 {ContractLedger.FormatBalance(funds.PreviousBalance)} / " +
                          $"순수익 {ContractLedger.FormatAmount(net)} → " +
                          $"{ContractLedger.FormatBalance(funds.Balance)} / 빚 {funds.InDebt}");

                Report($"결과 화면이 뜨기 전에 정산이 끝나 있다 — 정산 {flow.IsSettled} / " +
                       $"정산 건수 {funds.SettledContracts}",
                       flow.IsSettled && funds.SettledContracts == 1);

                Report($"이전 잔액이 시작 자금이다 — " +
                       $"{ContractLedger.FormatBalance(funds.PreviousBalance)}",
                       Mathf.Approximately(funds.PreviousBalance, startBalance));

                Report($"새 잔액 = 이전 + 순수익 — " +
                       $"{ContractLedger.FormatBalance(funds.Balance)}",
                       Mathf.Abs(funds.Balance - (startBalance + net)) < 1f);

                string column = panel.BuildLedgerColumn(amounts: false);
                Debug.Log($"[계약연결] 결과 화면 이름 컬럼\n{column}");
                Report($"화면에 이전 잔액과 새 잔액이 있다",
                       column.Contains("이전 잔액") && column.Contains("새 잔액"));

                // ── 닫는다 — 실제로 키를 눌러서 ────────────────────────────
                stage = "결과 화면 닫기 (가상 키 입력)";
                yield return PressAnyKey();

                waited = 0f;
                while (panel.IsShowing && waited < 5f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return PressAnyKey();
                }

                Report($"키를 눌러 결과 화면을 닫았다 — 떠 있음 {panel.IsShowing}", !panel.IsShowing);

                for (int i = 0; i < 5; i++)
                {
                    yield return null;
                }

                // ── 항구 화면 ──────────────────────────────────────────────
                //
                // 결과를 닫으면 곧바로 다음 계약이 열리지 않는다. 항구 화면이 먼저 뜨고,
                // 계약을 골라야 배가 움직인다 — 5-2d에서 그 사이에 화면이 들어왔다.
                stage = "항구 화면 뜨기 기다림";
                waited = 0f;
                while (port != null && !port.IsShowing && waited < 5f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                Report($"결과를 닫으면 항구 화면이 뜬다 — 떠 있음 {(port != null && port.IsShowing)}",
                       port != null && port.IsShowing);
                Report($"계약을 고르기 전에는 다음 계약이 열리지 않는다 — 계약 #{flow.ContractNumber}",
                       flow.ContractNumber == 1);
                Report($"항구 화면에 계약이 넷 뜬다 — {(port != null ? port.Offers.Count : 0)}개",
                       port != null && port.Offers.Count == ContractBoard.SlotCount);

                // 둘째 줄을 고른다. 첫 줄이면 "그냥 맨 위가 되는 것"과 구별되지 않는다.
                stage = "계약 고르기";
                const int pick = 1;

                // 앞이 실패하면 여기 목록이 비어 있다. 그냥 집으면 예외로 죽고, 죽으면
                // 남은 판정이 실패로도 안 남는다 — 로그가 그냥 끊긴다.
                // 못 간 자리를 실패로 적고 정상적으로 끝맺는다.
                if (port == null || port.Offers.Count <= pick)
                {
                    Report($"고를 계약이 있다 — {(port != null ? port.Offers.Count : 0)}개 " +
                           $"({pick}번째를 고르려 했다)", false);
                    Debug.LogError("[계약연결] 계약을 고르지 못해 그 뒤 판정 여섯 줄에 닿지 못했다 — " +
                                   "다음 계약·항로·항해 재개·소지금 이어짐·전진·지도 위 소지금");
                    Finish();
                    yield break;
                }

                Contract wanted = port.Offers[pick].Contract;
                string wantedDestination = wanted.destination.portName;
                string wantedCargo = wanted.cargoName;

                port.Advance(port.inputDelay + 0.1f, pick, ContractSelectPanel.NoButton,
                    true, ContractSelectPanel.Nav.None);
                Report($"줄을 누르면 확인이 열린다 — 선택 {port.SelectedRow} / " +
                       $"확인 {port.Confirming} / 기본 " +
                       $"{(port.ConfirmChoice == ContractSelectPanel.ButtonNo ? "아니오" : "예")}",
                       port.SelectedRow == pick && port.Confirming && port.Chosen == null
                       && port.ConfirmChoice == ContractSelectPanel.ButtonNo);

                port.Advance(port.inputDelay + 0.1f, ContractSelectPanel.NoRow,
                    ContractSelectPanel.ButtonYes, true, ContractSelectPanel.Nav.None);

                for (int i = 0; i < 5; i++)
                {
                    yield return null;
                }

                // ── 다음 계약 ──────────────────────────────────────────────
                Debug.Log($"[계약연결] 다음 계약 — #{flow.ContractNumber} " +
                          $"{route.origin.portName} → {route.destination.portName} / " +
                          $"고른 것 {wantedDestination} · {wantedCargo} / " +
                          $"진행도 {ship.TraveledDistance:F1} unit / 정박 {ship.IsDocked} / " +
                          $"소지금 {ContractLedger.FormatBalance(funds.Balance)}");

                Report($"다음 계약이 열렸다 — 계약 #{flow.ContractNumber}", flow.ContractNumber == 2);
                Report($"항로가 고른 계약을 따른다 — {route.origin.portName} → " +
                       $"{route.destination.portName} (고른 것 {wantedDestination})",
                       route.origin.portName == destinationBefore
                       && route.destination.portName == wantedDestination);
                var newSession = FindFirstObjectByType<CombatSession>();
                Report($"항해가 다시 시작됐다 — 정박 {ship.IsDocked} / 집계 끝 {summary.IsFinished} / " +
                       $"단계 {newSession?.Phase} / 멈춤 {ship.IsPaused}",
                       !ship.IsDocked && !summary.IsFinished
                       && newSession != null && newSession.Phase == VoyagePhase.Sailing
                       && !ship.IsPaused);
                Report($"소지금이 이어진다 — {ContractLedger.FormatBalance(funds.Balance)}",
                       Mathf.Abs(funds.Balance - (startBalance + net)) < 1f);

                // ── 실제로 나아가는지 ──────────────────────────────────────
                stage = "항해 재개 확인";
                float before = ship.TraveledDistance;
                waited = 0f;
                while (waited < 1.5f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                Report($"배가 다시 움직인다 — {before:F1} → {ship.TraveledDistance:F1} unit",
                       ship.TraveledDistance > before + 0.1f);

                yield return CheckFundsOnMap();

                Finish();
            }

            /// <summary>
            /// 지도를 펴도 소지금이 남아 있는지.
            ///
            /// 조타 표시는 지도를 펴면 숨긴다 — 하단 항로 문구와 겹치기 때문이다.
            /// 소지금은 반대로 지도에서 더 필요하다. 경유점을 끌면 하단에 추가 비용이 뜨는데,
            /// 그걸 감당할 수 있는지 보려면 잔액이 같은 화면에 있어야 한다.
            /// </summary>
            private IEnumerator CheckFundsOnMap()
            {
                stage = "지도 위 소지금";
                var minimap = FindFirstObjectByType<MinimapView>();
                var session = FindFirstObjectByType<CombatSession>();

                // 꺼져 있는 것도 찾는다. 없는 것과 꺼진 것을 구분하지 못하면
                // "연결 없음"이라고만 찍히고 왜 꺼졌는지는 영영 모른다.
                var hud = FindFirstObjectByType<VoyageHud>(FindObjectsInactive.Include);

                Debug.Log($"[계약연결] HUD 상태 — 찾음 {hud != null} / " +
                          $"켜짐 {(hud != null && hud.gameObject.activeInHierarchy)} / " +
                          $"소지금 연결 {(hud != null && hud.funds != null)} / " +
                          $"줄 연결 {(hud != null && hud.fundsText != null)} / " +
                          $"단계 {session?.Phase} / " +
                          $"항해 HUD {(session != null && session.sailingHudObject != null ? session.sailingHudObject.activeSelf.ToString() : "없음")}");

                if (minimap == null || hud == null || session == null || hud.fundsText == null)
                {
                    Report($"지도 위 소지금 — 연결 없음 (미니맵 {minimap != null} / " +
                           $"HUD {hud != null} / 세션 {session != null})", false);
                    yield break;
                }

                minimap.Expand();

                float waited = 0f;
                while (!minimap.IsFullScreen && waited < 5f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                for (int i = 0; i < 3; i++)
                {
                    yield return null;
                }

                bool hudOn = session.sailingHudObject != null
                             && session.sailingHudObject.activeInHierarchy;
                bool lineOn = hud.fundsText.gameObject.activeInHierarchy;

                Debug.Log($"[계약연결] 지도 위 — 전체 화면 {minimap.IsFullScreen} / " +
                          $"HUD 켜짐 {hudOn} / 소지금 줄 \"{hud.fundsText.text}\"");

                Report($"지도를 펴도 소지금이 남는다 — HUD {hudOn} / 줄 {lineOn} / " +
                       $"내용 \"{hud.fundsText.text}\"",
                       minimap.IsFullScreen && hudOn && lineOn
                       && hud.fundsText.text == hud.BuildFunds());

                minimap.Collapse(instant: true);
                yield return null;
            }

            private IEnumerator PressAnyKey()
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
            }

            private void Report(string message, bool passed)
            {
                verdicts++;
                if (!passed)
                {
                    failures++;
                }

                Debug.Log($"[계약연결] {message} / {(passed ? "통과" : "실패")}");
            }

            /// <summary>
            /// 끝맺음. 어느 길로 왔든 여기를 지나야 한다 — 정상 종료, 예외, 시간 초과 전부.
            ///
            /// 두 번 불릴 수 있다. 에디터에서는 PlayCheckExit이 재생만 끄는데 그게 즉시가 아니라
            /// 프레임 끝이라, 그 사이에 Update의 시간 초과가 또 부를 수 있다.
            /// </summary>
            private void Finish()
            {
                if (done)
                {
                    return;
                }

                done = true;

                // 한 줄도 안 찍고 끝난 경로는 통과가 아니라 실패다 —
                // 검사가 대상에 닿지 않았다는 뜻이고, 그건 아무것도 확인하지 않은 것이다.
                if (verdicts == 0)
                {
                    Debug.LogError("[계약연결] 판정을 한 줄도 남기지 않았다 — 대상에 닿지 않았다 / 실패");
                    failures++;
                }

                Debug.Log($"[계약연결] 끝 — 판정 {verdicts}줄 / 실패 {failures}건 / {elapsed:F1}초");

                // 창에서 돌았다는 것을 남긴다. 실패해도 찍는다 — 도장이 답하는 것은
                // "괜찮았는가"가 아니라 "지금 이 내용으로 재 봤는가"이다.
                PlayCheckStamp.Write(nameof(ContractChainCheck), WatchedFiles, verdicts, failures);
                Debug.Log($"[계약연결] 도장을 찍었다 — {PlayCheckStamp.PathFor(nameof(ContractChainCheck))}");

                PlayCheckExit.Finish("계약연결", Flag, failures);
            }
        }
    }
}
#endif
