using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 폭풍이 지역 상태로 도는지 확인한다.
    ///
    /// 전에는 진행도상의 지점 이벤트였다. 구역에 들어갔다가 V자로 꺾어 나오면
    /// 발동 지점이 구역 밖으로 밀려나 폭풍이 통째로 사라졌다 — 규칙의 구멍이었다.
    ///
    /// 지금은 구역에 들어서는 순간 시작되고, 길이는 항로가 구역 안을 얼마나 더 지나느냐로 정해진다.
    /// 그래서 같은 조작이 "짧게 겪고 연료를 더 쓰는" 유효한 전략이 되어야 한다.
    /// </summary>
    public static class StormTriggerCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "폭풍발동";
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        [MenuItem("Tools/Voyage/Run Storm Trigger Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var trigger = Object.FindFirstObjectByType<StormTrigger>();
            var storm = Object.FindFirstObjectByType<StormZone>();
            var scheduler = Object.FindFirstObjectByType<PirateEventScheduler>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var ship = Object.FindFirstObjectByType<ShipController>();
            var editor = Object.FindFirstObjectByType<RouteEditor>();

            if (trigger == null || storm == null || scheduler == null
                || route == null || ship == null || editor == null)
            {
                Debug.LogError("[폭풍발동] 컴포넌트를 찾지 못했다.");
                return;
            }

            CheckLength(trigger, storm, route, ship);
            CheckBudget(scheduler, storm, route, ship, editor);
        }

        /// <summary>항로가 구역을 얼마나 지나느냐가 폭풍 길이를 정하는지.</summary>
        private static void CheckLength(
            StormTrigger trigger, StormZone storm, VoyageRoute route, ShipController ship)
        {
            route.ClearWaypoints();
            ship.ResetToStart();

            float straightInside = storm.InsideDistance;
            float straightCrossing = trigger.CrossingForCurrentRoute();

            Verdict.Say(Tag,
                $"직진 — 구역 통과 {straightInside:F0} km / " +
                $"바다 무대 통과 거리 {straightCrossing:F0} m " +
                $"(기준 {trigger.referenceCrossing:F0} m)",
                Mathf.Abs(straightCrossing - trigger.referenceCrossing) < 20f);

            // V자로 얕게 스치는 항로. 예전에는 폭풍이 통째로 사라지던 조작이다.
            DangerZone.Circle circle = storm.circles[0];
            Vector3 start = route.StartPoint;
            Vector3 axis = (route.EndPoint - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);
            float offset = Vector3.Dot(circle.center - start, side);
            Vector3 outward = offset >= 0f ? -side : side;

            // 구역 가장자리를 살짝만 물고 지나가게 민다.
            Vector3 clip = circle.center + outward * (circle.radius * 0.93f);
            route.SetWaypoints(new List<Vector3> { new Vector3(clip.x, 0f, clip.z) });

            float clipInside = storm.InsideDistance;
            float clipCrossing = trigger.CrossingForCurrentRoute();
            float detourCost = route.DetourDistance * 19.8f;

            Debug.Log($"[폭풍발동] V자로 스치기 — 구역 통과 {clipInside:F0} km / " +
                      $"바다 무대 {clipCrossing:F0} m / 우회 {route.DetourDistance:F0} km " +
                      $"({ContractLedger.FormatAmount(-detourCost)})");

            bool shorter = clipInside > 0.5f && clipCrossing < straightCrossing * 0.8f;
            Verdict.Say(Tag,
                "얕게 스치면 폭풍도 짧다 — " +
                $"{straightCrossing:F0} m → {clipCrossing:F0} m",
                shorter,
                shorter ? "사라지지 않고 짧아진다" : null);

            route.ClearWaypoints();
        }

        /// <summary>폭풍이 정원 안에서 처리되는지. 총 3회가 유지돼야 한다.</summary>
        private static void CheckBudget(
            PirateEventScheduler scheduler, StormZone storm, VoyageRoute route,
            ShipController ship, RouteEditor editor)
        {
            route.ClearWaypoints();
            ship.ResetToStart();
            scheduler.ResetTriggers();
            scheduler.Evaluate();

            int planned = scheduler.triggerProgress.Length;
            Debug.Log($"[폭풍발동] 직진 예정 — 총 {planned}회 / " +
                      $"해적 {scheduler.PlannedPirates()} · 폭풍 {scheduler.PlannedStorms()}");
            Debug.Log($"[폭풍발동] 직진 문구 — {editor.BuildReadout()}");

            // 폭풍이 조우 하나를 가져간다.
            bool consumed = scheduler.ConsumeOneTrigger();
            int remaining = scheduler.RemainingPirates();

            Verdict.Say(Tag,
                $"폭풍이 하나 가져감 — {consumed} / 남은 해적 {remaining}회 / " +
                $"폭풍 1 + 해적 {remaining} = {remaining + 1}회",
                consumed && remaining + 1 == planned,
                consumed && remaining + 1 == planned ? "정원 유지" : null);

            // 구역을 완전히 비켜 가면 폭풍이 없고 전부 해적이다.
            route.ClearWaypoints();
            ship.ResetToStart();
            scheduler.ResetTriggers();

            DangerZone.Circle circle = storm.circles[0];
            Vector3 start = route.StartPoint;
            Vector3 axis = (route.EndPoint - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);
            float offset = Vector3.Dot(circle.center - start, side);
            Vector3 outward = offset >= 0f ? -side : side;
            Vector3 dodge = circle.center + outward * (circle.radius * 1.08f);
            route.SetWaypoints(new List<Vector3> { new Vector3(dodge.x, 0f, dodge.z) });
            scheduler.Evaluate();

            Verdict.Say(Tag,
                $"완전 회피 — 구역 통과 {storm.InsideDistance:F0} km / " +
                $"폭풍 {scheduler.PlannedStorms()} · 해적 {scheduler.PlannedPirates()}",
                storm.Avoided && scheduler.PlannedStorms() == 0,
                storm.Avoided && scheduler.PlannedStorms() == 0 ? "전부 해적" : null);
            Debug.Log($"[폭풍발동] 완전 회피 문구 — {editor.BuildReadout()}");

            route.ClearWaypoints();
            scheduler.ResetTriggers();
        }
    }
}
