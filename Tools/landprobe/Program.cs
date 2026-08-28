using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
    public static class Program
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
                "map" => Map(),
                _ => Unknown(mode),
            };

            Console.WriteLine();
            Console.WriteLine($"── {clock.Elapsed.TotalMinutes:F1}분 / 실패 {failures}건");
            return failures == 0 ? 0 : 1;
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

        private static readonly Anchor[] Anchors =
        {
            // ── 세계가 안 움직였는가 (씬에서 다시 잰다 / 최적화 없음) ────
            new("세계", "계약 거리 Singapore–Colombo", 2730.395f, 0.5f, "km"),
            new("세계", "직선의 폭풍 통과", 669.328f, 0.5f, "km"),
            new("세계", "폭풍 통과 수리비", 6023.953f, 6f, "$"),
            new("세계", "직선의 구역 통과", 1584.487f, 0.5f, "km"),
            new("세계", "구역을 가장 많이 지나는 쌍", 2097.094f, 10f, "km"),

            // ── 재는 자가 안 움직였는가 (얼려 둔 옛 세계) ────────────────
            // 직선 통과는 최적화가 안 들어가므로 좁게, 나머지는 2%로 둔다.
            new("자", "옛 세계 직선의 구역 통과", 1196.183f, 0.5f, "km"),
            new("자", "옛 세계·육지 없음 부분 우회", 96.4f, 6f, "$"),
            new("자", "옛 세계·육지 없음 완전 우회", 874.3f, 18f, "$"),
            new("자", "옛 세계·육지 없음 칸 폭", 0.085f, 0.004f, "회"),
            new("자", "옛 세계·원 여섯 부분 우회", 397.2f, 10f, "$"),
            new("자", "옛 세계·원 여섯 완전 우회", 1224.5f, 25f, "$"),
            new("자", "옛 세계·원 여섯 칸 폭", 0.054f, 0.004f, "회"),

            // ── 지금 세계, 재시작 1600에서 (갈 수 있는 최단을 0으로) ─────
            //
            // <b>이건 균형의 진짜 값이 아니다.</b> 완전 우회는 1600에서 수렴하지 않는다 —
            // 6400에서 4,029.5 km로 137 km 더 내려간다(RouteOptimizerCheck가 판정으로 잡는다).
            // 여기 박아 둔 7,658.6은 그 <b>덜 파인 골짜기</b>의 값이고, 그래서 재현이 잘 된다.
            // 이 줄이 답하는 것은 "균형이 얼마인가"가 아니라 "어제의 이 하네스와 같은가"다.
            new("하네스 1600", "갈 수 있는 최단", 2774.582f, 5f, "km"),
            new("하네스 1600", "최단이 지나는 구역", 1970.912f, 10f, "km"),
            new("하네스 1600", "부분 우회 (조우 2회)", 576.5f, 12f, "$"),
            new("하네스 1600", "완전 우회 (조우 1회)", 7658.6f, 155f, "$"),
            new("하네스 1600", "부분 우회 칸 폭", 0.813f, 0.020f, "회"),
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
                scene.Storm.InsideDistance * world.StormDamagePerInsideKm * world.RepairPerHullDamage;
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
                Result avoid = Minimise(avoidSetup, () => avoidChoke.InsideDistance, 1f);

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
                Result zero = Minimise(z, () => z.Zone.InsideDistance, 1f);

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
        private static int Income()
        {
            Console.WriteLine("== 시간당 순수익 : 위험 감수(최단) vs 구역 회피 ==");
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
                Result avoid = Minimise(b, () => b.Zone.InsideDistance, 1f);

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
                                - stormKm * world.StormDamagePerInsideKm * world.RepairPerHullDamage;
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
                float damage = weaveStorm * world.StormDamagePerInsideKm * world.RepairPerHullDamage;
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
