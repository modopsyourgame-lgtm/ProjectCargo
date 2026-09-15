using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 균형을 재는 자가 제대로 됐는지 확인한다. 세계가 아니라 **자**를 보는 검사다.
    ///
    /// 탐색이 모자라면 "가능한 최저 비용"이 아니라 "이번에 우연히 찾은 비용"을 재게 된다.
    /// 재시작 40으로 돌던 때 완전 우회를 $1,644로 보고했는데 진짜 최저는 $386이었다 — 4.3배다.
    /// 그 위에서 잡은 균형은 플레이어가 더 싼 길을 찾는 순간 통째로 무너진다.
    ///
    /// 세 가지를 본다.
    ///   수렴 — 재시작을 두 배, 네 배로 올려도 더 안 내려가는가.
    ///   단조 — 원을 하나 더했을 때 최저 우회 비용이 내려가지는 않는가.
    ///          장애물이 늘면 후보 항로 집합은 줄기만 하므로 최솟값이 내려갈 수는 없다.
    ///   격자 — 전혀 다른 방법으로 잰 값보다 나은가.
    ///
    /// 앞의 둘은 최적화를 **자기 기준으로만** 잰다 — 더 깊이 돌린 자기 자신과, 자기가 지켜야 할
    /// 불변식과. 그런데 이번 사고가 정확히 "최적화가 제 답을 최저라고 믿었는데 아니었다"였다.
    /// 그런 사고는 자기 자신에게 물어서는 안 잡힌다. 다른 자가 하나 있어야 한다.
    ///
    /// 그래서 경유점 하나를 지도 전역에 격자로 훑은 값과 견준다. 격자가 놓는 항로는
    /// 최적화의 후보 집합(경유점 1~5개)에 통째로 들어가므로 최적화가 그보다 나쁠 수 없다.
    /// 나쁘게 나오면 세계가 바뀐 게 아니라 탐색이 모자란 것이다.
    ///
    /// 이 격자는 DetourCostSweep이 하던 일이다. 그쪽은 3-6의 보고값($6,112 / $15,431)을
    /// 기준으로 못 박고 있었는데, 그 보고값 자체가 탐색 부족으로 부풀려진 값이었다 —
    /// 지금 실제 우회 비용은 그 100분의 1 수준이라 돌리면 무조건 실패하는 상태였다.
    /// 그 기준은 버리고 방법만 옮겨 왔다. 금액을 못 박는 대신 최적화와 견주므로,
    /// 균형이 바뀌어도 판정이 낡지 않는다.
    ///
    /// ── 알고 남긴 실패 (5-5, 육지 도입) ─────────────────────────────────
    ///
    /// <b>알고 남긴 되찾기 실패 둘</b> (2026-08-28, 재시작 1600 기준)
    ///
    ///   Singapore–Colombo  알려진 3,653.7 / 탐색 4,167.0 / <b>+513.3 km — 다른 골짜기</b>
    ///     진단: 열거·무작위 둘 다 이 항로를 못 만든다. 항로가 말라카 해협을 지난 뒤
    ///     <b>수마트라 북쪽을 다시 돈다</b> — 같은 장애물을 두 번 쓴다. 관문 열거는 장애물을
    ///     하나당 한 번만 소비해서 그 형태를 표현하지 못한다. 고칠 자리는 장애물 재방문 허용이다.
    ///     이건 경계를 뒤집을 수 있는 크기다.
    ///
    ///   Singapore–Yangon   알려진 2,029.8 / 탐색 2,031.5 / <b>+1.7 km — 얕음</b>
    ///     (얕음의 크기는 일정하지 않다. 30줄로 재니 1.1~16.1 km로 흩어졌다 —
    ///      "재시작 N이면 얕음이 사라진다"는 쓸 수 없다. landprobe --recover 주석에 값이 있다.)
    ///     진단: 같은 골짜기다. 재시작 1600이 12,800의 바닥에 거의 닿지만 완전히는 아니다.
    ///     균형 허용 오차(약 20 km) 안이라 칸 경계를 못 뒤집는다.
    ///     <b>허용치를 늘려 덮지 않는다</b> — 덮으면 이 자리가 조용히 얕아져도 아무도 모른다.
    ///
    /// <b>완전 우회의 수렴 판정이 실패한다.</b> 모르는 실패가 아니라 잰 실패다.
    ///   1600회 4,167.0 km / 3200회 4,166.9 km / <b>6400회 4,029.5 km</b> (허용 29.7 km)
    /// 부분 우회는 수렴한다 (2,878.9 / 2,878.7 / 2,878.7).
    ///
    /// 육지가 들어오면서 완전 우회의 지형이 바뀐 탓이다. 전에는 원 사이를 빠져나가는
    /// 얕은 골짜기 하나였는데, 지금은 <b>순다 해협으로 수마트라를 통째로 도는</b> 길이라
    /// 골짜기가 깊고 좁다 — 무작위 출발이 그 근처에 떨어져야 찾는다.
    /// 씨앗을 바꿔도 1600에서는 4,165~4,167로 같은 골짜기에 머문다.
    /// <b>씨앗 안정과 수렴은 다른 것이다</b> — 안정은 "같은 골짜기를 다시 찾았다"일 뿐이다.
    ///
    /// 값에 미치는 영향은 한 방향이다. 완전 우회가 실제보다 <b>비싸게</b> 잡히므로
    /// 세 칸 폭도 부풀려진다 — 1600 기준 0.783회, 6400의 값으로 다시 세면 약 0.69회다.
    /// 둘 다 겨냥 가능 최소보다 훨씬 넓어 결론은 안 바뀐다.
    ///
    /// <b>0.280은 고정된 수가 아니다.</b> 약탈 흔들림을 계약당 조우 수의 제곱근으로 나눈 값이고,
    /// 그 조우 수를 <b>무엇으로 재느냐</b>가 값을 정한다. 0.280은 두 항구를 잇는 직선으로 센
    /// 평균에서 나온 값이다. 5-5에서 갈 수 있는 가장 짧은 항로로 세게 바꿨으니 —
    /// 네 쌍이 목을 지나며 조우가 늘어 평균이 올라가고, 제곱근이 커져 최소가 조금 내려간다.
    /// 감으로 고친 게 아니라 재는 대상이 바뀐 결과다. 실제 값은 지렛대 검사가 낸다.
    ///
    /// 그래서 BalanceRestarts를 6400으로 올리지 않았다. 올리면 이 검사 하나가
    /// 26분에서 100분을 넘고(육지 때문에 이미 26분이다), 균형 검사 전체가 세 시간이 된다.
    /// 값이 부풀려지는 방향이고 결론이 안 바뀌는 동안은, 비용을 아는 채로 남겨 두는 쪽이 낫다.
    /// 결론이 경계에 가까워지면 그때는 올려야 한다.
    /// </summary>
    public static class RouteOptimizerCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "탐색검증";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>씬의 육지. 최저 우회를 재는 자리가 같은 자를 쓰게 한다.</summary>
        private static LandMass land;

        /// <summary>수렴을 확인할 재시작 횟수. 기준값과 그 두 배·네 배.</summary>
        private static readonly int[] Steps =
            { RouteOptimizer.BalanceRestarts, RouteOptimizer.BalanceRestarts * 2,
              RouteOptimizer.BalanceRestarts * 4 };

        /// <summary>시험용 원의 반경 (km). 우회로 위에 놓이므로 걸리기만 하면 된다.</summary>
        private const float ProbeRadiusKm = 300f;

        /// <summary>
        /// 격자의 촘촘함. 항로 위 위치 99칸 x 좌우 이탈 221칸 = 21,879 표본.
        /// DetourCostSweep이 쓰던 격자를 그대로 옮긴 것이지 새로 정한 값이 아니다.
        /// </summary>
        private const int GridFractions = 99;
        private const int GridSideSteps = 220;
        private const int GridSideStride = 2;
        private const float GridSideKm = 10f;

        /// <summary>
        /// 허용 오차를 균형에서 역산할 때 쓰는 나눗수.
        ///
        /// 지금 균형이 걸린 가장 얇은 경계는 부분→직진이고, 그 자리는 부분 우회 비용을
        /// 약탈 손실로 나눈 값이다. 그 경계를 0으로 미는 데 필요한 비용 변화가 곧
        /// 부분 우회 비용 전체다 — 허용 오차는 그 1/5 아래여야 한다.
        /// 감으로 1 km(=$3.1) 같은 수를 적으면 그게 균형에 큰지 작은지 알 수 없다.
        /// </summary>
        private const float ToleranceDivisor = 5f;

        private static int failures;

        /// <summary>
        /// 씬에 구워 둔 바닥 항로. 여기서는 두 가지로 쓴다 — 탐색의 씨앗, 그리고 비용의 0층.
        ///
        /// 씨앗을 여기서도 넣는 이유가 있다. 이 검사는 "균형이 실제로 딛고 선 재시작 수가
        /// 충분한가"를 판정한다. 균형이 씨앗을 넣고 탐색하는데 이 검사만 씨앗 없이 재면,
        /// 아무도 쓰지 않는 설정을 판정하는 셈이다.
        /// </summary>
        private static ContractBaseline baseline;

        /// <summary>사다리 한 칸의 결과. 거리와 그때의 경유점을 함께 든다.</summary>
        private readonly struct Rung
        {
            public readonly float Distance;
            public readonly List<Vector3> Waypoints;

            public Rung(float distance, List<Vector3> waypoints)
            {
                Distance = distance;
                Waypoints = waypoints;
            }
        }

        [MenuItem("Tools/Voyage/Run Route Optimizer Check")]
        public static void Run()
        {
            failures = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var zone = Object.FindFirstObjectByType<DangerZone>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var editor = Object.FindFirstObjectByType<RouteEditor>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();

            if (zone == null || route == null || editor == null || ledger == null)
            {
                Debug.LogError($"[탐색검증] 구성 누락 — 구역 {zone != null} / 항로 {route != null} / " +
                               $"편집 {editor != null} / 수지 {ledger != null}");
                return;
            }

            land = SailableRoute.Require("탐색검증");
            if (land == null)
            {
                failures++;
                return;
            }

            baseline = SailableRoute.Baseline("탐색검증");
            if (baseline == null)
            {
                failures++;
                return;
            }

            route.ClearWaypoints();

            // 완전 우회(1회)와 부분 우회(2회). 균형이 이 두 값 위에 서 있다.
            // 먼저 재 두고 판정은 나중에 한다 — 허용 오차를 이 값들에서 역산하기 때문이다.
            // 같은 것을 두 번 재지 않는 것이기도 하다. 검사 시간의 대부분이 이 탐색이다.
            Rung[] full = Ladder(zone, route, editor, EventLimit(zone, 1));
            Rung[] partial = Ladder(zone, route, editor, EventLimit(zone, 2));

            float tolerance = DeriveTolerance(ledger, route, partial[0].Distance);

            ReportRungs("완전 우회", full, tolerance);
            ReportRungs("부분 우회", partial, tolerance);

            CheckKnownRecovered(zone, route, editor, tolerance);

            CheckMonotonic(zone, route, editor, full[0].Distance, full[Steps.Length - 1].Waypoints, tolerance);

            // 격자는 균형이 실제로 딛고 선 값(재시작 BalanceRestarts)과 견준다.
            // 가장 깊은 칸과 견주면 우리가 쓰지도 않는 값을 검증하는 셈이 된다.
            CheckAgainstGrid(zone, route, full[0].Distance, partial[0].Distance, tolerance);

            route.ClearWaypoints();
            Debug.Log($"[탐색검증] 끝 — 실패 {failures}건");
        }

        private static float EventLimit(DangerZone zone, int events) =>
            (events - zone.baseEvents + 1) * zone.kilometresPerEvent;

        /// <summary>
        /// <b>탐색 충분성.</b> 지금까지 발견된 항로를 탐색이 <b>스스로</b> 되찾는가.
        ///
        /// ── 왜 폭 판정에서 떼어 냈나 ────────────────────────────────
        ///
        /// 예전에는 칸 폭 판정 하나가 두 가지를 동시에 주장했다 —
        /// "칸 간격이 넓다"와 "그 간격을 잰 탐색이 충분했다". 뒤엣것은 아무도 안 봤다.
        /// 그래서 <b>탐색이 약할수록 검사가 안심하는</b> 구조가 됐다: 완전 우회를 못 찾으면
        /// 우회가 비싸게 잡히고, 비싸면 칸이 넓어 보이고, 폭 판정이 넉넉히 통과한다.
        /// 실제로 열거가 4,167만 찾았을 때 D가 1,392로 잡혀 통과했다.
        /// 진짜 값은 3,653.7이었고 D는 879였다 — <b>못 찾은 것이 통과의 근거였다.</b>
        ///
        /// ── 왜 "재시작 N이면 충분하다"로 안 쓰나 ────────────────────
        ///
        /// 그 문장을 쓸 근거가 없다. 이 문제에서 평평함은 수렴의 증거가 아니고
        /// (<see cref="RouteOptimizer.BalanceRestarts"/> 주석에 값이 있다), 절벽이 몇 개인지
        /// 아직 모른다. 대신 검사할 수 있는 문장이 이것이다 —
        /// <b>"지금까지 발견된 것은 전부 되찾는다."</b> 자료는 <see cref="KnownRoutes"/>가 든다.
        ///
        /// ── 왜 여기서 안 재고 도장을 읽나 ───────────────────────────
        ///
        /// <b>같은 판정이 Unity에서 90분, landprobe에서 8분이다</b>(2026-08-29 실측: 30줄).
        /// 열두 배다. 차이는 VoyageRoute·DangerZone이 MonoBehaviour냐 순수 객체냐,
        /// 그리고 에디터 JIT이냐 최적화된 .NET이냐다.
        ///
        /// 규칙이 두 벌이 될 위험은 낮다 — landprobe는 RouteOptimizer·DangerZone·LandMass·
        /// VoyageRoute를 <b>저장소 소스 그대로 링크</b>한다. 베낀 식이 아니라 게임이 쓰는 식이다.
        /// 그래도 사본이 둘 있고(EventLimit·EventsFor, world 스냅샷 값을 읽어야 해서),
        /// landprobe가 <b>돌 때마다 링크된 원본과 대조</b>해 어긋나면 아무것도 재지 않고 멈춘다.
        ///
        /// 도장에 <b>씬 해시</b>가 적힌다. 지도가 바뀌면 도장의 결론은 다른 세계의 것이고,
        /// 그걸 통과로 받아 적으면 "검사가 있었는데 아무것도 안 봤다"가 된다.
        /// </summary>
        private static void CheckKnownRecovered(
            DangerZone zone, VoyageRoute route, RouteEditor editor, float tolerance)
        {
            const string StampPath = "Logs/recover-stamp.txt";

            if (!System.IO.File.Exists(StampPath))
            {
                Report($"탐색 충분성 도장이 있다 — {StampPath} 가 없다 " +
                       "(Tools/landprobe --recover 를 돌릴 것. 여기서 직접 재면 90분, 저기서는 8분이다)",
                       false);
                return;
            }

            string mapPrint = null;
            string verdict = null;
            string measured = null;
            string restarts = null;
            string stampTolerance = null;
            string stampZeroLimit = null;
            var lines = new List<string>();

            foreach (string raw in System.IO.File.ReadAllLines(StampPath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') { continue; }

                if (line.StartsWith("지도 ")) { mapPrint = line.Substring(3).Trim(); }
                else if (line.StartsWith("씬파일 ")) { continue; }
                else if (line.StartsWith("판정 ")) { verdict = line.Substring(3).Trim(); }
                else if (line.StartsWith("잰 시각 ")) { measured = line.Substring(5).Trim(); }
                else if (line.StartsWith("재시작 ")) { restarts = line.Substring(4).Trim(); }
                else if (line.StartsWith("얕음 경계 ")) { stampTolerance = line.Substring(6).Trim(); }
                else if (line.StartsWith("노출 0 한계 ")) { stampZeroLimit = line.Substring(7).Trim(); }
                else { lines.Add(line); }
            }

            // 도장이 <b>지금 지도</b>를 잰 것인지.
            //
            // 씬 파일 SHA1이 아니라 <b>알맹이 지문</b>으로 본다. Unity로 씬을 열기만 해도
            // 파일이 다시 직렬화되어 fileID가 통째로 바뀌는데(50eaa96e → 44a4e6e1),
            // 그때 알맹이는 한 비트도 안 달랐다. 파일 해시로 대조하면 그런 재직렬화만으로
            // 도장이 실패하고, 늘 떠 있는 실패는 아무도 안 본다.
            var ports = Object.FindFirstObjectByType<PortRegistry>();
            var storm = Object.FindFirstObjectByType<StormZone>();
            string now = ContractBaseline.Fingerprint(ports, land, zone, storm);
            bool fresh = mapPrint != null && mapPrint == now;

            Report($"탐색 충분성 도장이 지금 지도를 잰 것이다 — 도장 {mapPrint} / 지금 {now} " +
                   $"(잰 시각 {measured}) (씬 파일 해시가 아니라 지도 알맹이 지문으로 본다 — " +
                   "Unity로 열기만 해도 파일은 바뀌지만 지도는 안 바뀐다. " +
                   "다르면 도장의 결론은 다른 세계의 것이니 Tools/landprobe --recover 를 다시 돌릴 것)",
                   fresh);

            // 세부 줄은 <b>찍고 끝내지 않는다.</b> 자료 파일의 칸이 그렇듯, 로그에 흘려 보내는
            // 값도 아무도 안 보면 적혀 있기만 한 것이다. 여기서 두 가지를 판정으로 세운다.
            //
            //   자료보다 나은 것 — 0이 아니면 <b>자료가 낡았다.</b> 탐색이 기록보다 짧은 길을
            //        찾았다는 뜻이고, 그러면 균형값이 서 있는 바닥이 실제 바닥이 아니다.
            //   다른 골짜기 — 얕게 못 미친 것(허용치 안)과 달리, 아예 다른 답을 찾은 것이다.
            //        얕음은 자를 조금 더 돌리면 닿지만, 다른 골짜기는 자가 그 골짜기를 모른다.
            int better = -1;
            int kinds = 0;

            foreach (string line in lines)
            {
                Debug.Log($"[탐색검증] 도장 — {line}");

                if (line.StartsWith("자료보다 나은 것 "))
                {
                    int.TryParse(line.Substring("자료보다 나은 것 ".Length).Trim(), out better);
                    continue;
                }

                // "노출 0 되찾음 9/15 얕음 6 다른골짜기 0" — 이 줄의 <b>수를 다 읽는다.</b>
                // 예전에는 다른골짜기만 집고 나머지는 로그로 흘렸다. 흘린 수는 아무도 안 본다.
                if (!line.Contains("되찾음 ")) { continue; }

                kinds++;
                string kind = line.Substring(0, line.IndexOf("되찾음 ", System.StringComparison.Ordinal)).Trim();
                int found = Number(line, "되찾음 ");
                int outOf = Denominator(line, "되찾음 ");
                // " 얕음 " — 앞에 빈칸을 붙여 "기록밖얕음 "과 안 겹치게 읽는다.
                int shallow = Number(line, " 얕음 ");
                int valley = Number(line, "다른골짜기 ");
                int knownValley = Number(line, "아는골짜기 ");
                int strayShallow = Number(line, "기록밖얕음 ");

                // <b>얕음과 다른 골짜기는 다른 것이다.</b> 얕음 경계(72.7 km)는 DeriveTolerance 가 균형에서 역산한
                // "이만큼 틀려도 칸 경계를 0으로 못 민다"(부분 우회 추가 비용 $2,000 의 1/5)라, 얕음은 이 도장이 지키는 것을
                // 못 움직인다 — 셋이 1.3·2.4·7.9 km($7·$13·$43)이고 균형은 자료를 씨앗으로 물려 0.0 km 로 되찾는다.
                // 그래도 세기만 하면 크기가 조용히 자란다(⑦). 그래서 얕음도 하네스가 <b>크기까지 기록</b>(landprobe KnownGaps)하고,
                // 기록보다 1 km 넘게 커지거나 기록에 없으면 "기록 밖"으로 세어 실패다. 다른 골짜기는 자가 그 골짜기를 모르는
                // 것이라 실패. 크기까지 기록한 아는 골짜기(Penang–Colombo 조우1 +105.3, 격자 75 km·칸 1 km 로도 안 닫히는
                // 팽팽한 항로)는 기록 안이면 따로 센다 — 커지면 다른 골짜기로 떨어진다. 옛 도장(기록밖얕음 줄 없음)은 여기서 걸린다.
                Report($"도장 {kind} — 되찾음 {found}/{outOf} / 얕음 {shallow} (기록 밖 {(strayShallow < 0 ? "없는 줄" : strayShallow.ToString())}) / " +
                       $"다른 골짜기 {valley} / 아는 골짜기 {(knownValley < 0 ? 0 : knownValley)} " +
                       "(다른 골짜기는 2026-09-03 에 0이 됐다 — 기하가 낸 모양(SeedShapes.txt, landprobe --rcsp)을 씨앗으로 " +
                       "물린 뒤다. 얕음은 균형의 칸 경계를 못 움직이는 크기지만 크기를 기록해 자라면 잡는다. 아는 골짜기는 " +
                       "왜 남는지가 landprobe KnownGaps 에 값과 함께 적혀 있다)",
                       valley == 0 && strayShallow == 0);
            }

            // 얕음·아는 골짜기 줄은 크기째 드러낸다 — 값은 로그에 흘리지 않고 판정 줄에 싣는다.
            // 문구에 "실패"를 쓰지 않는다 — 낱말로 세던 때 통과한 이 줄이 실패로 세어진 적이 있다. 문구는 뜻만 적는다.
            foreach (string line in lines)
            {
                if (line.StartsWith("얕음 "))
                {
                    Report($"도장의 얕음 — {line.Substring("얕음 ".Length)} " +
                           "(기록보다 1 km 넘게 커지거나 기록에 없으면 하네스가 기록 밖으로 세어 도장 판정이 뒤집힌다)", true);
                }
                else if (line.StartsWith("아는골짜기 "))
                {
                    Report($"도장의 아는 골짜기 — {line.Substring("아는골짜기 ".Length)} " +
                           "(기록보다 1 km 넘게 커지면 하네스가 다른 골짜기로 세어 도장 판정이 뒤집힌다)", true);
                }
            }

            Report($"도장에 되찾음 줄이 두 종류 다 있다 — {kinds}종류 " +
                   "(노출 0과 조우 1회는 다른 문제다. 한쪽만 있으면 반만 잰 것이다)",
                   kinds == 2);

            Report($"도장에 자료보다 나은 것이 없다 — {(better < 0 ? "줄을 못 찾았다" : better + "개")} " +
                   "(0이 아니면 자료가 낡았다. 탐색이 기록보다 짧은 길을 찾았다는 뜻이고, " +
                   "그러면 균형값이 서 있는 바닥이 실제 바닥이 아니다. " +
                   "Tools/landprobe --known 을 다시 돌려 기록할 것)",
                   better == 0);

            // 얕음 경계가 이 실행에서 역산한 값과 같은지. 다르면 두 쪽이 다른 자로 잰 것이다.
            if (stampTolerance != null
                && float.TryParse(stampTolerance.Replace(" km", ""),
                                  System.Globalization.NumberStyles.Float,
                                  System.Globalization.CultureInfo.InvariantCulture,
                                  out float stamped))
            {
                Report($"도장의 얕음 경계가 여기서 역산한 값과 같다 — 도장 {stamped:F1} km / " +
                       $"여기 {tolerance:F1} km (다르면 두 쪽이 다른 자로 등급을 갈랐다)",
                       Mathf.Abs(stamped - tolerance) <= 1f);
            }

            // "노출 0"의 한계가 하네스와 여기서 같은 수인지. 2026-09-14 까지 두 곳이 달랐다(하네스 1 / 여기 0.08) —
            // 같은 것을 두 곳에서 정한 일곱 번째. 지금은 DangerZone.ZeroExposureKm 한 기호를 양쪽이 링크하지만,
            // 도장은 그때의 하네스가 찍은 것이라 옛 하네스의 도장이 남아 있으면 여기서 걸린다.
            float stampedZero = float.NaN;
            bool zeroLimitParsed = stampZeroLimit != null
                                   && float.TryParse(stampZeroLimit.Replace(" km", ""),
                                                     System.Globalization.NumberStyles.Float,
                                                     System.Globalization.CultureInfo.InvariantCulture,
                                                     out stampedZero);
            Report($"도장의 노출 0 한계가 지금 코드와 같다 — 도장 {(stampZeroLimit ?? "없음")} / " +
                   $"여기 {DangerZone.ZeroExposureKm:R} km (다르면 하네스와 검사가 '노출 0'을 다른 자로 잰 것이다)",
                   zeroLimitParsed && Mathf.Approximately(stampedZero, DangerZone.ZeroExposureKm));

            Report($"탐색이 알려진 최선을 전부 되찾는다 — 도장 판정 {verdict} " +
                   $"(재시작 {restarts} / landprobe --recover 가 잰다. " +
                   "못 되찾아도 균형값은 알려진 최선 위에 선다 — 이 판정은 자가 거기까지 " +
                   "못 간다는 사실을 드러내는 자리다)",
                   verdict == "통과");
        }

        /// <summary>도장 줄에서 이름표 뒤의 수를 집는다. 없으면 -1.</summary>
        private static int Number(string line, string label)
        {
            int at = line.IndexOf(label, System.StringComparison.Ordinal);
            if (at < 0) { return -1; }

            string tail = line.Substring(at + label.Length).Trim();
            int end = 0;
            while (end < tail.Length && char.IsDigit(tail[end])) { end++; }
            return end > 0 && int.TryParse(tail.Substring(0, end), out int value) ? value : -1;
        }

        /// <summary>"9/15" 꼴에서 뒤의 수. 없으면 -1.</summary>
        private static int Denominator(string line, string label)
        {
            int at = line.IndexOf(label, System.StringComparison.Ordinal);
            if (at < 0) { return -1; }

            string tail = line.Substring(at + label.Length).Trim();
            int slash = tail.IndexOf('/');
            if (slash < 0) { return -1; }

            tail = tail.Substring(slash + 1);
            int end = 0;
            while (end < tail.Length && char.IsDigit(tail[end])) { end++; }
            return end > 0 && int.TryParse(tail.Substring(0, end), out int value) ? value : -1;
        }

        /// <summary>회귀 자료의 두 종류. 목표가 다르므로 이름도 달라야 한다.</summary>
        private static string KindOf(int events) =>
            events == 0 ? "노출 0" : $"조우 {events}회";

        /// <summary>
        /// 기준 재시작 수와 그 두 배·네 배에서의 최저 거리.
        ///
        /// 세 번 돌리지 않는다. 가장 깊은 것 한 번을 돌리면서 중간 지점을 적어 둔다 —
        /// 표본이 포개지므로 그 값은 따로 돌린 결과와 같고, 시간은 1400단위에서 800단위로 준다.
        /// 세 값이 같은 실행에서 나오니 "더 돌려도 안 내려간다"의 근거도 더 곧다.
        /// </summary>
        private static Rung[] Ladder(
            DangerZone zone, VoyageRoute route, RouteEditor editor, float limit)
        {
            int deepest = Steps[Steps.Length - 1];
            var best = new float[Steps.Length];

            List<Vector3> waypoints = RouteOptimizer.Minimise(
                route, SailableRoute.Measure(land, () => zone.InsideDistance), limit,
                editor.maxWaypoints,
                restarts: deepest, checkpoints: Steps, checkpointBest: best,
                seeds: SailableRoute.Seeds(baseline, route));

            var rungs = new Rung[Steps.Length];
            for (int i = 0; i < Steps.Length; i++)
            {
                // 가장 깊은 칸의 경유점만 들고 있으면 된다. 단조성 검사가 그것만 쓴다.
                rungs[i] = new Rung(best[i], i == Steps.Length - 1 ? waypoints : null);
            }

            route.ClearWaypoints();
            return rungs;
        }

        /// <summary>
        /// 허용 오차를 균형에서 역산한다. 감으로 잡지 않는다.
        ///
        /// 가장 얇은 경계는 부분→직진이고 그 자리는 (부분 우회 비용 / 약탈 1회 손실)이다.
        /// 그 경계를 0으로 밀려면 부분 우회 비용만큼의 변화가 필요하므로, 그 1/5을 넘지 않는
        /// 오차라면 경계를 뒤집지 못한다. 그 금액을 연료 단가로 나눠 거리로 되돌린다.
        /// </summary>
        private static float DeriveTolerance(
            ContractLedger ledger, VoyageRoute route, float partialKm)
        {
            // 0층은 계약 직선이 아니라 갈 수 있는 가장 짧은 항로다. 계약 직선에서 재면
            // 우회 비용이 실제보다 크게 나오고, 허용 오차가 그만큼 헐거워진다 —
            // 수렴을 판정하는 자가 헐거워지는 방향이라 조용히 통과하게 된다.
            SailableRoute.ApplyFloor(route, baseline, "탐색검증");
            float floorKm = route.Distance;
            route.ClearWaypoints();

            float partialCost = ledger.DetourCostFor(partialKm - floorKm);
            float raidLoss = ledger.RaidLossPerEvent;
            float boundary = raidLoss > 0f ? partialCost / raidLoss : 0f;

            float toleranceMoney = partialCost / ToleranceDivisor;
            float toleranceKm = toleranceMoney / Mathf.Max(0.0001f, ledger.fuelPerKm);

            Debug.Log($"[탐색검증] 허용 오차 역산 — 부분 우회 {partialKm:N1} km / " +
                      $"추가 비용 {ContractLedger.FormatAmount(-partialCost)} / " +
                      $"약탈 1회 {ContractLedger.FormatAmount(-raidLoss)} → " +
                      $"부분→직진 경계 {boundary:F4}회");
            Debug.Log($"[탐색검증] 허용 오차 = {toleranceKm:F1} km " +
                      $"({ContractLedger.FormatAmount(-toleranceMoney)}) — " +
                      $"그 경계를 0으로 미는 비용 {ContractLedger.FormatAmount(-partialCost)}의 " +
                      $"1/{ToleranceDivisor:F0}");

            return toleranceKm;
        }

        /// <summary>재시작을 늘려도 최저 거리가 더 안 내려가는지.</summary>
        private static void ReportRungs(string name, Rung[] rungs, float tolerance)
        {
            var text = new List<string>();
            for (int i = 0; i < Steps.Length; i++)
            {
                text.Add($"{Steps[i]}회 {rungs[i].Distance:N1} km");
            }

            Debug.Log($"[탐색검증] {name} 수렴 — {string.Join(" / ", text)}");

            // 기준값보다 더 짧은 길을 깊은 탐색이 찾아내면, 기준값은 최저가 아니었던 것이다.
            float drop = rungs[0].Distance - Mathf.Min(rungs[1].Distance, rungs[2].Distance);

            Report($"{name} — 재시작 {Steps[0]}회가 최저다 " +
                   $"(두 배·네 배에서 {drop:F2} km 더 내려감, 허용 {tolerance:F1} km)",
                   drop <= tolerance);
        }

        /// <summary>
        /// 원을 하나 더하면 최저 우회 비용이 내려갈 수 없다.
        ///
        /// 시험용 원은 지금 찾은 최적 우회로 위에 놓는다. 아무 데나 놓으면 그 원이 항로에
        /// 걸리지도 않아 두 값이 같게 나오고, 통과했지만 아무것도 확인하지 않은 게 된다.
        /// </summary>
        private static void CheckMonotonic(
            DangerZone zone, VoyageRoute route, RouteEditor editor,
            float baselineKm, List<Vector3> baselineRoute, float tolerance)
        {
            if (baselineRoute == null || baselineRoute.Count == 0)
            {
                Report("단조성 — 기준 우회로를 찾지 못해 확인할 수 없다", false);
                return;
            }

            // 최적 우회로의 가운데 경유점 자리에 원을 하나 놓는다. 반드시 걸린다.
            Vector3 blockAt = baselineRoute[baselineRoute.Count / 2];
            var probe = new DangerZone.Circle
            {
                name = "탐색검증 임시 원",
                center = new Vector3(blockAt.x, 0f, blockAt.z),
                radius = ProbeRadiusKm,
            };

            zone.circles.Add(probe);
            float with = Measure(zone, route, editor,
                                 EventLimit(zone, 1), RouteOptimizer.BalanceRestarts).Distance;
            zone.circles.Remove(probe);

            Debug.Log($"[탐색검증] 단조성 — 원 없이 {baselineKm:N1} km / " +
                      $"({probe.center.x:F0}, {probe.center.z:F0}) r={ProbeRadiusKm:F0} 추가 후 {with:N1} km");

            Report($"원을 더하면 최저 우회가 짧아지지 않는다 — " +
                   $"차이 {with - baselineKm:+0.0;-0.0} km (허용 {tolerance:F1} km)",
                   with >= baselineKm - tolerance);
        }

        /// <summary>
        /// 경유점 하나를 지도 전역에 격자로 훑어, 최적화가 그보다 나은지 본다.
        ///
        /// 두 목표를 한 번의 훑기로 잰다. 표본마다 통과 거리를 한 번만 재고 두 한계에 견주면
        /// 되므로, 목표마다 따로 훑으면 같은 일을 두 번 하는 것이다.
        /// </summary>
        private static void CheckAgainstGrid(
            DangerZone zone, VoyageRoute route, float fullKm, float partialKm, float tolerance)
        {
            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            Vector3 axis = (end - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);
            float length = Vector3.Distance(start, end);

            float fullLimit = EventLimit(zone, 1);
            float partialLimit = EventLimit(zone, 2);
            float bestFull = float.PositiveInfinity;
            float bestPartial = float.PositiveInfinity;
            int samples = 0;

            // 경유점 하나짜리 항로를 계속 갈아 끼운다. 목록은 재사용해도 된다 —
            // SetWaypoints가 내용을 복사해 가므로 다음 표본에서 덮어써도 안전하다.
            var one = new List<Vector3> { Vector3.zero };

            for (int f = 1; f <= GridFractions; f++)
            {
                Vector3 onAxis = start + axis * (length * (f / (GridFractions + 1f)));

                for (int o = -GridSideSteps; o <= GridSideSteps; o += GridSideStride)
                {
                    Vector3 point = onAxis + side * (o * GridSideKm);
                    one[0] = new Vector3(point.x, 0f, point.z);
                    route.SetWaypoints(one);
                    samples++;

                    // 격자도 육지를 알아야 한다. 모르면 육지를 뚫고 가는 한 점짜리 항로가
                    // "최적화보다 짧은 길"로 잡히고, 최적화가 진 것처럼 보인다.
                    float inside = zone.InsideDistance + land.RoutePenalty;
                    float km = route.Distance;

                    if (km < bestFull && inside < fullLimit - RouteOptimizer.Epsilon(fullLimit))
                    {
                        bestFull = km;
                    }

                    if (km < bestPartial && inside < partialLimit - RouteOptimizer.Epsilon(partialLimit))
                    {
                        bestPartial = km;
                    }
                }
            }

            route.ClearWaypoints();

            Debug.Log($"[탐색검증] 격자 훑기 — 경유점 1개 x {samples:N0} 표본 / " +
                      $"완전 우회 {Km(bestFull)} / 부분 우회 {Km(bestPartial)}");

            CompareToGrid("완전 우회", fullKm, bestFull, tolerance);
            CompareToGrid("부분 우회", partialKm, bestPartial, tolerance);
        }

        /// <summary>최적화 값이 격자 값보다 같거나 나은지.</summary>
        private static void CompareToGrid(string name, float optimised, float grid, float tolerance)
        {
            if (float.IsInfinity(grid))
            {
                // 경유점 하나로는 못 만드는 목표다. 최적화는 다섯 개까지 쓰므로 이 자체는
                // 정상이지만, 이 목표만은 다른 방법으로 견주지 못했다는 뜻이라 그대로 적는다.
                Report($"{name} — 격자(경유점 1개)로는 이 목표를 만들 수 없어 견주지 못했다 " +
                       $"(최적화 {optimised:N1} km) — 다른 방법으로 잰 하한이 없는 자리다", true);
                return;
            }

            Report($"{name} — 최적화가 격자 전수보다 같거나 낫다 " +
                   $"(최적화 {optimised:N1} km / 격자 {grid:N1} km, " +
                   $"차이 {optimised - grid:+0.0;-0.0} km, 허용 {tolerance:F1} km) " +
                   "— 최적화를 자기 기준이 아니라 다른 방법으로 재는 자리다",
                   optimised <= grid + tolerance);
        }

        private static string Km(float value) =>
            float.IsInfinity(value) ? "못 찾음" : $"{value:N1} km";

        private static Rung Measure(
            DangerZone zone, VoyageRoute route, RouteEditor editor, float limit, int restarts)
        {
            List<Vector3> best = RouteOptimizer.Minimise(
                route, SailableRoute.Measure(land, () => zone.InsideDistance), limit,
                editor.maxWaypoints, restarts: restarts,
                seeds: SailableRoute.Seeds(baseline, route));

            if (best == null)
            {
                route.ClearWaypoints();
                return new Rung(float.PositiveInfinity, null);
            }

            route.SetWaypoints(best);
            float distance = route.Distance;
            route.ClearWaypoints();
            return new Rung(distance, best);
        }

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
