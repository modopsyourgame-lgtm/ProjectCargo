#if UNITY_EDITOR
using System;
using System.Collections;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 정박 결과가 실제 재생 모드에서 나오는지 확인한다.
    ///
    /// 배치모드 하네스는 Advance를 직접 부르지만, 재생에서는 Update가 부른다.
    /// 둘 사이에 차이가 있으면 여기서만 드러난다 — 실제로 그 차이 때문에 결과가 안 나왔다.
    ///
    /// 10분을 기다릴 수 없으므로 항로 속도를 올려 압축한다. 정박 판정과 출력 경로는 그대로다.
    /// 환경변수 VOYAGE_CONTRACT_CHECK=1 일 때만 동작한다.
    /// </summary>
    public static class ContractRuntimeCheck
    {
        private const float TimeoutSeconds = 300f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Environment.GetEnvironmentVariable("VOYAGE_CONTRACT_CHECK") != "1")
            {
                return;
            }

            var host = new GameObject("ContractRuntimeCheck");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Runner>();
        }

        private class Runner : MonoBehaviour
        {
            private IEnumerator Start()
            {
                yield return null;

                var ship = FindFirstObjectByType<ShipController>();
                var summary = FindFirstObjectByType<ContractSummary>();
                var scheduler = FindFirstObjectByType<PirateEventScheduler>();
                var panel = FindFirstObjectByType<ContractResultPanel>();

                if (ship == null || summary == null || scheduler == null)
                {
                    Fail($"컴포넌트 누락 — ship {ship != null} / summary {summary != null} / " +
                         $"scheduler {scheduler != null}");
                    yield break;
                }

                Debug.Log($"[계약런타임] 시작 — ContractSummary 있음 / 결과 패널 {(panel != null ? "있음" : "없음")} / " +
                          $"IsFinished {summary.IsFinished}");

                var session = FindFirstObjectByType<CombatSession>();
                var shortcuts = FindFirstObjectByType<VoyageTestShortcuts>();
                var route = FindFirstObjectByType<VoyageRoute>();

                // 테스트 단축키부터 확인한다. 이게 동작해야 앞으로 11분을 안 기다린다.
                if (shortcuts != null && route != null)
                {
                    int firedBefore = scheduler.FiredCount;
                    float atStart = ship.TraveledDistance;

                    shortcuts.SkipToNextEncounter();
                    float expected = route.Distance * scheduler.triggerProgress[firedBefore];

                    Debug.Log($"[계약런타임] 단축키 다음 이벤트 — {atStart:F0} → {ship.TraveledDistance:F0} unit " +
                              $"(목표 {expected:F0}) / " +
                              $"{(Mathf.Abs(ship.TraveledDistance - expected) < 1f ? "통과" : "실패")}");

                    // 다음 프레임에 이벤트가 열려야 한다.
                    yield return null;
                    yield return null;

                    Debug.Log($"[계약런타임] 단축키 뒤 이벤트 발동 {scheduler.FiredCount > firedBefore} / " +
                              $"Phase {session.Phase} / " +
                              $"{(scheduler.FiredCount > firedBefore ? "통과" : "실패")}");

                    // 전투 중에는 무시해야 한다.
                    float duringCombat = ship.TraveledDistance;
                    shortcuts.SkipToDock();
                    Debug.Log($"[계약런타임] 전투 중 단축키 무시 " +
                              $"{Mathf.Approximately(duringCombat, ship.TraveledDistance)} / " +
                              $"{(Mathf.Approximately(duringCombat, ship.TraveledDistance) ? "통과" : "실패")}");
                }

                // 이벤트를 켠 채로 간다. 전투를 거친 뒤에도 정박 출력이 나오는지가 핵심이다.
                // 항해는 압축하고, 전투는 척수를 줄여 빨리 끝나게 한다 — 경로는 실제와 같다.
                ship.baseSpeed = 120f;

                float waited = 0f;
                int shrunkFor = -1;
                bool dockRequested = false;

                while (!ship.IsDocked && waited < TimeoutSeconds)
                {
                    waited += Time.unscaledDeltaTime;

                    // 전투 하나를 치른 뒤 F9로 건너뛴다. 남은 이벤트는 열리지 않아야 하고,
                    // 이미 치른 전투 기록은 그대로 남아야 한다.
                    if (!dockRequested && session != null
                        && session.CombatsFinished >= 1 && session.Phase == VoyagePhase.Sailing)
                    {
                        dockRequested = true;
                        shortcuts?.SkipToDock();
                    }

                    // 무대가 올라온 직후 한 번만 줄인다. 매 프레임 건드리면 스폰이 꼬인다.
                    if (session != null && session.Phase == VoyagePhase.Combat
                        && shrunkFor != session.CombatsStarted)
                    {
                        var squad = FindFirstObjectByType<PirateSquad>();
                        if (squad != null)
                        {
                            shrunkFor = session.CombatsStarted;
                            squad.boatCount = 2;
                            squad.waveInterval = 3f;
                            squad.Spawn();
                            Debug.Log($"[계약런타임] 전투 #{session.CombatsStarted} 압축 — 2척 1파");
                        }
                    }

                    yield return null;
                }

                if (!ship.IsDocked)
                {
                    Fail($"{TimeoutSeconds:F0}초 안에 정박하지 못했다.");
                    yield break;
                }

                Debug.Log($"[계약런타임] 정박 확인 {waited:F1}초 / IsDocked {ship.IsDocked} / " +
                          $"전투 {(session != null ? session.CombatsFinished : 0)}회 종료 / " +
                          $"기록 {summary.Combats.Count}건 (단축키로 건너뛴 뒤에도 남아야 한다)");

                // 정박 직후 몇 프레임을 더 돌린다. Update 한 번은 지나야 결과가 나온다.
                for (int i = 0; i < 5; i++)
                {
                    yield return null;
                }

                bool finished = summary.IsFinished;
                Debug.Log($"[계약런타임] 정박 후 IsFinished {finished} / " +
                          $"총 {summary.TotalSeconds:F1}초 / 이동 {summary.SailingSeconds:F1}초 / " +
                          $"{(finished ? "통과 — 결과가 나왔다" : "실패 — 결과가 안 나온다")}");

                if (finished)
                {
                    Debug.Log(summary.BuildSummary());
                }

                if (panel != null)
                {
                    Debug.Log($"[계약런타임] 결과 패널 표시 {panel.IsShowing} / " +
                              $"{(panel.IsShowing ? "통과" : "실패 — 화면에 안 뜬다")}");

                    CheckLedger(panel);
                    Debug.Log($"[계약런타임] 패널 본문 —\n{panel.BuildBody()}");

                    // 뜬 직후에는 안 닫혀야 한다. 전투에서 누르던 키가 그대로 닫아 버리면 안 된다.
                    panel.Advance(0f, dismissPressed: true);
                    bool heldAtOnce = panel.IsShowing;

                    // 유예 시간이 지난 뒤에는 아무 키나로 닫혀야 한다.
                    panel.Advance(panel.inputDelay + 0.1f, dismissPressed: true);
                    bool closed = !panel.IsShowing;

                    Debug.Log($"[계약런타임] 패널 닫기 — 즉시 입력 무시 {heldAtOnce} / " +
                              $"유예 {panel.inputDelay:F1}초 뒤 닫힘 {closed} / " +
                              $"{(heldAtOnce && closed ? "통과" : "실패")}");
                }

                Debug.Log("[계약런타임] 검증 종료");
                EditorApplication.Exit(finished ? 0 : 1);
            }

            /// <summary>
            /// 수지가 단가와 맞는지, 그리고 색 규칙이 지켜지는지.
            /// 금액은 눈으로 검산할 수 없고 색은 화면에서만 보이므로 둘 다 여기서 잡는다.
            /// </summary>
            private static void CheckLedger(ContractResultPanel panel)
            {
                ContractLedger ledger = panel.ledger;
                if (ledger == null)
                {
                    Debug.LogError("[계약런타임] ContractLedger가 연결되지 않았다.");
                    return;
                }

                float contractKm = ledger.ContractKm;
                float sailedKm = ledger.SailedKm;
                float expectedShipping = contractKm * ledger.shippingPerKm * ledger.ShippingMultiplier;
                float expectedFuel = sailedKm * ledger.fuelPerKm;
                float expectedCrew = sailedKm * ledger.crewPerKm;
                float expectedRaid = panel.summary.TotalRaided * ledger.RaidLossPerEvent;
                float expectedNet = expectedShipping - expectedRaid - expectedFuel - expectedCrew
                                    - panel.summary.TotalHullDamage * ledger.repairPerHullDamage;

                bool ok = Mathf.Abs(ledger.Shipping - expectedShipping) < 1f
                          && Mathf.Abs(ledger.Fuel - expectedFuel) < 1f
                          && Mathf.Abs(ledger.Crew - expectedCrew) < 1f
                          && Mathf.Abs(ledger.RaidLoss - expectedRaid) < 1f
                          && Mathf.Abs(ledger.Net - expectedNet) < 1f;

                Debug.Log($"[계약런타임] 수지 — {ledger.BuildOneLine()} / " +
                          $"{(ok ? "통과" : "실패 — 단가와 안 맞는다")}");

                // 수리비는 깎는 쪽이 없어 0이어야 한다. 폭풍이 들어오면 여기가 움직인다.
                Debug.Log($"[계약런타임] 수리비 — 선체 손상 {panel.summary.TotalHullDamage:F1} → " +
                          $"{ContractLedger.FormatAmount(-ledger.Repair)} / " +
                          $"{(Mathf.Approximately(ledger.Repair, 0f) ? "통과 (손상원 없음)" : "손상원이 생겼다")}");

                // 색 규칙: 수입 흰색, 지출 붉은색, 순수익은 부호에 따라.
                string labels = panel.BuildLedgerColumn(amounts: false);
                string amounts = panel.BuildLedgerColumn(amounts: true);

                string income = ColorUtility.ToHtmlStringRGB(panel.incomeColor);
                string expense = ColorUtility.ToHtmlStringRGB(panel.expenseColor);
                string profit = ColorUtility.ToHtmlStringRGB(panel.profitColor);
                string netColor = ledger.Net >= 0f ? profit : expense;

                bool colorOk = amounts.Contains($"<color=#{income}>+{ContractLedger.CurrencySymbol}")
                               && amounts.Contains($"<color=#{expense}>-{ContractLedger.CurrencySymbol}")
                               && amounts.Contains($"<size={panel.totalScale}%><color=#{netColor}>");

                Debug.Log($"[계약런타임] 수지 색 — 수입 #{income} / 지출 #{expense} / " +
                          $"순수익 #{netColor} ({(ledger.Net >= 0f ? "흑자" : "적자")}) / " +
                          $"순수익 {panel.totalScale:F0}% 크기 / {(colorOk ? "통과" : "실패")}");

                Debug.Log($"[계약런타임] 수지 컬럼 —\n{StripTags(labels)}\n---\n{StripTags(amounts)}");

                // 적자일 때 순수익이 붉게 바뀌는지. 실제로 적자를 내려면 약탈 4회가 필요한데
                // 검증에서 그걸 만들기 어려우니 단가를 잠깐 올려 부호만 뒤집는다.
                //
                // 약탈 단가는 못 쓴다 — 약탈 0회인 판에서는 0을 곱하게 되어 아무것도 안 바뀐다.
                // 거리에만 곱해지는 연료비를 올려야 횟수와 무관하게 적자가 된다.
                float originalRaid = ledger.fuelPerKm;
                ledger.fuelPerKm = 999f;

                string lossAmounts = panel.BuildLedgerColumn(amounts: true);
                bool lossOk = ledger.Net < 0f
                              && lossAmounts.Contains($"<size={panel.totalScale}%><color=#{expense}>");

                Debug.Log($"[계약런타임] 적자 색 — 순수익 {ContractLedger.FormatAmount(ledger.Net)} → " +
                          $"#{expense} / {(lossOk ? "통과" : "실패")}");

                ledger.fuelPerKm = originalRaid;
            }

            /// <summary>로그에서 태그를 걷어내 실제로 보일 글자만 남긴다.</summary>
            private static string StripTags(string text)
            {
                return System.Text.RegularExpressions.Regex.Replace(text, "<.*?>", string.Empty);
            }

            private static void Fail(string message)
            {
                Debug.LogError($"[계약런타임] 실패: {message}");
                EditorApplication.Exit(1);
            }
        }
    }
}
#endif
