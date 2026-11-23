using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 폭풍 손상의 식과 탈출(화물 투기) 판정이 게임과 균형 모델에서 같은 값을 내는지 —
    /// 실제 StormRun을 끝까지 돌려 대조한다.
    ///
    /// <b>왜 필요한가.</b> 폭풍 손상을 균형 모델(StormBalanceCheck)은 max(이미 입은 몫, 새 몫)으로,
    /// 게임은 합으로 세고 있었다. 모델이 "탈출은 이만큼 싸다"고 말해도 게임은 그만큼 싸게 해 주지 않았다.
    /// 식을 한 곳(<see cref="StormDamage"/>)으로 모았지만, 모았다는 것과 게임이 그 식대로 움직인다는 것은
    /// 다른 사실이다 — StormRun 은 합을 계산하지 않는다. Damage는 두고 RemainingDamage만 갈아 끼우는
    /// <b>상태</b>로 합을 실현한다. 그래서 식을 읽어서는 게임이 합으로 세는지 알 수 없고, 돌려 봐야 안다.
    ///
    /// <b>무엇을 보나.</b>
    ///   ① 건넌 거리에 비례해 손상이 들어온다 — 모델의 "이미 입은 몫 = moment × 통과 손상"이 게임과 같은가.
    ///   ② 폭풍 중에 다시 그린 뒤 끝까지 간 총량이 모델의 식(<see cref="StormBalanceCheck.EscapeDamage"/>)과 같은가.
    ///   ③ StormTrigger가 Replan에 넘기는 남은 몫이 식의 값 그대로인가 (중간에 계수나 max가 끼지 않았는가).
    ///   ④ 탈출 판정 — 모델이 탈출로 센 후보(<see cref="StormBalanceCheck.IsEscaped"/>)를 게임이 탈출로 읽는가,
    ///      그대로 지난 폭풍이 탈출로 읽히지 않는가(부동소수 오차를 문턱 <see cref="StormDamage.Epsilon"/>이 거르는가),
    ///      문턱의 위아래에서 규칙대로 갈리는가, 여러 번 고쳐 그려도 판정이 한 번인가.
    ///   ⑤ 정산 — 탈출이면 CombatSession → ContractSummary → ContractLedger를 지나 장부에 정확히 한 번, 모델과
    ///      같은 산수(<see cref="ContractLedger.JettisonCost"/>)로 들어가고, 접힌 폭풍은 정산되지 않는가.
    ///
    /// ②가 걸리는 모양을 값으로 확인했다 — 모델이 옛 max 식이던 때 이 격자에서 어긋나는 시나리오가 있다
    /// (이미 입은 몫과 새 몫이 둘 다 양수이면 합과 큰 쪽이 갈린다). 아래 "갈리는 시나리오" 줄이 그 수를 센다.
    /// </summary>
    public static class StormDamageCheck
    {
        private const string Tag = "폭풍손상";
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>다시 그리는 때. 폭풍을 이만큼 건넌 뒤 (통과 손상의 몇 %를 이미 입었나).</summary>
        private static readonly float[] Moments = { 0f, 0.25f, 0.5f, 0.75f };

        /// <summary>새 항로가 구역 안을 지나는 거리 (km). 0은 완전히 빠져나가는 항로다.</summary>
        private static readonly float[] EscapeKm = { 0f, 1f, 5f, 20f, 50f, 100f, 200f };

        /// <summary>
        /// 한 폭풍을 이만큼의 걸음으로 건넌다. StormRun은 걸음마다 남은 몫을 비례로 나눠 주므로,
        /// 걸음이 많을수록 부동소수 오차가 쌓인다 — 실제 재생의 프레임 수(수천)보다 적게 잡아도
        /// 오차가 문턱의 한 자리 아래인 것을 로그의 "최대 오차"로 확인한다.
        /// </summary>
        private const int Steps = 200;

        /// <summary>시험용 건넘 거리 (m). 손상 계산과는 무관하다 — 몫이 거리에 비례하는지만 본다.</summary>
        private const float Crossing = 400f;

        /// <summary>다시 그린 뒤 남은 거리 (m). 처음과 달라야 Replan이 "바뀌었다"로 받는다.</summary>
        private const float NewCrossing = 150f;

        /// <summary>
        /// 어긋남 문턱 (손상 단위, 선체 100 중). StormRun.Replan이 "항로가 안 바뀌었다"로 보는 문턱이
        /// 손상 0.001이다 — 게임 스스로 같은 값으로 보는 크기 아래는 어긋남으로 세지 않는다.
        /// </summary>
        private const float Tolerance = 0.001f;
        private const string JettisonLabel = "화물 유실";

        [MenuItem("Tools/Voyage/Run Storm Damage Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var trigger = Object.FindFirstObjectByType<StormTrigger>();
            var stormZone = Object.FindFirstObjectByType<StormZone>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var ship = Object.FindFirstObjectByType<ShipController>();
            var registry = Object.FindFirstObjectByType<PortRegistry>();

            if (trigger == null || stormZone == null || route == null || ship == null
                || registry == null || stormZone.circles.Count == 0)
            {
                Debug.LogError("[폭풍손상] 컴포넌트를 찾지 못했다.");
                return;
            }

            float rate = trigger.damagePerInsideKm;
            float insideKm = 2f * stormZone.circles[0].radius;

            // 시험 대상은 씬의 StormRun이 아니라 같은 클래스를 새로 세운 것이다 — 씬 것은 바다 무대에
            // 딸려 있어 무대를 올려야 하고, 여기서 보는 것은 무대가 아니라 손상을 세는 상태 기계다.
            var helmObject = new GameObject("StormDamageCheck helm");
            var runObject = new GameObject("StormDamageCheck run");

            try
            {
                var helm = helmObject.AddComponent<CombatShipController>();
                helm.RestoreHull();

                var run = runObject.AddComponent<StormRun>();
                run.helm = helm;

                CheckByRunning(run, helm, rate, insideKm);
                CheckTriggerHandsOver(trigger, stormZone, route, ship, registry, run);
                CheckUntouchedIsNotEscape(run, helm);
                CheckEscapeRules(run, helm, rate, insideKm);
            }
            finally
            {
                Object.DestroyImmediate(runObject);
                Object.DestroyImmediate(helmObject);
            }

            // 정산은 진짜 씬의 CombatSession·ContractSummary·ContractLedger를 지나야 하므로 바다 무대를 얹는다.
            CheckSettlement(rate, insideKm);
        }

        /// <summary>폭풍 한 번을 실제로 돌린다. 걸음마다 helm 속도를 세우고 StormRun.Advance를 부른다.</summary>
        private static void CheckByRunning(StormRun run, CombatShipController helm, float rate, float insideKm)
        {
            float speed = Mathf.Min(4f, helm.maxSpeed);
            float dt = Crossing / (speed * Steps);

            int scenarios = 0;
            int finished = 0;
            int discriminating = 0;
            int escapeMismatch = 0;
            int escapes = 0;
            float worstTaken = 0f;
            float worstTotal = 0f;
            float worstProjected = 0f;
            string worstWhere = string.Empty;

            foreach (float moment in Moments)
            {
                foreach (float escapeKm in EscapeKm)
                {
                    run.crossingDistance = Crossing;
                    run.totalDamage = StormDamage.ForInsideKm(insideKm, rate);
                    run.Begin();
                    float entryDamage = run.totalDamage;

                    int stepsBefore = Mathf.RoundToInt(moment * Steps);
                    for (int i = 0; i < stepsBefore; i++)
                    {
                        helm.SetSpeedDirect(speed);
                        run.Advance(dt);
                    }

                    float taken = run.Damage;

                    // StormTrigger.UpdateRunningStorm이 하는 그대로다 — 남은 몫은 식의 값이고, 남은 거리는 새 항로의 몫.
                    float newPart = StormDamage.ForInsideKm(escapeKm, rate);
                    run.Replan(NewCrossing, newPart);
                    float projected = run.ProjectedDamage;

                    int guard = 0;
                    while (!run.IsFinished && guard++ < Steps * 4)
                    {
                        helm.SetSpeedDirect(speed);
                        run.Advance(dt);
                    }

                    scenarios++;
                    if (run.IsFinished)
                    {
                        finished++;
                    }

                    // 모델이 쓰는 식 그대로 부른다 — 식을 베껴 적으면 이 대조가 아무것도 증명하지 못한다.
                    float model = StormBalanceCheck.EscapeDamage(moment, entryDamage, escapeKm, rate);

                    float takenError = Mathf.Abs(taken - moment * entryDamage);
                    float totalError = Mathf.Abs(run.Damage - model);
                    float projectedError = Mathf.Abs(projected - model);

                    // 모델이 탈출로 센 후보를 게임이 탈출로 읽는가 — 모델이 투기를 무는 때와 게임이 무는 때.
                    bool modelEscaped = StormBalanceCheck.IsEscaped(moment, entryDamage, escapeKm, rate);
                    if (modelEscaped != run.Escaped)
                    {
                        escapeMismatch++;
                    }

                    if (run.Escaped)
                    {
                        escapes++;
                    }

                    if (taken > 0f && newPart > 0f && Mathf.Min(taken, newPart) > 10f * Tolerance)
                    {
                        discriminating++;
                    }

                    if (totalError > worstTotal)
                    {
                        worstWhere = $"moment {moment * 100f:F0}% · 새 항로 {escapeKm:F0} km";
                    }

                    worstTaken = Mathf.Max(worstTaken, takenError);
                    worstTotal = Mathf.Max(worstTotal, totalError);
                    worstProjected = Mathf.Max(worstProjected, projectedError);
                }
            }

            Debug.Log($"[폭풍손상] 격자 — 시나리오 {scenarios}개 / 최대 오차: 이미 입은 몫 {worstTaken:F5} · " +
                      $"끝난 총량 {worstTotal:F5} · 다시 그린 순간의 예상 {worstProjected:F5}" +
                      (worstTotal > 0f ? $" (가장 큰 곳: {worstWhere})" : string.Empty));

            Verdict.Say(Tag,
                $"이 검사가 실제로 쟀다 — 시나리오 {scenarios}개 중 끝까지 간 것 {finished}개 / " +
                $"이미 입은 몫과 새 몫이 둘 다 있어 합과 큰 쪽이 갈리는 것 {discriminating}개",
                scenarios > 0 && finished == scenarios && discriminating > 0,
                "끝까지 못 가면 총량을 못 본다. 갈리는 시나리오가 0이면 합과 max를 구별 못 하는 격자다");

            Verdict.Say(Tag,
                $"손상은 건넌 거리에 비례해 들어온다 — 모델의 '이미 입은 몫 = moment × 통과 손상'과 게임의 차이 최대 {worstTaken:F5}",
                worstTaken <= Tolerance,
                "모델은 moment를 '통과 손상의 몇 %를 이미 입었나'로 쓴다. 게임이 거리에 비례하지 않게 주면 그 정의가 깨진다");

            Verdict.Say(Tag,
                $"다시 그린 폭풍의 총량이 모델의 식과 같다 — 게임이 끝까지 가서 입은 손상과 StormBalanceCheck.EscapeDamage의 차이 최대 {worstTotal:F5}",
                worstTotal <= Tolerance,
                "어긋나면 모델이 말하는 탈출의 값이 게임에서는 사실이 아니다. 이미 입은 손상 위에 새 몫이 더해져야 한다");

            Verdict.Say(Tag,
                $"StormRun이 예상하는 총량이 끝난 뒤 입은 손상과 같다 — 다시 그린 순간의 ProjectedDamage와 모델의 차이 최대 {worstProjected:F5}",
                worstProjected <= Tolerance,
                "ProjectedDamage는 StormDamage.Total 한 곳이다. 다시 그린 순간의 예상이 끝난 뒤의 실제와 다르면 상태가 합을 보존하지 않는다");

            Verdict.Say(Tag,
                $"모델이 탈출로 센 후보를 게임도 탈출로 읽는다 — 시나리오 {scenarios}개 중 어긋난 것 {escapeMismatch}개 " +
                $"(게임이 탈출로 읽은 것 {escapes}개)",
                escapeMismatch == 0 && escapes > 0 && escapes < scenarios,
                "모델은 탈출로 센 후보에만 투기를 문다. 게임이 다르게 읽으면 모델이 재는 대가와 게임이 걷는 대가가 갈린다. " +
                "탈출이 하나도 없거나 전부면 어느 쪽도 못 가려낸 격자다");
        }

        /// <summary>StormTrigger가 폭풍 중에 Replan에 넘기는 남은 몫이 식의 값 그대로인가.</summary>
        private static void CheckTriggerHandsOver(
            StormTrigger trigger, StormZone stormZone, VoyageRoute route, ShipController ship,
            PortRegistry registry, StormRun run)
        {
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;
            StormRun savedStorm = trigger.storm;

            // 폭풍을 가장 두껍게 지나는 쌍에서 잰다 — 폭풍을 안 지나는 쌍에서는 0 = 0이라 아무것도 증명하지 못한다.
            float best = 0f;
            PortMarker bestFrom = null;
            PortMarker bestTo = null;

            for (int a = 0; a < registry.ports.Count; a++)
            {
                for (int b = a + 1; b < registry.ports.Count; b++)
                {
                    route.origin = registry.ports[a];
                    route.destination = registry.ports[b];
                    route.ClearWaypoints();

                    float inside = stormZone.MeasureInside(route.Points);
                    if (inside > best)
                    {
                        best = inside;
                        bestFrom = registry.ports[a];
                        bestTo = registry.ports[b];
                    }
                }
            }

            if (bestFrom == null)
            {
                route.origin = savedOrigin;
                route.destination = savedDestination;
                route.ClearWaypoints();
                Verdict.Say(Tag, "StormTrigger가 넘기는 남은 몫 — 폭풍을 지나는 항구 쌍이 없어 잴 수 없다", false,
                            "폭풍 배치가 깨졌거나 이 검사가 대상에 닿지 못한 것이다");
                return;
            }

            route.origin = bestFrom;
            route.destination = bestTo;
            route.ClearWaypoints();
            route.ClearStartOverride();
            ship.ResetToStart();

            trigger.storm = run;
            run.crossingDistance = Crossing;
            run.totalDamage = 2f;
            run.Begin();
            run.helm.SetSpeedDirect(4f);
            run.Advance(Crossing / (2f * run.helm.CurrentSpeed));

            // 이미 입은 손상이 있는 상태에서 새 항로 계획을 적용한다.
            trigger.UpdateRunningStorm();

            float remainingKm = trigger.RemainingInsideKm();
            float expected = StormDamage.ForInsideKm(remainingKm, trigger.damagePerInsideKm);

            Verdict.Say(Tag,
                $"StormTrigger가 Replan에 넘긴 남은 몫이 식의 값이다 — {bestFrom.portName}–{bestTo.portName} " +
                $"구역 {remainingKm:F0} km / StormRun 남은 손상 {run.RemainingDamage:F4} / 식 {expected:F4}",
                remainingKm > 1f && Mathf.Abs(run.RemainingDamage - expected) <= Tolerance,
                "구역을 지나지 않으면(0 km) 0 = 0이라 아무것도 증명하지 못한다. 어긋나면 트리거가 식 밖에서 값을 만지고 있다");

            var editor = Object.FindFirstObjectByType<RouteEditor>();
            string readout = editor != null ? editor.BuildStormDamage() : string.Empty;
            float projected = run.ProjectedDamage;
            string amount = editor != null && editor.ledger != null
                ? ContractLedger.FormatAmount(-projected * editor.ledger.repairPerHullDamage)
                : string.Empty;

            // 같은 항로에서 더 진행해도 화면의 예상 총량은 늘지 않는다.
            float damageTaken = run.Damage;
            run.Advance(run.RemainingCrossing / (2f * run.helm.CurrentSpeed));
            trigger.UpdateRunningStorm();
            string later = editor != null ? editor.BuildStormDamage() : string.Empty;
            Verdict.Say(Tag,
                $"항로 편집 표시가 재계획 손상과 같다 — 누적 {damageTaken:F4} / 새 잔여 {expected:F4} / 합 {projected:F4} / 표시 {readout.Trim()} / 진행 후 {later.Trim()}",
                damageTaken > 0f && run.Damage > damageTaken && run.IsRunning
                && amount.Length > 0 && readout.Contains($"폭풍 손상 {projected:F1} ({amount})") && later == readout,
                "재계획의 누적 손상과 새 잔여 손상을 모두 보여주고, 항로를 유지할 때 손상을 중복 합산하지 않는다");

            run.Stop();
            trigger.storm = savedStorm;
            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();
            route.ClearStartOverride();
            ship.ResetToStart();
        }

        /// <summary>
        /// 그대로 지난 폭풍이 탈출로 읽히지 않는가 — 그리고 문턱이 부동소수 오차보다 충분히 큰가.
        ///
        /// 아무것도 안 한 플레이어가 화물을 잃으면 안 된다. StormRun은 걸음마다 남은 손상을 비례로 덜어
        /// Damage에 쌓으므로 걸음이 많을수록 반올림이 쌓인다. 실제 재생이 겪을 만한 범위(프레임 15~240 fps에 ±30% 흔들림,
        /// 속도, 건널 거리, 손상 총량)를 바꿔 가며 항로를 안 건드린 폭풍을 돌리고, 들어설 때의 각오와 끝난 손상의
        /// 차이 최대값을 잰다. 트리거가 매 프레임 같은 값으로 Replan을 부르는 것도 그대로 흉내 낸다(걸러져야 한다).
        /// </summary>
        private static void CheckUntouchedIsNotEscape(StormRun run, CombatShipController helm)
        {
            var random = new System.Random(20261026);
            // 속도 1.5는 폭풍 안에서 S로 속도 단계를 25%까지 내린 배(최고 8 x 폭풍 상한 0.75 x 0.25)다 —
            // 오래 머무는 만큼 걸음이 가장 많이 쌓이는 쪽이라 일부러 넣었다.
            float[] framesPerSecond = { 15f, 30f, 60f, 144f, 240f };
            float[] speeds = { 1.5f, 3f, 4.5f, 6f };
            float[] crossings = { 200f, 382f, 764f, 1500f };
            float[] damages = { 1f, 10f, 25f };

            int runs = 0;
            int misread = 0;
            int unfinished = 0;
            long steps = 0;
            float worstGap = 0f;
            string worstWhere = string.Empty;

            using (var finishes = new LogCounter("[폭풍] 통과"))
            {
                foreach (float fps in framesPerSecond)
                {
                    foreach (float speed in speeds)
                    {
                        foreach (float crossing in crossings)
                        {
                            foreach (float damage in damages)
                            {
                                run.crossingDistance = crossing;
                                run.totalDamage = damage;
                                run.Begin();

                                int guard = 0;
                                while (!run.IsFinished && guard++ < 400000)
                                {
                                    float dt = (1f / fps) * (0.7f + 0.6f * (float)random.NextDouble());
                                    helm.SetSpeedDirect(speed);

                                    // 트리거가 매 프레임 같은 값을 넘기는 그대로 — Replan이 걸러서 아무 일도 없어야 한다.
                                    run.Replan(crossing, damage);
                                    run.Advance(dt);
                                }

                                steps += guard;
                                runs++;

                                if (!run.IsFinished)
                                {
                                    unfinished++;
                                }

                                if (run.Escaped)
                                {
                                    misread++;
                                }

                                float gap = Mathf.Abs(damage - run.Damage);
                                if (gap > worstGap)
                                {
                                    worstGap = gap;
                                    worstWhere = $"{fps:F0} fps · 속도 {speed:0.#} · 거리 {crossing:F0} m · 손상 {damage:F0} · {guard}걸음";
                                }
                            }
                        }
                    }
                }

                Debug.Log($"[폭풍손상] 그대로 지난 폭풍 — {runs}판 / 걸음 {steps:N0} / 각오와 입은 손상의 차이 최대 {worstGap:F6} " +
                          $"(가장 큰 곳: {worstWhere}) / 문턱 {StormDamage.Epsilon}");

                Verdict.Say(Tag,
                    $"그대로 지난 폭풍은 탈출이 아니다 — {runs}판 중 탈출로 읽힌 것 {misread}판 / 끝나지 못한 것 {unfinished}판 / " +
                    $"끝난 폭풍의 '통과' 로그 {finishes.Count}회",
                    runs > 0 && misread == 0 && unfinished == 0 && finishes.Count == runs,
                    "아무것도 안 한 플레이어가 화물을 잃으면 안 된다. 폭풍마다 Finish가 정확히 한 번 불렸는지도 로그 줄 수로 센다");
            }

            Verdict.Say(Tag,
                $"탈출 문턱이 부동소수 오차의 열 배 이상이다 — 각오와 입은 손상의 차이 최대 {worstGap:F6} × 10 = {worstGap * 10f:F5} ≤ 문턱 {StormDamage.Epsilon}",
                worstGap * 10f <= StormDamage.Epsilon,
                "문턱이 오차 가까이 있으면 프레임 간격 하나로 그대로 지난 폭풍이 탈출로 읽힌다. " +
                "문턱을 올리거나 StormRun의 누적 방식을 고칠 것 (작은 탈출이 공짜가 되는 크기도 같이 볼 것 — StormDamage.Epsilon 주석)");
        }

        /// <summary>한 번의 다시 그리기. 몇 걸음째에, 어떤 남은 손상과 남은 거리를 Replan에 넘기는가.</summary>
        private readonly struct Redraw
        {
            public readonly int Step;
            public readonly float RemainingDamage;
            public readonly float RemainingCrossing;

            public Redraw(int step, float remainingDamage, float remainingCrossing = NewCrossing)
            {
                Step = step;
                RemainingDamage = remainingDamage;
                RemainingCrossing = remainingCrossing;
            }
        }

        /// <summary>
        /// 폭풍 한 번을 정해진 다시 그리기와 함께 끝까지 돌린다. 끝난 뒤에도 걸음과 Replan을 더 불러 본다 —
        /// 끝난 폭풍이 다시 끝나거나 판정이 바뀌면 안 된다.
        /// </summary>
        private static void Drive(
            StormRun run, CombatShipController helm, float entryDamage, params Redraw[] redraws)
        {
            float speed = Mathf.Min(4f, helm.maxSpeed);
            float dt = Crossing / (speed * Steps);

            run.crossingDistance = Crossing;
            run.totalDamage = entryDamage;
            run.Begin();

            int next = 0;
            for (int step = 0; !run.IsFinished && step < Steps * 4; step++)
            {
                while (next < redraws.Length && redraws[next].Step <= step)
                {
                    run.Replan(redraws[next].RemainingCrossing, redraws[next].RemainingDamage);
                    next++;
                }

                helm.SetSpeedDirect(speed);
                run.Advance(dt);
            }

            for (int extra = 0; extra < 50; extra++)
            {
                helm.SetSpeedDirect(speed);
                run.Replan(NewCrossing + extra, 0f);
                run.Advance(dt);
            }
        }

        /// <summary>탈출 판정이 규칙대로 갈리는가 — 줄이면 탈출, 늘리면 아니고, 문턱의 위아래에서 갈리고, 한 번만 센다.</summary>
        private static void CheckEscapeRules(StormRun run, CombatShipController helm, float rate, float insideKm)
        {
            float total = StormDamage.ForInsideKm(insideKm, rate);
            float eps = StormDamage.Epsilon;

            var wrong = new System.Collections.Generic.List<string>();
            int storms = 0;

            using (var finishes = new LogCounter("[폭풍] 통과"))
            {
                void Expect(string name, bool expectEscape, params Redraw[] redraws)
                {
                    Drive(run, helm, total, redraws);
                    storms++;

                    if (run.Escaped != expectEscape || !run.IsFinished)
                    {
                        wrong.Add($"{name}: 기대 {(expectEscape ? "탈출" : "아님")} / 실제 {(run.Escaped ? "탈출" : "아님")}" +
                                  $" (입은 {run.Damage:F3} · 각오 {run.EntryDamage:F3})");
                    }
                }

                Expect("그대로", false);
                Expect("처음에 구역을 거의 비켜 감 (5 km)", true, new Redraw(0, StormDamage.ForInsideKm(5f, rate)));
                Expect("반쯤 건넌 뒤 5 km로 줄임", true, new Redraw(Steps / 2, StormDamage.ForInsideKm(5f, rate)));
                Expect("구역을 두 배로 늘림", false, new Redraw(0, total * 2f));
                Expect("줄였다가 원래 항로로 되돌림",
                       false,
                       new Redraw(20, StormDamage.ForInsideKm(5f, rate)),
                       new Redraw(40, total, NewCrossing + 1f));
                Expect("네 번 고쳐 그려 계속 줄임", true,
                       new Redraw(10, StormDamage.ForInsideKm(100f, rate), NewCrossing),
                       new Redraw(30, StormDamage.ForInsideKm(50f, rate), NewCrossing + 1f),
                       new Redraw(50, StormDamage.ForInsideKm(20f, rate), NewCrossing + 2f),
                       new Redraw(70, StormDamage.ForInsideKm(5f, rate), NewCrossing + 3f));

                // 문턱의 위아래. 문턱은 Replan이 "안 바뀌었다"로 거르는 크기(손상 0.001)보다 크지만, 거리도 함께
                // 바꿔 Replan이 두 경우 다 받아들이게 하고 문턱 자체만 본다.
                Expect("문턱의 두 배만큼 줄임 → 탈출", true, new Redraw(0, total - 2f * eps));
                Expect("문턱의 절반만큼 줄임 → 탈출 아님", false, new Redraw(0, total - 0.5f * eps));

                Verdict.Say(Tag,
                    $"탈출 판정이 규칙대로 갈린다 — 시나리오 {storms}개 중 어긋난 것 {wrong.Count}개" +
                    (wrong.Count > 0 ? $" [{string.Join(" / ", wrong)}]" : string.Empty),
                    storms > 0 && wrong.Count == 0,
                    "줄이면 탈출, 늘리면 아님, 줄였다 되돌리면 아님, 문턱(StormDamage.Epsilon)의 두 배는 탈출, 절반은 아님");

                Verdict.Say(Tag,
                    $"판정은 폭풍당 한 번이다 — 폭풍 {storms}번에 끝났다는 '통과' 로그 {finishes.Count}회 " +
                    "(끝난 뒤에도 걸음과 Replan을 50번씩 더 불렀다)",
                    storms > 0 && finishes.Count == storms,
                    "Finish가 두 번 불리면 같은 폭풍을 두 번 정산할 수 있다. 중복을 막는 깃발이 따로 없는 까닭은 Advance가 끝난 폭풍을 돌려보내기 때문이다");
            }
        }

        /// <summary>
        /// 탈출 정산이 실제 씬의 CombatSession → ContractSummary → ContractLedger를 지나 장부에 정확히 한 번,
        /// 모델과 같은 산수로 들어가는가. 접힌 폭풍은 정산되지 않는가.
        /// </summary>
        private static void CheckSettlement(float rate, float insideKm)
        {
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Additive);

            var session = Object.FindFirstObjectByType<CombatSession>();
            var summary = Object.FindFirstObjectByType<ContractSummary>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var ship = Object.FindFirstObjectByType<ShipController>();
            var stage = Object.FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);

            if (session == null || summary == null || ledger == null || ship == null
                || stage == null || stage.storm == null || stage.helm == null)
            {
                Verdict.Say(Tag, "투기 정산 — 세션·집계·장부·바다 무대 중 없는 것이 있어 잴 수 없다", false,
                            "이 검사가 대상에 닿지 못한 것이다");
                return;
            }

            // 재생에서는 SeaStageLoader가 하는 연결이다 (RuntimeBound 필드). 배치에서는 손으로 한다.
            session.stage = stage;
            summary.helm = stage.helm;
            if (stage.storm.helm == null)
            {
                stage.storm.helm = stage.helm;
            }

            bool savedInstant = session.instantTransitions;
            session.instantTransitions = true;

            float speed = Mathf.Min(4f, stage.helm.maxSpeed);
            float dt = Crossing / (speed * Steps);
            float total = StormDamage.ForInsideKm(insideKm, rate);

            // 폭풍 한 번을 세션으로 시작해 끝까지(또는 접을 때까지) 돌린다.
            void Storm(bool abort, params Redraw[] redraws)
            {
                stage.helm.RestoreHull();
                summary.ResetContract();
                stage.helm.ResetToCruise();
                ship.ResetToStart();

                stage.storm.totalDamage = total;
                stage.storm.crossingDistance = Crossing;
                session.BeginStorm("StormDamageCheck");

                int next = 0;
                for (int step = 0; stage.storm.IsRunning && step < Steps * 4; step++)
                {
                    while (next < redraws.Length && redraws[next].Step <= step)
                    {
                        stage.storm.Replan(redraws[next].RemainingCrossing, redraws[next].RemainingDamage);
                        next++;
                    }

                    stage.helm.SetSpeedDirect(speed);
                    stage.storm.Advance(dt);
                    summary.Advance(dt);

                    if (abort && step == Steps / 2)
                    {
                        break;
                    }
                }

                if (abort)
                {
                    session.AbortToSailing();
                }
                else
                {
                    session.EndCombat("폭풍 통과");
                }
            }

            bool entered;
            string lineProblem = string.Empty;

            // ── 그대로 지난 폭풍 ──
            Storm(false);
            entered = session.CombatsStarted > 0;
            int plainCount = summary.JettisonCount;
            float plainJettison = ledger.Jettison;
            float plainNet = ledger.Net;
            bool plainBack = session.Phase == VoyagePhase.Sailing && !session.IsStorm;
            bool plainLine = TryFindLine(ledger, out ContractLedger.Line plainLineValue);
            float plainLineSum = SumOfItems(ledger);
            float plainRepair = ledger.Repair;
            float plainShipping = ledger.Shipping;

            // ── 여러 번 고쳐 그려 줄여서 지난 폭풍 ──
            Storm(false,
                  new Redraw(Steps / 4, StormDamage.ForInsideKm(100f, rate), NewCrossing),
                  new Redraw(Steps / 2, StormDamage.ForInsideKm(20f, rate), NewCrossing + 1f),
                  new Redraw(Steps * 3 / 4, StormDamage.ForInsideKm(5f, rate), NewCrossing + 2f));
            int escapedCount = summary.JettisonCount;
            float escapedJettison = ledger.Jettison;
            float escapedNet = ledger.Net;
            bool escapedLine = TryFindLine(ledger, out ContractLedger.Line escapedLineValue);
            float escapedLineSum = SumOfItems(ledger);
            float escapedShipping = ledger.Shipping;
            float escapedRepair = ledger.Repair;
            float expectedCost = ContractLedger.JettisonCost(escapedShipping, ledger.jettisonFraction);
            var panel = Object.FindFirstObjectByType<ContractResultPanel>(FindObjectsInactive.Include);
            string[] panelLabels = panel != null ? panel.BuildLedgerColumn(false).Split('\n') : System.Array.Empty<string>();
            string[] panelAmounts = panel != null ? panel.BuildLedgerColumn(true).Split('\n') : System.Array.Empty<string>();
            int repairRow = System.Array.FindIndex(panelLabels, line => line.Contains(">수리비<"));
            int lossRow = System.Array.FindIndex(panelLabels, line => line.Contains($">{JettisonLabel}<"));
            string lossAmount = ContractLedger.FormatAmount(-escapedJettison);
            bool panelShowsJettison = repairRow >= 0 && lossRow == repairRow + 1
                                      && lossRow < panelAmounts.Length && panelAmounts[lossRow].Contains($">{lossAmount}<");

            // 같은 세션에서 한 번 더 끝내라고 해도 이미 끝난 폭풍이라 정산이 늘지 않는다.
            session.EndCombat("폭풍 통과 (두 번째 호출)");
            int afterSecondEnd = summary.JettisonCount;

            // ── 접힌 폭풍 (줄이긴 했지만 끝나기 전에 계약이 바뀌었다) ──
            Storm(true, new Redraw(0, StormDamage.ForInsideKm(5f, rate)));
            int abortedCount = summary.JettisonCount;
            float abortedJettison = ledger.Jettison;

            session.instantTransitions = savedInstant;

            Verdict.Say(Tag,
                $"이 검사가 실제로 세션을 지났다 — 폭풍 시작 {session.CombatsStarted}번 / 끝난 뒤 항해로 복귀 {plainBack} / " +
                $"이송비 {ContractLedger.FormatAmount(plainShipping)}",
                entered && plainBack && plainShipping > 0f,
                "이송비가 0이면 투기 비용도 0이라 아무것도 증명하지 못한다");

            Verdict.Say(Tag,
                $"그대로 지난 폭풍은 투기를 안 문다 — 정산 {plainCount}회 / 장부 {ContractLedger.FormatAmount(-plainJettison)}",
                plainCount == 0 && Mathf.Abs(plainJettison) < 0.01f,
                "아무것도 안 한 플레이어가 화물을 잃으면 안 된다");

            Verdict.Say(Tag,
                $"탈출한 폭풍은 정확히 한 번, 모델과 같은 산수로 문다 — 정산 {escapedCount}회 / 장부 " +
                $"{ContractLedger.FormatAmount(-escapedJettison)} / 이송비 {ContractLedger.FormatAmount(escapedShipping)} x " +
                $"{ledger.jettisonFraction * 100f:F2}% = {ContractLedger.FormatAmount(-expectedCost)} / " +
                $"모델이 떼는 값 {ContractLedger.FormatAmount(-StormBalanceCheck.EscapeJettison(true, escapedShipping, ledger.jettisonFraction))}",
                escapedCount == 1
                && Mathf.Abs(escapedJettison - expectedCost) < 0.01f
                && Mathf.Abs(escapedJettison - StormBalanceCheck.EscapeJettison(true, escapedShipping, ledger.jettisonFraction)) < 0.01f,
                "세 번 고쳐 그렸어도 한 번이다. 장부 값은 이송비 x 투기 비율 한 번이고, 모델(StormBalanceCheck.EscapeJettison)이 같은 값을 뗀다");

            Verdict.Say(Tag,
                $"탈출하지 않은 폭풍을 모델도 안 물린다 — 모델이 떼는 값 {ContractLedger.FormatAmount(-StormBalanceCheck.EscapeJettison(false, plainShipping, ledger.jettisonFraction))}",
                Mathf.Abs(StormBalanceCheck.EscapeJettison(false, plainShipping, ledger.jettisonFraction)) < 0.01f
                && Mathf.Abs(plainJettison) < 0.01f,
                "모델과 장부가 같은 때에만 투기를 문다");

            Verdict.Say(Tag,
                $"이미 끝난 폭풍을 다시 끝내도 정산이 늘지 않는다 — 정산 {escapedCount}회 → {afterSecondEnd}회",
                afterSecondEnd == escapedCount,
                "CombatSession.EndCombat은 Phase가 Combat일 때만 들어온다. 그래서 폭풍 하나에 한 번이다");

            Verdict.Say(Tag,
                $"끝나기 전에 접힌 폭풍은 정산하지 않는다 — 정산 {abortedCount}회 / 장부 {ContractLedger.FormatAmount(-abortedJettison)}",
                abortedCount == 0 && Mathf.Abs(abortedJettison) < 0.01f,
                "끝나지 않은 싸움이라 확정된 손실이 없다. 계약이 바뀔 때 접는 길(CombatSession.AbortToSailing)이다");

            bool linesOk = plainLine && escapedLine
                           && Mathf.Abs(plainLineValue.Amount + plainJettison) < 0.01f
                           && Mathf.Abs(escapedLineValue.Amount + escapedJettison) < 0.01f
                           && Mathf.Abs(plainLineSum - plainNet) < 0.01f
                           && Mathf.Abs(escapedLineSum - escapedNet) < 0.01f;
            if (!linesOk)
            {
                lineProblem = $" [그대로: 줄 {plainLine} · 줄 합 {plainLineSum:F2} vs 순수익 {plainNet:F2} / " +
                              $"탈출: 줄 {escapedLine} · 줄 합 {escapedLineSum:F2} vs 순수익 {escapedNet:F2}]";
            }

            Verdict.Say(Tag,
                $"장부에 '{JettisonLabel}' 줄이 있고 줄들의 합이 순수익이다 — 그대로 {ContractLedger.FormatAmount(plainLineValue.Amount)} " +
                $"(순수익 {ContractLedger.FormatAmount(plainNet)}) / 탈출 {ContractLedger.FormatAmount(escapedLineValue.Amount)} " +
                $"(순수익 {ContractLedger.FormatAmount(escapedNet)}, 수리비 {ContractLedger.FormatAmount(-escapedRepair)}) / " +
                $"결과 패널의 수리비 다음 줄에 '{JettisonLabel}' {lossAmount} 표시 {panelShowsJettison}{lineProblem}",
                linesOk && panelShowsJettison,
                "결과 패널의 유실 줄이 수리비 바로 아래에 장부와 같은 금액으로 나온다");

            // 문턱 아래로 줄인 탈출은 투기 없이 지나간다 — 그 영역이 투기 비용에 견줘 작아야 공짜가 아니다.
            float freeBandRepair = StormDamage.Epsilon * ledger.repairPerHullDamage;
            float freeBandShare = freeBandRepair / Mathf.Max(0.01f, expectedCost);

            Verdict.Say(Tag,
                $"작은 탈출이 공짜가 되는 크기가 아니다 — 문턱 {StormDamage.Epsilon} 손상 = 구역 {StormDamage.Epsilon / rate * 1000f:F0} m = " +
                $"수리비 {ContractLedger.FormatAmount(-freeBandRepair)} = 투기 비용 {ContractLedger.FormatAmount(-expectedCost)}의 {freeBandShare * 100f:F2}%",
                freeBandShare < 0.01f,
                "문턱 아래로 줄인 탈출은 투기를 안 문다. 그 값이 투기 비용의 1%를 넘으면 문턱 바로 아래를 노려 항로를 그릴 이유가 생긴다 " +
                "(문턱 또는 투기 비율을 움직였다면 이 줄이 알려 준다)");

            Verdict.Say(Tag,
                $"수리비 줄은 그대로다 — 그대로 지난 폭풍의 수리비 {ContractLedger.FormatAmount(-plainRepair)} " +
                $"(손상 {total:F2} x ${ledger.repairPerHullDamage:F0})",
                Mathf.Abs(plainRepair - total * ledger.repairPerHullDamage) < 1f,
                "투기 줄을 더하면서 수리비 줄이 바뀌면 안 된다");
        }

        /// <summary>장부 줄에서 화물 유실 항목을 찾는다.</summary>
        private static bool TryFindLine(ContractLedger ledger, out ContractLedger.Line found)
        {
            foreach (ContractLedger.Line line in ledger.BuildLines())
            {
                if (line.Label == JettisonLabel)
                {
                    found = line;
                    return true;
                }
            }

            found = default;
            return false;
        }

        /// <summary>순수익을 이루는 줄들(구분선·결론·잔액을 뺀)의 합.</summary>
        private static float SumOfItems(ContractLedger ledger)
        {
            float sum = 0f;
            foreach (ContractLedger.Line line in ledger.BuildLines())
            {
                if (line.IsDivider || line.IsTotal || line.IsBalance)
                {
                    continue;
                }

                sum += line.Amount;
            }

            return sum;
        }

        /// <summary>
        /// Debug 로그에서 앞머리가 같은 줄을 센다. 상태 기계가 어떤 일을 몇 번 했는지를 그 일이 남긴 로그 줄 수로 본다 —
        /// StormRun.Finish가 몇 번 불렸는지는 밖에서 볼 수 있는 값이 따로 없다.
        /// </summary>
        private sealed class LogCounter : System.IDisposable
        {
            private readonly string prefix;

            public int Count { get; private set; }

            public LogCounter(string prefix)
            {
                this.prefix = prefix;
                Application.logMessageReceived += OnLog;
            }

            private void OnLog(string condition, string stackTrace, LogType type)
            {
                if (condition != null && condition.StartsWith(prefix, System.StringComparison.Ordinal))
                {
                    Count++;
                }
            }

            public void Dispose()
            {
                Application.logMessageReceived -= OnLog;
            }
        }
    }
}
