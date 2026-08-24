using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 운항 비용만으로 계약이 무의미해지지 않는지 잰다.
    ///
    /// 기준은 "플레이어가 그릴 수 있는 가장 긴 항로에서도 이송비 − 연료 − 인건이 남는가"다.
    /// 약탈과 수리는 빼고 본다 — 그건 플레이어가 막을 수 있는 몫이고,
    /// 여기서 묻는 것은 "돌아가는 것 자체가 계약을 삼키는가"이기 때문이다.
    ///
    /// 최댓값은 가정하지 않고 찾는다. 경유점 다섯 개를 어디든 놓아 보며 가장 긴 항로를 만든다 —
    /// 짐작으로 "이쯤이 최대겠지" 하면 그보다 긴 길을 찾은 플레이어에게 균형이 무너진다.
    /// </summary>
    public static class OperatingCostCheck
    {
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        private const int MaxWaypoints = 5;
        private const int Restarts = 60;

        [MenuItem("Tools/Voyage/Run Operating Cost Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var mapCamera = Object.FindFirstObjectByType<TopDownCameraController>();

            if (route == null || ledger == null || mapCamera == null)
            {
                Debug.LogError("[운항비] 컴포넌트를 찾지 못했다.");
                return;
            }

            float contractKm = route.ContractDistance;
            float shipping = contractKm * ledger.shippingPerKm * ledger.ShippingMultiplier;
            float crew = contractKm * ledger.crewPerKm;

            Debug.Log($"[운항비] 단가 — 이송 {ledger.shippingPerKm:0.##}/km (계약 거리) / " +
                      $"연료 {ledger.fuelPerKm:0.##}/km (항행 거리) / " +
                      $"인건 {ledger.crewPerKm:0.##}/km (계약 거리)");
            Debug.Log($"[운항비] 계약 — 거리 {contractKm:F0} km / " +
                      $"이송비 {ContractLedger.FormatAmount(shipping)} / " +
                      $"인건비 {ContractLedger.FormatAmount(-crew)} (고정)");

            // 지도 안 — 바다 평면 안쪽. 여기가 정상적으로 그릴 수 있는 범위다.
            float mapHalf = mapCamera.mapHalfSize;
            Measure(route, ledger, "지도 안", mapHalf, mapHalf, shipping, crew, contractKm);

            // 경유점을 지도 안으로 묶기 전이라면 여기까지 늘어났다는 기록.
            //
            // 최대 줌아웃에서는 바다 평면 밖도 눌렸다. 지금은 RouteEditor가 경계에서 잡으므로
            // 플레이어가 만들 수 없는 항로지만, 값은 계속 찍어 둔다 —
            // 묶기를 풀면 균형이 어디까지 무너지는지가 여기 남아 있어야 한다.
            float viewHalfWidth = mapCamera.maxSize * (16f / 9f);
            Measure(route, ledger, "묶기 전이었다면 (참고)", viewHalfWidth, mapHalf, shipping, crew,
                    contractKm, verdict: false);

            route.ClearWaypoints();
        }

        private static void Measure(
            VoyageRoute route, ContractLedger ledger, string label,
            float halfX, float halfZ, float shipping, float crew, float contractKm,
            bool verdict = true)
        {
            List<Vector3> longest = FindLongest(route, halfX, halfZ);
            route.SetWaypoints(longest);
            float sailed = route.Distance;
            route.ClearWaypoints();

            float fuel = sailed * ledger.fuelPerKm;
            float basic = shipping - fuel - crew;

            // 이 거리에서 기본 수지가 0이 되는 연료 단가.
            float breakEvenFuel = sailed <= 0f ? 0f : (shipping - crew) / sailed;

            // 지금 단가에서 기본 수지가 0이 되는 항행 거리.
            float breakEvenKm = ledger.fuelPerKm <= 0f ? 0f : (shipping - crew) / ledger.fuelPerKm;

            Debug.Log($"[운항비] === {label} (경유점 {MaxWaypoints}개 최대 우회) ===");
            Debug.Log($"[운항비]   범위 x ±{halfX:F0} / z ±{halfZ:F0} / " +
                      $"항행 {sailed:F0} km (계약의 {sailed / contractKm:F1}배)");
            Debug.Log($"[운항비]   기본 수지 — 이송 {ContractLedger.FormatAmount(shipping)} / " +
                      $"연료 {ContractLedger.FormatAmount(-fuel)} / " +
                      $"인건 {ContractLedger.FormatAmount(-crew)} → " +
                      $"{ContractLedger.FormatAmount(basic)}");
            Debug.Log($"[운항비]   손익분기 — 연료 단가 {breakEvenFuel:0.00}/km 이하 / " +
                      $"또는 지금 단가에서 항행 {breakEvenKm:F0} km " +
                      $"(계약의 {breakEvenKm / contractKm:F1}배)까지");
            Debug.Log($"[운항비] {label} — 최대 우회에서도 남는가: " +
                      $"{(basic > 0f ? "예" : "아니오")}" +
                      $"{(verdict ? $" / {(basic > 0f ? "통과" : "실패")}" : " (참고)")}");
        }

        /// <summary>경유점 다섯 개로 만들 수 있는 가장 긴 항로. 무작위 시작 + 패턴 탐색.</summary>
        private static List<Vector3> FindLongest(VoyageRoute route, float halfX, float halfZ)
        {
            var random = new System.Random(12345);
            List<Vector3> best = null;
            float bestLength = 0f;

            for (int attempt = 0; attempt < Restarts; attempt++)
            {
                var points = new List<Vector3>();
                for (int i = 0; i < MaxWaypoints; i++)
                {
                    points.Add(new Vector3(
                        (float)(random.NextDouble() * 2.0 - 1.0) * halfX, 0f,
                        (float)(random.NextDouble() * 2.0 - 1.0) * halfZ));
                }

                Refine(route, points, halfX, halfZ);

                route.SetWaypoints(points);
                if (route.Distance > bestLength)
                {
                    bestLength = route.Distance;
                    best = new List<Vector3>(points);
                }
            }

            route.ClearWaypoints();
            return best ?? new List<Vector3>();
        }

        /// <summary>한 점씩 네 방향으로 밀어 보고 길어지면 옮긴다. RouteOptimizer와 같은 방식의 반대 방향이다.</summary>
        private static void Refine(VoyageRoute route, List<Vector3> points, float halfX, float halfZ)
        {
            float step = 1000f;

            for (int pass = 0; pass < 120 && step > 1f; pass++)
            {
                bool improved = false;

                for (int i = 0; i < points.Count; i++)
                {
                    for (int dim = 0; dim < 2; dim++)
                    {
                        for (int sign = -1; sign <= 1; sign += 2)
                        {
                            Vector3 original = points[i];

                            route.SetWaypoints(points);
                            float before = route.Distance;

                            Vector3 moved = original;
                            if (dim == 0)
                            {
                                moved.x = Mathf.Clamp(moved.x + sign * step, -halfX, halfX);
                            }
                            else
                            {
                                moved.z = Mathf.Clamp(moved.z + sign * step, -halfZ, halfZ);
                            }

                            points[i] = moved;
                            route.SetWaypoints(points);

                            if (route.Distance > before)
                            {
                                improved = true;
                            }
                            else
                            {
                                points[i] = original;
                            }
                        }
                    }
                }

                if (!improved)
                {
                    step *= 0.5f;
                }
            }
        }
    }
}
