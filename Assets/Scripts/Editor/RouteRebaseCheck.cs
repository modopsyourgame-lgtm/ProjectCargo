using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 항로를 고쳐도 배가 움직이지 않는지 확인한다.
    ///
    /// 위치는 배가 가진 값이지 항로에서 계산할 값이 아니다.
    /// 자동 항행 중 좌표를 PointAtDistance(누적 거리)로 되짚어 내고 있어서,
    /// 경유점을 하나 찍으면 같은 누적 거리가 다른 자리로 풀려 배가 순간이동했다.
    ///
    /// 그래서 "좌표 오차 0"을 항해 10 · 50 · 90% 지점에서, 자동과 수동 양쪽에서 잰다.
    /// </summary>
    public static class RouteRebaseCheck
    {
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";
        private static readonly float[] Fractions = { 0.10f, 0.50f, 0.90f };

        [MenuItem("Tools/Voyage/Run Route Rebase Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var ship = Object.FindFirstObjectByType<ShipController>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var editor = Object.FindFirstObjectByType<RouteEditor>();
            var hud = Object.FindFirstObjectByType<VoyageHud>();
            var accelerator = Object.FindFirstObjectByType<TimeAccelerator>();

            if (ship == null || route == null || editor == null || hud == null || accelerator == null)
            {
                Debug.LogError("[재기준검증] 컴포넌트를 찾지 못했다.");
                return;
            }

            CheckSpeedDisplay(ship, hud, accelerator);
            CheckAuto(ship, route, editor);
            CheckManual(ship, route, editor);
            CheckPassedWaypoints(ship, route, editor);

            route.ClearWaypoints();
            ship.ResetToStart();
        }

        /// <summary>배속을 올려도 선속 표기는 그대로여야 하고, 남은 시간은 줄어야 한다.</summary>
        private static void CheckSpeedDisplay(
            ShipController ship, VoyageHud hud, TimeAccelerator accelerator)
        {
            ship.ResetToStart();

            bool speedHeld = true;
            bool timeShrinks = true;
            float previousSeconds = float.PositiveInfinity;

            for (int step = 0; step < accelerator.steps.Length; step++)
            {
                accelerator.SelectStep(step);

                float cruise = ship.CruiseSpeed;
                float seconds = ship.EstimatedSecondsRemaining;

                if (Mathf.Abs(cruise - ship.baseSpeed) > 0.0001f)
                {
                    speedHeld = false;
                }

                if (seconds >= previousSeconds)
                {
                    timeShrinks = false;
                }

                previousSeconds = seconds;

                Debug.Log($"[재기준검증] {accelerator.Multiplier:0.#}x — 선속 {cruise:F1} unit/s / " +
                          $"지도 이동 {ship.CurrentSpeed:F1} unit/s / " +
                          $"남은 시간 {seconds / 60f:F1}분");
            }

            Debug.Log($"[재기준검증] 배속과 무관하게 선속 고정 — {(speedHeld ? "통과" : "실패")}");
            Debug.Log($"[재기준검증] 배속이 오르면 남은 시간 감소 — {(timeShrinks ? "통과" : "실패")}");

            string body = hud.BuildBody();
            bool showsCruise = body.Contains($"현재 속도   {ship.baseSpeed:F1} unit/s");
            Debug.Log($"[재기준검증] 8x HUD 본문 — {body.Replace("\n", " | ")}");
            Debug.Log($"[재기준검증] HUD가 선속을 적는가 — {(showsCruise ? "통과" : "실패")}");

            accelerator.SelectStep(0);
        }

        /// <summary>자동 항행 중 경유점을 찍었을 때.</summary>
        private static void CheckAuto(ShipController ship, VoyageRoute route, RouteEditor editor)
        {
            foreach (float fraction in Fractions)
            {
                SailTo(ship, route, fraction, manual: false);

                Vector3 before = ship.transform.position;
                float progressBefore = ship.Progress;

                editor.AddWaypoint(SidePoint(route, fraction, 400f));

                Vector3 after = ship.transform.position;
                float moved = Vector3.Distance(before, after);
                float progressAfter = ship.Progress;

                Debug.Log($"[재기준검증] 자동 {fraction * 100:F0}% — " +
                          $"경유점 찍기 전 ({before.x:F1}, {before.z:F1}) / " +
                          $"찍은 뒤 ({after.x:F1}, {after.z:F1}) / " +
                          $"이동 {moved:F4} unit / {(moved < 0.001f ? "통과" : "실패")}");
                Debug.Log($"[재기준검증] 자동 {fraction * 100:F0}% 진행도 — " +
                          $"{progressBefore:F4} → {progressAfter:F4} / " +
                          $"{(Mathf.Abs(progressBefore - progressAfter) < 0.0001f ? "통과" : "실패")}");

                // 찍은 뒤에도 계속 나아가야 한다. 얼어붙으면 그것도 버그다.
                Vector3 beforeStep = ship.transform.position;
                ship.Advance(1f);
                float advanced = Vector3.Distance(beforeStep, ship.transform.position);
                Debug.Log($"[재기준검증] 자동 {fraction * 100:F0}% 재개 — 1초에 {advanced:F3} unit " +
                          $"(기대 {ship.baseSpeed:F1}) / " +
                          $"{(Mathf.Abs(advanced - ship.baseSpeed) < 0.01f ? "통과" : "실패")}");
            }
        }

        /// <summary>수동 상태에서 경유점을 찍었을 때.</summary>
        private static void CheckManual(ShipController ship, VoyageRoute route, RouteEditor editor)
        {
            foreach (float fraction in Fractions)
            {
                SailTo(ship, route, fraction, manual: true);

                Vector3 before = ship.transform.position;
                float progressBefore = ship.Progress;

                editor.AddWaypoint(SidePoint(route, fraction, 400f));

                float moved = Vector3.Distance(before, ship.transform.position);

                Debug.Log($"[재기준검증] 수동 {fraction * 100:F0}% — " +
                          $"이동 {moved:F4} unit / 수동 해제 {!ship.IsManual} / " +
                          $"진행도 {progressBefore:F4} → {ship.Progress:F4} / " +
                          $"{(moved < 0.001f && !ship.IsManual ? "통과" : "실패")}");
            }
        }

        /// <summary>
        /// 이미 지나온 경유점이 새 항로에 어떻게 남는지.
        /// 배 뒤에 남은 점이 그대로 있으면 항로가 뒤로 돌아갔다가 다시 나온다.
        /// </summary>
        private static void CheckPassedWaypoints(
            ShipController ship, VoyageRoute route, RouteEditor editor)
        {
            // 30% 지점 옆에 하나 찍고, 그 점을 지나칠 때까지 계속 항해한다.
            // SailTo는 경유점을 지우고 출발점으로 되돌리므로 여기서 다시 부르면 안 된다.
            SailTo(ship, route, 0.20f, manual: false);

            // <b>합법인 자리</b>에 찍는다. 고정 좌표(축에서 300 옆)는 5-5에서 육지가 되어
            // 편집이 거부됐고, 그러면 지울 경유점이 없어 "정리 알림"이 안 뜬다 —
            // 이 판정이 재려는 것은 알림이지 육지가 아니다.
            var landForFixture = Object.FindFirstObjectByType<LandMass>();
            editor.AddWaypoint(SeaFixture.SidePoint(route, landForFixture, 0.30f, 300f));

            int guard = 0;
            while (ship.Progress < 0.60f && !ship.IsDocked && guard++ < 100000)
            {
                ship.Advance(1f);
            }

            Vector3 shipPosition = ship.transform.position;
            Vector3 toDestination = (route.EndPoint - shipPosition).normalized;

            int behind = 0;
            foreach (Vector3 waypoint in route.waypoints)
            {
                if (Vector3.Dot(waypoint - shipPosition, toDestination) < 0f)
                {
                    behind++;
                }
            }

            Vector3 before = shipPosition;
            editor.AddWaypoint(SeaFixture.SidePoint(route, landForFixture, 0.80f, 300f));
            float moved = Vector3.Distance(before, ship.transform.position);

            // 첫 구간이 목적지에서 멀어지는 방향이면 배가 뒤로 갔다 온다는 뜻이다.
            IReadOnlyList<Vector3> points = route.Points;
            Vector3 firstLeg = (points[1] - points[0]).normalized;
            float alignment = Vector3.Dot(firstLeg, toDestination);

            var sailing = Object.FindFirstObjectByType<SailingControl>();
            string notice = sailing != null ? sailing.ActiveNotice : string.Empty;
            Color tint = sailing != null ? sailing.ActiveNoticeColor : Color.clear;
            bool noticed = notice.Contains("지나온 경유점") && notice.Contains("정리됨");
            bool infoColored = sailing != null
                               && Vector4.Distance(tint, sailing.infoColor) < 0.001f;

            Debug.Log($"[재기준검증] 지나온 경유점 — 배 뒤에 남은 점 {behind}개 / " +
                      $"경유점 총 {route.waypoints.Count}개 / 배 이동 {moved:F4} unit");
            Debug.Log($"[재기준검증] 정리 알림 — \"{notice}\" / " +
                      $"색 #{ColorUtility.ToHtmlStringRGB(tint)} (정보색 " +
                      $"#{(sailing != null ? ColorUtility.ToHtmlStringRGB(sailing.infoColor) : "?")}) / " +
                      $"{(noticed && infoColored ? "통과" : "실패")}");

            // 경고가 떠 있으면 정보 알림이 덮어쓰지 않아야 한다.
            if (sailing != null)
            {
                sailing.ShowNotice("수동 조종 — 항로 취소됨", sailing.noticeColor, warning: true);
                sailing.ShowInfo("지나온 경유점 1개 정리됨");
                bool warningHeld = sailing.ActiveNotice.Contains("수동 조종");
                Debug.Log($"[재기준검증] 경고가 정보에 밀리지 않는가 — " +
                          $"\"{sailing.ActiveNotice}\" / {(warningHeld ? "통과" : "실패")}");
            }
            Debug.Log($"[재기준검증] 새 항로 첫 구간 방향 — 목적지와의 내적 {alignment:F3} " +
                      $"({(alignment < 0f ? "뒤로 돌아간다" : "앞으로 간다")})");

            route.ClearWaypoints();
        }

        /// <summary>배를 항로 위 지정 비율까지 실제로 항해시킨다. 좌표를 직접 찍지 않는다.</summary>
        private static void SailTo(
            ShipController ship, VoyageRoute route, float fraction, bool manual)
        {
            route.ClearWaypoints();
            ship.ResetToStart();
            ship.SetManual(false);

            float target = route.ContractDistance * fraction;
            int guard = 0;
            while (ship.Progress * route.ContractDistance < target && guard++ < 100000)
            {
                ship.Advance(1f);
            }

            if (manual)
            {
                ship.SetManual(true);
            }
        }

        /// <summary>항로 위 지정 비율에서 옆으로 벗어난 지점. 경유점을 찍을 자리다.</summary>
        private static Vector3 SidePoint(VoyageRoute route, float fraction, float offset)
        {
            Vector3 start = route.origin.Position;
            Vector3 end = route.EndPoint;
            Vector3 axis = (end - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);
            Vector3 point = start + axis * (Vector3.Distance(start, end) * fraction) + side * offset;
            return new Vector3(point.x, 0f, point.z);
        }
    }
}
