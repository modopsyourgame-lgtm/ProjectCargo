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

            CheckProgressRegression(ship, route);
            CheckGoManual(ship, route, sailing, accelerator);
            CheckResumeAuto(ship, route, sailing, editor);
            CheckManualDocking(ship, route, sailing, helm);
            CheckBoundary(ship, route, sailing, helm);
            CheckDriftWarning(ship, route, sailing, helm);
            CheckMinimapMarker(ship, route, sailing, helm);

            ship.ResetToStart();
        }

        /// <summary>
        /// 진행도 정의를 바꿨다. 직선 항로에서 예전 값(누적거리/전체거리)과 같아야 한다.
        /// 이벤트 발동 지점이 여기에 걸려 있어 어긋나면 전투가 엉뚱한 데서 열린다.
        /// </summary>
        private static void CheckProgressRegression(ShipController ship, VoyageRoute route)
        {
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

            Debug.Log($"[수동검증] 진행도 회귀 — 101개 지점 최대 오차 {worst:F6} ({worstAt:F0} unit) / " +
                      $"{(worst < 0.001f ? "통과" : "실패")}");

            // 폴리라인에서도 뜻이 유지되는지. 값은 달라도 단조증가여야 한다.
            //
            // 정해진 걸음 수만 돌리고 "도착했겠지"라고 보면 안 된다. 자동 항해가 조타를 거치면서
            // 코너에서 크게 돌게 됐고, 그래서 항로 길이만큼 걸어도 아직 항구가 아니다 —
            // 그게 고장이 아니라 의도다. 도착할 때까지 돌린 뒤에 진행도를 본다.
            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            route.SetWaypoints(new[] { (start + end) * 0.5f + new Vector3(0f, 0f, 500f) });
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

            Debug.Log($"[수동검증] 폴리라인 진행도 — 도착 {ship.IsDocked} / 진행도 {ship.Progress:F3} / " +
                      $"최대 후퇴 {worstDip:F4} (한계 0.02) / " +
                      $"계획 {planned:F0} → 실제 {sailed:F0} unit (+{sailed - planned:F0}, 조타로 크게 돈 몫) / " +
                      $"{(passed ? "통과" : "실패")}");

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

            bool cleared = route.waypoints.Count == 0;
            bool slowed = Mathf.Approximately(accelerator.Multiplier, 1f);
            bool manual = ship.IsManual;
            bool stayedPut = Vector3.Distance(positionBefore, ship.transform.position) < 0.01f;

            Debug.Log($"[수동검증] A/D 즉시 전환 — 경유점 {waypointsBefore} → {route.waypoints.Count} / " +
                      $"배속 {speedBefore:0.#}x → {accelerator.Multiplier:0.#}x / " +
                      $"수동 {manual} / 배 위치 유지 {stayedPut} / " +
                      $"{(cleared && slowed && manual && stayedPut ? "통과" : "실패")}");

            // 손을 떼도 자동으로 돌아오지 않는다.
            ship.Advance(1f);
            Debug.Log($"[수동검증] 손을 뗀 뒤 — 여전히 수동 {ship.IsManual} / " +
                      $"{(ship.IsManual ? "통과" : "실패 — 자동으로 돌아가 버린다")}");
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

            Debug.Log($"[수동검증] 자동 재개 — 항로 시작점 ({newStart.x:F0}, {newStart.z:F0}) / " +
                      $"배 위치 ({shipPosition.x:F0}, {shipPosition.z:F0}) / 차이 {gap:F2} unit / " +
                      $"수동 해제 {!ship.IsManual} / 진행도 초기화 {ship.TraveledDistance:F1} / " +
                      $"{(gap < 0.5f && !ship.IsManual && ship.TraveledDistance < 0.5f ? "통과" : "실패")}");

            Debug.Log($"[수동검증] 계약 거리 불변 — {route.ContractDistance:F1} unit " +
                      $"(항구 사이 직선이라 시작점을 옮겨도 그대로여야 한다) / " +
                      $"{(Mathf.Abs(route.ContractDistance - 2730.4f) < 1f ? "통과" : "실패")}");

            // 새 항로를 끝까지 따라가면 정박해야 한다.
            float guard = 0f;
            while (!ship.IsDocked && guard < 6000f)
            {
                ship.Advance(FixedStep);
                guard += FixedStep;
            }

            Debug.Log($"[수동검증] 재개한 항로로 정박 — {ship.IsDocked} ({guard:F0}초) / " +
                      $"{(ship.IsDocked ? "통과" : "실패")}");
        }

        /// <summary>수동 상태로 목적지에 다가가면 정박하는지. 항로가 없어도 살아 있어야 한다.</summary>
        private static void CheckManualDocking(
            ShipController ship, VoyageRoute route, SailingControl sailing, CombatShipController helm)
        {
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

            Debug.Log($"[수동검증] 수동 정박 — {ship.IsDocked} ({guard:F0}초) / " +
                      $"목적지까지 {ship.DistanceToDestination:F1} unit (정박 반경 {ship.dockRadius:F1}) / " +
                      $"경유점 {route.waypoints.Count}개 / " +
                      $"{(ship.IsDocked ? "통과" : "실패")}");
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

            Debug.Log($"[수동검증] 이탈 경고 발동 — {warnedAt:F0}초 / 멀어진 거리 {warnedDistance:F0} unit / " +
                      $"기준 {sailing.driftSecondsToWarn:F0}초 · {sailing.driftDistanceToWarn:F0} unit / " +
                      $"{(warnedAt >= sailing.driftSecondsToWarn && warnedDistance >= sailing.driftDistanceToWarn ? "통과" : "실패")}");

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

            Debug.Log($"[수동검증] 방향 되돌리면 — {(clearedAt < 0f ? "안 사라짐" : $"{clearedAt:F2}초 만에 사라짐")} / " +
                      $"{(clearedAt >= 0f && clearedAt < 1f ? "통과" : "실패")}");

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

            Debug.Log($"[수동검증] 미니맵 마커 — 배가 지도 안일 때 {(marker.IsShowing ? "보임" : "숨김")} / " +
                      $"{(hiddenOnRoute ? "통과" : "실패")}");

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

            Debug.Log($"[수동검증] 미니맵 마커 위치 — {detail}/ " +
                      $"미니맵 영역 x {pixels.x:F0}~{pixels.xMax:F0}, y {pixels.y:F0}~{pixels.yMax:F0} / " +
                      $"{(allOk ? "통과" : "실패")}");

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
