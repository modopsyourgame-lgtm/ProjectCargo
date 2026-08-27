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
            // 목은 해협 안의 원 셋이다. 옛 「말라카 해협」 원(수마트라 서해안 앞)은 이름이 비슷하지만
            // 목이 아니라서 뺀다 — 넣으면 "목을 피하는 값"에 그 원을 피하는 값이 섞인다.
            var chokeNames = new[] { "말라카 해협 남", "말라카 해협 중", "말라카 해협 북" };
            var choke = world.DangerCircles
                .Where(c => chokeNames.Contains(c.Name))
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

        private static int Map()
        {
            const float MinX = -1550f, MaxX = 1950f, MinZ = -1300f, MaxZ = 2450f;
            var svg = new System.Text.StringBuilder();
            svg.AppendLine($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='{MinX} {-MaxZ} " +
                           $"{MaxX - MinX} {MaxZ - MinZ}' width='900'>");
            svg.AppendLine($"<rect x='{MinX}' y='{-MaxZ}' width='{MaxX - MinX}' " +
                           $"height='{MaxZ - MinZ}' fill='#0E2A47'/>");

            Setup s = Build("Singapore", "Colombo", useLand: true);
            foreach (LandMass.Polygon polygon in s.Land.polygons)
            {
                string points = string.Join(" ", polygon.vertices.Select(v => $"{v.x},{-v.z}"));
                svg.AppendLine($"<polygon points='{points}' fill='#2C3A4A' " +
                               "stroke='#465A6E' stroke-width='6'/>");
            }

            foreach (DangerZone.Circle c in s.Storm.circles)
            {
                svg.AppendLine($"<circle cx='{c.center.x}' cy='{-c.center.z}' r='{c.radius}' " +
                               "fill='#7A8FA6' fill-opacity='0.25'/>");
            }

            foreach (DangerZone.Circle c in s.Zone.circles)
            {
                bool isChoke = c.name.StartsWith("말라카 해협");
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
