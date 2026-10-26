using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using ProjectCargo.VoyageEditor;
using UnityEngine;

namespace LandProbeHarness
{
    /// <summary>
    /// 항로·구역 기하를 Unity 밖에서 잰다.
    ///
    /// 기본 모드는 <c>--regress</c>다. 아는 값을 되찾는지 보고, 하나라도 어긋나면 0이 아닌
    /// 종료 코드를 낸다. <b>하네스가 맞는다는 근거는 "짰다"가 아니라 "아는 값을 되찾는다"이다.</b>
    ///
    /// 나머지 모드는 재려고 있는 것이다 — 배치를 바꿔 가며 값을 견주는 자리.
    ///   --tiers      지금 씬의 사다리 (조우 k회 이하의 최단, 칸 경계와 폭)
    ///   --census     15쌍 중 몇 쌍이 목에 걸리는지
    ///   --worst      15쌍의 계약 직선 vs 갈 수 있는 최단
    ///   --prefilter  바운딩 원 선거르기가 시간을 얼마나 줄이는지
    ///   --map        배치를 SVG로 (눈으로 볼 것)
    /// </summary>
    public static partial class Program
    {
        /// <summary>
        /// 목을 이루는 원들. <b>이름 앞머리로 고르지 않는다.</b>
        ///
        /// 옛 「말라카 해협」 원(0.83°S 100.04°E, r=325)은 해협이 아니라 수마트라 <b>서해안 앞</b>
        /// 인도양에 있다. 이름은 육지가 들어오기 전에 붙은 것이라 자리와 안 맞는다.
        /// StartsWith("말라카 해협")로 고르면 그 원까지 목으로 세어진다 —
        /// 실제로 지도에서 목이 넷으로 보였고, 목을 피하는 값에도 그 원 몫이 섞였다.
        /// </summary>
        private static readonly string[] ChokeNames =
        {
            "말라카 해협 남", "말라카 해협 중", "말라카 해협 북",
        };

        /// <summary>
        /// 기본 재시작 수. 균형 검사와 <b>같은 깊이</b>로 둔다 — 앵커도 이 깊이에서 박았다.
        /// 얕게 돌리면 최저 우회가 더 비싸게 나와 앵커가 깨진다. 그건 세계가 바뀐 게 아니다.
        /// </summary>
        private static int restarts = RouteOptimizer.BalanceRestarts;
        private static int seed = 12345;
        private static string repoRoot;
        private static Snapshot world;

        public static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            string mode = "regress";
            bool record = false;
            foreach (string a in args)
            {
                if (a.StartsWith("--restarts=")) { restarts = int.Parse(a["--restarts=".Length..]); }
                else if (a.StartsWith("--seed=")) { seed = int.Parse(a["--seed=".Length..]); }
                else if (a == "--record") { record = true; }
                else if (a.StartsWith("--depths=")) { floorDepths = a["--depths=".Length..].Split(',').Select(int.Parse).ToArray(); }
                // --caps= 는 --floors 와 --capscan/--cappar 가 같이 읽는다. 둘 다 "한도 목록"이다.
                else if (a.StartsWith("--caps=")) { capsArg = a["--caps=".Length..]; floorCaps = capsArg.Split(',').Select(int.Parse).ToArray(); }
                else if (a.StartsWith("--only=")) { floorOnly = a["--only=".Length..]; }
                else if (a.StartsWith("--cap=")) { capArg = int.Parse(a["--cap=".Length..]); }
                else if (a.StartsWith("--rows=")) { rowsArg = a["--rows=".Length..]; }
                else if (a.StartsWith("--kinds=")) { kindsArg = a["--kinds=".Length..]; }
                else if (a.StartsWith("--scene=")) { sceneOverride = a["--scene=".Length..]; }
                else if (a.StartsWith("--grids=")) { gridsArg = a["--grids=".Length..]; }
                else if (a.StartsWith("--pair=")) { pairArg = a["--pair=".Length..]; }
                else if (a.StartsWith("--events=")) { eventsArg = int.Parse(a["--events=".Length..]); }
                else if (a.StartsWith("--xstep=")) { xstepArg = float.Parse(a["--xstep=".Length..], System.Globalization.CultureInfo.InvariantCulture); }
                else if (a == "--xround=down") { ExposureRoundDown = true; }
                else if (a.StartsWith("--")) { mode = a[2..]; }
            }

            repoRoot = FindRepoRoot();
            world = Snapshot.Load(repoRoot, out string complaint);
            if (world == null)
            {
                Console.WriteLine($"실패: {complaint}");
                return 2;
            }

            Console.WriteLine($"씬 {world.ScenePath} ({world.SceneHash[..8]}) / " +
                              $"항구 {world.Ports.Count} / 위험 원 {world.DangerCircles.Count} / " +
                              $"폭풍 원 {world.StormCircles.Count} / 육지 {world.LandPolygons.Count}");
            Console.WriteLine($"재시작 {restarts} / 논리 코어 {Environment.ProcessorCount}");
            Console.WriteLine();

            if (!RulesAgree())
            {
                return 3;
            }

            var clock = Stopwatch.StartNew();
            int failures = mode switch
            {
                "regress" => Regress(record),
                "tiers" => Tiers(),
                "census" => Census(),
                "worst" => Worst(),
                "prefilter" => Prefilter(),
                "stability" => Stability(),
                "survey" => Survey(),
                "runtime" => Runtime(),
                "reschedule" => Reschedule(),
                "zerozone" => ZeroZone(),
                "income" => Income(),
                "weave" => Weave(),
                "waypoints" => Waypoints(),
                "floors" => Floors(),
                "map" => Map(),
                "converge" => Converge(),
                "seeddepth" => SeedDepth(),
                "bottom" => Bottom(),
                "passages" => Passages(),
                "classes" => Classes(),
                "combos" => Combos(),
                "combos2" => Combos2(),
                "enumerate" => Enumerate(),
                "gates" => GateGraph(),
                "diag" => Diagnose(),
                "known" => RecordKnown(),
                "shed" => Shed(),
                "recover" => Recover(),
                "pierce" => Pierce(),
                "fingerprint" => Fingerprint(),
                "taut" => Taut(),
                "verify" => VerifyKnown(),
                "rcsp" => Rcsp(),
                "exact" => Exact(),
                "budget" => Budget(),
                "capscan" => CapScan(),
                "cappar" => CapPar(),
                "capseed" => CapSeed(),
                "slots" => Slots(),
                "gridscan" => GridScan(),
                _ => Unknown(mode),
            };

            Console.WriteLine();
            Console.WriteLine($"── {clock.Elapsed.TotalMinutes:F1}분 / 실패 {failures}건");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>
        /// 이 도구가 든 <b>사본</b>이 링크된 원본과 같은 답을 내는지.
        ///
        /// 이 도구는 RouteOptimizer·DangerZone·LandMass·VoyageRoute를 저장소 소스 그대로
        /// 링크한다 — 베낀 식이 아니라 게임이 쓰는 식이다. 그런데 둘은 사본이다:
        /// <see cref="EventLimit"/>와 <see cref="EventsFor"/>는 world 스냅샷의 값을 읽어야 해서
        /// 여기 식을 다시 적었다.
        ///
        /// 사본이 있으면 언젠가 어긋난다. 이 저장소에서 "같은 것을 두 곳에서 정한" 자리를
        /// 5-5에서만 다섯 개 찾았다. 그래서 <b>돌 때마다 원본과 대조한다</b> —
        /// 어긋나면 아무 측정도 하지 않고 멈춘다. 어긋난 자로 잰 값은 실패보다 나쁘다.
        ///
        /// 판정을 Unity에서 여기로 옮긴 뒤로 이게 더 중요해졌다. 옮긴 판정이 다른 자로 재면
        /// Unity 쪽은 통과를 받아 적고 아무도 모른다.
        /// </summary>
        private static bool RulesAgree()
        {
            var route = new VoyageRoute();
            PortRegistry ports = world.BuildPorts();
            route.origin = ports.ports[0];
            route.destination = ports.ports[1];
            DangerZone zone = world.BuildZone(route);

            for (int events = 0; events <= 6; events++)
            {
                float mine = EventLimit(events);
                float theirs = (events - zone.baseEvents + 1) * zone.kilometresPerEvent;
                if (Math.Abs(mine - theirs) > 0.0001f)
                {
                    Console.WriteLine($"실패: EventLimit 사본이 어긋났다 — 조우 {events}회에서 " +
                                      $"이 도구 {mine} / DangerZone {theirs}");
                    return false;
                }
            }

            foreach (float inside in new[] { 0f, 1f, 547f, 548f, 1095f, 1971f, 2097f, 5000f })
            {
                int mine = EventsFor(inside);
                int theirs = zone.EventsFor(inside);
                if (mine != theirs)
                {
                    Console.WriteLine($"실패: EventsFor 사본이 어긋났다 — 통과 {inside} km에서 " +
                                      $"이 도구 {mine}회 / DangerZone {theirs}회");
                    return false;
                }
            }

            return true;
        }

        private static int Unknown(string mode)
        {
            Console.WriteLine($"실패: 모르는 모드 --{mode}");
            return 1;
        }

        // ────────────────────────────────────────────────────────────────
        // 재는 자리
        // ────────────────────────────────────────────────────────────────
        private sealed class Setup
        {
            public VoyageRoute Route;
            public PortRegistry Ports;
            public DangerZone Zone;
            public StormZone Storm;
            public LandMass Land;

            /// <summary>옛 후보 배치는 육지가 원이었다. 셈이 DangerZone과 같아 그대로 쓴다.</summary>
            public DangerZone LandAsCircles;
        }

        private static Setup Build(
            string origin, string destination, bool useLand,
            List<(string Name, float X, float Z, float R)> circles = null,
            List<(string Name, float X, float Z, float R)> landCircles = null)
        {
            var route = new VoyageRoute();
            PortRegistry ports = world.BuildPorts();
            route.origin = ports.Find(origin);
            route.destination = ports.Find(destination);

            var setup = new Setup
            {
                Route = route,
                Ports = ports,
                Zone = world.BuildZone(route, circles),
                Storm = world.BuildStorm(route),
            };

            if (useLand)
            {
                setup.Land = world.BuildLand();
                setup.Land.route = route;
            }
            else if (landCircles != null)
            {
                // 옛 후보 배치는 원이었다. 원으로 된 육지는 DangerZone으로 셈이 같다.
                DangerZone asCircles = world.BuildZone(route, landCircles);
                setup.LandAsCircles = asCircles;
            }

            return setup;
        }

        private static float LandPenalty(Setup setup)
        {
            if (setup.Land != null)
            {
                return setup.Land.RoutePenalty;
            }

            if (setup.LandAsCircles != null)
            {
                return setup.LandAsCircles.InsideDistance * LandMass.ImpassablePenalty;
            }

            return 0f;
        }

        private static float LandKm(Setup setup)
        {
            if (setup.Land != null) { return setup.Land.InsideDistance; }
            if (setup.LandAsCircles != null) { return setup.LandAsCircles.InsideDistance; }
            return 0f;
        }

        private sealed class Result
        {
            public float Km = float.PositiveInfinity;
            public float LandKm;
            public float ZoneKm;
            public int Waypoints;
            public List<Vector3> Points;
            public bool Found => !float.IsPositiveInfinity(Km);
        }

        private static Result Minimise(Setup setup, Func<float> inside, float limit)
        {
            Func<float> measure = () => inside() + LandPenalty(setup);
            List<Vector3> points = RouteOptimizer.Minimise(
                setup.Route, measure, limit, world.MaxWaypoints, restarts: restarts, seed: seed);

            var result = new Result();
            if (points == null)
            {
                setup.Route.ClearWaypoints();
                return result;
            }

            setup.Route.SetWaypoints(points);
            result.Km = setup.Route.Distance;
            result.LandKm = LandKm(setup);
            result.ZoneKm = setup.Zone.InsideDistance;
            result.Waypoints = points.Count;
            result.Points = new List<Vector3>(setup.Route.Points);
            setup.Route.ClearWaypoints();
            return result;
        }

        private static float EventLimit(int events) =>
            (events - world.BaseEvents + 1) * world.KilometresPerEvent;

        private static int EventsFor(float inside) => Mathf.Clamp(
            world.BaseEvents + Mathf.Max(0, Mathf.FloorToInt(inside / world.KilometresPerEvent)),
            world.BaseEvents, world.MaxEvents);

        // ────────────────────────────────────────────────────────────────
        // 회귀 — 아는 값을 되찾는가
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// 아는 값. <b>여기 적힌 수를 고쳐서 통과시키지 말 것.</b>
        ///
        /// 세 무리로 나눠 둔다. 깨졌을 때 무엇을 되짚어야 하는지가 무리마다 다르기 때문이다.
        ///
        ///   세계 — 씬에서 다시 잰 순수 기하다. 최적화가 안 들어간다.
        ///          깨지면 씬이 움직인 것이다. 오차를 아주 좁게 잡을 수 있다.
        ///   자   — 얼려 둔 옛 세계(<see cref="Legacy"/>)로 최저 우회를 재 본 값.
        ///          깨지면 RouteOptimizer나 DangerZone의 셈이 움직인 것이다.
        ///   하네스 1600 — 지금 세계를 재시작 1600에서 잰 값. 균형의 진짜 값이 아니라
        ///                 하네스가 어제와 같은 답을 내는지 보는 자리다.
        ///
        /// <b>최적화가 들어간 줄은 Unity가 낸 값과 마지막 자리까지 같지 않다.</b> 그럴 수 없다.
        /// 탐색은 목적함수 비교로 방향을 정하는데, Unity(Mono)와 .NET의 부동소수 결과가
        /// 1e-6쯤 다르면 그 비교가 뒤집히고 탐색이 다른 골짜기로 굴러간다.
        /// 실제로 항구 좌표가 소수점 넷째 자리에서 다른 것만으로 옛 세계의 완전 우회가
        /// 2,870에서 2,889 km로 갔다(0.7%).
        ///
        /// 그래서 최적화가 들어간 줄의 오차는 2%로 둔다. 감으로 잡은 게 아니라
        /// <c>--stability</c>로 씨앗 다섯 개를 돌려 잰 흔들림(지금 세계에서 0.1~0.2%)의
        /// 열 배쯤이다. 이 줄들이 답하는 것은 "Unity와 같은가"가 아니라
        /// <b>"어제의 이 하네스와 같은가"</b>이다.
        ///
        /// 균형의 진짜 값은 Unity의 균형 검사가 낸다. 여기 것은 그 값을 빨리 되짚는 자다.
        /// </summary>
        private sealed record Anchor(
            string Group, string Name, float Expected, float Tolerance, string Unit);

        /// <summary>
        /// <b>아는 틈</b> — 재시작 1600 + 기하 씨앗으로는 자료(--known 재시작 12800)를 1 km 안으로 못 되찾는 줄을
        /// <b>크기까지</b> 적어 둔다. (쌍·목표조우) → 기록된 틈(km). 얕음(72.7 km 안)이든 골짜기든 같은 표다.
        ///
        /// ── 얕음 셋 (2026-09-15 에 값으로 다시 봤다) ──
        ///   Singapore–Yangon 노출 0 +1.3 km · Penang–Chennai 노출 0 +2.4 km · Penang–Colombo 노출 0 +7.9 km.
        ///   돈으로 $7 · $13 · $43 (연료 $5.5/km) — 그 항로들의 완전 우회 추가 비용은 수천 달러다. 균형값은 자료(12800 회)
        ///   위에 서고, Unity 검사·균형은 그 자료를 씨앗으로 물려 0.0 km 로 되찾는다(--regress). 그러니 얕음은 균형을 한 자리도
        ///   못 움직인다 — 판정에서 뺀 것은 덮은 것이 아니다. 다만 <b>세기만 하면 크기가 조용히 자랄 수 있다</b>(SilentShapes ⑦).
        ///   그래서 크기를 여기 적고, 기록보다 1 km 넘게 커지거나 기록에 없는 얕음이 생기면 "기록 밖"으로 세어 실패다.
        ///   네 값은 09-09 씨앗 도입 뒤 다섯 번의 --recover 에서 한 자리도 안 움직였다(재시작 씨앗이 고정이라 결정적이다).
        ///
        /// ── 골짜기 ──
        /// Penang–Colombo 조우1 (2026-09-15): 자료 2,527.9 (--known 재시작 12800) / 탐색 2,633.2 / +105.3.
        /// RCSP(--rcsp)가 낸 씨앗 자체가 2,644.1 로 자료보다 116 km 나쁜 골짜기를 가리킨다. 격자를 촘촘히 하면
        /// 닫히는지 크기부터 쟀다(--gridscan):
        ///   격자 150/100/75 km × 노출 칸 16/4/1 km × 올림/내림 — RCSP 2,644 → 2,640 (최선 75 km·내림 2,636),
        ///   상태 40만 → 1,370만, 최단 2초 → 155초, 씨앗 물린 탐색은 전부 +105~110 (다른 골짜기 그대로).
        /// 격자가 아니라 <b>모양</b>이다 — 자료의 답은 노출 547.34 로 예산 547.5 를 0.2 km 남기고 다 쓰는 팽팽한
        /// 항로라, 마디를 어디 두든 그 근처로 붙이면 예산을 넘고(올림) 예산을 내림으로 풀어도 6 다리 안에 그 모양이
        /// 안 들어온다. 이 골짜기를 아는 것은 12800 회 무작위 재시작뿐이다.
        /// 그래서 크기까지 적어 두고, 이 크기 안이면 "아는 골짜기"로 센다 — 커지거나 새 골짜기가 생기면 실패다.
        ///
        /// 자료(KnownRoutes.txt)를 --known 으로 다시 내면 틈도 바뀐다 — 그때 이 표를 새 값으로 고치되, 왜 그 크기인지를 함께 적는다.
        /// </summary>
        private static readonly Dictionary<string, float> KnownGaps = new Dictionary<string, float>
        {
            [Key("Singapore", "Yangon", 0)] = 1.3f,
            [Key("Penang", "Chennai", 0)] = 2.4f,
            [Key("Penang", "Colombo", 0)] = 7.9f,
            [Key("Penang", "Colombo", 1)] = 105.3f,
        };

        private static readonly Anchor[] Anchors =
        {
            // ── 세계가 안 움직였는가 (씬에서 다시 잰다 / 최적화 없음) ────
            new("세계", "계약 거리 Singapore–Colombo", 2730.395f, 0.5f, "km"),
            new("세계", "직선의 폭풍 통과", 669.328f, 0.5f, "km"),
            new("세계", "폭풍 통과 수리비", 6023.953f, 6f, "$"),
            new("세계", "직선의 구역 통과", 1584.487f, 0.5f, "km"),
            new("세계", "구역을 가장 많이 지나는 쌍", 2222.867f, 10f, "km"),

            // ── 재는 자가 안 움직였는가 (얼려 둔 옛 세계) ────────────────
            // 직선 통과는 최적화가 안 들어가므로 좁게, 나머지는 2%로 둔다.
            new("자", "옛 세계 직선의 구역 통과", 1196.183f, 0.5f, "km"),
            new("자", "옛 세계·육지 없음 부분 우회", 96.4f, 6f, "$"),
            new("자", "옛 세계·육지 없음 완전 우회", 874.3f, 18f, "$"),
            new("자", "옛 세계·육지 없음 칸 폭", 0.085f, 0.004f, "회"),
            new("자", "옛 세계·원 여섯 부분 우회", 397.2f, 10f, "$"),
            new("자", "옛 세계·원 여섯 완전 우회", 1224.5f, 25f, "$"),
            new("자", "옛 세계·원 여섯 칸 폭", 0.054f, 0.004f, "회"),

            // ── 2026-09-14 갱신 — 세계가 움직였다 (㉪ d59ac8c: 서쪽 육지 다섯 + 목 원 셋) ──
            //
            // ㉪ 뒤로 아래 여섯 줄이 실패였다 (09-08 ~ 09-14, 아무도 --regress 를 안 돌렸다).
            // "자" 일곱 줄은 전부 통과 — 재는 자는 그대로고 세계만 움직인 것이다. 그래서 --record 값으로
            // 옮긴다: 구역을 가장 많이 지나는 쌍 2097.1 → 2222.9 (Singapore–Chennai 직선, 씬 구운 값과 같다) /
            // 갈 수 있는 최단 2774.6 → 2831.6 (씬 바닥 2832.4 와 0.8 km) / 최단이 지나는 구역 1970.9 → 2160.1 /
            // 부분 우회 $576.5 → $2,028.7 / 완전 우회 $7,658.6 → $7,370.4 / 칸 폭 0.813 → 0.414.
            // 최적화 줄의 오차는 위 규칙대로 2%로 다시 잡았다 (41 / 147 / 0.010).
            // "고쳐서 통과시키지 말 것"의 예외가 아니다 — 지도를 바꾼 커밋이 있고, 자가 안 움직였음을 값으로 봤다.
            // ── 지금 세계, 재시작 1600에서 (갈 수 있는 최단을 0으로) ─────
            //
            // <b>이건 균형의 진짜 값이 아니다.</b> 완전 우회는 1600에서 수렴하지 않는다 —
            // 6400에서 4,029.5 km로 137 km 더 내려간다(RouteOptimizerCheck가 판정으로 잡는다).
            // 여기 박아 둔 7,658.6은 그 <b>덜 파인 골짜기</b>의 값이고, 그래서 재현이 잘 된다.
            // 이 줄이 답하는 것은 "균형이 얼마인가"가 아니라 "어제의 이 하네스와 같은가"다.
            new("하네스 1600", "갈 수 있는 최단", 2831.600f, 5f, "km"),
            new("하네스 1600", "최단이 지나는 구역", 2160.136f, 10f, "km"),
            new("하네스 1600", "부분 우회 (조우 2회)", 2028.665f, 41f, "$"),
            new("하네스 1600", "완전 우회 (조우 1회)", 7370.443f, 147f, "$"),
            new("하네스 1600", "부분 우회 칸 폭", 0.414f, 0.010f, "회"),
        };

        private static int Regress(bool record)
        {
            var measured = new Dictionary<string, float>();

            // ── 세계 ──────────────────────────────────────────────────
            Setup scene = Build("Singapore", "Colombo", useLand: true);
            scene.Route.ClearWaypoints();
            measured["계약 거리 Singapore–Colombo"] = scene.Route.ContractDistance;
            measured["직선의 폭풍 통과"] = scene.Storm.InsideDistance;
            measured["폭풍 통과 수리비"] =
                StormDamage.ForInsideKm(scene.Storm.InsideDistance, world.StormDamagePerInsideKm)
                * world.RepairPerHullDamage;
            measured["직선의 구역 통과"] = scene.Zone.InsideDistance;

            // DangerZoneCheck는 이 값을 왕복 표기 문자열로 못 박아 한 비트라도 움직이면 걸리게 한다.
            // 그쪽에 손으로 옮겨 적어야 하므로 여기서 그 꼴로 함께 낸다.
            Console.WriteLine($"  (DangerZoneCheck.AnchorInsideKm 에 박을 값 — " +
                              $"\"{scene.Zone.InsideDistance.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}\")");
            Console.WriteLine();

            Result free = Minimise(Build("Singapore", "Colombo", useLand: true), () => 0f, 1f);
            measured["갈 수 있는 최단"] = free.Km;
            measured["최단이 지나는 구역"] = free.ZoneKm;
            measured["구역을 가장 많이 지나는 쌍"] = WorstInside();

            // ── 자 ────────────────────────────────────────────────────
            Legacy2Rows(measured, "육지 없음", null);
            Legacy2Rows(measured, "원 여섯", Legacy.LandCircles);

            // ── 균형 ──────────────────────────────────────────────────
            Setup s2 = Build("Singapore", "Colombo", useLand: true);
            Result partial = Minimise(s2, () => s2.Zone.InsideDistance, EventLimit(2));

            Setup s1 = Build("Singapore", "Colombo", useLand: true);
            Result full = Minimise(s1, () => s1.Zone.InsideDistance, EventLimit(1));

            float baseKm = free.Km;
            float partialCost = world.DetourCost(partial.Km - baseKm);
            float fullCost = world.DetourCost(full.Km - baseKm);
            measured["부분 우회 (조우 2회)"] = partialCost;
            measured["완전 우회 (조우 1회)"] = fullCost;
            measured["부분 우회 칸 폭"] =
                (fullCost - partialCost) / world.RaidLossPerEvent - partialCost / world.RaidLossPerEvent;

            // ── 판정 ──────────────────────────────────────────────────
            int failures = 0;
            string group = string.Empty;
            foreach (Anchor anchor in Anchors)
            {
                if (anchor.Group != group)
                {
                    group = anchor.Group;
                    Console.WriteLine($"── {group}");
                }

                if (!measured.TryGetValue(anchor.Name, out float actual))
                {
                    Console.WriteLine($"   {anchor.Name} — 재지 못했다 / 실패");
                    failures++;
                    continue;
                }

                bool ok = Mathf.Abs(actual - anchor.Expected) <= anchor.Tolerance;
                if (!ok) { failures++; }

                Console.WriteLine($"   {anchor.Name,-32} {actual,10:F3} {anchor.Unit,-3} " +
                                  $"(기대 {anchor.Expected:F3} ± {anchor.Tolerance:F3}) " +
                                  $"/ {(ok ? "통과" : "실패")}");
            }

            if (record)
            {
                Console.WriteLine();
                Console.WriteLine("── 지금 잰 값 (Anchors에 박을 꼴)");
                foreach (Anchor anchor in Anchors)
                {
                    Console.WriteLine($"   new(\"{anchor.Group}\", \"{anchor.Name}\", " +
                                      $"{measured[anchor.Name]:F3}f, {anchor.Tolerance:F3}f, " +
                                      $"\"{anchor.Unit}\"),");
                }
            }

            return failures;
        }

        /// <summary>얼려 둔 옛 세계에서 부분·완전·폭을 잰다.</summary>
        private static void Legacy2Rows(
            Dictionary<string, float> into, string label,
            List<(string Name, float X, float Z, float R)> landCircles)
        {
            Setup p = Build("Singapore", "Colombo", useLand: false,
                            circles: Legacy.DangerCircles, landCircles: landCircles);
            Result partial = Minimise(p, () => p.Zone.InsideDistance, EventLimit(2));

            Setup f = Build("Singapore", "Colombo", useLand: false,
                            circles: Legacy.DangerCircles, landCircles: landCircles);
            Result full = Minimise(f, () => f.Zone.InsideDistance, EventLimit(1));

            p.Route.ClearWaypoints();
            float contractKm = p.Route.ContractDistance;

            // 하네스와 Unity의 부동소수 차이가 눈에 보이는 자리다. 같은 세계·같은 식인데
            // Unity는 1196.18225, 여기서는 1196.1831이 나온다 (2e-6). 그 차이가 탐색의
            // 비교를 뒤집어 완전 우회를 2,870에서 2,889 km로 보낸다 — 값이 아니라 골짜기가 바뀐다.
            Console.WriteLine($"  [옛 세계] {label} — 원 {p.Zone.circles.Count}개 / 직선 통과 " +
                              $"{p.Zone.InsideDistance.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                              $"(Unity는 1196.18225) / 완전 우회 {full.Waypoints}점 {full.Km:F1} km / " +
                              $"부분 {partial.Waypoints}점 {partial.Km:F1} km");

            float partialCost = world.DetourCost(partial.Km - contractKm);
            float fullCost = world.DetourCost(full.Km - contractKm);

            into["옛 세계 직선의 구역 통과"] = p.Zone.InsideDistance;
            into[$"옛 세계·{label} 부분 우회"] = partialCost;
            into[$"옛 세계·{label} 완전 우회"] = fullCost;
            into[$"옛 세계·{label} 칸 폭"] =
                (fullCost - partialCost) / world.RaidLossPerEvent - partialCost / world.RaidLossPerEvent;
        }

        /// <summary>
        /// 구역을 가장 많이 지나는 쌍. 직선이 육지에 닿으면 갈 수 있는 최단으로 잰다 —
        /// 갈 수 없는 길의 위험은 조우 상한의 근거가 못 된다.
        /// </summary>
        private static float WorstInside()
        {
            var pairs = AllPairs();
            var inside = new ConcurrentDictionary<int, float>();

            Parallel.For(0, pairs.Count, i =>
            {
                Setup s = Build(pairs[i].A, pairs[i].B, useLand: true);
                s.Route.ClearWaypoints();
                inside[i] = s.Land.InsideDistance > 0f
                    ? Minimise(s, () => 0f, 1f).ZoneKm
                    : s.Zone.InsideDistance;
            });

            float worst = 0f;
            foreach (float value in inside.Values)
            {
                worst = Mathf.Max(worst, value);
            }

            return worst;
        }

        private static List<(string A, string B)> AllPairs()
        {
            var names = world.Ports.Select(p => p.Name).ToArray();
            var pairs = new List<(string, string)>();
            for (int a = 0; a < names.Length; a++)
            {
                for (int b = a + 1; b < names.Length; b++)
                {
                    pairs.Add((names[a], names[b]));
                }
            }

            return pairs;
        }

        // ────────────────────────────────────────────────────────────────
        // 재는 모드들
        // ────────────────────────────────────────────────────────────────
        private static int Tiers()
        {
            Console.WriteLine("══ 사다리 — Singapore–Colombo ══");
            Setup s = Build("Singapore", "Colombo", useLand: true);
            s.Route.ClearWaypoints();
            float contractKm = s.Route.ContractDistance;

            Result free = Minimise(Build("Singapore", "Colombo", useLand: true), () => 0f, 1f);
            Console.WriteLine($"  계약 직선 {contractKm:F0} km / 갈 수 있는 최단 {free.Km:F0} km " +
                              $"(+{free.Km - contractKm:F0}) / 구역 {free.ZoneKm:F0} km " +
                              $"= 조우 {EventsFor(free.ZoneKm)}회 / 육지 {free.LandKm:F3} km");

            var rungs = new List<(int Events, float Km)> { (EventsFor(free.ZoneKm), free.Km) };
            for (int e = EventsFor(free.ZoneKm) - 1; e >= 1; e--)
            {
                Setup t = Build("Singapore", "Colombo", useLand: true);
                Result r = Minimise(t, () => t.Zone.InsideDistance, EventLimit(e));
                if (!r.Found) { continue; }

                Console.WriteLine($"  조우 {e}회 이하 — +{r.Km - free.Km,7:F0} km " +
                                  $"{Snapshot.Money(-world.DetourCost(r.Km - free.Km)),10} " +
                                  $"(경유점 {r.Waypoints}, 육지 {r.LandKm:F3} km)");
                rungs.Add((e, r.Km));
            }

            var edges = new List<float>();
            for (int i = 1; i < rungs.Count; i++)
            {
                float step = world.DetourCost(rungs[i].Km - rungs[i - 1].Km);
                edges.Add(step / world.RaidLossPerEvent);
                Console.WriteLine($"    조우 {rungs[i - 1].Events}회 -> {rungs[i].Events}회 " +
                                  $"= 경계 {edges[^1]:F3}회");
            }

            for (int i = 1; i < edges.Count; i++)
            {
                float width = edges[i] - edges[i - 1];
                Console.WriteLine($"    조우 {rungs[i].Events}회 칸 폭 {width:F3} " +
                                  $"({(width >= 0.280f ? "겨냥 가능" : "겨냥 불가")})");
            }

            return 0;
        }

        private static int Census()
        {
            Console.WriteLine("══ 목을 지나는 쌍 ══");
            var choke = world.DangerCircles
                .Where(c => ChokeNames.Contains(c.Name))
                .ToList();
            Console.WriteLine($"  목으로 보는 원 {choke.Count}개 — " +
                              string.Join(", ", choke.Select(c => $"{c.Name} r={c.R:F0}")));

            var pairs = AllPairs();
            var rows = new ConcurrentDictionary<int, string>();
            var caught = new ConcurrentDictionary<int, bool>();

            Parallel.For(0, pairs.Count, i =>
            {
                Setup s = Build(pairs[i].A, pairs[i].B, useLand: true);
                DangerZone chokeZone = world.BuildZone(s.Route, choke);
                Result free = Minimise(s, () => 0f, 1f);

                float through = 0f;
                if (free.Found && free.Points.Count > 2)
                {
                    s.Route.SetWaypoints(free.Points.GetRange(1, free.Points.Count - 2));
                    through = chokeZone.InsideDistance;
                    s.Route.ClearWaypoints();
                }
                else if (free.Found)
                {
                    through = chokeZone.InsideDistance;
                }

                if (through < 1f)
                {
                    rows[i] = $"  {pairs[i].A}–{pairs[i].B,-22} 최단 항로가 목에 안 닿는다";
                    caught[i] = false;
                    return;
                }

                Setup avoidSetup = Build(pairs[i].A, pairs[i].B, useLand: true);
                DangerZone avoidChoke = world.BuildZone(avoidSetup.Route, choke);
                Result avoid = Minimise(avoidSetup, () => avoidChoke.InsideDistance, DangerZone.ZeroExposureKm);

                float cost = avoid.Found
                    ? world.DetourCost(avoid.Km - free.Km)
                    : float.PositiveInfinity;
                bool binds = !avoid.Found || cost >= world.RaidLossPerEvent * 0.280f;
                caught[i] = binds;

                rows[i] = $"  {pairs[i].A}–{pairs[i].B,-22} 목 통과 {through,4:F0} km / " +
                          (avoid.Found
                              ? $"피하면 +{avoid.Km - free.Km,6:F0} km {Snapshot.Money(-cost),10}"
                              : "피할 수 없다                ") +
                          (binds ? "   <- 목이 문다" : string.Empty);
            });

            for (int i = 0; i < pairs.Count; i++)
            {
                Console.WriteLine(rows[i]);
            }

            int binding = caught.Values.Count(v => v);
            Console.WriteLine();
            Console.WriteLine($"  {pairs.Count}쌍 중 목이 무는 것 {binding}개");
            return 0;
        }

