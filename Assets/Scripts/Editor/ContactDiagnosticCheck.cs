using System.Collections.Generic;
using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// "닿는 동안 계속 깎인다"가 실제로 성립하는지, 그리고 조타로 갈고리를 뜯을 수 있는지 잰다.
    ///
    /// 둘 다 체감으로는 판단이 안 되는 항목이다 — 접촉이 0.2초씩 끊기며 스치는 것인지
    /// 몇 초씩 눌리는 것인지, 게이지가 100에 닿기 전에 선체가 충분히 멀어지는지는
    /// 프레임 단위로 재야 답이 나온다.
    /// </summary>
    public static class ContactDiagnosticCheck
    {
        private const float FixedStep = 1f / 60f;

        [MenuItem("Tools/Voyage/Run Contact Diagnostic")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(CombatSceneBuilder.ScenePath, OpenSceneMode.Single);

            var helm = Object.FindFirstObjectByType<CombatShipController>();
            var squad = Object.FindFirstObjectByType<PirateSquad>();
            var team = Object.FindFirstObjectByType<SecurityTeam>();
            var boarding = Object.FindFirstObjectByType<BoardingSystem>();
            if (helm == null || squad == null || team == null || boarding == null)
            {
                Debug.LogError("[접촉진단] 필요한 컴포넌트를 찾지 못했다.");
                return;
            }

            MeasureContactDuration(helm, squad, team, boarding);
            MeasureHookRelease(helm, squad, team, boarding);
            CheckTearOff(helm, squad, team, boarding);

            var resolution = Object.FindFirstObjectByType<CombatResolution>();
            if (resolution == null)
            {
                Debug.LogError("[접촉진단] CombatResolution을 찾지 못했다.");
                return;
            }

            MeasureContactGeometry(helm, squad, team, boarding);
            CheckGiveUp(helm, squad, team, boarding, resolution);
            CheckDistanceBar(helm, squad, team, boarding);

            RunBattles(helm, squad, team, boarding, resolution, Policy.None);
            RunBattles(helm, squad, team, boarding, resolution, Policy.Ram);
            RunBattles(helm, squad, team, boarding, resolution, Policy.BreakHooks);
            RunBattles(helm, squad, team, boarding, resolution, Policy.BreakAndShoot);
        }

        /// <summary>
        /// 붙는 자리마다 들이받기가 되는지, 된다면 몇 초가 걸리고 선체 어디에 닿는지.
        ///
        /// "어디서 어떻게 부딪혀야 하는지 모르겠다"는 말이 나왔다. 조건이 좁은 것인지
        /// 표시가 없는 것인지를 가르려면, 자리별로 따로 재는 수밖에 없다.
        /// </summary>
        private static void MeasureContactGeometry(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            float[] alongPositions = squad.slotAlong;
            int reachable = 0;
            int total = 0;
            int mismatches = 0;

            foreach (float along in alongPositions)
            {
                foreach (float side in new[] { -1f, 1f })
                {
                    total++;

                    // 같은 자리에 대해 보트 쪽으로 트는 것과 반대로 트는 것을 모두 본다.
                    // 배는 가운데쯤을 축으로 도니, 선미 쪽 보트는 반대 타각에 밀릴 수 있다.
                    Trial toward = RunContactTrial(helm, squad, team, boarding, along, side, side);
                    Trial away = RunContactTrial(helm, squad, team, boarding, along, side, -side);

                    bool actuallyReachable = toward.ContactAt >= 0f || away.ContactAt >= 0f;
                    if (actuallyReachable) { reachable++; }

                    // 회색 표시는 예측이 정한다. 실제 결과와 어긋나면 표시가 거짓말을 하게 된다.
                    bool predictedReachable = PredictReachable(helm, squad, team, boarding, along, side);
                    if (predictedReachable != actuallyReachable) { mismatches++; }

                    string where = along > 0f ? "선수" : along < 0f ? "선미" : "중앙";
                    string sideName = side < 0f ? "좌현" : "우현";

                    Debug.Log($"[접촉진단] {sideName} {where} z={along:F0} — " +
                              $"보트 쪽으로 틀면 {Describe(toward)} / 반대로 틀면 {Describe(away)} / " +
                              $"표시 {(predictedReachable ? "정상색" : "회색")}" +
                              $"{(predictedReachable == actuallyReachable ? "" : "  ← 어긋남")}");
                }
            }

            Debug.Log($"[접촉진단] 들이받기 가능한 자리 {reachable}/{total} / " +
                      $"{(reachable == total ? "모든 자리에서 가능" : "불가능한 자리가 있다")}");
            Debug.Log($"[접촉진단] 회색 표시 판정 — 실제와 어긋난 자리 {mismatches}/{total}건 / " +
                      $"{(mismatches == 0 ? "통과" : "실패")}");
        }

        /// <summary>
        /// 그 자리에 붙은 보트를 예측이 "밀 수 있다"고 보는지.
        /// 실제 측정과 같은 초기 상태에서 물어야 비교가 성립한다.
        /// </summary>
        private static bool PredictReachable(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding,
            float along, float side)
        {
            var prediction = Object.FindFirstObjectByType<RamPrediction>();
            if (prediction == null)
            {
                return false;
            }

            Prepare(helm, squad, team, boarding, seed: 0);

            for (int i = 1; i < squad.ActiveCount; i++)
            {
                squad.boats[i].gameObject.SetActive(false);
            }

            PirateBoat boat = squad.boats[0];
            boat.ResetState();
            boat.gameObject.SetActive(true);
            boat.slotLocal = new Vector3(side * squad.slotLateralOffset, squad.slotHeight, along);
            boat.transform.position = boat.SlotWorld;
            squad.Advance(FixedStep);

            bool result = prediction.CanReachWithAnyRudder(boat);

            for (int i = 1; i < squad.ActiveCount; i++)
            {
                squad.boats[i].gameObject.SetActive(true);
            }

            return result;
        }

        /// <summary>한 자리·한 타각에 대한 측정 결과.</summary>
        private struct Trial
        {
            public float ContactAt;
            public Vector3 ContactLocal;
            public float Closest;
        }

        private static string Describe(Trial trial)
        {
            return trial.ContactAt < 0f
                ? $"안 닿음 (최근접 {trial.Closest:F1} m)"
                : $"{trial.ContactAt:F1}초에 접촉 (z {trial.ContactLocal.z:F0})";
        }

        /// <summary>보트를 지정한 자리에 붙여 놓고 지정한 타각을 걸어 접촉을 기다린다.</summary>
        private static Trial RunContactTrial(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding,
            float along, float side, float rudder)
        {
            Prepare(helm, squad, team, boarding, seed: 0);

            // 한 척만 쓴다. 다른 보트가 끼면 밀어내기 때문에 자리별 비교가 안 된다.
            for (int i = 1; i < squad.ActiveCount; i++)
            {
                squad.boats[i].gameObject.SetActive(false);
            }

            PirateBoat boat = squad.boats[0];
            boat.ResetState();
            boat.gameObject.SetActive(true);
            boat.slotLocal = new Vector3(side * squad.slotLateralOffset, squad.slotHeight, along);
            boat.transform.position = boat.SlotWorld;

            // 한 스텝 굴려 밀착으로 잡히게 한다.
            squad.Advance(FixedStep);
            helm.SetRudderInput(rudder);

            var trial = new Trial { ContactAt = -1f, Closest = float.PositiveInfinity };
            float elapsed = 0f;

            while (elapsed < 60f && trial.ContactAt < 0f)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                elapsed += FixedStep;

                trial.Closest = Mathf.Min(trial.Closest, squad.DistanceToHull(boat.transform.position));

                if (boat.IsTouchingHull)
                {
                    trial.ContactAt = elapsed;
                    trial.ContactLocal = helm.transform.InverseTransformPoint(boat.transform.position);
                }
            }

            for (int i = 1; i < squad.ActiveCount; i++)
            {
                squad.boats[i].gameObject.SetActive(true);
            }

            return trial;
        }

        /// <summary>세 번 끊기면 단념하고 물러나는지, 그리고 그게 약탈로 새지 않는지.</summary>
        private static void CheckGiveUp(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding,
            CombatResolution resolution)
        {
            Prepare(helm, squad, team, boarding, seed: 1);
            resolution.ResetResolution();

            // 한 척만 남기고, 그 보트가 몇 번째에 물러나는지 센다.
            for (int i = 1; i < squad.ActiveCount; i++)
            {
                squad.boats[i].gameObject.SetActive(false);
            }

            PirateBoat boat = squad.boats[0];
            var attemptTimes = new List<float>();
            int tornBefore = 0;

            float elapsed = 0f;
            while (elapsed < 300f && !boat.IsLeaving && !boat.HasLeft && !boat.IsDestroyed)
            {
                // 갈고리가 걸리면 반대로 틀고, 없으면 직진해 다시 붙게 둔다.
                float rudder = 0f;
                foreach (BoardingHook hook in boarding.hooks)
                {
                    if (hook == null || !hook.IsActive) { continue; }
                    rudder = hook.transform.localPosition.x < 0f ? 1f : -1f;
                    break;
                }

                helm.SetRudderInput(rudder);
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                boarding.Advance(FixedStep);
                resolution.Advance(FixedStep);
                elapsed += FixedStep;

                if (boarding.TornOffCount > tornBefore)
                {
                    tornBefore = boarding.TornOffCount;
                    attemptTimes.Add(elapsed);
                }
            }

            var times = new System.Text.StringBuilder();
            foreach (float t in attemptTimes) { times.Append($"{t:F0}초  "); }

            Debug.Log($"[접촉진단] 단념 — 끊긴 시각 {times}/ 사유 \"{boat.LeaveReason}\" / " +
                      $"{boarding.hookGiveUpAttempts}회에 물러남 " +
                      $"{(attemptTimes.Count == boarding.hookGiveUpAttempts && boat.LeaveReason == "단념" ? "통과" : "실패")}");

            // 집계가 약탈로 새지 않는지. 이게 틀리면 결과 화면이 통째로 거짓말이 된다.
            Debug.Log($"[접촉진단] 단념 집계 — 단념 {resolution.GaveUpCount}척 / 약탈 {resolution.RaidedCount}척 / " +
                      $"저지 {resolution.SuppressedCount}척 / 도주 {resolution.FledCount}척 / " +
                      $"{(resolution.GaveUpCount == 1 && resolution.RaidedCount == 0 ? "통과" : "실패")}");

            for (int i = 1; i < squad.ActiveCount; i++)
            {
                squad.boats[i].gameObject.SetActive(true);
            }
        }

        /// <summary>
        /// 거리 바의 마커가 실제 거리를 가리키는지, 그리고 갈고리가 없는 밀착 보트에도 뜨는지.
        /// 왼쪽 끝이 접촉, 오른쪽 끝이 끊김이어야 마커가 가는 방향이 답이 된다.
        /// </summary>
        private static void CheckDistanceBar(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            var rings = Object.FindFirstObjectByType<TargetRingIndicator>();
            if (rings == null || rings.distanceBars.Count == 0)
            {
                Debug.LogError("[접촉진단] 거리 바를 찾지 못했다.");
                return;
            }

            Prepare(helm, squad, team, boarding, seed: 0);

            // 한 척만 남겨 링 순서와 보트를 1:1로 맞춘다.
            for (int i = 1; i < squad.ActiveCount; i++)
            {
                squad.boats[i].gameObject.SetActive(false);
            }

            PirateBoat boat = squad.boats[0];
            boat.ResetState();
            boat.gameObject.SetActive(true);
            boat.slotLocal = new Vector3(squad.slotLateralOffset, squad.slotHeight, squad.slotAlong[0]);
            boat.transform.position = boat.SlotWorld;
            squad.Advance(FixedStep);

            var rig = Object.FindFirstObjectByType<CombatCameraRig>();
            rig?.Apply();

            TargetRingIndicator.DistanceBar bar = rings.distanceBars[0];
            float half = bar.width * 0.5f;
            var samples = new System.Text.StringBuilder();
            bool allMatch = true;

            // 보트를 선체에서 단계적으로 밀어내며 마커 위치를 읽는다.
            foreach (float target in new[] { 0f, 6.25f, 12.5f, 18.75f, 25f })
            {
                Vector3 local = helm.transform.InverseTransformPoint(boat.transform.position);
                boat.transform.position = helm.transform.TransformPoint(
                    new Vector3(squad.hullHalfWidth + target, local.y, local.z));

                rings.Refresh();

                if (!bar.root.gameObject.activeSelf)
                {
                    Debug.LogError("[접촉진단] 거리 바가 꺼져 있어 읽을 수 없다 (밀착 아님 또는 화면 밖).");
                    return;
                }

                float x = bar.marker.anchoredPosition.x;
                float expected = (Mathf.Clamp01(target / boarding.hookMaxDistance) - 0.5f) * bar.width;
                if (Mathf.Abs(x - expected) > 0.5f) { allMatch = false; }

                samples.Append($"{target:F0}m→{x:F0}px(기대 {expected:F0})  ");
            }

            // 갈고리가 없는 상태에서 잰 값이다. 이게 뜨는 것 자체가 2번 요구사항이다.
            Debug.Log($"[접촉진단] 거리 바 — {samples}(폭 {bar.width:F0} px, 왼끝 {-half:F0}=접촉 · " +
                      $"오른끝 {half:F0}=끊김 {boarding.hookMaxDistance:F0} m) / {(allMatch ? "통과" : "실패")}");
            Debug.Log($"[접촉진단] 갈고리 없는 밀착 보트에도 표시 — 걸린 갈고리 {boarding.ActiveHookCount}개인데 " +
                      $"거리 바 활성 {bar.root.gameObject.activeSelf} / " +
                      $"{(boarding.ActiveHookCount == 0 && bar.root.gameObject.activeSelf ? "통과" : "실패")}");

            for (int i = 1; i < squad.ActiveCount; i++)
            {
                squad.boats[i].gameObject.SetActive(true);
            }
        }

        /// <summary>전투 한 판을 어떻게 몰고 갈지. 조타가 실제로 무엇을 바꾸는지 보려고 나눈다.</summary>
        private enum Policy
        {
            /// <summary>타를 중앙에 두고 아무것도 하지 않는다.</summary>
            None,

            /// <summary>붙은 보트 쪽으로 틀어 계속 들이받는다.</summary>
            Ram,

            /// <summary>갈고리가 걸린 쪽 반대로 틀어 줄을 끊는다.</summary>
            BreakHooks,

            /// <summary>
            /// 갈고리가 있으면 끊고, 없으면 Tab을 눌러 붙은 보트를 쏜다.
            /// 조종과 수동 조준은 동시에 못 쓰므로 이 둘을 오가는 게 실제 조작이다.
            /// </summary>
            BreakAndShoot,
        }

        private static string PolicyName(Policy policy) => policy switch
        {
            Policy.Ram => "들이받기",
            Policy.BreakHooks => "갈고리 끊기만",
            Policy.BreakAndShoot => "끊기 + 수동 사격",
            _ => "무개입",
        };

        /// <summary>정책별로 전투를 여러 판 돌려 결말과 소요 시간을 낸다.</summary>
        private static void RunBattles(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding,
            CombatResolution resolution, Policy policy)
        {
            const int trials = 6;

            float raidSum = 0f;
            float destroyedSum = 0f;
            float suppressedSum = 0f;
            float gaveUpSum = 0f;
            float tornOffSum = 0f;
            float hullSum = 0f;
            float durationSum = 0f;
            float durationMin = float.PositiveInfinity;
            float durationMax = 0f;
            float manualTimeSum = 0f;
            int raidMin = int.MaxValue;
            int raidMax = 0;
            var outcomes = new Dictionary<string, int>();

            var aiming = Object.FindFirstObjectByType<ManualAiming>();
            var rig = Object.FindFirstObjectByType<CombatCameraRig>();
            Camera camera = rig != null ? rig.GetComponent<Camera>() : null;

            for (int trial = 0; trial < trials; trial++)
            {
                Prepare(helm, squad, team, boarding, trial);
                resolution.ResetResolution();
                aiming?.ResetAiming();
                aiming?.SetManual(false);

                float elapsed = 0f;
                float manualSeconds = 0f;

                while (!resolution.IsFinished && elapsed < 400f)
                {
                    // 갈고리가 남아 있으면 조타, 아니면 수동 사격. 둘은 동시에 못 쓴다.
                    bool shoot = policy == Policy.BreakAndShoot
                                 && boarding.ActiveHookCount == 0
                                 && HasAlongsideTarget(squad);

                    if (aiming != null && aiming.IsManual != shoot)
                    {
                        aiming.SetManual(shoot);
                    }

                    helm.SetRudderInput(shoot ? 0f : ChooseRudder(helm, squad, boarding, policy));

                    helm.Advance(FixedStep);
                    squad.Advance(FixedStep);
                    boarding.Advance(FixedStep);
                    team.Advance(FixedStep);

                    if (shoot && aiming != null)
                    {
                        rig?.Apply();
                        aiming.AimViewport = NearestAlongsideViewport(camera, squad, aiming.AimViewport);
                        aiming.Advance(FixedStep, firePressed: true);
                        manualSeconds += FixedStep;
                    }

                    resolution.Advance(FixedStep);
                    elapsed += FixedStep;
                }

                aiming?.SetManual(false);
                manualTimeSum += manualSeconds;

                raidSum += resolution.RaidedCount;
                raidMin = Mathf.Min(raidMin, resolution.RaidedCount);
                raidMax = Mathf.Max(raidMax, resolution.RaidedCount);
                destroyedSum += resolution.DestroyedCount;
                suppressedSum += resolution.SuppressedCount;
                gaveUpSum += resolution.GaveUpCount;
                tornOffSum += boarding.TornOffCount;
                hullSum += helm.maxHullIntegrity - helm.HullIntegrity;
                durationSum += elapsed;
                durationMin = Mathf.Min(durationMin, elapsed);
                durationMax = Mathf.Max(durationMax, elapsed);

                string outcome = resolution.Outcome ?? "(없음)";
                outcomes[outcome] = outcomes.TryGetValue(outcome, out int count) ? count + 1 : 1;

                // 끝나지 않은 판은 원인을 남긴다. 평균에 묻히면 못 찾는다.
                if (!resolution.IsFinished)
                {
                    var stuck = new System.Text.StringBuilder();
                    for (int i = 0; i < squad.ActiveCount; i++)
                    {
                        PirateBoat boat = squad.boats[i];
                        if (boat.IsDestroyed || boat.IsLeaving || boat.HasLeft) { continue; }

                        stuck.Append($"{boat.name} 손상 {boat.Damage}/{boat.disableDamage}" +
                                     $"·선체까지 {squad.DistanceToHull(boat.transform.position):F0}m" +
                                     $"·밀착 {boat.IsAlongside}  ");
                    }

                    Debug.Log($"[접촉진단] 「{PolicyName(policy)}」 시드 {trial} 미종료 — " +
                              $"남은 {squad.EngagedCount}척: {stuck}/ 갈고리 끊음 {boarding.TornOffCount}회");
                }
            }

            var spread = new System.Text.StringBuilder();
            foreach (var pair in outcomes) { spread.Append($"{pair.Key} {pair.Value}판  "); }

            Debug.Log($"[접촉진단] 「{PolicyName(policy)}」 {trials}판 — " +
                      $"약탈당함 {raidSum / trials:F1}회 (편차 {raidMin}~{raidMax}) / " +
                      $"격파 {destroyedSum / trials:F1}척 / 저지 {suppressedSum / trials:F1}척 / " +
                      $"단념 {gaveUpSum / trials:F1}척 / 갈고리 끊음 {tornOffSum / trials:F1}회");
            Debug.Log($"[접촉진단] 「{PolicyName(policy)}」 소요 {durationSum / trials:F0}초 " +
                      $"(편차 {durationMin:F0}~{durationMax:F0}) / 선체 소모 {hullSum / trials:F1}" +
                      $"{(manualTimeSum > 0f ? $" / 수동 조준 {manualTimeSum / trials:F0}초" : "")} / {spread}");
        }

        private static bool HasAlongsideTarget(PirateSquad squad)
        {
            for (int i = 0; i < squad.ActiveCount; i++)
            {
                PirateBoat boat = squad.boats[i];
                if (boat.IsAlongside && !boat.IsDestroyed && !boat.IsLeaving) { return true; }
            }

            return false;
        }

        /// <summary>붙은 보트 중 가장 가까운 것의 화면 위치. 마우스 조준을 대신한다.</summary>
        private static Vector2 NearestAlongsideViewport(Camera camera, PirateSquad squad, Vector2 fallback)
        {
            if (camera == null)
            {
                return fallback;
            }

            float best = float.PositiveInfinity;
            Vector2 result = fallback;

            for (int i = 0; i < squad.ActiveCount; i++)
            {
                PirateBoat boat = squad.boats[i];
                if (!boat.IsAlongside || boat.IsDestroyed || boat.IsLeaving) { continue; }

                Vector3 viewport = camera.WorldToViewportPoint(boat.transform.position);
                if (viewport.z <= 0f || viewport.z >= best) { continue; }

                best = viewport.z;
                result = new Vector2(viewport.x, viewport.y);
            }

            return result;
        }

        /// <summary>정책이 지금 어느 쪽으로 틀지 정한다. 사람이 누를 A/D를 대신한다.</summary>
        private static float ChooseRudder(
            CombatShipController helm, PirateSquad squad, BoardingSystem boarding, Policy policy)
        {
            if (policy == Policy.Ram)
            {
                for (int i = 0; i < squad.ActiveCount; i++)
                {
                    PirateBoat boat = squad.boats[i];
                    if (boat.IsAlongside && !boat.IsDestroyed)
                    {
                        return Mathf.Sign(helm.transform.InverseTransformPoint(boat.transform.position).x);
                    }
                }

                return 0f;
            }

            if (policy == Policy.BreakHooks)
            {
                // 가장 많이 찬 갈고리를 고른다. 시간이 없는 쪽부터 끊는 게 사람의 판단에 가깝다.
                BoardingHook urgent = null;
                foreach (BoardingHook hook in boarding.hooks)
                {
                    if (hook == null || !hook.IsActive) { continue; }
                    if (urgent == null || hook.Progress > urgent.Progress) { urgent = hook; }
                }

                if (urgent == null)
                {
                    return 0f;
                }

                // 갈고리가 걸린 쪽 반대로 튼다. 그래야 그 현측이 보트에서 멀어진다.
                return urgent.transform.localPosition.x < 0f ? 1f : -1f;
            }

            return 0f;
        }

        /// <summary>
        /// 반대로 틀어 갈고리를 실제로 끊을 수 있는지, 그리고 게이지보다 빠른지.
        /// 이게 성립해야 "왼쪽 갈고리를 왼쪽으로 들이받는" 것 말고 다른 수가 생긴다.
        /// </summary>
        private static void CheckTearOff(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            int trials = 0;
            int tornOff = 0;
            float tearTimeSum = 0f;
            float tearTimeMax = 0f;
            var detail = new System.Text.StringBuilder();

            for (int seed = 0; seed < 4; seed++)
            {
                Prepare(helm, squad, team, boarding, seed);

                BoardingHook hook = null;
                float clock = 0f;
                while (hook == null && clock < 120f)
                {
                    helm.Advance(FixedStep);
                    squad.Advance(FixedStep);
                    boarding.Advance(FixedStep);
                    clock += FixedStep;

                    foreach (BoardingHook candidate in boarding.hooks)
                    {
                        if (candidate != null && candidate.IsActive) { hook = candidate; break; }
                    }
                }

                if (hook == null)
                {
                    continue;
                }

                trials++;
                PirateBoat boat = hook.boat;
                Vector3 local = helm.transform.InverseTransformPoint(boat.transform.position);
                helm.SetRudderInput(local.x < 0f ? 1f : -1f);

                int tornBefore = boarding.TornOffCount;
                float elapsed = 0f;
                float tearAt = -1f;

                while (elapsed < 40f && tearAt < 0f)
                {
                    helm.Advance(FixedStep);
                    squad.Advance(FixedStep);
                    boarding.Advance(FixedStep);
                    elapsed += FixedStep;

                    if (boarding.TornOffCount > tornBefore) { tearAt = elapsed; }
                }

                if (tearAt >= 0f)
                {
                    tornOff++;
                    tearTimeSum += tearAt;
                    tearTimeMax = Mathf.Max(tearTimeMax, tearAt);
                }

                detail.Append($"시드 {seed} {BoardingSystem.SideLabel(local)} " +
                              $"{(tearAt < 0f ? "못 끊음" : $"{tearAt:F1}초")}  ");
            }

            float gaugeSeconds = 100f / boarding.fillPerSecond;
            Debug.Log($"[접촉진단] 반대로 틀어 끊기 — {detail}");
            Debug.Log($"[접촉진단] {tornOff}/{trials}회 성공 / 평균 {(tornOff == 0 ? 0f : tearTimeSum / tornOff):F1}초 " +
                      $"(최대 {tearTimeMax:F1}초) / 방어 없을 때 게이지 100까지 {gaugeSeconds:F0}초 / " +
                      $"{(tornOff == trials ? "끊기는 됨" : "실패")}");

            MeasureThresholdTable(helm, squad, team, boarding, gaugeSeconds);
        }

        /// <summary>
        /// 한계 거리를 얼마로 잡으면 몇 초 만에 끊기는지 표로 낸다.
        /// 숫자를 고르는 건 사람 몫이라, 고를 근거만 만든다.
        /// </summary>
        private static void MeasureThresholdTable(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding,
            float gaugeSeconds)
        {
            float[] thresholds = { 20f, 25f, 30f, 35f, 40f };
            var sums = new float[thresholds.Length];
            var counts = new int[thresholds.Length];

            for (int seed = 0; seed < 4; seed++)
            {
                Prepare(helm, squad, team, boarding, seed);

                BoardingHook hook = null;
                float clock = 0f;
                while (hook == null && clock < 120f)
                {
                    helm.Advance(FixedStep);
                    squad.Advance(FixedStep);
                    boarding.Advance(FixedStep);
                    clock += FixedStep;

                    foreach (BoardingHook candidate in boarding.hooks)
                    {
                        if (candidate != null && candidate.IsActive) { hook = candidate; break; }
                    }
                }

                if (hook == null)
                {
                    continue;
                }

                PirateBoat boat = hook.boat;
                Vector3 local = helm.transform.InverseTransformPoint(boat.transform.position);
                helm.SetRudderInput(local.x < 0f ? 1f : -1f);

                var crossed = new bool[thresholds.Length];
                float elapsed = 0f;

                // 갈고리 판정과 무관하게 거리만 따라간다. 한계값을 바꿔 가며 재는 것과 같다.
                while (elapsed < 40f)
                {
                    helm.Advance(FixedStep);
                    squad.Advance(FixedStep);
                    elapsed += FixedStep;

                    float distance = squad.DistanceToHull(boat.transform.position);
                    for (int i = 0; i < thresholds.Length; i++)
                    {
                        if (!crossed[i] && distance > thresholds[i])
                        {
                            crossed[i] = true;
                            sums[i] += elapsed;
                            counts[i]++;
                        }
                    }
                }
            }

            var table = new System.Text.StringBuilder();
            for (int i = 0; i < thresholds.Length; i++)
            {
                float average = counts[i] == 0 ? -1f : sums[i] / counts[i];
                bool always = counts[i] == 4;

                // 평균보다 "몇 번이나 넘겼는가"가 먼저다. 한 번도 못 넘기는 값은 규칙이 없는 것과 같다.
                table.Append($"{thresholds[i]:F0}m → {counts[i]}/4회 넘김" +
                             $"{(average < 0f ? "" : $", 평균 {average:F1}초")}" +
                             $"{(always && average < gaugeSeconds ? " ✓" : "")}   ");
            }

            Debug.Log($"[접촉진단] 한계 거리별 끊기까지 걸리는 시간 (4회 평균, 최대 타각 유지) — {table}");
            Debug.Log($"[접촉진단] 기준: 게이지 100까지 {gaugeSeconds:F0}초 (방어 0명). " +
                      $"이보다 짧아야 조타만으로 막을 수 있다");
        }

        /// <summary>밀착 보트를 최대 타각으로 눌렀을 때 접촉이 몇 초나 이어지는지.</summary>
        private static void MeasureContactDuration(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            var durations = new List<float>();
            var breakCauses = new Dictionary<string, int>
            {
                ["보트가 선체 밖으로 밀려남"] = 0,
                ["선체가 지나감 (선수·선미 밖으로)"] = 0,
                ["보트 무력화"] = 0,
                ["측정 종료"] = 0,
            };

            float damageSum = 0f;
            int contactCount = 0;

            for (int seed = 0; seed < 4; seed++)
            {
                foreach (float rudder in new[] { 1f, -1f })
                {
                    Prepare(helm, squad, team, boarding, seed);

                    // 세 파가 다 붙을 때까지 사격 없이 기다린다.
                    for (int i = 0; i < 90 * 60; i++)
                    {
                        helm.Advance(FixedStep);
                        squad.Advance(FixedStep);
                    }

                    helm.SetRudderInput(rudder);

                    var openedAt = new Dictionary<PirateBoat, float>();
                    var damageAtOpen = new Dictionary<PirateBoat, int>();
                    float clock = 0f;

                    while (clock < 60f)
                    {
                        helm.Advance(FixedStep);
                        squad.Advance(FixedStep);
                        clock += FixedStep;

                        for (int i = 0; i < squad.ActiveCount; i++)
                        {
                            PirateBoat boat = squad.boats[i];
                            bool touching = boat.IsTouchingHull && !boat.IsDestroyed;

                            if (touching)
                            {
                                if (!openedAt.ContainsKey(boat))
                                {
                                    openedAt[boat] = clock;
                                    damageAtOpen[boat] = boat.Damage;
                                }
                                continue;
                            }

                            if (!openedAt.TryGetValue(boat, out float start))
                            {
                                continue;
                            }

                            durations.Add(clock - start);
                            damageSum += boat.Damage - damageAtOpen[boat];
                            contactCount++;
                            breakCauses[ClassifyBreak(helm, squad, boat)]++;
                            openedAt.Remove(boat);
                        }
                    }

                    // 측정이 끝난 시점에 아직 닿아 있는 구간도 길이를 센다.
                    foreach (var pair in openedAt)
                    {
                        durations.Add(clock - pair.Value);
                        damageSum += pair.Key.Damage - damageAtOpen[pair.Key];
                        contactCount++;
                        breakCauses["측정 종료"]++;
                    }
                }
            }

            durations.Sort();
            float total = 0f;
            foreach (float d in durations) { total += d; }

            float median = durations.Count == 0 ? 0f : durations[durations.Count / 2];
            int shortOnes = 0;
            foreach (float d in durations) { if (d < 0.5f) { shortOnes++; } }

            Debug.Log($"[접촉진단] 8가지 상황 60초 — 접촉 구간 {durations.Count}회 / " +
                      $"평균 지속 {(durations.Count == 0 ? 0f : total / durations.Count):F2}초 / " +
                      $"중앙값 {median:F2}초 / 최단 {(durations.Count == 0 ? 0f : durations[0]):F2}초 / " +
                      $"최장 {(durations.Count == 0 ? 0f : durations[durations.Count - 1]):F2}초");
            Debug.Log($"[접촉진단] 0.5초 미만으로 스친 구간 {shortOnes}/{durations.Count}회 " +
                      $"({(durations.Count == 0 ? 0f : shortOnes * 100f / durations.Count):F0}%) / " +
                      $"구간당 평균 보트 손상 {(contactCount == 0 ? 0f : damageSum / contactCount):F1} " +
                      $"(무력화에 {squad.boats[0].disableDamage} 필요)");

            foreach (var pair in breakCauses)
            {
                Debug.Log($"[접촉진단] 접촉이 끊긴 원인 — {pair.Key} {pair.Value}회");
            }
        }

        /// <summary>접촉이 끊긴 순간의 위치로 원인을 가른다.</summary>
        private static string ClassifyBreak(CombatShipController helm, PirateSquad squad, PirateBoat boat)
        {
            if (boat.IsDestroyed)
            {
                return "보트 무력화";
            }

            Vector3 local = helm.transform.InverseTransformPoint(boat.transform.position);
            bool insideLength = Mathf.Abs(local.z) <= squad.hullHalfLength + squad.boatContactRadius;

            // 길이 방향으로는 아직 선체 안인데 옆으로 나갔다면 밀려난 것이고,
            // 길이 방향으로 벗어났다면 선체가 앞뒤로 지나가 버린 것이다.
            return insideLength ? "보트가 선체 밖으로 밀려남" : "선체가 지나감 (선수·선미 밖으로)";
        }

        /// <summary>
        /// 갈고리가 걸린 보트에서 반대로 틀었을 때, 선체 표면 거리와 슬롯 거리가 어떻게 갈리는지.
        /// 게이지가 100에 닿기 전에 뜯을 수 있어야 조타가 대응 수단이 된다.
        /// </summary>
        private static void MeasureHookRelease(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            Prepare(helm, squad, team, boarding, seed: 0);

            // 갈고리가 걸릴 때까지 사격 없이 굴린다.
            BoardingHook hook = null;
            float clock = 0f;
            while (hook == null && clock < 120f)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                boarding.Advance(FixedStep);
                clock += FixedStep;

                foreach (BoardingHook candidate in boarding.hooks)
                {
                    if (candidate != null && candidate.IsActive) { hook = candidate; break; }
                }
            }

            if (hook == null)
            {
                Debug.LogError("[접촉진단] 갈고리가 걸리지 않아 측정할 수 없다.");
                return;
            }

            PirateBoat boat = hook.boat;
            Vector3 hooked = helm.transform.InverseTransformPoint(boat.transform.position);

            // 갈고리가 걸린 쪽 반대로 튼다. 좌현 갈고리면 우현 최대 타각이다.
            float away = hooked.x < 0f ? 1f : -1f;
            helm.SetRudderInput(away);

            var samples = new System.Text.StringBuilder();
            float elapsed = 0f;
            float nextSample = 5f;
            float releasedAt = -1f;
            float detachedAt = -1f;
            float gaugeAtRelease = 0f;

            while (elapsed < 40f)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                boarding.Advance(FixedStep);
                elapsed += FixedStep;

                float hullDistance = squad.DistanceToHull(boat.transform.position);
                if (releasedAt < 0f && hullDistance > 40f)
                {
                    releasedAt = elapsed;
                    gaugeAtRelease = hook.Progress;
                }

                if (detachedAt < 0f && !boat.IsAlongside)
                {
                    detachedAt = elapsed;
                }

                if (elapsed >= nextSample)
                {
                    samples.Append($"{nextSample:F0}초 선체 {hullDistance:F0}m·슬롯 {boat.DistanceToSlot:F0}m" +
                                   $"·게이지 {hook.Progress:F0}  ");
                    nextSample += 5f;
                }
            }

            Debug.Log($"[접촉진단] 갈고리 보트에서 반대로 틈 ({(away > 0f ? "우현" : "좌현")} 최대 타각) — {samples}");
            Debug.Log($"[접촉진단] 선체 표면 40 m 초과 시각 {(releasedAt < 0f ? "40초 안에 없음" : $"{releasedAt:F1}초")} " +
                      $"(그때 게이지 {gaugeAtRelease:F0}) / " +
                      $"슬롯 {boat.detachDistance:F0} m 초과로 밀착이 풀린 시각 " +
                      $"{(detachedAt < 0f ? "40초 안에 없음" : $"{detachedAt:F1}초")}");
            Debug.Log($"[접촉진단] 게이지가 100에 닿는 데 {100f / boarding.fillPerSecond:F0}초 " +
                      $"(방어 0명) — 뜯어낼 시간이 {(releasedAt >= 0f && releasedAt < 100f / boarding.fillPerSecond ? "있다" : "없다")}");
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
