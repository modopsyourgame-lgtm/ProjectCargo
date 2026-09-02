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
    /// 약탈과 수리는 빼고 본다 — 그건 플레이어가 막을 수 있는 몫이고,
    /// 여기서 묻는 것은 "돌아가는 것 자체가 계약을 삼키는가"이기 때문이다.
    ///
    /// ── 이 검사는 한때 단가를 거꾸로 결정했다 ──────────────────────────
    ///
    /// 전에는 "지도 안에서 만들 수 있는 가장 긴 항로에서도 남는가"를 판정으로 삼았다.
    /// 그 항로는 계약 거리의 11배(30,099 km)이고, 그걸 통과시키는 연료 단가의 상한이
    /// $3.19였다. 그래서 연료가 $3.1로 정해져 있었다 — <b>판정이 세계를 잰 게 아니라
    /// 단가가 판정을 따라간 것이다.</b> 그 결과 항해가 공짜에 가까워져(이송비의 7%)
    /// 유지비라는 개념 자체가 사라졌다.
    ///
    /// 계약의 11배를 도는 것은 선택이 아니라 조작 실수의 상한이다. 판정이 재야 하는 것은
    /// <b>플레이어가 의도해서 고를 수 있는 최악</b>이고, 그건 모든 구역을 피하는 완전 우회다.
    /// 그 판정은 실제 항로를 최적화로 찾아야 해서 느린 쪽(BalanceLeverSweep)에 있다.
    ///
    /// <b>앞으로 단가를 이 검사에 맞추지 말 것.</b> 여기서는 값만 낸다.
    ///
    /// 파산이 게임 끝도 아니다. 빚 상태에서는 가까운 항구와 싼 화물만 뜨는 회복 경로가
    /// 이미 있다(ContractBoard). 헤매서 손해 보는 것은 회복 가능한 실수다.
    ///
    /// 여기서 내는 "여기서부터는 손해"라는 선은 판정이 아니라 알아 둘 값이다 —
    /// 다음에 단가를 만질 때 어디까지 갈 수 있는지가 그 선에 있다.
    /// </summary>
    public static class OperatingCostCheck
    {
        /// <summary>
        /// 운항비가 <b>무엇에 비례하는지</b>. 이 검사에 남은 유일한 판정이다.
        ///
        /// 연료는 실제로 달린 거리에, 인건비는 계약 거리에 걸린다. 그 구분이 이 게임의
        /// 우회 결정을 만든다 — 돌아가면 연료만 늘고 인건비는 그대로다. 둘을 같은 거리에
        /// 걸면 우회 비용이 두 배로 잡혀 균형표가 통째로 어긋난다.
        /// 실제로 5-1에서 인건비가 항행 거리에 걸려 있어 한 번 어긋난 적이 있다.
        ///
        /// 균형 판정(의도해서 고를 수 있는 최악에서도 남는가)은 실제 항로를 최적화로 찾아야
        /// 해서 느린 쪽(BalanceLeverSweep)에 있다. 여기서는 식만 본다.
        /// </summary>
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "운항비";
        private static void CheckWhatScalesWithWhat(ContractLedger ledger, VoyageRoute route)
        {
            float contractKm = route.ContractDistance;
            float sailedKm = contractKm * 2f;

            float expected = sailedKm * ledger.fuelPerKm + contractKm * ledger.crewPerKm;
            float actual = ledger.OperatingCostFor(sailedKm);

            // 연료만 두 배가 되어야 한다. 인건비가 따라 늘면 둘 다 항행 거리에 걸린 것이다.
            float single = ledger.OperatingCostFor(contractKm);
            float grew = actual - single;
            float fuelOnly = contractKm * ledger.fuelPerKm;

            Debug.Log($"[운항비] 무엇에 비례하나 — 계약 {contractKm:F0} km를 두 배로 달리면 " +
                      $"운항비 {ContractLedger.FormatAmount(-single)} → {ContractLedger.FormatAmount(-actual)} / " +
                      $"늘어난 몫 {ContractLedger.FormatAmount(-grew)} / " +
                      $"연료만 늘었다면 {ContractLedger.FormatAmount(-fuelOnly)}");

            Verdict.Say(Tag,
                "돌아가면 연료만 는다 — 연료는 항행 거리 · 인건비는 계약 거리",
                Mathf.Abs(actual - expected) < 1f && Mathf.Abs(grew - fuelOnly) < 1f);
        }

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
            CheckWhatScalesWithWhat(ledger, route);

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
            // 판정하지 않는다. 여기서 재는 것은 조작 실수의 상한이지 플레이어의 선택이 아니다.
            // "의도해서 고를 수 있는 최악에서도 남는가"는 BalanceLeverSweep이 실제 항로로 본다.
            Debug.Log($"[운항비] {label} — 이 항로에서도 남는가: " +
                      $"{(basic > 0f ? "예" : "아니오")} (참고 — 여기서부터는 손해라는 선이다)");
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