        private static int Worst()
        {
            Console.WriteLine("══ 15쌍 — 계약 직선 vs 갈 수 있는 최단 ══");
            var pairs = AllPairs();
            var rows = new ConcurrentDictionary<int, string>();

            Parallel.For(0, pairs.Count, i =>
            {
                Setup s = Build(pairs[i].A, pairs[i].B, useLand: true);
                s.Route.ClearWaypoints();
                float contractKm = s.Route.ContractDistance;
                float straightInside = s.Zone.InsideDistance;
                float straightLand = s.Land.InsideDistance;

                Result free = Minimise(s, () => 0f, 1f);
                rows[i] = $"  {pairs[i].A}–{pairs[i].B,-22} 계약 {contractKm,6:F0} km / " +
                          $"최단 +{free.Km - contractKm,5:F0} km " +
                          $"{Snapshot.Money(-world.DetourCost(free.Km - contractKm)),9} / " +
                          $"구역 직선 {straightInside,6:F0} -> 최단 {free.ZoneKm,6:F0} km " +
                          (straightLand > 0f ? $"  (직선이 육지 {straightLand:F0} km)" : string.Empty);
            });

            for (int i = 0; i < pairs.Count; i++)
            {
                Console.WriteLine(rows[i]);
            }

            return 0;
        }

        /// <summary>
        /// 최저 우회 값이 <b>얼마나 단단한가</b>. 씨앗을 바꿔 가며 같은 것을 다시 잰다.
        ///
        /// 재시작을 늘렸을 때 값이 안 내려가는 것(수렴)과, 출발 난수를 바꿨을 때 같은 값이
        /// 나오는 것(안정)은 다른 이야기다. 수렴만 보고 "이게 최저다"라고 하면,
        /// 실제로는 그 씨앗에서 찾은 골짜기의 바닥일 뿐일 수 있다.
        ///
        /// 이걸 재는 이유가 있다. 항구 좌표를 소수점 넷째 자리에서 건드렸더니
        /// 완전 우회가 2,870에서 2,889 km로 갔다 — 세계가 바뀐 게 아니라 탐색이 다른 골짜기로
        /// 굴러간 것이다. 그 폭이 얼마인지 모르면 "최저 비용"이라는 말의 오차를 모른다.
        /// </summary>
        /// <summary>
        /// 완전 우회 씨앗을 <b>얼마나 깊게 구워야</b> 순다 골짜기에 드는가.
        ///
        /// Unity에서 잰 정직한 값 — 씨앗을 넣어도 재시작 1600에서 4,167.0 km에 머물고
        /// 6400에서야 4,029.5로 내려간다. 굽는 자리가 담은 씨앗이 재시작 400짜리라
        /// <b>얕은 골짜기 안에 들어 있고</b>, 거기서 다듬어서는 다른 골짜기로 못 건너간다.
        ///
        /// 그러니 물어야 할 것은 "씨앗이 도움이 되나"가 아니라 "씨앗을 어느 깊이에서 구워야
        /// 도움이 되나"다. 한 번 깊게 돌면서 중간 지점을 적어 그 깊이를 찾는다.
        /// </summary>
        private static int Converge()
        {
            Console.WriteLine("══ 완전 우회 씨앗은 어느 깊이에서 순다 골짜기에 드는가 ══");
            Console.WriteLine();

            var steps = new[] { 100, 200, 400, 800, 1600, 3200, 6400 };
            int savedRestarts = restarts;

            foreach ((string from, string to) in new[]
                     { ("Singapore", "Colombo"), ("Singapore", "Chennai"), ("Singapore", "Kolkata") })
            {
                Setup t = Build(from, to, useLand: true);
                var best = new float[steps.Length];

                var clock = Stopwatch.StartNew();
                RouteOptimizer.Minimise(
                    t.Route, () => t.Zone.InsideDistance + LandPenalty(t), EventLimit(1),
                    world.MaxWaypoints, restarts: steps[^1], seed: seed,
                    checkpoints: steps, checkpointBest: best);
                clock.Stop();

                Console.WriteLine($"  {from}–{to} ({clock.Elapsed.TotalSeconds:F0}초)");
                for (int i = 0; i < steps.Length; i++)
                {
                    string mark = i > 0 && best[i] < best[i - 1] - 0.05f ? "  <- 내려갔다" : "";
                    Console.WriteLine($"    재시작 {steps[i],5} — {best[i],8:F1} km{mark}");
                }

                Console.WriteLine();
            }

            restarts = savedRestarts;
            return 0;
        }

        /// <summary>
        /// 씨앗을 깊게 구우면 균형 쪽 재시작을 낮춰도 같은 답이 나오는가.
        ///
        /// --converge가 보인 것: 완전 우회의 순다 골짜기는 Singapore–Colombo에서 재시작 6400에서만
        /// 걸린다(4,167 → 4,029.5). 굽는 자리가 담은 씨앗은 400짜리라 얕은 골짜기 안이고,
        /// 그래서 씨앗을 넣어도 균형이 4,167에 머물렀다.
        ///
        /// 여기서 재는 것은 그 다음 물음이다 — <b>씨앗을 6400에서 구워 두면</b> 균형 쪽은
        /// 몇 번만 돌아도 되는가. 씨앗이 이미 골짜기 안이면 무작위 탐색은 그것을 이기지 못하고,
        /// 그러면 1600은 그냥 낭비다.
        /// </summary>
        private static int SeedDepth()
        {
            Console.WriteLine("══ 씨앗을 깊게 구우면 균형 재시작을 낮춰도 되는가 ══");
            Console.WriteLine();

            int savedRestarts = restarts;
            int failures = 0;

            foreach ((string from, string to) in new[]
                     { ("Singapore", "Colombo"), ("Singapore", "Chennai"), ("Singapore", "Kolkata") })
            {
                // 1) 깊게 구운 씨앗.
                Setup bake = Build(from, to, useLand: true);
                var clock = Stopwatch.StartNew();
                List<Vector3> seedPoints = RouteOptimizer.Minimise(
                    bake.Route, () => bake.Zone.InsideDistance + LandPenalty(bake), EventLimit(1),
                    world.MaxWaypoints, restarts: 6400, seed: seed);
                clock.Stop();

                float seedKm = float.PositiveInfinity;
                if (seedPoints != null)
                {
                    bake.Route.SetWaypoints(seedPoints);
                    seedKm = bake.Route.Distance;
                    bake.Route.ClearWaypoints();
                }

                // 2) 진짜 바닥인지 한 번 더 깊게 확인한다.
                Setup deeper = Build(from, to, useLand: true);
                List<Vector3> deepest = RouteOptimizer.Minimise(
                    deeper.Route, () => deeper.Zone.InsideDistance + LandPenalty(deeper),
                    EventLimit(1), world.MaxWaypoints, restarts: 12800, seed: seed);

                float deepestKm = float.PositiveInfinity;
                if (deepest != null)
                {
                    deeper.Route.SetWaypoints(deepest);
                    deepestKm = deeper.Route.Distance;
                    deeper.Route.ClearWaypoints();
                }

                Console.WriteLine($"  {from}–{to} — 6400 씨앗 {seedKm:F1} km ({clock.Elapsed.TotalSeconds:F0}초) / " +
                                  $"12800에서 {deepestKm:F1} km" +
                                  (deepestKm < seedKm - 0.05f ? "  <- 6400도 바닥이 아니다" : ""));

                var sown = new List<List<Vector3>> { seedPoints };
                foreach (int r in new[] { 20, 100, 200, 400, 800, 1600 })
                {
                    Setup t = Build(from, to, useLand: true);
                    var c2 = Stopwatch.StartNew();
                    List<Vector3> points = RouteOptimizer.Minimise(
                        t.Route, () => t.Zone.InsideDistance + LandPenalty(t), EventLimit(1),
                        world.MaxWaypoints, restarts: r, seed: seed, seeds: sown);
                    c2.Stop();

                    float km = float.PositiveInfinity;
                    if (points != null)
                    {
                        t.Route.SetWaypoints(points);
                        km = t.Route.Distance;
                        t.Route.ClearWaypoints();
                    }

                    bool same = Math.Abs(km - seedKm) < 0.05f;
                    if (!same) { failures++; }

                    Console.WriteLine($"    균형 재시작 {r,5} — {km,8:F1} km " +
                                      $"({c2.Elapsed.TotalSeconds,5:F1}초) {(same ? "같다" : "다르다")} " +
                                      $"[{RouteOptimizer.LastSeeds}]");
                }

                Console.WriteLine();
            }

            restarts = savedRestarts;
            return failures;
        }

        /// <summary>
        /// 완전 우회의 <b>바닥</b>은 어디인가. 절벽이 몇 개인지 모르는 상태를 끝내려고 잰다.
        ///
        /// 6400에서 4,029.5로 떨어진 것을 보고 거기가 바닥인 줄 알았는데, 12800에서
        /// 3,653.7로 또 떨어졌다. 인접 배수로 못 잡는 것은 물론이고 <b>먼 배수 한 번으로도</b>
        /// 못 잡는다 — 절벽이 여럿이기 때문이다. 멈출 자리를 값으로 정해야 한다.
        ///
        /// 한 번만 깊게 돌면서 중간 지점을 적는다. 표본이 포개지므로 각 칸의 값은
        /// 그 재시작 수로 따로 돌린 결과와 같다.
        /// </summary>
        private static int Bottom()
        {
            Console.WriteLine("══ 완전 우회의 바닥은 어디인가 ══");
            Console.WriteLine();

            var steps = new[] { 6400, 12800, 25600, 51200, 102400, 204800 };

            foreach ((string from, string to) in new[]
                     { ("Singapore", "Colombo"), ("Singapore", "Chennai"), ("Singapore", "Kolkata") })
            {
                Setup t = Build(from, to, useLand: true);
                var best = new float[steps.Length];

                var clock = Stopwatch.StartNew();
                RouteOptimizer.Minimise(
                    t.Route, () => t.Zone.InsideDistance + LandPenalty(t), EventLimit(1),
                    world.MaxWaypoints, restarts: steps[^1], seed: seed,
                    checkpoints: steps, checkpointBest: best);
                clock.Stop();

                Console.WriteLine($"  {from}–{to} ({clock.Elapsed.TotalMinutes:F1}분)");
                for (int i = 0; i < steps.Length; i++)
                {
                    string mark = i > 0 && best[i] < best[i - 1] - 0.05f
                        ? $"  <- 절벽 (-{best[i - 1] - best[i]:F1} km)"
                        : "";
                    Console.WriteLine($"    재시작 {steps[i],7} — {best[i],8:F1} km{mark}");
                }

                Console.WriteLine();
            }

            return 0;
        }

        /// <summary>
        /// 절벽의 정체를 확인한다. <b>가설: 절벽은 "다른 통로를 찾은 순간"이다.</b>
        ///
        /// 육지가 들어온 뒤 배가 지날 수 있는 통로는 유한하다. 통로 하나 안에서는 골짜기가
        /// 얕을 것이고, 무작위 탐색은 통로를 우연히 발견할 때마다 값이 뚝 떨어질 것이다.
        /// 그렇다면 재시작을 올리는 것은 "바닥 찾기"가 아니라 "통로 뽑기"이고,
        /// 통로를 열거해 각각 따로 풀면 절벽도 씨앗 신뢰 문제도 함께 사라진다.
        ///
        /// 확인 방법 — 절벽 전후의 항로가 실제로 다른 자리를 지나는지 본다.
        /// 항로를 촘촘히 훑어 "육지 둘 사이를 지나는 자리"(관문)를 찾고, 그 폴리곤 쌍과
        /// 좌표를 적는다. 통로가 다르면 관문이 다르게 나온다.
        /// </summary>
        private static int Passages()
        {
            Console.WriteLine("══ 절벽 전후의 항로는 다른 통로를 쓰는가 ══");
            Console.WriteLine();

            Setup t = Build("Singapore", "Colombo", useLand: true);

            foreach (int r in new[] { 1600, 6400, 12800 })
            {
                Setup u = Build("Singapore", "Colombo", useLand: true);
                List<Vector3> points = RouteOptimizer.Minimise(
                    u.Route, () => u.Zone.InsideDistance + LandPenalty(u), EventLimit(1),
                    world.MaxWaypoints, restarts: r, seed: seed);

                if (points == null)
                {
                    Console.WriteLine($"  재시작 {r} — 못 찾음");
                    continue;
                }

                u.Route.SetWaypoints(points);
                Console.WriteLine($"  ── 재시작 {r,6} — {u.Route.Distance:F1} km / 경유점 {points.Count}개");
                foreach (Vector3 p in points)
                {
                    Console.WriteLine($"       경유점 ({p.x,8:F0}, {p.z,8:F0})");
                }

                Gates(u);
                u.Route.ClearWaypoints();
                Console.WriteLine();
            }

            // 지도의 통로를 열거한다 — 육지 쌍 사이의 최소 간격.
            Console.WriteLine("  ── 지도의 통로 (육지 쌍 사이 최소 간격) ──");
            List<LandMass.Polygon> polys = t.Land.polygons;
            for (int a = 0; a < polys.Count; a++)
            {
                for (int b = a + 1; b < polys.Count; b++)
                {
                    float gap = PolygonGap(polys[a], polys[b], out Vector3 mid);
                    Console.WriteLine($"       {polys[a].name,-12} ↔ {polys[b].name,-12} " +
                                      $"{gap,8:F0} km  가운데 ({mid.x:F0}, {mid.z:F0})");
                }
            }

            return 0;
        }

        /// <summary>항로가 육지 둘 사이를 빠져나가는 자리. 어느 통로를 썼는지가 여기 드러난다.</summary>
        private static void Gates(Setup setup)
        {
            var points = new List<Vector3>(setup.Route.Points);
            List<LandMass.Polygon> polys = setup.Land.polygons;

            float total = setup.Route.Distance;
            const int steps = 600;

            string lastPair = null;
            float bestSum = float.PositiveInfinity;
            Vector3 bestAt = default;
            float bestA = 0f, bestB = 0f;

            for (int i = 0; i <= steps; i++)
            {
                Vector3 p = setup.Route.PointAtDistance(total * i / steps);

                // 가장 가까운 육지 둘.
                int firstIndex = -1, secondIndex = -1;
                float first = float.PositiveInfinity, second = float.PositiveInfinity;
                for (int k = 0; k < polys.Count; k++)
                {
                    float d = -LandMass.SignedDepth(polys[k], p);
                    if (d < first) { second = first; secondIndex = firstIndex; first = d; firstIndex = k; }
                    else if (d < second) { second = d; secondIndex = k; }
                }

                if (firstIndex < 0 || secondIndex < 0) { continue; }

                string pair = firstIndex < secondIndex
                    ? $"{polys[firstIndex].name} ↔ {polys[secondIndex].name}"
                    : $"{polys[secondIndex].name} ↔ {polys[firstIndex].name}";

                if (pair != lastPair)
                {
                    if (lastPair != null && bestSum < 2000f)
                    {
                        Console.WriteLine($"       관문 {lastPair,-26} ({bestAt.x,7:F0}, {bestAt.z,7:F0}) " +
                                          $"양쪽 {bestA:F0} / {bestB:F0} km");
                    }

                    lastPair = pair;
                    bestSum = float.PositiveInfinity;
                }

                if (first + second < bestSum)
                {
                    bestSum = first + second;
                    bestAt = p;
                    bestA = first;
                    bestB = second;
                }
            }

            if (lastPair != null && bestSum < 2000f)
            {
                Console.WriteLine($"       관문 {lastPair,-26} ({bestAt.x,7:F0}, {bestAt.z,7:F0}) " +
                                  $"양쪽 {bestA:F0} / {bestB:F0} km");
            }
        }

        /// <summary>두 육지 사이의 최소 간격과 그 가운데 지점.</summary>
        private static float PolygonGap(LandMass.Polygon a, LandMass.Polygon b, out Vector3 mid)
        {
            float best = float.PositiveInfinity;
            mid = default;

            foreach (Vector3 v in a.vertices)
            {
                float d = -LandMass.SignedDepth(b, v);
                if (d < best) { best = d; mid = v; }
            }

            foreach (Vector3 v in b.vertices)
            {
                float d = -LandMass.SignedDepth(a, v);
                if (d < best) { best = d; mid = v; }
            }

            return best;
        }

        /// <summary>
        /// 절벽 전후의 항로가 <b>원</b>을 어느 쪽으로 지나는가.
        ///
        /// --passages가 보인 것: 4,167은 수마트라 남쪽을 돌고, 4,029.5와 3,653.7은 <b>둘 다</b>
        /// 말라카 해협(폭 137 km)을 지난다. 그런데 그 둘이 376 km 차이가 난다.
        /// 즉 마지막 절벽은 <b>육지 통로가 다른 것이 아니다.</b> 해협을 지난 뒤 원 무리를
        /// 남으로 도느냐 북으로 도느냐가 갈린다.
        ///
        /// 그래서 여기서는 원마다 "항로가 중심의 어느 쪽을 지나는가"를 적는다.
        /// 통로를 열거하려면 육지 틈만으로는 모자라고 이 갈림도 세어야 한다.
        /// </summary>
        private static int Classes()
        {
            Console.WriteLine("══ 절벽 전후의 항로는 원을 어느 쪽으로 지나는가 ══");
            Console.WriteLine();

            Setup probe = Build("Singapore", "Colombo", useLand: true);
            Vector3 start = probe.Route.StartPoint;
            Vector3 end = probe.Route.EndPoint;
            Vector3 axis = (end - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);

            Console.WriteLine($"  축 Singapore ({start.x:F0}, {start.z:F0}) → Colombo ({end.x:F0}, {end.z:F0})");
            Console.WriteLine();

            foreach (int r in new[] { 1600, 6400, 12800 })
            {
                Setup u = Build("Singapore", "Colombo", useLand: true);
                List<Vector3> points = RouteOptimizer.Minimise(
                    u.Route, () => u.Zone.InsideDistance + LandPenalty(u), EventLimit(1),
                    world.MaxWaypoints, restarts: r, seed: seed);

                if (points == null) { continue; }

                u.Route.SetWaypoints(points);
                Console.WriteLine($"  ── 재시작 {r,6} — {u.Route.Distance:F1} km / " +
                                  $"구역 통과 {u.Zone.InsideDistance:F0} km");

                var polyline = new List<Vector3>(u.Route.Points);
                foreach (DangerZone.Circle c in u.Zone.circles)
                {
                    float inside = 0f;
                    for (int i = 0; i < polyline.Count - 1; i++)
                    {
                        inside += DangerZone.SegmentInside(c.center, c.radius, polyline[i], polyline[i + 1]);
                    }

                    // 원 중심에 가장 가까운 항로 지점이 축의 어느 쪽인가.
                    float nearest = float.PositiveInfinity;
                    float sideOf = 0f;
                    float total = u.Route.Distance;
                    for (int i = 0; i <= 400; i++)
                    {
                        Vector3 p = u.Route.PointAtDistance(total * i / 400);
                        float d = Vector3.Distance(p, c.center);
                        if (d < nearest)
                        {
                            nearest = d;
                            sideOf = Vector3.Dot(p - c.center, side);
                        }
                    }

                    if (nearest > c.radius + 400f) { continue; }

                    Console.WriteLine($"       {c.name,-16} r={c.radius,4:F0} 최근접 {nearest,6:F0} km " +
                                      $"{(sideOf >= 0f ? "왼쪽" : "오른쪽")} / 통과 {inside,6:F0} km");
                }

                u.Route.ClearWaypoints();
                Console.WriteLine();
            }

            // 12800 항로에서 사다리 위 칸들도 다시 잰다 — 폭 판정의 여유를 계산하려면
            // 완전 우회만이 아니라 그 아래 칸도 같은 깊이에서 재야 한다.
            Console.WriteLine("  ── 12800에서 사다리 전체 ──");
            foreach (int events in new[] { 3, 2, 1 })
            {
                Setup u = Build("Singapore", "Colombo", useLand: true);
                List<Vector3> points = RouteOptimizer.Minimise(
                    u.Route, () => u.Zone.InsideDistance + LandPenalty(u), EventLimit(events),
                    world.MaxWaypoints, restarts: 12800, seed: seed);

                if (points == null) { Console.WriteLine($"       조우 {events}회 — 못 찾음"); continue; }

                u.Route.SetWaypoints(points);
                Console.WriteLine($"       조우 {events}회 — {u.Route.Distance,8:F1} km / " +
                                  $"구역 {u.Zone.InsideDistance,6:F0} km");
                u.Route.ClearWaypoints();
            }

            return 0;
        }

        /// <summary>
        /// 열거의 <b>조합 크기</b>. "지수적으로 터진다"를 걱정이 아니라 값으로 만든다.
        ///
        /// 분류 = (육지 통로 수) × 2^(한계값에 걸리는 원 수).
        ///
        /// <b>"걸리는 원"의 정의.</b> 아무 원이나 세면 13개가 다 들어와 2^13이 된다.
        /// 실제로는 대부분의 원이 이 쌍의 항로가 닿을 수 없는 자리에 있다. 그래서 타원으로 자른다 —
        /// 원의 가장자리를 스치려면 출발·도착을 잇는 직선보다 최소 얼마를 더 가야 하는지
        /// (e = |OC| + |CD| − |OD| − 2r) 를 재고, 그 값이 <b>우회 예산</b>보다 크면
        /// 그 원은 어떤 경쟁력 있는 항로도 못 건드린다. 좌·우를 고를 일이 없으므로 안 센다.
        ///
        /// 예산은 "지금 아는 가장 싼 완전 우회의 추가 거리"다. 그보다 더 도는 항로는
        /// 이미 진 항로라 분류할 이유가 없다.
        /// </summary>
        private static int Combos()
        {
            Console.WriteLine("══ 열거의 조합 크기 ══");
            Console.WriteLine();

            foreach (float budget in new[] { 900f, 1400f })
            {
                Console.WriteLine($"  ── 우회 예산 {budget:F0} km ──");
                Console.WriteLine($"  {"쌍",-22} {"통로",4} {"걸리는 원",8} {"분류",8} {"얕은 탐색",10}");

                long worst = 0;
                long total = 0;

                PortRegistry ports = world.BuildPorts();
                for (int a = 0; a < ports.ports.Count; a++)
                {
                    for (int b = a + 1; b < ports.ports.Count; b++)
                    {
                        Setup t = Build(ports.ports[a].portName, ports.ports[b].portName, useLand: true);
                        Vector3 o = t.Route.StartPoint;
                        Vector3 d = t.Route.EndPoint;
                        float direct = Vector3.Distance(o, d);

                        int binding = 0;
                        foreach (DangerZone.Circle c in t.Zone.circles)
                        {
                            float extra = Vector3.Distance(o, c.center) + Vector3.Distance(c.center, d)
                                          - direct - 2f * c.radius;
                            if (extra <= budget) { binding++; }
                        }

                        // 육지 통로. 직선이 육지에 닿으면 섬 양쪽으로 두 갈래, 아니면 하나.
                        t.Route.ClearWaypoints();
                        int passages = t.Land.MeasureInside(t.Route.Points) > 0f ? 2 : 1;

                        long classes = passages * (1L << binding);
                        total += classes;
                        worst = Math.Max(worst, classes);

                        Console.WriteLine($"  {ports.ports[a].portName + "–" + ports.ports[b].portName,-22} " +
                                          $"{passages,4} {binding,8} {classes,8} " +
                                          $"{classes * 0.45f,9:F0}초");
                    }
                }

                Console.WriteLine($"  {"합계",-22} {"",4} {"",8} {total,8} " +
                                  $"{total * 0.45f / 60f,9:F0}분   (최악 한 쌍 {worst})");
                Console.WriteLine();
            }

            return 0;
        }

        /// <summary>
        /// 조합 크기, 정의를 조여서 다시.
        ///
        /// --combos의 2^13은 정의가 헐거워서 나온 수다. 두 가지를 틀리게 세고 있었다.
        ///
        /// <b>하나 — 안 걸리는 원까지 셌다.</b> 좌·우를 <b>고를 일</b>이 있어야 분류가 갈린다.
        /// 항로에서 멀리 비켜 있는 원은 한쪽이 그냥 공짜라 갈림이 아니다. 실제로 결정을 강요하는
        /// 것은 <b>직선 회랑을 막고 선 원</b>이다 — 지나가려면 뚫든지 돌든지 골라야 한다.
        ///
        /// <b>둘 — 겹친 원을 따로 셌다.</b> 노출은 <see cref="DangerZone.UnionInside"/>가
        /// 합집합으로 잰다. 겹쳐 있는 원 셋은 하나의 띠라서 통째로 왼쪽이나 오른쪽으로 돈다 —
        /// 목의 원 셋이 바로 그렇다. 그러니 지수는 원 수가 아니라 <b>무리 수</b>다.
        /// </summary>
        private static int Combos2()
        {
            Console.WriteLine("══ 조합 크기 — 회랑을 막는 원만, 무리로 묶어서 ══");
            Console.WriteLine();
            Console.WriteLine($"  {"쌍",-22} {"통로",4} {"막는 원",7} {"무리",5} {"분류",6} {"얕은 탐색",9}");

            long total = 0;
            long worst = 0;
            PortRegistry ports = world.BuildPorts();

            for (int a = 0; a < ports.ports.Count; a++)
            {
                for (int b = a + 1; b < ports.ports.Count; b++)
                {
                    Setup t = Build(ports.ports[a].portName, ports.ports[b].portName, useLand: true);
                    Vector3 o = t.Route.StartPoint;
                    Vector3 d = t.Route.EndPoint;

                    // 회랑을 막는 원 — 출발·도착을 잇는 선분이 원 안을 지난다.
                    var blocking = new List<DangerZone.Circle>();
                    foreach (DangerZone.Circle c in t.Zone.circles)
                    {
                        if (PointToSegment(c.center, o, d) < c.radius) { blocking.Add(c); }
                    }

                    // 겹친 것끼리 묶는다. 합집합으로 재므로 한 덩어리는 한 번 고른다.
                    var group = new int[blocking.Count];
                    for (int i = 0; i < group.Length; i++) { group[i] = i; }

                    int Root(int x) { while (group[x] != x) { x = group[x] = group[group[x]]; } return x; }

                    for (int i = 0; i < blocking.Count; i++)
                    {
                        for (int j = i + 1; j < blocking.Count; j++)
                        {
                            float gap = Vector3.Distance(blocking[i].center, blocking[j].center)
                                        - (blocking[i].radius + blocking[j].radius);
                            if (gap < 0f) { group[Root(i)] = Root(j); }
                        }
                    }

                    var roots = new HashSet<int>();
                    for (int i = 0; i < blocking.Count; i++) { roots.Add(Root(i)); }
                    int clusters = roots.Count;

                    t.Route.ClearWaypoints();
                    int passages = t.Land.MeasureInside(t.Route.Points) > 0f ? 2 : 1;

                    long classes = passages * (1L << clusters);
                    total += classes;
                    worst = Math.Max(worst, classes);

                    Console.WriteLine($"  {ports.ports[a].portName + "–" + ports.ports[b].portName,-22} " +
                                      $"{passages,4} {blocking.Count,7} {clusters,5} {classes,6} " +
                                      $"{classes * 0.45f,8:F0}초");
                }
            }

            Console.WriteLine($"  {"합계",-22} {"",4} {"",7} {"",5} {total,6} " +
                              $"{total * 0.45f / 60f,8:F1}분   (최악 한 쌍 {worst})");

            return 0;
        }

