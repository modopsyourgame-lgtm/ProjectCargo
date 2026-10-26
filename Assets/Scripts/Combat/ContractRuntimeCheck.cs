#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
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
    /// **사람이 앉아서 전투를 치러 줘야 결과가 나오는 검사는 검사가 아니다.** 그래서 항로 속도를
    /// 올리고 편대를 줄이는 데서 그치지 않고 시간 배율까지 올려 전투가 스스로 결판나게 둔다.
    /// 아무것도 안 쏘면 해적이 접현해 약탈하고 떠나므로 판은 끝난다 — 그게 무개입 실력의 실제
    /// 경로이기도 해서, 약탈 손실이 0이 아닌 상태로 수지를 검산할 수 있다.
    /// 정박 판정과 출력 경로는 손대지 않는다.
    ///
    /// 배치에서든 에디터에서든 Tools/Voyage/Run Contract Runtime Check (Play) 로 돌린다
    /// (PlayModeCheckLaunchers가 표식을 켜고 재생으로 들어간다. 배치에서는 -quit 없이 실행할 것).
    /// 표식이 없으면 동작하지 않는다 — 평소 재생을 검사가 가로채면 안 된다.
    /// </summary>
    [PlayModeCheck("VOYAGE_CONTRACT_CHECK")]
    public static class ContractRuntimeCheck
    {
        private const float TimeoutSeconds = 300f;

        /// <summary>
        /// 전투를 스스로 끝내기 위한 시간 배율. AutoHelmCheck가 쓰는 10배와 같은 눈금이다.
        /// 더 올리면 접현 판정이 고정 스텝을 건너뛰어 배가 서로를 통과한다.
        /// </summary>
        private const float CombatTimeScale = 10f;

        /// <summary>
        /// 검사를 켜는 표식. 두 벌인 이유는 켜는 쪽이 둘이기 때문이다 —
        /// 밖에서 환경변수로 넘기는 길과, 에디터 메뉴에서 켜는 길.
        ///
        /// 메뉴 쪽이 SessionState를 쓰는 것은 재생 진입 때 도메인이 다시 로드되기 때문이다.
        /// 정적 필드에 담아 두면 그 순간 초기화되어 검사가 조용히 안 돈다.
        /// </summary>
        public const string Flag = "VOYAGE_CONTRACT_CHECK";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            bool fromEnvironment = Environment.GetEnvironmentVariable(Flag) == "1";
            bool fromMenu = SessionState.GetBool(Flag, false);

            if (!fromEnvironment && !fromMenu)
            {
                return;
            }

            var host = new GameObject("ContractRuntimeCheck");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Runner>();
        }

        private class Runner : MonoBehaviour
        {
            /// <summary>판정 줄 수. 0이면 검사가 대상에 닿지 않은 것이라 통과일 수 없다.</summary>
            private int verdicts;
            private int failures;

            /// <summary>본 검사가 끝까지 갔는지. 감시자가 이 값으로 "멈췄다"를 가른다.</summary>
            private bool done;

            private void Start()
            {
                StartCoroutine(Watchdog());
                StartCoroutine(Verify());
            }

            /// <summary>
            /// 멈춤 감시. 본 검사가 예외로 죽으면 그 코루틴만 조용히 끊기고 프로세스는 남는다.
            /// 아무 줄도 안 찍고 끝나는 경로가 통과로 보이면 안 되므로 여기서 실패로 찍는다.
            /// </summary>
            private IEnumerator Watchdog()
            {
                float waited = 0f;

                while (!done && waited < TimeoutSeconds)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                if (!done)
                {
                    Fail($"{TimeoutSeconds:F0}초 안에 끝나지 않았다 — 여기까지 판정 {verdicts}줄");
                }
            }

            private IEnumerator Verify()
            {
                yield return null;

                var ship = FindFirstObjectByType<ShipController>();
                var summary = FindFirstObjectByType<ContractSummary>();
                var scheduler = FindFirstObjectByType<PirateEventScheduler>();
                var panel = FindFirstObjectByType<ContractResultPanel>();
                var session = FindFirstObjectByType<CombatSession>();
                var shortcuts = FindFirstObjectByType<VoyageTestShortcuts>();
                var route = FindFirstObjectByType<VoyageRoute>();

                if (ship == null || summary == null || scheduler == null || session == null)
                {
                    Fail($"컴포넌트 누락 — ship {ship != null} / summary {summary != null} / " +
                         $"scheduler {scheduler != null} / session {session != null}");
                    yield break;
                }

                Debug.Log($"[계약런타임] 시작 — ContractSummary 있음 / 결과 패널 {(panel != null ? "있음" : "없음")} / " +
                          $"IsFinished {summary.IsFinished}");

                // ── 재생을 켠 직후의 상태 ──────────────────────────────────
                //
                // 이 줄이 이 검사에서 가장 먼저 찍혀야 한다. 바로 아래에서 단축키로 조우를 여는 순간
                // Phase가 Combat이 되는데, 그걸 보고 "재생하자마자 전투로 시작한다"로 읽은 적이 있다.
                // 시작 시점을 값으로 남겨 두면 그 오해가 생기지 않는다.
                Debug.Log($"[계약런타임] 재생 시작 시점 — Phase {session.Phase} / " +
                          $"진행도 {ship.TraveledDistance:F1} unit / 발동 {scheduler.FiredCount}회 / " +
                          $"정박 {ship.IsDocked}");
                Report($"재생은 항해 상태로 시작한다 (Phase {session.Phase})",
                       session.Phase == VoyagePhase.Sailing);

                // 테스트 단축키부터 확인한다. 이게 동작해야 앞으로 11분을 안 기다린다.
                if (shortcuts != null && route != null)
                {
                    // 목표를 단축키와 같은 출처에 묻는다.
                    //
                    // 한동안 여기서 "다음 조우 = 해적"이라고 보고 scheduler.triggerProgress로
                    // 목표를 냈다. 그런데 이 항로는 폭풍 구역(623 unit)이 첫 해적 지점(683 unit)보다
                    // 앞에 있어서, 단축키가 옳게 폭풍으로 갔는데 검사만 틀렸다고 찍었다.
                    // 단축키의 약속은 "무엇이 먼저 오든 그 직전까지"이므로 판정도 그래야 한다.
                    float target = NextEncounterDistance(out string label);
                    float atStart = ship.TraveledDistance;

                    shortcuts.SkipToNextEncounter();

                    Report($"단축키 다음 이벤트 — {atStart:F0} → {ship.TraveledDistance:F0} unit " +
                           $"(목표 {target:F0} · {label ?? "없음"}, {shortcuts.stopShort:0.#} 앞에서 정지)",
                           Mathf.Abs(ship.TraveledDistance - (target - shortcuts.stopShort)) < 1f);

                    // 다음 프레임에 이벤트가 열려야 한다. 무엇이 열렸는지가 아니라
                    // 열렸는지를 본다 — 해적이든 폭풍이든 항해가 멈추면 조우가 시작된 것이다.
                    yield return null;
                    yield return null;

                    Report($"단축키 뒤 조우 발동 — Phase {session.Phase} / {label}",
                           session.Phase != VoyagePhase.Sailing);

                    // 전투 중에는 무시해야 한다. 여기서 Phase가 Combat인 것은 바로 위에서
                    // 이 검사가 연 결과지 재생의 시작 상태가 아니다.
                    float duringCombat = ship.TraveledDistance;
                    shortcuts.SkipToDock();
                    Report($"전투 중({session.Phase}) 즉시 정박 단축키는 무시된다",
                           Mathf.Approximately(duringCombat, ship.TraveledDistance));
                }

                // ── 여기서부터는 사람 없이 스스로 끝까지 간다 ──────────────
                //
                // 항해는 속도로, 전투는 척수와 시간 배율로 압축한다.
                ship.baseSpeed = 120f;

                float originalTimeScale = Time.timeScale;
                Time.timeScale = CombatTimeScale;
                Debug.Log($"[계약런타임] 시간 배율 {originalTimeScale:0.#}x → {Time.timeScale:0.#}x " +
                          "— 사람이 대신 싸워 주지 않아도 전투가 끝나게 한다");

                float waited = 0f;
                int shrunkFor = -1;
                bool dockRequested = false;
                int combatsAtDockRequest = 0;

                while (!ship.IsDocked && waited < TimeoutSeconds)
                {
                    waited += Time.unscaledDeltaTime;

                    // 해적 전투를 하나 치른 뒤에 F9로 건너뛴다.
                    //
                    // "전투 하나"가 아니라 "해적 전투 하나"인 것이 요점이다. 이 항로는 폭풍이
                    // 먼저 오는데, 폭풍만 치르고 정박하면 약탈이 0회라 수지의 약탈 항이
                    // 0을 곱해 사라진다 — 그러면 식이 맞는지 확인한 게 아니다.
                    if (!dockRequested && scheduler.FiredCount >= 1
                        && session.Phase == VoyagePhase.Sailing)
                    {
                        dockRequested = true;
                        combatsAtDockRequest = session.CombatsStarted;
                        shortcuts?.SkipToDock();
                    }

                    // 편대는 손대지 않는다.
                    //
                    // 한동안 여기서 2척 1파로 줄였다. 그러면 빨리 끝나기는 하는데, 보안팀이
                    // 한 척만 격파해도 사기 저하가 나서 남은 한 척이 도주한다 —
                    // 무개입인데 약탈 0회로 끝나고, 수지의 약탈 항이 0을 곱해 사라진다.
                    // 그 판으로는 "약탈 손실 식이 맞는가"를 확인할 수 없다.
                    //
                    // 시간 배율로 이미 충분히 빠르므로 정원 그대로 싸우게 둔다.
                    // 아무도 안 쏘면 접현당해 털리는 것이 무개입 실력의 실제 결과다.
                    if (session.Phase == VoyagePhase.Combat && shrunkFor != session.CombatsStarted)
                    {
                        var squad = FindFirstObjectByType<PirateSquad>();
                        shrunkFor = session.CombatsStarted;
                        Debug.Log($"[계약런타임] 전투 #{session.CombatsStarted} — " +
                                  $"편대 {(squad != null ? squad.boatCount : 0)}척 정원 그대로");
                    }

                    yield return null;
                }

                Time.timeScale = originalTimeScale;

                if (!ship.IsDocked)
                {
                    Report($"{TimeoutSeconds:F0}초 안에 정박한다 — Phase {session.Phase} / " +
                           $"전투 시작 {session.CombatsStarted}회 종료 {session.CombatsFinished}회 / " +
                           $"진행도 {ship.TraveledDistance:F0} unit",
                           false);
                    Finish();
                    yield break;
                }

                Debug.Log($"[계약런타임] 정박 확인 {waited:F1}초(실시간) / IsDocked {ship.IsDocked} / " +
                          $"기록 {summary.Combats.Count}건 (단축키로 건너뛴 뒤에도 남아야 한다)");
                Report($"전투가 사람 없이 스스로 끝난다 — 시작 {session.CombatsStarted}회 / " +
                       $"종료 {session.CombatsFinished}회",
                       session.CombatsFinished >= 1);

                // 즉시 정박은 남은 조우를 버리고 가는 것이다. 그런데 도착과 같은 자리에서
                // 조우가 새로 열리면 계약이 전투 도중에 끝난다 — 5-1에서 한 번 잡았던 그 모양이다.
                //
                // 실제로 열린다. SkipToDock이 발동 지점을 지운 뒤 ResetTriggers를 부르는데,
                // 그게 plannedWhenLaid를 -1로 되돌려 RebuildFromZone이 다시 깔게 만든다.
                // 그때 진행도가 1.0이라 남은 폭(span)이 0이고, 남은 지점이 전부 1.0에 얹혀
                // 도착 지점에서 즉시 터진다.
                Report($"정박 시점에 조우가 새로 열리지 않는다 — 정박 요청 때 {combatsAtDockRequest}회 / " +
                       $"지금 {session.CombatsStarted}회 / Phase {session.Phase}",
                       session.CombatsStarted == combatsAtDockRequest);

                // 정박 직후 몇 프레임을 더 돌린다. Update 한 번은 지나야 결과가 나온다.
                for (int i = 0; i < 5; i++)
                {
                    yield return null;
                }

                bool finished = summary.IsFinished;
                Report($"정박 후 결과가 나온다 — IsFinished {finished} / " +
                       $"총 {summary.TotalSeconds:F1}초 / 이동 {summary.SailingSeconds:F1}초",
                       finished);

                if (finished)
                {
                    Debug.Log(summary.BuildSummary());
                }

                if (panel != null)
                {
                    Report($"결과 패널이 화면에 뜬다 — IsShowing {panel.IsShowing}", panel.IsShowing);

                    CheckLedger(panel);
                    Debug.Log($"[계약런타임] 패널 본문 —\n{panel.BuildBody()}");

                    // 뜬 직후에는 안 닫혀야 한다. 전투에서 누르던 키가 그대로 닫아 버리면 안 된다.
                    panel.Advance(0f, dismissPressed: true);
                    bool heldAtOnce = panel.IsShowing;

                    // 유예 시간이 지난 뒤에는 아무 키나로 닫혀야 한다.
                    panel.Advance(panel.inputDelay + 0.1f, dismissPressed: true);
                    bool closed = !panel.IsShowing;

                    Report($"패널 닫기 — 즉시 입력 무시 {heldAtOnce} / " +
                           $"유예 {panel.inputDelay:F1}초 뒤 닫힘 {closed}",
                           heldAtOnce && closed);
                }

                Finish();
            }

            /// <summary>
            /// 수지가 단가와 맞는지, 그리고 색 규칙이 지켜지는지.
            /// 금액은 눈으로 검산할 수 없고 색은 화면에서만 보이므로 둘 다 여기서 잡는다.
            /// </summary>
            private void CheckLedger(ContractResultPanel panel)
            {
                ContractLedger ledger = panel.ledger;
                if (ledger == null)
                {
                    Report("결과 패널이 ContractLedger를 들고 있다", false);
                    return;
                }

                float contractKm = ledger.ContractKm;
                float sailedKm = ledger.SailedKm;
                float expectedShipping = contractKm * ledger.shippingPerKm * ledger.ShippingMultiplier;
                float expectedFuel = sailedKm * ledger.fuelPerKm;

                // 인건은 계약 거리에 붙는다 — 5-1에서 고정으로 바꾼 뒤로 항행 거리와 무관하다.
                // 여기만 항행 거리로 남아 있었는데, 우회 없이 돌면 둘이 같아서 안 드러났다.
                float expectedCrew = contractKm * ledger.crewPerKm;

                float expectedRaid = panel.summary.TotalRaided * ledger.RaidLossPerEvent;
                // 화물 투기는 탈출로 지난 폭풍마다 한 번 — 횟수는 집계가 들고, 한 번의 값은 장부와 같은 산수다.
                float expectedJettison = panel.summary.JettisonCount
                                         * ContractLedger.JettisonCost(expectedShipping, ledger.jettisonFraction);
                float expectedNet = expectedShipping - expectedRaid - expectedFuel - expectedCrew
                                    - panel.summary.TotalHullDamage * ledger.repairPerHullDamage
                                    - expectedJettison;

                bool ok = Mathf.Abs(ledger.Shipping - expectedShipping) < 1f
                          && Mathf.Abs(ledger.Fuel - expectedFuel) < 1f
                          && Mathf.Abs(ledger.Crew - expectedCrew) < 1f
                          && Mathf.Abs(ledger.RaidLoss - expectedRaid) < 1f
                          && Mathf.Abs(ledger.Jettison - expectedJettison) < 1f
                          && Mathf.Abs(ledger.Net - expectedNet) < 1f;

                Debug.Log($"[계약런타임] 수지 — {ledger.BuildOneLine()}");
                Report($"수지가 단가와 맞는다 — 이송 배수 {ledger.ShippingMultiplier:0.00} / " +
                       $"약탈 {panel.summary.TotalRaided}회 x " +
                       $"{ContractLedger.FormatAmount(-ledger.RaidLossPerEvent)}",
                       ok);

                // 약탈이 0회면 손실 항이 0을 곱해 사라진다. 그때는 식이 맞는지 확인한 게 아니다.
                Report($"약탈 손실 항이 실제로 걸렸다 — {panel.summary.TotalRaided}회 " +
                       $"{ContractLedger.FormatAmount(-ledger.RaidLoss)}",
                       panel.summary.TotalRaided > 0);

                // 지금 선체를 깎는 것은 폭풍뿐이다. 게임 코드에서 TakeHullDamage를 부르는 자리가
                // StormRun 하나다 — 해적은 화물을 약탈할 뿐 배를 부수지 않는다.
                //
                // 기획에는 실패 시 "화물 상실 + 큰 수리비"가 있으니 언젠가 바뀔 자리다.
                // 바뀌는 순간 여기서 걸리게 해 둔다. 조용히 바뀌면 수리비를 폭풍만으로
                // 계산하는 RepairCostCheck의 모형이 실제보다 적게 잡게 되고, 그 위에서
                // 잡은 균형은 전부 어긋난 값 위에 서게 된다.
                float combatDamage = panel.summary.TotalHullDamage - panel.summary.StormHullDamage;
                Debug.Log($"[계약런타임] 수리비 — 선체 손상 {panel.summary.TotalHullDamage:F1} " +
                          $"(폭풍 {panel.summary.StormHullDamage:F1} / 그 밖 {combatDamage:F1}) → " +
                          $"{ContractLedger.FormatAmount(-ledger.Repair)}");

                Report($"선체를 깎는 것은 폭풍뿐이다 — 약탈 {panel.summary.TotalRaided}회를 겪고도 " +
                       $"폭풍 밖 손상 {combatDamage:F1} " +
                       "(전투가 선체를 깎기 시작하면 여기서 걸린다. 그때는 수리비 모형을 함께 고칠 것)",
                       Mathf.Approximately(combatDamage, 0f));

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

                Report($"수지 색 — 수입 #{income} / 지출 #{expense} / " +
                       $"순수익 #{netColor} ({(ledger.Net >= 0f ? "흑자" : "적자")}) / " +
                       $"순수익 {panel.totalScale:F0}% 크기",
                       colorOk);

                Debug.Log($"[계약런타임] 수지 컬럼 —\n{StripTags(labels)}\n---\n{StripTags(amounts)}");

                // 적자일 때 순수익이 붉게 바뀌는지. 실제로 적자를 내려면 약탈이 여러 번 필요한데
                // 검증에서 그걸 만들기 어려우니 단가를 잠깐 올려 부호만 뒤집는다.
                //
                // 약탈 단가는 못 쓴다 — 약탈 0회인 판에서는 0을 곱하게 되어 아무것도 안 바뀐다.
                // 거리에만 곱해지는 연료비를 올려야 횟수와 무관하게 적자가 된다.
                float originalFuel = ledger.fuelPerKm;
                ledger.fuelPerKm = 999f;

                string lossAmounts = panel.BuildLedgerColumn(amounts: true);
                bool lossOk = ledger.Net < 0f
                              && lossAmounts.Contains($"<size={panel.totalScale}%><color=#{expense}>");

                Report($"적자 색 — 순수익 {ContractLedger.FormatAmount(ledger.Net)} → #{expense}", lossOk);

                ledger.fuelPerKm = originalFuel;
            }

            /// <summary>
            /// 다음 조우가 항로상 어디인지. 단축키가 묻는 곳과 같은 곳에 묻는다 —
            /// 검사가 따로 계산하면 "무엇이 먼저 오는가"에 대해 둘이 다른 답을 갖게 된다.
            /// </summary>
            private static float NextEncounterDistance(out string label)
            {
                var sources = new List<IEncounterSource>();
                foreach (MonoBehaviour behaviour in
                         FindObjectsByType<MonoBehaviour>(
                             FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (behaviour is IEncounterSource source)
                    {
                        sources.Add(source);
                    }
                }

                return EncounterSchedule.TryGetNext(sources, out float distance, out label)
                    ? distance
                    : float.PositiveInfinity;
            }

            /// <summary>로그에서 태그를 걷어내 실제로 보일 글자만 남긴다.</summary>
            private static string StripTags(string text)
            {
                return System.Text.RegularExpressions.Regex.Replace(text, "<.*?>", string.Empty);
            }

            /// <summary>
            /// 판정 한 줄. 세는 자리와 찍는 자리를 하나로 둔다 —
            /// 나중에 로그를 훑어 세면 요약과 판정이 어긋날 수 있다.
            /// </summary>
            private void Report(string message, bool passed)
            {
                verdicts++;
                if (!passed)
                {
                    failures++;
                }

                Debug.Log($"[계약런타임] {message} / {(passed ? "통과" : "실패")}");
            }

            /// <summary>
            /// 끝맺음. 한 줄도 안 찍고 끝난 경로는 통과가 아니라 실패다 —
            /// 검사가 대상에 닿지 않았다는 뜻이고, 그건 아무것도 확인하지 않은 것이다.
            /// </summary>
            private void Finish()
            {
                done = true;

                if (verdicts == 0)
                {
                    Debug.LogError("[계약런타임] 판정을 한 줄도 남기지 않았다 — 대상에 닿지 않았다 / 실패");
                    PlayCheckExit.Finish("계약런타임", Flag, 1);
                    return;
                }

                Debug.Log($"[계약런타임] 검증 종료 — 판정 {verdicts}줄 / 실패 {failures}건 / " +
                          $"{(failures == 0 ? "전부 통과" : "확인 필요")}");
                PlayCheckExit.Finish("계약런타임", Flag, failures);
            }

            private void Fail(string message)
            {
                done = true;
                failures++;
                Debug.LogError($"[계약런타임] {message} / 실패");
                PlayCheckExit.Finish("계약런타임", Flag, failures);
            }

        }
    }
}
#endif
