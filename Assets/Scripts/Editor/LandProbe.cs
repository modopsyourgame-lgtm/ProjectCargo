using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 육지를 넣으면 회피가 실제로 비싸지는지 값으로 본다. <b>계획을 위한 임시 도구다.</b>
    ///
    /// "회피가 싼 것은 지도 구조 문제"라는 결론까지는 값으로 왔지만, 그 처방(육지·해협)이
    /// 실제로 듣는지는 아직 아무도 안 쟀다. 안 들으면 그 방향 자체가 틀린 것이고 그걸
    /// 먼저 알아야 한다 — 큰 작업을 추측 위에 올리지 않는다.
    ///
    /// 후보 배치 하나로만 잰다. 배치를 정하려는 게 아니라 <b>방향이 듣는지</b>를 보려는 것이다.
    /// 육지를 원으로 잡은 것도 그래서다 — 실제 육지는 오목한데(반도) 원으로는 못 그린다.
    /// 다만 "지날 수 없는 곳이 생기면 우회가 비싸지는가"는 원으로도 답이 나온다.
    /// </summary>
    [NotACheck("판정을 내지 않는다. 육지 방향이 듣는지 재는 임시 도구다")]
    public static class LandProbe
    {
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>
        /// 후보 육지. 말레이 반도와 수마트라만 놓는다 — 지금 항로가 실제로 가로지르는 자리다.
        ///
        /// 태국만 원과 말라카 해협 북부 원의 주석이 "이 원은 항로가 반도를 가로지르기 때문에
        /// 여기 있다"고 적어 둔 바로 그 지형이다. 인도 아대륙은 이번 측정에 안 넣는다 —
        /// Singapore–Colombo 축이 그쪽을 안 지나므로 답에 영향이 없다.
        /// </summary>
        private static readonly (string Name, float X, float Z, float Radius)[] LandCircles =
        {
            ("말레이 반도 남", 1180f, -120f, 190f),
            ("말레이 반도 중", 1080f, 240f, 200f),
            ("말레이 반도 북", 980f, 620f, 220f),
            ("크라 지협", 900f, 980f, 210f),
            ("수마트라 북", 780f, -560f, 240f),
            ("수마트라 중", 500f, -980f, 260f),
        };

        [MenuItem("Tools/Voyage/Probe Land Direction (느림)")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var zone = Object.FindFirstObjectByType<DangerZone>();
            var storm = Object.FindFirstObjectByType<StormZone>();
            var trigger = Object.FindFirstObjectByType<StormTrigger>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            var editor = Object.FindFirstObjectByType<RouteEditor>();

            if (route == null || zone == null || storm == null || trigger == null
                || ledger == null || registry == null || editor == null)
            {
                Debug.LogError("[육지] 구성 누락");
                return;
            }

            // 육지를 담을 자리. DangerZone을 하나 더 쓴다 — 원 합집합 셈이 그대로 필요하다.
            var landObject = new GameObject("Land Probe");
            DangerZone land = landObject.AddComponent<DangerZone>();
            land.route = route;
            foreach ((string name, float x, float z, float radius) in LandCircles)
            {
                land.circles.Add(new DangerZone.Circle
                {
                    name = name,
                    center = new Vector3(x, 0f, z),
                    radius = radius,
                });
            }

            try
            {
                CheckPortsAreAtSea(land, registry);
                CheckWhichRoutesCrossLand(route, land, registry);
                MeasureEscape(route, storm, land, trigger, ledger, editor, registry);
                MeasureTiers(route, zone, land, ledger, editor, registry);
            }
            finally
            {
                Object.DestroyImmediate(landObject);
                route.ClearWaypoints();
            }
        }

        /// <summary>항구가 육지 안에 들어가면 그 항구는 못 쓴다. 배치가 성립하는지 먼저 본다.</summary>
        private static void CheckPortsAreAtSea(DangerZone land, PortRegistry registry)
        {
            var inland = new List<string>();
            foreach (PortMarker port in registry.ports)
            {
                foreach (DangerZone.Circle circle in land.circles)
                {
                    if (Vector3.Distance(port.Position, circle.center) < circle.radius)
                    {
                        inland.Add($"{port.portName}({circle.name})");
                    }
                }
            }

            Debug.Log($"[육지] 후보 육지 {land.circles.Count}개 / " +
                      $"육지 안에 들어간 항구 {inland.Count}개" +
                      (inland.Count > 0 ? $" [{string.Join(", ", inland)}]" : string.Empty));
        }

        /// <summary>지금 직선 항로 중 무엇이 육지를 가로지르는지.</summary>
        private static void CheckWhichRoutesCrossLand(
            VoyageRoute route, DangerZone land, PortRegistry registry)
        {
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;
            int crossing = 0;

            for (int a = 0; a < registry.ports.Count; a++)
            {
                for (int b = a + 1; b < registry.ports.Count; b++)
                {
                    route.origin = registry.ports[a];
                    route.destination = registry.ports[b];
                    route.ClearWaypoints();

                    float through = land.MeasureInside(route.Points);
                    if (through <= 0f)
                    {
                        continue;
                    }

                    crossing++;
                    Debug.Log($"[육지]   직선이 육지를 가로지른다 — " +
                              $"{route.origin.portName}–{route.destination.portName} {through:F0} km");
                }
            }

            Debug.Log($"[육지] 15쌍 중 직선이 육지를 지나는 것 {crossing}개 " +
                      "(이 쌍들은 육지가 들어오면 직선 자체가 불가능해진다)");

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();
        }

        /// <summary>폭풍 탈출이 육지 때문에 얼마나 비싸지는지. 이 측정의 핵심이다.</summary>
        private static void MeasureEscape(
            VoyageRoute route, StormZone storm, DangerZone land, StormTrigger trigger,
            ContractLedger ledger, RouteEditor editor, PortRegistry registry)
        {
            route.origin = registry.Find("Singapore");
            route.destination = registry.Find("Colombo");
            route.ClearWaypoints();

            float contractKm = route.ContractDistance;
            float stormKm = storm.MeasureInside(route.Points);
            float crossCost = stormKm * trigger.damagePerInsideKm * ledger.repairPerHullDamage;

            float without = Escape(route, storm, land, editor, useLand: false);
            float with = Escape(route, storm, land, editor, useLand: true);

            Debug.Log($"[육지] 폭풍 탈출 (Singapore–Colombo) — 통과 비용 " +
                      $"{ContractLedger.FormatAmount(-crossCost)} / 폭풍 {stormKm:F0} km");
            Debug.Log($"[육지]   육지 없이 — +{without - contractKm:F0} km " +
                      $"{ContractLedger.FormatAmount(-ledger.DetourCostFor(without - contractKm))}");
            Debug.Log($"[육지]   육지 있으면 — +{with - contractKm:F0} km " +
                      $"{ContractLedger.FormatAmount(-ledger.DetourCostFor(with - contractKm))}" +
                      $" (배수 {(without > contractKm ? (with - contractKm) / (without - contractKm) : 0f):F1})");

            route.ClearWaypoints();
        }

        private static float Escape(
            VoyageRoute route, StormZone storm, DangerZone land,
            RouteEditor editor, bool useLand)
        {
            // 육지는 지날 수 없는 곳이다. 통과 거리에 큰 배수를 곱해 더하면, 한계값 안에
            // 머무르려면 육지를 아예 안 지나야 한다 — 별도의 제약 슬롯을 안 만들고
            // 지금 Minimise 그대로 쓸 수 있는지 보려는 것이기도 하다.
            System.Func<float> measure = useLand
                ? () => storm.MeasureInside(route.Points) + land.MeasureInside(route.Points) * 1000f
                : () => storm.MeasureInside(route.Points);

            List<Vector3> best = RouteOptimizer.Minimise(
                route, measure, 1f, editor.maxWaypoints,
                restarts: RouteOptimizer.BalanceRestarts / 4);

            if (best == null)
            {
                route.ClearWaypoints();
                return float.PositiveInfinity;
            }

            route.SetWaypoints(best);
            float km = route.Distance;
            route.ClearWaypoints();
            return km;
        }

        /// <summary>세 칸 폭이 육지로 벌어지는지.</summary>
        private static void MeasureTiers(
            VoyageRoute route, DangerZone zone, DangerZone land,
            ContractLedger ledger, RouteEditor editor, PortRegistry registry)
        {
            route.origin = registry.Find("Singapore");
            route.destination = registry.Find("Colombo");
            route.ClearWaypoints();

            float contractKm = route.ContractDistance;
            float raid = ledger.RaidLossPerEvent;

            float partialNo = Tier(route, zone, land, editor, 2, useLand: false);
            float fullNo = Tier(route, zone, land, editor, 1, useLand: false);
            float partialYes = Tier(route, zone, land, editor, 2, useLand: true);
            float fullYes = Tier(route, zone, land, editor, 1, useLand: true);

            Report("육지 없이", contractKm, partialNo, fullNo, raid, ledger);
            Report("육지 있으면", contractKm, partialYes, fullYes, raid, ledger);

            route.ClearWaypoints();
        }

        private static void Report(
            string label, float contractKm, float partialKm, float fullKm,
            float raid, ContractLedger ledger)
        {
            float partial = ledger.DetourCostFor(partialKm - contractKm);
            float full = ledger.DetourCostFor(fullKm - contractKm);
            float width = raid > 0f ? (full - partial) / raid - partial / raid : 0f;

            Debug.Log($"[육지] 세 칸 ({label}) — 부분 +{partialKm - contractKm:F0} km " +
                      $"{ContractLedger.FormatAmount(-partial)} / 완전 +{fullKm - contractKm:F0} km " +
                      $"{ContractLedger.FormatAmount(-full)} / " +
                      $"경계 {partial / raid:F3}~{(full - partial) / raid:F3} / 폭 {width:F3} " +
                      "(겨냥 가능 최소 0.280)");
        }

        private static float Tier(
            VoyageRoute route, DangerZone zone, DangerZone land,
            RouteEditor editor, int events, bool useLand)
        {
            float limit = (events - zone.baseEvents + 1) * zone.kilometresPerEvent;

            System.Func<float> measure = useLand
                ? () => zone.InsideDistance + land.MeasureInside(route.Points) * 1000f
                : () => zone.InsideDistance;

            List<Vector3> best = RouteOptimizer.Minimise(
                route, measure, limit, editor.maxWaypoints,
                restarts: RouteOptimizer.BalanceRestarts / 4);

            if (best == null)
            {
                route.ClearWaypoints();
                return float.PositiveInfinity;
            }

            route.SetWaypoints(best);
            float km = route.Distance;
            route.ClearWaypoints();
            return km;
        }
    }
}
