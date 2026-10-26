using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 폭풍 손상의 식이 게임과 균형 모델에서 같은 값을 내는지 — 실제 StormRun을 끝까지 돌려 대조한다.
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

                float rate = trigger.damagePerInsideKm;
                float insideKm = 2f * stormZone.circles[0].radius;

                CheckByRunning(run, helm, rate, insideKm);
                CheckTriggerHandsOver(trigger, stormZone, route, ship, registry, run);
            }
            finally
            {
                Object.DestroyImmediate(runObject);
                Object.DestroyImmediate(helmObject);
            }
        }

        /// <summary>폭풍 한 번을 실제로 돌린다. 걸음마다 helm 속도를 세우고 StormRun.Advance를 부른다.</summary>
        private static void CheckByRunning(StormRun run, CombatShipController helm, float rate, float insideKm)
        {
            float speed = Mathf.Min(4f, helm.maxSpeed);
            float dt = Crossing / (speed * Steps);

            int scenarios = 0;
            int finished = 0;
            int discriminating = 0;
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

                    // 모델이 쓰는 식 그대로 부른다 — 식을 베껴 적으면 이 대조가 아무것도 증명하지 않는다.
                    float model = StormBalanceCheck.EscapeDamage(moment, entryDamage, escapeKm, rate);

                    float takenError = Mathf.Abs(taken - moment * entryDamage);
                    float totalError = Mathf.Abs(run.Damage - model);
                    float projectedError = Mathf.Abs(projected - model);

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
            run.totalDamage = 0.123f;
            run.Begin();

            // 처음 계획(0.123)과 달라야 Replan이 받아들인다.
            trigger.UpdateRunningStorm();

            float remainingKm = trigger.RemainingInsideKm();
            float expected = StormDamage.ForInsideKm(remainingKm, trigger.damagePerInsideKm);

            Verdict.Say(Tag,
                $"StormTrigger가 Replan에 넘긴 남은 몫이 식의 값이다 — {bestFrom.portName}–{bestTo.portName} " +
                $"구역 {remainingKm:F0} km / StormRun 남은 손상 {run.RemainingDamage:F4} / 식 {expected:F4}",
                remainingKm > 1f && Mathf.Abs(run.RemainingDamage - expected) <= Tolerance,
                "구역을 지나지 않으면(0 km) 0 = 0이라 아무것도 증명하지 못한다. 어긋나면 트리거가 식 밖에서 값을 만지고 있다");

            run.Stop();
            trigger.storm = savedStorm;
            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();
            route.ClearStartOverride();
            ship.ResetToStart();
        }
    }
}
