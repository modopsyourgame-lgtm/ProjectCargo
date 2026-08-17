using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 점진 들이받기와 접촉 예측을 재생 없이 확인한다.
    /// 손상량·접촉 시간·선체 소모는 눈으로 잴 수 없어 전부 여기서 잰다.
    /// </summary>
    public static class RammingCheck
    {
        private const float FixedStep = 1f / 60f;
        private const float GuardSeconds = 400f;

        [MenuItem("Tools/Voyage/Run Ramming Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(CombatSceneBuilder.ScenePath, OpenSceneMode.Single);

            var helm = Object.FindFirstObjectByType<CombatShipController>();
            var squad = Object.FindFirstObjectByType<PirateSquad>();
            var team = Object.FindFirstObjectByType<SecurityTeam>();
            var boarding = Object.FindFirstObjectByType<BoardingSystem>();
            var prediction = Object.FindFirstObjectByType<RamPrediction>();
            if (helm == null || squad == null || team == null || boarding == null || prediction == null)
            {
                Debug.LogError("[들이받기검증] 필요한 컴포넌트를 찾지 못했다.");
                return;
            }

            CheckDamageRates(helm, squad, team, boarding);
            CheckPrediction(helm, squad, team, boarding, prediction);
            CheckHullCost(helm, squad, team, boarding, aggressive: false);
            CheckHullCost(helm, squad, team, boarding, aggressive: true);
            CheckDisplays(helm, squad, team, boarding, prediction);
            CheckHullBreach(helm, squad, team, boarding);
        }

        /// <summary>선체가 0이 됐을 때 전투가 그 자리에서 끝나는지.</summary>
        private static void CheckHullBreach(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            var resolution = Object.FindFirstObjectByType<CombatResolution>();
            if (resolution == null)
            {
                Debug.LogError("[들이받기검증] CombatResolution을 찾지 못했다.");
                return;
            }

            Prepare(helm, squad, team, boarding, seed: 0);
            resolution.ResetResolution();

            // 30초쯤 정상 전투를 돌린 뒤 선체만 0으로 만든다.
            for (int i = 0; i < 1800; i++)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                boarding.Advance(FixedStep);
                team.Advance(FixedStep);
                resolution.Advance(FixedStep);
            }

            bool finishedBefore = resolution.IsFinished;
            int engagedBefore = squad.EngagedCount;

            helm.TakeHullDamage(helm.maxHullIntegrity);
            resolution.Advance(FixedStep);

            Debug.Log($"[들이받기검증] 선체 0 — 직전 진행 중 {!finishedBefore} (남은 보트 {engagedBefore}척) / " +
                      $"한 스텝 뒤 종료 {resolution.IsFinished} / 판정 \"{resolution.Outcome}\" / " +
                      $"사유 \"{resolution.EndReason}\" / 선체파손 {resolution.HullBreached} / " +
                      $"{(!finishedBefore && resolution.IsFinished && resolution.HullBreached && resolution.Outcome == "전량 상실" ? "통과" : "실패")}");

            // 여유(endDelay) 없이 끝나야 한다. 남은 보트가 아직 있는데도 끝났는지로 본다.
            Debug.Log($"[들이받기검증] 즉시 종료 — 여유 {resolution.endDelay:F0}초를 기다리지 않음 / " +
                      $"{(engagedBefore > 0 ? "통과" : "판정 불가 (그 시점에 남은 보트가 없었다)")}");
        }

        /// <summary>
        /// 감소량 숫자가 한 번의 타격 동안 하나로 누적됐다가, 손상이 멎으면 사라지는지.
        /// 프레임마다 새 숫자를 띄우면 -0.05가 깜빡일 뿐이라 이 동작이 표시의 핵심이다.
        /// </summary>
        private static void CheckDeltaLifecycle(CombatShipController helm, HullIndicator hull)
        {
            helm.ResetToCruise();
            hull.ResetIndicator();

            // 3초간 초당 3.0씩 끊김 없이 깎는다 — 접촉이 이어지는 상황이다.
            for (int i = 0; i < 180; i++)
            {
                helm.TakeHullDamage(3f * FixedStep);
                hull.Advance(FixedStep);
            }

            string during = hull.deltaText.text;
            bool visibleDuring = hull.deltaText.gameObject.activeSelf;

            // 손상이 멎으면 페이드가 시작되고, 페이드 시간이 지나면 사라진다.
            for (int i = 0; i < Mathf.RoundToInt((hull.burstGapSeconds + hull.deltaFadeSeconds + 0.2f) * 60f); i++)
            {
                hull.Advance(FixedStep);
            }

            bool goneAfter = !hull.deltaText.gameObject.activeSelf;

            // 다시 깎이면 이전 값을 이어받지 않고 새로 시작해야 한다.
            helm.TakeHullDamage(6f);
            hull.Advance(FixedStep);
            string restarted = hull.deltaText.text;

            Debug.Log($"[들이받기검증] 감소량 누적 — 3초 접촉 중 \"{during}\" (기대 -9, 하나로 합쳐짐) / " +
                      $"멎은 뒤 사라짐 {goneAfter} / 새 타격은 \"{restarted}\"로 다시 시작 / " +
                      $"{(visibleDuring && during == "-9" && goneAfter && restarted == "-6" ? "통과" : "실패")}");
        }

        /// <summary>경고 임계값에서 글자 색이 실제로 바뀌는지.</summary>
        private static void CheckHullWarning(CombatShipController helm, HullIndicator hull)
        {
            helm.ResetToCruise();
            hull.ResetIndicator();

            // 번쩍임이 겹치지 않게 손상 직후의 유지 시간을 흘려보낸 뒤 색을 읽는다.
            helm.TakeHullDamage(helm.maxHullIntegrity - hull.warnThreshold - 1f);
            SettleFlash(hull);
            Color above = hull.valueText.color;

            helm.TakeHullDamage(2f);
            SettleFlash(hull);
            Color below = hull.valueText.color;

            bool normal = Mathf.Approximately(above.r, hull.normalColor.r)
                          && Mathf.Approximately(above.g, hull.normalColor.g)
                          && Mathf.Approximately(above.b, hull.normalColor.b);
            bool warned = Mathf.Approximately(below.r, hull.damageColor.r)
                          && Mathf.Approximately(below.g, hull.damageColor.g)
                          && Mathf.Approximately(below.b, hull.damageColor.b);

            Debug.Log($"[들이받기검증] 경고 전환 — {hull.warnThreshold + 1f:F0}일 때 " +
                      $"#{ColorUtility.ToHtmlStringRGB(above)} / " +
                      $"{hull.warnThreshold - 1f:F0}일 때 #{ColorUtility.ToHtmlStringRGB(below)} " +
                      $"(알파 {below.a:F2}, {hull.warnMinAlpha:F2}~1.00 사이 점멸) / " +
                      $"{(normal && warned ? "통과" : "실패")}");
        }

        private static void SettleFlash(HullIndicator hull)
        {
            for (int i = 0; i < Mathf.RoundToInt((hull.flashSeconds + 0.1f) * 60f); i++)
            {
                hull.Advance(FixedStep);
            }
        }

        /// <summary>HUD 글자와 링 색이 실제 상태를 따라가는지. 화면 배치가 아니라 배선을 본다.</summary>
        private static void CheckDisplays(
            CombatShipController helm, PirateSquad squad, SecurityTeam team,
            BoardingSystem boarding, RamPrediction prediction)
        {
            var hull = Object.FindFirstObjectByType<HullIndicator>();
            var rings = Object.FindFirstObjectByType<TargetRingIndicator>();
            if (hull == null || rings == null)
            {
                Debug.LogError("[들이받기검증] 표시 컴포넌트를 찾지 못했다.");
                return;
            }

            Prepare(helm, squad, team, boarding, seed: 0);
            hull.ResetIndicator();
            string before = hull.valueText.text;

            helm.TakeHullDamage(12f);
            hull.Advance(FixedStep);
            string after = hull.valueText.text;
            string delta = hull.deltaText.gameObject.activeSelf ? hull.deltaText.text : "(안 뜸)";
            float punch = hull.punchRoot.localScale.x;

            Debug.Log($"[들이받기검증] 선체 표시 — \"{before}\" → 12 손상 후 \"{after}\" / " +
                      $"감소량 \"{delta}\" / 번쩍임 배율 {punch:F2} / 색 #{ColorUtility.ToHtmlStringRGB(hull.valueText.color)} / " +
                      $"{(after.Contains("88") && delta == "-12" && punch > 1.1f ? "통과" : "실패")}");

            CheckDeltaLifecycle(helm, hull);
            CheckHullWarning(helm, hull);

            // 링 색: 밀착시킨 뒤 좌·우 타각에서 각각 어떤 색이 나오는지 본다.
            Prepare(helm, squad, team, boarding, seed: 0);
            float settle = 0f;
            while (settle < 90f)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                settle += FixedStep;
            }

            string neutral = DescribeRingColors(helm, squad, rings);
            helm.SetRudderInput(1f);
            for (int i = 0; i < 240; i++) { helm.Advance(FixedStep); squad.Advance(FixedStep); }
            string starboard = DescribeRingColors(helm, squad, rings);

            Debug.Log($"[들이받기검증] 링 색 — 타 중앙 {neutral} / 우현 최대 {starboard} / " +
                      $"{(rings.prediction == prediction ? "예측 연결됨" : "예측 미연결")}");
        }

        /// <summary>밀착 보트마다 링이 어떤 색으로 나오는지 이름으로 옮긴다.</summary>
        private static string DescribeRingColors(
            CombatShipController helm, PirateSquad squad, TargetRingIndicator rings)
        {
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < squad.ActiveCount; i++)
            {
                PirateBoat boat = squad.boats[i];
                if (!boat.IsAlongside || boat.IsDestroyed)
                {
                    continue;
                }

                Vector3 local = helm.transform.InverseTransformPoint(boat.transform.position);
                RamPrediction.Outlook outlook = rings.prediction == null
                    ? RamPrediction.Outlook.Neutral
                    : rings.prediction.Evaluate(boat);

                string name = outlook switch
                {
                    RamPrediction.Outlook.Closing => $"붉은({ColorUtility.ToHtmlStringRGB(rings.closingColor)})",
                    RamPrediction.Outlook.Separating => $"흐린주황(α{rings.separatingColor.a:F2})",
                    _ => "주황",
                };

                text.Append($"{(local.x < 0f ? "좌" : "우")}{local.z:F0}m {name}  ");
            }

            return text.ToString();
        }

        /// <summary>접촉 지속 시간에 따른 양쪽 손상량과, 한 척을 없애는 데 걸리는 접촉 시간.</summary>
        private static void CheckDamageRates(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            Prepare(helm, squad, team, boarding, seed: 1);

            // 보트 하나만 남기고 선체 안에 밀어 넣어 접촉만 재현한다.
            for (int i = 1; i < squad.ActiveCount; i++)
            {
                squad.boats[i].gameObject.SetActive(false);
            }

            PirateBoat boat = squad.boats[0];
            boat.ResetState();
            boat.gameObject.SetActive(true);

            float hullBefore = helm.HullIntegrity;
            float elapsed = 0f;
            string samples = "";
            float nextSample = 1f;

            while (!boat.IsDestroyed && elapsed < 30f)
            {
                // 매 스텝 선체 안에 붙여 놓아 접촉이 끊기지 않게 한다.
                boat.transform.position = helm.transform.TransformPoint(new Vector3(10f, 0.75f, 0f));

                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                elapsed += FixedStep;

                if (elapsed >= nextSample)
                {
                    samples += $"{nextSample:F0}초 보트 {boat.Damage} · 선체 -{hullBefore - helm.HullIntegrity:F1} / ";
                    nextSample += 1f;
                }
            }

            float hullCost = hullBefore - helm.HullIntegrity;
            float expectedSeconds = boat.disableDamage / squad.contactDamageToBoat;

            // 닿는 순간의 충격 한 번 + 닿아 있는 동안의 지속 손상.
            float expectedHull = squad.contactImpactToShip + expectedSeconds * squad.contactDamageToShip;

            Debug.Log($"[들이받기검증] 접촉 손상 — {samples}");
            Debug.Log($"[들이받기검증] 한 척 무력화 — 접촉 {elapsed:F2}초 " +
                      $"(내구 {boat.disableDamage} ÷ 초당 {squad.contactDamageToBoat:F0} = {expectedSeconds:F2}초 기대) / " +
                      $"{(Mathf.Abs(elapsed - expectedSeconds) < 0.2f ? "통과" : "실패")}");
            Debug.Log($"[들이받기검증] 그때 선체 소모 {hullCost:F2} " +
                      $"(충격 {squad.contactImpactToShip:F0} + 초당 {squad.contactDamageToShip:F1} × " +
                      $"{expectedSeconds:F2}초 = {expectedHull:F2} 기대) / " +
                      $"{(Mathf.Abs(hullCost - expectedHull) < 0.3f ? "통과" : "실패")}");
        }

        /// <summary>
        /// 접촉 예측 표시가 실제 결과와 맞는지.
        /// 한쪽 타각만 보면 전부 Closing이 나와 구별력을 못 재므로 좌·우를 각각 돌린다.
        /// </summary>
        private static void CheckPrediction(
            CombatShipController helm, PirateSquad squad, SecurityTeam team,
            BoardingSystem boarding, RamPrediction prediction)
        {
            int correct = 0;
            int total = 0;
            int closing = 0;
            int separating = 0;

            for (int seed = 0; seed < 4; seed++)
            {
                foreach (float rudder in new[] { 1f, -1f })
                {
                    RunPredictionTrial(helm, squad, team, boarding, prediction, seed, rudder,
                        ref correct, ref total, ref closing, ref separating);
                }
            }

            Debug.Log($"[들이받기검증] 예측 적중 {correct}/{total} " +
                      $"(닿는다 {closing}건 · 벌어진다 {separating}건) / " +
                      $"{(correct == total ? "통과" : "실패")}");
        }

        private static void RunPredictionTrial(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding,
            RamPrediction prediction, int seed, float rudder,
            ref int correct, ref int total, ref int closing, ref int separating)
        {
            Prepare(helm, squad, team, boarding, seed);

            // 세 파가 다 나와 붙을 때까지 기다린다. 사격은 돌리지 않아 표본이 남는다.
            float settle = 0f;
            while (settle < 90f)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                settle += FixedStep;
            }

            // 타를 걸고, 타가 다 돌아간 뒤(3초 + 여유) 예측을 읽는다.
            helm.SetRudderInput(rudder);
            for (int i = 0; i < 240; i++)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
            }

            var predicted = new System.Collections.Generic.Dictionary<PirateBoat, RamPrediction.Outlook>();
            var side = new System.Collections.Generic.Dictionary<PirateBoat, string>();
            for (int i = 0; i < squad.ActiveCount; i++)
            {
                PirateBoat boat = squad.boats[i];
                if (!boat.IsAlongside || boat.IsDestroyed)
                {
                    continue;
                }

                predicted[boat] = prediction.Evaluate(boat);

                Vector3 local = helm.transform.InverseTransformPoint(boat.transform.position);
                side[boat] = $"{(local.x < 0f ? "좌" : "우")}{local.z:F0}m";
            }

            // 예측 지평선만큼 실제로 굴린다. 이미 받힌 이력이 아니라 이 구간의 접촉만 센다.
            var touched = new System.Collections.Generic.HashSet<PirateBoat>();
            int steps = Mathf.RoundToInt(prediction.horizon * 60f);
            for (int i = 0; i < steps; i++)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);

                foreach (PirateBoat boat in predicted.Keys)
                {
                    if (boat.IsTouchingHull) { touched.Add(boat); }
                }
            }

            var report = new System.Text.StringBuilder();
            int trialCorrect = 0;
            foreach (var pair in predicted)
            {
                bool actuallyTouched = touched.Contains(pair.Key);
                bool expectedTouch = pair.Value == RamPrediction.Outlook.Closing;
                if (actuallyTouched == expectedTouch) { trialCorrect++; }

                if (expectedTouch) { closing++; } else { separating++; }

                report.Append($"{side[pair.Key]} {(expectedTouch ? "닿음예측" : "벌어짐예측")}" +
                              $"→{(actuallyTouched ? "접촉" : "안닿음")}  ");
            }

            correct += trialCorrect;
            total += predicted.Count;

            Debug.Log($"[들이받기검증] 시드 {seed} {(rudder > 0f ? "우현" : "좌현")} 최대 타각 — " +
                      $"{trialCorrect}/{predicted.Count}  {report}");
        }

        /// <summary>전투 한 판에서 화물선이 얼마나 깎이는지. 무개입과 적극 사용을 비교한다.</summary>
        private static void CheckHullCost(
            CombatShipController helm, PirateSquad squad, SecurityTeam team,
            BoardingSystem boarding, bool aggressive)
        {
            const int trials = 4;
            float hullSum = 0f;
            float rammedSum = 0f;
            float hullMin = float.PositiveInfinity;
            float hullMax = 0f;
            float durationSum = 0f;

            for (int trial = 0; trial < trials; trial++)
            {
                Prepare(helm, squad, team, boarding, trial);

                float elapsed = 0f;
                while (elapsed < GuardSeconds)
                {
                    // 적극 사용: 붙은 보트가 있으면 그쪽으로 계속 튼다.
                    if (aggressive)
                    {
                        float steer = 0f;
                        for (int i = 0; i < squad.ActiveCount; i++)
                        {
                            PirateBoat boat = squad.boats[i];
                            if (!boat.IsAlongside) { continue; }
                            steer = Mathf.Sign(helm.transform.InverseTransformPoint(boat.transform.position).x);
                            break;
                        }
                        helm.SetRudderInput(steer);
                    }

                    helm.Advance(FixedStep);
                    squad.Advance(FixedStep);
                    boarding.Advance(FixedStep);
                    team.Advance(FixedStep);
                    elapsed += FixedStep;

                    if (squad.WavesSpawned >= squad.WaveCount && squad.EngagedCount == 0)
                    {
                        break;
                    }
                }

                float lost = helm.maxHullIntegrity - helm.HullIntegrity;
                hullSum += lost;
                hullMin = Mathf.Min(hullMin, lost);
                hullMax = Mathf.Max(hullMax, lost);
                rammedSum += squad.RammedCount;
                durationSum += elapsed;
            }

            Debug.Log($"[들이받기검증] {(aggressive ? "적극 사용" : "무개입")} {trials}판 평균 — " +
                      $"선체 소모 {hullSum / trials:F1} / 100 (편차 {hullMin:F1}~{hullMax:F1}) / " +
                      $"들이받아 무력화 {rammedSum / trials:F1}척 / 전투 {durationSum / trials:F0}초");
        }

        private static void Prepare(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding, int seed)
        {
            helm.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            helm.ResetToCruise();
            squad.sectorSeed = seed;
            squad.Spawn();
            team.randomSeed = seed + 100;
            team.ResetTeam();
            boarding.ResetSystem();
        }
    }
}
