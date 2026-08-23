using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 전투 무대의 조타 거동을 재생 없이 끝까지 돌려 확인한다.
    /// 선회 시간·반경·타 복귀·속도 곡선은 눈으로 재기 어려운 값이라 전부 여기서 잰다.
    /// </summary>
    public static class CombatSimulationCheck
    {
        private const float FixedStep = 1f / 60f;
        private const float GuardSeconds = 600f;

        [MenuItem("Tools/Voyage/Run Combat Simulation Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Single);

            var helm = Object.FindFirstObjectByType<CombatShipController>();
            var rig = Object.FindFirstObjectByType<CombatCameraRig>();
            if (helm == null || rig == null)
            {
                Debug.LogError("[조타검증] CombatShipController 또는 CombatCameraRig를 찾지 못했다.");
                return;
            }

            CheckStartState(helm);
            CheckTurn(helm, rig);
            CheckTurnBySpeed(helm);
            CheckRudderReturn(helm);
            CheckSpeedCurve(helm);
            CheckPirateSpawn(helm);
            CheckPirateApproach(helm, straightLine: true);
            CheckPirateApproach(helm, straightLine: false);
            CheckGuardTargeting(helm);
            CheckFullEngagement(helm);
            CheckAppliedBalance(helm);
            CheckDetach(helm);
            CheckRudderDrag(helm);
            CheckManualAiming(helm);
        }

        private static void CheckStartState(CombatShipController helm)
        {
            ResetShip(helm);
            Debug.Log($"[조타검증] 시작 상태 — 속도 {helm.CurrentSpeed:F2} m/s (최고 {helm.maxSpeed:F1}) / " +
                      $"단계 {helm.SpeedStage} / 타 {helm.CurrentRudder:F2} / " +
                      $"{(Mathf.Approximately(helm.CurrentSpeed, helm.maxSpeed) && helm.CurrentRudder == 0f ? "통과" : "실패")}");
        }

        /// <summary>최대 타각으로 180도 돌 때의 시간과 선회 반경.</summary>
        private static void CheckTurn(CombatShipController helm, CombatCameraRig rig)
        {
            ResetShip(helm);
            helm.SetRudderInput(1f);

            Vector3 startPosition = helm.transform.position;
            float startHeading = helm.transform.eulerAngles.y;
            float startCameraYaw = rig.transform.eulerAngles.y;

            float elapsed = 0f;
            float turned = 0f;
            float previousHeading = startHeading;
            float rudderFullAt = -1f;
            float quarterAt = -1f;
            Vector3 quarterPosition = Vector3.zero;

            while (turned < 180f && elapsed < GuardSeconds)
            {
                helm.Advance(FixedStep);
                elapsed += FixedStep;

                float heading = helm.transform.eulerAngles.y;
                turned += Mathf.DeltaAngle(previousHeading, heading);
                previousHeading = heading;

                if (rudderFullAt < 0f && helm.CurrentRudder >= 0.999f)
                {
                    rudderFullAt = elapsed;
                }

                if (quarterAt < 0f && turned >= 90f)
                {
                    quarterAt = elapsed;
                    quarterPosition = helm.transform.position;
                }
            }

            rig.Apply();
            float cameraYaw = rig.transform.eulerAngles.y;
            float shipHeading = helm.transform.eulerAngles.y;

            // 180도를 돌면 시작점과의 거리가 선회 원의 지름이 된다.
            float diameter = Vector3.Distance(
                new Vector3(startPosition.x, 0f, startPosition.z),
                new Vector3(helm.transform.position.x, 0f, helm.transform.position.z));

            float analyticRadius = helm.maxSpeed / (helm.maxTurnRate * Mathf.Deg2Rad);

            Debug.Log($"[조타검증] 타 최대 도달 {rudderFullAt:F2}초 (설정 {helm.rudderTravelSeconds:F1}초) / " +
                      $"{(Mathf.Abs(rudderFullAt - helm.rudderTravelSeconds) < 0.05f ? "통과" : "실패")}");
            Debug.Log($"[조타검증] 90도 선회 {quarterAt:F1}초 / 180도 선회 {elapsed:F1}초");
            Debug.Log($"[조타검증] 선회 반경 — 측정 {diameter / 2f:F1} m (180도 이동거리 {diameter:F1} m의 절반) / " +
                      $"이론값 {analyticRadius:F1} m / 선체 길이 260 m 대비 {diameter / 2f / 260f:F2}배");
            Debug.Log($"[조타검증] 카메라 추종 — 배 {shipHeading:F1}° / 카메라 {cameraYaw:F1}° / " +
                      $"차이 {Mathf.Abs(Mathf.DeltaAngle(shipHeading, cameraYaw)):F3}° / " +
                      $"{(Mathf.Abs(Mathf.DeltaAngle(shipHeading, cameraYaw)) < 0.01f ? "통과" : "실패")} " +
                      $"(시작 시 카메라 {startCameraYaw:F1}°)");
        }

        /// <summary>
        /// 속도 단계별 선회 성능. 각속도가 속도에 비례하므로 느려지면 기동력도 같이 잃는다.
        /// 다만 각속도와 속도가 같은 비율로 줄면 선회 반경은 그대로 남는다는 점이 중요하다.
        /// </summary>
        private static void CheckTurnBySpeed(CombatShipController helm)
        {
            for (int stage = 0; stage < helm.speedStages.Length; stage++)
            {
                ResetShip(helm);

                // 목표 속도에 도달할 때까지 기다린 뒤 잰다.
                helm.ChangeSpeedStage(stage - helm.SpeedStage);
                float settle = 0f;
                while (Mathf.Abs(helm.CurrentSpeed - helm.TargetSpeed) > 0.001f && settle < GuardSeconds)
                {
                    helm.Advance(FixedStep);
                    settle += FixedStep;
                }

                helm.SetRudderInput(1f);
                float ramp = 0f;
                while (helm.CurrentRudder < 0.999f && ramp < GuardSeconds)
                {
                    helm.Advance(FixedStep);
                    ramp += FixedStep;
                }

                float turnRate = helm.TurnRate;
                float radius = helm.TurnRadius;
                float halfTurnSeconds = turnRate <= 0f ? float.PositiveInfinity : 180f / turnRate;
                bool flooredByMinimum = helm.maxTurnRate * (helm.CurrentSpeed / helm.maxSpeed) < helm.minTurnRate;

                Debug.Log($"[조타검증] 단계 {stage} ({helm.CurrentSpeed:F1} m/s) — 최대 선회 {turnRate:F2}°/s / " +
                          $"180도 {(float.IsInfinity(halfTurnSeconds) ? "불가" : $"{halfTurnSeconds:F0}초")} / " +
                          $"선회 반경 {(float.IsInfinity(radius) ? "무한" : $"{radius:F1} m")}" +
                          $"{(flooredByMinimum ? " / 하한 적용됨" : "")}");
            }
        }

        /// <summary>입력을 뗐을 때 타가 중앙으로 돌아오는 거동.</summary>
        private static void CheckRudderReturn(CombatShipController helm)
        {
            ResetShip(helm);

            helm.SetRudderInput(1f);
            float elapsed = 0f;
            while (helm.CurrentRudder < 0.999f && elapsed < GuardSeconds)
            {
                helm.Advance(FixedStep);
                elapsed += FixedStep;
            }

            helm.SetRudderInput(0f);
            float returnElapsed = 0f;
            float halfAt = -1f;
            while (helm.CurrentRudder > 0.001f && returnElapsed < GuardSeconds)
            {
                helm.Advance(FixedStep);
                returnElapsed += FixedStep;
                if (halfAt < 0f && helm.CurrentRudder <= 0.5f)
                {
                    halfAt = returnElapsed;
                }
            }

            Debug.Log($"[조타검증] 타 중앙 복귀 {returnElapsed:F2}초 (절반까지 {halfAt:F2}초) / " +
                      $"최종 타각 {helm.CurrentRudder:F4} / 선회 각속도 {helm.TurnRate:F4}°/s / " +
                      $"{(Mathf.Abs(returnElapsed - helm.rudderTravelSeconds) < 0.05f ? "통과" : "실패")}");

            // 좌현 최대에서 우현 최대까지는 중앙을 지나므로 두 배가 걸린다.
            helm.SetRudderInput(-1f);
            float toPort = 0f;
            while (helm.CurrentRudder > -0.999f && toPort < GuardSeconds)
            {
                helm.Advance(FixedStep);
                toPort += FixedStep;
            }

            helm.SetRudderInput(1f);
            float portToStarboard = 0f;
            while (helm.CurrentRudder < 0.999f && portToStarboard < GuardSeconds)
            {
                helm.Advance(FixedStep);
                portToStarboard += FixedStep;
            }

            Debug.Log($"[조타검증] 좌현 최대 → 우현 최대 {portToStarboard:F2}초 " +
                      $"(중앙 왕복이라 {helm.rudderTravelSeconds * 2f:F1}초 기대) / " +
                      $"{(Mathf.Abs(portToStarboard - helm.rudderTravelSeconds * 2f) < 0.05f ? "통과" : "실패")}");
        }

        /// <summary>속도 단계를 바꿨을 때 실제 속도가 따라가는 곡선.</summary>
        private static void CheckSpeedCurve(CombatShipController helm)
        {
            ResetShip(helm);

            // 최고 → 정지
            helm.ChangeSpeedStage(-4);
            float elapsed = 0f;
            string samples = "";
            int nextSample = 15;
            while (helm.CurrentSpeed > 0.001f && elapsed < GuardSeconds)
            {
                helm.Advance(FixedStep);
                elapsed += FixedStep;
                if (elapsed >= nextSample)
                {
                    samples += $"{nextSample}초 {helm.CurrentSpeed:F2} / ";
                    nextSample += 15;
                }
            }
            Debug.Log($"[조타검증] 최고→정지 {elapsed:F1}초 / {samples}최종 {helm.CurrentSpeed:F2} m/s / " +
                      $"{(Mathf.Abs(elapsed - helm.secondsToMaxSpeed) < 0.1f ? "통과" : "실패")}");

            // 정지 → 최고
            helm.ChangeSpeedStage(4);
            elapsed = 0f;
            while (helm.CurrentSpeed < helm.maxSpeed - 0.001f && elapsed < GuardSeconds)
            {
                helm.Advance(FixedStep);
                elapsed += FixedStep;
            }
            Debug.Log($"[조타검증] 정지→최고 {elapsed:F1}초 (명세 {helm.secondsToMaxSpeed:F0}초) / " +
                      $"{(Mathf.Abs(elapsed - helm.secondsToMaxSpeed) < 0.1f ? "통과" : "실패")}");

            // 한 단계(25%)만 내렸을 때
            ResetShip(helm);
            helm.ChangeSpeedStage(-1);
            elapsed = 0f;
            while (Mathf.Abs(helm.CurrentSpeed - helm.TargetSpeed) > 0.001f && elapsed < GuardSeconds)
            {
                helm.Advance(FixedStep);
                elapsed += FixedStep;
            }
            Debug.Log($"[조타검증] 한 단계(100%→75%) {elapsed:F1}초 → {helm.CurrentSpeed:F2} m/s " +
                      $"(전체의 1/4인 {helm.secondsToMaxSpeed / 4f:F1}초 기대)");
        }

        /// <summary>파상 스폰의 수·거리·방향.</summary>
        private static void CheckPirateSpawn(CombatShipController helm)
        {
            var squad = Object.FindFirstObjectByType<PirateSquad>();
            if (squad == null)
            {
                Debug.LogError("[해적검증] PirateSquad를 찾지 못했다.");
                return;
            }

            ResetShip(helm);
            squad.Spawn();

            int firstWaveActive = 0;
            foreach (PirateBoat boat in squad.AliveBoats) { firstWaveActive++; }

            Debug.Log($"[해적검증] {squad.WaveCount}파 × {squad.boatsPerWave}척 = {squad.ActiveCount}척 / " +
                      $"첫 파 즉시 출현 {firstWaveActive}척 / " +
                      $"{(squad.ActiveCount == 6 && firstWaveActive == squad.boatsPerWave ? "통과" : "실패")}");
            Debug.Log($"[해적검증] 방향 순서 {squad.SectorName(squad.SectorOrder[0])} → " +
                      $"{squad.SectorName(squad.SectorOrder[1])} → {squad.SectorName(squad.SectorOrder[2])} / " +
                      $"세 방향 모두 사용: {(squad.SectorOrder[0] != squad.SectorOrder[1] && squad.SectorOrder[1] != squad.SectorOrder[2] && squad.SectorOrder[0] != squad.SectorOrder[2] ? "통과" : "실패")}");

            // 파마다 스폰 거리와 방향을 잰다.
            // 선미는 순수 추격이라 실효 접근속도가 절반으로 떨어져 거리를 따로 준다.
            float sideMin = float.PositiveInfinity;
            float sideMax = 0f;
            float sternMin = float.PositiveInfinity;
            float sternMax = 0f;

            for (int wave = 0; wave < squad.WaveCount; wave++)
            {
                squad.SpawnWave(wave);
                bool stern = squad.SectorOrder[wave % 3] == 2;

                for (int index = 0; index < squad.boatsPerWave; index++)
                {
                    PirateBoat boat = squad.boats[wave * squad.boatsPerWave + index];
                    Vector3 local = helm.transform.InverseTransformPoint(boat.transform.position);
                    float distance = new Vector2(local.x, local.z).magnitude;

                    if (stern)
                    {
                        sternMin = Mathf.Min(sternMin, distance);
                        sternMax = Mathf.Max(sternMax, distance);
                    }
                    else
                    {
                        sideMin = Mathf.Min(sideMin, distance);
                        sideMax = Mathf.Max(sideMax, distance);
                    }
                }
            }

            bool sideOk = sideMin >= squad.spawnDistanceMin - 1f && sideMax <= squad.spawnDistanceMax + 1f;
            bool sternOk = Mathf.Abs(sternMin - squad.sternSpawnDistance) < 1f
                           && Mathf.Abs(sternMax - squad.sternSpawnDistance) < 1f;

            Debug.Log($"[해적검증] 스폰 거리 — 좌우 {sideMin:F0}~{sideMax:F0} m " +
                      $"(설정 {squad.spawnDistanceMin:F0}~{squad.spawnDistanceMax:F0}) / " +
                      $"선미 {sternMin:F0}~{sternMax:F0} m (설정 {squad.sternSpawnDistance:F0}) / " +
                      $"{(sideOk && sternOk ? "통과" : "실패")}");

            squad.Spawn();
            float slotGap = float.PositiveInfinity;
            for (int i = 0; i < squad.ActiveCount; i++)
            {
                for (int j = i + 1; j < squad.ActiveCount; j++)
                {
                    slotGap = Mathf.Min(slotGap, Vector3.Distance(squad.boats[i].slotLocal, squad.boats[j].slotLocal));
                }
            }
            Debug.Log($"[해적검증] 붙을 자리 간 최소 거리 {slotGap:F1} m (최소 간격 12 m 요구) / " +
                      $"{(slotGap >= 12f ? "통과" : "실패")}");
        }

        /// <summary>예측 추적이 배를 따라잡는지. 직진일 때와 선회 중일 때를 각각 본다.</summary>
        private static void CheckPirateApproach(CombatShipController helm, bool straightLine)
        {
            var squad = Object.FindFirstObjectByType<PirateSquad>();
            if (squad == null)
            {
                return;
            }

            // 방향 순서를 고정해야 두 조건(직진·선회)의 결과를 나란히 비교할 수 있다.
            squad.sectorSeed = 1;

            ResetShip(helm);
            squad.Spawn();

            if (!straightLine)
            {
                helm.SetRudderInput(1f);
            }

            string label = straightLine ? "직진" : "선회 중";
            float elapsed = 0f;
            float minPairDistance = float.PositiveInfinity;
            int arrived = 0;

            // 파별로 "출현 → 붙음"에 걸린 시간을 따로 잰다. 전투 시간 배분의 근거가 되는 값이다.
            var spawnTime = new float[squad.WaveCount];
            var attachTime = new float[squad.WaveCount];
            for (int i = 0; i < squad.WaveCount; i++)
            {
                spawnTime[i] = -1f;
                attachTime[i] = -1f;
            }

            while (arrived < squad.ActiveCount && elapsed < GuardSeconds)
            {
                int wavesBefore = squad.WavesSpawned;
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                elapsed += FixedStep;

                for (int w = wavesBefore; w < squad.WavesSpawned; w++)
                {
                    spawnTime[w] = elapsed;
                }

                minPairDistance = Mathf.Min(minPairDistance, squad.MinimumPairDistance());

                arrived = 0;
                for (int w = 0; w < squad.WaveCount; w++)
                {
                    int waveArrived = 0;
                    for (int index = 0; index < squad.boatsPerWave; index++)
                    {
                        int boatIndex = w * squad.boatsPerWave + index;
                        if (boatIndex >= squad.ActiveCount)
                        {
                            continue;
                        }

                        // 반대편 슬롯으로 가려다 선체에 받힌 보트는 영영 도착하지 않는다.
                        // 결판이 난 것으로 보지 않으면 검증이 제한 시간까지 헛돈다.
                        PirateBoat boat = squad.boats[boatIndex];
                        if (boat.IsAlongside || boat.IsDestroyed)
                        {
                            waveArrived++;
                            arrived++;
                        }
                    }

                    if (attachTime[w] < 0f && waveArrived == squad.boatsPerWave)
                    {
                        attachTime[w] = elapsed;
                    }
                }
            }

            int attachedCount = 0;
            for (int i = 0; i < squad.ActiveCount; i++)
            {
                if (squad.boats[i].IsAlongside) { attachedCount++; }
            }

            Debug.Log($"[해적검증] {label} — 결판 {arrived}/{squad.ActiveCount}척 (밀착 {attachedCount}), " +
                      $"전체 {elapsed:F1}초 / {(arrived == squad.ActiveCount ? "통과" : "실패")}");

            for (int w = 0; w < squad.WaveCount; w++)
            {
                float travel = attachTime[w] - Mathf.Max(spawnTime[w], 0f);
                Debug.Log($"[해적검증] {label} — {w + 1}파 ({squad.SectorName(squad.SectorOrder[w])}) " +
                          $"출현 {Mathf.Max(spawnTime[w], 0f):F0}초 → 밀착 {attachTime[w]:F0}초 / 이동 {travel:F0}초");
            }

            // 마지막 보트는 방금 2 m 안으로 들어온 참이라, 5초를 정착시킨 뒤부터 잰다.
            for (int i = 0; i < 300; i++)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                minPairDistance = Mathf.Min(minPairDistance, squad.MinimumPairDistance());
            }

            float maxDrift = 0f;
            for (int i = 0; i < 3300; i++)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                minPairDistance = Mathf.Min(minPairDistance, squad.MinimumPairDistance());

                // 붙어 있는 보트만 센다. 받혔거나 이탈해 재접근 중인 보트는 대상이 아니다.
                for (int boatIndex = 0; boatIndex < squad.ActiveCount; boatIndex++)
                {
                    PirateBoat boat = squad.boats[boatIndex];
                    if (boat.IsAlongside && !boat.IsDestroyed)
                    {
                        maxDrift = Mathf.Max(maxDrift, boat.DistanceToSlot);
                    }
                }
            }

            // 직진일 때는 슬롯에 붙어 있어야 하지만, 선회 중에는 어긋나는 게 정상이다.
            // 붙은 보트는 조타를 놓고 나란히 달리기만 하므로 배가 돌면 벌어진다 — 갈고리를 끊는 원리다.
            //
            // 밀착 해제 판정은 움직이기 전 위치로 하므로, 한 스텝분은 한계를 넘어선 채로
            // 측정된다. 그 한 프레임을 여유로 주지 않으면 정상 동작이 실패로 잡힌다.
            float limit = straightLine
                ? 0.5f
                : squad.boats[0].detachDistance + helm.maxSpeed * FixedStep;
            Debug.Log($"[해적검증] {label} — 정착 5초 뒤 55초간 슬롯 이탈 최대 {maxDrift:F3} m " +
                      $"(허용 {limit:F1} m) / {(maxDrift <= limit ? "통과" : "실패")}");
            Debug.Log($"[해적검증] {label} — 전 구간 보트 간 최소 간격 {minPairDistance:F1} m (요구 12 m) / " +
                      $"{(minPairDistance >= 12f ? "통과" : "실패")}");
        }

        /// <summary>표적 선택·사거리 경계·명중률 곡선을 정지 상태에서 확인한다.</summary>
        private static void CheckGuardTargeting(CombatShipController helm)
        {
            var team = Object.FindFirstObjectByType<SecurityTeam>();
            var squad = Object.FindFirstObjectByType<PirateSquad>();
            if (team == null || squad == null || team.guards.Count == 0)
            {
                Debug.LogError("[사격검증] SecurityTeam을 찾지 못했다.");
                return;
            }

            ResetShip(helm);
            squad.sectorSeed = 1;
            squad.Spawn();
            team.randomSeed = 1;
            team.ResetTeam();

            SecurityGuard guard = team.guards[0];

            // 곡선의 모양(설정된 두 끝점과 그 사이 선형)을 확인한다.
            // 끝점 값을 코드에 박아 두면 균형을 조정할 때마다 검증이 거짓 실패를 낸다.
            float near = guard.fullAccuracyRange;
            float far = guard.range;
            float middle = (near + far) * 0.5f;
            bool linear = Mathf.Approximately(guard.HitChance(near), 1f)
                          && Mathf.Approximately(guard.HitChance(far), guard.accuracyAtMaxRange)
                          && Mathf.Abs(guard.HitChance(middle) - (1f + guard.accuracyAtMaxRange) * 0.5f) < 0.001f;

            Debug.Log($"[사격검증] 명중률 — {near:F0} m {guard.HitChance(near) * 100f:F0}% / " +
                      $"{middle:F0} m {guard.HitChance(middle) * 100f:F0}% / " +
                      $"{far:F0} m {guard.HitChance(far) * 100f:F0}% / " +
                      $"100 m {guard.HitChance(100f) * 100f:F0}% · 200 m {guard.HitChance(200f) * 100f:F0}% / " +
                      $"{(linear ? "통과" : "실패")}");

            // 표적 선택: 모든 보트를 켜 두고 각 보안관이 실제로 최근접을 골랐는지 대조한다.
            foreach (PirateBoat boat in squad.boats) { boat.gameObject.SetActive(true); }

            int mismatches = 0;
            foreach (SecurityGuard g in team.guards)
            {
                PirateBoat chosen = g.FindNearest(squad);
                PirateBoat expected = null;
                float best = float.PositiveInfinity;
                foreach (PirateBoat boat in squad.AliveBoats)
                {
                    // 기대값도 각도 제한을 거쳐야 한다. 반대편 표적은 애초에 후보가 아니다.
                    if (!g.CanEngage(boat.transform.position))
                    {
                        continue;
                    }

                    float d = Vector3.Distance(g.MuzzlePosition, boat.transform.position);
                    if (d <= g.range && d < best) { best = d; expected = boat; }
                }

                if (chosen != expected) { mismatches++; }
            }
            Debug.Log($"[사격검증] 표적 선택 — 보안관 {team.guards.Count}명 중 최근접과 다른 선택 {mismatches}건 / " +
                      $"{(mismatches == 0 ? "통과" : "실패")}");

            // 사거리 경계: 보트 하나만 남기고 399 m와 401 m에 놓아 본다.
            foreach (PirateBoat boat in squad.boats) { boat.gameObject.SetActive(false); }
            PirateBoat probe = squad.boats[0];
            probe.gameObject.SetActive(true);

            Vector3 muzzle = guard.MuzzlePosition;
            probe.transform.position = muzzle + guard.transform.forward * 399f;
            bool inRange = guard.FindNearest(squad) != null;

            probe.transform.position = muzzle + guard.transform.forward * 401f;
            bool outOfRange = guard.FindNearest(squad) == null;

            Debug.Log($"[사격검증] 사거리 경계 — 399 m 조준 {inRange} / 401 m 조준 {!outOfRange} / " +
                      $"{(inRange && outOfRange ? "통과" : "실패")}");

            // 발사 간격: 표적을 사거리 안에 고정해 두고 10초 돌린다.
            probe.transform.position = muzzle + guard.transform.forward * 150f;
            int originalDamage = probe.disableDamage;
            probe.disableDamage = 100000;
            guard.ResetGuard();

            float elapsed = 0f;
            while (elapsed < 10f)
            {
                guard.Advance(FixedStep, squad, new System.Random(1));
                elapsed += FixedStep;
            }

            float expectedShots = Mathf.Floor(10f / guard.fireInterval) + 1f;
            Debug.Log($"[사격검증] 발사 간격 — 10초간 {guard.ShotsFired}발 (간격 {guard.fireInterval:F1}초라 " +
                      $"{expectedShots:F0}발 기대) / {(Mathf.Abs(guard.ShotsFired - expectedShots) <= 1f ? "통과" : "실패")}");

            // 검증용으로 부풀린 내구를 원래 값으로 되돌린다. 안 되돌리면 뒤 검증이 엉뚱한 값을 쓴다.
            probe.disableDamage = originalDamage;
        }

        /// <summary>
        /// 적용된 균형값으로 전투를 여러 판 돌려 파별 밀착 성공률·총 소요 시간·보안관별 사격 분포를 낸다.
        /// 한 판만 보면 방향 순서와 명중 판정 때문에 크게 흔들려 평균과 편차를 함께 본다.
        /// </summary>
        private static void CheckAppliedBalance(CombatShipController helm)
        {
            var squad = Object.FindFirstObjectByType<PirateSquad>();
            var team = Object.FindFirstObjectByType<SecurityTeam>();
            if (squad == null || team == null)
            {
                return;
            }

            const int trials = 8;
            int waves = squad.WaveCount;

            var attachedPerWave = new int[waves];
            var attachTotal = 0;
            var durationSum = 0f;
            float durationMin = float.PositiveInfinity;
            float durationMax = 0f;
            int attachMin = int.MaxValue;
            int attachMax = 0;

            // 방향별로 어느 보안관이 쏘는지 세어 각도 제한이 실제로 갈리는지 본다.
            var shotsByGuard = new int[team.guards.Count];
            var shotsBySector = new int[3, 4];

            for (int trial = 0; trial < trials; trial++)
            {
                helm.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                helm.RestoreHull();
                helm.ResetToCruise();

                squad.sectorSeed = trial;
                squad.Spawn();
                team.randomSeed = trial + 100;
                team.ResetTeam();

                var everAlongside = new bool[squad.ActiveCount];
                var shotsBefore = new int[team.guards.Count];

                float elapsed = 0f;
                while (elapsed < GuardSeconds)
                {
                    // 파가 바뀔 때마다 그 파 방향으로 누가 쏘는지 나눠 담는다.
                    int currentWave = Mathf.Clamp(squad.WavesSpawned - 1, 0, waves - 1);
                    int sector = squad.SectorOrder[currentWave % 3];

                    helm.Advance(FixedStep);
                    squad.Advance(FixedStep);
                    team.Advance(FixedStep);
                    elapsed += FixedStep;

                    for (int g = 0; g < team.guards.Count; g++)
                    {
                        int delta = team.guards[g].ShotsFired - shotsBefore[g];
                        if (delta > 0)
                        {
                            shotsByGuard[g] += delta;
                            shotsBySector[sector, g] += delta;
                            shotsBefore[g] = team.guards[g].ShotsFired;
                        }
                    }

                    int settled = 0;
                    for (int i = 0; i < squad.ActiveCount; i++)
                    {
                        PirateBoat boat = squad.boats[i];
                        if (boat.IsAlongside) { everAlongside[i] = true; }
                        if (boat.IsDestroyed || boat.IsAlongside) { settled++; }
                    }

                    if (squad.WavesSpawned >= waves && settled >= squad.ActiveCount)
                    {
                        break;
                    }
                }

                int attached = 0;
                for (int wave = 0; wave < waves; wave++)
                {
                    for (int index = 0; index < squad.boatsPerWave; index++)
                    {
                        int boatIndex = wave * squad.boatsPerWave + index;
                        if (boatIndex < squad.ActiveCount && everAlongside[boatIndex])
                        {
                            attachedPerWave[wave]++;
                            attached++;
                        }
                    }
                }

                attachTotal += attached;
                attachMin = Mathf.Min(attachMin, attached);
                attachMax = Mathf.Max(attachMax, attached);
                durationSum += elapsed;
                durationMin = Mathf.Min(durationMin, elapsed);
                durationMax = Mathf.Max(durationMax, elapsed);
            }

            Debug.Log($"[균형검증] {trials}판 평균 — 밀착 {attachTotal / (float)trials:F1}척 / " +
                      $"접근중격파 {squad.ActiveCount - attachTotal / (float)trials:F1}척 " +
                      $"(밀착 편차 {attachMin}~{attachMax}척)");
            Debug.Log($"[균형검증] 총 소요 시간 평균 {durationSum / trials:F1}초 " +
                      $"(편차 {durationMin:F0}~{durationMax:F0}초)");

            for (int wave = 0; wave < waves; wave++)
            {
                float rate = attachedPerWave[wave] / (float)(trials * squad.boatsPerWave);
                Debug.Log($"[균형검증] {wave + 1}파 밀착 성공률 {rate * 100f:F0}% " +
                          $"({attachedPerWave[wave]}/{trials * squad.boatsPerWave}척)");
            }

            var names = new[] { "좌현전", "좌현후", "우현전", "우현후" };
            var sectorNames = new[] { "좌현", "우현", "선미" };
            for (int sector = 0; sector < 3; sector++)
            {
                var parts = new System.Text.StringBuilder();
                int total = 0;
                for (int g = 0; g < team.guards.Count; g++) { total += shotsBySector[sector, g]; }

                for (int g = 0; g < team.guards.Count && g < names.Length; g++)
                {
                    parts.Append($"{names[g]} {shotsBySector[sector, g]}발  ");
                }

                Debug.Log($"[균형검증] {sectorNames[sector]} 파 대응 사격 — {parts}(합 {total}발)");
            }
        }

        /// <summary>전투 한 판을 끝까지 돌려 파별 밀착 성공률과 총 소요 시간을 낸다.</summary>
        private static void CheckFullEngagement(CombatShipController helm)
        {
            var team = Object.FindFirstObjectByType<SecurityTeam>();
            var squad = Object.FindFirstObjectByType<PirateSquad>();
            if (team == null || squad == null)
            {
                return;
            }

            ResetShip(helm);
            squad.sectorSeed = 1;
            squad.Spawn();
            team.randomSeed = 1;
            team.ResetTeam();

            var everAlongside = new bool[squad.ActiveCount];
            var destroyedAt = new float[squad.ActiveCount];
            for (int i = 0; i < destroyedAt.Length; i++) { destroyedAt[i] = -1f; }

            float elapsed = 0f;
            float firstKill = -1f;
            int destroyed = 0;

            while (destroyed < squad.ActiveCount && elapsed < GuardSeconds)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                team.Advance(FixedStep);
                elapsed += FixedStep;

                destroyed = 0;
                for (int i = 0; i < squad.ActiveCount; i++)
                {
                    PirateBoat boat = squad.boats[i];
                    if (boat.IsAlongside) { everAlongside[i] = true; }
                    if (boat.IsDestroyed)
                    {
                        destroyed++;
                        if (destroyedAt[i] < 0f)
                        {
                            destroyedAt[i] = elapsed;
                            if (firstKill < 0f) { firstKill = elapsed; }
                        }
                    }
                }
            }

            Debug.Log($"[사격검증] 전투 종료 — {destroyed}/{squad.ActiveCount}척 격파, 총 {elapsed:F1}초 / " +
                      $"첫 격파 {firstKill:F1}초 / 사격 {team.TotalShots}발 명중 {team.TotalHits}발 " +
                      $"(명중률 {(team.TotalShots > 0 ? team.TotalHits * 100f / team.TotalShots : 0f):F0}%)");

            for (int wave = 0; wave < squad.WaveCount; wave++)
            {
                int attached = 0;
                string times = "";
                for (int index = 0; index < squad.boatsPerWave; index++)
                {
                    int boatIndex = wave * squad.boatsPerWave + index;
                    if (boatIndex >= squad.ActiveCount) { continue; }
                    if (everAlongside[boatIndex]) { attached++; }
                    times += $"{destroyedAt[boatIndex]:F0}초 ";
                }

                Debug.Log($"[사격검증] {wave + 1}파 ({squad.SectorName(squad.SectorOrder[wave])}) — " +
                          $"밀착 성공 {attached}/{squad.boatsPerWave}척 / 격파 시각 {times}");
            }
        }

        /// <summary>
        /// 선회로 붙은 보트가 실제로 떨어져 나가는지, 몇 초가 걸리는지.
        /// 이게 성립해야 조타가 갈고리 대응 수단이 된다.
        /// </summary>
        private static void CheckDetach(CombatShipController helm)
        {
            var squad = Object.FindFirstObjectByType<PirateSquad>();
            var team = Object.FindFirstObjectByType<SecurityTeam>();
            if (squad == null || team == null)
            {
                return;
            }

            // 사격 없이 보트를 전부 붙여 놓은 뒤 선회만으로 무슨 일이 생기는지 본다.
            ResetShip(helm);
            squad.sectorSeed = 1;
            squad.Spawn();

            float settle = 0f;
            int attached = 0;
            while (attached < squad.ActiveCount && settle < GuardSeconds)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                settle += FixedStep;

                attached = 0;
                for (int i = 0; i < squad.ActiveCount; i++)
                {
                    if (squad.boats[i].IsAlongside) { attached++; }
                }
            }

            Debug.Log($"[선회검증] 준비 — {attached}/{squad.ActiveCount}척 밀착 ({settle:F0}초)");

            int portBefore = 0;
            int starboardBefore = 0;
            for (int i = 0; i < squad.ActiveCount; i++)
            {
                if (squad.boats[i].slotLocal.x < 0f) { portBefore++; } else { starboardBefore++; }
            }

            // 우현으로 최대 타각. 좌현에 붙은 보트가 벌어져야 한다.
            float startHeading = helm.transform.eulerAngles.y;
            helm.SetRudderInput(1f);

            float elapsed = 0f;
            float firstDetachAt = -1f;
            float firstDetachHeading = 0f;
            float maxHullDistance = 0f;

            // 끝 상태로 세면 안 된다 — 벌어졌던 보트가 다시 붙어 오므로, 60초 뒤에는
            // 전부 밀착으로 돌아와 있다. 갈고리가 끊기는 건 "한 번이라도 벌어졌는가"다.
            var everDetached = new bool[squad.ActiveCount];
            var everBeyondLimit = new bool[squad.ActiveCount];
            float limit = Object.FindFirstObjectByType<BoardingSystem>()?.hookMaxDistance ?? 0f;

            while (elapsed < 60f)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                elapsed += FixedStep;

                for (int i = 0; i < squad.ActiveCount; i++)
                {
                    PirateBoat boat = squad.boats[i];
                    float hullDistance = squad.DistanceToHull(boat.transform.position);
                    maxHullDistance = Mathf.Max(maxHullDistance, hullDistance);

                    if (hullDistance > limit) { everBeyondLimit[i] = true; }

                    if (!boat.IsAlongside)
                    {
                        everDetached[i] = true;

                        if (firstDetachAt < 0f)
                        {
                            firstDetachAt = elapsed;
                            firstDetachHeading =
                                Mathf.Abs(Mathf.DeltaAngle(startHeading, helm.transform.eulerAngles.y));
                        }
                    }
                }
            }

            int detached = 0;
            int beyondLimit = 0;
            for (int i = 0; i < squad.ActiveCount; i++)
            {
                if (everDetached[i]) { detached++; }
                if (everBeyondLimit[i]) { beyondLimit++; }
            }

            Debug.Log($"[선회검증] 우현 최대 타각 60초 — 한 번이라도 밀착이 풀린 보트 " +
                      $"{detached}/{squad.ActiveCount}척 / 갈고리 한계 {limit:F0} m를 넘긴 보트 " +
                      $"{beyondLimit}/{squad.ActiveCount}척 " +
                      $"(좌현 슬롯 {portBefore}척 · 우현 슬롯 {starboardBefore}척) / " +
                      $"선체까지 최대 {maxHullDistance:F0} m / " +
                      $"{(beyondLimit > 0 ? "통과" : "실패")}");
            Debug.Log($"[선회검증] 첫 이탈 {firstDetachAt:F1}초 / " +
                      $"그때까지 선회한 각도 {firstDetachHeading:F1}°");
        }

        /// <summary>최대 타각 유지 시 속도가 어디까지 떨어지고 회복에 얼마나 걸리는지.</summary>
        private static void CheckRudderDrag(CombatShipController helm)
        {
            ResetShip(helm);
            helm.SetRudderInput(1f);

            float elapsed = 0f;
            float floor = helm.maxSpeed * helm.fullRudderSpeedFactor;
            string samples = "";
            int nextSample = 10;

            while (helm.CurrentSpeed > floor + 0.01f && elapsed < GuardSeconds)
            {
                helm.Advance(FixedStep);
                elapsed += FixedStep;
                if (elapsed >= nextSample)
                {
                    samples += $"{nextSample}초 {helm.CurrentSpeed:F1} ({helm.TurnRate:F2}°/s) / ";
                    nextSample += 10;
                }
            }

            Debug.Log($"[선회검증] 최대 타각 감속 — {samples}바닥 {helm.CurrentSpeed:F2} m/s " +
                      $"(최고의 {helm.CurrentSpeed / helm.maxSpeed * 100f:F0}%) 도달 {elapsed:F1}초 / " +
                      $"그때 선회 {helm.TurnRate:F2}°/s / " +
                      $"{(Mathf.Abs(helm.CurrentSpeed - floor) < 0.05f ? "통과" : "실패")}");

            helm.SetRudderInput(0f);
            float recover = 0f;
            while (helm.CurrentSpeed < helm.maxSpeed - 0.01f && recover < GuardSeconds)
            {
                helm.Advance(FixedStep);
                recover += FixedStep;
            }

            Debug.Log($"[선회검증] 타 중앙 복귀 후 최고 속도 회복 {recover:F1}초 " +
                      $"(타가 중앙까지 오는 데 {helm.rudderTravelSeconds:F0}초 포함)");
        }

        /// <summary>
        /// 수동 조준 중 조종이 실제로 잠기는지, 그리고 밀착 보트를 얼마나 빨리 처리하는지.
        /// 들이받기를 지운 뒤로 밀착 보트를 없앨 수단은 이것뿐이라 값이 중요해졌다.
        /// </summary>
        private static void CheckManualAiming(CombatShipController helm)
        {
            // 조준·편대는 전투 HUD 안에 있어 항해 중에는 꺼져 있다.
            // 여기서는 Advance를 직접 돌려 재므로 켜짐 여부와 무관하다.
            var aiming = Object.FindFirstObjectByType<ManualAiming>(FindObjectsInactive.Include);
            var squad = Object.FindFirstObjectByType<PirateSquad>(FindObjectsInactive.Include);
            if (aiming == null || squad == null)
            {
                Debug.LogError("[수동검증] ManualAiming을 찾지 못했다.");
                return;
            }

            ResetShip(helm);
            aiming.ResetAiming();

            // 잠금 확인: 수동을 켜고 조타를 시도해도 타가 움직이지 않아야 한다.
            aiming.SetManual(true);
            helm.SetRudderInput(1f);
            for (int i = 0; i < 300; i++)
            {
                helm.Advance(FixedStep);
            }
            float rudderWhileLocked = helm.CurrentRudder;

            aiming.SetManual(false);
            helm.SetRudderInput(1f);
            for (int i = 0; i < 300; i++)
            {
                helm.Advance(FixedStep);
            }
            float rudderWhenFree = helm.CurrentRudder;

            Debug.Log($"[수동검증] 조종 잠금 — 수동 중 5초 조타 후 타각 {rudderWhileLocked:F2} / " +
                      $"수동 해제 후 5초 조타 타각 {rudderWhenFree:F2} / " +
                      $"{(Mathf.Abs(rudderWhileLocked) < 0.01f && rudderWhenFree > 0.9f ? "통과" : "실패")}");

            // 효율 비교: 같은 90초 동안 수동 사격만 했을 때 몇 척을 잡는지.
            ResetShip(helm);
            squad.sectorSeed = 1;
            squad.Spawn();
            aiming.ResetAiming();
            aiming.SetManual(true);

            var aimCamera = Object.FindFirstObjectByType<Camera>();
            var aimRig = Object.FindFirstObjectByType<CombatCameraRig>();

            float elapsed = 0f;
            int manualKills = 0;
            while (elapsed < 90f)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);

                // 플레이어가 마우스로 겨누는 것을 대신한다 — 가장 가까운 보트에 십자선을 올린다.
                aimRig?.Apply();
                aiming.AimViewport = NearestBoatViewport(aimCamera, squad, aiming.AimViewport);

                aiming.Advance(FixedStep, firePressed: true);
                elapsed += FixedStep;
            }

            for (int i = 0; i < squad.ActiveCount; i++)
            {
                if (squad.boats[i].IsDestroyed) { manualKills++; }
            }

            // 화면 중앙에 고정했을 때와 마우스로 겨눴을 때의 차이를 남긴다.
            aimRig?.Apply();
            float centerOffset = float.PositiveInfinity;
            foreach (PirateBoat boat in squad.AliveBoats)
            {
                Vector3 viewport = aimCamera.WorldToViewportPoint(boat.transform.position);
                if (viewport.z <= 0f) { continue; }
                centerOffset = Mathf.Min(centerOffset,
                    Vector2.Distance(new Vector2(viewport.x, viewport.y), new Vector2(0.5f, 0.5f)));
            }

            Debug.Log($"[수동검증] 십자선 — 조준 반경 {aiming.aimRadius:F2} / " +
                      $"화면 중앙 고정이면 가장 가까운 보트가 {centerOffset:F2} 떨어져 조준 불가 / " +
                      $"마우스로 옮기면 {(aiming.ShotsFired > 0 ? "조준 가능" : "여전히 불가")}");

            Debug.Log($"[수동검증] 수동 사격만 90초 — {aiming.ShotsFired}발 중 {aiming.ShotsHit}발 명중 " +
                      $"(명중률 {(aiming.ShotsFired > 0 ? aiming.ShotsHit * 100f / aiming.ShotsFired : 0f):F0}%) / " +
                      $"격파 {manualKills}척");
            Debug.Log($"[수동검증] 한 척 처리 시간 — 내구 {squad.boats[0].disableDamage}발 × 간격 " +
                      $"{aiming.fireInterval:F1}초 = 최소 {squad.boats[0].disableDamage * aiming.fireInterval:F0}초 / " +
                      $"갈고리 게이지 100까지 20초라 한 척에 매달리면 다른 갈고리를 놓친다");

            aiming.SetManual(false);
        }

        /// <summary>가장 가까운 보트의 화면 위치. 마우스 조준을 대신한다.</summary>
        private static Vector2 NearestBoatViewport(Camera camera, PirateSquad squad, Vector2 fallback)
        {
            if (camera == null)
            {
                return fallback;
            }

            float best = float.PositiveInfinity;
            Vector2 result = fallback;

            foreach (PirateBoat boat in squad.AliveBoats)
            {
                Vector3 viewport = camera.WorldToViewportPoint(boat.transform.position);
                if (viewport.z <= 0f)
                {
                    continue;
                }

                float distance = viewport.z;
                if (distance < best)
                {
                    best = distance;
                    result = new Vector2(viewport.x, viewport.y);
                }
            }

            return result;
        }

        private static void ResetShip(CombatShipController helm)
        {
            helm.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            helm.RestoreHull();
            helm.ResetToCruise();
        }
    }
}
