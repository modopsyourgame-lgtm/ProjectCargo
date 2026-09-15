using System;
using System.Collections.Generic;
using System.Reflection;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 균형 수치의 <b>코드 기본값과 씬 직렬화 값이 다른지</b> 본다.
    ///
    /// 유니티는 컴포넌트를 씬에 심는 순간 그때의 필드 값을 직렬화한다. 그 뒤로 코드의
    /// 기본값을 바꿔도 이미 심긴 것은 안 바뀐다. 그래서 코드를 읽고 값을 안다고 믿으면 틀린다.
    ///
    /// 이 세션에서 같은 자리에 두 번 걸렸다.
    ///   연료 — 코드 3.1 / 씬 3.1이었는데, 코드만 5.5로 고치고 씬을 안 구웠으면 안 바뀔 뻔했다.
    ///   조우 간격 — 코드 890 / 씬 548. 890으로 읽고 "조우 상한은 안 물린다"고 계획에 적었는데
    ///               실제로는 물리고 있었다. 가장 위험한 계약에서 231 km가 위험으로 안 세어지고
    ///               있었고, 그걸 사후에야 잡았다.
    ///
    /// 두 번 걸렸으면 세 번째도 걸린다. 사람이 매번 씬을 열어 대조하는 방식으로는 안 된다.
    ///
    /// 다르게 두는 것이 맞는 필드도 있다. 그때는 <see cref="SceneOverridesAttribute"/>로
    /// 이유와 함께 표시하고 세는 데서 뺀다 — 명단 검사와 같은 모양이다.
    /// 표시 없이 다른 것만 실패로 센다. 표시는 면제가 아니라 <b>기록</b>이다.
    /// </summary>
    public static class SceneDefaultsCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "씬기본값";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>
        /// 대조할 컴포넌트. 균형 도장이 해시하는 파일들이 들고 있는 것들이다 —
        /// 그 파일이 균형에 닿는다고 이미 판단해 둔 목록이라 여기서 다시 고르지 않는다.
        /// </summary>
        private static readonly Type[] Watched =
        {
            typeof(ContractLedger),
            typeof(DangerZone),
            typeof(StormZone),
            typeof(LandMass),
            typeof(StormTrigger),
            typeof(ContractBoard),
            typeof(CargoCatalog),
        };

        private static int failures;

        [MenuItem("Tools/Voyage/Run Scene Defaults Check")]
        public static void Run()
        {
            failures = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var mismatched = new List<string>();
            var marked = new List<string>();
            int compared = 0;
            int found = 0;

            var probe = new GameObject("Defaults Probe");
            probe.SetActive(false);

            try
            {
                foreach (Type type in Watched)
                {
                    var live = UnityEngine.Object.FindFirstObjectByType(type, FindObjectsInactive.Include)
                        as MonoBehaviour;

                    if (live == null)
                    {
                        Report($"{type.Name} 을 씬에서 찾지 못했다", false);
                        continue;
                    }

                    found++;

                    // 갓 붙인 컴포넌트가 코드 기본값을 그대로 든다. 그것과 견준다.
                    var fresh = probe.AddComponent(type) as MonoBehaviour;

                    foreach (FieldInfo field in type.GetFields(
                                 BindingFlags.Public | BindingFlags.Instance))
                    {
                        if (!IsNumber(field.FieldType))
                        {
                            continue;
                        }

                        compared++;

                        object sceneValue = field.GetValue(live);
                        object codeValue = field.GetValue(fresh);

                        if (Equals(sceneValue, codeValue))
                        {
                            continue;
                        }

                        var note = field.GetCustomAttribute<SceneOverridesAttribute>();
                        string line = $"{type.Name}.{field.Name} — 코드 {codeValue} / 씬 {sceneValue}";

                        if (note != null)
                        {
                            marked.Add($"{line} (표시됨: {note.Why})");
                            continue;
                        }

                        mismatched.Add(line);
                    }

                    UnityEngine.Object.DestroyImmediate(fresh);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(probe);
            }

            foreach (string one in marked)
            {
                Debug.Log($"[씬기본값] 다르게 두기로 한 것 — {one}");
            }

            foreach (string one in mismatched)
            {
                Debug.Log($"[씬기본값] 어긋남 — {one}");
            }

            Report($"이 검사가 실제로 대조했다 — 컴포넌트 {found}/{Watched.Length}개 / 필드 {compared}개",
                   found == Watched.Length && compared > 0);

            Report($"코드 기본값과 씬 값이 같다 — 표시 없이 어긋난 것 {mismatched.Count}개 " +
                   $"[{string.Join(", ", mismatched)}] / 다르게 두기로 표시한 것 {marked.Count}개 " +
                   "(코드를 읽고 값을 안다고 믿으면 틀린다. 씬이 진실이다)",
                   mismatched.Count == 0);

            CheckWaypointLimit();
            CheckBaselineFresh();
            CheckContractStartsOnFloor();

            Debug.Log($"[씬기본값] 끝 — 실패 {failures}건");
        }

        /// <summary>
        /// 씬에 담긴 바닥 항로가 지금 지도와 맞는지.
        ///
        /// 바닥 항로는 굽는 자리에서 한 번 구해 담아 둔다. 그래서 지도를 고치고 안 구우면
        /// <b>조용히 거짓이 된다</b> — 항구를 옮기거나 육지 꼭짓점을 하나 건드리면 바닥 항로가
        /// 달라지는데 담긴 값은 그대로다. 화면의 "예상 조우"와 균형 검사의 사다리 바닥이
        /// 동시에 틀리고, 둘 다 그럴듯한 수를 낸다.
        ///
        /// 그래서 만들 때 쓴 입력의 지문을 함께 담고 여기서 대조한다.
        /// world.json이 씬 해시를 들고 다니는 것과 같은 방식이다.
        /// </summary>
        /// <summary>
        /// 계약이 시작될 때 항로가 <b>바닥 항로</b>에서 서는가.
        ///
        /// 5-5 전에는 여기가 직선이었고, 그 직선은 네 쌍에서 육지를 가로지른다.
        /// 배는 육지를 막지 않으므로 플레이어는 아무것도 안 해도 관통 항로 위에 있었다.
        /// Singapore–Colombo에서 관통은 바닥보다 45 km 짧고 조우가 한 번 적고
        /// 무개입 시간당 순수익이 5.9 천$ 높았다 — 짧고 싸고 덜 위험했다.
        ///
        /// 캐시가 없으면 직선으로 되돌아갈 수밖에 없다(런타임에 탐색은 못 한다).
        /// 그 되돌아감이 <b>조용히</b> 지나가면 지금 고친 문제가 그대로 돌아오므로,
        /// ContractFlow가 이유를 남기고 여기서 판정한다.
        /// </summary>
        private static void CheckContractStartsOnFloor()
        {
            var flow = UnityEngine.Object.FindFirstObjectByType<ContractFlow>();
            var route = UnityEngine.Object.FindFirstObjectByType<VoyageRoute>();

            if (flow == null || route == null)
            {
                Report("계약 시작 항로 — ContractFlow나 VoyageRoute를 씬에서 못 찾았다", false);
                return;
            }

            Report("계약 시작 항로가 바닥 항로 캐시를 든다 — " +
                   $"{(flow.baseline != null ? "든다" : "안 든다")} " +
                   "(없으면 직선으로 출항하고, 그 직선은 네 쌍에서 육지를 가로지른다)",
                   flow.baseline != null);

            flow.ApplyFloorRoute();

            var land = UnityEngine.Object.FindFirstObjectByType<LandMass>();
            float crossing = land != null ? land.MeasureInside(route.Points) : -1f;

            Report($"계약 시작 항로를 못 세우면 조용히 넘어가지 않는다 — " +
                   $"불평 {(flow.FloorRouteComplaint ?? "없음")}",
                   flow.FloorRouteComplaint == null);

            Report($"계약 시작 항로가 육지를 안 지난다 — {crossing:F3} km " +
                   $"(경유점 {route.waypoints.Count}개 / 항행 {route.Distance:F0} km)",
                   crossing >= 0f && crossing < 0.001f);

            // 해안에서 띄워 구웠는가 — 되미는 거리(LandMass.CoastClearance)만큼 안쪽을 육지로 쳐도 0이어야 한다.
            // 접해 있으면 1x 의 배가 걸음마다 되밀린다(VoyageSimulationCheck 가 되밀림 수로 잰다).
            float hugging = land != null ? land.MeasureInside(route.Points, LandMass.CoastClearance) : -1f;
            Report($"계약 시작 항로가 해안에서 띄워져 있다 — 해안 {LandMass.CoastClearance:F1} unit 안쪽을 육지로 쳐도 " +
                   $"{hugging:F3} km (굽는 자와 되미는 자가 같은 수를 쓴다)",
                   hugging >= 0f && hugging < 0.001f);

            // ── 반대 방향 계약도 같은 항로인가 ────────────────────────────
            //
            // 캐시는 쌍마다 한 줄(Singapore→Colombo 순서)이고 Find 는 순서를 안 가린다. 그래서
            // Colombo→Singapore 계약에 담긴 순서 그대로 얹으면 배가 도착항 앞 점부터 들러 출발항 앞 점으로
            // 되돌아오는 지그재그가 됐다 — 항행 거리가 수천 km 늘어난다. 첫 계약은 늘 Singapore 출발이라
            // 위 판정은 못 봤고, 2026-09-14 검토가 잡았다. 경유점이 둘 이상인 쌍에서만 드러나므로
            // 그런 쌍을 골라 잰다(굽기 뒤 Singapore–Colombo 가 3개다).
            {
                PortMarker forwardOrigin = route.origin;
                PortMarker forwardDestination = route.destination;
                float forwardKm = route.Distance;
                int forwardCount = route.waypoints.Count;

                route.origin = forwardDestination;
                route.destination = forwardOrigin;
                flow.ApplyFloorRoute();
                float reverseKm = route.Distance;
                float reverseCrossing = land != null ? land.MeasureInside(route.Points) : -1f;

                Report($"반대 방향 계약도 같은 바닥 항로다 — " +
                       $"{forwardOrigin.portName}→{forwardDestination.portName} {forwardKm:F1} km / " +
                       $"{forwardDestination.portName}→{forwardOrigin.portName} {reverseKm:F1} km / " +
                       $"경유점 {forwardCount}개 / 육지 {reverseCrossing:F3} km " +
                       "(담긴 순서 그대로 얹으면 지그재그가 되어 수천 km 늘어난다)",
                       forwardCount >= 2 && Mathf.Abs(reverseKm - forwardKm) < 1f
                       && reverseCrossing >= 0f && reverseCrossing < 0.001f);

                route.origin = forwardOrigin;
                route.destination = forwardDestination;
                flow.ApplyFloorRoute();
            }

            // ── 두 거리가 갈렸는지, 그리고 균형값이 안 움직이는지 ──────────
            //
            // TotalSailedDistance(연료)를 걸음 크기가 아니라 실제 변위로 세게 바꿨다.
            // 육지에 안 닿는 항로에서는 되밀림이 없어 두 셈이 같아야 한다 —
            // 같지 않으면 <b>균형값이 통째로 움직인다.</b>
            var shipForFuel = UnityEngine.Object.FindFirstObjectByType<ShipController>();
            if (shipForFuel != null && land != null)
            {
                flow.ApplyFloorRoute();
                shipForFuel.ResetToStart();

                Vector3 previous = shipForFuel.transform.position;
                float displaced = 0f;
                int guard = 0;

                while (!shipForFuel.IsDocked && guard++ < 400000)
                {
                    shipForFuel.Advance(0.1f);
                    displaced += Vector3.Distance(previous, shipForFuel.transform.position);
                    previous = shipForFuel.transform.position;
                }

                float counted = shipForFuel.TotalSailedDistance;
                float gap = Mathf.Abs(counted - displaced);

                Report($"바닥 항로에서 연료가 세는 거리와 실제 이동이 같다 — " +
                       $"세는 거리 {counted:N1} km / 실제 {displaced:N1} km / 차이 {gap:F3} km " +
                       "(육지에 안 닿으면 되밀림이 없어 같아야 한다. 다르면 균형값이 움직인다)",
                       gap < 1f);

                Report($"바닥 항로에서 항행 거리가 항로 거리와 같다 — " +
                       $"항행 {counted:N1} km / 항로 {route.Distance:N1} km " +
                       "(항로를 벗어나면 연료가 늘어야 하고, 안 벗어나면 같아야 한다)",
                       Mathf.Abs(counted - route.Distance) < 2f);

                flow.ApplyFloorRoute();
                shipForFuel.ResetToStart();
            }

            // 계약 목록과 출항 화면이 <b>같은 항로</b>를 말하는지. 5-5 전에는 목록이 바닥 항로를
            // 읽어 "조우 4회"라 적는데 출항하면 직선이라 3회가 떴다. 같은 계약인데 두 화면이
            // 다른 항로를 보고 있었다.
            var zone = UnityEngine.Object.FindFirstObjectByType<DangerZone>();
            var board = UnityEngine.Object.FindFirstObjectByType<ContractBoard>();

            if (zone != null && board != null && flow.baseline != null
                && route.origin != null && route.destination != null)
            {
                ContractBaseline.Entry listed =
                    flow.baseline.Find(route.origin.portName, route.destination.portName);

                int sailing = zone.ExpectedEvents;
                int shown = listed != null ? listed.events : -1;

                Report($"계약 목록과 출항 화면이 같은 조우를 말한다 — " +
                       $"목록 {shown}회 / 출항 {sailing}회 " +
                       $"(통과 {zone.InsideDistance:F0} km / 항행 {route.Distance:F0} km) " +
                       "(다르면 같은 계약을 두 화면이 다른 항로로 보고 있는 것이다)",
                       shown == sailing);
            }
        }

        private static void CheckBaselineFresh()
        {
            var baseline = UnityEngine.Object.FindFirstObjectByType<ContractBaseline>();
            var ports = UnityEngine.Object.FindFirstObjectByType<PortRegistry>();
            var land = UnityEngine.Object.FindFirstObjectByType<LandMass>();
            var zone = UnityEngine.Object.FindFirstObjectByType<DangerZone>();
            var storm = UnityEngine.Object.FindFirstObjectByType<StormZone>();

            if (baseline == null)
            {
                Report("바닥 항로가 씬에 있다 — 없다 " +
                       "(계약 화면이 직선으로 되돌아가고, 그 직선은 4쌍에서 갈 수 없는 길이다)",
                       false);
                return;
            }

            int pairs = ports != null ? ports.Count * (ports.Count - 1) / 2 : 0;
            Report($"바닥 항로가 쌍마다 있다 — {baseline.entries.Count}개 / 기대 {pairs}개",
                   pairs > 0 && baseline.entries.Count == pairs);

            bool fresh = baseline.Matches(ports, land, zone, storm, out string complaint);
            Report("바닥 항로가 지금 지도와 맞는다" + (fresh ? string.Empty : $" — {complaint}"),
                   fresh);
        }

        /// <summary>
        /// 경유점 한도를 <b>씬 밖에서 따로 정한 자리</b>가 없는지.
        ///
        /// 이 값은 "플레이어가 그릴 수 있는 항로"의 상한이라, 균형 측정이 이보다 크게 잡으면
        /// 플레이어가 낼 수 없는 항로를 최저 비용으로 보고한다. 실제로 StormBalanceCheck
        /// 두 자리가 씬을 안 읽고 5를 박아 두고 있었다.
        ///
        /// 지금은 어긋나도 값이 안 움직인다(한도 3~5에서 완전 우회·폭풍 탈출이 동일).
        /// 육지가 항로를 좁혀 최적해가 경유점 셋이면 충분해졌기 때문이다.
        /// 목이 늘면(6-4) 다시 물기 시작하고, 그때는 어긋남이 값으로 나타난다.
        /// </summary>
        private static void CheckWaypointLimit()
        {
            var editor = UnityEngine.Object.FindFirstObjectByType<RouteEditor>();
            if (editor == null)
            {
                Report("경유점 한도 — 씬에서 RouteEditor를 찾지 못했다", false);
                return;
            }

            // RouteOptimizer의 기본값. 인자를 안 넘긴 호출이 있으면 이 값이 쓰인다.
            const int OptimizerDefault = 5;

            Report($"경유점 한도가 한 곳에서만 정해진다 — 씬 {editor.maxWaypoints}개 / " +
                   $"RouteOptimizer 기본값 {OptimizerDefault}개 " +
                   "(균형 측정이 씬보다 크게 잡으면 플레이어가 못 그리는 항로를 최저로 보고한다)",
                   editor.maxWaypoints == OptimizerDefault);
        }

        private static bool IsNumber(Type type) =>
            type == typeof(float) || type == typeof(int) || type == typeof(bool);

        private static void Report(string message, bool passed)
        {
            if (!passed)
            {
                failures++;
            }

            Verdict.Say(Tag, message, passed);
        }
    }
}
