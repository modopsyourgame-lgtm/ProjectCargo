using System.Collections.Generic;
using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 조타가 갈고리 대응 수단으로 성립하는지 재생 없이 확인한다.
    ///
    /// 끊기까지 몇 초가 걸리는지, 게이지보다 빠른지, 그리고 조작 방식에 따라 전투가
    /// 어떻게 끝나는지는 눈으로 잴 수 없다. 특히 "무개입에서도 약탈이 1~2회 남는가"는
    /// 조타를 손볼 때마다 같이 움직이는 값이라 매번 다시 재야 한다.
    /// </summary>
    public static class HookSteeringCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "조타검증";
        private const float FixedStep = 1f / 60f;

        [MenuItem("Tools/Voyage/Run Hook Steering Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Single);

            var helm = Object.FindFirstObjectByType<CombatShipController>();
            var squad = Object.FindFirstObjectByType<PirateSquad>();
            var team = Object.FindFirstObjectByType<SecurityTeam>();
            var boarding = Object.FindFirstObjectByType<BoardingSystem>();
            var resolution = Object.FindFirstObjectByType<CombatResolution>();
            if (helm == null || squad == null || team == null || boarding == null || resolution == null)
            {
                Debug.LogError("[조타검증] 필요한 컴포넌트를 찾지 못했다.");
                return;
            }

            MeasureHookRelease(helm, squad, team, boarding);
            CheckTearOff(helm, squad, team, boarding);
            CheckGiveUp(helm, squad, team, boarding, resolution);
            CheckDistanceBar(helm, squad, team, boarding);
            CheckHullStaysDormant(helm, squad, team, boarding, resolution);

            RunBattles(helm, squad, team, boarding, resolution, Policy.None);
            RunBattles(helm, squad, team, boarding, resolution, Policy.BreakHooks);
            RunBattles(helm, squad, team, boarding, resolution, Policy.BreakAndShoot);
        }

        /// <summary>갈고리가 걸린 보트에서 반대로 틀 때 선체 거리가 어떻게 벌어지는지.</summary>
        private static void MeasureHookRelease(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            BoardingHook hook = RunUntilHooked(helm, squad, team, boarding, seed: 0);
            if (hook == null)
            {
                Debug.LogError("[조타검증] 갈고리가 걸리지 않아 측정할 수 없다.");
                return;
            }

            PirateBoat boat = hook.boat;
            Vector3 hooked = helm.transform.InverseTransformPoint(boat.transform.position);

            // 갈고리가 걸린 쪽 반대로 튼다. 좌현 갈고리면 우현 최대 타각이다.
            float away = hooked.x < 0f ? 1f : -1f;
            helm.SetRudderInput(away);

            var samples = new System.Text.StringBuilder();
            float elapsed = 0f;
            float nextSample = 3f;

            while (elapsed < 20f)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                boarding.Advance(FixedStep);
                elapsed += FixedStep;

                if (elapsed >= nextSample)
                {
                    samples.Append($"{nextSample:F0}초 {squad.DistanceToHull(boat.transform.position):F0}m  ");
                    nextSample += 3f;
                }
            }

            Debug.Log($"[조타검증] 반대로 틀 때 선체까지의 거리 " +
                      $"({(away > 0f ? "우현" : "좌현")} 최대 타각) — {samples}(한계 {boarding.hookMaxDistance:F0} m)");
        }

        /// <summary>반대로 틀어 갈고리를 실제로 끊을 수 있는지, 그리고 게이지보다 빠른지.</summary>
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
                BoardingHook hook = RunUntilHooked(helm, squad, team, boarding, seed);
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
            Debug.Log($"[조타검증] 반대로 틀어 끊기 — {detail}");
            Verdict.Say(Tag,
                $"{tornOff}/{trials}회 성공 / 평균 {(tornOff == 0 ? 0f : tearTimeSum / tornOff):F1}초 " +
                $"(최대 {tearTimeMax:F1}초) / 방어 없을 때 게이지 100까지 {gaugeSeconds:F0}초",
                tornOff == trials && tearTimeMax < gaugeSeconds);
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

            Verdict.Say(Tag,
                $"단념 — 끊긴 시각 {times}/ 사유 \"{boat.LeaveReason}\" / " +
                $"{boarding.hookGiveUpAttempts}회에 물러남 ",
                attemptTimes.Count == boarding.hookGiveUpAttempts && boat.LeaveReason == "단념");

            // 집계가 약탈로 새지 않는지. 이게 틀리면 결과 화면이 통째로 거짓말이 된다.
            Verdict.Say(Tag,
                $"단념 집계 — 단념 {resolution.GaveUpCount}척 / 약탈 {resolution.RaidedCount}척 / " +
                $"저지 {resolution.SuppressedCount}척 / 도주 {resolution.FledCount}척",
                resolution.GaveUpCount == 1 && resolution.RaidedCount == 0);

            for (int i = 1; i < squad.ActiveCount; i++)
            {
                squad.boats[i].gameObject.SetActive(true);
            }
        }

        /// <summary>
        /// 거리 바가 한계 거리 대비로 차는지, 그리고 갈고리가 없는 밀착 보트에도 뜨는지.
        /// 가득 차는 순간이 곧 끊기는 순간이어야 조타를 계속 걸 이유가 된다.
        /// </summary>
        private static void CheckDistanceBar(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            // 표적 링은 전투 HUD 안에 있어 항해 중에는 꺼져 있다.
            // 여기서는 Refresh를 직접 불러 재므로 켜짐 여부와 무관하다.
            var rings = Object.FindFirstObjectByType<TargetRingIndicator>(FindObjectsInactive.Include);
            if (rings == null || rings.distanceBars.Count == 0)
            {
                Debug.LogError("[조타검증] 거리 바를 찾지 못했다.");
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

            // 카메라를 지금 위치에 맞춰야 링이 화면 안으로 들어온다.
            var rig = Object.FindFirstObjectByType<CombatCameraRig>();
            rig?.Apply();

            TargetRingIndicator.DistanceBar bar = rings.distanceBars[0];
            var samples = new System.Text.StringBuilder();
            bool allMatch = true;

            foreach (float target in new[] { 0f, 6.25f, 12.5f, 18.75f, 25f })
            {
                Vector3 local = helm.transform.InverseTransformPoint(boat.transform.position);
                boat.transform.position = helm.transform.TransformPoint(
                    new Vector3(squad.hullHalfWidth + target, local.y, local.z));

                rings.Refresh();

                if (!bar.root.gameObject.activeSelf)
                {
                    Debug.LogError("[조타검증] 거리 바가 꺼져 있어 읽을 수 없다 (밀착 아님 또는 화면 밖).");
                    return;
                }

                float width = bar.fill.sizeDelta.x;
                float expected = bar.width * Mathf.Clamp01(target / boarding.hookMaxDistance);
                if (Mathf.Abs(width - expected) > 0.5f) { allMatch = false; }

                samples.Append($"{target:F0}m→{width:F0}px(기대 {expected:F0})  ");
            }

            Verdict.Say(Tag,
                $"거리 바 — {samples}(폭 {bar.width:F0} px, " +
                $"가득 참 = 한계 {boarding.hookMaxDistance:F0} m)",
                allMatch);
            Verdict.Say(Tag,
                $"갈고리 없는 밀착 보트에도 표시 — 걸린 갈고리 {boarding.ActiveHookCount}개인데 " +
                $"거리 바 활성 {bar.root.gameObject.activeSelf}",
                boarding.ActiveHookCount == 0 && bar.root.gameObject.activeSelf);

            for (int i = 1; i < squad.ActiveCount; i++)
            {
                squad.boats[i].gameObject.SetActive(true);
            }
        }

        /// <summary>
        /// 선체 내구도가 잠들어 있는지 — 표시는 꺼져 있고, 전투 중 깎이지 않으며,
        /// 그럼에도 0 처리 로직은 살아 있는지.
        ///
        /// 폭풍 이벤트가 손상원으로 붙을 때 그대로 되살아나야 하므로, 쓰지 않는 동안에도
        /// 망가지지 않았다는 것만은 확인해 둔다.
        /// </summary>
        private static void CheckHullStaysDormant(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding,
            CombatResolution resolution)
        {
            var hull = Object.FindFirstObjectByType<HullIndicator>();
            if (hull == null)
            {
                Debug.LogError("[조타검증] HullIndicator를 찾지 못했다.");
                return;
            }

            hull.ResetIndicator();
            bool hidden = hull.root == null || !hull.root.gameObject.activeSelf;

            // 4단계에서 켰다. 선체가 계약 단위 자원이 되어 폭풍과 전투 손상이 함께 쌓이고,
            // 정박 때 수리비로 청구된다 — 더는 100에 고정된 숫자가 아니다.
            Verdict.Say(Tag,
                $"내구도 표시 — 켜짐 {hull.showIndicator} / 화면에 있음 {!hidden}",
                hull.showIndicator && !hidden,
                hull.showIndicator && !hidden ? "표시" : null);

            // 전투 한 판을 돌려도 값이 그대로여야 한다. 깎는 쪽을 전부 지웠기 때문이다.
            Prepare(helm, squad, team, boarding, seed: 0);
            resolution.ResetResolution();

            float elapsed = 0f;
            while (!resolution.IsFinished && elapsed < 400f)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                boarding.Advance(FixedStep);
                team.Advance(FixedStep);
                resolution.Advance(FixedStep);
                elapsed += FixedStep;
            }

            Verdict.Say(Tag,
                $"전투 한 판 뒤 선체 {helm.HullIntegrity:F0}/{helm.maxHullIntegrity:F0}",
                Mathf.Approximately(helm.HullIntegrity, helm.maxHullIntegrity),
                Mathf.Approximately(helm.HullIntegrity, helm.maxHullIntegrity) ? "깎이지 않음" : null);

            // 0 처리는 살아 있어야 한다. 폭풍이 붙으면 이 경로가 다시 쓰인다.
            Prepare(helm, squad, team, boarding, seed: 0);
            resolution.ResetResolution();

            for (int i = 0; i < 1800; i++)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                boarding.Advance(FixedStep);
                team.Advance(FixedStep);
                resolution.Advance(FixedStep);
            }

            bool runningBefore = !resolution.IsFinished;
            helm.TakeHullDamage(helm.maxHullIntegrity * 2f);
            resolution.Advance(FixedStep);

            Verdict.Say(Tag,
                $"선체 0 처리 — 0에서 멈춤 {helm.HullIntegrity:F0} / " +
                $"직전 진행 중 {runningBefore} / 한 스텝 뒤 종료 {resolution.IsFinished} / " +
                $"판정 \"{resolution.Outcome}\" 사유 \"{resolution.EndReason}\"",
                runningBefore && resolution.IsFinished && resolution.HullBreached);
        }

        /// <summary>전투 한 판을 어떻게 몰고 갈지. 조타가 실제로 무엇을 바꾸는지 보려고 나눈다.</summary>
        private enum Policy
        {
            /// <summary>타를 중앙에 두고 아무것도 하지 않는다.</summary>
            None,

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

                    helm.SetRudderInput(shoot ? 0f : ChooseRudder(boarding, policy));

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

                    Debug.Log($"[조타검증] 「{PolicyName(policy)}」 시드 {trial} 미종료 — " +
                              $"남은 {squad.EngagedCount}척: {stuck}/ 갈고리 끊음 {boarding.TornOffCount}회");
                }
            }

            var spread = new System.Text.StringBuilder();
            foreach (var pair in outcomes) { spread.Append($"{pair.Key} {pair.Value}판  "); }

            Debug.Log($"[조타검증] 「{PolicyName(policy)}」 {trials}판 — " +
                      $"약탈당함 {raidSum / trials:F1}회 (편차 {raidMin}~{raidMax}) / " +
                      $"격파 {destroyedSum / trials:F1}척 / 저지 {suppressedSum / trials:F1}척 / " +
                      $"단념 {gaveUpSum / trials:F1}척 / 갈고리 끊음 {tornOffSum / trials:F1}회");
            Debug.Log($"[조타검증] 「{PolicyName(policy)}」 소요 {durationSum / trials:F0}초 " +
                      $"(편차 {durationMin:F0}~{durationMax:F0})" +
                      $"{(manualTimeSum > 0f ? $" / 수동 조준 {manualTimeSum / trials:F0}초" : "")} / {spread}");
        }

        /// <summary>정책이 지금 어느 쪽으로 틀지 정한다. 사람이 누를 A/D를 대신한다.</summary>
        private static float ChooseRudder(BoardingSystem boarding, Policy policy)
        {
            if (policy == Policy.None)
            {
                return 0f;
            }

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

        /// <summary>첫 갈고리가 걸릴 때까지 사격 없이 굴린다. 못 걸면 null.</summary>
        private static BoardingHook RunUntilHooked(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding, int seed)
        {
            Prepare(helm, squad, team, boarding, seed);

            float clock = 0f;
            while (clock < 120f)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                boarding.Advance(FixedStep);
                clock += FixedStep;

                foreach (BoardingHook candidate in boarding.hooks)
                {
                    if (candidate != null && candidate.IsActive) { return candidate; }
                }
            }

            return null;
        }

        private static void Prepare(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding, int seed)
        {
            helm.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            helm.RestoreHull();
            helm.ResetToCruise();
            squad.sectorSeed = seed;
            squad.Spawn();
            team.randomSeed = seed + 100;
            team.ResetTeam();
            boarding.ResetSystem();
        }
    }
}
