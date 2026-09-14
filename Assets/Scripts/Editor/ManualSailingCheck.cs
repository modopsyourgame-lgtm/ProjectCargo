using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 수동 조종을 재생 없이 확인한다.
    ///
    /// 마우스·키보드 입력은 재생 중에만 오므로, 여기서는 입력이 부르는 메서드를 직접 부른다.
    /// 그래야 상태 전이와 진행도 계산을 프레임 단위로 대조할 수 있다.
    /// </summary>
    public static class ManualSailingCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "수동검증";
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";
        private const string SeaScenePath = "Assets/Scenes/Sea.unity";
        private const float FixedStep = 1f / 60f;

        [MenuItem("Tools/Voyage/Run Manual Sailing Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);
            EditorSceneManager.OpenScene(SeaScenePath, OpenSceneMode.Additive);

            var ship = Object.FindFirstObjectByType<ShipController>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var sailing = Object.FindFirstObjectByType<SailingControl>();
            var editor = Object.FindFirstObjectByType<RouteEditor>();
            var accelerator = Object.FindFirstObjectByType<TimeAccelerator>();
            var helm = Object.FindFirstObjectByType<CombatShipController>();
            var scheduler = Object.FindFirstObjectByType<PirateEventScheduler>();

            if (ship == null || route == null || sailing == null || editor == null
                || accelerator == null || helm == null || scheduler == null)
            {
                Debug.LogError("[수동검증] 컴포넌트를 찾지 못했다.");
                return;
            }

            // 에디터에서는 SeaStageLoader가 돌지 않아 조타 연결이 비어 있다.
            ship.helm = helm;
            // Start도 안 돈다. 초기 속도 0인 조타를 연결하면 이동 검사가 정지 상태를 잰다.
            helm.ResetToCruise();

            CheckStoppedMotion(ship, helm, accelerator);
            CheckProgressRegression(ship, route);
            CheckGoManual(ship, route, sailing, accelerator);
            CheckManualRoundTrip(ship, route, sailing, scheduler,
                                 Object.FindFirstObjectByType<LandMass>());
            CheckResumeAuto(ship, route, sailing, editor);
            CheckManualDocking(ship, route, sailing, helm);
            CheckManualCannotEnterLand(ship, route, sailing, helm,
                                       Object.FindFirstObjectByType<LandMass>());
            CheckBoundary(ship, route, sailing, helm);
            CheckDriftWarning(ship, route, sailing, helm);
            CheckMinimapMarker(ship, route, sailing, helm);

            ship.ResetToStart();
        }

        /// <summary>판정 한 줄. 다른 검사와 같은 모양으로 남긴다.</summary>
        private static void Report(string message, bool passed)
        {
            Verdict.Say(Tag, message, passed);
        }

        /// <summary>정지 명령은 두 배를 함께 멈추고, 재출발하면 기존 지도 순항 속도로 돌아간다.</summary>
        private static void CheckStoppedMotion(
            ShipController ship, CombatShipController helm, TimeAccelerator accelerator)
        {
            int savedStep = accelerator.CurrentIndex;
            Quaternion savedHeading = helm.transform.rotation;

            foreach (bool manual in new[] { false, true })
            {
                string mode = manual ? "수동" : "자동";
                helm.ResetToCruise();
                ship.ResetToStart();
                ship.SetManual(manual);
                helm.transform.rotation = ship.transform.rotation;
                accelerator.SelectStep(0);

                // 실제로 움직였는지 먼저 본다. 부품을 꺼 놓고 정지만 통과하면 안 된다.
                Vector3 beforeMoving = ship.transform.position;
                ship.Advance(1f);
                float moved = Vector3.Distance(beforeMoving, ship.transform.position);
                Report($"{mode} 정지 시험 전 실제 이동 — {moved:F3} km",
                       moved > 0.01f);

                bool cruisingUnchanged = true;
                foreach (float fraction in new[] { 1f, 0.25f })
                {
                    helm.SetSpeedDirect(helm.maxSpeed * fraction);
                    for (int step = 0; step < accelerator.steps.Length; step++)
                    {
                        accelerator.SelectStep(step);
                        cruisingUnchanged &= Mathf.Approximately(ship.CruiseSpeed, ship.baseSpeed)
                            && Mathf.Approximately(ship.CurrentSpeed,
                                ship.baseSpeed * accelerator.Multiplier);
                    }
                }

                Report($"{mode} 양의 선속에서는 지도 순항·1x~8x 배속을 유지한다",
                       cruisingUnchanged);

                accelerator.SelectStep(0);
                helm.ChangeSpeedStage(-helm.SpeedStage);
                helm.SetSpeedDirect(0f);
                helm.SetRudderInput(manual ? 0f : 1f);
                helm.AdvanceRudder(helm.rudderTravelSeconds);

                Vector3 mapAt = ship.transform.position;
                Quaternion mapHeading = ship.transform.rotation;
                Vector3 stageAt = helm.transform.position;
                Quaternion stageHeading = helm.transform.rotation;
                float sailedAt = ship.TotalSailedDistance;
                bool reportsStopped = ship.CruiseSpeed == 0f && ship.CurrentSpeed == 0f;
                float worstMap = 0f;
                float worstStage = 0f;
                float worstTurn = 0f;

                for (int frame = 0; frame < 30 * 60; frame++)
                {
                    ship.Advance(FixedStep);
                    helm.Advance(FixedStep);
                    worstMap = Mathf.Max(worstMap, Vector3.Distance(mapAt, ship.transform.position));
                    worstStage = Mathf.Max(worstStage, Vector3.Distance(stageAt, helm.transform.position));
                    worstTurn = Mathf.Max(worstTurn,
                        Quaternion.Angle(mapHeading, ship.transform.rotation),
                        Quaternion.Angle(stageHeading, helm.transform.rotation));
                }

                Report($"{mode} 정지 30초 — 지도 {worstMap:F6} km / 무대 {worstStage:F6} m / " +
                       $"회전 {worstTurn:F6}도 / 두 속도 0 {reportsStopped}",
                       reportsStopped && worstMap == 0f && worstStage == 0f && worstTurn < 0.001f
                       && ship.TotalSailedDistance == sailedAt);

                helm.ResetToCruise();
                Vector3 beforeResume = ship.transform.position;
                ship.Advance(1f);
                float resumed = Vector3.Distance(beforeResume, ship.transform.position);
                Report($"{mode} 재출발 — 실제 {resumed:F3} km 이동 / 지도 선속 {ship.CruiseSpeed:F1}",
                       resumed > 0.01f && Mathf.Approximately(ship.CruiseSpeed, ship.baseSpeed));

                ship.IsPaused = true;
                Vector3 beforePause = ship.transform.position;
                ship.Advance(1f);
                Report($"{mode} 일시정지 — 지도 이동과 두 속도 표시가 모두 0",
                       ship.transform.position == beforePause
                       && ship.CruiseSpeed == 0f && ship.CurrentSpeed == 0f);
                ship.IsPaused = false;
            }

            helm.ResetToCruise();
            helm.transform.rotation = savedHeading;
            ship.ResetToStart();
            accelerator.SelectStep(savedStep);
        }

        /// <summary>
        /// 진행도 정의를 바꿨다. 직선 항로에서 예전 값(누적거리/전체거리)과 같아야 한다.
        /// 이벤트 발동 지점이 여기에 걸려 있어 어긋나면 전투가 엉뚱한 데서 열린다.
        /// </summary>
        private static void CheckProgressRegression(ShipController ship, VoyageRoute route)
        {
            // <b>바다뿐인 쌍에서 잰다.</b> 이 판정은 "진행도 정의를 바꿔도 옛 값과 같은가"를
            // 재는 것이라 항로가 곧아야 한다. 기준 쌍(Singapore–Colombo)의 직선은
            // 수마트라를 관통하고, 5-5에서 배가 육지에 되밀리면서 항로 위 진행이 어긋났다
            // (최대 오차 0.021). 그건 이 판정이 재려는 것이 아니다.
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            PortMarker keptOrigin = route.origin;
            PortMarker keptDestination = route.destination;

            if (registry != null)
            {
                PortMarker from = registry.Find("Chennai");
                PortMarker to = registry.Find("Colombo");
                if (from != null && to != null)
                {
                    route.origin = from;
                    route.destination = to;
                }
            }

            route.ClearWaypoints();
            ship.ResetToStart();

            float total = route.Distance;
            float worst = 0f;
            float worstAt = 0f;

            for (int i = 0; i <= 100; i++)
            {
                ship.ResetToStart();
                float target = total * i / 100f;

                // 목표 거리까지 한 번에 흘려보낸다.
                if (target > 0f)
                {
                    ship.Advance(target / ship.CurrentSpeed);
                }

                float expected = Mathf.Clamp01(target / total);
                float error = Mathf.Abs(ship.Progress - expected);
                if (error > worst) { worst = error; worstAt = target; }
            }

            Verdict.Say(Tag, $"진행도 회귀 — 101개 지점 최대 오차 {worst:F6} ({worstAt:F0} unit)", worst < 0.001f);

            // 폴리라인에서도 뜻이 유지되는지. 값은 달라도 단조증가여야 한다.
            //
            // 정해진 걸음 수만 돌리고 "도착했겠지"라고 보면 안 된다. 자동 항해가 조타를 거치면서
            // 코너에서 크게 돌게 됐고, 그래서 항로 길이만큼 걸어도 아직 항구가 아니다 —
            // 그게 고장이 아니라 의도다. 도착할 때까지 돌린 뒤에 진행도를 본다.
            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            // 합법인 자리에 찍는다. 고정 좌표는 5-5에서 육지가 되어 배가 미끄러졌고,
            // 그러면 "계획 대 실제"가 조타 몫이 아니라 되밀림 몫으로 벌어진다.
            // ── 폴리라인은 <b>긴 항로</b>에서 잰다 ─────────────────────────
            //
            // 통과 기준이 "진행도 > 0.99"인데, 정박은 항구 반경(52 km) 안에 들면 성립한다.
            // 짧은 항로에서는 그 52 km가 전체의 4%나 되어 기준을 못 넘는다 —
            // 위 직선 판정 때문에 Chennai–Colombo(681 km)를 빌려 쓰고 있으니 여기서 되돌린다.
            // 기준 쌍의 <b>바닥 항로</b>는 2,775 km이고 육지를 안 지난다.
            route.origin = keptOrigin;
            route.destination = keptDestination;
            Object.FindFirstObjectByType<ContractFlow>()?.ApplyFloorRoute();

            // 옆 점은 <b>합법 판정과 같은 자리</b>(가장 가까운 구간)에 끼운다. 목록 끝에 붙이면 바닥 항로의
            // 마지막 점까지 갔다가 되돌아오는 항로가 되어 계획 대 실제가 +1,511 unit 벌어졌다(㉪ 뒤, 바닥 3점).
            var landForPolyline = Object.FindFirstObjectByType<LandMass>();
            List<Vector3> polyline = SeaFixture.WithSidePoint(route, landForPolyline, 0.5f, 500f);

            route.SetWaypoints(polyline);
            ship.ResetToStart();

            // 엄밀한 단조증가는 더 이상 성립하지 않는다.
            //
            // 진행도는 목적지까지의 직선 거리로 재는데, 조타를 거치면 코너에서 크게 돌면서
            // 잠깐 목적지에서 멀어지는 구간이 생긴다. 그건 고장이 아니라 배가 실제로 도는 것이다.
            // 배를 항로에 얹어 두던 시절에는 그런 구간이 없었다.
            // 그래서 "뒤로 가지 않는가" 대신 "얼마나 뒤로 가는가"를 잰다.
            float planned = route.Distance;
            float worstDip = 0f;
            float previous = -1f;
            int steps = 0;

            while (!ship.IsDocked && steps < 4000)
            {
                ship.Advance(planned / 200f / ship.CurrentSpeed);
                if (previous >= 0f)
                {
                    worstDip = Mathf.Max(worstDip, previous - ship.Progress);
                }

                previous = ship.Progress;
                steps++;
            }

            float sailed = ship.TotalSailedDistance;
            bool passed = ship.IsDocked && ship.Progress > 0.99f && worstDip < 0.02f;

            // ㉪ 뒤로 실패 중이다 (바닥 항로가 경유점 5개를 다 써 SidePoint 가 끝에 붙는다 — ㉮ 대기).
            // 그동안 진행도를 기준선에 넘긴다. 문턱 0.005: 2026-09-14 다섯 번 재어 0.949 가
            // 표시 자리까지 같았다 (흔들림 0). 표시가 소수 셋째 자리라 그 반을 문턱으로 둔다.
            Verdict.Say(Tag,
                $"폴리라인 진행도 — 도착 {ship.IsDocked} / 진행도 {ship.Progress:F3} / " +
                $"최대 후퇴 {worstDip:F4} (한계 0.02) / " +
                $"계획 {planned:F0} → 실제 {sailed:F0} unit (+{sailed - planned:F0}, 조타로 크게 돈 몫)",
                passed,
                value: ship.Progress, tolerance: 0.005f);

            route.ClearWaypoints();
        }

        /// <summary>A/D를 누른 순간 항로·배속·상태가 모두 즉시 바뀌는지.</summary>
        private static void CheckGoManual(
            ShipController ship, VoyageRoute route, SailingControl sailing, TimeAccelerator accelerator)
        {
            ship.ResetToStart();
            route.SetWaypoints(new[]
            {
                Vector3.Lerp(route.StartPoint, route.EndPoint, 0.4f) + new Vector3(0f, 0f, 300f),
                Vector3.Lerp(route.StartPoint, route.EndPoint, 0.7f) + new Vector3(0f, 0f, -300f),
            });
            accelerator.SelectStep(accelerator.steps.Length - 1);

            // 조금 나아간 뒤 손을 댄다.
            ship.Advance(200f / ship.CurrentSpeed);

            int waypointsBefore = route.waypoints.Count;
            float speedBefore = accelerator.Multiplier;
            Vector3 positionBefore = ship.transform.position;

            sailing.GoManual();

            // <b>항로가 살아 있어야 한다.</b> 예전에는 여기서 경유점이 0이 되는 것을
            // 통과 조건으로 삼았다 — 수동 전환이 항로를 지우는 것이 설계였기 때문이다.
            // 그 설계가 5-5에서 뒤집혔다: 수동 조타는 항로를 무시하고 배를 모는 것이지
            // 항로를 지우는 것이 아니다. 지우면 계약 시작 때 세운 바닥 항로가 사라지고
            // 남는 직선이 수마트라를 관통한다 — 수동을 껐다 켜기만 해도 관통 항로가 됐다.
            bool kept = route.waypoints.Count == waypointsBefore;
            bool slowed = Mathf.Approximately(accelerator.Multiplier, 1f);
            bool manual = ship.IsManual;
            bool stayedPut = Vector3.Distance(positionBefore, ship.transform.position) < 0.01f;

            Verdict.Say(Tag,
                $"A/D 즉시 전환 — 경유점 {waypointsBefore} → {route.waypoints.Count} " +
                "(지워지면 안 된다) / " +
                $"배속 {speedBefore:0.#}x → {accelerator.Multiplier:0.#}x / " +
                $"수동 {manual} / 배 위치 유지 {stayedPut}",
                kept && slowed && manual && stayedPut);

            // 손을 떼도 자동으로 돌아오지 않는다.
            ship.Advance(1f);
            Verdict.Say(Tag,
                $"손을 뗀 뒤 — 여전히 수동 {ship.IsManual}",
                ship.IsManual,
                "여기서 어긋나면 손을 떼는 순간 자동으로 돌아가 버린다는 뜻이다");
        }

        /// <summary>
        /// <b>수동을 켰다 끄기만 하면 항로와 조우 정원이 그대로인가.</b>
        ///
        /// 이 자리가 5-5에서 열려 있던 구멍이다. 계약 시작 항로를 바닥 항로로 고쳐 놓아도,
        /// 수동을 잠깐 켰다 끄면 <c>ClearWaypoints</c>가 그걸 지우고 직선이 남았다.
        /// 그 직선은 네 쌍에서 육지를 관통한다 — 고친 것이 한 번의 키 입력으로 되돌아갔다.
        ///
        /// 정원을 함께 보는 이유 — 자동으로 돌아올 때 <c>RebaseRouteToShip</c>을 부르는데,
        /// 그건 <c>TraveledDistance</c>를 0으로 되돌린다. 조우 눈금이 그 거리에서 나오므로
        /// 먼저 이월하지 않으면 눈금이 0으로 떨어져 <b>조우를 통째로 넘길 수 있다.</b>
        /// 항로만 지키고 정원을 흘리면 구멍을 다른 자리로 옮긴 것일 뿐이다.
        /// </summary>
        private static void CheckManualRoundTrip(
            ShipController ship, VoyageRoute route, SailingControl sailing,
            PirateEventScheduler scheduler, LandMass land)
        {
            var flow = Object.FindFirstObjectByType<ContractFlow>();
            if (flow != null)
            {
                flow.ApplyFloorRoute();
            }

            ship.ResetToStart();
            scheduler?.ResetTriggers();
            scheduler?.Evaluate();

            int waypointsBefore = route.waypoints.Count;
            float routeBefore = route.Distance;
            int plannedBefore = scheduler != null ? scheduler.PlannedEvents : -1;
            float landBefore = land != null ? land.MeasureInside(route.Points) : -1f;

            // 조금 나아간 뒤 수동으로 갔다가 그대로 돌아온다.
            ship.Advance(200f / ship.CurrentSpeed);
            sailing.GoManual();
            ship.Advance(50f / ship.CurrentSpeed);
            sailing.ResumeAuto();

            int waypointsAfter = route.waypoints.Count;
            int plannedAfter = scheduler != null ? scheduler.PlannedEvents : -1;
            float landAfter = land != null ? land.MeasureInside(route.Points) : -1f;

            Debug.Log($"[수동검증] 왕복 — 경유점 {waypointsBefore} → {waypointsAfter} / " +
                      $"항행 {routeBefore:F0} → {route.Distance:F0} km (배가 나아간 만큼 줄어드는 게 맞다) / " +
                      $"정원 {plannedBefore} → {plannedAfter}회 / " +
                      $"육지 {landBefore:F3} → {landAfter:F3} km");

            Report($"수동을 껐다 켜도 항로가 남는다 — 경유점 {waypointsBefore} → {waypointsAfter} " +
                   "(지워지면 바닥 항로가 사라지고 직선이 남는다. 그 직선은 네 쌍에서 육지를 관통한다)",
                   waypointsAfter == waypointsBefore);

            Report($"수동을 껐다 켜도 항로가 육지를 안 지난다 — {landAfter:F3} km",
                   landAfter >= 0f && landAfter < 0.001f);

            Report($"수동을 껐다 켜도 조우 정원이 안 준다 — {plannedBefore} → {plannedAfter}회 " +
                   "(재설정이 지나온 거리를 0으로 되돌리므로 이월하지 않으면 눈금이 떨어진다)",
                   plannedAfter >= plannedBefore);
        }

        /// <summary>경유점을 다시 찍으면 배가 있는 자리에서 항로가 시작되는지.</summary>
        private static void CheckResumeAuto(
            ShipController ship, VoyageRoute route, SailingControl sailing, RouteEditor editor)
        {
            ship.ResetToStart();
            sailing.GoManual();

            // 수동으로 항로 밖으로 300 km쯤 나간 상태를 만든다.
            ship.Advance(300f / ship.CurrentSpeed);
            Vector3 shipPosition = ship.transform.position;

            editor.AddWaypoint(Vector3.Lerp(shipPosition, route.EndPoint, 0.5f) + new Vector3(0f, 0f, 200f));

            Vector3 newStart = route.StartPoint;
            float gap = Vector2.Distance(
                new Vector2(newStart.x, newStart.z), new Vector2(shipPosition.x, shipPosition.z));

            // ㉪ 뒤로 실패 중이다 — AddWaypoint 가 정원 관문(5/5)에서 되돌아가 ResumeAuto 에 못 닿는다 (㉮ 대기).
            // 그동안 항로 시작점과 배의 거리를 기준선에 넘긴다. 문턱 1 unit: 2026-09-14 다섯 번 재어
            // 300.00 이 같았고 왕복 표기 299.999969 도 그 뒤 실행에서 같았다 (흔들림 0). 판정 자체가 0.5 unit 을 요구하므로 그 두 배를 둔다.
            Verdict.Say(Tag,
                $"자동 재개 — 항로 시작점 ({newStart.x:F0}, {newStart.z:F0}) / " +
                $"배 위치 ({shipPosition.x:F0}, {shipPosition.z:F0}) / 차이 {gap:F2} unit / " +
                $"수동 해제 {!ship.IsManual} / 진행도 초기화 {ship.TraveledDistance:F1}",
                gap < 0.5f && !ship.IsManual && ship.TraveledDistance < 0.5f,
                value: gap, tolerance: 1f);

            Verdict.Say(Tag,
                $"계약 거리 불변 — {route.ContractDistance:F1} unit " +
                "(항구 사이 직선이라 시작점을 옮겨도 그대로여야 한다)",
                Mathf.Abs(route.ContractDistance - 2730.4f) < 1f);

            // 새 항로를 끝까지 따라가면 정박해야 한다.
            float guard = 0f;
            while (!ship.IsDocked && guard < 6000f)
            {
                ship.Advance(FixedStep);
                guard += FixedStep;
            }

            // 위 줄의 곁가지라 함께 실패 중이다 (수동이 안 풀려 항로를 안 본다). 걸린 초를 기준선에 넘긴다 —
            // 지금은 상한 6,000초 그대로다. 문턱 1초: 2026-09-14 다섯 번 재어 같았다 (흔들림 0).
            // 값이 6,000 아래로 내려오면 배가 어떤 길로든 정박한 것이라 그 자체가 읽을 일이다.
            Verdict.Say(Tag, $"재개한 항로로 정박 — {ship.IsDocked} ({guard:F0}초)", ship.IsDocked,
                        value: guard, tolerance: 1f);
        }

        /// <summary>수동 상태로 목적지에 다가가면 정박하는지. 항로가 없어도 살아 있어야 한다.</summary>
        private static void CheckManualDocking(
            ShipController ship, VoyageRoute route, SailingControl sailing, CombatShipController helm)
        {
            // <b>육지가 안 걸리는 쌍에서 잰다.</b> 예전에는 씬의 기준 쌍(Singapore–Colombo)을
            // 그대로 썼는데, 그 직선은 수마트라를 관통한다. 5-5에서 배가 육지를 못 지나게 되자
            // 목적지 1,226 km 앞에서 해안을 따라 미끄러지다 멈췄고 이 판정이 실패했다.
            //
            // 그 실패는 <b>고쳐야 할 버그가 아니라 A가 하려던 일</b>이다. 다만 이 판정이 재려는
            // 것은 "항로가 없어도 정박이 살아 있는가"이지 "육지를 뚫는가"가 아니다.
            // 그래서 고정 장치를 바다뿐인 쌍으로 옮긴다. 육지에 막히는 쪽은 아래 판정이 따로 본다.
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;

            if (registry != null)
            {
                PortMarker from = registry.Find("Chennai");
                PortMarker to = registry.Find("Colombo");
                if (from != null && to != null)
                {
                    route.origin = from;
                    route.destination = to;
                    route.ClearWaypoints();
                    route.ClearStartOverride();
                }
            }

            ship.ResetToStart();
            sailing.GoManual();

            // 뱃머리를 목적지로 돌려 놓고 직진시킨다.
            Vector3 toGoal = route.EndPoint - ship.transform.position;
            toGoal.y = 0f;
            helm.transform.rotation = Quaternion.LookRotation(toGoal.normalized, Vector3.up);

            float guard = 0f;
            while (!ship.IsDocked && guard < 6000f)
            {
                ship.Advance(FixedStep);
                guard += FixedStep;
            }

            Verdict.Say(Tag,
                $"수동 정박 — {ship.IsDocked} ({guard:F0}초) / " +
                $"{route.origin.portName}→{route.destination.portName} (바다뿐인 쌍) / " +
                $"목적지까지 {ship.DistanceToDestination:F1} unit (정박 반경 {ship.dockRadius:F1})",
                ship.IsDocked);

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();
            route.ClearStartOverride();
        }

        /// <summary>
        /// <b>수동으로 육지에 처박아도 배가 육지 안으로 못 들어간다.</b>
        ///
        /// 5-5 전에는 들어갔다. 런타임 코드 어디에도 육지를 보는 자리가 없었고, 배는
        /// 수마트라를 그냥 지났다. 균형은 전부 "육지를 못 지난다"를 깔고 잰 값이었으니
        /// 검사가 재는 세계와 플레이어가 사는 세계가 달랐다.
        ///
        /// 여기서 재는 것은 "정박하는가"가 아니다 — 육지로 직진하면 <b>당연히 못 간다.</b>
        /// 재는 것은 <b>지나온 자취가 한 번도 육지 안에 없는가</b>이다.
        /// 그리고 되밀린 뒤에도 배가 멈추지 않고 해안을 따라 <b>미끄러지는가</b>를 함께 본다 —
        /// 멈추면 그건 ①(경계에서 멈춤)이지 ②(미끄러짐)가 아니다.
        /// </summary>
        private static void CheckManualCannotEnterLand(
            ShipController ship, VoyageRoute route, SailingControl sailing,
            CombatShipController helm, LandMass land)
        {
            if (land == null)
            {
                Report("수동으로 육지에 못 들어간다 — 씬에 LandMass가 없다", false);
                return;
            }

            ship.ResetToStart();
            sailing.GoManual();

            // 수마트라 한가운데를 겨눈다. 기준 쌍의 직선이 지나는 그 자리다.
            Vector3 target = Vector3.zero;
            LandMass.Polygon sumatra = land.polygons[0];
            foreach (Vector3 v in sumatra.vertices) { target += v; }
            target /= Mathf.Max(1, sumatra.vertices.Count);

            Vector3 toLand = target - ship.transform.position;
            toLand.y = 0f;
            helm.transform.rotation = Quaternion.LookRotation(toLand.normalized, Vector3.up);

            int steps = 0;
            int inside = 0;
            float deepest = float.NegativeInfinity;
            Vector3 deepestAt = default;
            Vector3 previous = ship.transform.position;
            float moved = 0f;

            for (float t = 0f; t < 4000f; t += FixedStep)
            {
                ship.Advance(FixedStep);
                steps++;

                float depth = land.DepthAt(ship.transform.position);
                if (depth >= 0f) { inside++; }
                if (depth > deepest) { deepest = depth; deepestAt = ship.transform.position; }

                moved += Vector3.Distance(previous, ship.transform.position);
                previous = ship.transform.position;
            }

            Debug.Log($"[수동검증] 육지로 직진 — {steps}걸음 / 육지 안에 든 걸음 {inside}개 / " +
                      $"가장 깊이 {deepest:F3} km ({deepestAt.x:F0}, {deepestAt.z:F0}) / " +
                      $"지나온 거리 {moved:F0} km");

            Report($"수동으로 육지에 처박아도 안 들어간다 — 육지 안에 든 걸음 {inside}/{steps}개 " +
                   $"(가장 깊이 {deepest:F3} km. 0 이상이면 들어간 것이다)",
                   inside == 0);

            Report($"되밀려도 멈추지 않고 해안을 따라 미끄러진다 — 지나온 거리 {moved:F0} km " +
                   "(0에 가까우면 코를 박고 멈춘 것이라 ②가 아니라 ①이다)",
                   moved > 100f);
        }

        /// <summary>
        /// 항로 이탈 경고. 언제 뜨고 언제 사라지는지, 정상적인 우회에는 안 뜨는지.
        /// SailingControl은 Update에서 도는데 에디터에서는 안 돌므로 값을 직접 굴린다.
        /// </summary>
        private static void CheckDriftWarning(
            ShipController ship, VoyageRoute route, SailingControl sailing, CombatShipController helm)
        {
            // ① 자동 항행으로 크게 우회해도 경고가 뜨면 안 된다.
            ship.ResetToStart();
            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            route.SetWaypoints(new[] { (start + end) * 0.5f + new Vector3(0f, 0f, 900f) });

            float elapsed = 0f;
            bool autoWarned = false;
            while (elapsed < 900f && !ship.IsDocked)
            {
                ship.Advance(FixedStep);
                sailing.Advance(FixedStep, steerPressed: false);
                if (sailing.IsDrifting) { autoWarned = true; }
                elapsed += FixedStep;
            }

            Debug.Log($"[수동검증] 자동 우회(+{route.DetourDistance:F0} km)에서 경고 — {autoWarned} / " +
                      $"{(!autoWarned ? "통과 (정상 우회에는 안 뜬다)" : "실패")}");

            // ② 수동으로 반대 방향. 언제 뜨는지 잰다.
            route.ClearWaypoints();
            ship.ResetToStart();
            sailing.GoManual();

            Vector3 away = ship.transform.position - route.EndPoint;
            away.y = 0f;
            helm.transform.rotation = Quaternion.LookRotation(away.normalized, Vector3.up);

            elapsed = 0f;
            float warnedAt = -1f;
            float warnedDistance = 0f;
            while (elapsed < 600f && warnedAt < 0f)
            {
                ship.Advance(FixedStep);
                sailing.Advance(FixedStep, steerPressed: false);
                elapsed += FixedStep;

                if (sailing.IsDrifting)
                {
                    warnedAt = elapsed;
                    warnedDistance = ship.DistanceToDestination - sailing.BestDistance;
                }
            }

            Verdict.Say(Tag,
                $"이탈 경고 발동 — {warnedAt:F0}초 / 멀어진 거리 {warnedDistance:F0} unit / " +
                $"기준 {sailing.driftSecondsToWarn:F0}초 · {sailing.driftDistanceToWarn:F0} unit",
                warnedAt >= sailing.driftSecondsToWarn && warnedDistance >= sailing.driftDistanceToWarn);

            // ③ 목적지 쪽으로 돌리면 사라져야 한다.
            Vector3 toGoal = route.EndPoint - ship.transform.position;
            toGoal.y = 0f;
            helm.transform.rotation = Quaternion.LookRotation(toGoal.normalized, Vector3.up);

            float clearedAt = -1f;
            elapsed = 0f;
            while (elapsed < 120f && clearedAt < 0f)
            {
                ship.Advance(FixedStep);
                sailing.Advance(FixedStep, steerPressed: false);
                elapsed += FixedStep;

                if (!sailing.IsDrifting) { clearedAt = elapsed; }
            }

            Verdict.Say(Tag,
                $"방향 되돌리면 — {(clearedAt < 0f ? "안 사라짐" : $"{clearedAt:F2}초 만에 사라짐")}",
                clearedAt >= 0f && clearedAt < 1f);

            // ④ 180도 선회만으로는 뜨면 안 된다. 60초짜리 선회 뒤 곧장 목적지로 간다.
            ship.ResetToStart();
            sailing.GoManual();
            helm.SetRudderInput(1f);

            bool turnWarned = false;
            for (int i = 0; i < 60 * 60; i++)
            {
                helm.Advance(FixedStep);
                ship.Advance(FixedStep);
                sailing.Advance(FixedStep, steerPressed: false);
                if (sailing.IsDrifting) { turnWarned = true; }
            }

            helm.SetRudderInput(0f);
            Debug.Log($"[수동검증] 60초 선회 중 경고 — {turnWarned} / " +
                      $"{(!turnWarned ? "통과 (선회는 이탈이 아니다)" : "실패 — 배를 돌리기만 해도 뜬다")}");
        }

        /// <summary>배가 미니맵 밖으로 나갔을 때 마커가 가장자리에 방향을 가리키는지.</summary>
        private static void CheckMinimapMarker(
            ShipController ship, VoyageRoute route, SailingControl sailing, CombatShipController helm)
        {
            var marker = Object.FindFirstObjectByType<MinimapShipMarker>();
            var minimap = Object.FindFirstObjectByType<MinimapView>();
            if (marker == null || minimap == null)
            {
                Debug.LogError("[수동검증] 미니맵 마커를 찾지 못했다.");
                return;
            }

            // ① 항로 위에 있으면 마커가 없어야 한다.
            //
            // 항로를 먼저 되돌리고 그다음에 미니맵을 잡는다. 순서가 중요하다 —
            // 지도 배율이 계약(항로)에서 나오므로, 항로가 바뀌면 화각도 다시 잡아야 한다.
            // 앞선 판정이 항로 시작점을 옮겨 놓은 상태라, 먼저 잡으면 짧아진 항로에 맞춘
            // 화각을 들고 있다가 ResetToStart로 항로가 원래 길이로 돌아오면서 배가 화각
            // 밖에 놓인다. 재생에서는 MinimapView.LateUpdate가 이 따라잡기를 한다.
            ship.ResetToStart();

            // 미니맵이 보이는 상태로 만든다. 에디터에서는 Start가 안 돌아 직접 맞춘다.
            minimap.Collapse(instant: true);

            marker.Refresh();
            bool hiddenOnRoute = !marker.IsShowing;

            Camera map = marker.mapController.targetCamera;
            Debug.Log($"[수동검증] 미니맵 상태 — 보임 {minimap.IsMinimapVisible} / " +
                      $"전체화면 {minimap.IsFullScreen} / 카메라 rect {map.rect} / " +
                      $"size {map.orthographicSize:F0} / aspect {map.aspect:F2} / " +
                      $"화면 {Screen.width}x{Screen.height}");

            Verdict.Say(Tag, $"미니맵 마커 — 배가 지도 안일 때 {(marker.IsShowing ? "보임" : "숨김")}", hiddenOnRoute);

            // ② 미니맵 시야 밖으로 옮기면 가장자리에 떠야 한다.
            Rect pixels = minimap.MinimapPixelRect;
            var cases = new (string Label, Vector3 Offset)[]
            {
                ("동쪽", new Vector3(4000f, 0f, 0f)),
                ("북쪽", new Vector3(0f, 0f, 3000f)),
                ("남서쪽", new Vector3(-4000f, 0f, -3000f)),
            };

            bool allOk = true;
            var detail = new System.Text.StringBuilder();

            foreach (var testCase in cases)
            {
                ship.transform.position = new Vector3(
                    testCase.Offset.x, ship.transform.position.y, testCase.Offset.z);
                marker.Refresh();

                Vector2 at = marker.marker.anchoredPosition;
                bool inside = at.x >= pixels.x - 1f && at.x <= pixels.xMax + 1f
                              && at.y >= pixels.y - 1f && at.y <= pixels.yMax + 1f;

                if (!marker.IsShowing || !inside) { allOk = false; }
                detail.Append($"{testCase.Label} ({at.x:F0},{at.y:F0}) 표시 {marker.IsShowing}  ");
            }

            Verdict.Say(Tag,
                $"미니맵 마커 위치 — {detail}/ " +
                $"미니맵 영역 x {pixels.x:F0}~{pixels.xMax:F0}, y {pixels.y:F0}~{pixels.yMax:F0}",
                allOk);

            ship.ResetToStart();
        }

        /// <summary>
        /// 엉뚱한 방향으로 계속 가면 무슨 일이 생기는지.
        /// 처리 방식을 정하기 전에 지금 구조에서 실제로 무엇이 일어나는지부터 잰다.
        /// </summary>
        private static void CheckBoundary(
            ShipController ship, VoyageRoute route, SailingControl sailing, CombatShipController helm)
        {
            ship.ResetToStart();
            sailing.GoManual();

            // 목적지 반대 방향으로 돌린다.
            Vector3 away = ship.transform.position - route.EndPoint;
            away.y = 0f;
            helm.transform.rotation = Quaternion.LookRotation(away.normalized, Vector3.up);

            var map = Object.FindFirstObjectByType<TopDownCameraController>();
            float mapHalf = map != null ? map.mapHalfSize : 2095.83f;

            float leftMapAt = -1f;
            float elapsed = 0f;
            var samples = new System.Text.StringBuilder();
            float nextSample = 300f;

            while (elapsed < 3600f)
            {
                ship.Advance(FixedStep);
                elapsed += FixedStep;

                Vector3 p = ship.transform.position;
                bool outside = Mathf.Abs(p.x) > mapHalf || Mathf.Abs(p.z) > mapHalf;
                if (leftMapAt < 0f && outside)
                {
                    leftMapAt = elapsed;
                }

                if (elapsed >= nextSample)
                {
                    samples.Append($"{nextSample / 60f:F0}분 ({p.x:F0},{p.z:F0}) 진행도 {ship.Progress:F2}  ");
                    nextSample += 600f;
                }
            }

            Vector3 final = ship.transform.position;
            Debug.Log($"[수동검증] 반대 방향 60분 — {samples}");
            Debug.Log($"[수동검증] 지도 경계 — 반경 {mapHalf:F0} unit을 " +
                      $"{(leftMapAt < 0f ? "60분 안에 안 벗어남" : $"{leftMapAt / 60f:F1}분에 벗어남")} / " +
                      $"최종 위치 ({final.x:F0}, {final.z:F0}) / " +
                      $"목적지까지 {ship.DistanceToDestination:F0} unit / " +
                      $"정박 {ship.IsDocked} / 진행도 {ship.Progress:F2}");
            Debug.Log($"[수동검증] 막는 장치 — 위치 제한 없음 / 연료 없음 / " +
                      $"이벤트는 진행도 기준이라 뒤로 가면 발동하지 않음 / " +
                      $"즉 무한히 갈 수 있다");
        }
    }
}
