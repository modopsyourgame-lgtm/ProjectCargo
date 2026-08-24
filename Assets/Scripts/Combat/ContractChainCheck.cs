#if UNITY_EDITOR
using System;
using System.Collections;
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
    /// </summary>
    [PlayModeCheck("VOYAGE_CHAIN_CHECK")]
    public static class ContractChainCheck
    {
        /// <summary>이 검사를 켜는 환경변수 이름. 진입점이 같은 이름을 켜야 짝이 맞는다.</summary>
        public const string Flag = "VOYAGE_CHAIN_CHECK";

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
            private int failures;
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

            private IEnumerator Start()
            {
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
                const int pick = 1;
                Contract wanted = port.Offers[pick].Contract;
                string wantedDestination = wanted.destination.portName;
                string wantedCargo = wanted.cargoName;

                port.Advance(port.inputDelay + 0.1f, pick, clicked: true);
                Report($"한 번 누르면 확인을 기다린다 — 선택 {port.SelectedRow} / " +
                       $"확인대기 {port.AwaitingConfirm}",
                       port.SelectedRow == pick && port.AwaitingConfirm && port.Chosen == null);

                port.Advance(port.inputDelay + 0.1f, pick, clicked: true);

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
                if (!passed)
                {
                    failures++;
                }

                Debug.Log($"[계약연결] {message} / {(passed ? "통과" : "실패")}");
            }

            private void Finish()
            {
                Debug.Log($"[계약연결] 끝 — 실패 {failures}건");
                PlayCheckExit.Finish("계약연결", Flag, failures);
            }
        }
    }
}
#endif
