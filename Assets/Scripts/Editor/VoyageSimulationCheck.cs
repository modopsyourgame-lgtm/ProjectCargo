using System.Collections.Generic;
using System.Linq;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// Voyage 씬의 이동 로직을 재생 없이 끝까지 돌려 확인한다.
    /// 사람이 화면을 보고 판단할 수 없는 항목(도착 시각, 최종 좌표, HUD 서식, 점선 위상)을 여기서 검증한다.
    /// </summary>
    public static class VoyageSimulationCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "시뮬";
        private const string ScenePath = "Assets/Scenes/Voyage.unity";
        private const float FixedStep = 1f / 60f;
        // 1x 완주가 2709초라 넉넉히 잡는다. 1/60초 스텝이라도 반복 자체는 순식간이다.
        private const float GuardSeconds = 4000f;

        /// <summary>
        /// 배치모드 진입점. Voyage 씬을 열고 재생 모드로 들어간다.
        /// 전투 씬의 Additive 로드·언로드는 재생 중에만 일어나므로 여기서만 확인할 수 있다.
        /// 실제 검증과 종료는 CombatRuntimeCheck가 맡는다(-quit 없이 실행할 것).
        /// </summary>
        public static void RunPlayModeCheck()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            EditorApplication.EnterPlaymode();
        }

        [MenuItem("Tools/Voyage/Run Voyage Simulation Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            var ship = Object.FindFirstObjectByType<ShipController>();
            var accelerator = Object.FindFirstObjectByType<TimeAccelerator>();
            var hud = Object.FindFirstObjectByType<VoyageHud>();
            var renderer = Object.FindFirstObjectByType<RouteRenderer>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();

            if (ship == null || accelerator == null || hud == null || renderer == null || route == null)
            {
                Debug.LogError("[시뮬] 씬에서 필요한 컴포넌트를 찾지 못했다.");
                return;
            }

            CheckHudLayout();
            CheckCameraControl();
            CheckEventHook(accelerator);
            CheckCombatFlow(ship, accelerator, route);
            // <b>바닥 항로에서 잰다.</b> 이 판정은 "배속대로 정확히 도착하는가"를 재는데,
            // 기준 쌍의 직선은 수마트라를 관통한다. 5-5에서 배가 육지에 되밀리게 되자
            // 항로를 벗어나 미끄러져 도착 좌표가 254 unit 어긋났다 — 그건 배속 문제가 아니라
            // 갈 수 없는 항로 위에서 잰 것이었다. 계약이 시작될 때 서는 항로에서 잰다.
            Object.FindFirstObjectByType<ContractFlow>()?.ApplyFloorRoute();

            CheckArrival(ship, accelerator, route, 0, 1f);
            CheckArrival(ship, accelerator, route, 3, 8f);
            CheckHudText(ship, accelerator, hud, route);
            CheckRouteGeometry(renderer, route);
            CheckDashPhaseStability(renderer, route);
        }

        /// <summary>
        /// 1600x900 화면을 가정하고 HUD 요소와 월드 이름표가 화면에서 겹치는지 계산한다.
        /// 캡처 이미지는 Overlay 캔버스를 카메라 모드로 바꿔 찍은 것이라 HUD 위치가 실제와 달라,
        /// 겹침 판단은 좌표로 해야 정확하다.
        /// </summary>
        private static void CheckHudLayout()
        {
            const float screenWidth = 1600f;
            const float screenHeight = 900f;

            var camera = Object.FindFirstObjectByType<Camera>();
            var hud = Object.FindFirstObjectByType<VoyageHud>();
            if (camera == null || hud == null)
            {
                return;
            }

            var panelRect = hud.bodyText.rectTransform.parent as RectTransform;
            if (panelRect == null)
            {
                Debug.LogError("[시뮬] HUD 패널을 찾지 못했다.");
                return;
            }

            // ContentSizeFitter가 적용된 크기를 읽으려면 레이아웃을 먼저 강제로 계산해야 한다.
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);

            float panelLeft = panelRect.anchoredPosition.x;
            float panelTop = -panelRect.anchoredPosition.y;
            float panelRight = panelLeft + panelRect.rect.width;
            float panelBottom = panelTop + panelRect.rect.height;
            Debug.Log($"[시뮬] HUD 패널 x {panelLeft:F0}~{panelRight:F0} / y {panelTop:F0}~{panelBottom:F0} " +
                      $"(화면 좌상단 기준) / 배속 글자 크기 {hud.speedMultiplierText.fontSize:F0}px");

            float halfHeight = camera.orthographicSize;
            float halfWidth = halfHeight * screenWidth / screenHeight;
            Vector3 center = camera.transform.position;

            foreach (TMPro.TextMeshPro label in Object.FindObjectsByType<TMPro.TextMeshPro>(FindObjectsSortMode.None))
            {
                label.ForceMeshUpdate();
                Bounds bounds = label.textBounds;
                Vector3 world = label.transform.TransformPoint(bounds.center);
                float widthPixels = bounds.size.x / (2f * halfWidth) * screenWidth;
                float heightPixels = bounds.size.y / (2f * halfHeight) * screenHeight;

                float centerX = (world.x - (center.x - halfWidth)) / (2f * halfWidth) * screenWidth;
                float centerY = (1f - (world.z - (center.z - halfHeight)) / (2f * halfHeight)) * screenHeight;

                float left = centerX - widthPixels * 0.5f;
                float right = centerX + widthPixels * 0.5f;
                float top = centerY - heightPixels * 0.5f;
                float bottom = centerY + heightPixels * 0.5f;

                bool overlaps = left < panelRight && right > panelLeft
                                && top < panelBottom && bottom > panelTop;

                Debug.Log($"[시뮬] 이름표 '{label.text}' 화면 x {left:F0}~{right:F0} / y {top:F0}~{bottom:F0} / " +
                          $"HUD 패널과 겹침: {(overlaps ? "예" : "아니오")}");
            }
        }

        /// <summary>
        /// 2-1 전환 골격 검증. 항해를 돌리면서 지정 진행도에서 전투가 열리고,
        /// 전투 중에는 항로가 멈추고, 끝나면 진행도를 그대로 이어받는지 확인한다.
        /// 씬 로드는 재생 중에만 되므로 여기서는 상태 전이만 본다(instantTransitions = true).
        /// </summary>
        private static void CheckCombatFlow(ShipController ship, TimeAccelerator accelerator, VoyageRoute route)
        {
            var session = Object.FindFirstObjectByType<CombatSession>();
            var scheduler = Object.FindFirstObjectByType<PirateEventScheduler>();
            if (session == null || scheduler == null)
            {
                Debug.LogError("[시뮬] CombatSession 또는 PirateEventScheduler를 찾지 못했다.");
                return;
            }

            bool originalLoadFlag = session.instantTransitions;
            session.instantTransitions = true;

            accelerator.SelectStep(3);
            ship.ResetToStart();
            scheduler.ResetTriggers();

            var firedAtProgress = new List<float>();
            var pausedDistances = new List<float>();
            float guard = 0f;
            int combatsSeen = 0;

            while (!ship.IsDocked && guard < GuardSeconds)
            {
                scheduler.Evaluate();

                if (session.Phase == VoyagePhase.Combat)
                {
                    combatsSeen++;
                    // 발동 지점과 <b>같은 눈금</b>으로 적어야 한다. 항로 거리 몫으로 적으면
                    // 구역이 항로에 고르게 안 깔린 순간부터 기대값과 어긋난다 —
                    // 5-5에서 눈금을 "지나온 위험의 몫"으로 옮겼기 때문이다.
                    firedAtProgress.Add(scheduler.EncounterMeter());

                    // 전투가 열린 동안 항해가 정말 멈추는지 확인한다. 30초치를 흘려 본다.
                    float before = ship.TraveledDistance;
                    for (int i = 0; i < 1800; i++)
                    {
                        ship.Advance(FixedStep);
                    }
                    pausedDistances.Add(Mathf.Abs(ship.TraveledDistance - before));

                    session.EndCombat("검증 종료");
                    continue;
                }

                ship.Advance(FixedStep);
                guard += FixedStep;
            }

            string progressText = string.Join(", ", firedAtProgress.Select(p => $"위험 {p * 100f:F1}%"));
            string driftText = string.Join(", ", pausedDistances.Select(d => $"{d:F4}"));

            bool countOk = combatsSeen == scheduler.triggerProgress.Length;
            bool pauseOk = pausedDistances.All(d => d < 0.0001f);
            bool progressOk = firedAtProgress.Count == scheduler.triggerProgress.Length
                              && firedAtProgress.Select((p, i) => Mathf.Abs(p - scheduler.triggerProgress[i]))
                                                .All(diff => diff < 0.001f);

            Verdict.Say(Tag,
                $"전투 발동 {combatsSeen}회 (기대 {scheduler.triggerProgress.Length}회) / " +
                $"발동 자리 {progressText}",
                countOk && progressOk);
            Verdict.Say(Tag, $"전투 중 항해 정지 — 30초 흘린 뒤 진행도 변화 {driftText} unit", pauseOk);
            Verdict.Say(Tag,
                $"전투 종료 후 상태 — Phase {session.Phase} / 시작 {session.CombatsStarted}회 / " +
                $"종료 {session.CombatsFinished}회 / 배 정지 플래그 {ship.IsPaused}",
                session.Phase == VoyagePhase.Sailing && !ship.IsPaused && session.CombatsStarted == session.CombatsFinished);
            Verdict.Say(Tag,
                $"정박 도달 {ship.IsDocked} / 최종 진행도 {ship.TraveledDistance:F1} unit " +
                $"(항로 {route.Distance:F1})",
                ship.IsDocked);

            // 중복 진입이 막히는지 확인한다.
            session.BeginCombat("중복 진입 검증");
            VoyagePhase afterFirst = session.Phase;
            session.BeginCombat("중복 진입 검증 2회차");
            Verdict.Say(Tag,
                $"중복 진입 차단 — 1회차 후 {afterFirst} / 2회차 후 {session.Phase} / " +
                $"시작 횟수 {session.CombatsStarted}",
                session.CombatsStarted == scheduler.triggerProgress.Length + 1);
            session.EndCombat("정리");

            session.instantTransitions = originalLoadFlag;
        }

        /// <summary>
        /// 이벤트가 나면 배속이 1x로 되돌아오는지 확인한다.
        /// 아직 이벤트 시스템이 없으므로 허브를 직접 호출해 연결만 검증한다.
        /// </summary>
        private static void CheckEventHook(TimeAccelerator accelerator)
        {
            var hub = Object.FindFirstObjectByType<VoyageEventHub>();
            if (hub == null || hub.timeAccelerator == null)
            {
                Debug.LogError("[시뮬] 이벤트 허브가 연결되지 않았다.");
                return;
            }

            accelerator.SelectStep(3);
            float before = accelerator.Multiplier;

            hub.RaiseEvent("훅 검증");
            float after = accelerator.Multiplier;

            Verdict.Say(Tag, $"이벤트 훅 — {before:0.#}x → {after:0.#}x", Mathf.Approximately(after, 1f));
        }

        /// <summary>
        /// 커서 기준 줌·패닝·경계 클램프·F 리셋을 좌표로 확인한다.
        /// 재생 없이 돌리기 위해 화면 픽셀 대신 뷰포트 비율 API를 직접 호출한다.
        /// </summary>
        private static void CheckCameraControl()
        {
            var controller = Object.FindFirstObjectByType<TopDownCameraController>();
            if (controller == null)
            {
                Debug.LogError("[시뮬] 카메라 컨트롤러를 찾지 못했다.");
                return;
            }

            Camera camera = controller.targetCamera;
            camera.aspect = 16f / 9f;
            controller.FocusRoute();

            // 커서 기준 줌: 확대 전후로 같은 뷰포트 지점이 같은 월드 좌표를 가리켜야 한다.
            var cursor = new Vector2(0.25f, 0.25f);
            Vector3 anchorBefore = controller.ViewportToGround(cursor);
            controller.ZoomAtViewport(cursor, -controller.stepPerNotch);
            Vector3 anchorAfter = controller.ViewportToGround(cursor);
            float anchorDrift = Vector3.Distance(anchorBefore, anchorAfter);
            Verdict.Say(Tag,
                $"커서 기준 줌 — 기준점 {anchorBefore.x:F2},{anchorBefore.z:F2} → " +
                $"{anchorAfter.x:F2},{anchorAfter.z:F2} / 드리프트 {anchorDrift:F5} unit",
                anchorDrift < 0.001f,
                $"size {camera.orthographicSize:F0}");

            // 경계 클램프: 오른쪽 끝으로 크게 밀어도 시야가 지도 밖으로 못 나가야 한다.
            controller.FocusRoute();
            float mapEdge = controller.mapHalfSize;
            controller.PlaceGroundPointAt(new Vector3(mapEdge * 5f, 0f, mapEdge * 5f), new Vector2(0.5f, 0.5f));
            controller.ApplyBounds();

            float halfHeight = camera.orthographicSize;
            float halfWidth = halfHeight * camera.aspect;
            Vector3 clamped = camera.transform.position;
            float right = clamped.x + halfWidth;
            float top = clamped.z + halfHeight;
            Verdict.Say(Tag,
                $"패닝 경계 — 카메라 {clamped.x:F1},{clamped.z:F1} / " +
                $"시야 오른쪽 끝 {right:F1} 위쪽 끝 {top:F1} / 지도 경계 {mapEdge:F0}",
                right <= mapEdge + 0.01f && top <= mapEdge + 0.01f);

            // 줌 아웃으로 시야가 지도보다 커지면 클램프 대신 중앙 정렬이어야 한다.
            controller.ZoomAtViewport(new Vector2(0.5f, 0.5f), controller.maxSize * 2f);
            Vector3 centered = camera.transform.position;
            Verdict.Say(Tag,
                $"최대 줌아웃 중앙 정렬 — 카메라 {centered.x:F2},{centered.z:F2} / " +
                $"size {camera.orthographicSize:F0}",
                Mathf.Abs(centered.x) < 0.001f && Mathf.Abs(centered.z) < 0.001f);

            // F 리셋: 항로 양 끝이 모두 시야 안에 들어와야 한다.
            controller.FocusRoute();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            Vector3 position = camera.transform.position;
            halfHeight = camera.orthographicSize;
            halfWidth = halfHeight * camera.aspect;

            bool startVisible = IsInside(route.StartPoint, position, halfWidth, halfHeight);
            bool endVisible = IsInside(route.EndPoint, position, halfWidth, halfHeight);
            Verdict.Say(Tag,
                $"F 리셋 — 카메라 {position.x:F1},{position.z:F1} / size {halfHeight:F1} / " +
                "양 끝 항구 시야 포함: ",
                startVisible && endVisible);
        }

        private static bool IsInside(Vector3 point, Vector3 cameraPosition, float halfWidth, float halfHeight)
        {
            return Mathf.Abs(point.x - cameraPosition.x) <= halfWidth
                   && Mathf.Abs(point.z - cameraPosition.z) <= halfHeight;
        }

        /// <summary>지정한 배속으로 끝까지 항해시켜 소요 시간과 최종 좌표를 확인한다.</summary>
        private static void CheckArrival(
            ShipController ship, TimeAccelerator accelerator, VoyageRoute route, int stepIndex, float expectedMultiplier)
        {
            accelerator.SelectStep(stepIndex);

            if (!Mathf.Approximately(accelerator.Multiplier, expectedMultiplier))
            {
                Debug.LogError($"[시뮬] 배속 불일치: 기대 {expectedMultiplier}x, 실제 {accelerator.Multiplier}x");
                return;
            }

            ship.ResetToStart();

            // ── 되밀림을 걸음마다 센다 ──────────────────────────────────────
            //
            // 도착 좌표 오차가 어디서 오는지 2026-09-15 에 걸음 단위로 되짚었다. 조타가 아니었다 —
            // 이 검사는 바다 무대를 안 열어 조타가 없고, 뱃머리는 항로 방향 그대로다(각도 차 0.000°).
            // <b>해안 되밀림이었다.</b> 바닥 항로는 기하학적 최단이라 해안에 접해 있고, 1x 의 잔걸음
            // (0.0167 unit)이 부동소수 오차로 육지에 살짝 걸리면 PushToSea 가 0.5 unit 씩 되민다.
            // 항로 진척(TraveledDistance)은 걸음만 세고 되밀림은 모르므로, 뒤로 밀린 만큼 배는 진척보다
            // 뒤에 서 있고 항로 끝에서 그만큼 <b>일찍</b> 정박한다.
            //   Singapore–Colombo 1x: 되밀림 9번 / 합 4.56 / 항로 방향 성분 −2.95 → 도착 오차 2.27 (옆 0.06)
            //   같은 항로 8x:          되밀림 1번 / 합 0.11                          → 도착 오차 0.32
            // 8x 가 작은 이유는 걸음이 여덟 배라 해안에 덜 걸리기 때문이지 조타가 달라서가 아니다.
            //
            // 진척이 되밀림을 따라가게 고쳐 봤다(2026-09-15) — 진척이 뱃머리를 정하고 뱃머리가 되밀림을
            // 정하는 고리가 생겨, 해안에 한 번 걸리면 진척이 걸음당 0.5 씩 뛰어 2,030 unit 밖에서 "정박"했다.
            // 되돌렸다. 진척은 항로 위 진행이고 되밀림은 연료 몫이라는 원래 갈래가 맞다.
            //
            // 그래서 허용치는 상수가 아니라 <b>같은 실행에서 잰 되밀림</b>이다: 배가 항로 끝에서 벗어날 수 있는
            // 크기는 되밀린 변위의 합과, 꺾임마다 한 걸음(진척이 구간을 바꾸는 걸음에 뱃머리는 아직 옛 방향이다),
            // 그리고 마지막 한 걸음뿐이다. 이보다 크게 벗어나면 배는 항로 아닌 다른 이유로 밀린 것이다.
            int pushCount = 0;
            float pushTotal = 0f;
            float pushAlong = 0f;

            float guard = 0f;
            while (!ship.IsDocked && guard < GuardSeconds)
            {
                Vector3 before = Flat(ship.transform.position);
                Vector3 routeDirection = Flat(route.DirectionAtDistance(ship.TraveledDistance));
                float stepLength = ship.CurrentSpeed * FixedStep;
                ship.Advance(FixedStep);
                guard += FixedStep;

                // 뱃머리 방향으로 한 걸음에서 벗어난 변위가 되밀림이다. 마지막 걸음은 항로 끝에 맞춰
                // 잘리므로(remainingRoute) 되밀림으로 안 센다 — 그건 아래 "마지막 한 걸음" 몫이다.
                // 되밀림의 자: 0.05 unit. 진짜 되밀림은 해안 띄움(0.5)만큼이고, 그 아래는 두 가지 잡음뿐이다 —
                // transform 은 double 로 쌓는 자리를 float 로 내려 쓴 값이라 좌표 1,300 에서 눈금 1.2e-4 만큼 흔들리고,
                // 경유점 걸음은 뱃머리가 먼저 돌아 걸음 × 꺾인 각만큼(≤ 0.011) 벗어난다. 1e-4 로 세던 때는 그 둘이
                // 되밀림으로 세어졌다(9번 중 3번이 경유점이었다, 2026-09-15).
                Vector3 pushed = Flat(ship.transform.position) - before - Flat(ship.transform.forward) * stepLength;
                if (pushed.magnitude > 0.05f && !ship.IsDocked)
                {
                    pushCount++;
                    pushTotal += pushed.magnitude;
                    pushAlong += Vector3.Dot(pushed, routeDirection);
                }
            }

            if (!ship.IsDocked)
            {
                Debug.LogError($"[시뮬] {expectedMultiplier}x — {GuardSeconds}초 안에 도착하지 못했다.");
                return;
            }

            float expectedSeconds = route.Distance / (ship.baseSpeed * expectedMultiplier);
            float error = Mathf.Abs(ship.ElapsedVoyageTime - expectedSeconds);
            Vector3 destination = route.EndPoint;
            float positionError = Vector3.Distance(Flat(ship.transform.position), Flat(destination));

            float step = FixedStep * ship.baseSpeed * expectedMultiplier;
            float allowed = pushTotal + step * (route.waypoints.Count + 1);

            Debug.Log($"[시뮬] {expectedMultiplier}x 되밀림 — {pushCount}번 / 합 {pushTotal:F3} unit / " +
                      $"항로 방향 성분 {pushAlong:+0.000;-0.000} (음수면 배가 진척보다 뒤) / " +
                      $"실제 지나간 {ship.TotalSailedDistance:F2} vs 항로 {route.Distance:F2} " +
                      $"({ship.TotalSailedDistance - route.Distance:+0.00;-0.00})");

            // 바닥 항로는 해안에서 LandMass.CoastClearance 만큼 띄워 굽는다(2026-09-15). 그러니 그 위의 배는 되밀리지
            // 않아야 한다 — 되밀리면 바닥이 해안에 다시 붙었거나(굽는 자가 바뀜) 되미는 자가 달라진 것이다.
            Verdict.Say(Tag,
                $"{expectedMultiplier}x 바닥 항로 위에서 되밀림이 없다 — {pushCount}번 / 합 {pushTotal:F3} unit " +
                $"(해안 띄움 {LandMass.CoastClearance:F1} unit)",
                pushCount == 0,
                "바닥은 해안에서 띄워 굽고 배는 같은 거리로 되밀린다. 되밀림이 있으면 둘 중 하나가 어긋난 것이다");

            Verdict.Say(Tag,
                $"{expectedMultiplier}x 도착 — 경과 {ship.ElapsedVoyageTime:F2}초 " +
                $"(기대 {expectedSeconds:F2}초, 오차 {error:F3}초) / " +
                $"도착 좌표 오차 {positionError:F4} unit ≤ 허용 {allowed:F3} " +
                $"(= 되밀림 합 {pushTotal:F3} + 걸음 {step:F3} × 꺾임 {route.waypoints.Count}+1) / " +
                $"남은 거리 {ship.RemainingDistance:F4}",
                error <= FixedStep + 0.001f && positionError <= allowed,
                "허용치는 상수가 아니라 같은 실행에서 잰 되밀림이다. 배는 해안에 되밀린 만큼과 꺾임마다 " +
                "한 걸음만큼만 항로 끝에서 벗어날 수 있다 — 그보다 크면 항로 아닌 다른 이유로 밀린 것이다",
                value: positionError, tolerance: 0.01f);
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>HUD 본문 서식이 깨지지 않는지 항해 중간 시점에서 확인한다.</summary>
        private static void CheckHudText(
            ShipController ship, TimeAccelerator accelerator, VoyageHud hud, VoyageRoute route)
        {
            accelerator.SelectStep(2);
            ship.ResetToStart();

            float half = route.Distance * 0.5f;
            float guard = 0f;
            while (ship.TraveledDistance < half && guard < GuardSeconds)
            {
                ship.Advance(FixedStep);
                guard += FixedStep;
            }

            Debug.Log($"[시뮬] 중간 시점 HUD ({accelerator.Multiplier:0.#}x)\n{hud.BuildBody()}");

            while (!ship.IsDocked && guard < GuardSeconds)
            {
                ship.Advance(FixedStep);
                guard += FixedStep;
            }

            Debug.Log($"[시뮬] 정박 후 HUD\n{hud.BuildBody()}");
        }

        /// <summary>진행도에 따라 지나온/남은 선의 정점 수가 기대대로 변하는지 확인한다.</summary>
        private static void CheckRouteGeometry(RouteRenderer renderer, VoyageRoute route)
        {
            foreach (float progress in new[] { 0f, 0.5f, 1f })
            {
                float traveled = route.Distance * progress;

                var traveledVertices = new List<Vector3>();
                var traveledTriangles = new List<int>();
                VoyageMeshFactory.AppendQuad(
                    traveledVertices, traveledTriangles,
                    route.StartPoint, route.StartPoint + route.Direction * traveled, renderer.lineWidth);

                var remainingVertices = new List<Vector3>();
                var remainingTriangles = new List<int>();
                VoyageMeshFactory.AppendDashes(
                    remainingVertices, remainingTriangles, route.StartPoint, route.Direction,
                    traveled, route.Distance, renderer.dashLength, renderer.gapLength, renderer.lineWidth);

                Debug.Log($"[시뮬] 진행도 {progress * 100:F0}% — 지나온 선 정점 {traveledVertices.Count}개 / " +
                          $"남은 점선 대시 {remainingVertices.Count / 4}개");
            }
        }

        /// <summary>
        /// 점선 위상이 항로 시작점에 고정돼 있는지 확인한다.
        /// 배 기준으로 위상을 잡으면 배가 움직일 때마다 점선이 같이 흘러 눈에 거슬린다.
        /// </summary>
        private static void CheckDashPhaseStability(RouteRenderer renderer, VoyageRoute route)
        {
            float period = renderer.dashLength + renderer.gapLength;
            float sampleStart = period * 10f;

            var first = new List<Vector3>();
            var firstTriangles = new List<int>();
            VoyageMeshFactory.AppendDashes(
                first, firstTriangles, route.StartPoint, route.Direction,
                0f, route.Distance, renderer.dashLength, renderer.gapLength, renderer.lineWidth);

            var later = new List<Vector3>();
            var laterTriangles = new List<int>();
            VoyageMeshFactory.AppendDashes(
                later, laterTriangles, route.StartPoint, route.Direction,
                sampleStart, route.Distance, renderer.dashLength, renderer.gapLength, renderer.lineWidth);

            // 진행도 0에서 만든 11번째 대시와, sampleStart부터 만든 첫 대시는 같은 자리여야 한다.
            Vector3 expected = first[10 * 4];
            Vector3 actual = later[0];
            float drift = Vector3.Distance(expected, actual);

            Verdict.Say(Tag, $"점선 위상 고정 — 드리프트 {drift:F5} unit", drift < 0.001f);
        }
    }
}
