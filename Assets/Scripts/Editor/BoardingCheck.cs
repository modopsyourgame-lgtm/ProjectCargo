using System.Collections.Generic;
using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 승선 게이지 거동을 재생 없이 확인한다.
    /// 억제 곡선·보안관 이동·자동 배치·약탈 횟수는 눈으로 재기 어려운 값이라 전부 여기서 잰다.
    /// </summary>
    public static class BoardingCheck
    {
        private const float FixedStep = 1f / 60f;
        private const float GuardSeconds = 400f;

        [MenuItem("Tools/Voyage/Run Boarding Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Single);

            var helm = Object.FindFirstObjectByType<CombatShipController>();
            var squad = Object.FindFirstObjectByType<PirateSquad>();
            var team = Object.FindFirstObjectByType<SecurityTeam>();
            var boarding = Object.FindFirstObjectByType<BoardingSystem>();
            if (helm == null || squad == null || team == null || boarding == null)
            {
                Debug.LogError("[승선검증] 필요한 컴포넌트를 찾지 못했다.");
                return;
            }

            var resolution = Object.FindFirstObjectByType<CombatResolution>();
            if (resolution == null)
            {
                Debug.LogError("[승선검증] CombatResolution을 찾지 못했다.");
                return;
            }

            CheckSuppressionCurve(boarding);
            CheckGuardMovement(helm, squad, team, boarding);
            CheckRoutBoundary(helm, squad, team, boarding, resolution);
            CheckManualOnFreshBoat(helm, squad, team, boarding);
            CheckUnattendedEngagement(helm, squad, team, boarding, resolution);
        }

        /// <summary>1명 방어 시 지연 시간, 2명 방어 시 감소 곡선.</summary>
        private static void CheckSuppressionCurve(BoardingSystem boarding)
        {
            float fill = boarding.fillPerSecond;
            float suppress = boarding.suppressPerGuard;

            for (int defenders = 0; defenders <= boarding.maxGuardsPerHook; defenders++)
            {
                float net = fill - suppress * defenders;
                string outcome = net > 0f
                    ? $"100까지 {100f / net:F0}초"
                    : net < 0f ? $"100에서 0까지 {100f / -net:F0}초" : "정지";

                Debug.Log($"[승선검증] 방어 {defenders}명 — 순 {net:+0.0;-0.0;0}/초 → {outcome}");
            }

            float oneDefender = fill - suppress;
            float twoDefenders = fill - suppress * 2f;
            Debug.Log($"[승선검증] 설계 의도 확인 — 1명은 늦추기만({oneDefender:+0.0;-0.0}/초), " +
                      $"2명은 저지({twoDefenders:+0.0;-0.0}/초) / " +
                      $"{(oneDefender > 0f && twoDefenders < 0f ? "통과" : "실패")}");
        }

        /// <summary>보안관 이동 거리·소요 시간과, 그동안 사격이 실제로 멈추는지.</summary>
        private static void CheckGuardMovement(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            PrepareEngagement(helm, squad, team, boarding, seed: 1);

            // 갈고리가 하나 걸릴 때까지 돌린다.
            float elapsed = 0f;
            while (boarding.ActiveHookCount == 0 && elapsed < GuardSeconds)
            {
                Step(helm, squad, team, boarding);
                elapsed += FixedStep;
            }

            SecurityGuard responder = null;
            Vector3 startLocal = Vector3.zero;
            foreach (SecurityGuard guard in team.guards)
            {
                if (guard.AssignedHook != null)
                {
                    responder = guard;
                    startLocal = guard.transform.localPosition;
                    break;
                }
            }

            if (responder == null)
            {
                Debug.LogError("[승선검증] 갈고리에 배치된 보안관이 없다.");
                return;
            }

            int shotsAtStart = responder.ShotsFired;
            float travel = 0f;
            int shotsWhileMoving = 0;

            // 갈고리가 풀려 제자리로 돌아오면 순변위가 0이 된다. 실제로 걸은 길이를 누적해야 한다.
            float pathLength = 0f;
            Vector3 previous = startLocal;

            while (responder.IsMoving && travel < GuardSeconds)
            {
                int before = responder.ShotsFired;
                Step(helm, squad, team, boarding);
                travel += FixedStep;

                // 도착하는 스텝에서는 쏘는 게 맞다. 그 한 발까지 "이동 중"으로 세면
                // 멈춘 순간 사격이 재개되는 정상 동작이 실패로 잡힌다.
                if (responder.IsMoving)
                {
                    shotsWhileMoving += responder.ShotsFired - before;
                }

                pathLength += Vector3.Distance(previous, responder.transform.localPosition);
                previous = responder.transform.localPosition;
            }

            float netDistance = Vector3.Distance(startLocal, responder.transform.localPosition);
            Debug.Log($"[승선검증] 보안관 이동 — 실제 이동 거리 {pathLength:F1} m를 {travel:F1}초에 " +
                      $"(설정 {responder.moveSpeed:F0} m/s라 {pathLength / responder.moveSpeed:F1}초 기대) / " +
                      $"순변위 {netDistance:F1} m / " +
                      $"{(Mathf.Abs(travel - pathLength / responder.moveSpeed) < 0.5f ? "통과" : "실패")}");
            Debug.Log($"[승선검증] 이동 중 사격 — {shotsWhileMoving}발 / " +
                      $"{(shotsWhileMoving == 0 ? "통과" : "실패")} (이동 전까지 {shotsAtStart}발 쏨)");
        }

        /// <summary>
        /// 사기 저하 조건의 경계값. 정확히 절반, 20초 직전과 직후를 따로 본다.
        /// 보트를 직접 무력화해 조건만 떼어 놓고 확인한다.
        /// </summary>
        private static void CheckRoutBoundary(
            CombatShipController helm, PirateSquad squad, SecurityTeam team,
            BoardingSystem boarding, CombatResolution resolution)
        {
            int total = squad.ActiveCount;
            int threshold = Mathf.CeilToInt(total * resolution.routFraction);

            // ① 정확히 기준치를 20초 안에 — 도주해야 한다
            PrepareEngagement(helm, squad, team, boarding, seed: 1);
            resolution.ResetResolution();

            for (int i = 0; i < threshold; i++)
            {
                squad.boats[i].gameObject.SetActive(true);
                squad.boats[i].TakeDamage(squad.boats[i].disableDamage);
                resolution.Advance(FixedStep);
            }

            for (int step = 0; step < 60; step++) { resolution.Advance(FixedStep); }

            // 도주 "발동"을 봐야 한다. 미출현 보트는 움직이지 않아 이탈이 완료되지 않는다.
            bool routedAtThreshold = resolution.IsRouted;

            // ② 기준치보다 하나 적게 — 도주하지 않아야 한다
            PrepareEngagement(helm, squad, team, boarding, seed: 1);
            resolution.ResetResolution();

            for (int i = 0; i < threshold - 1; i++)
            {
                squad.boats[i].gameObject.SetActive(true);
                squad.boats[i].TakeDamage(squad.boats[i].disableDamage);
                resolution.Advance(FixedStep);
            }

            for (int step = 0; step < 60; step++) { resolution.Advance(FixedStep); }
            bool routedBelow = resolution.IsRouted;

            // ③ 기준치를 채우되 20초를 넘겨서 — 도주하지 않아야 한다
            PrepareEngagement(helm, squad, team, boarding, seed: 1);
            resolution.ResetResolution();

            for (int i = 0; i < threshold; i++)
            {
                squad.boats[i].gameObject.SetActive(true);
                squad.boats[i].TakeDamage(squad.boats[i].disableDamage);

                // 격파 사이에 창을 넘기는 간격을 둔다.
                float gap = resolution.routWindow / (threshold - 1) + 1f;
                for (int step = 0; step < Mathf.RoundToInt(gap * 60f); step++)
                {
                    resolution.Advance(FixedStep);
                }
            }

            bool routedSlow = resolution.IsRouted;

            Debug.Log($"[승선검증] 사기 저하 기준 — 전체 {total}척의 {resolution.routFraction * 100f:F0}%는 {threshold}척");
            Debug.Log($"[승선검증] 경계 ① {threshold}척을 20초 안에 → 도주 발동 {routedAtThreshold} / " +
                      $"{(routedAtThreshold ? "통과" : "실패")}");
            Debug.Log($"[승선검증] 경계 ② {threshold - 1}척만 → 도주 {routedBelow} / " +
                      $"{(!routedBelow ? "통과" : "실패")}");
            Debug.Log($"[승선검증] 경계 ③ {threshold}척이지만 20초를 넘겨서 → 도주 {routedSlow} / " +
                      $"{(!routedSlow ? "통과" : "실패")}");
        }

        /// <summary>손상 없는 보트를 수동으로 잡는 실측 시간.</summary>
        private static void CheckManualOnFreshBoat(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            var aiming = Object.FindFirstObjectByType<ManualAiming>();
            var camera = Object.FindFirstObjectByType<Camera>();
            var rig = Object.FindFirstObjectByType<CombatCameraRig>();
            if (aiming == null)
            {
                return;
            }

            PrepareEngagement(helm, squad, team, boarding, seed: 1);
            aiming.ResetAiming();
            aiming.SetManual(true);

            // 손상이 섞이지 않도록 보트 하나만 남기고 사거리 안에 세워 둔다.
            for (int i = 1; i < squad.ActiveCount; i++)
            {
                squad.boats[i].gameObject.SetActive(false);
            }

            PirateBoat boat = squad.boats[0];
            boat.ResetState();
            boat.gameObject.SetActive(true);
            boat.transform.position = helm.transform.TransformPoint(new Vector3(31f, 0.75f, 0f));

            rig?.Apply();

            float elapsed = 0f;
            while (!boat.IsDestroyed && elapsed < 120f)
            {
                boat.transform.position = helm.transform.TransformPoint(new Vector3(31f, 0.75f, 0f));
                Vector3 viewport = camera.WorldToViewportPoint(boat.transform.position);
                aiming.AimViewport = new Vector2(viewport.x, viewport.y);

                helm.Advance(FixedStep);
                rig?.Apply();
                aiming.Advance(FixedStep, firePressed: true);
                elapsed += FixedStep;
            }

            float expected = boat.disableDamage * aiming.fireInterval;
            Debug.Log($"[승선검증] 손상 없는 보트를 수동으로 처리 — {elapsed:F1}초, {aiming.ShotsFired}발 " +
                      $"(내구 {boat.disableDamage} × 간격 {aiming.fireInterval:F1}초 = {expected:F1}초 기대) / " +
                      $"{(Mathf.Abs(elapsed - expected) < 1.5f ? "통과" : "실패")}");
            Debug.Log($"[승선검증] 게이지 100까지 {100f / boarding.fillPerSecond:F0}초 — " +
                      $"수동 처리 {elapsed:F1}초와의 여유 {100f / boarding.fillPerSecond - elapsed:F1}초");

            aiming.SetManual(false);
        }

        /// <summary>
        /// 수동 사격으로 밀착 보트를 잡는 데 걸리는 시간과, 그동안 게이지가 어디까지 차는지.
        /// 둘의 경주가 이 단계의 긴장이므로 실제 값을 재 둔다.
        /// </summary>
        private static void CheckManualVersusGauge(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            var aiming = Object.FindFirstObjectByType<ManualAiming>();
            var camera = Object.FindFirstObjectByType<Camera>();
            var rig = Object.FindFirstObjectByType<CombatCameraRig>();
            if (aiming == null)
            {
                return;
            }

            PrepareEngagement(helm, squad, team, boarding, seed: 1);
            aiming.ResetAiming();

            // 갈고리가 하나 걸릴 때까지 기다린다. 보안관 억제는 꺼서 게이지 경주만 본다.
            float suppress = boarding.suppressPerGuard;
            boarding.suppressPerGuard = 0f;

            float elapsed = 0f;
            while (boarding.ActiveHookCount == 0 && elapsed < GuardSeconds)
            {
                Step(helm, squad, team, boarding);
                elapsed += FixedStep;
            }

            BoardingHook target = null;
            foreach (BoardingHook hook in boarding.hooks)
            {
                if (hook != null && hook.IsActive) { target = hook; break; }
            }

            if (target == null)
            {
                Debug.LogError("[승선검증] 갈고리가 걸리지 않아 수동 비교를 못 했다.");
                boarding.suppressPerGuard = suppress;
                return;
            }

            PirateBoat boat = target.boat;
            aiming.SetManual(true);

            float shooting = 0f;
            while (!boat.IsDestroyed && shooting < 120f)
            {
                rig?.Apply();
                Vector3 viewport = camera.WorldToViewportPoint(boat.transform.position);
                aiming.AimViewport = new Vector2(viewport.x, viewport.y);

                Step(helm, squad, team, boarding);
                aiming.Advance(FixedStep, firePressed: true);
                shooting += FixedStep;
            }

            Debug.Log($"[승선검증] 수동으로 밀착 보트 처리 — {shooting:F1}초 ({aiming.ShotsFired}발) / " +
                      $"그동안 게이지 {target.Progress:F0}까지 참 (100이면 약탈) / " +
                      $"{(boat.IsDestroyed && target.Progress < 100f ? "제때 처리" : "게이지가 먼저 참")}");

            aiming.SetManual(false);
            boarding.suppressPerGuard = suppress;
        }

        /// <summary>
        /// 무개입 전투를 여러 판 돌려 <b>약탈 횟수의 분포</b>를 낸다.
        ///
        /// 빠른 쪽은 6판만 돌아 평균만 낸다. 평균만으로는 균형 경계를 정할 수 없다 —
        /// 세 칸 경계가 이벤트당 약탈 0.007회와 0.046회에 있는데, 그 폭(0.039)이
        /// 판마다 흔들리는 폭보다 좁으면 플레이어는 그 칸을 겨냥할 수가 없다.
        /// 겨냥할 수 없는 칸은 선택지가 아니라 운이다.
        ///
        /// 그래서 최소 칸 폭을 감으로 잡지 않고 여기서 잰 흔들림에서 역산한다.
        /// 느린 쪽에서 부른다 — 판을 많이 돌려야 분포가 안 흔들린다.
        /// </summary>
        public static float MeasureRaidSpread(int trials)
        {
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Single);

            var helm = Object.FindFirstObjectByType<CombatShipController>();
            var squad = Object.FindFirstObjectByType<PirateSquad>();
            var team = Object.FindFirstObjectByType<SecurityTeam>();
            var boarding = Object.FindFirstObjectByType<BoardingSystem>();
            var resolution = Object.FindFirstObjectByType<CombatResolution>();

            if (helm == null || squad == null || team == null
                || boarding == null || resolution == null)
            {
                Debug.LogError("[약탈분포] 필요한 컴포넌트를 찾지 못했다");
                return -1f;
            }

            var raids = new List<int>();
            int unfinished = 0;

            for (int trial = 0; trial < trials; trial++)
            {
                PrepareEngagement(helm, squad, team, boarding, trial);
                resolution.ResetResolution();

                float elapsed = 0f;
                while (!resolution.IsFinished && elapsed < 400f)
                {
                    Step(helm, squad, team, boarding);
                    resolution.Advance(FixedStep);
                    elapsed += FixedStep;
                }

                if (!resolution.IsFinished)
                {
                    unfinished++;
                }

                raids.Add(resolution.RaidedCount);
            }

            float sum = 0f;
            int min = int.MaxValue;
            int max = int.MinValue;
            var histogram = new Dictionary<int, int>();

            foreach (int raided in raids)
            {
                sum += raided;
                min = Mathf.Min(min, raided);
                max = Mathf.Max(max, raided);
                histogram.TryGetValue(raided, out int seen);
                histogram[raided] = seen + 1;
            }

            float mean = sum / Mathf.Max(1, raids.Count);

            float variance = 0f;
            foreach (int raided in raids)
            {
                float d = raided - mean;
                variance += d * d;
            }

            float deviation = Mathf.Sqrt(variance / Mathf.Max(1, raids.Count));

            Debug.Log($"[약탈분포] 무개입 {raids.Count}판 — 평균 {mean:F2}척 / " +
                      $"흔들림(표준편차) {deviation:F2} / 최소 {min} / 최대 {max} / " +
                      $"안 끝난 판 {unfinished}");

            var keys = new List<int>(histogram.Keys);
            keys.Sort();
            foreach (int raided in keys)
            {
                int count = histogram[raided];
                Debug.Log($"[약탈분포]   {raided}척 약탈 — {count}판 ({count * 100f / raids.Count:F0}%)");
            }

            // 세 칸 경계를 겨냥할 수 있으려면 칸 폭이 이 흔들림보다 넓어야 한다.
            // 이 값이 최소 칸 폭의 근거가 된다 — 감으로 잡은 수가 아니다.
            Debug.Log($"[약탈분포] 최소 칸 폭의 근거 — 한 판의 흔들림 {deviation:F2}척. " +
                      $"칸 폭이 이보다 좁으면 플레이어가 그 칸을 겨냥할 수 없다");

            return deviation;
        }

        /// <summary>아무 개입 없이 전투가 실제로 끝나는지, 그리고 그 결과.</summary>
        private static void CheckUnattendedEngagement(
            CombatShipController helm, PirateSquad squad, SecurityTeam team,
            BoardingSystem boarding, CombatResolution resolution)
        {
            const int trials = 6;
            float durationSum = 0f;
            float durationMin = float.PositiveInfinity;
            float durationMax = 0f;
            int finished = 0;
            var outcomes = new Dictionary<string, int>();
            float destroyedSum = 0f;
            float raidedSum = 0f;
            float fledSum = 0f;
            float suppressedSum = 0f;
            int maxHooks = 0;
            float shootSeconds = 0f;
            float moveSeconds = 0f;
            float defendSeconds = 0f;

            for (int trial = 0; trial < trials; trial++)
            {
                PrepareEngagement(helm, squad, team, boarding, trial);
                resolution.ResetResolution();

                float elapsed = 0f;
                while (!resolution.IsFinished && elapsed < 400f)
                {
                    Step(helm, squad, team, boarding);
                    resolution.Advance(FixedStep);
                    elapsed += FixedStep;

                    maxHooks = Mathf.Max(maxHooks, boarding.ActiveHookCount);
                    foreach (SecurityGuard guard in team.guards)
                    {
                        if (guard == null || !guard.gameObject.activeSelf) { continue; }
                        if (guard.IsMoving) { moveSeconds += FixedStep; }
                        else if (guard.AssignedHook != null) { defendSeconds += FixedStep; }
                        else { shootSeconds += FixedStep; }
                    }
                }

                if (resolution.IsFinished)
                {
                    finished++;
                    durationSum += elapsed;
                    durationMin = Mathf.Min(durationMin, elapsed);
                    durationMax = Mathf.Max(durationMax, elapsed);

                    outcomes.TryGetValue(resolution.Outcome, out int count);
                    outcomes[resolution.Outcome] = count + 1;
                }

                destroyedSum += resolution.DestroyedCount;
                raidedSum += resolution.RaidedCount;
                fledSum += resolution.FledCount;
                suppressedSum += resolution.SuppressedCount;
            }

            Debug.Log($"[승선검증] 무개입 전투 {trials}판 — 스스로 종료 {finished}판 / " +
                      $"{(finished == trials ? "통과" : "실패")}");
            Debug.Log(finished > 0
                ? $"[승선검증] 평균 소요 {durationSum / finished:F1}초 (편차 {durationMin:F0}~{durationMax:F0}초)"
                : "[승선검증] 스스로 끝난 판이 없어 소요 시간을 낼 수 없다");
            Debug.Log($"[승선검증] 평균 결과 — 격파 {destroyedSum / trials:F1}척 / " +
                      $"약탈당함 {raidedSum / trials:F1}척 / 저지 {suppressedSum / trials:F1}척 / " +
                      $"사기 도주 {fledSum / trials:F1}척");
            Debug.Log($"[승선검증] 동시 갈고리 최대 {maxHooks}개 (상한 {boarding.hooks.Count}개)");

            float totalGuardTime = shootSeconds + moveSeconds + defendSeconds;
            Debug.Log($"[승선검증] 보안관 시간 배분 — 사격 {shootSeconds / totalGuardTime * 100f:F0}% / " +
                      $"이동 {moveSeconds / totalGuardTime * 100f:F0}% / 방어 {defendSeconds / totalGuardTime * 100f:F0}%");

            var summary = new System.Text.StringBuilder();
            foreach (KeyValuePair<string, int> pair in outcomes)
            {
                summary.Append($"{pair.Key} {pair.Value}판  ");
            }
            Debug.Log($"[승선검증] 판정 분포 — {summary}");
        }

        /// <summary>전투 한 판을 끝까지. 갈고리 배분, 약탈 횟수, 총 소요 시간.</summary>
        private static void CheckFullEngagement(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            const int trials = 6;
            float raidSum = 0f;
            float durationSum = 0f;
            int raidMin = int.MaxValue;
            int raidMax = 0;
            int maxHooksSeen = 0;
            float maxHooksAt = 0f;
            string splitSample = "";

            // 보안관이 시간을 어디에 쓰는지 — 사격 / 이동 / 게이지 방어
            float shootSeconds = 0f;
            float moveSeconds = 0f;
            float defendSeconds = 0f;

            for (int trial = 0; trial < trials; trial++)
            {
                PrepareEngagement(helm, squad, team, boarding, trial);

                // 격퇴 조건(2-8)이 아직 없어 전투가 스스로 끝나지 않는다.
                // 붙은 보트는 자동 사격 대상이 아니고, 약탈에 성공해도 물러나지 않기 때문이다.
                // 그래서 계약 예산인 90초를 잘라 그 안의 결과를 본다.
                float elapsed = 0f;
                while (elapsed < 90f)
                {
                    Step(helm, squad, team, boarding);
                    elapsed += FixedStep;

                    if (boarding.ActiveHookCount > maxHooksSeen)
                    {
                        maxHooksSeen = boarding.ActiveHookCount;
                        maxHooksAt = elapsed;
                    }

                    foreach (SecurityGuard guard in team.guards)
                    {
                        if (guard == null || !guard.gameObject.activeSelf) { continue; }
                        if (guard.IsMoving) { moveSeconds += FixedStep; }
                        else if (guard.AssignedHook != null) { defendSeconds += FixedStep; }
                        else { shootSeconds += FixedStep; }
                    }

                    // 갈고리가 최대로 걸린 순간의 배분을 한 번만 기록한다.
                    if (splitSample.Length == 0 && boarding.ActiveHookCount >= 3)
                    {
                        splitSample = DescribeSplit(boarding);
                    }

                }

                raidSum += boarding.RaidCount;
                raidMin = Mathf.Min(raidMin, boarding.RaidCount);
                raidMax = Mathf.Max(raidMax, boarding.RaidCount);
                durationSum += elapsed;
            }

            Debug.Log($"[승선검증] {trials}판 평균 — 90초 안에 약탈 {raidSum / trials:F1}회 " +
                      $"(편차 {raidMin}~{raidMax}회) / 아무 개입 없이 관찰한 값");
            Debug.Log($"[승선검증] 동시 갈고리 최대 {maxHooksSeen}개 (상한 {boarding.hooks.Count}개), " +
                      $"그 시각 {maxHooksAt:F0}초");

            float total = shootSeconds + moveSeconds + defendSeconds;
            Debug.Log($"[승선검증] 보안관 시간 배분 — 사격 {shootSeconds / total * 100f:F0}% / " +
                      $"이동 {moveSeconds / total * 100f:F0}% / 게이지 방어 {defendSeconds / total * 100f:F0}%");
            Debug.Log($"[승선검증] 갈고리 3개 이상일 때 자동 배분 — " +
                      $"{(splitSample.Length > 0 ? splitSample : "그런 상황이 생기지 않음")}");

            // 갈고리가 왜 적은지 원인을 남긴다. 붙은 보트 수가 상한이다.
            int attached = 0;
            for (int i = 0; i < squad.ActiveCount; i++)
            {
                if (squad.boats[i].IsAlongside) { attached++; }
            }
            Debug.Log($"[승선검증] 마지막 판 기준 밀착 {attached}척 / 보안관 {team.guards.Count}명 — " +
                      $"갈고리 하나에 2명씩 붙일 수 있으므로 {team.guards.Count / boarding.maxGuardsPerHook}곳까지 완전 저지");
        }

        private static string DescribeSplit(BoardingSystem boarding)
        {
            var parts = new System.Text.StringBuilder();
            for (int i = 0; i < boarding.hooks.Count; i++)
            {
                BoardingHook hook = boarding.hooks[i];
                if (hook == null || !hook.IsActive)
                {
                    continue;
                }

                // Defenders는 "도착한 인원"이다. 걸어가는 중인 인원까지 봐야 배분이 보인다.
                int assigned = 0;
                foreach (SecurityGuard guard in boarding.team.guards)
                {
                    if (guard != null && guard.AssignedHook == hook) { assigned++; }
                }

                parts.Append($"갈고리{i} 배치 {assigned}명·도착 {hook.Defenders}명(게이지 {hook.Progress:F0})  ");
            }

            return parts.ToString();
        }

        private static void PrepareEngagement(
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

        private static void Step(
            CombatShipController helm, PirateSquad squad, SecurityTeam team, BoardingSystem boarding)
        {
            helm.Advance(FixedStep);
            squad.Advance(FixedStep);
            boarding.Advance(FixedStep);
            team.Advance(FixedStep);
        }
    }
}
