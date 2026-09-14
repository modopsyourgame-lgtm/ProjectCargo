using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 계약 한 판을 출항부터 정박까지 통째로 돌려 시간 예산을 잰다.
    ///
    /// 전투 무대는 런타임에 Additive로 올라오므로, 여기서는 두 씬을 함께 열어 두고
    /// 항해와 전투를 같은 루프에서 굴린다. CombatSession의 상태 전이는 그대로 태운다 —
    /// 배속을 1x로 떨어뜨리고 되돌리는 것도 실제 코드가 한다. 에디터에서 돌지 않는 것은
    /// 코루틴뿐이라, 페이드 구간만 손으로 흘려 준다.
    ///
    /// 눈으로 재는 게 불가능한 값이다 — 10분을 실제로 앉아 있어야 하고,
    /// 그러고도 이동과 전투가 각각 몇 분이었는지는 알 수 없다.
    /// </summary>
    public static class ContractCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "계약검증";
        private const float FixedStep = 1f / 60f;
        private const string CombatScenePath = "Assets/Scenes/Sea.unity";
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        [MenuItem("Tools/Voyage/Run Contract Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);
            EditorSceneManager.OpenScene(CombatScenePath, OpenSceneMode.Additive);

            var ship = Object.FindFirstObjectByType<ShipController>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var accelerator = Object.FindFirstObjectByType<TimeAccelerator>();
            var scheduler = Object.FindFirstObjectByType<PirateEventScheduler>();
            var session = Object.FindFirstObjectByType<CombatSession>();
            var summary = Object.FindFirstObjectByType<ContractSummary>();
            if (ship == null || route == null || accelerator == null
                || scheduler == null || session == null || summary == null)
            {
                Debug.LogError("[계약검증] 항해 쪽 컴포넌트를 찾지 못했다.");
                return;
            }

            var stage = new Stage();
            if (!stage.Bind())
            {
                return;
            }

            ReportBudget(route, ship, accelerator, session);

            const int trials = 3;
            var totals = new List<float>();
            var combatTotals = new List<float>();
            var sailTotals = new List<float>();
            var slowWindows = new List<float>();
            var slowSailing = new List<float>();
            var transitions = new List<float>();
            var orders = new List<string>();
            var durations = new List<float>();
            int raidSum = 0;

            for (int trial = 0; trial < trials; trial++)
            {
                Contract result = RunContract(
                    ship, route, accelerator, scheduler, session, summary, stage, trial);

                totals.Add(result.Total);
                combatTotals.Add(result.Combat);
                sailTotals.Add(result.Sailing);
                slowWindows.Add(result.SlowWindow);
                slowSailing.Add(result.SlowWhileSailing);
                transitions.Add(result.Transition);
                raidSum += result.Raided;
                orders.AddRange(result.Orders);
                durations.AddRange(result.Durations);

                Debug.Log($"[계약검증] {trial + 1}판 — {result.Summary}");
            }

            ReportAverages(totals, combatTotals, sailTotals, raidSum, trials);
            ReportSlowWindow(slowWindows, slowSailing, transitions, durations);
            ReportVariety(orders, durations);

            CompareEventCounts(ship, route, accelerator, scheduler, session, summary, stage);
        }

        /// <summary>
        /// 이벤트 횟수를 바꾸면 예산이 어디로 가는지. 조정안을 고르는 근거만 만든다.
        /// 발동 지점은 구간을 고르게 나누는 위치로 잡는다 — 2회면 1/3·2/3 지점이다.
        /// </summary>
        private static void CompareEventCounts(
            ShipController ship, VoyageRoute route, TimeAccelerator accelerator,
            PirateEventScheduler scheduler, CombatSession session, ContractSummary summary, Stage stage)
        {
            float[] original = scheduler.triggerProgress;

            var options = new Dictionary<string, float[]>
            {
                ["2회 (1/3·2/3)"] = new[] { 1f / 3f, 2f / 3f },
                ["4회 (20·40·60·80%)"] = new[] { 0.2f, 0.4f, 0.6f, 0.8f },
            };

            foreach (var option in options)
            {
                scheduler.triggerProgress = option.Value;

                var totals = new List<float>();
                var combats = new List<float>();
                int raided = 0;

                for (int trial = 0; trial < 3; trial++)
                {
                    Contract result = RunContract(
                        ship, route, accelerator, scheduler, session, summary, stage, trial + 20);
                    totals.Add(result.Total);
                    combats.Add(result.Combat);
                    raided += result.Raided;
                }

                float total = Average(totals);
                float combat = Average(combats);

                Debug.Log($"[계약검증] 대안 {option.Key} — 총 {Format(total)} / " +
                          $"전투 {Format(combat)} / 이동 {Format(total - combat)} / " +
                          $"약탈 {raided / 3f:F1}회 / " +
                          $"목표(총 9~11분·전투 4~5분) " +
                          $"{(total >= 540f && total <= 660f ? "총 통과" : "총 벗어남")}·" +
                          $"{(combat >= 240f && combat <= 300f ? "전투 통과" : "전투 벗어남")}");
            }

            scheduler.triggerProgress = original;
        }

        private struct Contract
        {
            public float Total;
            public float Combat;
            public float Sailing;
            public int Raided;

            /// <summary>1x로 떨어져 있던 전체 시간 (초).</summary>
            public float SlowWindow;

            /// <summary>그중 배가 실제로 움직이던 시간. 계산에 안 들어간 몫이 여기 잡힌다.</summary>
            public float SlowWhileSailing;

            /// <summary>전환 페이드에 쓴 시간 (초).</summary>
            public float Transition;

            public List<string> Orders;
            public List<float> Durations;
            public string Summary;
        }

        /// <summary>전투 무대의 부품 묶음. 매 판 다시 찾지 않으려고 한 번만 잡아 둔다.</summary>
        private class Stage
        {
            public CombatShipController Helm;
            public PirateSquad Squad;
            public SecurityTeam Team;
            public BoardingSystem Boarding;
            public CombatResolution Resolution;

            public bool Bind()
            {
                Helm = Object.FindFirstObjectByType<CombatShipController>();
                Squad = Object.FindFirstObjectByType<PirateSquad>();
                Team = Object.FindFirstObjectByType<SecurityTeam>();
                Boarding = Object.FindFirstObjectByType<BoardingSystem>();
                Resolution = Object.FindFirstObjectByType<CombatResolution>();

                if (Helm == null || Squad == null || Team == null || Boarding == null || Resolution == null)
                {
                    Debug.LogError("[계약검증] 전투 무대 컴포넌트를 찾지 못했다.");
                    return false;
                }

                return true;
            }

            /// <summary>전투 무대를 전투 시작 상태로 돌린다.</summary>
            public void Reset(int seed)
            {
                Helm.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                Helm.ResetToCruise();

                // 방향 순서는 매 전투 새로 뽑는다. 세 번이 같은 판인지 보려면 이게 달라져야 한다.
                Squad.sectorSeed = seed;
                Squad.Spawn();
                Team.randomSeed = seed + 100;
                Team.ResetTeam();
                Boarding.ResetSystem();
                Resolution.ResetResolution();
            }

            /// <summary>전투를 한 스텝 굴린다. 무개입 기준이다.</summary>
            public void Step()
            {
                Helm.Advance(FixedStep);
                Squad.Advance(FixedStep);
                Boarding.Advance(FixedStep);
                Team.Advance(FixedStep);
                Resolution.Advance(FixedStep);
            }

            public string SectorOrder =>
                $"{Squad.SectorName(Squad.SectorOrder[0])}-" +
                $"{Squad.SectorName(Squad.SectorOrder[1])}-" +
                $"{Squad.SectorName(Squad.SectorOrder[2])}";
        }

        /// <summary>계약 한 판. 항해를 굴리다 발동 지점마다 전투를 끼워 넣는다.</summary>
        private static Contract RunContract(
            ShipController ship, VoyageRoute route, TimeAccelerator accelerator,
            PirateEventScheduler scheduler, CombatSession session, ContractSummary summary,
            Stage stage, int trial)
        {
            // 씬은 이미 함께 열어 두었으므로 로드·언로드만 끈다. 상태 전이는 그대로 돈다.
            session.instantTransitions = true;

            ship.ResetToStart();
            scheduler.ResetTriggers();

            // 선체는 계약 단위 자원이다. 전투마다가 아니라 여기서 한 번만 채운다 —
            // 전투 시작마다 채우면 폭풍·전투 손상이 다음 사건에서 지워져 누적을 잴 수 없다.
            stage.Helm.RestoreHull();
            // 조타를 순항으로 세운다 — 다른 항해 검사(StormBalanceCheck·ManualSailingCheck)와 같다.
            // 배치는 Start 가 안 돌아 조타가 0인 채 남고, 지도 배가 그걸 정지로 읽어 한 걸음도
            // 안 나간 채 3,600초 상한에 닿은 적이 있다 — "계약 60분 / 전투 0분"이 그 자국이었다.
            stage.Helm.ResetToCruise();
            summary.helm = stage.Helm;
            summary.ResetContract();
            accelerator.SelectStep(accelerator.steps.Length - 1);

            var orders = new List<string>();
            var durations = new List<float>();
            int firedBefore = 0;
            int raided = 0;
            float guard = 0f;

            float slowWindow = 0f;
            float slowWhileSailing = 0f;
            float transition = 0f;
            float halfFade = session.fader != null ? session.fader.halfDuration : 0.25f;

            while (!ship.IsDocked && guard < 3600f)
            {
                ship.Advance(FixedStep);
                summary.Advance(FixedStep);
                guard += FixedStep;

                if (accelerator.Multiplier <= 1f)
                {
                    slowWindow += FixedStep;
                    if (!ship.IsPaused) { slowWhileSailing += FixedStep; }
                }

                // 여기서 배속이 1x로 떨어지고 BeginCombat이 배를 멈춘다. 둘 다 같은 프레임이다.
                scheduler.Evaluate();

                if (scheduler.FiredCount <= firedBefore)
                {
                    continue;
                }

                firedBefore = scheduler.FiredCount;

                // 진입 전환: 어두워지고 → 무대가 올라오고 → 밝아진다. 그동안 배는 멈춰 있다.
                stage.Reset(trial * 10 + orders.Count);
                transition += Hold(summary, accelerator, halfFade * 2f, ref guard, ref slowWindow);

                float combatSeconds = 0f;
                while (!stage.Resolution.IsFinished && combatSeconds < 400f)
                {
                    stage.Step();
                    summary.Advance(FixedStep);
                    combatSeconds += FixedStep;
                    guard += FixedStep;

                    if (accelerator.Multiplier <= 1f) { slowWindow += FixedStep; }
                }

                // 복귀 전환 전반: 어두워지는 동안은 아직 멈춰 있다.
                transition += Hold(summary, accelerator, halfFade, ref guard, ref slowWindow);

                raided += stage.Resolution.RaidedCount;
                orders.Add(stage.SectorOrder);
                durations.Add(combatSeconds);

                // 배속 복원은 손으로 하지 않는다. 실제 코드가 하는지를 봐야 한다.
                session.EndCombat(stage.Resolution.Outcome);

                // 복귀 전환 후반: 밝아지는 동안은 이미 달리고 있다.
                transition += halfFade;
                for (int i = 0; i < Mathf.RoundToInt(halfFade * 60f); i++)
                {
                    ship.Advance(FixedStep);
                    summary.Advance(FixedStep);
                    guard += FixedStep;

                    if (accelerator.Multiplier <= 1f)
                    {
                        slowWindow += FixedStep;
                        slowWhileSailing += FixedStep;
                    }
                }
            }

            // <b>항해 고리가 돌면 배가 실제로 나아가 정박한다.</b> LandCheck 가 "육지 안에 항구가
            // 없다"를 못 박는 것과 같은 모양이다 — 이 고리의 전제를 값으로 잡아 둔다.
            //
            // 2026-09-07 ae33ac8 뒤로 조타가 안 물린 채 IsHelmStopped 가 참이 되어 배가 한 걸음도
            // 안 나갔고, 3,600초 상한이 "계약 60분 / 전투 0분"으로 로그 12개에 찍혔는데 아무도
            // 안 읽었다 — 이 검사가 이미 다른 줄(목표값 근거)로 실패 중이라 그 안의 수가 배경이
            // 됐기 때문이다. 정박 여부는 별도 판정으로 낸다. 실패 중인 줄에 묻히지 않게.
            if (trial == 0)
            {
                Verdict.Say(Tag,
                    $"항해 고리가 돌면 배가 실제로 나아가 정박한다 — 정박 {ship.IsDocked} / " +
                    $"{guard:F0}초 (상한 3600) / 지나온 {ship.TraveledDistance:F0} unit / " +
                    $"조우 {orders.Count}회",
                    ship.IsDocked && guard < 3600f,
                    "정박 못 하고 상한에 닿으면 배가 안 움직인 것이다 — 조타(IsEngaged)·정박·일시정지 중 " +
                    "무엇이 CruiseSpeed 를 0으로 만들었는지 볼 것");
            }

            return new Contract
            {
                Total = summary.TotalSeconds,
                Combat = summary.CombatSeconds,
                Sailing = summary.SailingSeconds,
                Raided = raided,
                SlowWindow = slowWindow,
                SlowWhileSailing = slowWhileSailing,
                Transition = transition,
                Orders = orders,
                Durations = durations,
                Summary = $"총 {Format(summary.TotalSeconds)} / 이동 {Format(summary.SailingSeconds)} / " +
                          $"전투 {Format(summary.CombatSeconds)} / 이벤트 {orders.Count}회 / 약탈 {raided}회",
            };
        }

        /// <summary>배가 멈춰 있는 구간을 흘려보낸다. 페이드처럼 화면만 도는 시간이다.</summary>
        private static float Hold(
            ContractSummary summary, TimeAccelerator accelerator, float seconds,
            ref float guard, ref float slowWindow)
        {
            int steps = Mathf.RoundToInt(seconds * 60f);
            for (int i = 0; i < steps; i++)
            {
                summary.Advance(FixedStep);
                guard += FixedStep;
                if (accelerator.Multiplier <= 1f) { slowWindow += FixedStep; }
            }

            return steps * FixedStep;
        }

        /// <summary>계산으로 먼저 나오는 값. 측정이 여기서 크게 벗어나면 흐름 어딘가가 새는 것이다.</summary>
        private static void ReportBudget(
            VoyageRoute route, ShipController ship, TimeAccelerator accelerator, CombatSession session)
        {
            float maxMultiplier = accelerator.steps[accelerator.steps.Length - 1];
            float sailSeconds = route.Distance / (ship.baseSpeed * maxMultiplier);

            Debug.Log($"[계약검증] 항로 {route.Distance:F1} unit / 1x {ship.baseSpeed:F1} unit/s / " +
                      $"최대 배속 {maxMultiplier:F0}x → 이동만 {Format(sailSeconds)}");
            float half = session.fader != null ? session.fader.halfDuration : 0.25f;
            Debug.Log($"[계약검증] 전환 페이드 반쪽 {half:F2}초 / 전투 1회당 " +
                      $"진입 {half * 2f:F1}초 + 복귀 {half * 2f:F1}초");
        }

        private static void ReportAverages(
            List<float> totals, List<float> combats, List<float> sails, int raidSum, int trials)
        {
            float total = Average(totals);
            float combat = Average(combats);
            float sail = Average(sails);

            Debug.Log($"[계약검증] {trials}판 평균 — 총 {Format(total)} / " +
                      $"이동 {Format(sail)} ({sail / total * 100f:F0}%) / " +
                      $"전투 {Format(combat)} ({combat / total * 100f:F0}%) / " +
                      $"약탈 {raidSum / (float)trials:F1}회");
            Debug.Log($"[계약검증] 편차 — 총 {Format(Min(totals))} ~ {Format(Max(totals))}");

            // ── 5-8 항목: 이 목표값에 근거가 없다 ────────────────────────
            //
            // 540/660 · 240/300 · 300/360은 2026-08-20 이 검사를 만든 커밋(e01e415)에서
            // <b>근거 없이</b> 들어왔다. "10분 안팎"이 어디서 나왔는지 적은 자리가 없다 —
            // 다른 값들과 달리(548 km 눈금·$8,000 약탈·0.276 겨냥 폭) 무엇을 재서 정한 것인지
            // 되짚을 수가 없다.
            //
            // <b>그래서 지금 실패는 "계약이 길다"가 아니라 "목표가 근거 없다"에 가깝다.</b>
            // 값이 언제부터 벗어났는지는 로그로 짚었다:
            //
            //   ~2026-09-02  총 10분 53초 / 이동 5분 41초 / 전투 5분 11초   총·전투 벗어남
            //    2026-09-02  총 11분 20초 / 이동 6분 09초 / 전투 5분 11초   셋 다 벗어남
            //
            // 즉 <b>처음부터 총 10분 53초로 목표(9~11분)에는 들었고 전투는 5분 11초로 벗어나 있었다.</b>
            // 이번 5-5에서 이동이 5분 41초 → 6분 09초로 늘어 총이 11분 20초가 되며 함께 벗어났다.
            // 그 28초는 연료를 실제 변위로 세게 고친 몫이다 — 직선이 육지를 지나 배가 미끄러지는데
            // 예전에는 그 몫을 안 세고 있었다. 값이 나빠진 게 아니라 정직해진 것이다.
            //
            // <b>고치지 않고 아는 실패로 남긴다.</b> 목표를 실제에 맞춰 넓히는 것도, 계약 길이를
            // 목표에 맞추는 것도 근거 없는 수를 근거 삼는 일이다. 5-8에서 "한 판이 몇 분이어야
            // 하는가"를 무엇을 재서 정할지부터 세울 것.
            //
            // ── 5-8 기록 (2026-09-14, 정정) ─────────────────────────────
            //
            // 09-09 보고의 "5-5 때 11분 32초 → 60분, 5.5배"는 <b>틀렸다.</b> 로그 전수로 되짚었다:
            //
            //   09-02 ~ 09-06  로그 19개   총 11분 20초 / 전투 5분 11초 / 이동 6분 09초
            //   09-07 ~ 09-09  로그 12개   총 60분 00초 / 전투 0분 00초 / 이동 60분 00초
            //
            // 60분은 계약이 길어진 것이 아니라 <b>09-07 ae33ac8 의 회귀</b>였다 — 배치에서 초기화 안 된
            // 조타를 멈춘 조타로 읽어 배가 한 걸음도 안 갔고, 아래 항해 고리의 3,600초 상한에 걸린 값이다
            // (01e6256 에서 닫았다. 지금 다시 11분 20초). <b>㉪(지도 서쪽 육지·목 원)로 바뀐 것은 없다</b> —
            // 11분 20초는 ㉪ 전(09-02~06)과 ㉪ 뒤(09-14) 가 같다.
            //
            // 그래서 5-8에 적을 것은 "계약 길이가 변했다"가 아니라 8월부터의 그 문장 그대로다:
            // <b>목표 9~11분 / 4~5분 / 5~6분에 근거가 없고, 실측은 11분 20초 / 5분 11초 / 6분 09초다.</b>
            // (09-14 보고에는 "총합만 안에 든다"라고 적었는데 그것도 값과 다르다 — 위 "목표 대조" 줄이
            // 셋 다 "벗어남"을 찍는다. 11분 20초는 11분 밖이다. 셋 다 벗어난다.)
            //
            // 이 줄이 실패인 채로 오래 가므로 안의 수(총 초)를 기준선에 넘긴다 — 아래 Verdict.Say 의 value.
            // 다음에 이 안에서 수가 뒤집히면 RunAllChecks 요약이 그 실행에서 실패로 낸다.
            bool totalOk = total >= 540f && total <= 660f;    // 9~11분
            bool combatOk = combat >= 240f && combat <= 300f; // 4~5분
            bool sailOk = sail >= 300f && sail <= 360f;       // 5~6분

            Debug.Log($"[계약검증] 목표 대조 — 총 10분 안팎 {(totalOk ? "든다" : "벗어남")} / " +
                      $"전투 4~5분 {(combatOk ? "든다" : "벗어남")} / " +
                      $"이동 5~6분 {(sailOk ? "든다" : "벗어남")}");

            // ── 여기가 이 검사의 유일한 판정이다 ──────────────────────────
            //
            // <b>2026-09-02까지 이 검사에는 판정이 없었다.</b> 위 "목표 대조" 줄이
            // "통과"라는 낱말을 우연히 담고 있어서 전체 검증이 그걸 판정 한 줄로 세고 있었다.
            // 셋 중 하나라도 목표에 들면 "통과"가 적혔고, 셋 다 벗어나자 그 낱말이 사라져
            // <b>판정 0개 — 대상에 닿지 않았다</b>가 됐다. 검사는 그대로 돌고 있었는데도.
            //
            // 그래서 낱말을 "든다/벗어남"으로 바꾸고, 판정을 여기 따로 세운다.
            // 판정이 우연히 세어지는 자리는 판정이 아니다.
            // 문구를 "계약이 목표에 든다"로 적으면 <b>"계약을 짧게 만들어라"로 읽힌다.</b>
            // 근거 없는 목표를 상대로 계약을 고치면 잘못된 방향으로 손대게 된다.
            // 지금 실패는 계약이 아니라 <b>목표</b>를 가리켜야 한다.
            //
            // <b>이 줄은 5-8까지 실패로 남는다.</b> 그래서 안의 수(총 초)를 기준선에 넘긴다 —
            // 2026-09-07 ~ 09-09 에 이 줄 안에서 11분 20초가 60분 00초로 뒤집혔는데
            // 판정은 그대로 실패라 로그 12개가 그냥 지나갔다 (SilentShapes ⑦).
            // 문턱 1초: 2026-09-14 다섯 번 다시 재어 표시(11분 20초)가 같았고, 왕복 표기 680.250244 도 그 뒤 실행에서 같았다 (흔들림 0).
            // 표시가 초 단위라 1초를 문턱으로 둔다 — 회귀는 +2,920초였다.
            Verdict.Say(Tag,
                "계약 길이 목표값에 근거가 있다 — " +
                $"실측 총 {Format(total)} / 전투 {Format(combat)} / 이동 {Format(sail)} " +
                "(목표 9~11분 / 4~5분 / 5~6분)",
                totalOk && combatOk && sailOk,
                "목표값은 2026-08-20 e01e415에서 근거 없이 들어왔다. " +
                "전투 4~5분은 <b>처음부터</b> 벗어나 있었다 — 5분 11초. " +
                "목표를 정할 때 실제를 한 번도 안 재 봤다는 뜻이다. " +
                "5-8에서 정할 것: 한 판이 몇 분이어야 하는가를 " +
                "<b>플레이어가 지루해지는 지점</b>에서 재고, 전투 몫은 " +
                "약탈 분포가 흔들리지 않는 최소 판수에서 역산할 것",
                value: total, tolerance: 1f);
        }

        /// <summary>
        /// 1x로 떨어져 있던 구간. 계산에 안 들어간 몫이 여기 있는지 본다.
        /// 배가 멈춰 있는 동안의 1x는 전투 시간과 겹치므로 따로 세지 않으면 이중 계산이 된다.
        /// </summary>
        private static void ReportSlowWindow(
            List<float> windows, List<float> sailingParts, List<float> transitions, List<float> durations)
        {
            float window = Average(windows);
            float sailingPart = Average(sailingParts);
            float transition = Average(transitions);
            float combatOnly = 0f;
            foreach (float d in durations) { combatOnly += d; }
            combatOnly /= Mathf.Max(1, windows.Count);

            Debug.Log($"[계약검증] 1x 구간 — 판당 {Format(window)} " +
                      $"(전투 {Format(combatOnly)} + 전환 {Format(transition)} + " +
                      $"항해 중 {sailingPart:F2}초)");
            Debug.Log($"[계약검증] 그중 배가 움직이던 1x는 판당 {sailingPart:F2}초 / " +
                      $"{(sailingPart < 1f ? "예산에 영향 없음" : "예산에 반영 필요")}");
        }

        /// <summary>세 번의 전투가 서로 다르게 느껴질 여지가 있는지.</summary>
        private static void ReportVariety(List<string> orders, List<float> durations)
        {
            var counts = new Dictionary<string, int>();
            foreach (string order in orders)
            {
                counts[order] = counts.TryGetValue(order, out int c) ? c + 1 : 1;
            }

            var text = new System.Text.StringBuilder();
            foreach (var pair in counts) { text.Append($"{pair.Key} {pair.Value}회  "); }

            Debug.Log($"[계약검증] 파 방향 순서 {orders.Count}회 중 서로 다른 조합 {counts.Count}가지 — {text}");
            Debug.Log($"[계약검증] 전투 길이 {Min(durations):F0}~{Max(durations):F0}초 " +
                      $"(평균 {Average(durations):F0}초, 최장-최단 차 {Max(durations) - Min(durations):F0}초)");
        }

        private static float Average(List<float> values)
        {
            if (values.Count == 0) { return 0f; }
            float sum = 0f;
            foreach (float v in values) { sum += v; }
            return sum / values.Count;
        }

        private static float Min(List<float> values)
        {
            if (values.Count == 0) { return 0f; }
            float min = float.PositiveInfinity;
            foreach (float v in values) { min = Mathf.Min(min, v); }
            return min;
        }

        private static float Max(List<float> values)
        {
            float max = 0f;
            foreach (float v in values) { max = Mathf.Max(max, v); }
            return max;
        }

        private static string Format(float seconds)
        {
            int total = Mathf.RoundToInt(seconds);
            return $"{total / 60}분 {total % 60:00}초";
        }
    }
}
