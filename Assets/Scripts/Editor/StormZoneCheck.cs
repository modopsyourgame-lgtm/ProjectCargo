using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 폭풍 구역을 확인한다.
    ///
    /// 폭풍은 조우를 늘리지 않고 성격만 바꾼다 — 그래서 확인할 것도 "몇 번 더 나오나"가 아니라
    /// "세 번 중 몇 번이 폭풍이 되나"이고, 우회하면 그것이 해적으로 되돌아가는가이다.
    /// </summary>
    public static class StormZoneCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "폭풍검증";
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        [MenuItem("Tools/Voyage/Run Storm Zone Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var storm = Object.FindFirstObjectByType<StormZone>();
            var danger = Object.FindFirstObjectByType<DangerZone>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var scheduler = Object.FindFirstObjectByType<PirateEventScheduler>();
            var editor = Object.FindFirstObjectByType<RouteEditor>();

            if (storm == null || danger == null || route == null || scheduler == null || editor == null)
            {
                Debug.LogError("[폭풍검증] 컴포넌트를 찾지 못했다.");
                return;
            }

            route.ClearWaypoints();
            scheduler.ResetTriggers();
            scheduler.Evaluate();

            CheckPlacement(storm, danger, route);
            CheckSplit(storm, scheduler, route, editor);
            CheckRendering(storm);

            route.ClearWaypoints();
        }

        /// <summary>구역이 어디에 얼마나 놓였는지, 위험 구역과 어떻게 겹치는지.</summary>
        private static void CheckPlacement(StormZone storm, DangerZone danger, VoyageRoute route)
        {
            foreach (DangerZone.Circle circle in storm.circles)
            {
                float alongRoute = Vector3.Distance(route.StartPoint, circle.center);
                Debug.Log($"[폭풍검증] {circle.name} — 중심 ({circle.center.x:F0}, {circle.center.z:F0}) / " +
                          $"반경 {circle.radius:F0} km / 출발 항구에서 {alongRoute:F0} km");
            }

            float inside = storm.InsideDistance;
            Verdict.Say(Tag, $"직진 시 폭풍 통과 거리 — {inside:F0} km", inside > 1f, inside > 1f ? "직진하면 지난다" : null);

            // 위험 구역과 겹치는지. 겹치는 자리는 둘 다 겪는 곳이다.
            for (int s = 0; s < storm.circles.Count; s++)
            {
                for (int d = 0; d < danger.circles.Count; d++)
                {
                    float gap = Vector3.Distance(storm.circles[s].center, danger.circles[d].center)
                                - (storm.circles[s].radius + danger.circles[d].radius);
                    Debug.Log($"[폭풍검증] {storm.circles[s].name} ↔ {danger.circles[d].name} — " +
                              $"간격 {gap:F0} km ({(gap < 0f ? "겹친다" : "떨어져 있다")})");
                }
            }
        }

        /// <summary>세 번의 조우 중 몇 번이 폭풍인지, 우회하면 어떻게 바뀌는지.</summary>
        private static void CheckSplit(
            StormZone storm, PirateEventScheduler scheduler, VoyageRoute route, RouteEditor editor)
        {
            route.ClearWaypoints();
            scheduler.ResetTriggers();
            scheduler.Evaluate();

            int storms = scheduler.PlannedStorms();
            int pirates = scheduler.PlannedPirates();

            Verdict.Say(Tag,
                "직진 — 발동 지점 " +
                $"[{string.Join(", ", System.Array.ConvertAll(scheduler.triggerProgress, t => (t * 100f).ToString("F0") + "%"))}] / " +
                $"해적 {pirates} · 폭풍 {storms}",
                storms == 1,
                storms == 1 ? "한 번이 폭풍" : null);
            Debug.Log($"[폭풍검증] 직진 문구 — {editor.BuildReadout()}");

            // 폭풍만 비켜 간다.
            //
            // 크게 돌면 폭풍만 피하는 게 아니라 위험 구역까지 함께 빠져나가 조우가 줄어든다.
            // 그러면 "폭풍 대신 해적"이 아니라 "둘 다 안 만남"이 되어 값이 왜곡된다.
            // 그래서 폭풍을 벗어나는 가장 짧은 항로를 찾아 그것으로 잰다.
            DangerZone.Circle circle = storm.circles[0];
            Vector3 start = route.StartPoint;
            Vector3 axis = (route.EndPoint - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);

            float offset = Vector3.Dot(circle.center - start, side);
            Vector3 outward = offset >= 0f ? -side : side;

            List<Vector3> cheapest = null;
            float cheapestDistance = float.PositiveInfinity;
            for (float push = 1.0f; push <= 1.6f; push += 0.01f)
            {
                Vector3 point = circle.center + outward * (circle.radius * push);
                var candidate = new List<Vector3> { new Vector3(point.x, 0f, point.z) };
                route.SetWaypoints(candidate);

                if (storm.InsideDistance > 0.01f)
                {
                    continue;
                }

                if (route.Distance < cheapestDistance)
                {
                    cheapestDistance = route.Distance;
                    cheapest = candidate;
                }
            }

            if (cheapest == null)
            {
                Verdict.Say(Tag, "폭풍 우회 — 경유점 하나로는 벗어날 수 없다", false);
                route.ClearWaypoints();
                return;
            }

            route.SetWaypoints(cheapest);
            scheduler.ResetTriggers();
            scheduler.Evaluate();

            int stormsAfter = scheduler.PlannedStorms();
            int piratesAfter = scheduler.PlannedPirates();

            int totalAfter = scheduler.triggerProgress.Length;

            // 확인할 것은 "폭풍이 해적으로 바뀌었는가"이지 총량이 같은가가 아니다.
            // 폭풍을 피하려 옆으로 밀면 그 항로가 다른 위험 구역을 더 지날 수 있고,
            // 그러면 조우가 늘어난다 — 두 구역이 같은 지도 위에 있으니 당연한 결과다.
            bool swapped = stormsAfter == 0 && totalAfter >= storms + pirates;

            Debug.Log($"[폭풍검증] 최소 우회 — 폭풍 통과 {storm.InsideDistance:F0} km / " +
                      $"해적 {piratesAfter} · 폭풍 {stormsAfter} / 총 {totalAfter}회 / " +
                      $"{(stormsAfter == 0 ? "폭풍은 사라졌다" : "폭풍이 남았다")}");
            Verdict.Say(Tag,
                $"조우 총량 유지 — {storms + pirates}회 → {totalAfter}회",
                swapped,
                swapped ? "폭풍이 사라졌고 해적은 줄지 않았다" : "해적까지 함께 사라졌다");
            Debug.Log($"[폭풍검증] 폭풍 우회 문구 — {editor.BuildReadout()}");

            float detourCost = route.DetourDistance * 19.8f;
            Debug.Log($"[폭풍검증] 폭풍만 피하는 대가 — 우회 {route.DetourDistance:F0} km / " +
                      $"{ContractLedger.FormatAmount(-detourCost)}");

            route.ClearWaypoints();
            scheduler.ResetTriggers();
        }

        /// <summary>지도와 미니맵에 실제로 그려지는지. 두 화면이 같은 카메라라 하나면 된다.</summary>
        private static void CheckRendering(StormZone storm)
        {
            var holder = GameObject.Find("Storm Zones");
            if (holder == null)
            {
                Verdict.Say(Tag, "표시 — 'Storm Zones' 오브젝트가 없다", false);
                return;
            }

            int drawn = 0;
            foreach (Renderer renderer in holder.GetComponentsInChildren<Renderer>(true))
            {
                Color colour = renderer.sharedMaterial.GetColor("_BaseColor");
                Debug.Log($"[폭풍검증] 표시 — {renderer.name} / 색 " +
                          $"#{ColorUtility.ToHtmlStringRGB(colour)} α {colour.a:F2} / " +
                          $"지름 {renderer.bounds.size.x:F0} km");
                drawn++;
            }

            Verdict.Say(Tag, $"원판 {drawn}개 (구역 {storm.circles.Count}개)", drawn == storm.circles.Count);
        }
    }
}
