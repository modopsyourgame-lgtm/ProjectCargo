using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 균형 기준값을 파일로 뽑는다. 구조를 바꾸기 전과 후를 같은 자로 재기 위한 임시 도구다.
    ///
    /// 값을 옮기는 작업에서 가장 위험한 것은 "옮기다가 조용히 달라진 것"이다.
    /// 화면으로 훑어서는 $120,138과 $120,183을 구별하지 못한다.
    /// 그래서 부동소수 왕복 표기("R")로 적어 두고 파일을 통째로 비교한다 — 한 비트라도 다르면 걸린다.
    ///
    /// 재는 자는 하나여야 한다. 비교하는 두 상태를 서로 다른 코드로 재면 차이가 값에서 왔는지
    /// 자에서 왔는지 알 수 없다 — 여기를 고칠 때는 양쪽을 다시 재야 한다.
    /// </summary>
    public static class BaselineDump
    {
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>무개입 실력. BoardingCheck 측정값 — 조우 한 번당 1.2척을 털린다.</summary>
        private const float NoInterventionRaids = 1.2f;

        /// <summary>수리비 예시에 쓸 선체 손상. 단가만으로는 식이 맞는지 안 보인다.</summary>
        private const float SampleHullDamage = 10f;

        private static readonly StringBuilder Out = new StringBuilder();

        [MenuItem("Tools/Voyage/Dump Baseline")]
        public static void Run()
        {
            if (CompileGuard.Busy("Dump Baseline"))
            {
                return;
            }

            string path = ResolveOutputPath();
            if (path == null)
            {
                // 인자가 안 넘어간 채로 조용히 성공하면 "빈 기준값"이 통과로 보인다.
                Debug.LogError("[기준값] 출력 경로가 없다 — -baselineOut <경로> 를 넘겨야 한다");
                EditorApplication.Exit(2);
                return;
            }

            Out.Clear();
            Line("# 균형 기준값");
            Line("# 값은 부동소수 왕복 표기(R). 한 비트라도 다르면 파일 비교에서 걸린다.");
            Line($"# 커밋 = {Head()}");
            Line();

            // 커밋된 씬을 먼저 잰다. 빌더를 돌리면 씬 파일이 덮여 원본이 사라진다.
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);
            Section("커밋된 씬");

            // 빌더가 만든 씬도 잰다. 구조 교체 뒤에는 빌더 출력으로만 비교할 수 있으므로,
            // 지금 둘이 같은지를 확인해 둬야 "빌더가 원래 달랐다"가 변화로 오인되지 않는다.
            VoyageSceneBuilder.BuildVoyageScene();
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);
            Section("빌더가 만든 씬");

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, Out.ToString(), new UTF8Encoding(false));

            Debug.Log($"[기준값] {path} 에 {Out.Length}자 기록");
            Debug.Log(Out.ToString());
            Debug.Log("[기준값] 끝 — 실패 0건 / 통과");
        }

        /// <summary>
        /// 기준값을 뽑고 이어서 전체 검증까지 한 번의 Unity 실행 안에서 돌린다.
        /// 에디터를 켜는 데만 25초가 드는데, 두 번 켜면 그 25초를 두 번 낸다.
        /// </summary>
        [MenuItem("Tools/Voyage/Dump Baseline And Run All Checks")]
        public static void RunWithChecks()
        {
            Run();
            RunAllChecks.Run();
        }

        /// <summary>
        /// 화물 네 종류 각각의 기준값. 계약을 하나씩 갈아 끼우며 같은 자로 잰다.
        ///
        /// 화물마다 이송비와 약탈 손실이 달라지므로 "어느 우회가 답인가"도 달라진다.
        /// 그 표가 있어야 5-2c에서 계약을 네 개 뽑아 놓았을 때 무엇이 걸리는지 알 수 있다.
        /// </summary>
        [MenuItem("Tools/Voyage/Dump Cargo Baseline")]
        public static void RunCargoSweep()
        {
            if (CompileGuard.Busy("Dump Cargo Baseline"))
            {
                return;
            }

            string path = ResolveOutputPath();
            if (path == null)
            {
                Debug.LogError("[화물기준] 출력 경로가 없다 — -baselineOut <경로> 를 넘겨야 한다");
                EditorApplication.Exit(2);
                return;
            }

            Out.Clear();
            Line("# 화물별 균형 기준값");
            Line("# 값은 부동소수 왕복 표기(R). 괄호는 읽기용.");
            Line($"# 커밋 = {Head()}");
            Line();

            VoyageSceneBuilder.BuildVoyageScene();
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var contract = UnityEngine.Object.FindFirstObjectByType<ActiveContract>();
            var catalog = UnityEngine.Object.FindFirstObjectByType<CargoCatalog>();

            if (contract == null || catalog == null)
            {
                Debug.LogError($"[화물기준] 계약 {contract != null} / 화물표 {catalog != null} — 찾지 못했다");
                EditorApplication.Exit(2);
                return;
            }

            foreach (CargoType type in catalog.cargoes)
            {
                contract.Set(contract.current.origin, contract.current.destination,
                             type.name, type.shippingMultiplier, type.raidLossPerEvent);
                Section($"화물 {type.name}");
            }

            // 씬을 검사가 보는 상태로 돌려놓는다. 여기서 마지막 화물을 남겨 두면
            // 다음 검사가 전자제품 계약으로 균형을 잰다.
            CargoType initial = catalog.Cheapest;
            contract.Set(contract.current.origin, contract.current.destination,
                         initial.name, initial.shippingMultiplier, initial.raidLossPerEvent);

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, Out.ToString(), new UTF8Encoding(false));

            Debug.Log($"[화물기준] {path} 에 기록");
            Debug.Log(Out.ToString());
            Debug.Log("[화물기준] 끝 — 실패 0건 / 통과");
        }

        /// <summary>기준값 한 벌. 씬 하나를 열어 둔 상태에서 부른다.</summary>
        private static void Section(string title)
        {
            var route = UnityEngine.Object.FindFirstObjectByType<VoyageRoute>();
            var ledger = UnityEngine.Object.FindFirstObjectByType<ContractLedger>();
            var zone = UnityEngine.Object.FindFirstObjectByType<DangerZone>();
            var editor = UnityEngine.Object.FindFirstObjectByType<RouteEditor>();

            Line($"[{title}]");

            if (route == null || ledger == null || zone == null || editor == null)
            {
                Line($"구성누락 = 항로 {route != null} 수지 {ledger != null} " +
                     $"구역 {zone != null} 편집 {editor != null}");
                Debug.LogError($"[기준값] {title} — 컴포넌트를 찾지 못했다");
                return;
            }

            route.ClearWaypoints();

            // "직진"은 이제 계약 직선이 아니라 <b>갈 수 있는 가장 짧은 항로</b>다.
            // 계약 거리(이송비의 근거)는 그대로 직선이다 — 그건 정의상 맞다.
            ContractBaseline baseline = SailableRoute.Baseline("기준값");
            SailableRoute.ApplyFloor(route, baseline, "기준값");

            float contractKm = route.ContractDistance;
            float straightKm = route.Distance;
            float raidLoss = ledger.RaidLossPerEvent;
            float multiplier = ledger.ShippingMultiplier;

            // ── 전역 단가 ───────────────────────────────────────────────
            Line("단가.이송_km당", ledger.shippingPerKm);
            Line("단가.연료_km당", ledger.fuelPerKm);
            Line("단가.인건_km당", ledger.crewPerKm);
            Line("단가.수리_손상1당", ledger.repairPerHullDamage);

            // ── 계약이 정하는 값 ────────────────────────────────────────
            var contract = UnityEngine.Object.FindFirstObjectByType<ActiveContract>();
            Line("계약.화물", contract != null ? contract.current.cargoName : "(계약 없음)");
            Line("계약.이송비배수", multiplier);
            Line("계약.약탈_회당손실", raidLoss);
            Line("계약.출발항", route.origin != null ? route.origin.portName : "?");
            Line("계약.도착항", route.destination != null ? route.destination.portName : "?");

            // ── 거리와 이송비 ───────────────────────────────────────────
            Line("거리.계약_km", contractKm);
            Line("거리.직진_km", straightKm);
            Line("계약이송비", ledger.Shipping);
            Line("직진.연료", straightKm * ledger.fuelPerKm);
            Line("직진.인건", ledger.Crew);
            Line("직진.운항비", ledger.OperatingCostFor(straightKm));

            // ── 수리비 ──────────────────────────────────────────────────
            Line($"수리비.손상{SampleHullDamage:0}", SampleHullDamage * ledger.repairPerHullDamage);

            // ── 조우 횟수와 수지 ────────────────────────────────────────
            int straightEvents = zone.ExpectedEvents;
            Line("직진.통과_km", zone.InsideDistance);
            Line("직진.조우횟수", straightEvents);
            Line("직진.무개입수지",
                 Net(ledger, straightKm, straightEvents, NoInterventionRaids, raidLoss));
            Line("직진.완벽방어수지", Net(ledger, straightKm, straightEvents, 0f, raidLoss));

            // ── RouteOptimizer 최저비용 항로 ────────────────────────────
            //
            // 균형은 언제나 "플레이어가 낼 수 있는 최저 비용"으로 잰다.
            // 내가 그린 우회로의 비용을 재면 더 싼 길이 있는 순간 그 값이 거짓이 된다.
            // 칸 수는 바닥이 정한다. 예전에는 ("부분우회", 2)·("완전우회", 1) 둘로 못 박혀
            // 있었는데, 그건 바닥이 조우 3회라는 전제였다. 바닥이 4회면 칸이 하나 더 있고,
            // 그 칸을 안 적으면 기준값 파일이 존재하는 칸을 조용히 빠뜨린다.
            LandMass land = SailableRoute.Require("기준값");

            for (int events = straightEvents - 1; events >= 1; events--)
            {
                string name = events == 1 ? "완전우회" : $"우회{events}회";
                float limit = (events - zone.baseEvents + 1) * zone.kilometresPerEvent;

                // 육지를 알아야 한다. 모르면 수마트라를 뚫고 가는 항로를 "최저 비용"으로 적는다.
                // 씨앗도 같이 넣는다 — 균형 검사와 다른 값이 나오면 두 곳이 갈린 것이다.
                List<Vector3> best = RouteOptimizer.Minimise(
                    route, SailableRoute.Measure(land, () => zone.InsideDistance),
                    limit, editor.maxWaypoints, restarts: RouteOptimizer.BalanceRestarts,
                    seeds: SailableRoute.Seeds(baseline, route));

                if (best == null)
                {
                    Line($"최저.{name}", "찾지못함");
                    continue;
                }

                route.SetWaypoints(best);
                float km = route.Distance;
                int actualEvents = zone.ExpectedEvents;

                Line($"최저.{name}.경유점", best.Count);
                Line($"최저.{name}.항행_km", km);
                Line($"최저.{name}.통과_km", zone.InsideDistance);
                Line($"최저.{name}.조우횟수", actualEvents);

                // 추가 비용은 <b>바닥에서부터</b> 잰다. 계약 직선에서 재면 갈 수 없는 길을
                // 0으로 놓는 셈이고, 그러면 위 "직진" 행과 다른 자로 잰 값이 한 파일에 섞인다.
                Line($"최저.{name}.추가비용", ledger.DetourCostFor(km - straightKm));
                Line($"최저.{name}.운항비", ledger.OperatingCostFor(km));
                Line($"최저.{name}.무개입수지",
                     Net(ledger, km, actualEvents, NoInterventionRaids, raidLoss));
                Line($"최저.{name}.완벽방어수지", Net(ledger, km, actualEvents, 0f, raidLoss));

                SailableRoute.ApplyFloor(route, baseline, "기준값");
            }

            Line();
        }

        /// <summary>순수익. 화면과 같은 식을 쓴다 — 인건은 계약 고정이라 거리에 붙지 않는다.</summary>
        private static float Net(
            ContractLedger ledger, float sailedKm, int events, float raidsPerEvent, float raidLoss)
        {
            return ledger.Shipping
                   - events * raidsPerEvent * raidLoss
                   - ledger.OperatingCostFor(sailedKm);
        }

        private static string ResolveOutputPath()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-baselineOut")
                {
                    return args[i + 1];
                }
            }

            string fromEnvironment = Environment.GetEnvironmentVariable("CARGO_BASELINE_OUT");
            return string.IsNullOrEmpty(fromEnvironment) ? null : fromEnvironment;
        }

        private static string Head()
        {
            try
            {
                string gitDir = Path.Combine(Directory.GetCurrentDirectory(), ".git");
                string head = File.ReadAllText(Path.Combine(gitDir, "HEAD")).Trim();
                if (head.StartsWith("ref: "))
                {
                    string refPath = Path.Combine(gitDir, head.Substring(5));
                    return File.Exists(refPath) ? File.ReadAllText(refPath).Trim().Substring(0, 7) : head;
                }

                return head.Substring(0, 7);
            }
            catch (Exception)
            {
                return "알수없음";
            }
        }

        private static void Line() => Out.Append('\n');

        private static void Line(string text) => Out.Append(text).Append('\n');

        private static void Line(string key, string value) =>
            Out.Append(key).Append(" = ").Append(value).Append('\n');

        private static void Line(string key, int value) =>
            Out.Append(key).Append(" = ")
               .Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');

        /// <summary>
        /// 왕복 표기로 적는다. 반올림해 적으면 $120,138.4와 $120,138.6이 같은 줄이 되어
        /// "한 자리도 다르지 않다"는 확인이 성립하지 않는다.
        /// </summary>
        private static void Line(string key, float value) =>
            Out.Append(key).Append(" = ")
               .Append(value.ToString("R", CultureInfo.InvariantCulture))
               .Append("  (").Append(value.ToString("N2", CultureInfo.InvariantCulture)).Append(")")
               .Append('\n');
    }
}
