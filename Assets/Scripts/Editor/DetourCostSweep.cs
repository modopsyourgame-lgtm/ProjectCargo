using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 조우 횟수를 줄이는 가장 싼 항로를 전수로 찾는다.
    ///
    /// 3-6에서는 "원을 감싸는" 항로로 우회 비용을 쟀다. 그건 한 가지 방식일 뿐이라
    /// 더 싼 길이 있으면 그때 잰 균형이 무너진다 — 실제로 폭풍 검증에서
    /// 경유점 하나로 훨씬 싸게 조우가 줄어드는 정황이 나왔다.
    ///
    /// 여기서는 경유점 하나를 지도 전역에 훑어 각 조우 횟수를 만드는 최저 비용을 찾는다.
    /// </summary>
    public static class DetourCostSweep
    {
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";
        private const float PerKm = 19.8f;

        [MenuItem("Tools/Voyage/Run Detour Cost Sweep")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var zone = Object.FindFirstObjectByType<DangerZone>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            if (zone == null || route == null)
            {
                Debug.LogError("[우회검증] 컴포넌트를 찾지 못했다.");
                return;
            }

            route.ClearWaypoints();
            float contract = route.ContractDistance;

            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            Vector3 axis = (end - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);
            float length = Vector3.Distance(start, end);

            var cheapest = new Dictionary<int, (float Km, float Fraction, float Offset)>();

            // 경유점 하나를 항로 위 위치 × 좌우 이탈로 훑는다.
            for (int f = 1; f < 100; f++)
            {
                float fraction = f / 100f;
                for (int o = -220; o <= 220; o += 2)
                {
                    float offset = o * 10f;
                    Vector3 point = start + axis * (length * fraction) + side * offset;
                    route.SetWaypoints(new List<Vector3> { new Vector3(point.x, 0f, point.z) });

                    int events = zone.ExpectedEvents;
                    float km = route.Distance;

                    if (!cheapest.TryGetValue(events, out var best) || km < best.Km)
                    {
                        cheapest[events] = (km, fraction, offset);
                    }
                }
            }

            route.ClearWaypoints();

            Debug.Log($"[우회검증] 경유점 1개로 각 조우 횟수를 만드는 최저 비용 " +
                      $"(직진 {contract:F0} km, 조우 {zone.ExpectedEvents}회)");

            var keys = new List<int>(cheapest.Keys);
            keys.Sort();
            keys.Reverse();

            foreach (int events in keys)
            {
                (float km, float fraction, float offset) = cheapest[events];
                float extra = km - contract;
                Debug.Log($"[우회검증]   {events}회 — 항행 {km:N0} km (+{extra:N0}) / " +
                          $"추가 비용 {ContractLedger.FormatAmount(-extra * PerKm)} / " +
                          $"경유점 {fraction * 100f:F0}% 지점, 옆으로 {offset:F0} km");
            }

            // 3-6에서 보고한 값과 대조한다.
            if (cheapest.TryGetValue(2, out var two))
            {
                float cost = (two.Km - contract) * PerKm;
                Debug.Log($"[우회검증] 2회 만들기 — 지금 {ContractLedger.FormatAmount(-cost)} / " +
                          $"3-6 보고값 -$6,112 / " +
                          $"{(cost > 5000f ? "통과 (보고값과 같은 수준)" : "실패 (훨씬 싼 길이 있다)")}");
            }

            if (cheapest.TryGetValue(1, out var one))
            {
                float cost = (one.Km - contract) * PerKm;
                Debug.Log($"[우회검증] 1회 만들기 — 지금 {ContractLedger.FormatAmount(-cost)} / " +
                          $"3-6 보고값 -$15,431 / " +
                          $"{(cost > 12000f ? "통과 (보고값과 같은 수준)" : "실패 (훨씬 싼 길이 있다)")}");
            }
        }
    }
}