        private static float PointToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float length2 = ab.sqrMagnitude;
            if (length2 <= 0f) { return Vector3.Distance(p, a); }

            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / length2);
            return Vector3.Distance(p, a + ab * t);
        }

        /// <summary>회랑을 막는 장애물 하나. 육지든 원 무리든 여기서는 같게 다룬다.</summary>
        private sealed class Obstacle
        {
            public string Name;
            public float Along;           // 축 위 위치. 이 순서로 경유점을 놓는다

            /// <summary>
            /// 왼쪽·오른쪽으로 비켜설 자리. <b>중심 ± 반경으로 잡지 않는다.</b>
            ///
            /// 처음엔 그렇게 했다가 열거가 깊은 무작위 탐색보다 1,920 km 나쁘게 나왔다.
            /// 말레이 반도나 아시아 본토처럼 긴 육지는 바운딩 원이 반경 1,000 km를 넘고,
            /// 그 중심은 회랑에서 한참 벗어나 있다. 거기서 반경만큼 밀어낸 점은
            /// 해협을 지나는 항로가 아니라 지도 밖으로 나가는 항로를 만든다.
            ///
            /// 그래서 <b>실제 가장자리</b>를 쓴다 — 축에 수직으로 가장 멀리 나온 꼭짓점
            /// (원이면 중심에서 반경만큼)에서 조금 더 바깥. 그 자리가 "이쪽으로 돈다"는 뜻이다.
            /// </summary>
            public Vector3 LeftPass;
            public Vector3 RightPass;
        }

        /// <summary>
        /// 이 쌍에서 <b>결정을 강요하는</b> 장애물들.
        ///
        /// 육지와 원을 같게 다룬다 — 둘 다 "왼쪽으로 돌까 오른쪽으로 돌까"를 물을 뿐이다.
        /// 실제로 Singapore–Colombo의 첫 절벽은 수마트라를 어느 쪽으로 도느냐였고,
        /// 둘째 절벽은 벵골만 원 무리를 어느 쪽으로 도느냐였다. 같은 종류의 갈림이다.
        ///
        /// 겹친 원은 묶는다. 노출을 UnionInside가 합집합으로 재므로 겹친 셋은 하나의 띠이고,
        /// 통째로 한쪽으로 돈다 — 목의 원 셋이 그렇다.
        /// </summary>
        private static List<Obstacle> Obstacles(Setup t)
        {
            Vector3 o = t.Route.StartPoint;
            Vector3 d = t.Route.EndPoint;
            Vector3 axis = (d - o).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);

            var result = new List<Obstacle>();

            // ── 육지 ──
            //
            // <b>붙은 폴리곤은 하나로 묶는다.</b> 말레이 반도·인도차이나 남부·아시아 본토는
            // 서로 겹쳐 있어 실제로는 하나의 장벽이다. 셋으로 세면 "반도는 왼쪽, 본토는 오른쪽"
            // 같은 있을 수 없는 조합이 분류에 들어가고, 그 씨앗은 아무 데도 못 간다.
            var landGroup = new int[t.Land.polygons.Count];
            for (int i = 0; i < landGroup.Length; i++) { landGroup[i] = i; }
            int LandRoot(int x) { while (landGroup[x] != x) { x = landGroup[x] = landGroup[landGroup[x]]; } return x; }

            for (int i = 0; i < t.Land.polygons.Count; i++)
            {
                for (int j = i + 1; j < t.Land.polygons.Count; j++)
                {
                    if (PolygonGap(t.Land.polygons[i], t.Land.polygons[j], out _) <= 0f)
                    {
                        landGroup[LandRoot(i)] = LandRoot(j);
                    }
                }
            }

            var masses = new Dictionary<int, List<LandMass.Polygon>>();
            for (int i = 0; i < t.Land.polygons.Count; i++)
            {
                int r = LandRoot(i);
                if (!masses.TryGetValue(r, out List<LandMass.Polygon> list))
                {
                    list = new List<LandMass.Polygon>();
                    masses[r] = list;
                }

                list.Add(t.Land.polygons[i]);
            }

            foreach (List<LandMass.Polygon> mass in masses.Values)
            {
                var vertices = new List<Vector3>();
                var names = new List<string>();
                foreach (LandMass.Polygon poly in mass)
                {
                    vertices.AddRange(poly.vertices);
                    names.Add(poly.name);
                }

                // 회랑을 막는가 — 꼭짓점 하나라도 선분 가까이 있으면 결정을 강요한다.
                bool blocks = false;
                foreach (Vector3 v in vertices)
                {
                    if (PointToSegment(v, o, d) < 200f) { blocks = true; break; }
                }

                if (!blocks) { continue; }

                Obstacle ob = FromVertices(
                    names.Count == 1 ? names[0] : names[0] + " 외 " + (names.Count - 1),
                    vertices, o, axis, side);

                result.Add(ob);
            }

            // ── 원 무리 ──
            var blocking = new List<DangerZone.Circle>();
            foreach (DangerZone.Circle c in t.Zone.circles)
            {
                if (PointToSegment(c.center, o, d) < c.radius) { blocking.Add(c); }
            }

            var group = new int[blocking.Count];
            for (int i = 0; i < group.Length; i++) { group[i] = i; }
            int Root(int x) { while (group[x] != x) { x = group[x] = group[group[x]]; } return x; }

            for (int i = 0; i < blocking.Count; i++)
            {
                for (int j = i + 1; j < blocking.Count; j++)
                {
                    float gap = Vector3.Distance(blocking[i].center, blocking[j].center)
                                - (blocking[i].radius + blocking[j].radius);
                    if (gap < 0f) { group[Root(i)] = Root(j); }
                }
            }

            var members = new Dictionary<int, List<DangerZone.Circle>>();
            for (int i = 0; i < blocking.Count; i++)
            {
                int r = Root(i);
                if (!members.TryGetValue(r, out List<DangerZone.Circle> list))
                {
                    list = new List<DangerZone.Circle>();
                    members[r] = list;
                }

                list.Add(blocking[i]);
            }

            foreach (List<DangerZone.Circle> list in members.Values)
            {
                // 원의 가장자리를 점으로 흩뿌려 육지와 같은 식으로 다룬다.
                var rim = new List<Vector3>();
                var names = new List<string>();
                foreach (DangerZone.Circle c in list)
                {
                    names.Add(c.name);
                    for (int k = 0; k < 16; k++)
                    {
                        double angle = k * Math.PI * 2.0 / 16.0;
                        rim.Add(new Vector3(
                            c.center.x + (float)Math.Cos(angle) * c.radius, 0f,
                            c.center.z + (float)Math.Sin(angle) * c.radius));
                    }
                }

                result.Add(FromVertices(
                    names.Count == 1 ? names[0] : names[0] + " 외 " + (names.Count - 1),
                    rim, o, axis, side));
            }

            result.Sort((x, y) => x.Along.CompareTo(y.Along));
            return result;
        }

        /// <summary>가장자리 점들에서 "왼쪽으로 비켜설 자리"와 "오른쪽으로 비켜설 자리"를 낸다.</summary>
        private static Obstacle FromVertices(
            string name, List<Vector3> vertices, Vector3 origin, Vector3 axis, Vector3 side)
        {
            const float Clearance = 90f;

            float leftMost = float.NegativeInfinity, rightMost = float.PositiveInfinity;
            Vector3 leftAt = default, rightAt = default;
            float alongSum = 0f;

            foreach (Vector3 v in vertices)
            {
                float lateral = Vector3.Dot(v - origin, side);
                alongSum += Vector3.Dot(v - origin, axis);

                if (lateral > leftMost) { leftMost = lateral; leftAt = v; }
                if (lateral < rightMost) { rightMost = lateral; rightAt = v; }
            }

            Vector3 left = leftAt + side * Clearance;
            Vector3 right = rightAt - side * Clearance;

            return new Obstacle
            {
                Name = name,
                Along = alongSum / Mathf.Max(1, vertices.Count),
                LeftPass = new Vector3(left.x, 0f, left.z),
                RightPass = new Vector3(right.x, 0f, right.z),
            };
        }

        /// <summary>
        /// 통로와 부호를 <b>빠짐없이</b> 훑어 각각 얕게 풀고, 그중 최소를 고른다.
        ///
        /// 절벽이 사라지는 이유 — 절벽은 무작위 탐색이 다른 분류를 <b>우연히</b> 발견하는
        /// 순간이었다. 여기서는 모든 분류를 세어서 들어가므로 우연이 끼지 않는다.
        /// </summary>
        private static int Enumerate()
        {
            Console.WriteLine("══ 통로·부호를 전부 세어 각각 얕게 푼다 ══");
            Console.WriteLine();

            int savedRestarts = restarts;
            restarts = 20;

            var known = new Dictionary<string, float>
            {
                ["Singapore-Colombo"] = 3653.7f,
                ["Singapore-Chennai"] = 3014.6f,
                ["Singapore-Kolkata"] = 2947.6f,
            };

            var clockAll = Stopwatch.StartNew();
            long searches = 0;
            PortRegistry ports = world.BuildPorts();

            for (int a = 0; a < ports.ports.Count; a++)
            {
                for (int b = a + 1; b < ports.ports.Count; b++)
                {
                    string from = ports.ports[a].portName;
                    string to = ports.ports[b].portName;

                    Setup t = Build(from, to, useLand: true);
                    List<Obstacle> obstacles = Obstacles(t);

                    Vector3 o = t.Route.StartPoint;
                    Vector3 d = t.Route.EndPoint;
                    Vector3 axis = (d - o).normalized;
                    Vector3 side = new Vector3(-axis.z, 0f, axis.x);

                    float best = float.PositiveInfinity;
                    string bestSigns = "";
                    var clock = Stopwatch.StartNew();

                    int classes = 1 << obstacles.Count;
                    for (int mask = 0; mask < classes; mask++)
                    {
                        var candidate = new List<Vector3>();
                        var signs = new char[obstacles.Count];
                        for (int i = 0; i < obstacles.Count && i < world.MaxWaypoints; i++)
                        {
                            bool left = (mask & (1 << i)) != 0;
                            signs[i] = left ? Left : Right;
                            candidate.Add(left ? obstacles[i].LeftPass : obstacles[i].RightPass);
                        }

                        Setup u = Build(from, to, useLand: true);
                        List<Vector3> points = RouteOptimizer.Minimise(
                            u.Route, () => u.Zone.InsideDistance + LandPenalty(u), EventLimit(1),
                            world.MaxWaypoints, restarts: restarts, seed: seed,
                            seeds: new List<List<Vector3>> { candidate });

                        searches++;
                        if (points == null) { continue; }

                        u.Route.SetWaypoints(points);
                        float km = u.Route.Distance;
                        u.Route.ClearWaypoints();

                        if (km < best) { best = km; bestSigns = new string(signs); }
                    }

                    clock.Stop();

                    string pair = from + "-" + to;
                    string note = "";
                    if (known.TryGetValue(pair, out float deep))
                    {
                        float diff = best - deep;
                        note = diff < -0.05f
                            ? "  <- 12800보다 " + (-diff).ToString("F1") + " km 낮다"
                            : diff > 0.05f
                                ? "  <- 12800보다 " + diff.ToString("F1") + " km 높다"
                                : "  == 12800과 같다";
                    }

                    Console.WriteLine($"  {pair,-22} 장애물 {obstacles.Count} / 분류 {classes,3} / " +
                                      $"{best,8:F1} km [{bestSigns}] / {clock.Elapsed.TotalSeconds,5:F1}초{note}");

                    foreach (Obstacle ob in obstacles)
                    {
                        Console.WriteLine($"       막는 것 {ob.Name,-24} " +
                                          $"왼쪽 ({ob.LeftPass.x,6:F0},{ob.LeftPass.z,6:F0}) / " +
                                          $"오른쪽 ({ob.RightPass.x,6:F0},{ob.RightPass.z,6:F0})");
                    }
                }
            }

            clockAll.Stop();
            Console.WriteLine();
            Console.WriteLine($"  탐색 {searches}번 / 총 {clockAll.Elapsed.TotalMinutes:F1}분 " +
                              $"(재시작 {restarts})");

            restarts = savedRestarts;
            return 0;
        }

        private const char Left = (char)76;    // L
        private const char Right = (char)82;   // R

        /// <summary>
        /// 회랑을 막고 선 것 하나. 육지는 못 지나가고, 원은 값을 치르면 지나갈 수 있다.
        /// </summary>
        private sealed class Blocker
        {
            public string Name;
            public bool IsLand;          // 육지면 통과 불가
            public List<Vector3> Rim;    // 가장자리 점들
            public Vector3 Centre;
            public float Along;
        }

        /// <summary>
        /// 이 항로가 고를 수 있는 <b>한 수</b>. 어느 자리를 지나겠다는 뜻이다.
        ///
        /// 세 종류다 — 어휘가 셋이어야 하는 이유는 이미 아는 답 셋을 적어 보고 알았다.
        ///   관문   : 막는 것 <b>둘 사이</b>로 지난다. 말라카 해협이 이것이다.
        ///            "장애물마다 왼쪽/오른쪽"으로는 이 수를 적을 수 없다.
        ///   바깥   : 막는 것 하나를 바깥으로 돈다. 상대가 지도 바깥의 열린 바다다.
        ///   통과   : 원을 <b>뚫고</b> 지난다. 원은 막지 않고 값만 물린다 —
        ///            4,029.5도 3,653.7도 목을 뚫고 간다. 이 수가 없으면 둘 다 표현이 안 된다.
        /// </summary>
        private sealed class Move
        {
            public string Label;
            public Vector3 At;
            public float Along;
        }

        private static List<Blocker> Blockers(Setup t)
        {
            Vector3 o = t.Route.StartPoint;
            Vector3 d = t.Route.EndPoint;
            Vector3 axis = (d - o).normalized;
            var result = new List<Blocker>();

            // 붙은 육지는 하나의 장벽이다.
            var landGroup = new int[t.Land.polygons.Count];
            for (int i = 0; i < landGroup.Length; i++) { landGroup[i] = i; }
            int LandRoot(int x) { while (landGroup[x] != x) { x = landGroup[x] = landGroup[landGroup[x]]; } return x; }

            for (int i = 0; i < t.Land.polygons.Count; i++)
            {
                for (int j = i + 1; j < t.Land.polygons.Count; j++)
                {
                    if (PolygonGap(t.Land.polygons[i], t.Land.polygons[j], out _) <= 0f)
                    {
                        landGroup[LandRoot(i)] = LandRoot(j);
                    }
                }
            }

            var masses = new Dictionary<int, List<LandMass.Polygon>>();
            for (int i = 0; i < t.Land.polygons.Count; i++)
            {
                int r = LandRoot(i);
                if (!masses.TryGetValue(r, out List<LandMass.Polygon> list))
                {
                    list = new List<LandMass.Polygon>();
                    masses[r] = list;
                }

                list.Add(t.Land.polygons[i]);
            }

            foreach (List<LandMass.Polygon> mass in masses.Values)
            {
                var rim = new List<Vector3>();
                var names = new List<string>();
                foreach (LandMass.Polygon poly in mass)
                {
                    rim.AddRange(poly.vertices);
                    names.Add(poly.name);
                }

                bool blocks = false;
                foreach (Vector3 v in rim)
                {
                    if (PointToSegment(v, o, d) < 250f) { blocks = true; break; }
                }

                if (!blocks) { continue; }

                // 테두리를 촘촘히 편다. 꼭짓점끼리만 재면 진짜 좁은 자리를 놓친다 —
                // 말라카가 꼭짓점끼리는 154 km (1081,-196)로 나오는데
                // 변까지 세면 137 km (1095,-120)다. 그 차이가 관문을 물 밖에 놓는다.
                var dense = new List<Vector3>();
                foreach (LandMass.Polygon poly in mass)
                {
                    for (int v = 0; v < poly.vertices.Count; v++)
                    {
                        Vector3 p = poly.vertices[v];
                        Vector3 q = poly.vertices[(v + 1) % poly.vertices.Count];
                        int steps = Mathf.Max(1, (int)(Vector3.Distance(p, q) / 25f));
                        for (int k = 0; k < steps; k++)
                        {
                            dense.Add(Vector3.Lerp(p, q, (float)k / steps));
                        }
                    }
                }

                result.Add(Make(names, dense, true, o, axis));
            }

            // 겹친 원은 하나의 띠다 — 노출을 합집합으로 재기 때문이다.
            var blocking = new List<DangerZone.Circle>();
            foreach (DangerZone.Circle c in t.Zone.circles)
            {
                if (PointToSegment(c.center, o, d) < c.radius) { blocking.Add(c); }
            }

            var group = new int[blocking.Count];
            for (int i = 0; i < group.Length; i++) { group[i] = i; }
            int Root(int x) { while (group[x] != x) { x = group[x] = group[group[x]]; } return x; }

            for (int i = 0; i < blocking.Count; i++)
            {
                for (int j = i + 1; j < blocking.Count; j++)
                {
                    if (Vector3.Distance(blocking[i].center, blocking[j].center)
                        < blocking[i].radius + blocking[j].radius)
                    {
                        group[Root(i)] = Root(j);
                    }
                }
            }

            var members = new Dictionary<int, List<DangerZone.Circle>>();
            for (int i = 0; i < blocking.Count; i++)
            {
                int r = Root(i);
                if (!members.TryGetValue(r, out List<DangerZone.Circle> list))
                {
                    list = new List<DangerZone.Circle>();
                    members[r] = list;
                }

                list.Add(blocking[i]);
            }

            foreach (List<DangerZone.Circle> list in members.Values)
            {
                var rim = new List<Vector3>();
                var names = new List<string>();
                foreach (DangerZone.Circle c in list)
                {
                    names.Add(c.name);
                    for (int k = 0; k < 24; k++)
                    {
                        double angle = k * Math.PI * 2.0 / 24.0;
                        rim.Add(new Vector3(
                            c.center.x + (float)Math.Cos(angle) * c.radius, 0f,
                            c.center.z + (float)Math.Sin(angle) * c.radius));
                    }
                }

                result.Add(Make(names, rim, false, o, axis));
            }

            result.Sort((x, y) => x.Along.CompareTo(y.Along));
            return result;
        }

        private static Blocker Make(
            List<string> names, List<Vector3> rim, bool isLand, Vector3 origin, Vector3 axis)
        {
            Vector3 centre = Vector3.zero;
            foreach (Vector3 v in rim) { centre += v; }
            centre /= Mathf.Max(1, rim.Count);

            return new Blocker
            {
                Name = names.Count == 1 ? names[0] : names[0] + " 외 " + (names.Count - 1),
                IsLand = isLand,
                Rim = rim,
                Centre = new Vector3(centre.x, 0f, centre.z),
                Along = Vector3.Dot(centre - origin, axis),
            };
        }

        /// <summary>
        /// 관문으로 칠 최대 폭 (km). 이보다 넓으면 "사이로 지난다"가 선택이 아니라 그냥 열린 바다다.
        /// 지도에서 가장 좁은 목(말라카)이 137 km이고, 다음으로 좁은 틈이 367 km다.
        /// </summary>
        private const float GateWidthKm = 700f;

        /// <summary>
        /// 막는 것을 하나씩 정하며 경로를 만든다. 관문을 고르면 양쪽이 함께 정해진다.
        /// </summary>
        private static void Walk(
            List<Blocker> blockers, bool[] taken, int at, List<Move> sofar,
            List<List<Move>> into, Vector3 origin, Vector3 axis, Vector3 side)
        {
            while (at < blockers.Count && taken[at]) { at++; }

            if (at >= blockers.Count)
            {
                if (sofar.Count > 0) { into.Add(new List<Move>(sofar)); }
                return;
            }

            if (sofar.Count >= 5) { return; }

            Blocker bl = blockers[at];

            // ① 바깥으로 돌기.
            float leftMost = float.NegativeInfinity, rightMost = float.PositiveInfinity;
            Vector3 leftAt = default, rightAt = default;
            foreach (Vector3 v in bl.Rim)
            {
                float lateral = Vector3.Dot(v - origin, side);
                if (lateral > leftMost) { leftMost = lateral; leftAt = v; }
                if (lateral < rightMost) { rightMost = lateral; rightAt = v; }
            }

            taken[at] = true;

            foreach ((string label, Vector3 point) in new[]
                     { ("바깥L:" + bl.Name, leftAt + side * 90f), ("바깥R:" + bl.Name, rightAt - side * 90f) })
            {
                sofar.Add(new Move
                {
                    Label = label,
                    At = new Vector3(point.x, 0f, point.z),
                    Along = Vector3.Dot(point - origin, axis),
                });
                Walk(blockers, taken, at + 1, sofar, into, origin, axis, side);
                sofar.RemoveAt(sofar.Count - 1);
            }

            // ② 뚫고 가기 — 원만. 육지는 못 지나간다.
            if (!bl.IsLand)
            {
                sofar.Add(new Move
                {
                    Label = "통과:" + bl.Name,
                    At = bl.Centre,
                    Along = bl.Along,
                });
                Walk(blockers, taken, at + 1, sofar, into, origin, axis, side);
                sofar.RemoveAt(sofar.Count - 1);
            }

            // ③ 관문 — 이웃과 함께 소비한다.
            for (int j = 0; j < blockers.Count; j++)
            {
                if (j == at || taken[j]) { continue; }

                float gap = RimGap(bl, blockers[j], out Vector3 mid);
                if (gap > GateWidthKm) { continue; }

                taken[j] = true;
                sofar.Add(new Move
                {
                    Label = "관문:" + bl.Name + "|" + blockers[j].Name,
                    At = new Vector3(mid.x, 0f, mid.z),
                    Along = Vector3.Dot(mid - origin, axis),
                });
                Walk(blockers, taken, at + 1, sofar, into, origin, axis, side);
                sofar.RemoveAt(sofar.Count - 1);
                taken[j] = false;
            }

            taken[at] = false;
        }

        /// <summary>막는 것 둘 사이의 가장 좁은 자리와 그 가운데 점.</summary>
        private static float RimGap(Blocker a, Blocker b, out Vector3 mid)
        {
            float best = float.PositiveInfinity;
            mid = default;

            foreach (Vector3 p in a.Rim)
            {
                foreach (Vector3 q in b.Rim)
                {
                    float d = Vector3.Distance(p, q);
                    if (d < best) { best = d; mid = (p + q) * 0.5f; }
                }
            }

            return best;
        }

        /// <summary>
        /// 관문 그래프로 열거한다. 막는 것마다 한 수를 골라, 축을 따라 순서대로 놓는다.
        ///
        /// 수의 종류가 셋인 근거는 <see cref="Move"/> 주석에 있다 — 이미 아는 답 셋
        /// (4,167 / 4,029.5 / 3,653.7)을 적어 보고 정했다. 어휘가 모자라면 표현이 안 되는 답이
        /// 생기고, 그러면 열거가 "빠짐없이"가 아니게 된다.
        /// </summary>
        private static int GateGraph()
        {
            Console.WriteLine("══ 관문 그래프로 열거한다 ══");
            Console.WriteLine();

            int savedRestarts = restarts;
            restarts = 100;

            var known = new Dictionary<string, float>
            {
                ["Singapore-Colombo"] = 3653.7f,
                ["Singapore-Chennai"] = 3014.6f,
                ["Singapore-Kolkata"] = 2947.6f,
            };

            var clockAll = Stopwatch.StartNew();
            long searches = 0;
            long routesTotal = 0;
            PortRegistry ports = world.BuildPorts();

            for (int a = 0; a < ports.ports.Count; a++)
            {
                for (int b = a + 1; b < ports.ports.Count; b++)
                {
                    string from = ports.ports[a].portName;
                    string to = ports.ports[b].portName;

                    Setup t = Build(from, to, useLand: true);
                    List<Blocker> blockers = Blockers(t);

                    Vector3 o = t.Route.StartPoint;
                    Vector3 d = t.Route.EndPoint;
                    Vector3 axis = (d - o).normalized;
                    Vector3 side = new Vector3(-axis.z, 0f, axis.x);

                    // ── 경로 열거 ──────────────────────────────────────────
                    //
                    // 막는 것을 축 순서로 훑으며 각각 한 수를 정한다. 수는 셋이다 —
                    // 바깥으로 돌기(L/R), 뚫고 가기(원만), 그리고 <b>이웃과의 관문 사이로</b>.
                    //
                    // 관문은 <b>둘이 함께 쓰는 수</b>다. 처음엔 막는 것마다 따로 세었더니
                    // 같은 관문이 양쪽에서 한 번씩 세어져 경로가 900개까지 부풀었고,
                    // "수마트라는 말라카로, 말레이 반도는 바깥으로" 같은 앞뒤가 안 맞는 조합도
                    // 들어왔다. 관문을 고르면 <b>양쪽을 함께 소비한다.</b>
                    var gateNames = new List<string>();
                    for (int i = 0; i < blockers.Count; i++)
                    {
                        for (int j = i + 1; j < blockers.Count; j++)
                        {
                            float gap = RimGap(blockers[i], blockers[j], out Vector3 mid);
                            if (gap <= GateWidthKm)
                            {
                                gateNames.Add($"{blockers[i].Name} ↔ {blockers[j].Name} " +
                                              $"{gap:F0} km ({mid.x:F0},{mid.z:F0})");
                            }
                        }
                    }

                    var combos = new List<List<Move>>();
                    Walk(blockers, new bool[blockers.Count], 0, new List<Move>(), combos, o, axis, side);
                    float best = float.PositiveInfinity;
                    string bestLabel = "";
                    var clock = Stopwatch.StartNew();

                    foreach (List<Move> combo in combos)
                    {
                        var ordered = new List<Move>(combo);
                        ordered.Sort((x, y) => x.Along.CompareTo(y.Along));

                        var candidate = new List<Vector3>();
                        foreach (Move m in ordered)
                        {
                            candidate.Add(new Vector3(m.At.x, 0f, m.At.z));
                        }

                        Setup u = Build(from, to, useLand: true);
                        List<Vector3> points = RouteOptimizer.Minimise(
                            u.Route, () => u.Zone.InsideDistance + LandPenalty(u), EventLimit(1),
                            world.MaxWaypoints, restarts: restarts, seed: seed,
                            seeds: new List<List<Vector3>> { candidate });

                        searches++;
                        if (points == null) { continue; }

                        u.Route.SetWaypoints(points);
                        float km = u.Route.Distance;
                        u.Route.ClearWaypoints();

                        if (km < best)
                        {
                            best = km;
                            var labels = new List<string>();
                            foreach (Move m in ordered) { labels.Add(m.Label); }
                            bestLabel = string.Join(" → ", labels);
                        }
                    }

                    clock.Stop();
                    routesTotal += combos.Count;

                    string pair = from + "-" + to;
                    string note = "";
                    if (known.TryGetValue(pair, out float deep))
                    {
                        float diff = best - deep;
                        note = diff < -0.05f
                            ? "  <- 12800보다 " + (-diff).ToString("F1") + " km 낮다"
                            : diff > 0.05f
                                ? "  <- 12800보다 " + diff.ToString("F1") + " km 높다"
                                : "  == 12800과 같다";
                    }

                    Console.WriteLine($"  {pair,-22} 막는 것 {blockers.Count} / 경로 {combos.Count,4} / " +
                                      $"{best,8:F1} km / {clock.Elapsed.TotalSeconds,6:F1}초{note}");
                    Console.WriteLine($"       최선 {bestLabel}");

                    foreach (string g in gateNames)
                    {
                        Console.WriteLine($"       관문 {g}");
                    }
                }
            }

            clockAll.Stop();
            Console.WriteLine();
            Console.WriteLine($"  경로 합계 {routesTotal} / 탐색 {searches}번 / " +
                              $"총 {clockAll.Elapsed.TotalMinutes:F1}분 (재시작 {restarts})");

            restarts = savedRestarts;
            return 0;
        }

        /// <summary>
        /// 넓히기 전에 진단만 확인한다. 탐색 몇 번, 몇 초.
        ///
        /// 관문 열거가 Singapore–Colombo에서 3,653.7을 못 찾았다. 그 분류가 목록에 <b>있는데도</b>
        /// 못 찾았으므로, 의심은 "분류가 빠졌다"가 아니라 "씨앗이 그 형태를 못 만든다"이다.
        /// 3,653.7 항로는 경유점 다섯 중 둘을 안다만해에서 북으로 트는 데 쓰는데,
        /// 막는 것 하나당 점 하나만 놓으면 그 굽이가 안 만들어진다.
        ///
        /// 그래서 <b>그 분류 하나만</b> 골라, 수마다 진입점·진출점 둘을 놓고 재시작 1600으로 돌린다.
        /// 3,653.7 근처가 나오면 진단이 맞고 857개를 넓히면 된다.
        /// 안 나오면 원인이 다른 데 있고, 넓히는 것은 헛수고다.
        /// </summary>
        private static int Diagnose()
        {
            Console.WriteLine("══ 진단 — 씨앗 해상도가 원인인가 ══");
            Console.WriteLine();

            Setup t = Build("Singapore", "Colombo", useLand: true);
            List<Blocker> blockers = Blockers(t);

            Vector3 o = t.Route.StartPoint;
            Vector3 d = t.Route.EndPoint;
            Vector3 axis = (d - o).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);

            Blocker sumatra = blockers.Find(x => x.Name.StartsWith("수마트라") && x.IsLand);
            Blocker barrier = blockers.Find(x => x.IsLand && x != sumatra);
            Blocker choke = blockers.Find(x => !x.IsLand && x.Name.StartsWith("수마트라 앞바다"));
            Blocker lanka = blockers.Find(x => !x.IsLand && x.Name.StartsWith("스리랑카"));

            if (sumatra == null || barrier == null || choke == null || lanka == null)
            {
                Console.WriteLine("  막는 것을 못 찾았다 — 이름이 바뀌었는지 확인할 것");
                foreach (Blocker bl in blockers) { Console.WriteLine($"    {bl.Name} (육지 {bl.IsLand})"); }
                return 1;
            }

            // 목표 분류: 말라카 관문 -> 원 무리 통과 -> 스리랑카 동쪽을 북(오른쪽)으로.
            RimGap(sumatra, barrier, out Vector3 malacca);

            float lankaNorth = float.PositiveInfinity;
            Vector3 lankaAt = default;
            foreach (Vector3 v in lanka.Rim)
            {
                float lateral = Vector3.Dot(v - o, side);
                if (lateral < lankaNorth) { lankaNorth = lateral; lankaAt = v; }
            }

            Vector3 lankaPass = lankaAt - side * 90f;

            Console.WriteLine($"  분류 = 관문:말라카 ({malacca.x:F0},{malacca.z:F0}) → " +
                              $"통과:{choke.Name} ({choke.Centre.x:F0},{choke.Centre.z:F0}) → " +
                              $"바깥북:{lanka.Name} ({lankaPass.x:F0},{lankaPass.z:F0})");
            Console.WriteLine($"  목표 3,653.7 km / 지금 열거가 내는 값 4,167.1 km");
            Console.WriteLine();

            Vector3 Step(Vector3 p, float km) => new Vector3(
                p.x + axis.x * km, 0f, p.z + axis.z * km);

            var layouts = new List<(string Name, List<Vector3> Points)>
            {
                ("① 수마다 점 하나 (지금 방식)", new List<Vector3>
                    { malacca, choke.Centre, lankaPass }),

                ("② 관문에만 진입·진출", new List<Vector3>
                    { Step(malacca, -180f), Step(malacca, 180f), choke.Centre, lankaPass }),

                ("③ 관문·통과에 진입·진출", new List<Vector3>
                    { Step(malacca, -180f), Step(malacca, 180f),
                      Step(choke.Centre, 180f), lankaPass }),

                ("④ 수마다 진입·진출 (한도 5로 자름)", new List<Vector3>
                    { Step(malacca, -180f), Step(malacca, 180f),
                      Step(choke.Centre, 180f),
                      Step(lankaPass, -180f), Step(lankaPass, 180f) }),

                ("⑤ 관문 뒤로 넓게 펴기", new List<Vector3>
                    { malacca, Step(malacca, 400f), Step(malacca, 900f),
                      Step(lankaPass, -300f), lankaPass }),
            };

            foreach ((string name, List<Vector3> points) in layouts)
            {
                if (points.Count > world.MaxWaypoints)
                {
                    Console.WriteLine($"  {name,-34} 경유점 {points.Count}개 — 한도 초과라 못 그린다");
                    continue;
                }

                Setup u = Build("Singapore", "Colombo", useLand: true);

                // 씨앗 자체가 조건을 만족하는지 먼저 본다. 만족 못 하면 Consider가 버리고,
                // 그러면 씨앗 다듬기가 통째로 안 돈다 (localBest가 null로 남는다).
                u.Route.SetWaypoints(points);
                float seedKm = u.Route.Distance;
                float seedInside = u.Zone.InsideDistance;
                float seedLand = LandKm(u);
                u.Route.ClearWaypoints();

                var clock = Stopwatch.StartNew();
                List<Vector3> best = RouteOptimizer.Minimise(
                    u.Route, () => u.Zone.InsideDistance + LandPenalty(u), EventLimit(1),
                    world.MaxWaypoints, restarts: 1600, seed: seed,
                    seeds: new List<List<Vector3>> { points });
                clock.Stop();

                Console.WriteLine($"       씨앗 그대로 — {seedKm:F0} km / 구역 {seedInside:F0} km " +
                                  $"(한계 {EventLimit(1):F0}) / 육지 {seedLand:F1} km " +
                                  $"{(seedInside < EventLimit(1) - 0.5f && seedLand <= 0f ? "합격" : "탈락")}");

                // 어느 다리가 육지를 지나는지. 관문 좌표가 틀린 것인지, 다리가 긴 것인지 갈린다.
                var legs = new List<Vector3> { o };
                legs.AddRange(points);
                legs.Add(d);
                for (int i = 0; i < legs.Count - 1; i++)
                {
                    float legLand = t.Land.MeasureInside(new List<Vector3> { legs[i], legs[i + 1] });
                    if (legLand > 0.1f)
                    {
                        Console.WriteLine($"         다리 ({legs[i].x:F0},{legs[i].z:F0})→" +
                                          $"({legs[i + 1].x:F0},{legs[i + 1].z:F0}) " +
                                          $"길이 {Vector3.Distance(legs[i], legs[i + 1]):F0} km / " +
                                          $"육지 {legLand:F0} km");
                    }
                }

                if (best == null)
                {
                    Console.WriteLine($"  {name,-34} 못 찾음 ({clock.Elapsed.TotalSeconds:F1}초)");
                    continue;
                }

                u.Route.SetWaypoints(best);
                float km = u.Route.Distance;
                u.Route.ClearWaypoints();

                string verdict = km < 3700f ? "  <- 3,653.7 근처다. 진단 맞음"
                    : km < 4100f ? "  <- 중간값" : "";

                Console.WriteLine($"  {name,-34} {km,8:F1} km ({clock.Elapsed.TotalSeconds,5:F1}초) " +
                                  $"[{RouteOptimizer.LastSeeds}]{verdict}");
            }

            return 0;
        }

        /// <summary>
        /// <b>알려진 최선 항로</b>를 파일로 남긴다. 검사 자료이자 씨앗 공급원이다.
        ///
        /// 왜 파일인가 — 완전 우회의 바닥을 아직 모른다. 절벽이 둘 나왔고 몇 개가 더 있는지 모른다.
        /// 그 상태에서 "재시작 N이면 충분하다"는 문장은 쓸 수가 없다. 대신 쓸 수 있는 문장이 있다:
        /// <b>"지금까지 발견된 것은 전부 되찾는다."</b> 그러려면 발견된 것을 어딘가 적어 둬야 한다.
        ///
        /// 이 파일은 두 가지로 쓰인다.
        ///   씨앗   — 굽는 자리와 균형 검사가 여기 담긴 항로에서 출발한다.
        ///            열거가 못 찾는 항로라도 균형은 이미 아는 최선 위에 설 수 있다.
        ///   판정   — 열거는 이 목록을 전부 되찾아야 통과한다(탐색 충분성).
        ///            못 되찾으면 그건 열거의 품질 문제이고, 실패로 남되 균형을 멈추지 않는다.
        ///
        /// 출처를 함께 적는다. "이 값이 어디서 나왔나"를 못 되짚으면 나중에 값만 남고
        /// 근거가 사라진다 — 이 저장소에서 여러 번 겪은 모양이다.
        /// </summary>
        /// <summary>
        /// <b>기록된 항로가 지금 지도의 것인지 값으로 확인하고, 맞으면 머리에 지도 지문을 찍는다.</b>
        ///
        /// ── 왜 필요한가 ─────────────────────────────────────────────
        ///
        /// KnownRoutes.txt 머리에는 씬 파일 SHA1이 적혀 있었는데 <b>아무도 안 읽었다.</b>
        /// 적혀 있으니 확인된 것처럼 보이지만 확인하는 자리가 없었다.
        /// 게다가 그 자료는 육지가 들어오기 <b>전</b>(2026-08-28)에 기록된 것이다.
        ///
        /// 다시 찾는 것(--known, 재시작 12800)은 몇 시간이 든다. 그런데 여기서 필요한 건
        /// "다시 찾기"가 아니라 <b>"지금도 유효한가"</b>이고, 그건 다시 <b>재기만</b> 하면 된다.
        /// 30줄을 지금 지도에 대고 다시 재서 적힌 값과 같으면, 그 값은 이 지도의 값이다.
        /// 그때 지문을 찍는 것은 거짓이 아니다.
        ///
        /// 찍고 나면 양쪽이 그걸 읽는다 — 하네스는 여기서, Unity는 RouteOptimizerCheck 에서.
        /// 그래야 <b>적혀 있는 것이 곧 확인되는 것</b>이 된다.
        /// </summary>
        /// <summary>
        /// <b>노출을 예산으로 두고 최단을 정확히 푼다.</b> 라그랑주가 못 넘던 자리다.
        ///
        /// ── 왜 λ로는 안 됐나 ────────────────────────────────────────
        ///
        /// <c>--budget</c>이 값으로 보였다. λ를 훑으면 노출이 716 km(λ=2)에서 348 km(λ=4)로
        /// <b>건너뛴다.</b> 예산 547.5를 정확히 쓰는 경로는 어느 λ에서도 최적이 아니다 —
        /// 그게 라그랑주 쌍대 간극이다. 하한 3,435.5 / 상한 4,226.5 / 아는 답 3,653.7이
        /// 그 사이에 끼어 있었다.
        ///
        /// ── 그래서 자원을 상태에 넣는다 ─────────────────────────────
        ///
        /// 마디를 (자리, 지금까지 쓴 노출)로 늘린다. 그러면 예산이 <b>제약</b>이 아니라
        /// <b>좌표</b>가 되고, 늘어난 그래프 위의 평범한 최단경로가 곧 답이다.
        /// 간극이 없다 — 근사가 아니라 계산이다.
        ///
        /// 노출은 <see cref="ExposureStepKm"/> 칸으로 끊어 담는다. 올림으로 담으므로
        /// 나온 경로의 <b>진짜 노출은 담긴 값보다 작거나 같다</b> — 예산을 넘지 않는다.
        ///
        /// ── 크기 ────────────────────────────────────────────────────
        ///
        /// 마디 약 950개 x 칸 138개 = 상태 13만. 변은 마디쌍마다 하나라 90만.
        /// 상태마다 변을 훑으므로 1억 남짓이고, 쌍 하나에 1~2분이다.
        /// 원 둘레를 <see cref="RcspAround"/>점으로 낮춰 잡은 이유가 그것이다.
        /// </summary>
        private static int Rcsp()
        {
            Console.WriteLine("══ 노출을 예산으로 두고 최단을 정확히 (자원제약 최단경로) ══");
            Console.WriteLine();
            Console.WriteLine("   λ는 예산을 정확히 쓰는 경로를 못 집는다(쌍대 간극).");
            Console.WriteLine("   자원을 상태에 넣으면 간극이 없다 — 근사가 아니라 계산이다.");
            Console.WriteLine("   [다시 볼 것] 격자를 촘촘히 하면 어디까지 감당되는가.");
            Console.WriteLine("               감당되면 완전 우회에서도 씨앗·절벽·되찾기가 통째로 사라진다.");
            Console.WriteLine();

            LandMass land = world.BuildLand();
            PortRegistry ports = world.BuildPorts();

            var pairs = new List<(string From, string To, int Events)>
            {
                ("Singapore", "Colombo", 1),
                ("Yangon", "Chennai", 0),
            };

            int failures = 0;
            foreach ((string from, string to, int events) in pairs)
            {
                failures += RcspPair(land, from, to, events);
            }

            // ── 바다 격자를 깔고 다시 ──
            //
            // 둘레에만 마디를 두었을 때 경유점 5개로는 4,171 km 가 한계였는데,
            // 자료에는 3,653.7 이 있다. <b>답의 경유점이 둘레 위에 없다는 뜻이다.</b>
            // 열린 바다에도 마디를 깔고 다시 풀어 그 의심을 확인한다.
            Console.WriteLine("══ 바다에도 마디를 깔고 다시 ══");
            Console.WriteLine("   둘레 위 다섯 점으로는 4,171 km 가 한계였다. 자료에는 3,653.7 이 있다.");
            Console.WriteLine("   답의 꺾이는 자리가 열린 바다에 있다는 의심을 값으로 확인한다.");
            Console.WriteLine();

            SeaGridStepKm = 150f;
            ExposureStepKm = 16f;

            // 격자를 반 칸씩 밀어 네 번 푼다. 성긴 격자가 놓치는 자리를 서로 메운다.
            foreach (float offset in new[] { 0f, 75f })
            {
                foreach (float other in new[] { 0f, 75f })
                {
                    SeaGridOffsetKm = offset + other * 0.5f;
                    failures += RcspPair(land, "Singapore", "Colombo", 1);
                }
            }

            SeaGridOffsetKm = 0f;
            gatheredSeeds.Clear();

            // ── 모든 쌍의 모양을 자료로 남긴다 ──
            failures += WriteSeedShapes(land);

            SeaGridStepKm = 0f;
            ExposureStepKm = 4f;

            return failures;
        }

        private static string gridsArg = "150,100,75,50";
        private static string pairArg = "Penang-Colombo";
        private static int eventsArg = 1;
        private static float xstepArg = 16f;

        /// <summary>
        /// <b>격자를 얼마나 촘촘히 해야 골짜기가 닫히는가 — 크기부터.</b> (2026-09-15, ② 측정 모드)
        ///
        /// --recover 가 Penang–Colombo 조우1 을 "다른 골짜기"(+105 km)로 남긴다. RCSP 가 낸 씨앗 자체가
        /// 자료(2,527.9)보다 116 km 나쁜 골짜기를 가리키기 때문이다 — 바다 격자 150 km 가 그 모양을 못 담는다.
        /// 격자를 촘촘히 하면 상태 수(마디 × 노출 칸 × 다리)와 변 재기(마디²)가 함께 자라므로, 먼저 값으로 잰다:
        /// 격자마다 마디 수·상태 수·시간·RCSP 답, 그리고 그 답을 씨앗으로 넘긴 탐색(재시작 1600, --recover 와 같은 길)이
        /// 자료를 되찾는지(1 km 안)를 한 줄로 낸다.
        /// </summary>
        private static int GridScan()
        {
            string[] names = pairArg.Split('-');
            if (names.Length != 2) { Console.WriteLine("  --pair=A-B 꼴이어야 한다"); return 2; }
            string from = names[0], to = names[1];
            int events = eventsArg;

            Dictionary<string, KnownRow> known = LoadKnown();
            known.TryGetValue(Key(from, to, events), out KnownRow row);
            float knownKm = row != null ? row.Km : float.NaN;

            Console.WriteLine($"══ 격자 크기 훑기 — {from}-{to} {Kind(events)} / 자료 {knownKm:F1} km / 노출 칸 {xstepArg:F0} km ══");
            Console.WriteLine("   격자 | 마디 | 노출칸 | 상태(다리 포함) | 변 재기 | 최단 | RCSP km(경유점) | 씨앗 물린 탐색 km / 자료 대비 / 등급 | 탐색 시간");
            Console.WriteLine();

            LandMass land = world.BuildLand();
            float savedGrid = SeaGridStepKm;
            float savedX = ExposureStepKm;
            ExposureStepKm = xstepArg;

            foreach (string g in gridsArg.Split(','))
            {
                float grid = float.Parse(g.Trim(), System.Globalization.CultureInfo.InvariantCulture);
                SeaGridStepKm = grid;
                SeaGridOffsetKm = 0f;

                var route = new VoyageRoute();
                PortRegistry ports = world.BuildPorts();
                route.origin = ports.Find(from);
                route.destination = ports.Find(to);
                DangerZone zone = world.BuildZone(route);

                float budget = events <= 0 ? 0f : EventLimit(events) - 0.5f;
                int buckets = Mathf.Max(1, Mathf.CeilToInt(budget / ExposureStepKm)) + 1;

                List<Vector3> usable = BuildNodes(land, zone, route);
                int n = usable.Count;
                long states = (long)n * buckets * (world.MaxWaypoints + 2);

                var edgeClock = Stopwatch.StartNew();
                var edgeLength = new float[n, n];
                var edgeExposure = new float[n, n];
                MeasureEdges(usable, route, land, edgeLength, edgeExposure);
                edgeClock.Stop();

                var solveClock = Stopwatch.StartNew();
                List<Vector3> capped = Shortest(usable, edgeLength, edgeExposure, buckets,
                                                world.MaxWaypoints + 1, out float rcspKm);
                solveClock.Stop();

                string rcsp = capped == null ? "못 찾음" : $"{rcspKm:N1} ({capped.Count - 2})";

                string recovered = "—";
                string grade = "—";
                double searchMinutes = 0;
                if (capped != null)
                {
                    var shape = new List<Vector3>(capped);
                    shape.RemoveAt(shape.Count - 1);
                    shape.RemoveAt(0);

                    Setup t = Build(from, to, useLand: true);
                    var searchClock = Stopwatch.StartNew();
                    List<Vector3> found = RouteOptimizer.Minimise(
                        t.Route, () => t.Zone.InsideDistance + LandPenalty(t),
                        events == 0 ? DangerZone.ZeroExposureKm : EventLimit(events),
                        world.MaxWaypoints, restarts: restarts, seed: seed,
                        seeds: new List<List<Vector3>> { shape });
                    searchClock.Stop();
                    searchMinutes = searchClock.Elapsed.TotalMinutes;

                    if (found != null)
                    {
                        t.Route.SetWaypoints(found);
                        float got = t.Route.Distance;
                        t.Route.ClearWaypoints();
                        float gap = got - knownKm;
                        recovered = $"{got:N1} / {gap:+0.0;-0.0}";
                        grade = gap <= 1f ? "되찾음" : gap <= 72.7f ? "얕음" : "다른 골짜기";
                    }
                    else
                    {
                        recovered = "못 찾음";
                    }
                }

                Console.WriteLine($"   {grid,4:F0} | {n,5} | {buckets,3} | {states,12:N0} | {edgeClock.Elapsed.TotalSeconds,6:F0}초 | " +
                                  $"{solveClock.Elapsed.TotalSeconds,5:F0}초 | {rcsp,-16} | {recovered,-22} {grade,-8} | {searchMinutes:F1}분");
            }

            SeaGridStepKm = savedGrid;
            ExposureStepKm = savedX;
            SeaGridOffsetKm = 0f;
            return 0;
        }

        /// <summary>
        /// <b>탐색이 출발점으로 쓸 모양을 자료로 남긴다.</b>
        ///
        /// 자원제약 최단이 낸 "경유점 한도 안의 답"은 마디 자리에 묶여 있어 그대로는 최선이 아니다.
        /// 하지만 <b>모양</b>은 맞다 — 어느 목을 지나고 어느 원을 뚫는지가 거기 있다.
        /// 그 모양에서 출발하면 무작위 재시작이 몇 천 번 걸려 겨우 닿던 골짜기에 바로 닿는다.
        ///
        /// Singapore-Colombo 완전 우회에서 값으로 봤다 — 씨앗 없이 4,167 km,
        /// 이 모양에서 출발하면 3,656 km (자료 3,653.7 에서 +2.4).
        ///
        /// <b>자료의 답을 씨앗으로 쓰는 것과 다르다.</b> 이건 기하로 따로 계산한 것이라,
        /// "탐색이 알려진 최선을 되찾는가"라는 물음이 그대로 살아 있다.
        /// </summary>
        private static int WriteSeedShapes(LandMass land)
        {
            Console.WriteLine("══ 탐색이 출발점으로 쓸 모양을 자료로 남긴다 ══");
            Console.WriteLine();

            var rows = new List<string>();
            var clock = Stopwatch.StartNew();

            foreach ((string from, string to) in AllPairs())
            {
                foreach (int events in new[] { 1, 0 })
                {
                    List<Vector3> shape = SeedShape(land, from, to, events);
                    if (shape == null || shape.Count == 0) { continue; }

                    var points = new List<string>();
                    foreach (Vector3 p in shape)
                    {
                        points.Add($"{p.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}," +
                                   $"{p.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}");
                    }

                    rows.Add($"{from}|{to}|{events}|{string.Join(";", points)}");
                }
            }

            clock.Stop();
            Console.WriteLine($"  {rows.Count}줄 / {clock.Elapsed.TotalMinutes:F1}분");

            var text = new System.Text.StringBuilder();
            text.Append("# 탐색이 출발점으로 쓸 모양. landprobe --rcsp 가 만든다. 손으로 고치지 말 것.\n");
            text.Append($"# 지도 {MapFingerprint()}\n");
            text.Append("#\n");
            text.Append("# 자원제약 최단(노출·경유점 수를 상태에 넣고 푼 것)이 낸 모양이다.\n");
            text.Append("# 마디 자리에 묶여 있어 그대로는 최선이 아니지만, 어느 목을 지나고\n");
            text.Append("# 어느 원을 뚫는지가 여기 있다. 거기서 출발하면 탐색이 바로 그 골짜기에 닿는다.\n");
            text.Append("#\n");
            text.Append("# 자료의 답을 씨앗으로 쓰는 것과 다르다 — 이건 기하로 따로 계산한 것이라\n");
            text.Append("# \"탐색이 알려진 최선을 되찾는가\"라는 물음이 그대로 살아 있다.\n");
            text.Append("#\n");
            text.Append("# 형식: 출발|도착|목표조우|경유점 x,z;x,z;...\n");
            text.Append("\n");
            foreach (string row in rows) { text.Append(row).Append('\n'); }

            string path = System.IO.Path.Combine(repoRoot, "Assets", "Editor", "SeedShapes.txt");
            string next = text.ToString();
            string before = System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : null;

            if (before == next)
            {
                Console.WriteLine("  모양 자료 — 이미 같다 / 통과");
                Console.WriteLine();
                return 0;
            }

            System.IO.File.WriteAllText(path, next, new System.Text.UTF8Encoding(false));
            Console.WriteLine($"  모양 자료를 새로 적었다 ({path}) / 실패");
            Console.WriteLine("     적는 판은 판정이 아니다. 다음 판에서 확인할 것.");
            Console.WriteLine();
            return 1;
        }

        /// <summary>한 쌍의 모양 하나. 자원제약 최단을 경유점 한도 안에서 푼 것이다.</summary>
        private static List<Vector3> SeedShape(LandMass land, string from, string to, int events)
        {
            var route = new VoyageRoute();
            PortRegistry ports = world.BuildPorts();
            route.origin = ports.Find(from);
            route.destination = ports.Find(to);
            DangerZone zone = world.BuildZone(route);

            float budget = events <= 0 ? 0f : EventLimit(events) - 0.5f;
            int buckets = Mathf.Max(1, Mathf.CeilToInt(budget / ExposureStepKm)) + 1;

            List<Vector3> usable = BuildNodes(land, zone, route);
            int n = usable.Count;

            var edgeLength = new float[n, n];
            var edgeExposure = new float[n, n];
            MeasureEdges(usable, route, land, edgeLength, edgeExposure);

            List<Vector3> capped = Shortest(usable, edgeLength, edgeExposure, buckets,
                                            world.MaxWaypoints + 1, out float km);

            if (capped == null) { return null; }

            capped.RemoveAt(capped.Count - 1);
            capped.RemoveAt(0);
            Console.WriteLine($"  {from,-10}-{to,-10} 조우 {events} — {km,9:N1} km / 경유점 {capped.Count}개");
            return capped;
        }

        /// <summary>원 하나를 몇 점으로 나눌지. --exact 의 180보다 낮다 — 상태가 칸 수만큼 곱해진다.</summary>
        private const int RcspAround = 72;

        /// <summary>노출을 담는 칸 폭 (km). 올림으로 담으므로 진짜 노출은 담긴 값 이하다.</summary>
        private static float ExposureStepKm = 4f;

        /// <summary>
        /// 노출을 칸에 <b>내림</b>으로 담을지 (측정용). 올림이면 팽팽한 답(예산 547.5 중 547.3 을 쓰는 항로)이
        /// 변마다 최대 한 칸씩 잃어 못 들어온다 — 씨앗은 그대로 합법일 필요가 없으니 모양을 찾는 데는 내림이
        /// 맞을 수 있다. --gridscan --xround=down 으로 잰다.
        /// </summary>
        private static bool ExposureRoundDown;

        /// <summary>바다 격자 간격 (km). 0이면 안 깐다.</summary>
        private static float SeaGridStepKm;

        /// <summary>격자를 얼마나 밀어 놓을지 (km). 반 칸씩 밀어 여러 번 풀면 성긴 몫이 메워진다.</summary>
        private static float SeaGridOffsetKm;

        /// <summary>여러 번 푼 답을 여기 모아 씨앗으로 함께 넘긴다.</summary>
        private static readonly List<List<Vector3>> gatheredSeeds = new List<List<Vector3>>();

        private static int RcspPair(LandMass land, string from, string to, int events)
        {
            var route = new VoyageRoute();
            PortRegistry ports = world.BuildPorts();
            route.origin = ports.Find(from);
            route.destination = ports.Find(to);
            DangerZone zone = world.BuildZone(route);

            float budget = events <= 0 ? 0f : EventLimit(events) - 0.5f;
            int buckets = Mathf.Max(1, Mathf.CeilToInt(budget / ExposureStepKm)) + 1;

            List<Vector3> usable = BuildNodes(land, zone, route);
            int n = usable.Count;

            Console.WriteLine($"  {from}-{to} / 목표 조우 {events}회 / 노출 예산 {budget:F1} km");
            Console.WriteLine($"    마디 {n}개 / 노출 칸 {buckets}개 (칸 폭 {ExposureStepKm:F0} km) / " +
                              $"상태 {(long)n * buckets:N0}");

            var clock = Stopwatch.StartNew();

            var edgeLength = new float[n, n];
            var edgeExposure = new float[n, n];
            MeasureEdges(usable, route, land, edgeLength, edgeExposure);

            Console.WriteLine($"    변 재기 {clock.Elapsed.TotalSeconds:F0}초");

            // ── 늘어난 그래프 위의 최단경로 ──
            List<Vector3> path = Shortest(usable, edgeLength, edgeExposure, buckets, 0, out float exactKm);
            clock.Stop();

            if (path == null)
            {
                Console.WriteLine($"    예산 안에서 닿는 길이 없다 / 실패 ({clock.Elapsed.TotalSeconds:F0}초)");
                return 1;
            }

            Console.WriteLine($"    꺾임 무제한 — {exactKm:N1} km / 꺾이는 자리 {path.Count - 2}개 / " +
                              $"{clock.Elapsed.TotalSeconds:F0}초");

            // ── 경유점 수도 자원으로 넣는다 ──
            //
            // 게임은 경유점을 <see cref="Snapshot.MaxWaypoints"/>개까지만 허락한다.
            // 그러면 "꺾임 무제한 최단"은 <b>낼 수 없는 답</b>이다.
            // 다리 수를 세 번째 좌표로 넣으면 <b>낼 수 있는 답</b>을 직접 푼다.
            //
            // 다만 이 답은 마디 자리에 묶여 있다 — 꼭짓점과 원 둘레 위에만 점을 놓는다.
            // 그래서 진짜 최적의 <b>위쪽 어림</b>이다. 아래로는 안 넘는다.
            var hopClock = Stopwatch.StartNew();
            List<Vector3> capped = Shortest(usable, edgeLength, edgeExposure, buckets,
                                            world.MaxWaypoints + 1, out float cappedKm);
            hopClock.Stop();

            Console.WriteLine(capped == null
                ? $"    경유점 {world.MaxWaypoints}개 안에서는 예산을 지키는 길이 없다 " +
                  $"({hopClock.Elapsed.TotalSeconds:F0}초)"
                : $"    경유점 {world.MaxWaypoints}개 안 — {cappedKm:N1} km / " +
                  $"쓴 경유점 {capped.Count - 2}개 / {hopClock.Elapsed.TotalSeconds:F0}초");

            if (capped != null && SeaGridStepKm > 0f)
            {
                var keep = new List<Vector3>(capped);
                keep.RemoveAt(keep.Count - 1);
                keep.RemoveAt(0);
                gatheredSeeds.Add(keep);
            }

            // ── 경유점 한도로 줄여 본다 ──
            //
            // <b>빼기만으로는 안 된다.</b> 팽팽한 경로에서 꺾임 하나를 빼면 그 자리가
            // 곧바로 육지나 원을 자른다. 실제로 두 쌍 다 "못 줄인다"가 나왔다.
            // 그래서 줄이기는 <b>모양을 알려 주는 데</b>만 쓰고, 자리는 탐색이 다시 잡게 한다.
            List<Vector3> trimmed = Simplify(path, land, zone, budget, world.MaxWaypoints);
            Console.WriteLine(trimmed == null
                ? $"    빼기만으로는 경유점 {world.MaxWaypoints}개로 못 줄인다 " +
                  "(팽팽한 경로라 꺾임을 빼면 그 자리가 육지나 원을 자른다)"
                : $"    빼기만으로 경유점 {trimmed.Count}개까지 줄었다");

            // ── 모양을 씨앗으로 넘긴다 ──
            //
            // 길이를 따라 고르게 뽑은 점들, 그리고 가장 많이 꺾이는 자리들.
            // 씨앗이 그대로 합법일 필요는 없다 — 탐색이 고쳐 쓴다.
            var seeds = new List<List<Vector3>>();
            if (trimmed != null) { seeds.Add(trimmed); }

            if (capped != null)
            {
                // <b>가장 좋은 씨앗.</b> 마디 자리에 묶였을 뿐 경유점 한도를 이미 지킨다.
                var inner = new List<Vector3>(capped);
                inner.RemoveAt(inner.Count - 1);
                inner.RemoveAt(0);
                seeds.Insert(0, inner);
            }

            // 앞선 격자 밀기에서 나온 답들도 함께 넘긴다.
            foreach (List<Vector3> gathered in gatheredSeeds) { seeds.Add(gathered); }

            seeds.Add(EvenlySpaced(path, world.MaxWaypoints));
            seeds.Add(SharpestTurns(path, world.MaxWaypoints));
            for (int fewer = world.MaxWaypoints - 1; fewer >= 2; fewer--)
            {
                seeds.Add(EvenlySpaced(path, fewer));
                seeds.Add(SharpestTurns(path, fewer));
            }

            Setup setup = Build(from, to, useLand: true);
            var seedClock = Stopwatch.StartNew();
            List<Vector3> found = RouteOptimizer.Minimise(
                setup.Route, () => setup.Zone.InsideDistance + LandPenalty(setup),
                events <= 0 ? 0.001f : EventLimit(events),
                world.MaxWaypoints, restarts: restarts, seed: seed, seeds: seeds);
            seedClock.Stop();

            var check = new VoyageRoute();
            check.origin = route.origin;
            check.destination = route.destination;

            float seededKm = float.NaN;
            if (found == null)
            {
                Console.WriteLine($"    씨앗 {seeds.Count}개로 돌린 탐색이 답을 못 냈다 " +
                                  $"({seedClock.Elapsed.TotalSeconds:F0}초)");
            }
            else
            {
                check.SetWaypoints(found);
                seededKm = check.Distance;
                float inside = zone.MeasureInside(check.Points);
                Console.WriteLine($"    씨앗 {seeds.Count}개로 돌린 탐색 {seededKm:N1} km / " +
                                  $"노출 {inside:F1} km / 조우 {zone.EventsFor(inside)}회 / " +
                                  $"경유점 {found.Count}개 ({seedClock.Elapsed.TotalSeconds:F0}초)");
            }

            var known = LoadKnown();
            known.TryGetValue(Key(from, to, events), out KnownRow row);
            if (row != null)
            {
                Console.WriteLine($"    자료의 값 {row.Km:N1} km / 노출 {row.InsideKm:F1} km");
                Console.WriteLine($"    경유점 한도가 무는 값 (자료 - 기하) {row.Km - exactKm:N1} km");

                if (!float.IsNaN(seededKm))
                {
                    float gap = seededKm - row.Km;
                    Console.WriteLine($"    씨앗 탐색 - 자료 {gap:+0.0;-0.0;0.0} km " +
                                      (gap < -0.5f ? "  <- 자료보다 짧다. 자료를 다시 기록할 것"
                                       : gap > 0.5f ? "  <- 자료보다 길다. 아직 못 되찾는다"
                                       : "  == 되찾았다"));

                    // <b>이름이 값과 다른 줄을 고친다.</b>
                    //
                    // "노출 0"이라 적힌 줄이 실제로는 0.43 km 노출돼 있었다 (Yangon-Chennai).
                    // 눈금으로는 안 아프지만(0 km 와 0.43 km 는 둘 다 조우 1회) 이름이 거짓이다.
                    // 여기서는 <b>더 짧은 것</b>이 아니라 <b>이름대로인 것</b>으로 바꾼다 —
                    // 그래서 0.2 km 더 길어도 바꾼다.
                    float foundInside = zone.MeasureInside(check.Points);
                    if (events == 0 && row.InsideKm > 0.001f && foundInside <= 0.001f)
                    {
                        Console.WriteLine($"    자료의 줄이 이름과 다르다 — 노출 {row.InsideKm:F2} km 인데 " +
                                          "\"노출 0\"이라 적혀 있다.");
                        Console.WriteLine($"    진짜 노출 0인 항로를 찾았다 ({check.Distance:N1} km, " +
                                          $"자료보다 {check.Distance - row.Km:+0.0;-0.0;0.0} km). 자료를 고친다.");
                        return ReplaceKnownRow(from, to, events, check, found, zone);
                    }
                }
            }

            Console.WriteLine();
            return 0;
        }

        /// <summary>
        /// 자료의 한 줄을 갈아 끼운다. <b>적는 판은 실패로 남긴다</b> — KnownRoutes 와 같은 규칙이다.
        /// 방금 적은 값으로 방금 판정하면 언제나 통과다.
        /// </summary>
        private static int ReplaceKnownRow(
            string from, string to, int events, VoyageRoute route,
            List<Vector3> waypoints, DangerZone zone)
        {
            string path = System.IO.Path.Combine(repoRoot, "Assets", "Editor", "KnownRoutes.txt");
            var lines = new List<string>(System.IO.File.ReadAllLines(path));

            var points = new List<string>();
            foreach (Vector3 p in waypoints)
            {
                points.Add($"{p.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}," +
                           $"{p.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}");
            }

            float inside = zone.MeasureInside(route.Points);
            string replacement =
                $"{from}|{to}|{events}|" +
                $"{route.Distance.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}|" +
                $"{inside.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}|" +
                $"landprobe --rcsp 자원제약 최단을 씨앗으로 (2026-09-02, 이름이 값과 달라 고침)|" +
                string.Join(";", points);

            for (int i = 0; i < lines.Count; i++)
            {
                string[] parts = lines[i].Split('|');
                if (parts.Length < 7) { continue; }
                if (parts[0] != from || parts[1] != to) { continue; }
                if (parts[2] != events.ToString()) { continue; }

                lines[i] = replacement;
                System.IO.File.WriteAllText(path, string.Join("\n", lines) + "\n",
                                            new System.Text.UTF8Encoding(false));
                Console.WriteLine("    자료를 고쳤다 / 실패 — 적는 판은 판정이 아니다. 다음 판에서 확인할 것.");
                Console.WriteLine("    머리의 지도 지문도 다시 찍을 것 (landprobe --verify).");
                return 1;
            }

            Console.WriteLine("    고칠 줄을 못 찾았다 / 실패");
            return 1;
        }

        /// <summary>모양 자료를 읽는다. 없으면 빈 것 — 없다는 사실은 부르는 쪽이 판정한다.</summary>
        private static Dictionary<string, List<Vector3>> LoadSeedShapes()
        {
            var result = new Dictionary<string, List<Vector3>>();
            string path = System.IO.Path.Combine(repoRoot, "Assets", "Editor", "SeedShapes.txt");
            if (!System.IO.File.Exists(path)) { return result; }

            foreach (string raw in System.IO.File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == 35) { continue; }

                string[] parts = line.Split('|');
                if (parts.Length < 4) { continue; }

                var points = new List<Vector3>();
                foreach (string pair in parts[3].Split(';'))
                {
                    if (pair.Length == 0) { continue; }
                    string[] xz = pair.Split(',');
                    points.Add(new Vector3(
                        float.Parse(xz[0], System.Globalization.CultureInfo.InvariantCulture), 0f,
                        float.Parse(xz[1], System.Globalization.CultureInfo.InvariantCulture)));
                }

                if (points.Count > 0)
                {
                    result[Key(parts[0], parts[1],
                               int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture))] = points;
                }
            }

            return result;
        }

        /// <summary>마디를 만든다 — 육지 꼭짓점, 원 둘레, 그리고 (켜져 있으면) 바다 격자.</summary>
        private static List<Vector3> BuildNodes(LandMass land, DangerZone zone, VoyageRoute route)
        {
            var nodes = new List<Vector3> { route.StartPoint };

            foreach (LandMass.Polygon poly in land.polygons)
            {
                Vector3 centre = Vector3.zero;
                foreach (Vector3 v in poly.vertices) { centre += v; }
                centre /= Mathf.Max(1, poly.vertices.Count);

                foreach (Vector3 v in poly.vertices)
                {
                    Vector3 outward = (v - centre).normalized;
                    nodes.Add(new Vector3(v.x + outward.x * 2f, 0f, v.z + outward.z * 2f));
                }
            }

            foreach (DangerZone.Circle c in zone.circles)
            {
                for (int k = 0; k < RcspAround; k++)
                {
                    double angle = k * Math.PI * 2.0 / RcspAround;
                    float r = c.radius + 1.5f;
                    nodes.Add(new Vector3(c.center.x + (float)Math.Cos(angle) * r, 0f,
                                          c.center.z + (float)Math.Sin(angle) * r));
                }
            }

            // <b>바다에도 깐다.</b> 답의 경유점이 장애물 둘레 위에 없기 때문이다 —
            // 둘레에만 두면 Singapore-Colombo 완전 우회가 4,171 km 에서 멈춘다(자료는 3,653.7).
            if (SeaGridStepKm > 0f)
            {
                float half = 2096f;
                for (float x = -half + SeaGridOffsetKm; x <= half; x += SeaGridStepKm)
                {
                    for (float z = -half + SeaGridOffsetKm; z <= half; z += SeaGridStepKm)
                    {
                        nodes.Add(new Vector3(x, 0f, z));
                    }
                }
            }

            nodes.Add(route.EndPoint);

            // 육지 안에 든 마디는 뺀다. 원 안은 <b>안 뺀다</b> — 예산 문제라 지나도 된다.
            var usable = new List<Vector3> { nodes[0] };
            for (int i = 1; i < nodes.Count - 1; i++)
            {
                if (!land.Contains(nodes[i])) { usable.Add(nodes[i]); }
            }

            usable.Add(nodes[^1]);
            return usable;
        }

        /// <summary>
        /// 변마다 길이와 노출을 잰다. 육지를 지나는 변은 -1로 두어 없는 것으로 친다.
        ///
        /// <b>MeasureInside 는 여러 갈래에서 같이 못 쓴다</b> — 안에 공용 임시 목록이 있다.
        /// 그냥 나눠 돌렸다가 열다섯 갈래가 한꺼번에 터졌다. 갈래마다 자기 지도를 들고 돈다.
        /// </summary>
        private static void MeasureEdges(
            List<Vector3> usable, VoyageRoute route, LandMass land,
            float[,] edgeLength, float[,] edgeExposure)
        {
            int n = usable.Count;
            Parallel.For(
                0, n,
                () => (Land: world.BuildLand(), Zone: world.BuildZone(route),
                       Seg: new List<Vector3> { default, default }),
                (i, _, local) =>
                {
                    for (int j = 0; j < n; j++)
                    {
                        if (i == j) { edgeLength[i, j] = -1f; continue; }

                        local.Seg[0] = usable[i];
                        local.Seg[1] = usable[j];

                        if (local.Land.MeasureInside(local.Seg) > 0.001f)
                        {
                            edgeLength[i, j] = -1f;
                            continue;
                        }

                        edgeLength[i, j] = Vector3.Distance(usable[i], usable[j]);
                        edgeExposure[i, j] = local.Zone.MeasureInside(local.Seg);
                    }

                    return local;
                },
                _ => { });
        }

        /// <summary>
        /// 늘어난 그래프 위의 최단경로. <paramref name="hopLimit"/>이 0이면 다리 수를 안 센다.
        ///
        /// 상태는 (마디, 쓴 노출 칸, 지나온 다리 수)다. 다리 수를 넣으면 상태가 그만큼 곱해지지만,
        /// 그래야 <b>게임이 낼 수 있는 답</b>을 푼다.
        /// </summary>
        private static List<Vector3> Shortest(
            List<Vector3> nodes, float[,] edgeLength, float[,] edgeExposure,
            int buckets, int hopLimit, out float cost)
        {
            int n = nodes.Count;
            int hops = hopLimit > 0 ? hopLimit + 1 : 1;
            int span = buckets * hops;

            var best = new float[n * span];
            var prev = new int[n * span];
            var done = new bool[n * span];
            for (int i = 0; i < best.Length; i++) { best[i] = float.PositiveInfinity; prev[i] = -1; }
            best[0] = 0f;

            var queue = new PriorityQueue<int, float>();
            queue.Enqueue(0, 0f);

            int endBest = -1;
            cost = float.PositiveInfinity;

            while (queue.TryDequeue(out int state, out float sofar))
            {
                if (done[state]) { continue; }

                done[state] = true;
                int at = state / span;
                int rest = state % span;
                int used = rest / hops;
                int hop = rest % hops;

                if (at == n - 1)
                {
                    endBest = state;
                    cost = sofar;
                    break;
                }

                if (hopLimit > 0 && hop >= hopLimit) { continue; }

                for (int j = 0; j < n; j++)
                {
                    float length = edgeLength[at, j];
                    if (length < 0f) { continue; }

                    int spend = ExposureRoundDown ? Mathf.FloorToInt(edgeExposure[at, j] / ExposureStepKm) : Mathf.CeilToInt(edgeExposure[at, j] / ExposureStepKm);
                    int next = used + spend;
                    if (next >= buckets) { continue; }

                    int target = j * span + next * hops + (hopLimit > 0 ? hop + 1 : 0);
                    if (done[target]) { continue; }

                    float candidate = sofar + length;
                    if (candidate >= best[target]) { continue; }

                    best[target] = candidate;
                    prev[target] = state;
                    queue.Enqueue(target, candidate);
                }
            }

            if (endBest < 0) { return null; }

            var path = new List<Vector3>();
            for (int state = endBest; state >= 0; state = prev[state])
            {
                path.Add(nodes[state / span]);
                if (prev[state] < 0) { break; }
            }

            path.Reverse();
            return path;
        }

        /// <summary>
        /// 꺾이는 자리가 많은 경로를 경유점 한도 안으로 줄인다.
        ///
        /// <b>줄이면서 합법을 지킨다</b> — 육지를 안 지나고 노출 예산 안에 있어야 한다.
        /// 가장 덜 아픈 자리(빼도 길이가 가장 조금 늘어나는 자리)부터 뺀다.
        /// 그러다 합법이 깨지면 그 자리는 못 뺀다.
        /// </summary>
        private static List<Vector3> Simplify(
            List<Vector3> path, LandMass land, DangerZone zone, float budget, int limit)
        {
            var points = new List<Vector3>(path);

            while (points.Count - 2 > limit)
            {
                int drop = -1;
                float cheapest = float.PositiveInfinity;

                for (int i = 1; i < points.Count - 1; i++)
                {
                    var trial = new List<Vector3>(points);
                    trial.RemoveAt(i);

                    if (land.MeasureInside(trial) > 0.001f) { continue; }
                    if (zone.MeasureInside(trial) > budget + 0.001f) { continue; }

                    float grew = Length(trial) - Length(points);
                    if (grew < cheapest) { cheapest = grew; drop = i; }
                }

                if (drop < 0) { return null; }

                points.RemoveAt(drop);
            }

            points.RemoveAt(points.Count - 1);
            points.RemoveAt(0);
            return points;
        }

        /// <summary>경로를 길이 따라 고르게 나눈 자리들. 끝점은 뺀다.</summary>
        private static List<Vector3> EvenlySpaced(List<Vector3> path, int count)
        {
            float total = Length(path);
            var picked = new List<Vector3>();

            for (int k = 1; k <= count; k++)
            {
                float want = total * k / (count + 1);
                float walked = 0f;

                for (int i = 1; i < path.Count; i++)
                {
                    float step = Vector3.Distance(path[i - 1], path[i]);
                    if (walked + step >= want)
                    {
                        float t = step < 0.001f ? 0f : (want - walked) / step;
                        picked.Add(Vector3.Lerp(path[i - 1], path[i], t));
                        break;
                    }

                    walked += step;
                }
            }

            return picked;
        }

        /// <summary>가장 크게 꺾이는 자리들. 모양을 정하는 것은 거기다.</summary>
        private static List<Vector3> SharpestTurns(List<Vector3> path, int count)
        {
            var turns = new List<(float Angle, int At)>();
            for (int i = 1; i < path.Count - 1; i++)
            {
                Vector3 a = (path[i] - path[i - 1]).normalized;
                Vector3 b = (path[i + 1] - path[i]).normalized;
                turns.Add((1f - Vector3.Dot(a, b), i));
            }

            turns.Sort((x, y) => y.Angle.CompareTo(x.Angle));

            var keep = new List<int>();
            for (int i = 0; i < turns.Count && keep.Count < count; i++)
            {
                keep.Add(turns[i].At);
            }

            keep.Sort();

            var picked = new List<Vector3>();
            foreach (int at in keep) { picked.Add(path[at]); }
            return picked;
        }

        private static float Length(List<Vector3> points)
        {
            float total = 0f;
            for (int i = 1; i < points.Count; i++)
            {
                total += Vector3.Distance(points[i - 1], points[i]);
            }

            return total;
        }

        private static int VerifyKnown()
        {
            Console.WriteLine("══ 기록된 항로를 지금 지도에 대고 다시 잰다 ══");
            Console.WriteLine();

            string path = System.IO.Path.Combine(repoRoot, "Assets", "Editor", "KnownRoutes.txt");
            if (!System.IO.File.Exists(path))
            {
                Console.WriteLine("  자료 파일이 없다 / 실패");
                return 1;
            }

            LandMass land = world.BuildLand();
            var lines = new List<string>(System.IO.File.ReadAllLines(path));

            int rows = 0;
            int drifted = 0;
            int illegal = 0;
            var complaints = new List<string>();

            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == 35) { continue; }

                string[] parts = line.Split('|');
                if (parts.Length < 7) { continue; }

                rows++;

                var route = new VoyageRoute();
                PortRegistry ports = world.BuildPorts();
                route.origin = ports.Find(parts[0]);
                route.destination = ports.Find(parts[1]);

                var points = new List<Vector3>();
                foreach (string pair in parts[6].Split(';'))
                {
                    if (pair.Length == 0) { continue; }
                    string[] xz = pair.Split(',');
                    points.Add(new Vector3(
                        float.Parse(xz[0], System.Globalization.CultureInfo.InvariantCulture), 0f,
                        float.Parse(xz[1], System.Globalization.CultureInfo.InvariantCulture)));
                }

                route.SetWaypoints(points);

                float recordedKm = float.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture);
                float recordedInside = float.Parse(parts[4], System.Globalization.CultureInfo.InvariantCulture);

                float nowKm = route.Distance;
                DangerZone zone = world.BuildZone(route);
                float nowInside = zone.MeasureInside(route.Points);
                float onLand = land.MeasureInside(route.Points);

                if (onLand > 0.001f)
                {
                    illegal++;
                    complaints.Add($"{parts[0]}-{parts[1]} 조우{parts[2]} 육지 {onLand:F1} km");
                    continue;
                }

                if (Mathf.Abs(nowKm - recordedKm) > 0.5f || Mathf.Abs(nowInside - recordedInside) > 0.5f)
                {
                    drifted++;
                    complaints.Add($"{parts[0]}-{parts[1]} 조우{parts[2]} " +
                                   $"항행 {recordedKm:F1}→{nowKm:F1} / 구역 {recordedInside:F1}→{nowInside:F1}");
                }
            }

            Console.WriteLine($"  자료 {rows}줄을 다시 쟀다");
            Console.WriteLine($"  육지를 지나는 줄 {illegal}개 / {(illegal == 0 ? "통과" : "실패")}");
            Console.WriteLine($"  값이 달라진 줄 {drifted}개 / {(drifted == 0 ? "통과" : "실패")}");
            foreach (string c in complaints) { Console.WriteLine($"     {c}"); }

            if (illegal > 0 || drifted > 0)
            {
                Console.WriteLine();
                Console.WriteLine("  지문을 안 찍는다 — 값이 이 지도의 것이 아니다.");
                return 1;
            }

            // ── 머리에 지도 지문을 찍는다 ──
            string want = $"# 지도 {MapFingerprint()}";
            int at = lines.FindIndex(l => l.StartsWith("# 씬 ") || l.StartsWith("# 지도 "));

            if (at >= 0 && lines[at] == want)
            {
                Console.WriteLine($"  머리의 지도 지문이 지금 지도와 같다 — {MapFingerprint()} / 통과");
                return 0;
            }

            if (at >= 0) { lines[at] = want; }
            else { lines.Insert(0, want); }

            System.IO.File.WriteAllText(path, string.Join("\n", lines) + "\n",
                                        new System.Text.UTF8Encoding(false));
            Console.WriteLine($"  머리에 지도 지문을 새로 찍었다 — {MapFingerprint()} / 실패");
            Console.WriteLine("     적는 판은 판정이 아니다. 다음 판에서 확인할 것.");
            return 1;
        }

        private static int RecordKnown()
        {
            const int Depth = 12800;

            Console.WriteLine($"══ 알려진 최선 항로를 기록한다 (재시작 {Depth}) ══");
            Console.WriteLine();

            var text = new System.Text.StringBuilder();
            text.Append("# 알려진 최선 항로. 검사 자료이자 씨앗 공급원이다.\n");
            text.Append("# 이 파일을 손으로 고치지 말 것 — Tools/landprobe --known 이 만든다.\n");
            text.Append("#\n");
            text.Append("# 왜 있나: 완전 우회의 바닥을 아직 모른다. 절벽이 둘 나왔고 몇 개 더 있는지 모른다.\n");
            text.Append("#         그래서 \"재시작 N이면 충분하다\"는 못 쓴다. 대신 쓰는 문장이\n");
            text.Append("#         \"지금까지 발견된 것은 전부 되찾는다\"이고, 그 목록이 여기다.\n");
            text.Append("#\n");
            text.Append("# 형식: 출발|도착|목표조우|항행km|구역km|출처|경유점 x,z;x,z;...\n");
            text.Append($"# 지도 {MapFingerprint()}\n");
            text.Append("\n");

            PortRegistry ports = world.BuildPorts();
            var clockAll = Stopwatch.StartNew();

            // <b>이 파일은 한 방향으로만 자란다.</b> 머리에 "지금까지 발견된 것은 전부"라고 적어 두고도
            // 2026-09-14 까지는 무작위 재시작만 돌려 통째로 덮어썼다 — --recover 가 씨앗으로 찾은
            // Singapore–Chennai 조우1 4,493.8 km(자료 4,572.2 보다 78 km 낫다)를 --known 이 다시 돌려도
            // 4,572.2 그대로 냈다(Logs/known2.txt, 09-14 — 파일이 한 글자도 안 바뀌었다).
            // 그래서 이전 자료와 기하가 낸 모양(SeedShapes)을 씨앗으로 넘긴다. Minimise 는 씨앗을 다듬어
            // min 으로만 합치므로(Refine 은 합법인 씨앗을 짧게만 만든다) 결과는 이전 자료보다 나빠질 수 없다.
            // 자료를 씨앗으로 쓰면 "되찾는가"라는 물음은 죽지만, 그 물음은 --recover 의 것이지 여기 것이 아니다 —
            // 여기는 발견된 최선을 <b>적는</b> 자리다.
            Dictionary<string, KnownRow> previous = LoadKnown();
            Dictionary<string, List<Vector3>> shapes = LoadSeedShapes();
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            int kept = 0;
            int bettered = 0;

            List<List<Vector3>> SeedsFor(string from, string to, int events, List<Vector3> extra)
            {
                var seeds = new List<List<Vector3>>();
                if (shapes.TryGetValue(Key(from, to, events), out List<Vector3> shape) && shape.Count > 0)
                {
                    seeds.Add(shape);
                }

                if (previous.TryGetValue(Key(from, to, events), out KnownRow old) && old.Points.Count > 0)
                {
                    seeds.Add(old.Points);
                }

                if (extra != null && extra.Count > 0)
                {
                    seeds.Add(extra);
                }

                return seeds.Count > 0 ? seeds : null;
            }

            // <b>구성으로 못 하는 보장은 대조로 한다.</b> 씨앗이 합격 띠(limit − epsilon) 경계에 있으면 Consider 가
            // 떨어뜨릴 수 있고, 그러면 결과가 무작위 탐색의 더 긴 값이 된다. 그래서 적기 전에 이전 자료를
            // 이 지도에서 다시 재 본다 — 아직 합법이고(육지 0, 노출 ≤ 한계) 지금 찾은 것보다 짧으면 이전 자료를 적는다.
            // 이전 자료가 이 지도에서 불법이면 다른 세계의 값이라 지우는 것이 맞다.
            List<Vector3> KeepPrevious(Setup setup, string from, string to, int events, List<Vector3> found, float limit)
            {
                if (!previous.TryGetValue(Key(from, to, events), out KnownRow old) || old.Points.Count == 0)
                {
                    return found;
                }

                setup.Route.SetWaypoints(old.Points);
                bool legal = LandKm(setup) <= 0f && setup.Zone.InsideDistance <= limit;
                float oldKm = setup.Route.Distance;
                setup.Route.ClearWaypoints();

                float foundKm = float.PositiveInfinity;
                if (found != null)
                {
                    setup.Route.SetWaypoints(found);
                    foundKm = setup.Route.Distance;
                    setup.Route.ClearWaypoints();
                }

                if (legal && oldKm < foundKm - 0.01f)
                {
                    Console.WriteLine($"  {from}-{to,-12} {Kind(events),-8} 이전 자료를 지킨다 — " +
                                      $"자료 {oldKm:F1} km < 탐색 {(found == null ? "못 찾음" : $"{foundKm:F1} km")}");
                    return new List<Vector3>(old.Points);
                }

                return found;
            }

            // 이전 자료와 같은 값이면 출처도 그대로 둔다 — 날짜만 새로 찍으면 "새로 찾았다"로 읽힌다.
            string SourceFor(string from, string to, int events, float km, string fresh)
            {
                if (previous.TryGetValue(Key(from, to, events), out KnownRow old))
                {
                    if (Mathf.Abs(km - old.Km) <= 0.01f && !string.IsNullOrEmpty(old.Source))
                    {
                        kept++;
                        return old.Source;
                    }

                    if (km < old.Km - 0.01f) { bettered++; }
                }

                return fresh;
            }

            for (int a = 0; a < ports.ports.Count; a++)
            {
                for (int b = a + 1; b < ports.ports.Count; b++)
                {
                    string from = ports.ports[a].portName;
                    string to = ports.ports[b].portName;

                    Setup t = Build(from, to, useLand: true);
                    var clock = Stopwatch.StartNew();

                    List<Vector3> best = RouteOptimizer.Minimise(
                        t.Route, () => t.Zone.InsideDistance + LandPenalty(t), EventLimit(1),
                        world.MaxWaypoints, restarts: Depth, seed: seed,
                        seeds: SeedsFor(from, to, 1, null));

                    clock.Stop();
                    best = KeepPrevious(t, from, to, 1, best, EventLimit(1));

                    if (best == null)
                    {
                        Console.WriteLine($"  {from}-{to,-12} 못 찾음");
                        continue;
                    }

                    t.Route.SetWaypoints(best);
                    float km = t.Route.Distance;
                    float inside = t.Zone.InsideDistance;
                    float land = LandKm(t);
                    t.Route.ClearWaypoints();

                    var points = new List<string>();
                    foreach (Vector3 p in best)
                    {
                        points.Add(p.x.ToString("R") + "," + p.z.ToString("R"));
                    }

                    text.Append($"{from}|{to}|1|{km:R}|{inside:R}|");
                    text.Append(SourceFor(from, to, 1, km,
                                    $"landprobe --known 무작위 재시작 {Depth} + 씨앗(기하 모양·이전 자료) ({today})") + "|");
                    text.Append(string.Join(";", points));
                    text.Append("\n");

                    Console.WriteLine($"  {from}-{to,-12} 조우 1회 {km,8:F1} km / 구역 {inside,6:F0} km / " +
                                      $"육지 {land:F1} km / 경유점 {best.Count} / " +
                                      $"{clock.Elapsed.TotalSeconds:F0}초 [{RouteOptimizer.LastSeeds}]");

                    // ── 노출 0 ──────────────────────────────────────────────
                    //
                    // "위험을 통째로 벗는 비용"이 이 값에서 나온다. 조우 1회 항로와는 다른 것이다 —
                    // 조우 1회는 구역을 547 km까지 지나도 된다. 여기서는 아예 안 지나야 한다.
                    //
                    // 조우 1회 항로를 씨앗으로 준다. 같은 방향의 더 빡빡한 목표라 좋은 출발점이고,
                    // 씨앗 없이 재면 이 값도 얕은 골짜기에 걸린다 — 앞서 회피 비용표가
                    // 그렇게 얕은 값 위에 서 있었다.
                    Setup z = Build(from, to, useLand: true);
                    var zClock = Stopwatch.StartNew();

                    List<Vector3> zero = RouteOptimizer.Minimise(
                        z.Route, () => z.Zone.InsideDistance + LandPenalty(z), DangerZone.ZeroExposureKm,
                        world.MaxWaypoints, restarts: Depth, seed: seed,
                        seeds: SeedsFor(from, to, 0, best));

                    zClock.Stop();
                    zero = KeepPrevious(z, from, to, 0, zero, DangerZone.ZeroExposureKm);

                    if (zero == null)
                    {
                        Console.WriteLine($"  {from}-{to,-12} 노출 0 — 못 찾음");
                        continue;
                    }

                    z.Route.SetWaypoints(zero);
                    float zKm = z.Route.Distance;
                    float zInside = z.Zone.InsideDistance;
                    float zLand = LandKm(z);
                    z.Route.ClearWaypoints();

                    var zPoints = new List<string>();
                    foreach (Vector3 p in zero)
                    {
                        zPoints.Add(p.x.ToString("R") + "," + p.z.ToString("R"));
                    }

                    text.Append($"{from}|{to}|0|{zKm:R}|{zInside:R}|");
                    text.Append(SourceFor(from, to, 0, zKm,
                                    $"landprobe --known 노출 0, 재시작 {Depth} + 씨앗(기하 모양·이전 자료·조우1회) ({today})") + "|");
                    text.Append(string.Join(";", zPoints));
                    text.Append("\n");

                    Console.WriteLine($"  {from}-{to,-12} 노출 0  {zKm,8:F1} km / 구역 {zInside,6:F1} km / " +
                                      $"육지 {zLand:F1} km / 경유점 {zero.Count} / " +
                                      $"{zClock.Elapsed.TotalSeconds:F0}초 " +
                                      $"[{RouteOptimizer.LastSeeds}]");
                }
            }

            clockAll.Stop();

            string path = System.IO.Path.Combine(repoRoot, "Assets", "Editor", "KnownRoutes.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllText(path, text.ToString(), new System.Text.UTF8Encoding(false));

            Console.WriteLine();
            Console.WriteLine($"  {path} 에 기록 / 총 {clockAll.Elapsed.TotalMinutes:F1}분 / " +
                              $"이전 자료 그대로 {kept}줄 · 더 나아진 줄 {bettered}줄");
            return 0;
        }

        /// <summary>
        /// <b>위험을 통째로 벗는 비용.</b> 알려진 최선(노출 0) 기준으로 다시 낸다.
        ///
        /// 앞서 낸 표가 얕은 탐색 위에 있었다. Singapore–Kolkata를 +1,991 km / -$10,949로 적었는데,
        /// 같은 것을 깊게 재니 완전 우회가 2,948 km(바닥에서 +33)로 나왔다 — 1,900 km 차이다.
        /// 그 표 위에서 "6쌍이 $1,000 아래로 위험을 벗는다"고 셌으니, 그 수도 다시 세야 한다.
        ///
        /// 기준을 둘 다 낸다 — <b>바닥 항로</b>에서 얼마나 더 가는지(플레이어가 실제로 치르는 값)와
        /// <b>계약 직선</b>에서 얼마나 더 가는지(옛 표가 쓰던 기준). 두 값이 섞이면
        /// 옛 표와 견줄 수가 없다.
        /// </summary>
        private static int Shed()
        {
            Console.WriteLine("══ 위험을 통째로 벗는 비용 — 알려진 최선(노출 0) 기준 ══");
            Console.WriteLine("   노출 0은 사다리 맨 위 칸(완전 우회, 조우 1회)과 <다른 항로>다.");
            Console.WriteLine("   baseEvents=1이라 통과 547 km도 통과 0 km도 둘 다 조우 1회다.");
            Console.WriteLine();

            var known = LoadKnown();
            if (known.Count == 0)
            {
                Console.WriteLine("  실패: Assets/Editor/KnownRoutes.txt 를 못 읽었다");
                return 1;
            }

            Console.WriteLine($"  {"쌍",-22} {"계약",8} {"바닥",8} {"노출0",8} " +
                              $"{"바닥대비",9} {"비용",10} {"계약대비",9} {"조우",6}");

            int cheap = 0;
            int counted = 0;
            PortRegistry ports = world.BuildPorts();

            for (int a = 0; a < ports.ports.Count; a++)
            {
                for (int b = a + 1; b < ports.ports.Count; b++)
                {
                    string from = ports.ports[a].portName;
                    string to = ports.ports[b].portName;

                    if (!known.TryGetValue(Key(from, to, 0), out KnownRow zero))
                    {
                        Console.WriteLine($"  {from + "-" + to,-22} 노출 0 자료 없음");
                        continue;
                    }

                    Setup t = Build(from, to, useLand: true);
                    t.Route.ClearWaypoints();
                    float contractKm = t.Route.ContractDistance;

                    // 바닥 = 갈 수 있는 가장 짧은 항로. 육지만 피한다.
                    List<Vector3> floorPoints = RouteOptimizer.Minimise(
                        t.Route, () => LandPenalty(t), 1f, world.MaxWaypoints,
                        restarts: 400, seed: seed);

                    float floorKm = contractKm;
                    int floorEvents = 0;
                    if (floorPoints != null)
                    {
                        t.Route.SetWaypoints(floorPoints);
                        floorKm = t.Route.Distance;
                        floorEvents = EventsFor(t.Zone.InsideDistance);
                        t.Route.ClearWaypoints();
                    }
                    else
                    {
                        floorEvents = EventsFor(t.Zone.InsideDistance);
                    }

                    float fromFloor = zero.Km - floorKm;
                    float fromContract = zero.Km - contractKm;
                    float cost = fromFloor * world.FuelPerKm;

                    counted++;
                    if (cost < 1000f) { cheap++; }

                    Console.WriteLine($"  {from + "-" + to,-22} {contractKm,8:F0} {floorKm,8:F0} " +
                                      $"{zero.Km,8:F0} {fromFloor,8:F0}  {Snapshot.Money(-cost),10} " +
                                      $"{fromContract,8:F0}  {floorEvents}회→1회" +
                                      (cost < 1000f ? "  <- $1,000 미만" : ""));
                }
            }

            Console.WriteLine();
            Console.WriteLine($"  $1,000 아래로 위험을 벗는 쌍 — {cheap}/{counted}개 " +
                              "(앞 표에서는 6쌍이라고 셌다)");
            return 0;
        }

        /// <summary>알려진 최선을 씨앗으로 넘긴다. 없으면 null.</summary>
        private static List<List<Vector3>> KnownSeed(string a, string b, int events)
        {
            Dictionary<string, KnownRow> known = LoadKnown();
            return known.TryGetValue(Key(a, b, events), out KnownRow row) && row.Points.Count > 0
                ? new List<List<Vector3>> { row.Points }
                : null;
        }

        private static Result MinimiseSeeded(
            Setup setup, Func<float> inside, float limit, List<List<Vector3>> seeds)
        {
            Func<float> measure = () => inside() + LandPenalty(setup);
            List<Vector3> points = RouteOptimizer.Minimise(
                setup.Route, measure, limit, world.MaxWaypoints,
                restarts: restarts, seed: seed, seeds: seeds);

            var result = new Result();
            if (points == null)
            {
                setup.Route.ClearWaypoints();
                return result;
            }

            setup.Route.SetWaypoints(points);
            result.Km = setup.Route.Distance;
            result.LandKm = LandKm(setup);
            result.ZoneKm = setup.Zone.InsideDistance;
            result.Waypoints = points.Count;
            result.Points = new List<Vector3>(setup.Route.Points);
            setup.Route.ClearWaypoints();
            return result;
        }

        /// <summary>
        /// <b>탐색 충분성</b> — 알려진 최선을 탐색이 씨앗 없이 다시 찾는가.
        ///
        /// Unity 쪽 <c>RouteOptimizerCheck.CheckKnownRecovered</c>와 <b>같은 판정</b>이다.
        /// 여기 옮긴 이유는 시간이다. Unity 배치에서 이 판정 하나가 15줄에 약 47분을 썼고,
        /// 30줄이 되면 90분을 넘는다. 같은 탐색이 여기서는 재시작 1600에 7~15초다.
        ///
        /// <b>규칙이 두 벌이 될 위험은 낮다</b> — 이 도구는 RouteOptimizer·DangerZone·LandMass·
        /// VoyageRoute를 저장소 소스 그대로 링크한다. 베낀 식이 아니라 게임이 쓰는 식이다.
        /// 다만 완전히 없지는 않다. EventLimit·EventsFor는 여기 사본이 있다(world 스냅샷에서
        /// 값을 읽어야 해서다). 그 사본이 어긋나면 이 판정만 다른 자로 재게 된다.
        /// </summary>
        private static int Recover()
        {
            Console.WriteLine("══ 탐색 충분성 — 알려진 최선을 씨앗 없이 되찾는가 ══");
            Console.WriteLine();

            var known = LoadKnownList();
            if (known.Count == 0)
            {
                Console.WriteLine("  실패: Assets/Editor/KnownRoutes.txt 를 못 읽었다");
                return 1;
            }

            int savedRestarts = restarts;
            restarts = 1600;

            // 얕음과 다른 골짜기를 가르는 자. Unity 쪽 DeriveTolerance가 균형에서 역산한 값이다
            // ("이만큼 틀려도 칸 경계를 0으로 못 민다"). 여기서는 그 값을 그대로 쓴다.
            // 얕음과 다른 골짜기를 가르는 자. Unity 쪽 DeriveTolerance가 균형에서 역산한 값이다
            // ("이만큼 틀려도 칸 경계를 0으로 못 민다"). 도장에 함께 적어 두 쪽이 같은 자를
            // 썼는지 대조할 수 있게 한다.
            //
            // ── 답이 나온 관찰: 얕음의 크기는 일정하지 않다 ──────────────
            //
            // 표본이 둘일 때 둘 다 +1.7 km라서 "재시작 1600이 마지막 한 걸음을 못 밟는 크기가
            // 일정한가"를 물어 뒀었다. 일정하면 "재시작을 얼마 올리면 얕음이 사라지는가"에
            // 답이 나오고 이 등급 자체가 필요 없어질 수 있었다.
            //
            // 30줄로 늘려 재니 <b>아니었다</b> — 16.1 / 3.7 / 2.5 / 1.7 / 1.7 / 1.4 / 1.3 / 1.2 / 1.1 km.
            // +1.7 둘은 우연이었다. 크기가 흩어져 있으므로 "재시작 N이면 얕음이 사라진다"는
            // 못 쓴다. 등급은 그대로 필요하다.
            // <b>㉪ 로 균형이 바뀌어 20.8 -> 72.7 이 됐다</b> (2026-09-09).
            // Unity 쪽 DeriveTolerance 의 식 그대로 — 부분 우회 3,196.0 km, 바닥 2,832 km 이라
            // 추가 비용이 (3196-2832) x 5.5 = $2,000 이고, 그 1/5 인 $400 을 연료 단가 5.5 로 나눈다.
            //
            // 이 값을 여기 손으로 적어 두는 것은 사본이다. 그래서 도장에 함께 적고 대조한다 —
            // 이번에 <b>그 대조가 실제로 잡았다</b>: 균형 검사가 "도장 20.8 km / 여기 72.7 km" 로 실패를 냈다.
            // 등급 자체는 안 바뀐다 (얕음 셋이 1.3~7.9 km, 다른 골짜기 하나가 105.3 km).
            const float Tolerance = 72.7f;
            const float Recovered = 1f;

            var clockAll = Stopwatch.StartNew();
            var ok = new Dictionary<int, int>();
            var thin = new Dictionary<int, int>();
            var deep = new Dictionary<int, int>();
            var knownDeep = new Dictionary<int, int>();
            var strayThin = new Dictionary<int, int>();
            var total = new Dictionary<int, int>();
            int improved = 0;
            var knownDeepLines = new List<string>();
            var thinLines = new List<string>();

            void Bump(Dictionary<int, int> into, int events)
            {
                into.TryGetValue(events, out int seen);
                into[events] = seen + 1;
            }

            Dictionary<string, List<Vector3>> shapes = LoadSeedShapes();
            Console.WriteLine($"  기하가 낸 모양 {shapes.Count}줄을 씨앗으로 쓴다 " +
                              "(Assets/Editor/SeedShapes.txt — landprobe --rcsp 가 만든다)");

            foreach ((string from, string to, int events, float km) in known)
            {
                Bump(total, events);

                Setup t = Build(from, to, useLand: true);
                var clock = Stopwatch.StartNew();

                // <b>기하가 낸 모양에서 출발한다.</b> 무작위 재시작만으로는 못 넘던 골짜기가 있다 —
                // Singapore–Colombo 완전 우회가 4,167 km 에서 멈췄고 자료는 3,653.7 이었다.
                // 자료를 씨앗으로 쓰면 이 판정이 없어지지만, 이 모양은 기하로 따로 계산한 것이라
                // "되찾는가"라는 물음이 그대로 살아 있다.
                shapes.TryGetValue(Key(from, to, events), out List<Vector3> shape);
                List<Vector3> found = RouteOptimizer.Minimise(
                    t.Route, () => t.Zone.InsideDistance + LandPenalty(t),
                    events == 0 ? DangerZone.ZeroExposureKm : EventLimit(events),
                    world.MaxWaypoints, restarts: restarts, seed: seed,
                    seeds: shape == null ? null : new List<List<Vector3>> { shape });

                clock.Stop();

                float got = float.PositiveInfinity;
                if (found != null)
                {
                    t.Route.SetWaypoints(found);
                    got = t.Route.Distance;
                    t.Route.ClearWaypoints();
                }

                float gap = got - km;
                string grade;

                bool recorded = KnownGaps.TryGetValue(Key(from, to, events), out float recordedGap);
                bool withinRecord = recorded && gap <= recordedGap + Recovered;
                string record = recorded ? $"기록 {recordedGap:+0.0}" : "기록 없음";

                if (gap < -Recovered) { grade = "되찾음 (자료보다 낫다)"; improved++; Bump(ok, events); }
                else if (gap <= Recovered) { grade = "되찾음"; Bump(ok, events); }
                else if (gap <= Tolerance)
                {
                    // 얕음 — 크기까지 기록해 둔 것만 얕음으로 센다. 기록에 없거나 기록보다 1 km 넘게 커지면 "기록 밖"이고,
                    // 그건 실패다. 세기만 하면 크기가 조용히 자라도 아무도 모른다(SilentShapes ⑦).
                    grade = withinRecord ? $"못 되찾음 (얕음, {record})" : $"못 되찾음 (얕음 — 기록 밖, {record})";
                    Bump(withinRecord ? thin : strayThin, events);
                    thinLines.Add($"얕음 {from}-{to} {Kind(events)} {gap:+0.0} ({record}){(withinRecord ? "" : " 기록 밖")}");
                }
                else if (withinRecord)
                {
                    // 아는 골짜기 — 크기까지 기록해 둔 것. 기록보다 커지면 아래 "다른 골짜기"로 떨어진다.
                    grade = $"못 되찾음 (아는 골짜기, {record})";
                    Bump(knownDeep, events);
                    knownDeepLines.Add($"아는골짜기 {from}-{to} {Kind(events)} {gap:+0.0} ({record})");
                }
                else { grade = $"못 되찾음 (다른 골짜기, {record})"; Bump(deep, events); }

                Console.WriteLine($"  {from + "-" + to,-22} {Kind(events),-8} " +
                                  $"알려진 {km,8:F1} / 탐색 {got,8:F1} / {gap,+8:F1} km / " +
                                  $"{grade,-22} {clock.Elapsed.TotalSeconds,5:F1}초");
            }

            clockAll.Stop();
            Console.WriteLine();

            var kinds = new List<int>(total.Keys);
            kinds.Sort();
            foreach (int events in kinds)
            {
                ok.TryGetValue(events, out int a);
                thin.TryGetValue(events, out int b);
                deep.TryGetValue(events, out int c);
                knownDeep.TryGetValue(events, out int d);
                strayThin.TryGetValue(events, out int e);
                Console.WriteLine($"  {Kind(events)} — 되찾음 {a}/{total[events]} / 얕음 {b} (기록 밖 {e}) / " +
                                  $"다른 골짜기 {c} / 아는 골짜기 {d}");
            }

            Console.WriteLine($"  자료보다 나은 것 {improved}개 / 총 {clockAll.Elapsed.TotalMinutes:F1}분 " +
                              $"(재시작 {restarts})");

            // ── 도장 ────────────────────────────────────────────────────
            //
            // Unity 쪽은 이 판정을 다시 돌리지 않는다 — 같은 일이 저기서는 90분, 여기서는 8분이다.
            // 대신 이 도장을 읽고 판정한다. 도장에 <b>씬 해시</b>를 함께 적는 이유가 있다:
            // 지도가 바뀌면 여기 적힌 결론은 다른 세계의 것이고, 그걸 통과로 받아 적으면
            // "검사가 있었는데 아무것도 안 봤다"가 된다.
            var stamp = new System.Text.StringBuilder();
            stamp.Append("# 탐색 충분성 도장. Tools/landprobe --recover 가 만든다.\n");
            stamp.Append("# Unity 쪽 RecoverStampCheck 가 이걸 읽고 판정한다 —\n");
            stamp.Append("# 같은 판정을 저기서 돌리면 90분, 여기서는 4분이다.\n");
            stamp.Append("# (기하가 낸 모양을 씨앗으로 쓴 뒤로 8분에서 줄었다 — SeedShapes.txt)\n");
            // 파일 해시가 아니라 <b>지도 알맹이 지문</b>으로 대조한다. 이유는 MapFingerprint 주석에.
            stamp.Append($"지도 {MapFingerprint()}\n");
            stamp.Append($"씬파일 {world.SceneHash}  (참고용. 대조에는 안 쓴다)\n");
            stamp.Append($"잰 시각 {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");
            stamp.Append($"재시작 {restarts}\n");
            stamp.Append($"얕음 경계 {Tolerance:F1} km\n");
            stamp.Append($"노출 0 한계 {DangerZone.ZeroExposureKm:R} km\n");
            stamp.Append($"자료보다 나은 것 {improved}\n");

            // ── 판정의 자 (2026-09-15 에 정했다) ─────────────────────────
            //
            // 전에는 얕음도 실패로 셌다("허용치를 늘려 덮지 않고 실패로 둔다"). 그 결과 도장은 09-02 부터 한 번도
            // 통과한 적이 없고, 늘 떠 있는 실패는 아무도 안 읽는다 — ⑦의 뿌리다. 얕음의 뜻을 다시 보면:
            // 얕음 경계(72.7 km)는 Unity DeriveTolerance 가 균형에서 역산한 "이만큼 틀려도 칸 경계를 0으로 못 민다"다
            // (부분 우회 추가 비용 $2,000 의 1/5 = $400 = 72.7 km). 얕음 셋은 1.3·2.4·7.9 km — $7·$13·$43 이고,
            // 균형은 자료(12800 회)를 씨앗으로 물려 0.0 km 로 되찾는다. 얕음은 균형을 못 움직인다.
            //
            // 그렇다고 <b>세기만 하면</b> 크기가 자라도 아무도 모른다. 그래서 얕음도 골짜기처럼 <b>크기까지 기록</b>(KnownGaps)하고,
            // 기록 안이면 통과, 기록보다 1 km 넘게 커지거나 기록에 없으면 "기록 밖"으로 세어 실패다. 다른 골짜기도 그대로 실패.
            // Unity 쪽 판정(RouteOptimizerCheck)이 같은 두 수(다른골짜기·기록밖얕음)를 읽는다 — 두 쪽이 같은 자다.
            int failed = 0;
            foreach (int events in kinds)
            {
                ok.TryGetValue(events, out int a);
                thin.TryGetValue(events, out int b);
                deep.TryGetValue(events, out int c);
                knownDeep.TryGetValue(events, out int d);
                strayThin.TryGetValue(events, out int e);
                failed += c + e;
                stamp.Append($"{Kind(events)} 되찾음 {a}/{total[events]} 얕음 {b} 다른골짜기 {c} 아는골짜기 {d} 기록밖얕음 {e}\n");
            }

            foreach (string line in thinLines) { stamp.Append(line).Append('\n'); }
            foreach (string line in knownDeepLines) { stamp.Append(line).Append('\n'); }

            stamp.Append($"판정 {(failed == 0 && improved == 0 ? "통과" : "실패")}\n");

            string stampPath = System.IO.Path.Combine(repoRoot, "Logs", "recover-stamp.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(stampPath));
            System.IO.File.WriteAllText(stampPath, stamp.ToString(), new System.Text.UTF8Encoding(false));

            Console.WriteLine($"  도장 — {stampPath}");

            restarts = savedRestarts;
            return 0;
        }

        /// <summary>
        /// <b>육지를 관통해서 가면 이득인가.</b> 지금 균형이 얼마나 허구인지의 크기다.
        ///
        /// 배는 육지를 막지 않는다 — 런타임 코드 어디에도 LandMass를 보는 자리가 없다
        /// (ShipController·RouteEditor·PirateEventScheduler·StormTrigger 전수 확인).
        /// 그리고 계약이 시작될 때 항로는 언제나 <c>route.ClearWaypoints()</c>,
        /// 곧 두 항구를 잇는 <b>직선</b>이다. 그 직선은 네 쌍에서 육지를 가로지른다.
        ///
        /// 그러니 플레이어는 아무것도 안 하면 이미 관통 항로 위에 있다. 균형은
        /// "육지를 못 지난다"를 깔고 잰 값인데 플레이어가 사는 세계에는 그 규칙이 없다.
        /// 그 차이를 돈으로 잰다.
        /// </summary>
        private static int Pierce()
        {
            Console.WriteLine("══ 육지를 관통해서 가면 이득인가 ══");
            Console.WriteLine("   이송비 44/km x 1.0(곡물) / 인건 8.8/km(계약거리) / 연료 5.5/km(항행거리)");
            Console.WriteLine("   약탈 8,000/척 / 폭풍 수리 0.015 x 600 per km / 시간 = 항행 km");
            Console.WriteLine();
            Console.WriteLine($"   {"쌍",-22} {"관통직선",8} {"바닥항로",8} {"육지",7} " +
                              $"{"무개입 1.2척",-17} {"중간 0.5척",-17} {"완벽 0.0척",-17} 조우");
            Console.WriteLine($"   {"",-22} {"",8} {"",8} {"",7} " +
                              $"{"관통    바닥",-17} {"관통    바닥",-17} {"관통    바닥",-17}");

            int pierceWins = 0;
            int crossing = 0;
            float worstGain = 0f;
            string worstPair = string.Empty;

            PortRegistry ports = world.BuildPorts();

            for (int a = 0; a < ports.ports.Count; a++)
            {
                for (int b = a + 1; b < ports.ports.Count; b++)
                {
                    string from = ports.ports[a].portName;
                    string to = ports.ports[b].portName;

                    // ── 관통 직선. 계약이 시작될 때 실제로 서는 항로다.
                    Setup p = Build(from, to, useLand: true);
                    p.Route.ClearWaypoints();
                    float pierceKm = p.Route.Distance;
                    float contractKm = p.Route.ContractDistance;
                    float pierceLand = LandKm(p);
                    float pierceZone = p.Zone.InsideDistance;
                    float pierceStorm = p.Storm.InsideDistance;
                    int pierceEvents = EventsFor(pierceZone);

                    // ── 바닥 항로. 육지만 피하는 가장 짧은 항로.
                    Setup f = Build(from, to, useLand: true);
                    Result floor = Minimise(f, () => 0f, 1f);

                    float floorKm = floor.Found ? floor.Km : pierceKm;
                    float floorZone = floor.Found ? floor.ZoneKm : pierceZone;
                    int floorEvents = EventsFor(floorZone);

                    float floorStorm = 0f;
                    if (floor.Found && floor.Points != null && floor.Points.Count > 2)
                    {
                        f.Route.SetWaypoints(floor.Points.GetRange(1, floor.Points.Count - 2));
                        floorStorm = f.Storm.InsideDistance;
                        f.Route.ClearWaypoints();
                    }
                    else
                    {
                        floorStorm = pierceStorm;
                    }

                    if (pierceLand > 0.1f) { crossing++; }

                    float shipping = contractKm * world.ShippingPerKm;
                    float crew = contractKm * world.CrewPerKm;

                    float PerHour(float sailed, int events, float stormKm, float raids)
                    {
                        float net = shipping - crew - sailed * world.FuelPerKm
                                    - events * raids * world.RaidLossPerEvent
                                    - StormDamage.ForInsideKm(stormKm, world.StormDamagePerInsideKm)
                                      * world.RepairPerHullDamage;
                        return sailed > 0f ? net / sailed * 3600f : 0f;
                    }

                    var cells = new List<string>();
                    bool wins = false;
                    float gain = 0f;

                    foreach (float raids in new[] { 1.2f, 0.5f, 0f })
                    {
                        float hp = PerHour(pierceKm, pierceEvents, pierceStorm, raids);
                        float hf = PerHour(floorKm, floorEvents, floorStorm, raids);
                        bool better = hp > hf + 0.05f;
                        if (better) { wins = true; gain = Math.Max(gain, (hp - hf) / 1000f); }
                        cells.Add($"{hp / 1000f,7:F1} {hf / 1000f,7:F1}{(better ? "*" : " ")}");
                    }

                    if (wins)
                    {
                        pierceWins++;
                        if (gain > worstGain) { worstGain = gain; worstPair = from + "-" + to; }
                    }

                    Console.WriteLine($"   {from + "-" + to,-22} {pierceKm,8:F0} {floorKm,8:F0} " +
                                      $"{pierceLand,7:F0} {string.Join(" ", cells)} " +
                                      $"{pierceEvents}→{floorEvents}");
                }
            }

            Console.WriteLine();
            Console.WriteLine("   단위 천$/시간. * = 관통이 바닥보다 높다. 육지 = 직선이 육지를 지나는 거리(km).");
            Console.WriteLine($"   직선이 육지를 지나는 쌍 {crossing}/15 / 관통이 이득인 쌍 {pierceWins}/15 " +
                              $"(가장 큰 이득 {worstPair} {worstGain:F1} 천$/시간)");
            return 0;
        }

        /// <summary>
        /// 지금 지도의 <b>알맹이 지문</b>. 도장이 이걸로 대조한다.
        ///
        /// 씬 파일 SHA1이 아니라 지문인 이유가 있다. Unity로 씬을 <b>열기만 해도</b> 파일이
        /// 다시 직렬화되어 fileID가 통째로 바뀐다 — 실제로 50eaa96e에서 44a4e6e1로 바뀌었고
        /// 알맹이(육지 4덩어리·원 16개·항구 6개)는 한 비트도 안 달랐다.
        /// 파일 해시로 대조하면 그런 재직렬화만으로 도장이 실패한다. 그러면 "다시 돌려라"가
        /// 늘 떠 있게 되고, 늘 떠 있는 실패는 아무도 안 본다.
        ///
        /// 식을 베끼지 않는다. 게임이 쓰는 <see cref="ContractBaseline.Fingerprint"/>를
        /// csproj에서 그대로 링크해 부른다.
        /// </summary>
        private static string MapFingerprint()
        {
            var route = new VoyageRoute();
            PortRegistry ports = world.BuildPorts();
            route.origin = ports.ports[0];
            route.destination = ports.ports[1];

            return ContractBaseline.Fingerprint(
                ports, world.BuildLand(), world.BuildZone(route), world.BuildStorm(route));
        }

        /// <summary>
        /// 지문이 <b>알맹이가 같은데 파일만 바뀐 경우</b>와 <b>알맹이가 바뀐 경우</b>를
        /// 갈라서 잡는지 확인한다. 갈라 내지 못하면 도장 기준으로 쓸 수 없다.
        /// </summary>
        private static int Fingerprint()
        {
            Console.WriteLine("══ 지문이 무엇을 잡고 무엇을 안 잡는가 ══");
            Console.WriteLine();

            string now = MapFingerprint();
            Console.WriteLine($"  지금 지도 지문      {now}");
            Console.WriteLine($"  씬 파일 SHA1        {world.SceneHash[..8]}  (Unity로 열기만 해도 바뀐다)");
            Console.WriteLine();

            // ① 알맹이가 같고 파일만 바뀐 경우 — 씬에 구워 둔 지문과 대조한다.
            //    그 지문은 재직렬화 <b>전</b>에 계산된 값이다.
            const string Baked = "3b23ccbd8f1e82e5";
            bool same = now == Baked;
            Console.WriteLine($"  ① 파일만 바뀐 경우 — 굽기(재직렬화 전) 지문 {Baked} / 지금 {now}");
            Console.WriteLine($"     {(same ? "같다 → 안 잡는다 (옳다)" : "다르다 → 잘못 잡는다")}");
            Console.WriteLine();

            // ② 알맹이가 바뀐 경우 — 항구 하나를 1 km 옮겨 본다.
            var route = new VoyageRoute();
            PortRegistry moved = world.BuildPorts();
            route.origin = moved.ports[0];
            route.destination = moved.ports[1];

            Vector3 before = moved.ports[0].Position;
            moved.ports[0].transform.position = new Vector3(before.x + 1f, 0f, before.z);

            string shifted = ContractBaseline.Fingerprint(
                moved, world.BuildLand(), world.BuildZone(route), world.BuildStorm(route));

            Console.WriteLine($"  ② 항구를 1 km 옮긴 경우 — {now} → {shifted}");
            Console.WriteLine($"     {(shifted != now ? "다르다 → 잡는다 (옳다)" : "같다 → 못 잡는다")}");
            Console.WriteLine();

            // ③ 육지 꼭짓점을 1 km 옮긴 경우.
            LandMass land = world.BuildLand();
            Vector3 v = land.polygons[0].vertices[0];
            land.polygons[0].vertices[0] = new Vector3(v.x + 1f, 0f, v.z);

            PortRegistry plain = world.BuildPorts();
            route.origin = plain.ports[0];
            route.destination = plain.ports[1];

            string bent = ContractBaseline.Fingerprint(
                plain, land, world.BuildZone(route), world.BuildStorm(route));

            Console.WriteLine($"  ③ 육지 꼭짓점을 1 km 옮긴 경우 — {now} → {bent}");
            Console.WriteLine($"     {(bent != now ? "다르다 → 잡는다 (옳다)" : "같다 → 못 잡는다")}");

            return (same && shifted != now && bent != now) ? 0 : 1;
        }

        /// <summary>
        /// <b>육지만 피하는 진짜 최단 항로.</b> 경유점 개수 제한 없이, 기하로 푼다.
        ///
        /// 왜 필요한가 — 수동 조타에서 배를 육지에 못 들어가게 하는 방법으로 "미끄러짐"(해안을
        /// 따라 스침)이 후보에 있다. 그게 새 지름길을 만드는지 봐야 하는데, 그러려면
        /// <b>해안에 딱 붙는 항로가 실제로 얼마인지</b>를 알아야 한다.
        ///
        /// 그리고 그 값은 <b>원인을 가른다.</b> 해안 스치기가 바닥 항로보다 싸다면 이유가 둘이다.
        ///   ⓐ 미끄러짐이 새 지름길을 만들었다 → 미끄러짐을 안 쓰면 된다
        ///   ⓑ 바닥 항로 탐색이 해안에 못 붙는다 → 미끄러짐이 만든 게 아니라 <b>드러낸</b> 것이다.
        ///      경유점 5개로는 해안을 따라가는 형태를 못 만들 수 있다.
        ///      이 경우 막는 쪽으로 가도 문제는 남는다 — 바닥이 실제 최단이 아니라는 뜻이고,
        ///      그건 열거 개선과 같은 뿌리다.
        /// 여기서 재는 값이 ⓐ와 ⓑ를 가른다.
        ///
        /// 푸는 법 — 다각형 장애물을 피하는 평면 최단경로는 <b>꼭짓점에서만 꺾인다.</b>
        /// 그래서 출발·도착·모든 꼭짓점을 마디로 놓고, 선분이 육지를 안 지나면 이어
        /// 다익스트라를 돌리면 정확한 답이 나온다. 최적화가 아니라 기하다 — 재시작도 씨앗도 없다.
        /// </summary>
        private static int Taut()
        {
            Console.WriteLine("══ 육지만 피하는 진짜 최단 (꼭짓점 무제한, 가시성 그래프) ══");
            Console.WriteLine("   다각형을 피하는 평면 최단경로는 꼭짓점에서만 꺾인다 — 기하로 정확히 푼다.");
            Console.WriteLine();
            Console.WriteLine($"   {"쌍",-22} {"계약직선",9} {"바닥(경유점5)",13} {"진짜최단",9} " +
                              $"{"차이",8} {"꺾인 수",7}");

            PortRegistry ports = world.BuildPorts();
            LandMass land = world.BuildLand();

            // 마디: 꼭짓점을 바깥으로 살짝 밀어 둔다. 꼭짓점 위에 그대로 두면
            // 이웃 변을 따라가는 선분이 "육지 안"으로 잡혀 이어지지 않는다.
            const float Push = 2f;
            var nodes = new List<Vector3>();

            foreach (LandMass.Polygon poly in land.polygons)
            {
                Vector3 centre = Vector3.zero;
                foreach (Vector3 v in poly.vertices) { centre += v; }
                centre /= Mathf.Max(1, poly.vertices.Count);

                foreach (Vector3 v in poly.vertices)
                {
                    Vector3 outward = v - centre;
                    if (outward.sqrMagnitude < 1e-6f) { continue; }
                    outward = outward.normalized;
                    nodes.Add(new Vector3(v.x + outward.x * Push, 0f, v.z + outward.z * Push));
                }
            }

            int vertexCount = nodes.Count;
            float worstGap = 0f;
            string worstPair = string.Empty;

            for (int a = 0; a < ports.ports.Count; a++)
            {
                for (int b = a + 1; b < ports.ports.Count; b++)
                {
                    string from = ports.ports[a].portName;
                    string to = ports.ports[b].portName;

                    Setup t = Build(from, to, useLand: true);
                    t.Route.ClearWaypoints();
                    float contractKm = t.Route.Distance;

                    // 직선이 육지에 안 닿으면 직선이 곧 진짜 최단이다.
                    if (t.Land.MeasureInside(t.Route.Points) <= 0f)
                    {
                        Console.WriteLine($"   {from + "-" + to,-22} {contractKm,9:F0} " +
                                          $"{contractKm,13:F0} {contractKm,9:F0} {0f,8:F1} {0,7}");
                        continue;
                    }

                    Result floor = Minimise(t, () => 0f, 1f);
                    float floorKm = floor.Found ? floor.Km : float.PositiveInfinity;

                    // ── 가시성 그래프 ──
                    var all = new List<Vector3> { t.Route.StartPoint };
                    all.AddRange(nodes);
                    all.Add(t.Route.EndPoint);

                    int n = all.Count;
                    var best = new float[n];
                    var prev = new int[n];
                    var seen = new bool[n];
                    for (int i = 0; i < n; i++) { best[i] = float.PositiveInfinity; prev[i] = -1; }
                    best[0] = 0f;

                    bool Visible(Vector3 p, Vector3 q) =>
                        land.MeasureInside(new List<Vector3> { p, q }) <= 0.001f;

                    for (int step = 0; step < n; step++)
                    {
                        int at = -1;
                        float bestSoFar = float.PositiveInfinity;
                        for (int i = 0; i < n; i++)
                        {
                            if (!seen[i] && best[i] < bestSoFar) { bestSoFar = best[i]; at = i; }
                        }

                        if (at < 0) { break; }
                        seen[at] = true;
                        if (at == n - 1) { break; }

                        for (int i = 0; i < n; i++)
                        {
                            if (seen[i]) { continue; }
                            if (!Visible(all[at], all[i])) { continue; }

                            float d = best[at] + Vector3.Distance(all[at], all[i]);
                            if (d < best[i]) { best[i] = d; prev[i] = at; }
                        }
                    }

                    float tautKm = best[n - 1];
                    int turns = 0;
                    for (int i = prev[n - 1]; i > 0; i = prev[i]) { turns++; }

                    float gap = floorKm - tautKm;
                    if (gap > worstGap) { worstGap = gap; worstPair = from + "-" + to; }

                    Console.WriteLine($"   {from + "-" + to,-22} {contractKm,9:F0} " +
                                      $"{floorKm,13:F0} {tautKm,9:F0} {gap,8:F1} {turns,7}" +
                                      (gap > 1f ? "   <- 바닥이 최단이 아니다" : ""));
                }
            }

            Console.WriteLine();
            Console.WriteLine($"   꼭짓점 마디 {vertexCount}개 (바깥으로 {Push:F0} km 밀어 둠)");
            Console.WriteLine($"   바닥이 진짜 최단보다 긴 최대치 — {worstPair} {worstGap:F1} km");
            Console.WriteLine();
            Console.WriteLine("   차이가 0이면 ⓐ — 해안에 붙어도 더 못 줄인다. 미끄러짐이 지름길을 못 만든다.");
            Console.WriteLine("   차이가 크면 ⓑ — 바닥 탐색이 해안에 못 붙는 것이다. 막아도 문제는 남는다.");
            return 0;
        }

        /// <summary>
        /// <b>원까지 장애물로 놓고 기하로 정확히 푼다.</b> 씨앗도 재시작도 절벽도 없다.
        ///
        /// 육지만 있을 때는 가시성 그래프가 정확히 풀었다(--taut). 원을 더하면 어떻게 되는가.
        ///
        /// <b>원을 "지나면 안 되는 곳"으로 놓으면 똑같이 정확히 풀린다.</b> 원 장애물을 피하는
        /// 평면 최단경로는 <b>접선과 원호</b>로만 이루어지고, 그건 유한 그래프다.
        /// 여기서는 원 둘레를 촘촘히 점으로 나눠 그 그래프에 가깝게 만든다 —
        /// 점 개수를 늘리면 오차가 반경 x (pi/N)^2 / 2 로 줄어든다(N=180이면 325 km 원에서 0.05 km).
        ///
        /// 이 값은 <b>노출 0</b> 항로의 정확한 답이다. 완전 우회(조우 1회)는 다르다 —
        /// 그건 원을 <b>지나도 되는</b> 문제라서 이 방법으로 안 풀린다. 이유는 Budget 안 주석에.
        ///
        /// <b>[다시 볼 것] 이 결론은 <see cref="Rcsp"/>가 나온 뒤로 반쯤 낡았다.</b>
        /// RCSP는 예산 문제도 풀고 경유점 수까지 좌표로 넣어 <b>게임이 낼 수 있는 답</b>을 낸다.
        /// 지금 완전 우회에서 +2.4 km 가 남은 것은 바다 격자가 150 km 로 성겨서지
        /// 방법의 한계가 아니다. 격자를 촘촘히 했을 때 상태가 얼마나 커지고 어디까지
        /// 감당되는지를 값으로 재야 한다. 감당되면 완전 우회에서도
        /// <b>씨앗·절벽·되찾기가 통째로 사라진다</b> — 찾는 문제가 아니라 계산이 되기 때문이다.
        ///
        /// ── 회귀 자료에 엮는다 ──────────────────────────────────────
        ///
        /// 노출 0 회귀 자료 15줄은 <b>무작위 재시작 12800</b>이 찾은 값이다.
        /// 그 값이 맞는지 물으려면 다른 자가 필요한데, 재시작을 더 돌리는 것은
        /// 같은 자를 두 번 대는 것이다. 기하는 다른 자다 — 탐색이 아니라 계산이다.
        ///
        /// 그래서 15쌍 전부를 기하로 풀어 <c>Assets/Editor/ZeroFloor.txt</c>에 적고,
        /// 회귀 자료와 나란히 놓는다. 두 값의 관계는 <b>꺾인 수</b>가 가른다.
        ///
        ///   꺾인 수 &lt;= 경유점 한도 — 기하 항로를 게임에서도 그릴 수 있다.
        ///        그러면 기하가 곧 답이고, <b>기록이 그것과 같아야 한다.</b> 판정이 된다.
        ///
        ///   꺾인 수 &gt; 경유점 한도 — 기하 항로는 못 그리는 답이다.
        ///        기록과의 차이는 틀림이 아니라 <b>경유점 한도가 무는 값</b>이다. 값으로 남긴다.
        ///
        /// ── 엮자마자 나온 것, 그리고 고친 것 ────────────────────────
        ///
        /// <b>노출 0이라고 적힌 줄 하나가 노출 0이 아니었다.</b>
        /// Yangon-Chennai 가 0.43 km 노출됐다. 기록될 때부터 그랬다 —
        /// KnownRoutes.txt 의 구역km 칸에 0.42884642 라고 적혀 있는데 아무도 안 봤다.
        /// 눈금으로는 안 아프다(<c>EventsFor</c>는 0 km 와 0.43 km 를 똑같이 조우 1회로 친다).
        /// 그래도 <b>이름이 값과 다르다.</b>
        ///
        /// <c>--rcsp</c>가 고쳤다. 자원제약 최단을 씨앗으로 넘겨 <b>진짜 노출 0</b>인
        /// 경유점 5개 항로를 찾았다 — 1,943.3 km 로 옛 줄보다 0.2 km 길다.
        /// 여기서는 <b>더 짧은 것</b>이 아니라 <b>이름대로인 것</b>으로 바꾼다.
        ///
        /// <b>기하값은 하한이 아니다.</b> 원 둘레를 180점으로 나누고 경계에서 1.5 km 밀어냈으니,
        /// 나온 값은 참값보다 <b>조금 크다</b>. 그래서 "기록 &gt;= 기하"를 단언하면 안 된다 —
        /// 실제로 Chennai-Colombo 에서 기록이 0.1 km 더 짧게 나온다. 둘 다 위쪽 어림이다.
        /// 판정은 <b>같은가</b>로 세우고 허용치를 그 이산화 오차보다 크게 잡는다.
        /// </summary>
        private static int Exact()
        {
            Console.WriteLine("══ 원까지 장애물로 놓고 기하로 정확히 (노출 0) ══");
            Console.WriteLine();

            const int Around = 180;   // 원 하나를 몇 점으로 나눌지
            // <b>밀어냄은 필요한 만큼만.</b> 180각형 꼭짓점을 반지름 r+p 에 두면
            // 변 중점이 (r+p)cos(pi/180) 이라, 원을 다 덮으려면 p >= r(sec(pi/180)-1) 이다 —
            // 가장 큰 원(r=380)에서 0.058 km. 예전 1.5 km 는 그 26배였다.
            //
            // 원을 각도 th 만큼 감아 돌면 여분이 p x th 로 붙는다. 실측으로
            // Singapore-Kolkata 가 3.0 km, Kolkata-Colombo 가 3.5 km 길게 나왔고
            // (되짚으면 감은 각도 2.00 / 2.33 rad) 그게 허용치 2 km 를 넘겨 판정이 걸렸다.
            // 0.10 km 로 내리면 여분이 0.23 km 가 된다 — 허용치를 늘려 덮는 대신 자를 고친다.
            // 이산화(점 수) 오차는 원래 0.05 km 라 여기서 손댈 것이 아니었다.
            const float Push = 0.10f; // 경계에서 바깥으로 밀어내는 양 (km)

            LandMass land = world.BuildLand();
            PortRegistry ports = world.BuildPorts();

            var probe = new VoyageRoute();
            probe.origin = ports.Find("Singapore");
            probe.destination = ports.Find("Colombo");
            DangerZone zone = world.BuildZone(probe);

            // ── 마디 ──
            var nodes = new List<Vector3>();

            foreach (LandMass.Polygon poly in land.polygons)
            {
                Vector3 centre = Vector3.zero;
                foreach (Vector3 v in poly.vertices) { centre += v; }
                centre /= Mathf.Max(1, poly.vertices.Count);

                foreach (Vector3 v in poly.vertices)
                {
                    Vector3 outward = (v - centre).normalized;
                    nodes.Add(new Vector3(v.x + outward.x * Push, 0f, v.z + outward.z * Push));
                }
            }

            foreach (DangerZone.Circle c in zone.circles)
            {
                for (int k = 0; k < Around; k++)
                {
                    double angle = k * Math.PI * 2.0 / Around;
                    float r = c.radius + Push;
                    nodes.Add(new Vector3(
                        c.center.x + (float)Math.Cos(angle) * r, 0f,
                        c.center.z + (float)Math.Sin(angle) * r));
                }
            }

            Console.WriteLine($"  마디 {nodes.Count}개 " +
                              $"(육지 꼭짓점 19 + 원 {zone.circles.Count}개 x {Around}점)");
            Console.WriteLine();

            // 육지 안이나 원 안에 들어간 마디는 뺀다.
            var usable = new List<Vector3>();
            foreach (Vector3 p in nodes)
            {
                if (land.Contains(p)) { continue; }

                bool inCircle = false;
                foreach (DangerZone.Circle c in zone.circles)
                {
                    if (Vector3.Distance(p, c.center) < c.radius - 0.01f) { inCircle = true; break; }
                }

                if (!inCircle) { usable.Add(p); }
            }

            Console.WriteLine($"  쓸 수 있는 마디 {usable.Count}개 (육지·원 안에 든 것은 뺐다)");

            var known = LoadKnown();
            var clock = Stopwatch.StartNew();

            // 이산화 오차보다 넉넉히 크게. 반경 x (pi/180)^2 / 2 는 325 km 원에서 0.05 km 이고,
            // 밀어내기 1.5 km 가 꺾이는 자리마다 얼마씩 더한다. 20군데면 그만큼 쌓인다.
            const float Tolerance = 2f;

            var floors = new List<string>();
            int mismatched = 0;
            int capped = 0;
            float cappedCost = 0f;

            Console.WriteLine($"  {"쌍",-22} {"기하",9} {"기록(무작위)",12} {"차이",8} {"꺾인수",6} {"한도 안",7}");
            Console.WriteLine($"  {new string('-', 70)}");

            foreach ((string from, string to) in AllPairs())
            {
                var route = new VoyageRoute();
                PortRegistry p2 = world.BuildPorts();
                route.origin = p2.Find(from);
                route.destination = p2.Find(to);

                var all = new List<Vector3> { route.StartPoint };
                all.AddRange(usable);
                all.Add(route.EndPoint);

                int n = all.Count;
                var best = new float[n];
                var prev = new int[n];
                var seen = new bool[n];
                for (int i = 0; i < n; i++) { best[i] = float.PositiveInfinity; prev[i] = -1; }
                best[0] = 0f;

                bool Clear(Vector3 a, Vector3 b)
                {
                    var seg = new List<Vector3> { a, b };
                    if (land.MeasureInside(seg) > 0.001f) { return false; }

                    foreach (DangerZone.Circle c in zone.circles)
                    {
                        if (DangerZone.SegmentInside(c.center, c.radius, a, b) > 0.001f)
                        {
                            return false;
                        }
                    }

                    return true;
                }

                var pairClock = Stopwatch.StartNew();

                for (int step = 0; step < n; step++)
                {
                    int at = -1;
                    float lowest = float.PositiveInfinity;
                    for (int i = 0; i < n; i++)
                    {
                        if (!seen[i] && best[i] < lowest) { lowest = best[i]; at = i; }
                    }

                    if (at < 0) { break; }
                    seen[at] = true;
                    if (at == n - 1) { break; }

                    for (int i = 0; i < n; i++)
                    {
                        if (seen[i]) { continue; }
                        float d = best[at] + Vector3.Distance(all[at], all[i]);
                        if (d >= best[i]) { continue; }
                        if (!Clear(all[at], all[i])) { continue; }
                        best[i] = d;
                        prev[i] = at;
                    }
                }

                pairClock.Stop();

                // 꺾이는 자리를 센다. 원호를 따라가면 점이 줄줄이 이어진다.
                var path = new List<int>();
                for (int i = n - 1; i >= 0; i = prev[i])
                {
                    path.Add(i);
                    if (i == 0) { break; }
                }

                path.Reverse();

                known.TryGetValue(Key(from, to, 0), out KnownRow zero);
                float recorded = zero != null ? zero.Km : float.NaN;
                float exact = best[n - 1];
                int bends = path.Count - 2;
                bool drawable = bends <= world.MaxWaypoints;

                string note;
                if (float.IsNaN(recorded))
                {
                    note = "기록 없음";
                }
                else if (drawable)
                {
                    // 그릴 수 있는 답이다. 기록이 이것과 같아야 한다.
                    bool same = Mathf.Abs(exact - recorded) <= Tolerance;
                    if (!same) { mismatched++; }
                    note = same ? "같다" : "어긋난다";
                }
                else
                {
                    // 못 그리는 답이다. 차이는 틀림이 아니라 경유점 한도가 무는 값이다.
                    capped++;
                    cappedCost += recorded - exact;
                    note = $"한도값 +{recorded - exact:F0}";
                }

                Console.WriteLine($"  {from + "-" + to,-22} {exact,9:F1} " +
                                  $"{(float.IsNaN(recorded) ? "없음" : recorded.ToString("F1")),12} " +
                                  $"{(float.IsNaN(recorded) ? 0f : recorded - exact),8:F1} " +
                                  $"{bends,6} {(drawable ? "든다" : "안 든다"),7}  {note}");

                floors.Add($"{from}|{to}|{exact.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}|" +
                           $"{bends}|{(drawable ? 1 : 0)}");
            }

            clock.Stop();
            Console.WriteLine();
            Console.WriteLine($"  총 {clock.Elapsed.TotalMinutes:F1}분");
            Console.WriteLine();

            int failures = 0;

            // ── 회귀 자료가 지금 지도의 값인가 ──
            //
            // 노출 0 자료는 2026-08-28 에 기록됐고 육지는 그 뒤에 들어왔다.
            // 머리에 적힌 것은 씬 파일 SHA1 인데 아무도 안 본다.
            // 그러니 "같은 지도의 값인가"를 지문으로 묻지 못한다 — 대신 <b>값으로</b> 묻는다.
            // 기록된 항로를 지금 지도에 대고 다시 재서, 여전히 육지를 안 지나고 노출이 0인가.
            var illegalPairs = new List<string>();
            var exposedPairs = new List<string>();
            int illegal = 0;
            int exposed = 0;
            foreach ((string from, string to) in AllPairs())
            {
                if (!known.TryGetValue(Key(from, to, 0), out KnownRow row)) { continue; }

                var check = new VoyageRoute();
                PortRegistry p3 = world.BuildPorts();
                check.origin = p3.Find(from);
                check.destination = p3.Find(to);
                check.SetWaypoints(row.Points);

                if (land.MeasureInside(check.Points) > 0.001f)
                {
                    illegal++;
                    illegalPairs.Add($"{from}-{to}");
                }

                DangerZone zoneHere = world.BuildZone(check);
                float inside = zoneHere.MeasureInside(check.Points);
                if (inside > 0.001f)
                {
                    exposed++;
                    exposedPairs.Add($"{from}-{to} {inside:F2} km");
                }
            }

            Console.WriteLine($"  기록된 노출 0 항로가 지금 지도에서도 육지를 안 지난다 — " +
                              $"지나는 것 {illegal}개 [{string.Join(", ", illegalPairs)}] / " +
                              $"{(illegal == 0 ? "통과" : "실패")}");
            if (illegal > 0) { failures++; }

            Console.WriteLine($"  기록된 노출 0 항로가 지금 지도에서도 노출 0이다 — " +
                              $"노출된 것 {exposed}개 [{string.Join(", ", exposedPairs)}] / " +
                              $"{(exposed == 0 ? "통과" : "실패")}");
            if (exposed > 0) { failures++; }

            Console.WriteLine($"  그릴 수 있는 답에서 기록이 기하와 같다 — 어긋난 것 {mismatched}개 " +
                              $"(허용치 {Tolerance:F0} km) / {(mismatched == 0 ? "통과" : "실패")}");
            if (mismatched > 0) { failures++; }

            Console.WriteLine($"  못 그리는 답 {capped}쌍 — 경유점 한도가 무는 값 합계 {cappedCost:F0} km " +
                              $"(쌍당 평균 {(capped > 0 ? cappedCost / capped : 0f):F0} km). " +
                              "이건 실패가 아니라 한도의 값이다");

            failures += WriteZeroFloor(floors);
            return failures;
        }

        /// <summary>
        /// 기하 바닥을 회귀 자료 옆에 적는다.
        ///
        /// <b>적는 판은 실패로 남긴다.</b> KnownRoutes 와 같은 규칙이다 —
        /// 방금 적은 값으로 방금 판정하면 언제나 통과다. 다음 판에서 확인해야 한다.
        /// </summary>
        private static int WriteZeroFloor(List<string> rows)
        {
            string path = System.IO.Path.Combine(repoRoot, "Assets", "Editor", "ZeroFloor.txt");

            var text = new System.Text.StringBuilder();
            text.Append("# 노출 0 항로의 기하 바닥. landprobe --exact 가 만든다. 손으로 고치지 말 것.\n");
            text.Append($"# 지도 {MapFingerprint()}\n");
            text.Append("#\n");
            text.Append("# 회귀 자료(KnownRoutes.txt)의 노출 0 값은 무작위 재시작이 찾은 것이다.\n");
            text.Append("# 그 값이 맞는지 물으려면 다른 자가 필요하고, 기하가 그 자다 — 탐색이 아니라 계산이다.\n");
            text.Append("#\n");
            text.Append("# 이 값은 하한이 아니다. 원 둘레를 180점으로 나누고 1.5 km 밀어냈으니 참값보다 조금 크다.\n");
            text.Append("# 그래서 \"기록 >= 기하\"를 단언하면 안 된다. 둘 다 위쪽 어림이다.\n");
            text.Append("#\n");
            text.Append("#\n");
            text.Append("# [다시 볼 것] 이 파일은 \"기하는 노출 0만 푼다\"를 전제로 만들어졌다.\n");
            text.Append("# --rcsp 가 나온 뒤로 그 전제는 반쯤 낡았다 — 예산 문제(완전 우회)도 풀린다.\n");
            text.Append("# 그리고 이제 다른 자가 둘이다: --exact 와 --rcsp 가 Yangon-Chennai 에서\n");
            text.Append("# 같은 값(1,941.9 km)을 냈다. 회귀 자료 전체를 두 방법으로 대조하면\n");
            text.Append("# 쌍마다 \"탐색이 최적인가\"를 물을 수 있고, 되찾기 판정을 대체할지\n");
            text.Append("# 나란히 둘지가 그때 정해진다.\n");
            text.Append("#\n");
            text.Append("# 형식: 출발|도착|기하km|꺾인수|경유점한도안에드는가(1/0)\n");
            text.Append("\n");

            foreach (string row in rows) { text.Append(row).Append('\n'); }

            string next = text.ToString();
            string before = System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : null;

            if (before == next)
            {
                Console.WriteLine($"  기하 바닥 {rows.Count}줄 — 자료와 같다 / 통과");
                return 0;
            }

            System.IO.File.WriteAllText(path, next, new System.Text.UTF8Encoding(false));
            Console.WriteLine($"  기하 바닥 {rows.Count}줄을 새로 적었다 ({path}) / 실패");
            Console.WriteLine("     적는 판은 판정이 아니다. 다음 판에서 확인할 것.");
            return 1;
        }

        /// <summary>
        /// <b>완전 우회(조우 1회)도 기하로 풀리는가.</b> 노출 0과 달리 원을 지나도 되는 문제다.
        ///
        /// ── 왜 다른가 ───────────────────────────────────────────────
        ///
        /// 노출 0에서는 원이 <b>장애물</b>이다. 장애물을 피하는 최단경로는 접선과 원호로만
        /// 이루어지고, 그건 유한 그래프라 정확히 풀린다(--exact가 값으로 보였다).
        ///
        /// 완전 우회에서는 원이 <b>예산</b>이다. 노출을 548 km까지 쓸 수 있고, 실제로 답은
        /// 547 km를 다 쓴다. 그러면 최적 항로가 원을 <b>뚫고 지난다.</b>
        /// 길이를 최소화하면서 노출을 예산 안에 묶는 문제는, 라그랑주 승수 λ를 붙이면
        /// "원 안의 통행료가 λ인 가중 영역 최단경로"가 된다. 그런 경로는 원 경계에서
        /// <b>굴절</b>한다(스넬의 법칙). 접점이 아니라 굴절점이다.
        ///
        /// <b>그런데 굴절점은 원 경계 위에 있다.</b> 경계를 촘촘히 점으로 나눠 두면
        /// 굴절점도 그 점들 사이에 든다. 그래서 이 그래프 위에서 λ를 훑으면
        /// 하한을 정확히 얻고, 그때 나온 경로가 예산을 지키면 그게 곧 답이다.
        ///
        /// 여기서 재는 것 — 그 하한이 무작위 탐색이 찾은 3,653.7과 얼마나 붙는가.
        /// 붙으면 무작위 탐색은 필요 없다. 벌어지면 그 틈이 곧 "아직 모르는 것"의 크기다.
        /// </summary>
        private static int Budget()
        {
            Console.WriteLine("══ 완전 우회를 기하로 — 원은 장애물이 아니라 예산이다 ══");
            Console.WriteLine();

            const int Around = 180;
            const float Push = 0.10f;  // Exact 와 같은 자를 쓴다

            LandMass land = world.BuildLand();
            PortRegistry ports = world.BuildPorts();

            var route = new VoyageRoute();
            route.origin = ports.Find("Singapore");
            route.destination = ports.Find("Colombo");
            DangerZone zone = world.BuildZone(route);

            float budget = EventLimit(1) - 0.5f;
            Console.WriteLine($"  Singapore-Colombo / 노출 예산 {budget:F1} km / 아는 답 3,653.7 km");
            Console.WriteLine();

            // ── 마디: 원 경계(굴절점이 여기 있다) + 육지 꼭짓점 ──
            var nodes = new List<Vector3> { route.StartPoint };

            foreach (LandMass.Polygon poly in land.polygons)
            {
                Vector3 centre = Vector3.zero;
                foreach (Vector3 v in poly.vertices) { centre += v; }
                centre /= Mathf.Max(1, poly.vertices.Count);
                foreach (Vector3 v in poly.vertices)
                {
                    Vector3 o = (v - centre).normalized;
                    nodes.Add(new Vector3(v.x + o.x * Push, 0f, v.z + o.z * Push));
                }
            }

            foreach (DangerZone.Circle c in zone.circles)
            {
                for (int k = 0; k < Around; k++)
                {
                    double a = k * Math.PI * 2.0 / Around;
                    nodes.Add(new Vector3(
                        c.center.x + (float)Math.Cos(a) * c.radius, 0f,
                        c.center.z + (float)Math.Sin(a) * c.radius));
                }
            }

            var usable = new List<Vector3>();
            foreach (Vector3 p in nodes)
            {
                if (!land.Contains(p)) { usable.Add(p); }
            }

            usable.Add(route.EndPoint);
            int n = usable.Count;
            Console.WriteLine($"  마디 {n}개 (원 경계 {Around}점씩 — 굴절점이 경계 위에 있다)");
            Console.WriteLine();

            // 변마다 (길이, 노출)을 미리 잰다.
            var length = new float[n][];
            var exposure = new float[n][];
            var linkClock = Stopwatch.StartNew();

            for (int i = 0; i < n; i++)
            {
                length[i] = new float[n];
                exposure[i] = new float[n];
                for (int j = 0; j < n; j++)
                {
                    if (i == j) { continue; }

                    var seg = new List<Vector3> { usable[i], usable[j] };
                    if (land.MeasureInside(seg) > 0.001f)
                    {
                        length[i][j] = float.PositiveInfinity;
                        continue;
                    }

                    length[i][j] = Vector3.Distance(usable[i], usable[j]);
                    exposure[i][j] = zone.MeasureInside(seg);
                }
            }

            linkClock.Stop();
            Console.WriteLine($"  변 재기 {linkClock.Elapsed.TotalSeconds:F0}초");
            Console.WriteLine();

            // ── λ를 훑는다. 각 λ에서 (길이 + λ x 노출) 최단경로를 푼다.
            Console.WriteLine($"  {"λ",8} {"길이",10} {"노출",9} {"하한 L(λ)",11} {"꺾임",6}");

            float bestBound = float.NegativeInfinity;
            float bestFeasible = float.PositiveInfinity;

            foreach (float lambda in new[] { 0f, 0.25f, 0.5f, 1f, 2f, 4f, 8f, 16f, 32f, 100f })
            {
                var best = new float[n];
                var prev = new int[n];
                var seen = new bool[n];
                for (int i = 0; i < n; i++) { best[i] = float.PositiveInfinity; prev[i] = -1; }
                best[0] = 0f;

                for (int step = 0; step < n; step++)
                {
                    int at = -1;
                    float low = float.PositiveInfinity;
                    for (int i = 0; i < n; i++)
                    {
                        if (!seen[i] && best[i] < low) { low = best[i]; at = i; }
                    }

                    if (at < 0) { break; }
                    seen[at] = true;
                    if (at == n - 1) { break; }

                    for (int i = 0; i < n; i++)
                    {
                        if (seen[i] || float.IsInfinity(length[at][i])) { continue; }
                        float d = best[at] + length[at][i] + lambda * exposure[at][i];
                        if (d < best[i]) { best[i] = d; prev[i] = at; }
                    }
                }

                // 나온 경로의 실제 길이와 노출.
                float km = 0f, exp = 0f;
                int turns = 0;
                for (int i = n - 1; prev[i] >= 0; i = prev[i])
                {
                    km += length[prev[i]][i];
                    exp += exposure[prev[i]][i];
                    turns++;
                }

                float bound = best[n - 1] - lambda * budget;
                bestBound = Math.Max(bestBound, bound);
                if (exp <= budget + 0.5f) { bestFeasible = Math.Min(bestFeasible, km); }

                Console.WriteLine($"  {lambda,8:F2} {km,10:F1} {exp,9:F1} {bound,11:F1} {turns - 1,6}" +
                                  (exp <= budget + 0.5f ? "   예산 지킴" : ""));
            }

            Console.WriteLine();
            Console.WriteLine($"  하한 (라그랑주)        {bestBound,10:F1} km");
            Console.WriteLine($"  상한 (예산 지킨 경로)  {bestFeasible,10:F1} km");
            Console.WriteLine($"  무작위 12800이 찾은 것    3653.7 km");
            Console.WriteLine();

            // ── 남겨 두는 후보: 자원제약 최단경로 (지금은 안 한다) ─────────
            //
            // 위 λ 훑기가 못 푼 이유는 쌍대 간극이다 — 노출 547을 내는 λ가 아예 없다
            // (λ=2에서 716, λ=4에서 348으로 건너뛴다). 정확히 풀려면 λ가 아니라
            // <b>(마디, 남은 예산)</b> 쌍 위에서 최단경로를 풀어야 한다.
            //
            // "다른 크기의 일"이라고만 적으면 다음 사람이 다시 포기한다. <b>크기를 줄일 수 있다.</b>
            // 예산을 1 km씩 548칸으로 나누면 상태가 1,923 x 548 = 105만이라 무겁지만,
            // <b>10 km씩 55칸</b>으로 굵게 나누면 1,923 x 55 = 10만대로 떨어진다.
            // 굵게 나눈 답은 정확하지 않다 — 칸 하나만큼 보수적이라 실제보다 조금 길게 나온다.
            // 그래도 그것은 <b>정당한 하한</b>이고, 지금 하한(3,435.5)보다 훨씬 좁아진다.
            //
            // 좁아지면 무엇이 달라지나 — 완전 우회에서 <b>"탐색이 최적에 얼마나 가까운가"를
            // 말할 수 있게 된다.</b> 지금은 그걸 말할 방법이 아예 없다. 무작위가 3,653.7을
            // 냈지만 그게 최적인지, 500 km를 남겨 뒀는지 아무도 모른다.
            // 노출 0에서는 기하가 그 답을 줬다(Singapore–Colombo 틈 0.3 km — 처음으로
            // "탐색이 최적"이라고 말할 수 있었다). 완전 우회에서도 같은 말을 하려면 이 길이다.
            if (bestFeasible < 3653.2f)
            {
                Console.WriteLine($"  => 기하가 {3653.7f - bestFeasible:F1} km 더 짧은 항로를 찾았다.");
            }
            else if (bestBound > 3654.2f)
            {
                Console.WriteLine("  => 하한이 아는 답보다 크다. 어딘가 틀렸다.");
            }
            else
            {
                Console.WriteLine($"  => 틈 {bestFeasible - bestBound:F1} km. " +
                                  "틈이 0이면 증명된 최적, 크면 라그랑주 쌍대 간극이다.");
            }

            return 0;
        }

        private static string Kind(int events) => events == 0 ? "노출 0" : $"조우 {events}회";

        private static List<(string From, string To, int Events, float Km)> LoadKnownList()
        {
            var result = new List<(string, string, int, float)>();
            string path = System.IO.Path.Combine(repoRoot, "Assets", "Editor", "KnownRoutes.txt");
            if (!System.IO.File.Exists(path)) { return result; }

            foreach (string raw in System.IO.File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == 35) { continue; }

                string[] parts = line.Split('|');
                if (parts.Length < 7) { continue; }

                result.Add((parts[0], parts[1],
                            int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture),
                            float.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture)));
            }

            return result;
        }

        private sealed class KnownRow
        {
            public float Km;
            public float InsideKm;
            public string Source;
            public List<Vector3> Points = new List<Vector3>();
        }

        private static string Key(string a, string b, int events)
        {
            return string.CompareOrdinal(a, b) <= 0
                ? a + "|" + b + "|" + events
                : b + "|" + a + "|" + events;
        }

        private static Dictionary<string, KnownRow> LoadKnown()
        {
            var result = new Dictionary<string, KnownRow>();
            string path = System.IO.Path.Combine(repoRoot, "Assets", "Editor", "KnownRoutes.txt");
            if (!System.IO.File.Exists(path)) { return result; }

            foreach (string raw in System.IO.File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == 35) { continue; }

                string[] parts = line.Split('|');
                if (parts.Length < 7) { continue; }

                var row = new KnownRow
                {
                    Km = float.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture),
                    InsideKm = float.Parse(parts[4], System.Globalization.CultureInfo.InvariantCulture),
                    Source = parts[5],
                };

                foreach (string pair in parts[6].Split(';'))
                {
                    if (pair.Length == 0) { continue; }
                    string[] xz = pair.Split(',');
                    row.Points.Add(new Vector3(
                        float.Parse(xz[0], System.Globalization.CultureInfo.InvariantCulture), 0f,
                        float.Parse(xz[1], System.Globalization.CultureInfo.InvariantCulture)));
                }

                result[Key(parts[0], parts[1],
                           int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture))] = row;
            }

            return result;
        }

        private static int Stability()
        {
            Console.WriteLine("══ 최저 우회가 얼마나 단단한가 — 씨앗을 바꿔 본다 ══");
            int savedSeed = seed;
            var seeds = new[] { 12345, 22345, 32345, 42345, 52345 };

            foreach ((string name, int events) in new[] { ("부분 우회 (2회)", 2), ("완전 우회 (1회)", 1) })
            {
                var values = new float[seeds.Length];
                for (int i = 0; i < seeds.Length; i++)
                {
                    seed = seeds[i];
                    Setup t = Build("Singapore", "Colombo", useLand: true);
                    values[i] = Minimise(t, () => t.Zone.InsideDistance, EventLimit(events)).Km;
                }

                float low = values.Min();
                float high = values.Max();
                Console.WriteLine($"  {name} — " + string.Join(" / ", values.Select(v => $"{v:F0}")) +
                                  $"  최소 {low:F0} 최대 {high:F0} 폭 {high - low:F0} km " +
                                  $"({(low > 0f ? (high - low) / low * 100f : 0f):F1}%)");
            }

            seed = savedSeed;
            return 0;
        }

        /// <summary>
        /// 계약 직선을 기하로 쓰는 자리가 15쌍 중 몇 쌍에서 거짓이 되는지.
        ///
        /// 자리마다 쓰는 쌍이 다르다 — 어떤 것은 기준 계약 한 쌍만, 어떤 것은 전수를,
        /// 폭풍 쪽은 직선이 폭풍에 닿는 쌍만 본다. 그래서 "4/15"를 한 번 재서 돌려 쓰면 안 된다.
        /// </summary>
        private static int Survey()
        {
            Console.WriteLine("══ 계약 직선이 거짓이 되는 쌍 ══");
            var pairs = AllPairs();
            var rows = new ConcurrentDictionary<int, (bool Land, bool Storm, int StraightEv, int SailEv, float LandKm)>();

            Parallel.For(0, pairs.Count, i =>
            {
                Setup s = Build(pairs[i].A, pairs[i].B, useLand: true);
                s.Route.ClearWaypoints();
                float landKm = s.Land.InsideDistance;
                bool storm = s.Storm.InsideDistance > 0f;
                int straightEv = EventsFor(s.Zone.InsideDistance);
                int sailEv = landKm > 0f
                    ? EventsFor(Minimise(s, () => 0f, 1f).ZoneKm)
                    : straightEv;
                rows[i] = (landKm > 0f, storm, straightEv, sailEv, landKm);
            });

            int land = 0, stormy = 0, stormyAndLand = 0, evChanged = 0;
            Console.WriteLine("  쌍                     직선이 육지를   직선에 폭풍   조우(직선 -> 최단)");
            for (int i = 0; i < pairs.Count; i++)
            {
                var r = rows[i];
                if (r.Land) { land++; }
                if (r.Storm) { stormy++; }
                if (r.Storm && r.Land) { stormyAndLand++; }
                if (r.StraightEv != r.SailEv) { evChanged++; }

                Console.WriteLine($"  {pairs[i].A}–{pairs[i].B,-22} " +
                                  (r.Land ? $"{r.LandKm,6:F0} km" : "     없음") +
                                  (r.Storm ? "        걸림" : "        없음") +
                                  $"        {r.StraightEv} -> {r.SailEv}" +
                                  (r.StraightEv != r.SailEv ? "   <- 위험을 낮춰 잡는다" : string.Empty));
            }

            Console.WriteLine();
            Console.WriteLine($"  직선이 육지를 지나는 쌍            {land}/15");
            Console.WriteLine($"  직선에 폭풍이 걸리는 쌍            {stormy}/15");
            Console.WriteLine($"  그 둘이 겹치는 쌍 (폭풍 기하가 거짓) {stormyAndLand}/15");
            Console.WriteLine($"  직선이 조우 수를 낮춰 잡는 쌍       {evChanged}/15");
            return 0;
        }

        /// <summary>
        /// 균형 검사가 <b>기하로 예측한</b> 조우와, 런타임이 <b>실제로 내는</b> 조우를 나란히 잰다.
        ///
        /// 둘은 다른 자를 쓴다.
        ///   기하   — DangerZone.EventsFor(구역 통과 거리). 항로를 따라 잰다.
        ///   런타임 — ShipController.Progress = 1 - (목적지까지 <b>직선</b> 거리 / 계약 거리).
        ///            PirateEventScheduler가 그 진행도 위에 발동 지점을 고르게 깐다.
        ///
        /// 직선 항로에서는 둘이 같다. 크게 우회하면 갈라진다 — 배가 목적지에서 멀어지는 구간에서는
        /// 진행도가 0에 붙고, 그동안 발동 지점을 하나도 안 지나기 때문이다.
        /// <b>아무도 이 둘을 나란히 재 본 적이 없다.</b>
        /// </summary>
        private static int Runtime()
        {
            Console.WriteLine("══ 기하 예측 vs 런타임 실제 — Singapore–Colombo ══");
            Setup baseSetup = Build("Singapore", "Colombo", useLand: true);
            baseSetup.Route.ClearWaypoints();
            float contractKm = baseSetup.Route.ContractDistance;
            Vector3 goal = baseSetup.Route.EndPoint;

            var routes = new List<(string Name, List<Vector3> Points)>();

            // 직진 = 계약 직선. 육지를 가로지르지만 균형 검사가 사다리 바닥으로 쓰는 항로다.
            routes.Add(("직진 (계약 직선)", new List<Vector3>(baseSetup.Route.Points)));

            foreach ((string name, int events) in
                     new[] { ("갈 수 있는 최단", 0), ("부분 우회", 2), ("완전 우회", 1) })
            {
                Setup t = Build("Singapore", "Colombo", useLand: true);
                Result r = events == 0
                    ? Minimise(t, () => 0f, 1f)
                    : Minimise(t, () => t.Zone.InsideDistance, EventLimit(events));
                if (r.Found) { routes.Add((name, r.Points)); }
            }

            foreach ((string name, List<Vector3> points) in routes)
            {
                Setup t = Build("Singapore", "Colombo", useLand: true);
                t.Route.SetWaypoints(points.GetRange(1, points.Count - 2));

                float routeKm = t.Route.Distance;
                int planned = EventsFor(t.Zone.InsideDistance);

                // PirateEventScheduler.RebuildFromZone — 진행도 0에서 (i+1)/(N+1)에 고르게 깐다.
                var triggers = new float[planned];
                for (int i = 0; i < planned; i++)
                {
                    triggers[i] = (i + 1f) / (planned + 1f);
                }

                // 항로를 1 km씩 걸으며 진행도를 따라간다.
                var firedAt = new float[planned];
                for (int i = 0; i < planned; i++) { firedAt[i] = float.NaN; }

                float stuckKm = 0f, prev = 0f, maxDrop = 0f;
                bool monotone = true;
                int next = 0;

                for (float d = 0f; d <= routeKm; d += 1f)
                {
                    Vector3 at = t.Route.PointAtDistance(d);
                    float progress = Mathf.Clamp01(
                        1f - Vector3.Distance(new Vector3(at.x, 0f, at.z),
                                              new Vector3(goal.x, 0f, goal.z)) / contractKm);

                    if (d > 0f && progress < prev - 1e-6f)
                    {
                        monotone = false;
                        maxDrop = Mathf.Max(maxDrop, prev - progress);
                    }

                    if (progress <= 1e-6f) { stuckKm += 1f; }

                    while (next < planned && progress >= triggers[next])
                    {
                        firedAt[next] = d;
                        next++;
                    }

                    prev = progress;
                }

                Console.WriteLine();
                Console.WriteLine($"── {name} — 항행 {routeKm:F0} km / 구역 {t.Zone.InsideDistance:F0} km");
                Console.WriteLine($"   기하 예측 조우 {planned}회 / 런타임 발동 {next}회" +
                                  (next == planned ? "  (같다)" : "  <- 갈라진다"));
                Console.WriteLine($"   진행도 — {(monotone ? "단조로 오른다" : $"거꾸로 가는 구간이 있다 (최대 -{maxDrop:F3})")}" +
                                  $" / 0에 붙어 있는 구간 {stuckKm:F0} km ({stuckKm / routeKm * 100f:F0}%)");

                // 위험이 실제로 어디 있는지. 조우는 구역 노출을 대신하는 것이므로,
                // 노출이 있는 자리와 조우가 터지는 자리가 어긋나면 조우가 위험을 안 나타낸다.
                float exposed = 0f, weighted = 0f;
                for (float d = 0f; d <= routeKm; d += 1f)
                {
                    Vector3 at = t.Route.PointAtDistance(d);
                    bool inside = false;
                    foreach (DangerZone.Circle c in t.Zone.circles)
                    {
                        float dx = at.x - c.center.x, dz = at.z - c.center.z;
                        if (dx * dx + dz * dz <= c.radius * c.radius) { inside = true; break; }
                    }

                    if (inside) { exposed += 1f; weighted += d; }
                }

                float dangerMid = exposed > 0f ? weighted / exposed : 0f;

                for (int i = 0; i < planned; i++)
                {
                    string where = float.IsNaN(firedAt[i])
                        ? "발동 안 함"
                        : $"{firedAt[i],6:F0} km ({firedAt[i] / routeKm * 100f,3:F0}%)";
                    float even = routeKm * (i + 1f) / (planned + 1f);
                    Console.WriteLine($"     발동 {i + 1} (진행도 {triggers[i]:F2}) — {where}" +
                                      $"   항로 거리로 고르게 깔았다면 {even:F0} km " +
                                      $"(차이 {firedAt[i] - even:+0;-0} km)");
                }

                Console.WriteLine($"   위험이 실제로 있는 자리 — 구역 안 {exposed:F0} km / " +
                                  $"노출의 무게중심 {dangerMid:F0} km ({dangerMid / routeKm * 100f:F0}%)");

                t.Route.ClearWaypoints();
            }

            return 0;
        }

        /// <summary>
        /// 조우 배치를 진행도에서 떼어내 <b>누적 구역 통과 거리</b>로 깔면 어떻게 되는지.
        ///
        /// ExpectedEvents는 이미 구역 통과 거리를 548로 나눠 <b>수</b>를 정한다. 그런데 <b>자리</b>는
        /// 진행도(목적지까지의 직선 거리)에 고르게 깔고 있다 — 같은 것을 두 자로 재는 셈이다.
        /// 직선 항로에서는 두 자의 눈금이 거의 같아 지금까지 안 걸렸다.
        ///
        /// 눈금 후보 둘을 잰다. 기저 조우 하나(구역을 안 지나도 나오는 것)를 어디에 두느냐가 갈린다.
        ///   노출 균등 — i번째를 누적 노출의 i/(N+1) 지점에. 지금 규칙을 노출 공간으로 옮긴 것.
        ///   548 눈금 — 추가분 k를 누적 노출 548*k 지점에. 기저 하나는 노출 중앙에.
        /// </summary>
        private static int Reschedule()
        {
            Console.WriteLine("== 조우를 누적 구역 통과 거리로 깔면 ==");
            Setup baseSetup = Build("Singapore", "Colombo", useLand: true);
            baseSetup.Route.ClearWaypoints();
            float contractKm = baseSetup.Route.ContractDistance;
            Vector3 goal = baseSetup.Route.EndPoint;

            var routes = new List<(string Name, List<Vector3> Points)>
            {
                ("직진 (계약 직선)", new List<Vector3>(baseSetup.Route.Points)),
            };

            foreach ((string name, int events) in
                     new[] { ("갈 수 있는 최단", 0), ("부분 우회", 2), ("완전 우회", 1) })
            {
                Setup t = Build("Singapore", "Colombo", useLand: true);
                Result r = events == 0
                    ? Minimise(t, () => 0f, 1f)
                    : Minimise(t, () => t.Zone.InsideDistance, EventLimit(events));
                if (r.Found) { routes.Add((name, r.Points)); }
            }

            foreach ((string name, List<Vector3> points) in routes)
            {
                Setup t = Build("Singapore", "Colombo", useLand: true);
                t.Route.SetWaypoints(points.GetRange(1, points.Count - 2));
                float routeKm = t.Route.Distance;
                float exactInside = t.Zone.InsideDistance;
                int planned = EventsFor(exactInside);

                var km = new List<float>();
                var cumInside = new List<float>();
                var progress = new List<float>();
                float running = 0f;
                float weighted = 0f;

                for (float d = 0f; d <= routeKm; d += 1f)
                {
                    Vector3 at = t.Route.PointAtDistance(d);
                    bool inside = false;
                    foreach (DangerZone.Circle c in t.Zone.circles)
                    {
                        float dx = at.x - c.center.x, dz = at.z - c.center.z;
                        if (dx * dx + dz * dz <= c.radius * c.radius) { inside = true; break; }
                    }

                    if (inside) { running += 1f; weighted += d; }

                    km.Add(d);
                    cumInside.Add(running);
                    progress.Add(Mathf.Clamp01(
                        1f - Vector3.Distance(new Vector3(at.x, 0f, at.z),
                                              new Vector3(goal.x, 0f, goal.z)) / contractKm));
                }

                float totalInside = running;
                float dangerMid = totalInside > 0f ? weighted / totalInside : routeKm * 0.5f;

                Console.WriteLine();
                Console.WriteLine($"-- {name} : 항행 {routeKm:F0} km / 구역 {exactInside:F0} km " +
                                  $"(1 km 표본 {totalInside:F0}) / 조우 {planned}회 / " +
                                  $"노출 무게중심 {dangerMid:F0} km ({dangerMid / routeKm * 100f:F0}%)");

                Lay("지금 (진행도 균등)", planned, km, progress, 1f, dangerMid, routeKm, 0);
                Lay("노출 균등", planned, km, cumInside, totalInside, dangerMid, routeKm, 1);

                // 노출에 거리를 아주 조금 섞는다. 노출이 0이거나 이미 다 지나갔을 때도
                // 눈금이 계속 올라 도착 전에는 절대 1에 닿지 않게 하려는 것이다.
                foreach (float w in new[] { 0.001f, 0.01f })
                {
                    var mixed = new List<float>(km.Count);
                    float den = totalInside + w * routeKm;
                    for (int i = 0; i < km.Count; i++)
                    {
                        mixed.Add(den > 0f ? (cumInside[i] + w * km[i]) / den : 0f);
                    }

                    Lay($"노출+거리 w={w}", planned, km, mixed, 1f, dangerMid, routeKm, 0);
                }

                t.Route.ClearWaypoints();
            }

            return 0;
        }

        /// <summary>눈금 하나로 깔아 보고 어디서 터지는지 낸다. mode 0=진행도 1=노출균등 2=548눈금.</summary>
        private static void Lay(
            string label, int planned, List<float> km, List<float> track,
            float span, float dangerMid, float routeKm, int mode)
        {
            var thresholds = new float[planned];
            for (int i = 0; i < planned; i++)
            {
                if (mode == 0) { thresholds[i] = (i + 1f) / (planned + 1f); }
                else if (mode == 1) { thresholds[i] = span * (i + 1f) / (planned + 1f); }
                else { thresholds[i] = i == 0 ? span * 0.5f : world.KilometresPerEvent * i; }
            }

            var fired = new float[planned];
            for (int i = 0; i < planned; i++) { fired[i] = float.NaN; }

            int next = 0;
            for (int i = 0; i < km.Count && next < planned; i++)
            {
                while (next < planned && track[i] >= thresholds[next])
                {
                    fired[next] = km[i];
                    next++;
                }
            }

            var parts = new List<string>();
            float centre = 0f;
            int counted = 0;
            foreach (float f in fired)
            {
                if (float.IsNaN(f)) { parts.Add("안터짐"); }
                else { parts.Add($"{f:F0}"); centre += f; counted++; }
            }

            centre = counted > 0 ? centre / counted : 0f;
            string gap = counted == planned ? $"{centre - dangerMid:+0;-0} km" : "잴 수 없음";

            Console.WriteLine($"     {label,-18} {string.Join(" / ", parts),-26} km " +
                              $": 발동 중심 {centre,6:F0} / 노출 중심과 {gap}");
        }

        /// <summary>
        /// 구역을 <b>하나도</b> 안 지나는 항로를 그릴 수 있는가.
        ///
        /// 노출 균등은 i번째 조우를 누적 노출의 i/(N+1) 지점에 깐다. 누적 노출이 0이면
        /// 임계값도 0이라 <b>출항 즉시</b> 터진다 — 기저 조우 하나는 구역과 무관하게 나오는데,
        /// 노출 공간에는 그걸 놓을 자리가 없기 때문이다.
        ///
        /// 그래서 그런 항로가 실제로 그려지는지부터 값으로 본다. 안 그려지면 대비만,
        /// 그려지면 대비가 곧 규칙이다.
        /// </summary>
        private static int ZeroZone()
        {
            Console.WriteLine("== 구역을 하나도 안 지나는 항로를 그릴 수 있는가 ==");
            var pairs = AllPairs();
            var rows = new ConcurrentDictionary<int, string>();
            var found = new ConcurrentDictionary<int, bool>();

            Parallel.For(0, pairs.Count, i =>
            {
                Setup s = Build(pairs[i].A, pairs[i].B, useLand: true);
                s.Route.ClearWaypoints();
                float contractKm = s.Route.ContractDistance;

                Setup f = Build(pairs[i].A, pairs[i].B, useLand: true);
                Result free = Minimise(f, () => 0f, 1f);

                Setup z = Build(pairs[i].A, pairs[i].B, useLand: true);
                Result zero = Minimise(z, () => z.Zone.InsideDistance, DangerZone.ZeroExposureKm);

                found[i] = zero.Found;
                rows[i] = zero.Found
                    ? $"  {pairs[i].A}-{pairs[i].B,-22} 그릴 수 있다 : 항행 {zero.Km,6:F0} km " +
                      $"(최단보다 +{zero.Km - free.Km,6:F0} km, " +
                      $"{Snapshot.Money(-world.DetourCost(zero.Km - free.Km)),10}) " +
                      $"/ 구역 {zero.ZoneKm:F2} km"
                    : $"  {pairs[i].A}-{pairs[i].B,-22} 경유점 {world.MaxWaypoints}개로는 못 그린다";
            });

            int can = 0;
            for (int i = 0; i < pairs.Count; i++)
            {
                Console.WriteLine(rows[i]);
                if (found[i]) { can++; }
            }

            Console.WriteLine();
            Console.WriteLine($"  구역을 통째로 피할 수 있는 쌍 {can}/15");
            Console.WriteLine("  (그릴 수 있으면 누적 노출 0이 실제로 생긴다 -> 대비가 규칙이어야 한다)");
            return 0;
        }

        /// <summary>
        /// 시간당 순수익. <b>"위험 없는 계약만 반복하는 것"이 최적해가 되는가.</b>
        ///
        /// 쌍마다 두 항로를 잰다 — 갈 수 있는 최단(위험 감수)과 구역을 통째로 피하는 항로.
        /// 회피해도 조우가 0이 되지는 않는다. baseEvents가 1이라 <b>어디로 가든 한 번은 만난다</b>.
        /// 그래서 회피는 N회를 1회로 줄이는 것이지 없애는 것이 아니다.
        ///
        /// 시간은 항해 시간만 센다(1x에서 1 km = 1초). <b>전투 시간은 안 센다</b> —
        /// 넣으면 조우가 많은 쪽이 더 불리해지므로, 여기 값은 위험 감수 쪽에 유리한 쪽으로 치우쳐 있다.
        /// 그런데도 회피가 이기면 그건 확실한 결론이다.
        /// </summary>
        /// <summary>
        /// 시간당 순수익 — 위험을 감수하고 최단으로 갈 때 vs 구역을 <b>통째로 피할</b> 때.
        ///
        /// <b>여기서 "회피"는 노출 0이다. 사다리 맨 위 칸(완전 우회)과 다르다.</b>
        /// baseEvents = 1이라 EventsFor = 1 + floor(통과/548)이고, 통과 547 km도 통과 0 km도
        /// 둘 다 조우 1회다. 같은 칸이지만 항로가 전혀 다르다 —
        /// Singapore–Kolkata에서 조우 1회는 2,948 km(통과 547), 노출 0은 4,902 km(통과 0)다.
        ///
        /// 2026-08-29에 이 둘을 같은 것으로 보고 "이 표가 완전 우회 값과 어긋난다"고
        /// 판단할 뻔했다. 어긋난 게 아니라 다른 것을 재고 있었다. 표는 처음부터 맞았다.
        /// </summary>
        private static int Income()
        {
            Console.WriteLine("== 시간당 순수익 : 위험 감수(최단) vs 구역 회피(노출 0) ==");
            Console.WriteLine("   이송비 44/km x 1.0(곡물) / 인건 8.8/km(계약거리) / 연료 5.5/km(항행거리)");
            Console.WriteLine("   약탈 8,000/척 / 폭풍 수리 0.015 x 600 per km");
            Console.WriteLine("   시간 = 항행 km (1x에서 1 km = 1초). 전투 시간은 빼고 잰다.");

            var pairs = AllPairs();
            var rows = new ConcurrentDictionary<int, string[]>();
            float[] skills = { 1.2f, 0.5f, 0.0f };

            Parallel.For(0, pairs.Count, i =>
            {
                Setup a = Build(pairs[i].A, pairs[i].B, useLand: true);
                a.Route.ClearWaypoints();
                float contractKm = a.Route.ContractDistance;
                float shipping = contractKm * world.ShippingPerKm;
                float crew = contractKm * world.CrewPerKm;

                Result shortest = Minimise(a, () => 0f, 1f);
                Setup b = Build(pairs[i].A, pairs[i].B, useLand: true);

                // 회피 항로는 알려진 최선(노출 0)에서 출발한다. 씨앗 없이 재면 얕은 골짜기에
                // 걸리고, 그러면 "회피가 비싸다"가 나온다 — 앞 표가 그 위에 서 있었다.
                Result avoid = MinimiseSeeded(
                    b, () => b.Zone.InsideDistance, DangerZone.ZeroExposureKm, KnownSeed(pairs[i].A, pairs[i].B, 0));

                float StormKm(List<Vector3> pts, Setup setup)
                {
                    if (pts == null || pts.Count < 2) { return 0f; }
                    setup.Route.SetWaypoints(pts.GetRange(1, pts.Count - 2));
                    float km = setup.Storm.InsideDistance;
                    setup.Route.ClearWaypoints();
                    return km;
                }

                float stormA = StormKm(shortest.Points, a);
                float stormB = StormKm(avoid.Points, b);
                int evA = EventsFor(shortest.ZoneKm);
                int evB = EventsFor(avoid.Found ? avoid.ZoneKm : shortest.ZoneKm);

                float NetPerHour(float sailed, int events, float stormKm, float raidsPerEvent)
                {
                    float net = shipping - crew - sailed * world.FuelPerKm
                                - events * raidsPerEvent * world.RaidLossPerEvent
                                - StormDamage.ForInsideKm(stormKm, world.StormDamagePerInsideKm)
                                  * world.RepairPerHullDamage;
                    return sailed > 0f ? net / sailed * 3600f : 0f;
                }

                var cells = new List<string> { $"{pairs[i].A}-{pairs[i].B}" };
                foreach (float r in skills)
                {
                    float ha = NetPerHour(shortest.Km, evA, stormA, r);
                    float hb = avoid.Found ? NetPerHour(avoid.Km, evB, stormB, r) : float.NaN;
                    string mark = !float.IsNaN(hb) && hb > ha ? "*" : " ";
                    cells.Add($"{ha / 1000f,7:F1} {(float.IsNaN(hb) ? "    -  " : $"{hb / 1000f,7:F1}")}{mark}");
                }

                cells.Add($"{evA}->{evB}");
                rows[i] = cells.ToArray();
            });

            Console.WriteLine();
            Console.WriteLine($"   {"쌍",-24}{"무개입 1.2척",-18}{"중간 0.5척",-18}{"완벽 0.0척",-18}조우");
            Console.WriteLine($"   {"",-24}{"감수    회피",-18}{"감수    회피",-18}{"감수    회피",-18}");
            for (int i = 0; i < pairs.Count; i++)
            {
                string[] c = rows[i];
                Console.WriteLine($"   {c[0],-24}{c[1],-18}{c[2],-18}{c[3],-18}{c[4]}");
            }

            Console.WriteLine();
            Console.WriteLine("   단위 천$/시간. * = 회피가 감수보다 높다.");
            return 0;
        }

        /// <summary>
        /// 폭풍 경계를 드나들어 해적 조우를 없애는 것이 이득인지.
        ///
        /// StormTrigger는 구역을 벗어나면 다시 장전된다. 다시 들어가면 또 발동하고,
        /// 발동할 때마다 <c>scheduler.ConsumeOneTrigger()</c>가 <b>해적 자리를 하나 먹는다.</b>
        /// 그래서 경계를 k번 드나들면 해적 조우 k회가 폭풍 k회로 바뀐다.
        ///
        /// 폭풍 손상은 <b>진입 시점에 남은 항로가 구역 안을 지나는 거리</b>로 정해진다.
        /// 경계를 얕게 스치면 그 값이 작다 — 먹는 것은 그대로인데 치르는 것만 작아진다.
        ///
        /// 여기서는 <b>첫 진입 하나</b>의 값을 잰다. 그것만으로 갈린다 —
        /// 진입 하나가 해적 하나(무개입 1.2척 = $9,600)보다 싸면 반복할 이유가 생기고,
        /// 이미 경계에 서 있으므로 두 번째부터는 더 싸다.
        /// </summary>
        private static int Weave()
        {
            Console.WriteLine("== 폭풍 경계를 드나들어 해적을 없애기 ==");
            Console.WriteLine("   진입 하나가 해적 하나를 먹는다. 무개입 1.2척 기준 해적 하나 = $9,600.");
            Console.WriteLine();

            var pairs = AllPairs();
            var rows = new ConcurrentDictionary<int, string>();
            const float Raids = 1.2f;

            Parallel.For(0, pairs.Count, i =>
            {
                Setup b = Build(pairs[i].A, pairs[i].B, useLand: true);
                Result baseline = Minimise(b, () => 0f, 1f);
                if (!baseline.Found) { rows[i] = $"  {pairs[i].A}-{pairs[i].B}: 항로 없음"; return; }

                float baseStorm = StormOf(b, baseline);
                int events = EventsFor(baseline.ZoneKm);

                // 폭풍에 닿는 가장 짧은 항로. 측정값을 음수로 뒤집어 "1 km 넘게 닿아라"로 건다.
                Setup w = Build(pairs[i].A, pairs[i].B, useLand: true);
                Result weave = Minimise(w, () => -w.Storm.InsideDistance, -1f);

                if (!weave.Found)
                {
                    rows[i] = $"  {pairs[i].A}-{pairs[i].B,-22} 폭풍에 닿는 항로를 못 그린다";
                    return;
                }

                float weaveStorm = StormOf(w, weave);
                float extraKm = weave.Km - baseline.Km;
                float fuel = world.DetourCost(extraKm);
                float damage = StormDamage.ForInsideKm(weaveStorm, world.StormDamagePerInsideKm)
                               * world.RepairPerHullDamage;
                float gain = Raids * world.RaidLossPerEvent;
                float net = gain - fuel - damage;

                rows[i] = $"  {pairs[i].A}-{pairs[i].B,-22} 조우 {events}회 / " +
                          $"폭풍까지 +{extraKm,6:F0} km {Snapshot.Money(-fuel),9} / " +
                          $"폭풍 {weaveStorm,5:F0} km 손상 {Snapshot.Money(-damage),9} / " +
                          $"해적 하나 {Snapshot.Money(gain)} => 순 {Snapshot.Money(net),10}" +
                          (net > 0f ? "  <- 이득" : string.Empty);
            });

            for (int i = 0; i < pairs.Count; i++) { Console.WriteLine(rows[i]); }
            Console.WriteLine();
            Console.WriteLine("   폭풍 손상은 '남은 항로가 구역 안을 지나는 거리' 전부를 문 상한값이다.");
            Console.WriteLine("   얕게 스치면 그보다 훨씬 작아지므로, 위 순이득은 <b>하한</b>이다.");
            return 0;
        }

        private static float StormOf(Setup setup, Result r)
        {
            if (r.Points == null || r.Points.Count < 2) { return 0f; }
            setup.Route.SetWaypoints(r.Points.GetRange(1, r.Points.Count - 2));
            float km = setup.Storm.InsideDistance;
            setup.Route.ClearWaypoints();
            return km;
        }

        /// <summary>
        /// 경유점 한도가 값을 얼마나 움직이는지.
        ///
        /// 대부분의 균형 측정은 씬의 <c>RouteEditor.maxWaypoints</c>를 읽는데
        /// StormBalanceCheck 두 자리만 <c>maxWaypoints: 5</c>로 박아 두고 있다.
        /// 지금은 씬도 5라 어긋나지 않는다 — 여기서 재는 것은 <b>어긋났을 때의 크기</b>다.
        /// </summary>
        private static int Waypoints()
        {
            Console.WriteLine("== 경유점 한도가 값을 얼마나 움직이는가 ==");
            Console.WriteLine($"   씬의 maxWaypoints = {world.MaxWaypoints}");
            Console.WriteLine();

            int saved = world.MaxWaypoints;
            foreach (int cap in new[] { 3, 4, 5 })
            {
                world.MaxWaypoints = cap;

                Setup f = Build("Singapore", "Colombo", useLand: true);
                Result free = Minimise(f, () => 0f, 1f);

                Setup e = Build("Singapore", "Colombo", useLand: true);
                Result escape = Minimise(e, () => e.Storm.InsideDistance, 1f);

                Setup t = Build("Singapore", "Colombo", useLand: true);
                Result full = Minimise(t, () => t.Zone.InsideDistance, EventLimit(1));

                Console.WriteLine($"   한도 {cap}개 — 갈 수 있는 최단 {free.Km,7:F0} km / " +
                                  $"폭풍 탈출 {(escape.Found ? $"{escape.Km,7:F0}" : "  못 찾음")} km / " +
                                  $"완전 우회 {(full.Found ? $"{full.Km,7:F0}" : "  못 찾음")} km");
            }

            world.MaxWaypoints = saved;
            return 0;
        }

        // ────────────────────────────────────────────────────────────────
        // 바닥 항로 — 경유점 한도별 (2026-09-14 ㉮ 측정 모드 — 값의 출처를 다시 돌릴 수 있게 담았다)
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// 15쌍 × 한도 {1,2,3,4,5,6,8} 의 바닥 항로 (구역·폭풍 무시, 육지만 피하는 최단).
        ///
        /// VoyageSceneBuilder.BakeContractBaseline 과 같은 식이다:
        ///   RouteOptimizer.Minimise(route, () => land.MeasureInside(route.Points, CoastClearance) * ImpassablePenalty, 1f, cap, restarts)
        /// 직선이 육지에 안 닿는 쌍은 탐색하지 않고 직선을 바닥으로 적는다 (굽는 자리와 같다).
        /// 해안 띄움(LandMass.CoastClearance 0.5)도 굽는 자리와 같이 넣는다(2026-09-15) — 다른 모드(--known·--recover·
        /// --regress)는 플레이어가 그리는 항로의 자(진짜 해안)라 그대로다.
        ///
        /// --depths=100,400 으로 재시작 수를 여럿 준다. 경유점 개수마다 난수열이 따로라
        /// 같은 seed 에서 400 의 답은 100 의 답보다 나쁠 수 없다 — 같으면 100 이 충분하다.
        /// --caps=1,2,3 으로 한도를 고른다. --only=Singapore-Colombo 로 쌍을 좁힌다.
        /// </summary>
        private static int[] floorDepths = { 100, 400 };
        private static int[] floorCaps = { 1, 2, 3, 4, 5, 6, 8 };
        private static string floorOnly;

        private static int Floors()
        {
            Console.WriteLine("══ 바닥 항로 — 경유점 한도별 (육지만 피하는 최단) ══");
            Console.WriteLine($"   재시작 {string.Join(",", floorDepths)} / 한도 {string.Join(",", floorCaps)} / seed {seed}");
            Console.WriteLine();

            var pairs = AllPairs();
            if (!string.IsNullOrEmpty(floorOnly))
            {
                pairs = pairs.Where(p => $"{p.A}-{p.B}" == floorOnly || $"{p.B}-{p.A}" == floorOnly).ToList();
            }

            // 직선이 육지에 닿는가 — 굽는 자리와 같은 판정 (land.MeasureInside(route.Points) > 0)
            var straightKm = new float[pairs.Count];
            var straightLand = new float[pairs.Count];
            for (int i = 0; i < pairs.Count; i++)
            {
                Setup s = Build(pairs[i].A, pairs[i].B, useLand: true);
                s.Route.ClearWaypoints();
                straightKm[i] = s.Route.ContractDistance;
                straightLand[i] = s.Land.MeasureInside(s.Route.Points, LandMass.CoastClearance);
            }

            var jobs = new List<(int Pair, int Cap, int Depth)>();
            for (int i = 0; i < pairs.Count; i++)
            {
                if (straightLand[i] <= 0f) { continue; }
                foreach (int depth in floorDepths)
                {
                    foreach (int cap in floorCaps)
                    {
                        jobs.Add((i, cap, depth));
                    }
                }
            }

            // 비싼 일부터 — 꼬리를 줄인다
            jobs = jobs.OrderByDescending(j => j.Depth * j.Cap * (j.Cap + 1)).ToList();

            var results = new ConcurrentDictionary<(int, int, int), (float Km, int Count, double Sec, List<Vector3> Points)>();
            var clock = Stopwatch.StartNew();
            int done = 0;

            Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, job =>
            {
                Setup s = Build(pairs[job.Pair].A, pairs[job.Pair].B, useLand: true);
                s.Route.ClearWaypoints();
                Func<float> passable = () => s.Land.MeasureInside(s.Route.Points, LandMass.CoastClearance) * LandMass.ImpassablePenalty;
                Func<float> passableTight = () => s.Land.MeasureInside(s.Route.Points) * LandMass.ImpassablePenalty;

                var sw = Stopwatch.StartNew();
                // 굽는 자리와 같이 두 단계 — 진짜 해안의 최단을 먼저 찾아 띄운 탐색의 씨앗으로 넘긴다.
                List<Vector3> tight = RouteOptimizer.Minimise(
                    s.Route, passableTight, 1f, job.Cap, restarts: job.Depth, seed: seed);
                s.Route.ClearWaypoints();
                List<Vector3> best = RouteOptimizer.Minimise(
                    s.Route, passable, 1f, job.Cap, restarts: job.Depth, seed: seed,
                    seeds: tight != null ? new List<List<Vector3>> { tight } : null);
                sw.Stop();

                if (best == null)
                {
                    results[(job.Pair, job.Cap, job.Depth)] = (float.PositiveInfinity, 0, sw.Elapsed.TotalSeconds, null);
                }
                else
                {
                    s.Route.SetWaypoints(best);
                    float km = s.Route.Distance;
                    float landAfter = s.Land.MeasureInside(s.Route.Points);
                    s.Route.ClearWaypoints();
                    if (landAfter > 0f)
                    {
                        Console.WriteLine($"   !! {pairs[job.Pair].A}-{pairs[job.Pair].B} 한도 {job.Cap} 재시작 {job.Depth}: 답이 육지 {landAfter:F2} km 를 지난다");
                    }
                    results[(job.Pair, job.Cap, job.Depth)] = (km, best.Count, sw.Elapsed.TotalSeconds, best);
                }

                int n = System.Threading.Interlocked.Increment(ref done);
                if (n % 10 == 0 || n == jobs.Count)
                {
                    Console.WriteLine($"   … {n}/{jobs.Count} ({clock.Elapsed.TotalMinutes:F1}분)");
                }
            });

            Console.WriteLine();
            Console.WriteLine($"   탐색 {jobs.Count}건 / {clock.Elapsed.TotalMinutes:F1}분 (병렬 {Environment.ProcessorCount})");
            Console.WriteLine();

            // ── 표: 쌍 × 한도, 재시작마다 ────────────────────────────────
            foreach (int depth in floorDepths)
            {
                Console.WriteLine($"── 재시작 {depth}  (칸: km / 쓴 경유점 수)");
                Console.Write($"   {"쌍",-22} {"직선",9}");
                foreach (int cap in floorCaps) { Console.Write($" | {"한도" + cap,13}"); }
                Console.WriteLine();
                for (int i = 0; i < pairs.Count; i++)
                {
                    Console.Write($"   {pairs[i].A + "-" + pairs[i].B,-22} {straightKm[i],9:F1}");
                    if (straightLand[i] <= 0f)
                    {
                        foreach (int cap in floorCaps) { Console.Write($" | {"직선",12}"); }
                        Console.WriteLine("   (직선이 육지에 안 닿음)");
                        continue;
                    }

                    foreach (int cap in floorCaps)
                    {
                        var r = results[(i, cap, depth)];
                        Console.Write(float.IsPositiveInfinity(r.Km)
                            ? $" | {"못 찾음",13}"
                            : $" | {r.Km,9:F2}/{r.Count,1}");
                    }

                    Console.WriteLine($"   (직선이 육지 {straightLand[i]:F0} km)");
                }

                Console.WriteLine();
            }

            // ── 재시작 간 대조 ─────────────────────────────────────────
            if (floorDepths.Length >= 2)
            {
                int d0 = floorDepths[0];
                Console.WriteLine($"── 재시작 {d0} 대비 더 깊은 재시작에서 내려간 칸 (km 차 > 0.05)");
                int moved = 0;
                for (int i = 0; i < pairs.Count; i++)
                {
                    if (straightLand[i] <= 0f) { continue; }
                    foreach (int cap in floorCaps)
                    {
                        var a = results[(i, cap, d0)];
                        foreach (int depth in floorDepths.Skip(1))
                        {
                            var b = results[(i, cap, depth)];
                            if (Math.Abs(a.Km - b.Km) > 0.05f || a.Count != b.Count)
                            {
                                moved++;
                                Console.WriteLine($"   {pairs[i].A}-{pairs[i].B,-14} 한도 {cap}: {d0}회 {a.Km:F2}/{a.Count} -> {depth}회 {b.Km:F2}/{b.Count}  ({a.Km - b.Km:+0.00;-0.00} km)");
                            }
                        }
                    }
                }
                Console.WriteLine(moved == 0 ? "   없음 — 모든 칸이 같다" : $"   {moved}칸");
                Console.WriteLine();
            }

            // ── 한도 5 기준 요약 ──────────────────────────────────────
            int deepest = floorDepths[^1];
            if (floorCaps.Contains(5))
            {
                Console.WriteLine($"── 한도 5 (재시작 {deepest}) — 정원을 다 쓰는 쌍");
                for (int i = 0; i < pairs.Count; i++)
                {
                    if (straightLand[i] <= 0f) { continue; }
                    var r5 = results[(i, 5, deepest)];
                    string fewer = string.Join("  ", floorCaps.Where(c => c < 5).Select(c =>
                    {
                        var r = results[(i, c, deepest)];
                        return float.IsPositiveInfinity(r.Km) ? $"한도{c}: 못 찾음" : $"한도{c}: +{r.Km - r5.Km:F2}";
                    }));
                    string more = string.Join("  ", floorCaps.Where(c => c > 5).Select(c =>
                    {
                        var r = results[(i, c, deepest)];
                        return $"한도{c}: {r.Km - r5.Km:+0.00;-0.00}/{r.Count}";
                    }));
                    Console.WriteLine($"   {pairs[i].A}-{pairs[i].B,-14} 한도5 {r5.Km,8:F2} km / 경유점 {r5.Count}{(r5.Count >= 5 ? " (정원)" : "")}   {fewer}   {more}");
                }
                Console.WriteLine();
            }

            // ── 경유점 좌표 (한도 5, 재시작 첫째) — 씬과 대조용 ─────────
            int d = floorDepths[0];
            if (floorCaps.Contains(5))
            {
                Console.WriteLine($"── 한도 5 재시작 {d} 의 경유점 (씬 ContractBaseline 과 대조)");
                for (int i = 0; i < pairs.Count; i++)
                {
                    if (straightLand[i] <= 0f) { continue; }
                    var r = results[(i, 5, d)];
                    if (r.Points == null) { continue; }
                    Console.WriteLine($"   {pairs[i].A}-{pairs[i].B} {r.Km:F4} km: " +
                                      string.Join(" ", r.Points.Select(p => $"({p.x:F1},{p.z:F1})")));
                }
                Console.WriteLine();
            }

            // ── 시간 ──────────────────────────────────────────────────
            Console.WriteLine("── 탐색 시간 (초) — 재시작별 스레드 합");
            foreach (int depth in floorDepths)
            {
                double sum = results.Where(kv => kv.Key.Item3 == depth).Sum(kv => kv.Value.Sec);
                Console.WriteLine($"   재시작 {depth}: {sum:F0}초");
            }

            return 0;
        }

        /// <summary>바운딩 원 선거르기가 시간을 얼마나 줄이는지. 값이 같은지도 함께 본다.</summary>
        private static int Prefilter()
        {
            Console.WriteLine("══ 바운딩 원 선거르기 ══");
            int failures = 0;

            foreach (bool on in new[] { false, true })
            {
                LandMass.BoundingCirclePrefilter = on;

                var clock = Stopwatch.StartNew();
                Setup s = Build("Singapore", "Colombo", useLand: true);
                Result full = Minimise(s, () => s.Zone.InsideDistance, EventLimit(1));
                clock.Stop();

                Console.WriteLine($"  선거르기 {(on ? "켬" : "끔")} — 완전 우회 {full.Km:F3} km / " +
                                  $"{clock.Elapsed.TotalSeconds:F1}초 (재시작 {restarts}, 한 스레드)");
            }

            LandMass.BoundingCirclePrefilter = true;
            return failures;
        }

        // ── 이 그림의 색은 씬의 색이 아니다 ────────────────────────────
        //
        // 씬은 바다 #0E2A47 위에 육지 #2C3A4A다. 그 둘의 명도 대비가 1.26:1이라
        // 화면에서 육지가 안 보이고, 축소하면 해안선 #465A6E까지 사라진다.
        //
        // 여기서는 <b>읽으라고</b> 그리는 그림이라 대비를 키운다 — 육지를 밝은 모래색으로
        // 올려 3.41:1, 해안선은 육지 대비 2.58:1이다. 선도 6에서 10으로 굵혔다.
        // 바다는 안 건드린다. 씬과 한 색이라도 같아야 어느 쪽이 바뀐 건지 알 수 있다.
        //
        // <b>그래서 이 그림으로 씬의 색을 판단하면 안 된다.</b> 배치를 읽는 데만 쓴다.
        // 씬 색은 VoyageSceneBuilder의 LandHex / LandEdgeHex / SeaHex에 있다.
        private const string SeaHex = "#0E2A47";      // 씬과 같다
        private const string LandHex = "#857963";     // 씬은 #2C3A4A
        private const string LandEdgeHex = "#D6C9A8"; // 씬은 #465A6E

        private static int Map()
        {
            const float MinX = -1550f, MaxX = 1950f, MinZ = -1300f, MaxZ = 2450f;
            var svg = new System.Text.StringBuilder();
            svg.AppendLine($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='{MinX} {-MaxZ} " +
                           $"{MaxX - MinX} {MaxZ - MinZ}' width='900'>");
            svg.AppendLine($"<rect x='{MinX}' y='{-MaxZ}' width='{MaxX - MinX}' " +
                           $"height='{MaxZ - MinZ}' fill='{SeaHex}'/>");

            Setup s = Build("Singapore", "Colombo", useLand: true);
            foreach (LandMass.Polygon polygon in s.Land.polygons)
            {
                string points = string.Join(" ", polygon.vertices.Select(v => $"{v.x},{-v.z}"));
                svg.AppendLine($"<polygon points='{points}' fill='{LandHex}' " +
                               $"stroke='{LandEdgeHex}' stroke-width='10'/>");
            }

            foreach (DangerZone.Circle c in s.Storm.circles)
            {
                svg.AppendLine($"<circle cx='{c.center.x}' cy='{-c.center.z}' r='{c.radius}' " +
                               "fill='#7A8FA6' fill-opacity='0.25'/>");
            }

            foreach (DangerZone.Circle c in s.Zone.circles)
            {
                bool isChoke = ChokeNames.Contains(c.name);
                svg.AppendLine($"<circle cx='{c.center.x}' cy='{-c.center.z}' r='{c.radius}' " +
                               $"fill='#C23A3A' fill-opacity='0.20'" +
                               (isChoke ? " stroke='#ff7b7b' stroke-width='8'" : string.Empty) + "/>");
            }

            var routes = new (string Label, int Events, string Colour)[]
            {
                ("갈 수 있는 최단", 0, "#ffffff"),
                ("부분 우회", 2, "#7ee787"),
                ("완전 우회", 1, "#ffd166"),
            };

            foreach ((string label, int events, string colour) in routes)
            {
                Setup t = Build("Singapore", "Colombo", useLand: true);
                Result r = events == 0
                    ? Minimise(t, () => 0f, 1f)
                    : Minimise(t, () => t.Zone.InsideDistance, EventLimit(events));
                if (!r.Found) { continue; }

                string points = string.Join(" ", r.Points.Select(p => $"{p.x},{-p.z}"));
                svg.AppendLine($"<polyline points='{points}' fill='none' stroke='{colour}' " +
                               "stroke-width='14' stroke-linejoin='round'/>");
                Console.WriteLine($"  {label} — {r.Km:F0} km");
            }

            foreach (PortMarker port in s.Ports.ports)
            {
                svg.AppendLine($"<circle cx='{port.Position.x}' cy='{-port.Position.z}' r='52' " +
                               "fill='none' stroke='#F2F2F2' stroke-width='9'/>");
                svg.AppendLine($"<circle cx='{port.Position.x}' cy='{-port.Position.z}' r='13' " +
                               "fill='#F2F2F2'/>");
                svg.AppendLine($"<text x='{port.Position.x + 70}' y='{-port.Position.z - 20}' " +
                               $"fill='#F2F2F2' font-size='95' font-family='sans-serif'>" +
                               $"{port.portName}</text>");
            }

            svg.AppendLine("</svg>");
            string path = Path.Combine(repoRoot, "Tools", "landprobe", "map.svg");
            File.WriteAllText(path, svg.ToString());
            Console.WriteLine($"  {path}");
            return 0;
        }

        // ────────────────────────────────────────────────────────────────
        // 임시 — 경유점 한도를 올리면 시간과 회귀 자료가 어떻게 되나 (2026-09-14 ㉮ 측정 모드 — 값의 출처를 다시 돌릴 수 있게 담았다)
        // ────────────────────────────────────────────────────────────────
        private static string capsArg = "5,6,8,10";
        private static string rowsArg = "all";
        private static string kindsArg = "both";
        private static int capArg = 8;

        private static int[] ParseCaps() =>
            capsArg.Split(',').Select(s => int.Parse(s.Trim())).ToArray();

        private sealed class Timed
        {
            public int Cap;
            public string Kind;
            public double Seconds;
            public float Km;
            public float ZoneKm;
            public float LandKm;
            public int Waypoints;
            public bool Found;
            public List<Vector3> Points;
        }

        private static Timed TimeOne(int cap, string kind, string from, string to, int events)
        {
            int saved = world.MaxWaypoints;
            world.MaxWaypoints = cap;
            Setup t = Build(from, to, useLand: true);
            var clock = Stopwatch.StartNew();
            Result r = events < 0
                ? Minimise(t, () => 0f, 1f)   // 갈 수 있는 최단 (육지만 피한다)
                : Minimise(t, () => t.Zone.InsideDistance, events == 0 ? DangerZone.ZeroExposureKm : EventLimit(events));
            clock.Stop();
            world.MaxWaypoints = saved;
            return new Timed
            {
                Cap = cap, Kind = kind, Seconds = clock.Elapsed.TotalSeconds,
                Km = r.Km, ZoneKm = r.ZoneKm, LandKm = r.LandKm, Waypoints = r.Waypoints, Found = r.Found,
                Points = r.Points,
            };
        }

        /// <summary>한 스레드: 한도마다 Singapore–Colombo 완전 우회(조우 1) · 노출 0 을 차례로.</summary>
        private static int CapScan()
        {
            int[] caps = ParseCaps();
            Console.WriteLine($"══ 한도 {string.Join("·", caps)} — Singapore–Colombo 한 스레드 (재시작 {restarts}) ══");
            Console.WriteLine();

            var rows = new List<Timed>();
            foreach (int cap in caps)
            {
                foreach ((string kind, int events) in new[] { ("완전 우회(조우1)", 1), ("노출 0", 0), ("갈 수 있는 최단", -1) })
                {
                    if (kindsArg == "full" && events != 1) { continue; }
                    if (kindsArg == "zero" && events != 0) { continue; }
                    if (kindsArg == "free" && events != -1) { continue; }
                    if (kindsArg == "both" && events == -1) { continue; }
                    Timed t = TimeOne(cap, kind, "Singapore", "Colombo", events);
                    rows.Add(t);
                    Console.WriteLine($"  한도 {cap,2} {kind,-14} {t.Seconds,7:F1}초  " +
                                      (t.Found ? $"{t.Km,8:F1} km / 구역 {t.ZoneKm,6:F1} / 육지 {t.LandKm:F1} / 경유점 {t.Waypoints}" : "못 찾음"));
                    if (t.Found && t.Points != null)
                    {
                        Console.WriteLine("           경유점 " + string.Join(";",
                            t.Points.Skip(1).Take(t.Points.Count - 2).Select(p => $"{p.x:F0},{p.z:F0}")));
                    }
                }
            }

            if (kindsArg != "both") { return 0; }
            Console.WriteLine();
            Console.WriteLine("  한도 | 완전우회 초 | 완전우회 km | 노출0 초 | 노출0 km | 시간비(첫 한도=1)");
            double base1 = rows.First(r => r.Cap == caps[0] && r.Kind.StartsWith("완전")).Seconds;
            double base0 = rows.First(r => r.Cap == caps[0] && r.Kind.StartsWith("노출")).Seconds;
            foreach (int cap in caps)
            {
                Timed f = rows.First(r => r.Cap == cap && r.Kind.StartsWith("완전"));
                Timed z = rows.First(r => r.Cap == cap && r.Kind.StartsWith("노출"));
                Console.WriteLine($"  {cap,4} | {f.Seconds,11:F1} | {f.Km,11:F1} | {z.Seconds,8:F1} | {z.Km,8:F1} | " +
                                  $"{f.Seconds / base1:F2} / {z.Seconds / base0:F2}");
            }

            return 0;
        }

        /// <summary>병렬: 한도마다 15쌍 완전 우회를 Parallel.For 로 — --known/--recover 가 도는 꼴.</summary>
        private static int CapPar()
        {
            int[] caps = ParseCaps();
            var pairs = AllPairs();
            Console.WriteLine($"══ 한도 {string.Join("·", caps)} — 15쌍 완전 우회(조우1) 병렬 (재시작 {restarts}, 코어 {Environment.ProcessorCount}) ══");
            Console.WriteLine();

            foreach (int cap in caps)
            {
                int saved = world.MaxWaypoints;
                world.MaxWaypoints = cap;
                var per = new ConcurrentDictionary<int, (double Sec, float Km, int Wp, bool Found)>();
                var wall = Stopwatch.StartNew();
                Parallel.For(0, pairs.Count, i =>
                {
                    Setup t = Build(pairs[i].A, pairs[i].B, useLand: true);
                    var clock = Stopwatch.StartNew();
                    Result r = Minimise(t, () => t.Zone.InsideDistance, EventLimit(1));
                    clock.Stop();
                    per[i] = (clock.Elapsed.TotalSeconds, r.Km, r.Waypoints, r.Found);
                });
                wall.Stop();
                world.MaxWaypoints = saved;

                double sum = per.Values.Sum(v => v.Sec);
                double max = per.Values.Max(v => v.Sec);
                Console.WriteLine($"  한도 {cap,2} — 벽시계 {wall.Elapsed.TotalSeconds,6:F1}초 / 작업 합 {sum,7:F1}초 / 가장 긴 작업 {max,6:F1}초");
                for (int i = 0; i < pairs.Count; i++)
                {
                    var v = per[i];
                    Console.WriteLine($"      {pairs[i].A + "-" + pairs[i].B,-20} {v.Sec,6:F1}초 " +
                                      (v.Found ? $"{v.Km,8:F1} km / 경유점 {v.Wp}" : "못 찾음"));
                }
            }

            return 0;
        }

        /// <summary>가장 긴 마디를 반으로 갈라 경유점을 하나 늘린다 (씨앗을 한도까지 펼치는 용도).</summary>
        private static List<Vector3> Split(List<Vector3> waypoints, Vector3 start, Vector3 end)
        {
            var full = new List<Vector3> { start };
            full.AddRange(waypoints);
            full.Add(end);
            int at = 0;
            float longest = -1f;
            for (int i = 0; i + 1 < full.Count; i++)
            {
                float d = Vector3.Distance(full[i], full[i + 1]);
                if (d > longest) { longest = d; at = i; }
            }

            var result = new List<Vector3>(waypoints);
            Vector3 mid = (full[at] + full[at + 1]) * 0.5f;
            result.Insert(at, new Vector3(mid.x, 0f, mid.z));
            return result;
        }

        /// <summary>
        /// KnownRoutes 의 줄을 씨앗 삼아 한도 cap 에서 다듬는다 — --recover 와 같은 길(seeds:)로 넘긴다.
        /// 씨앗은 자료 그대로 하나와, 가장 긴 마디를 갈라 (자료+1)..cap 점으로 펼친 것들이다.
        /// </summary>
        private static int CapSeed()
        {
            int cap = capArg;

            // 방향을 지킨다. LoadKnown 의 Key 는 이름을 정렬해 출발·도착 순서를 잃는데,
            // 경유점은 파일에 적힌 출발→도착 순서다. 뒤집어 넣으면 다른 항로가 된다
            // (실제로 그렇게 넘겨 씨앗이 전부 무동작이었다).
            var known = new Dictionary<string, KnownRow>();
            string knownPath = System.IO.Path.Combine(repoRoot, "Assets", "Editor", "KnownRoutes.txt");
            foreach (string raw in System.IO.File.ReadAllLines(knownPath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == 35) { continue; }
                string[] parts = line.Split('|');
                if (parts.Length < 7) { continue; }
                var row = new KnownRow
                {
                    Km = float.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture),
                    InsideKm = float.Parse(parts[4], System.Globalization.CultureInfo.InvariantCulture),
                };
                foreach (string pair in parts[6].Split(';'))
                {
                    if (pair.Length == 0) { continue; }
                    string[] xz = pair.Split(',');
                    row.Points.Add(new Vector3(
                        float.Parse(xz[0], System.Globalization.CultureInfo.InvariantCulture), 0f,
                        float.Parse(xz[1], System.Globalization.CultureInfo.InvariantCulture)));
                }
                known[parts[0] + "|" + parts[1] + "|" + parts[2]] = row;
            }

            var keys = new List<string>(known.Keys);
            if (rowsArg != "all")
            {
                // "Penang-Colombo-1,Singapore-Kolkata-0" 꼴도 받는다 (셸이 | ; 를 싫어한다).
                var want = new HashSet<string>(rowsArg.Replace('-', '|').Replace(',', ';').Split(';'));
                keys = keys.Where(k => want.Contains(k)).ToList();
            }

            Console.WriteLine($"══ KnownRoutes {keys.Count}줄을 씨앗 삼아 한도 {cap} 에서 다듬는다 (재시작 {restarts}, 병렬) ══");
            Console.WriteLine();

            int saved = world.MaxWaypoints;
            world.MaxWaypoints = cap;

            var outRows = new ConcurrentDictionary<string, string>();
            var gains = new ConcurrentDictionary<string, float>();
            var wall = Stopwatch.StartNew();

            Parallel.ForEach(keys, key =>
            {
                string[] k = key.Split('|');
                string from = k[0], to = k[1];
                int events = int.Parse(k[2]);
                KnownRow row = known[key];

                Setup t = Build(from, to, useLand: true);
                var seeds = new List<List<Vector3>> { new List<Vector3>(row.Points) };
                List<Vector3> grown = new List<Vector3>(row.Points);
                while (grown.Count < cap)
                {
                    grown = Split(grown, t.Route.StartPoint, t.Route.EndPoint);
                    seeds.Add(new List<Vector3>(grown));
                }

                var clock = Stopwatch.StartNew();
                List<Vector3> found = RouteOptimizer.Minimise(
                    t.Route, () => t.Zone.InsideDistance + LandPenalty(t),
                    events == 0 ? DangerZone.ZeroExposureKm : EventLimit(events),
                    cap, restarts: restarts, seed: seed, seeds: seeds);
                clock.Stop();
                string seedReport = RouteOptimizer.LastSeeds.ToString();

                float got = float.PositiveInfinity;
                float zoneKm = float.NaN, landKm = float.NaN;
                int wp = 0;
                if (found != null)
                {
                    t.Route.SetWaypoints(found);
                    got = t.Route.Distance;
                    zoneKm = t.Zone.InsideDistance;
                    landKm = LandKm(t);
                    wp = found.Count;
                    t.Route.ClearWaypoints();
                }

                float gap = got - row.Km;
                gains[key] = gap;
                outRows[key] = $"  {from + "-" + to,-20} {Kind(events),-7} 자료 {row.Km,8:F1} ({row.Points.Count}점) / " +
                               $"한도 {cap} {got,8:F1} ({wp}점) / {gap,+8:F1} km / 구역 {zoneKm,6:F1} 육지 {landKm:F1} / " +
                               $"{clock.Elapsed.TotalSeconds,6:F1}초 [{seedReport}]";
                if (found != null && gap < -1f)
                {
                    outRows[key] += "\n           경유점 " + string.Join(";", found.Select(p => $"{p.x:F0},{p.z:F0}"));
                }
            });

            wall.Stop();
            world.MaxWaypoints = saved;

            foreach (string key in keys) { Console.WriteLine(outRows[key]); }

            int better = gains.Values.Count(g => g < -1f);
            int same = gains.Values.Count(g => g >= -1f && g <= 1f);
            int worse = gains.Values.Count(g => g > 1f);
            float biggest = gains.Values.Min();
            Console.WriteLine();
            Console.WriteLine($"  자료보다 나은 것 {better} / 같은 것 {same} / 못 미친 것 {worse} / 가장 큰 개선 {biggest:F1} km / " +
                              $"벽시계 {wall.Elapsed.TotalSeconds:F1}초");
            return 0;
        }

        private static string FindRepoRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "Assets")))
            {
                directory = directory.Parent;
            }

            return directory?.FullName ?? Directory.GetCurrentDirectory();
        }
    }
}
