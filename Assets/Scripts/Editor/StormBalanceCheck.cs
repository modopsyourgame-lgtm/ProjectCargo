using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 폭풍을 어떻게 상대할지가 실력에 따라 갈리는지 잰다.
    ///
    /// 표가 둘이다. 선택의 시점이 다르면 한 표에 놓을 수 없다.
    ///
    ///   표 1 — 출항 시점: 폭풍 통과 vs 사전 우회.
    ///          아직 아무 데도 들어가지 않았고, 지도에서 항로를 정하는 중이다.
    ///   표 2 — 폭풍 진입 후: 계속 통과 vs 중도 탈출.
    ///          여기서 사전 우회는 이미 지나간 배다. 선택지에 넣으면 안 된다.
    ///
    /// 한동안 셋을 한 표에 놓고 "각각 최적 구간을 갖는가"를 물었는데, 그건 틀린 질문이었다.
    /// 중도 탈출은 이미 폭풍에 들어간 사람에게만 있는 선택지라, 출항 시점의 두 갈래와
    /// 견주면 언제나 진다 — 미리 피할 수 있으면 미리 피하는 게 싸기 때문이다.
    /// 그건 중도 탈출이 쓸모없다는 뜻이 아니라 표가 잘못됐다는 뜻이었다.
    ///
    /// 중도 탈출은 최선의 수가 아니라 "미리 피하지 못했을 때의 회수 수단"이다.
    /// 그래서 표 2에서는 오직 "그냥 계속 갈까"와만 견준다.
    ///
    /// 우회와 탈출 경로는 RouteOptimizer로 잰다. 내가 그린 항로가 아니라 낼 수 있는 최저 비용이다.
    ///
    /// 어느 싸움이 폭풍 중인지도 가정하지 않고 잰다. 항로를 균등 표본으로 훑어
    /// "위험 구역 노출 중 폭풍 구역과 겹치는 몫"을 구하고, 조우를 그 비율로 나눈다.
    /// 순서는 언제나 정확한 값이 먼저이고 균형은 그 위에서 잡는다.
    ///
    /// ── 알고 남긴 실패 (5-5, 육지 도입) ─────────────────────────────────
    ///
    /// <b>[5-5에서 닫혔다]</b> 아래는 그 전의 기록이다. 진입 지점을 바닥 항로 위에서 잡게 고쳤고,
    /// 진입 지점이 바다인지 보는 판정을 앞에 세웠다 — 자가 고장 나면 그 사실이 결과와
    /// 구별되게 먼저 말한다.
    ///
    /// <b>표 2(중도 탈출)를 못 잰다.</b> "진입 지점에서 빠져나갈 항로를 찾지 못했다"로 실패한다.
    ///
    /// 원인은 폭풍이나 탈출이 아니라 <b>진입 지점을 어디서 잡느냐</b>다.
    /// <see cref="StormEntryPoint"/>는 두 항구를 잇는 <b>직선</b>이 폭풍에 처음 닿는 자리를 쓴다.
    /// 육지가 들어온 뒤로 Singapore–Colombo 직선은 수마트라를 가로지르고,
    /// 그래서 그 진입 지점 (725, -168)은 <b>수마트라 안</b>이다.
    /// 육지 한가운데서 출발하는 항로는 당연히 없다 — 탈출 후보 0개가 나오는 이유다.
    ///
    /// 고칠 자리는 분명하다. 진입 지점을 직선이 아니라 <b>갈 수 있는 최단 항로</b> 위에서 잡으면 된다
    /// (BalanceLeverSweep의 조우 상한 판정을 5-5에서 같은 이유로 그렇게 고쳤다).
    /// 이번 커밋에 넣지 않은 것은 폭풍 쪽을 건드리지 않기로 했기 때문이지 어려워서가 아니다.
    ///
    /// 그때까지 이 판정은 <b>"폭풍 표 2에 갈림이 없다"가 아니라 "못 쟀다"</b>로 읽어야 한다.
    /// 둘은 다르다. 앞은 세계에 대한 사실이고 뒤는 자에 대한 사실이다.
    /// </summary>
    public static class StormBalanceCheck
    {
        /// <summary>로그 이름표. 판정은 <see cref="Verdict.Say"/>로 낸다 — 실패는 거기서 구조로 세어진다.</summary>
        private const string Tag = "폭풍균형";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>씬의 육지. 최저 우회를 재는 자리가 같은 자를 쓰게 한다.</summary>
        private static LandMass land;

        /// <summary>씬에 구워 둔 바닥 항로. "직진"이 놓일 자리다.</summary>
        private static ContractBaseline baseline;

        /// <summary>
        /// 경유점 한도. <b>씬에서 읽는다.</b>
        ///
        /// 예전에는 이 검사 두 자리만 5를 박아 두고 있었다. 다른 균형 측정은 전부
        /// RouteEditor.maxWaypoints를 읽는데 여기만 달랐다 — 같은 것을 두 곳에서 정한 자리다.
        /// 지금은 씬도 5라 어긋나지 않고, 한도 3~5에서 값이 한 자리도 안 움직여 크기도 0이다.
        /// 그래도 지운 이유는 <b>나중에 살아나기 때문이다</b> — 6-4에서 목을 더 놓아 항로가
        /// 좁아지면 한도가 물기 시작하고, 그때 어긋난 채면 "왜 폭풍 검사만 다른 답을 내지"로
        /// 찾게 된다. 이 프로젝트에서 세 번 겪은 모양이다.
        /// </summary>
        private static int maxWaypoints = 5;

        // 6판으로 재던 값이 30판에서 평상시 1.17 → 1.27척으로 움직였다.
        // 그 차이 하나가 실력 80% 구간의 주인을 바꿨다 — 표본이 모자라면 균형표가 한 칸씩 틀린다.
        private const int Trials = 30;

        /// <summary>
        /// 폭풍 표를 재는 쌍. <b>계약 기준 쌍(Singapore–Colombo)과 일부러 다르다.</b>
        ///
        /// 왜 다른가 — 계약 기준 쌍의 바닥 항로가 폭풍을 <b>0 km</b> 지나기 때문이다.
        /// 육지가 들어오기 전에는 그 축의 직선이 폭풍을 가로질렀는데, 지금 갈 수 있는 최단은
        /// 말라카 목을 지나면서 폭풍 원을 통째로 비켜 간다. 폭풍을 안 만나는 항로로
        /// "폭풍에 들어간 뒤의 선택"을 잴 수는 없다 — 그건 균형이 아니라 빈 표다.
        ///
        /// 그렇다고 계약 기준 쌍을 바꾸지는 않는다. 그 쌍은 기준값 파일 36항목이 전부 딛고 선
        /// 자리라, 바꾸면 이력이 통째로 끊긴다. 여기서만 다른 쌍을 쓰고, 그 사실을 적어 둔다.
        ///
        /// 왜 Singapore–Kolkata인가 — 바닥 항로의 폭풍 통과가 1,342 km로 가장 두꺼운 축에 들고
        /// (Penang–Kolkata 1,344 km와 사실상 같다), <b>Singapore 출발이라 목이 걸린다.</b>
        /// 표 2가 그동안 안 풀린 원인이 "탈출이 너무 싸다"였으니, 탈출이 비싼 쌍에서 재야
        /// 갈림이 보인다. 목을 지나야 하는 쌍은 우회로 빠져나가는 값이 비싸다.
        /// </summary>
        private static readonly string[] StormPair = { "Singapore", "Kolkata" };

        /// <summary>탈출 경로를 찾을 때 걸어 볼 "폭풍 구역 통과 거리" 한계값 (km).</summary>
        private static readonly float[] EscapeLimits = { 1f, 5f, 20f, 50f, 100f, 200f };

        /// <summary>언제 그리느냐. 폭풍을 이만큼 건넌 뒤에 지도를 연다.</summary>
        private static readonly float[] EscapeMoments = { 0f, 0.25f, 0.5f };

        /// <summary>
        /// 표 2가 실력 대신 moment로 갈릴 때, 실력을 고정해 둘 기준값.
        ///
        /// 2026-09-22, 표 2를 실력 축에서 moment 축으로 옮기며 정했다. 표 1이 이미 실력 50%
        /// ("중간")를 5-4 전체의 기준으로 세워 뒀다(<see cref="ContractLedger.repairPerHullDamage"/>
        /// 주석 — 표 1을 실력 50%에서 가르는 폭풍 비용에서 역산했다). 같은 기준을 표 2에도 그대로
        /// 쓴다 — 무개입(0%)·완벽(100%)은 극단이라 5-4가 겨냥하는 "보통 항해"를 대표하지 못하고,
        /// 이미 표 1이 쓰고 있는 기준을 표 2가 다시 정하면 5-4 전체가 두 기준을 갖게 된다.
        /// </summary>
        private const float ReferenceSkill = 0.5f;

        /// <summary>moment 축 갈림을 찾을 때 훑는 칸 수. 20이면 5%p 간격.</summary>
        private const int MomentSweepSteps = 20;

        /// <summary>J 를 정할 때 갈림을 놓을 자리 — moment 의 한가운데.</summary>
        private const float TargetMoment = 0.5f;

        /// <summary>갈림이 목표에서 이만큼 벗어나는 것까지를 J 의 "폭"으로 센다 (±10%p → moment 40~60%).</summary>
        private const float MomentWindow = 0.1f;

        /// <summary>J 쓸기 격자. 0%부터 칸 수 x 간격까지 (60 x 0.05%p = 3%).</summary>
        private const int JettisonSweepSteps = 60;

        private const float JettisonSweepStep = 0.0005f;

        // ── 화물 투기 J 의 내력 ──────────────────────────────────────────────────────
        //
        // J 는 이제 이 검사의 상수가 아니라 게임이 읽는 값이다 — ContractLedger.jettisonFraction (씬이 쥔다).
        // 왜 있고(중도 탈출의 대가) 언제 무는지(폭풍이 끝난 뒤 한 번)는 거기 적혀 있다. 여기에는 값이
        // 어떻게 정해져 왔는지만 남긴다.
        //
        // 1차 (2026-09-22, 폐기) — 표 2를 실력 50%에서 가르는 값. 실력 50%: 계속 $70,013 / 탈출 즉시
        //   $73,722(투기 전) → $3,709 를 깎아야 갈린다. $3,709 / 이송비 $127,776 = 2.90% → 3%.
        //   폭(실력 40~60%에서 갈리는 J)은 2.783~3.024%, 0.24%p — 가장자리였다.
        //   폭이 좁았던 이유는 실력 축 자체가 안 갈랐기 때문이다: 탈출은 폭풍 손상을 피하는 것이고 실력은
        //   해적 방어라 거의 무관해서 gapPre(skill)이 실력 0%에서 -$644, 100%에서 +$882, 전 구간 $1,526뿐이었다.
        //   그래서 판정 축을 실력에서 moment(탈출을 언제 결심하느냐)로 옮겼다.
        //
        // 2차 (2026-09-22 ~ 10-26, 폐기) — moment 축, 실력 50% 고정, 1%. 모델이 폭풍 손상을 max(이미 입은 몫,
        //   새 몫)으로 셀 때 잰 값이다: 갈림이 moment 40~60%에 드는 J 0.504~1.323%(폭 0.819%p), 가운데(0.9135%)에
        //   가장 가까운 깔끔한 수 1% → moment 약 48%. 게임은 합으로 센다(StormDamage.Total) — 모델을 합으로 고치자
        //   이 값은 이 모델의 값이 아니게 됐다 (같은 1%가 moment 46.5%에 놓인다).
        //
        // 3차 (2026-10-26, 지금 값) — 합 모델, moment 축, 실력 50% 고정, 0.85%. 아래 "화물 투기 J 쓸기"가 매 실행
        //   다시 잰다: 갈림을 moment 50%에 놓는 J 0.855%, 격자에서 가장 가까운 0.85%(갈림 50.1%), 갈림이 moment
        //   40~60%에 드는 J 0.445~1.264% = 폭 0.819%p. 폭은 J 가 아니라 기울기(통과 손상 x 수리 단가 / 이송비 =
        //   0.2 x 20.1 x $260 / $127,759)가 정해서 모델을 합으로 바꿔도 안 변한다. 그래서 어떤 J 로도 폭이 안
        //   나오는 일은 없다 (5-4 마무리 단계 2 의 중단 조건에 안 걸렸다).

        [MenuItem("Tools/Voyage/Run Storm Balance Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Additive);

            land = SailableRoute.Require("폭풍균형");
            baseline = SailableRoute.Baseline("폭풍균형");

            var routeEditor = Object.FindFirstObjectByType<RouteEditor>();
            if (routeEditor == null)
            {
                Verdict.Say(Tag, "경유점 한도 — 씬에서 RouteEditor를 찾지 못했다", false);
            }
            else
            {
                maxWaypoints = routeEditor.maxWaypoints;
            }

            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var zone = Object.FindFirstObjectByType<DangerZone>();
            var stormZone = Object.FindFirstObjectByType<StormZone>();
            var trigger = Object.FindFirstObjectByType<StormTrigger>();
            var stage = Object.FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);
            var ship = Object.FindFirstObjectByType<ShipController>();

            if (route == null || ledger == null || zone == null || stormZone == null
                || trigger == null || stage == null || ship == null)
            {
                Debug.LogError("[폭풍균형] 컴포넌트를 찾지 못했다.");
                return;
            }

            float calmRaids = MeasureRaids(stage, stormy: false);
            float stormRaids = MeasureRaids(stage, stormy: true);

            Debug.Log($"[폭풍균형] 전투 약탈 — 평상시 {calmRaids:F2}척 / " +
                      $"폭풍 중 {stormRaids:F2}척 / 차이 {stormRaids - calmRaids:+0.00;-0.00}");

            // 폭풍 표만 다른 쌍으로 잰다. 이유는 StormPair 주석에 있다.
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;

            if (registry != null)
            {
                PortMarker from = registry.Find(StormPair[0]);
                PortMarker to = registry.Find(StormPair[1]);

                if (from == null || to == null)
                {
                    Verdict.Say(Tag, $"기준 쌍 — {StormPair[0]}–{StormPair[1]} 를 씬에서 찾지 못했다", false);
                }
                else
                {
                    route.origin = from;
                    route.destination = to;
                    Debug.Log($"[폭풍균형] 기준 쌍 — {from.portName}–{to.portName} " +
                              "(계약 기준 쌍과 다르다. 계약 쪽 바닥 항로는 폭풍을 0 km 지난다)");
                }
            }

            Compare(route, ledger, zone, stormZone, trigger, ship, calmRaids, stormRaids);

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();
            route.ClearStartOverride();
        }

        /// <summary>
        /// 전투 한 판의 약탈 척수. 폭풍 날씨를 걸고/풀고 각각 여러 판 돌려 평균을 낸다.
        /// 무개입 기준이다 — 플레이어가 아무것도 하지 않았을 때의 값.
        /// </summary>
        private static float MeasureRaids(SeaStage stage, bool stormy)
        {
            var resolution = Object.FindFirstObjectByType<CombatResolution>(FindObjectsInactive.Include);
            if (resolution == null)
            {
                return 0f;
            }

            int total = 0;

            for (int trial = 0; trial < Trials; trial++)
            {
                stage.EndCombat();
                stage.helm.RestoreHull();
                stage.helm.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                stage.squad.sectorSeed = trial;
                stage.team.randomSeed = trial + 100;

                stage.BeginCombat();
                stage.helm.ResetToCruise();
                stage.SetStormWeather(stormy);
                resolution.ResetResolution();

                int guard = 0;
                while (!resolution.IsFinished && guard++ < 40000)
                {
                    stage.helm.Advance(0.05f);
                    stage.squad.Advance(0.05f);
                    stage.team.Advance(0.05f);
                    stage.boarding.Advance(0.05f);
                    resolution.Advance(0.05f);
                }

                total += resolution.RaidedCount;
                stage.SetStormWeather(false);
            }

            stage.EndCombat();
            return total / (float)Trials;
        }

        /// <summary>폭풍에 들어간 뒤 지도에서 다시 그린 항로 하나.</summary>
        private class Escape
        {
            public float Limit;

            /// <summary>진입 지점부터 다시 그린 경유점들.</summary>
            public List<Vector3> Waypoints;

            /// <summary>폭풍에 들어선 자리. 실제 항해는 여기를 지나간다.</summary>
            public Vector3 Entry;

            /// <summary>지도에서 잰 항로 길이 (km). 조타로 크게 도는 몫은 빠져 있다.</summary>
            public float PlannedKm;

            /// <summary>실제로 항해해 본 거리 (km). 연료비는 이 값으로 매겨진다.</summary>
            public float SailedKm;

            /// <summary>그 항로가 폭풍 구역 안을 지나는 거리 (km).</summary>
            public float StormKm;

            public int Events;

            /// <summary>위험 구역 노출 중 폭풍 구역과 겹치는 몫. 어느 싸움이 폭풍 중인지를 가른다.</summary>
            public float StormShare;
        }

        /// <summary>세 갈래를 실력별로 견준다.</summary>
        private static void Compare(
            VoyageRoute route, ContractLedger ledger, DangerZone zone, StormZone stormZone,
            StormTrigger trigger, ShipController ship, float calmRaids, float stormRaids)
        {
            // 운항비 식은 ContractLedger가 들고 있다. 인건은 계약 고정이라 거리에 붙지 않는다.
            float contractKm = route.ContractDistance;
            float shipping = contractKm * ledger.shippingPerKm * ledger.ShippingMultiplier;
            float raidLoss = ledger.RaidLossPerEvent;
            float repair = ledger.repairPerHullDamage;

            // 투기 비율은 게임이 읽는 값 그대로다 (씬의 ContractLedger). 여기서 따로 들고 있으면
            // 모델이 재는 투기와 게임이 무는 투기가 갈라진다.
            float jettisonFraction = ledger.jettisonFraction;

            // ── 1. 폭풍 통과 — 바닥 항로 ───────────────────────────────────
            //
            // 예전에는 두 항구를 잇는 직선이었다. 육지가 들어온 뒤로 이 축의 직선은
            // 수마트라를 가로질러 아무도 못 간다 — 갈 수 없는 길의 폭풍 통과 거리를
            // "통과 갈래의 값"으로 쓰고 있었다.
            SailableRoute.ApplyFloor(route, baseline, "폭풍균형");

            int throughEvents = zone.ExpectedEvents;
            int throughPirates = throughEvents - 1;
            float insideKm = stormZone.InsideDistance;
            float throughDamage = StormDamage.ForInsideKm(insideKm, trigger.damagePerInsideKm);
            float stormRepair = throughDamage * repair;
            float throughShare = StormShareOfDanger(new List<Vector3>(route.Points), zone, stormZone);

            Debug.Log($"[폭풍균형] 폭풍 통과 — 구역 {insideKm:F0} km / 손상 {throughDamage:F1} = " +
                      $"{ContractLedger.FormatAmount(-stormRepair)} / " +
                      $"조우 {throughEvents}회 (해적 {throughPirates} · 폭풍 1) / " +
                      $"위험 노출 중 폭풍 몫 {throughShare * 100f:F0}%");

            // 한동안 통과 쪽 해적을 "전부 폭풍 중"으로 계산했다. 근거는 "폭풍 구역이 위험 구역에
            // 잠겨 있어 통과 항로의 해적은 대체로 구역 안에서 붙는다"였는데, 실제로 재 보니
            // 위험 구역 노출 중 폭풍과 겹치는 몫은 26%였다. 근거가 틀린 위에서 맞춘 균형은
            // 애초에 틀린 값을 맞춘 것이라, 지금은 세 갈래 모두 실측 몫으로 가른다.
            float throughStormy = throughPirates * throughShare;
            float throughCalm = throughPirates - throughStormy;

            Debug.Log($"[폭풍균형] 통과 쪽 해적 {throughPirates}판 — " +
                      $"폭풍 중 {throughStormy:0.00} · 평상시 {throughCalm:0.00} (실측 몫 {throughShare * 100f:F0}%)");

            // 실제로 항해해 보는 것도 바닥 항로로 한다. null을 넘기면 직선으로 되돌아가는데,
            // 그 직선은 이 축에서 수마트라를 관통한다.
            var floorWaypoints = new List<Vector3>(route.waypoints);
            float floorPlanned = route.Distance;
            float throughSailed = MeasureSailed(
                route, ship, floorWaypoints.Count > 0 ? floorWaypoints : null);

            Debug.Log($"[폭풍균형] 폭풍 통과 거리 — 계약 직선 {contractKm:F0} km / " +
                      $"바닥 계획 {floorPlanned:F0} km / " +
                      $"실제 항해 {throughSailed:F0} km (+{throughSailed - floorPlanned:F0})");

            // ── 2. 사전 우회 — 낼 수 있는 최저 비용 ────────────────────────
            List<Vector3> avoid = RouteOptimizer.Minimise(
                route, SailableRoute.Measure(land, () => stormZone.InsideDistance), 0.5f,
                maxWaypoints, restarts: RouteOptimizer.BalanceRestarts,
                seeds: SailableRoute.Seeds(baseline, route));

            if (avoid == null)
            {
                Verdict.Say(Tag, "폭풍 우회 — 경유점 5개로 피할 수 없다", false);
                return;
            }

            route.SetWaypoints(avoid);
            float avoidPlanned = route.Distance;
            int avoidPirates = zone.ExpectedEvents;
            route.ClearWaypoints();

            float avoidKm = MeasureSailed(route, ship, avoid);

            Debug.Log($"[폭풍균형] 사전 우회 (최저) — 경유점 {avoid.Count}개 / " +
                      $"계획 {avoidPlanned:F0} km / 실제 항해 {avoidKm:F0} km " +
                      $"(+{avoidKm - avoidPlanned:F0}, 조타로 크게 돈 몫) / " +
                      $"계약 대비 +{avoidKm - contractKm:F0} km = " +
                      $"{ContractLedger.FormatAmount(-ledger.DetourCostFor(avoidKm - contractKm))} / " +
                      $"조우 {avoidPirates}회 (전부 해적)");

            // ── 3. 중도 탈출 ───────────────────────────────────────────────
            List<Escape> escapes = BuildEscapes(route, zone, stormZone, trigger, ledger, contractKm);

            // 실제로 항해해 본다. 급하게 꺾는 항로일수록 계획 거리가 값을 낮춰 잡는다.
            foreach (Escape escape in escapes)
            {
                var path = new List<Vector3> { escape.Entry };
                path.AddRange(escape.Waypoints);
                escape.SailedKm = MeasureSailed(route, ship, path);

                Debug.Log($"[폭풍균형] 중도 탈출 실제 거리 — 한계 {escape.Limit:F0} km / " +
                          $"계획 {escape.PlannedKm:F0} km → 실제 {escape.SailedKm:F0} km " +
                          $"(+{escape.SailedKm - escape.PlannedKm:F0})");
            }
            if (escapes.Count == 0)
            {
                Verdict.Say(Tag, "중도 탈출 — 진입 지점에서 빠져나갈 항로를 찾지 못했다", false);
                return;
            }

            float Through(float skill) =>
                shipping - ledger.OperatingCostFor(throughSailed) - stormRepair
                - (throughStormy * stormRaids + throughCalm * calmRaids) * (1f - skill) * raidLoss;

            float Around(float skill) =>
                shipping - ledger.OperatingCostFor(avoidKm)
                - avoidPirates * calmRaids * (1f - skill) * raidLoss;

            // jettison 은 투기 비율이다 — 표는 jettisonFraction 으로, 쓸기는 값을 바꿔 가며 부른다.
            float Escaping(float moment, float skill, float jettison) => BestEscapeNet(
                escapes, moment, skill, shipping, ledger, raidLoss,
                throughDamage, trigger.damagePerInsideKm, calmRaids, stormRaids, jettison);

            // ══ 표 1. 출항 시점 — 폭풍에 들어갈까 말까 ═════════════════════
            Debug.Log("[폭풍균형] === 표 1. 출항 시점의 선택 — 폭풍 통과 vs 사전 우회 ===");

            bool throughWins = false;
            bool aroundWins = false;
            float crossoverOne = -1f;
            string previousOne = null;

            for (int i = 0; i <= 10; i++)
            {
                float skill = i / 10f;
                float through = Through(skill);
                float around = Around(skill);

                string pick = through >= around ? "폭풍 통과" : "사전 우회";
                if (pick == "폭풍 통과") { throughWins = true; } else { aroundWins = true; }
                if (previousOne != null && pick != previousOne && crossoverOne < 0f)
                {
                    crossoverOne = skill;
                }

                previousOne = pick;

                Debug.Log($"[폭풍균형]   실력 {skill * 100f:F0}% — " +
                          $"통과 {ContractLedger.FormatAmount(through)} / " +
                          $"우회 {ContractLedger.FormatAmount(around)} " +
                          $"(차이 {ContractLedger.FormatAmount(through - around)}) → {pick}");
            }

            bool splitOne = throughWins && aroundWins;
            Verdict.Say(Tag,
                $"표 1 갈림 — {(crossoverOne >= 0f ? $"실력 {crossoverOne * 100f:F0}% 안팎" : "없음")}",
                splitOne, "없으면 한쪽이 전 구간에서 이긴다 — 5-4 에서 폭풍 단가·탈출 대가로 볼 자리");

            BalanceFindings.Record("폭풍 표1 갈림",
                                   crossoverOne >= 0f ? $"실력 {crossoverOne * 100f:F0}%" : "없음");

            // ══ 표 2. 폭풍 진입 후 — 계속 갈까 빠져나갈까 ═════════════════
            //
            // 사전 우회는 여기 없다. 이미 폭풍 안이라 그 배는 지나갔다.
            Debug.Log("[폭풍균형] === 표 2. 폭풍 진입 후의 선택 — 계속 통과 vs 중도 탈출 ===");
            Debug.Log($"[폭풍균형] 탈출 대가 — 화물 투기 {jettisonFraction * 100f:F2}% × 이송비 " +
                      $"{ContractLedger.FormatAmount(shipping)} = {ContractLedger.FormatAmount(-ContractLedger.JettisonCost(shipping, jettisonFraction))} " +
                      "(폭풍당 한 번, 스토리 안에서 몇 번 다시 그리든 안 늘어난다)");

            bool laterIsWorse = true;

            for (int i = 0; i <= 10; i++)
            {
                float skill = i / 10f;
                float keep = Through(skill);

                var moments = new float[EscapeMoments.Length];
                for (int m = 0; m < EscapeMoments.Length; m++)
                {
                    moments[m] = Escaping(EscapeMoments[m], skill, jettisonFraction);
                }

                // 늦게 그릴수록 나빠져야 한다. 이미 건넌 몫이 되돌아오지 않기 때문이다.
                for (int m = 1; m < moments.Length; m++)
                {
                    if (moments[m] > moments[m - 1] + 0.5f) { laterIsWorse = false; }
                }

                // 실력으로는 갈리지 않는다(2026-09-22 확인) — 이 줄은 그 증거로 남긴다.
                // "즉시 대비 계속"이 실력 0→100%에서 거의 안 움직이는 것이 보여야 한다.
                Debug.Log($"[폭풍균형]   실력 {skill * 100f:F0}% — " +
                          $"계속 {ContractLedger.FormatAmount(keep)} / " +
                          $"탈출 즉시 {ContractLedger.FormatAmount(moments[0])} · " +
                          $"25% {ContractLedger.FormatAmount(moments[1])} · " +
                          $"50% {ContractLedger.FormatAmount(moments[2])} " +
                          $"(즉시 대비 계속 {ContractLedger.FormatAmount(keep - moments[0])})");
            }

            // ── 표 2 갈림 — 실력이 아니라 moment로 잰다 (2026-09-22) ──────────
            //
            // 위 줄들이 보여주듯 실력 축의 격차는 거의 안 움직인다(0%: -$644 · 100%: +$882,
            // 폭 $1,526 — 실력이 표 2를 가르지 않는다는 것을 값으로 확인했다). 반면 moment
            // (탈출을 언제 결심하느냐)는 축 하나로 -$3,709(즉시)에서 +$1,450(100%, 이미 다 지남)까지
            // 거의 선형으로 움직인다. "폭풍 안에서 계속 갈까 빠져나올까"는 실력이 아니라
            // 언제 결심하느냐의 문제였다 — 그래서 판정 축을 여기로 옮긴다.
            //
            // 실력은 ReferenceSkill로 고정한다. 표 1이 이미 실력 50%("중간")를 이 5-4 전체의
            // 기준으로 세웠으니(1을 실력 50%에서 가르는 값으로 정했다 — repairPerHullDamage 주석
            // 참고) 같은 기준을 그대로 쓴다 — 무개입(0%)·완벽(100%)은 그 자체로 정상 동작을
            // 대표하지 않는 극단이라 기준으로 못 쓴다.
            float keepAtReference = Through(ReferenceSkill);

            // moment 를 훑어 "계속 vs 탈출"이 처음 갈리는 moment 를 낸다. 갈림이 없으면 -1.
            // 표 2 판정과 아래 J 쓸기가 같은 자를 쓴다 — 두 자리에 따로 두면 한쪽만 고치는 실수가 난다.
            float CrossoverMoment(float jettison)
            {
                float previousGap = float.NaN;

                for (int mi = 0; mi <= MomentSweepSteps; mi++)
                {
                    float moment = (float)mi / MomentSweepSteps;
                    float gap = keepAtReference - Escaping(moment, ReferenceSkill, jettison);

                    if (!float.IsNaN(previousGap) && Mathf.Sign(gap) != Mathf.Sign(previousGap))
                    {
                        // 선형 보간 — 두 표본 사이 어디서 부호가 바뀌는지.
                        float step = 1f / MomentSweepSteps;
                        float fraction = previousGap / (previousGap - gap);
                        return moment - step + step * fraction;
                    }

                    previousGap = gap;
                }

                return -1f;
            }

            float crossoverMoment = CrossoverMoment(jettisonFraction);

            Debug.Log($"[폭풍균형]   moment 축 (실력 {ReferenceSkill * 100f:F0}% 고정) — " +
                      $"계속 {ContractLedger.FormatAmount(keepAtReference)} / " +
                      $"즉시 {ContractLedger.FormatAmount(Escaping(0f, ReferenceSkill, jettisonFraction))} / " +
                      $"100% {ContractLedger.FormatAmount(Escaping(1f, ReferenceSkill, jettisonFraction))}");

            bool splitTwo = crossoverMoment >= 0f;
            Verdict.Say(Tag,
                $"표 2 갈림 — {(splitTwo ? $"moment {crossoverMoment * 100f:F0}% 안팎 (실력 {ReferenceSkill * 100f:F0}% 고정)" : "없음")}",
                splitTwo, "없으면 한쪽이 전 구간에서 이긴다 — moment 0%(즉시)와 100%(다 지남) 사이 어디서도 안 갈리는 것");

            BalanceFindings.Record("폭풍 표2 갈림",
                                   splitTwo ? $"moment {crossoverMoment * 100f:F0}%" : "없음 (5-4 대기)");

            // ── 화물 투기 J 쓸기 (5-4 마무리 단계 2, 2026-10-26) ─────────────────────
            //
            // 모델의 손상을 게임과 같은 합으로 고쳤으므로(StormDamage) 옛 J(max 모델 위에서 잰 값)는 무효다.
            // 표 2 갈림 moment 를 J 에 대해 쓸고, 갈림을 TargetMoment 에 놓는 J 와 그 J 의 폭
            // (갈림이 TargetMoment ± MomentWindow 안에 드는 J 의 범위)을 낸다.
            //
            // 모든 후보에 같은 J 항(이송비 × J)이 붙으므로 어느 후보가 최고인지는 J 에 안 흔들린다.
            // 그래서 gap(moment; J) = gapPre(moment) + 이송비 × J 이고, moment 에서 갈리게 하는 J 는
            // 닫힌 식 J(moment) = −gapPre(moment) / 이송비 다. 아래서 쓸기 자로 다시 재어 이 식과 대조한다.
            float GapPre(float moment) => keepAtReference - Escaping(moment, ReferenceSkill, 0f);
            float JettisonSplittingAt(float moment) => -GapPre(moment) / shipping;

            Debug.Log($"[폭풍균형] === 화물 투기 J 쓸기 — 표 2 갈림 moment (실력 {ReferenceSkill * 100f:F0}% 고정, 합 모델) ===");

            float sweepBestJ = 0f;
            float sweepBestCrossover = -1f;
            float sweepBestDistance = float.MaxValue;

            for (int ji = 0; ji <= JettisonSweepSteps; ji++)
            {
                float j = ji * JettisonSweepStep;
                float crossover = CrossoverMoment(j);

                string where;
                if (crossover >= 0f)
                {
                    where = $"moment {crossover * 100f:F1}%";

                    float distance = Mathf.Abs(crossover - TargetMoment);
                    if (distance < sweepBestDistance)
                    {
                        sweepBestDistance = distance;
                        sweepBestJ = j;
                        sweepBestCrossover = crossover;
                    }
                }
                else
                {
                    // 갈림이 없으면 어느 쪽이 전 구간에서 이기는지.
                    where = GapPre(0f) + shipping * j > 0f
                        ? "갈림 없음 — 계속이 전 구간 승"
                        : "갈림 없음 — 탈출이 전 구간 승";
                }

                Debug.Log($"[폭풍균형]   J {j * 100f:F2}% ({ContractLedger.FormatAmount(-shipping * j)}) → {where}");
            }

            float jEarly = JettisonSplittingAt(TargetMoment - MomentWindow);
            float jCenter = JettisonSplittingAt(TargetMoment);
            float jLate = JettisonSplittingAt(TargetMoment + MomentWindow);
            float jWidth = jEarly - jLate;
            float crossoverAtCenter = CrossoverMoment(jCenter);

            Debug.Log($"[폭풍균형] 화물 투기 J — 갈림을 moment {TargetMoment * 100f:F0}%에 놓는 J {jCenter * 100f:F3}% " +
                      $"(= {ContractLedger.FormatAmount(-shipping * jCenter)}, 그 J 로 쓸기 자에 다시 재면 " +
                      $"moment {crossoverAtCenter * 100f:F2}%) / " +
                      $"갈림이 moment {(TargetMoment - MomentWindow) * 100f:F0}~{(TargetMoment + MomentWindow) * 100f:F0}%에 드는 J " +
                      $"{jLate * 100f:F3}~{jEarly * 100f:F3}% = 폭 {jWidth * 100f:F3}%p / " +
                      $"쓸기 격자({JettisonSweepStep * 100f:F2}%p 간격)에서 가장 가까운 J {sweepBestJ * 100f:F2}% " +
                      $"(갈림 {sweepBestCrossover * 100f:F1}%)");

            BalanceFindings.Record("폭풍 J 갈림 50%", $"{jCenter * 100f:F3}%");
            BalanceFindings.Record("폭풍 J 폭", $"{jWidth * 100f:F3}%p (갈림 moment 40~60%)");

            Verdict.Say(Tag,
                $"J 닫힌 식과 쓸기 자가 같다 — J {jCenter * 100f:F3}% 로 다시 재면 moment {crossoverAtCenter * 100f:F2}% " +
                $"(목표 {TargetMoment * 100f:F0}%)",
                crossoverAtCenter >= 0f && Mathf.Abs(crossoverAtCenter - TargetMoment) < 0.005f,
                "모든 후보에 같은 J 항이 붙어 최고 후보가 J 에 안 흔들린다는 전제를 값으로 확인한다. 어긋나면 J 를 식으로 못 구한다");

            bool inWindow = splitTwo
                            && crossoverMoment >= TargetMoment - MomentWindow
                            && crossoverMoment <= TargetMoment + MomentWindow;
            Verdict.Say(Tag,
                $"표 2 갈림이 의도한 자리에 든다 — 지금 J {jettisonFraction * 100f:F2}% 에서 " +
                (splitTwo ? $"moment {crossoverMoment * 100f:F1}%" : "갈림 없음") +
                $" (목표 {TargetMoment * 100f:F0}% ± {MomentWindow * 100f:F0}%p) / 이 구간에 드는 J 의 폭 {jWidth * 100f:F3}%p",
                inWindow,
                "J 는 갈림을 moment 한가운데에 놓도록 5-4 마무리 단계 2에서 쟀다. 밖이면 단가·손상 식·운항비 중 무엇이 움직였는지 볼 것");

            // ── 표 2 갈림이 없는 것에 대하여 (5-3(b) 시점의 판단) ──────────────
            //
            // 지금은 탈출이 전 구간에서 이긴다. 실력 0%에서 $6,950, 100%에서 $5,679 유리하다.
            // 폭풍을 뚫으면 손상 10.0 x $600 = $6,024를 물지만, 탈출은 우회 몇백 달러면 된다.
            //
            // 이걸 배치로 풀 수는 없다. 계속 통과가 이기려면 탈출 비용이 $5,679를 넘어야 하고,
            // 연료 $3.1/km 기준 **추가 우회 1,832 km**가 필요하다 — 지도를 뒤덮는 크기다.
            // 그래서 5-3(b)에서는 손대지 않고 덮개와 절대 좌표 전환만 했다.
            //
            // 5-4에서 볼 지렛대 후보 (지금 정하는 것이 아니라 후보로만 적어 둔다.
            // 괄호 안 값은 이 글을 쓴 5-3(b) 때의 것이다 — 아래 $600도 그때 값이고, 5-4에서 내렸다.
            // 지금 값은 여기 적지 않는다. 적으면 또 낡는다 — ContractLedger.repairPerHullDamage와
            // StormTrigger.damagePerInsideKm이 정하고, 씬(Voyage.unity)이 그 값을 쥔다):
            //   · 손상 계수 damagePerInsideKm (그때 0.015/km)
            //   · 수리 단가 repairPerHullDamage (그때 $600/손상)
            //   · **중도 탈출에 연료 말고 다른 대가가 없다는 점.** 지금 탈출은 기름값만 낸다 —
            //     시간이나 화물, 계약 조건에 대가가 붙으면 이 표가 통째로 달라진다.
            //
            // ── 5-4 에 못 박는다 — 목으로는 못 푼다 (2026-09-14, ㉪ 뒤 값) ──────────
            //
            // ㉪(서쪽 육지 다섯 + 말라카 목 원 셋)을 넣고 다시 잰 값 (Logs/balance.log, 09-08 23:16,
            // 조타 회귀와 무관함을 값으로 확인 — StormBalance 는 항해 전에 ResetToCruise 를 부른다):
            //
            //   폭풍 통과       구역 1,342 km / 손상 20.1 = -$12,079 / 조우 3회 (해적 2 · 폭풍 1)
            //   사전 우회 최저  경유점 4개 / +181 km = -$996 / 조우 3회 (전부 해적)
            //   표 1 (통과 vs 사전 우회)  갈림 없음 — 우회가 실력 0%에서 $2,585, 100%에서 $11,162 이긴다
            //   표 2 (계속 vs 중도 탈출)  갈림 없음 — 탈출 즉시가 실력 0%에서 $11,253, 100%에서 $9,714 이긴다
            //
            // 우회 $996 대 손상 $12,079 — <b>12배</b>다. 목 원 셋을 넣어도 사전 우회는 +181 km 에 그친다 —
            // 목이 조이는 자리(말라카 남·중·북, x 917~1122, 싱가포르 앞)와 폭풍이 걸리는 자리
            // (수마트라 서쪽 외해, x 358 · z -268, r 380)가 다르다. 목은 항로를 좁히지 폭풍 쪽으로 밀지 않는다.
            // <b>어떤 배치로도 12배는 안 뒤집힌다 — 목으로는 못 푼다.</b>
            // 5-3(b)의 "+1,832 km 가 필요하다"가 ㉪ 뒤에도 그대로 선다.
            //
            // 단가와 원 자리 중 어느 쪽인가 — 값으로 한 줄: 표 1을 실력 50%에서 가르려면 통과 손상이
            // $12,079 → $5,205 (-57%) 여야 한다(우회 값은 그대로라고 놓고). 단가로는 0.015 → 0.0065/km
            // (또는 $600 → $259/손상). 원 자리로는 통과 1,342 → 578 km, 즉 -764 km 인데 그건 폭풍 원의
            // <b>지름(760 km)만큼</b>이라 자리를 옮기는 것이 아니라 항로에서 치우는 것이다.
            // 그래서 5-4에서 볼 것은 원 자리가 아니라 <b>단가(손상 계수·수리 단가)와 탈출 대가</b>다.
            //
            // ── 5-4 를 열 때 먼저 잴 것 (2026-09-15, 6-4 를 닫으며) ─────────────────
            //
            // 남은 어긋난 판정 셋이 전부 여기 있다 — 표 1 갈림 없음(사전 우회가 실력 0%에서 $2,579, 100%에서 $11,156 이긴다:
            // 우회 -$996 대 통과 손상 -$12,080, 12배), 표 2 갈림 없음(탈출 즉시가 $9,734~$11,273 이긴다), 조우 상한이
            // 안 물린다(상한 5 / 닿으려면 구역 2,192 km / Singapore–Chennai 2,223 km = 101%, 15쌍 중 1쌍). 09-15 균형 도장
            // (04:52)의 값이고, 세 값 모두 ㉮㉯·해안 띄움에 한 자리도 안 움직였다.
            //
            // 순서는 이렇다. ① <b>출발값을 한 도장에 굳힌다</b> — 폭풍 통과(구역 1,342 km · 손상 20.1 · -$12,080), 사전 우회
            // (+181 km · -$996), 수리비 칸별 평균(가까움 -$1,652 / 중간 -$5,398 / 먼 -$4,201, 15쌍 중 7쌍만 폭풍), 세 칸 사다리
            // (폭 0.543 · 최소 0.272), 상한 101%. 5-4 의 모든 값은 이 줄과 견준다. ② <b>단가 둘을 쓸어 본다</b> — 표 1 을 실력 50%에서
            // 가르는 값은 damagePerInsideKm 0.015 → 0.0065 (또는 repairPerHullDamage $600 → $259)인데(위 계산), 단가는 폭풍만
            // 움직이는 것이 아니다: 수리비 분포($0 아니면 -$6,000, 그 사이가 없다)와 사다리 폭이 같이 움직인다. 그래서 단가 하나를
            // 바꿀 때마다 표 1·표 2·수리비 칸·사다리·상한을 <b>같은 균형 실행(2시간) 하나</b>로 낸다 — 따로 재면 서로 견줄 수 없다.
            // ③ <b>탈출 대가는 값보다 먼저 정할 것이다</b> — 지금 중도 탈출은 기름값만 낸다(우회 +152~162 km). 시간·화물·계약 조건 중
            // 무엇에 대가를 붙일지는 기획 판단이고, 정하기 전에는 표 2 를 숫자로 눌러 만들지 않는다(BalanceLeverSweep 머리말 —
            // 폭풍은 미리 피하는 것으로 확정, 탈출은 정답). 그 판단이 서면 표 2 갈림이 값으로 다시 살아나는지 ②와 같은 실행에서 본다.
            // ④ 마지막으로 <b>상한</b> — 단가·구역을 만진 뒤 상한에 닿는 쌍이 1에서 늘지 않는지 같은 도장에서 확인한다. 늘면 "더 위험한
            // 길이 더 위험하지 않다"가 되어 우회할 이유가 사라진다. 자는 그대로 둔다 — 실패 세기(구조)·FailedValues·아는 틈은
            // 6-4 에서 세운 것이고, 5-4 는 그 위에서 값을 움직이는 일이다.
            Verdict.Say(Tag, $"표 2 늦을수록 나빠지는가 — {(laterIsWorse ? "예" : "아니오")}",
                        laterIsWorse, "늦게 그려도 손해가 없으면 서두를 이유가 없다");
        }

        /// <summary>
        /// 폭풍 한가운데서 항로를 다시 그린 폭풍 하나가 끝났을 때의 손상 총량.
        ///
        /// 이미 건넌 몫은 되돌아오지 않는다 — 다시 그려도 그 위에 새 몫이 더해진다. 게임이 그렇게 센다
        /// (StormRun.Replan은 Damage를 두고 남은 몫만 갈아 끼운다). 식은 <see cref="StormDamage"/> 한 곳이다.
        /// 여기서 max로 근사하던 때는 게임과 값이 달랐다 — 모델의 손상은 이 함수 하나로만 나가고,
        /// <see cref="StormDamageCheck"/>가 같은 폭풍을 실제 StormRun으로 돌려 이 값과 대조한다.
        ///
        /// 이미 건넌 몫 = moment × 통과 손상: moment가 "통과 손상의 몇 %를 이미 입었나"이고
        /// 손상은 건넌 거리에 비례해 들어오기 때문이다(StormRun.Advance — 이것도 StormDamageCheck가 본다).
        /// </summary>
        /// <param name="moment">다시 그리기 전에 통과 손상의 몇 %를 이미 입었나 (0~1).</param>
        /// <param name="throughDamage">그냥 통과했을 때의 손상 총량 (진입 시점의 각오).</param>
        /// <param name="escapeStormKm">새 항로가 폭풍 구역 안을 지나는 거리 (km).</param>
        internal static float EscapeDamage(
            float moment, float throughDamage, float escapeStormKm, float damagePerInsideKm)
        {
            return StormDamage.Total(
                moment * throughDamage,
                StormDamage.ForInsideKm(escapeStormKm, damagePerInsideKm));
        }

        /// <summary>
        /// 이 후보가 게임에서 탈출로 읽히는가 — 폭풍이 끝난 뒤 입은 손상이 들어설 때의 각오(통과 손상)보다
        /// 문턱 이상 줄었는가. 게임(StormRun.Finish)과 같은 <see cref="StormDamage.IsEscape"/>로 묻는다.
        ///
        /// 모든 후보에 투기를 무는 때가 있었다. 그러면 이미 다 건넌 뒤에 다시 그리는 것처럼 손상이 하나도
        /// 안 줄어드는 후보에도 투기가 붙어, 게임이 무는 때와 모델이 무는 때가 갈린다.
        /// <see cref="StormDamageCheck"/>가 모든 시나리오에서 이 값과 게임의 판정이 같은지 대조한다.
        /// </summary>
        internal static bool IsEscaped(
            float moment, float throughDamage, float escapeStormKm, float damagePerInsideKm)
        {
            return StormDamage.IsEscape(
                EscapeDamage(moment, throughDamage, escapeStormKm, damagePerInsideKm), throughDamage);
        }

        /// <summary>
        /// 이 후보가 무는 투기 비용. 탈출이면 장부와 같은 <see cref="ContractLedger.JettisonCost"/>, 아니면 0.
        /// 투기를 운임에서 빼는 게 아니라 <b>비용으로</b> 센다 — 처음부터 그랬고, 장부(Jettison)가 같은 산수다.
        /// </summary>
        internal static float EscapeJettison(bool escaped, float shipping, float jettisonFraction)
        {
            return escaped ? ContractLedger.JettisonCost(shipping, jettisonFraction) : 0f;
        }

        /// <summary>그 시점에 그린 탈출 중 가장 나은 순수익.</summary>
        private static float BestEscapeNet(
            List<Escape> escapes, float moment, float skill, float shipping, ContractLedger ledger,
            float raidLoss, float throughDamage, float damagePerInsideKm,
            float calmRaids, float stormRaids, float jettison)
        {
            float best = float.NegativeInfinity;

            foreach (Escape escape in escapes)
            {
                float damage = EscapeDamage(moment, throughDamage, escape.StormKm, damagePerInsideKm);

                // 탈출로 읽혀야 투기를 문다 — 게임이 폭풍이 끝난 뒤 가리는 것과 같은 함수로 묻는다.
                bool escaped = IsEscaped(moment, throughDamage, escape.StormKm, damagePerInsideKm);

                // 폭풍이 조우 하나를 가져갔으므로 나머지가 해적이다.
                float pirates = Mathf.Max(0, escape.Events - 1);
                float stormy = pirates * escape.StormShare;
                float calm = pirates - stormy;

                float net = shipping - ledger.OperatingCostFor(escape.SailedKm)
                            - damage * ledger.repairPerHullDamage
                            - (stormy * stormRaids + calm * calmRaids) * (1f - skill) * raidLoss
                            - EscapeJettison(escaped, shipping, jettison);

                if (net > best)
                {
                    best = net;
                }
            }

            return best;
        }

        /// <summary>
        /// 폭풍 진입 지점에서 다시 그린 항로들. 한계값을 여러 개 걸어 각각의 최단 경로를 얻는다.
        ///
        /// 배는 폭풍 동안 지도에서 멈춰 있으므로, 다시 그리는 출발점은 언제나 진입 지점이다.
        /// 그래서 "언제 그리느냐"는 경로를 바꾸지 않고 이미 치른 손상만 바꾼다.
        /// </summary>
        /// <summary>
        /// 이 항로를 실제로 항해했을 때 지나가는 거리 (km).
        ///
        /// 계획 거리(route.Distance)는 꺾인 항로의 값을 낮춰 잡는다 — 자동 항해가 조타를 거치면서
        /// 코너에서 크게 돌기 때문이다. 연료비는 지나간 거리로 매겨지므로 여기서 실제로 항해해 본다.
        /// 급하게 꺾는 항로일수록 차이가 커지고, 중도 탈출이 바로 그런 항로다.
        ///
        /// 지도에서 잰 길이로 균형을 잡으면 3-6에서 우회 비용을 잘못 재고 맞췄던 것과 같은 실수가 된다.
        /// </summary>
        private static float MeasureSailed(
            VoyageRoute route, ShipController ship, IEnumerable<Vector3> waypoints)
        {
            route.ClearStartOverride();
            if (waypoints == null)
            {
                route.ClearWaypoints();
            }
            else
            {
                route.SetWaypoints(waypoints);
            }

            ship.ResetToStart();

            int guard = 0;
            while (!ship.IsDocked && guard++ < 400000)
            {
                ship.Advance(0.1f);
            }

            float sailed = ship.TotalSailedDistance;
            if (!ship.IsDocked)
            {
                Debug.LogError($"[폭풍균형] 실제 거리 측정 실패 — 정박하지 못했다 " +
                               $"(지나온 {sailed:F0} km / 목적지까지 {ship.DistanceToDestination:F0})");
            }

            route.ClearWaypoints();
            route.ClearStartOverride();
            ship.ResetToStart();
            return sailed;
        }

        private static List<Escape> BuildEscapes(
            VoyageRoute route, DangerZone zone, StormZone stormZone, StormTrigger trigger,
            ContractLedger ledger, float contractKm)
        {
            var result = new List<Escape>();

            // 진입 지점은 <b>바닥 항로</b> 위에서 잡는다. 직선 위에서 잡으면 육지 안이 나온다.
            SailableRoute.ApplyFloor(route, baseline, "폭풍균형");

            Vector3 origin = route.StartPoint;
            bool entered = StormEntryPoint(route, stormZone, out Vector3 entry, out float prefixKm);

            if (!entered)
            {
                Verdict.Say(Tag, "폭풍 진입 지점 — 바닥 항로가 폭풍에 닿지 않는다", false,
                            "중도 탈출이라는 상황 자체가 없다");
                route.ClearWaypoints();
                route.ClearStartOverride();
                return result;
            }

            // 진입 지점이 바다인지 본다.
            //
            // 이 판정이 없던 동안 표 2는 "탈출 후보 0개"로 실패했고, 그 실패가
            // <b>탈출이 쓸모없다는 뜻으로 읽혔다.</b> 실제로는 진입 지점이 수마트라 안이라
            // 어떤 항로도 못 나가는 것이었다 — 세계에 대한 사실이 아니라 자에 대한 사실이다.
            // 자가 고장 났을 때 그 사실이 결과와 구별되게 여기서 먼저 말한다.
            float depth = land != null ? land.DepthAt(entry) : -1f;
            Verdict.Say(Tag,
                $"폭풍 진입 지점이 바다다 — ({entry.x:F0}, {entry.z:F0}) / " +
                (depth >= 0f ? $"육지 안 {depth:F0} km 지점" : $"가장 가까운 해안까지 {-depth:F0} km"),
                depth < 0f,
                "육지 한복판에서 출발하는 탈출 항로는 없다. 그때 나오는 '탈출 후보 0개'는 탈출이 쓸모없다는 뜻이 아니다");
            if (depth >= 0f)
            {
                route.ClearWaypoints();
                route.ClearStartOverride();
                return result;
            }

            route.ClearWaypoints();
            route.SetStartOverride(entry);

            foreach (float limit in EscapeLimits)
            {
                List<Vector3> waypoints = RouteOptimizer.Minimise(
                    route, SailableRoute.Measure(land, () => stormZone.InsideDistance), limit,
                    maxWaypoints, restarts: RouteOptimizer.BalanceRestarts,
                    seeds: SailableRoute.Seeds(baseline, route));

                if (waypoints == null)
                {
                    continue;
                }

                route.SetWaypoints(waypoints);

                var polyline = new List<Vector3> { origin };
                polyline.AddRange(route.Points);

                var escape = new Escape
                {
                    Limit = limit,
                    Waypoints = new List<Vector3>(waypoints),
                    Entry = entry,
                    PlannedKm = prefixKm + route.Distance,
                    SailedKm = prefixKm + route.Distance,
                    StormKm = stormZone.MeasureInside(polyline),
                    Events = zone.EventsFor(zone.MeasureInside(polyline)),
                    StormShare = StormShareOfDanger(polyline, zone, stormZone),
                };

                result.Add(escape);

                Debug.Log($"[폭풍균형] 중도 탈출 후보 — 구역 한계 {limit:F0} km / " +
                          $"경유점 {waypoints.Count}개 / 항행 {escape.SailedKm:F0} km " +
                          $"(+{escape.SailedKm - contractKm:F0}) / " +
                          $"구역 {escape.StormKm:F0} km / 조우 {escape.Events}회 / " +
                          $"폭풍 몫 {escape.StormShare * 100f:F0}%");

                route.ClearWaypoints();
            }

            route.ClearStartOverride();

            Debug.Log($"[폭풍균형] 폭풍 진입 지점 — ({entry.x:F0}, {entry.z:F0}) / " +
                      $"출발에서 항로 따라 {prefixKm:F0} km / 탈출 후보 {result.Count}개");

            return result;
        }

        /// <summary>직진 항로가 처음으로 폭풍 구역에 드는 지점.</summary>
        /// <summary>
        /// 폭풍에 처음 닿는 자리와, 출발에서 거기까지 <b>항로를 따라</b> 잰 거리.
        ///
        /// route에 무엇이 세워져 있느냐가 답을 정한다. 두 항구를 잇는 직선을 세워 두면
        /// 이 축의 진입 지점은 (725, -168) — <b>수마트라 한가운데</b>다. 육지 한복판에서
        /// 출발하는 항로는 없으니 탈출 후보가 0개로 나왔고, 그건 "탈출이 쓸모없다"가 아니라
        /// "못 쟀다"였다. 그래서 부르는 쪽이 바닥 항로를 세워 두고 부른다.
        ///
        /// 거리도 직선이 아니라 항로를 따라 잰다. 경유점이 있으면 두 값이 다르고,
        /// 앞부분 거리는 탈출 항로의 총 항행 거리에 그대로 더해지는 값이다.
        /// </summary>
        /// <returns>폭풍에 닿는 자리가 있으면 true.</returns>
        private static bool StormEntryPoint(
            VoyageRoute route, StormZone stormZone, out Vector3 entry, out float alongKm)
        {
            const int steps = 2000;
            float total = route.Distance;

            for (int i = 0; i <= steps; i++)
            {
                float along = total * i / steps;
                Vector3 point = route.PointAtDistance(along);
                if (stormZone.Contains(point))
                {
                    entry = point;
                    alongKm = along;
                    return true;
                }
            }

            entry = route.StartPoint;
            alongKm = 0f;
            return false;
        }

        /// <summary>
        /// 위험 구역 안을 지나는 길 중 폭풍 구역과 겹치는 몫.
        ///
        /// 조우는 위험 구역 노출에 비례해 생기므로, 이 비율이 곧 "몇 판이 폭풍 중인가"다.
        /// 겹침이 있어 길이 합산으로는 이중으로 세어진다 — 그래서 균등 표본으로 센다.
        /// </summary>
        private static float StormShareOfDanger(
            IReadOnlyList<Vector3> points, DangerZone zone, StormZone stormZone)
        {
            const int samples = 4000;

            float total = 0f;
            for (int i = 0; i < points.Count - 1; i++)
            {
                total += Vector3.Distance(points[i], points[i + 1]);
            }

            if (total <= 0f)
            {
                return 0f;
            }

            int inDanger = 0;
            int inBoth = 0;

            for (int i = 0; i < samples; i++)
            {
                Vector3 point = PointOn(points, total * (i + 0.5f) / samples);
                if (!InDanger(zone, point))
                {
                    continue;
                }

                inDanger++;
                if (stormZone.Contains(point))
                {
                    inBoth++;
                }
            }

            return inDanger == 0 ? 0f : inBoth / (float)inDanger;
        }

        private static bool InDanger(DangerZone zone, Vector3 point)
        {
            foreach (DangerZone.Circle circle in zone.circles)
            {
                float dx = point.x - circle.center.x;
                float dz = point.z - circle.center.z;
                if (dx * dx + dz * dz <= circle.radius * circle.radius)
                {
                    return true;
                }
            }

            return false;
        }

        private static Vector3 PointOn(IReadOnlyList<Vector3> points, float distance)
        {
            float walked = 0f;

            for (int i = 0; i < points.Count - 1; i++)
            {
                float length = Vector3.Distance(points[i], points[i + 1]);
                if (walked + length >= distance)
                {
                    float t = length <= 1e-6f ? 0f : (distance - walked) / length;
                    return Vector3.Lerp(points[i], points[i + 1], t);
                }

                walked += length;
            }

            return points[points.Count - 1];
        }
    }
}
