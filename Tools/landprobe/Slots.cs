using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEngine;

namespace LandProbeHarness
{
    /// <summary>
    /// ㉯ 수리비 칸 뽑기 — 임시 측정 모드 (<c>--slots</c>).
    ///
    /// ContractBoard.DrawNormal 의 칸 규칙과 RepairCostCheck.CheckDrawnContracts 의 뽑기 시뮬
    /// (System.Random(4242) × 항구당 250회, 직선 폭풍 통과 × damagePerInsideKm × repairPerHullDamage)
    /// 을 Unity 없이 그대로 되풀이한다. 바닥 항로(routeKm/stormKm/events)는 씬 파일의
    /// ContractBaseline 에서 읽는다 — 씬이 진실이다.
    ///
    /// <c>--scene=경로</c> 로 다른 씬(예: ㉪ 이전)의 ContractBaseline 을 읽어 견줄 수 있다.
    /// </summary>
    public static partial class Program
    {
        private static string sceneOverride;

        private sealed class Baked
        {
            public string Origin, Destination;
            public List<Vector3> Waypoints = new();
            public float RouteKm, InsideKm, StormKm;
            public int Events;
        }

        private static List<Baked> ReadBaked(string scenePath)
        {
            var list = new List<Baked>();
            string[] lines = File.ReadAllLines(scenePath);
            int i = Array.FindIndex(lines, l => l.Contains("ProjectCargo.Voyage.ContractBaseline"));
            if (i < 0) { return list; }

            Baked current = null;
            bool inWaypoints = false;
            var inv = CultureInfo.InvariantCulture;
            for (i++; i < lines.Length; i++)
            {
                string l = lines[i];
                if (l.StartsWith("  fingerprint:") || l.StartsWith("---")) { break; }
                string t = l.Trim();
                if (t.StartsWith("- origin:"))
                {
                    current = new Baked { Origin = t["- origin:".Length..].Trim() };
                    list.Add(current);
                    inWaypoints = false;
                }
                else if (current == null) { continue; }
                else if (t.StartsWith("destination:")) { current.Destination = t["destination:".Length..].Trim(); }
                else if (t.StartsWith("waypoints:")) { inWaypoints = !t.EndsWith("[]"); }
                else if (t.StartsWith("fullDetourSeed:")) { inWaypoints = false; }
                else if (t.StartsWith("routeKm:")) { current.RouteKm = float.Parse(t["routeKm:".Length..], inv); }
                else if (t.StartsWith("insideKm:")) { current.InsideKm = float.Parse(t["insideKm:".Length..], inv); }
                else if (t.StartsWith("stormKm:")) { current.StormKm = float.Parse(t["stormKm:".Length..], inv); }
                else if (t.StartsWith("events:")) { current.Events = int.Parse(t["events:".Length..], inv); }
                else if (inWaypoints && t.StartsWith("- {x:"))
                {
                    // - {x: 1316.9331, y: 0, z: -297.52435}
                    string body = t.Trim('-', ' ', '{', '}');
                    float x = 0f, z = 0f;
                    foreach (string part in body.Split(','))
                    {
                        string[] kv = part.Split(':');
                        string k = kv[0].Trim();
                        float v = float.Parse(kv[1].Trim(), inv);
                        if (k == "x") { x = v; } else if (k == "z") { z = v; }
                    }
                    current.Waypoints.Add(new Vector3(x, 0f, z));
                }
            }

            return list;
        }

        private sealed class PairRow
        {
            public int A, B;
            public string Name;
            public float StraightKm, StraightStormKm, StraightInsideKm;
            public int StraightEvents;
            public float BakedRouteKm, BakedStormKm, BakedInsideKm, RecomputedStormKm, RecomputedRouteKm;
            public int BakedEvents, BakedWaypoints;
            public bool HasBaked;
        }

        /// <summary>폭풍 구역 안을 이만큼 지날 때의 수리비. 손상 식은 게임의 것(StormDamage)을 그대로 쓴다.</summary>
        private static float RepairFor(float stormKm) =>
            StormDamage.ForInsideKm(stormKm, world.StormDamagePerInsideKm) * world.RepairPerHullDamage;

        private static int Slots()
        {
            string scenePath = sceneOverride ?? Path.Combine(repoRoot, world.ScenePath.Replace('/', Path.DirectorySeparatorChar));
            Console.WriteLine("══ ㉯ 수리비 칸 뽑기 — 칸 이름은 거리인데 값은 폭풍이다 ══");
            Console.WriteLine($"   ContractBaseline 출처: {scenePath}");
            Console.WriteLine($"   단가: 폭풍 1 km당 손상 {world.StormDamagePerInsideKm} × 손상 1당 ${world.RepairPerHullDamage} = 폭풍 1 km당 ${RepairFor(1f):F2}");
            Console.WriteLine();

            List<Baked> baked = ReadBaked(scenePath);
            int failures = 0;

            // ── 1. 15쌍 표 ──────────────────────────────────────────────
            string[] names = world.Ports.Select(p => p.Name).ToArray();
            int n = names.Length;
            var rows = new PairRow[n, n];
            var flat = new List<PairRow>();

            for (int a = 0; a < n; a++)
            {
                for (int b = a + 1; b < n; b++)
                {
                    Setup s = Build(names[a], names[b], useLand: true);
                    s.Route.ClearWaypoints();
                    var row = new PairRow
                    {
                        A = a, B = b, Name = $"{names[a]}–{names[b]}",
                        StraightKm = s.Route.ContractDistance,
                        StraightStormKm = s.Storm.InsideDistance,
                        StraightInsideKm = s.Zone.InsideDistance,
                    };
                    row.StraightEvents = EventsFor(row.StraightInsideKm);

                    Baked e = baked.FirstOrDefault(x =>
                        (x.Origin == names[a] && x.Destination == names[b])
                        || (x.Origin == names[b] && x.Destination == names[a]));
                    if (e != null)
                    {
                        row.HasBaked = true;
                        row.BakedRouteKm = e.RouteKm;
                        row.BakedStormKm = e.StormKm;
                        row.BakedInsideKm = e.InsideKm;
                        row.BakedEvents = e.Events;
                        row.BakedWaypoints = e.Waypoints.Count;

                        // 씬이 담은 폭풍 km 를 되찾는가 — 경유점을 물려 다시 잰다.
                        List<Vector3> wps = e.Origin == names[a] ? e.Waypoints : Enumerable.Reverse(e.Waypoints).ToList();
                        s.Route.SetWaypoints(wps);
                        row.RecomputedStormKm = s.Storm.InsideDistance;
                        row.RecomputedRouteKm = s.Route.Distance;
                        s.Route.ClearWaypoints();
                        if (Math.Abs(row.RecomputedStormKm - row.BakedStormKm) > 0.5f
                            || Math.Abs(row.RecomputedRouteKm - row.BakedRouteKm) > 0.5f)
                        {
                            Console.WriteLine($"   실패: {row.Name} 씬 값 되찾기 — 항행 {row.RecomputedRouteKm:F1} (씬 {row.BakedRouteKm:F1}) / 폭풍 {row.RecomputedStormKm:F1} (씬 {row.BakedStormKm:F1})");
                            failures++;
                        }
                    }

                    rows[a, b] = rows[b, a] = row;
                    flat.Add(row);
                }
            }

            Console.WriteLine("── 1. 15쌍 — 직선 vs 바닥 항로 (씬 ContractBaseline)");
            Console.WriteLine("   쌍                      직선km  바닥km 경유  폭풍직선  폭풍바닥  조우직선 조우바닥  수리비직선   수리비바닥");
            foreach (PairRow r in flat.OrderBy(r => r.BakedRouteKm))
            {
                Console.WriteLine($"   {r.Name,-22} {r.StraightKm,7:F1} {r.BakedRouteKm,7:F1} {r.BakedWaypoints,3}   {r.StraightStormKm,7:F1}  {r.BakedStormKm,7:F1}    {r.StraightEvents,3}      {r.BakedEvents,3}    {Snapshot.Money(-RepairFor(r.StraightStormKm)),10}  {Snapshot.Money(-RepairFor(r.BakedStormKm)),10}");
            }
            Console.WriteLine($"   쌍 평균 수리비 — 직선 {Snapshot.Money(-RepairFor(flat.Average(r => r.StraightStormKm)))} / 바닥 {Snapshot.Money(-RepairFor(flat.Average(r => r.BakedStormKm)))} / 폭풍 걸리는 쌍 직선 {flat.Count(r => r.StraightStormKm > 0)} / 바닥 {flat.Count(r => r.BakedStormKm > 0)}");
            Console.WriteLine();

            // ── 2. 출발항별 후보 정렬과 칸 배정 (ContractBoard.CandidatesByDistance + DrawNormal) ──
            float SailingKm(int from, int to) => rows[from, to].HasBaked ? rows[from, to].BakedRouteKm : rows[from, to].StraightKm;

            Console.WriteLine("── 2. 출발항별 후보 (바닥 km 순) → 칸: [0,1]=가까움 후보 / [2]=중간 / [3,4]=먼 고위험 후보");
            var sorted = new int[n][];
            for (int o = 0; o < n; o++)
            {
                List<int> c = Enumerable.Range(0, n).Where(d => d != o).ToList();
                // List.Sort 는 불안정 정렬이지만 동률이 없으므로 순서는 유일하다.
                c.Sort((x, y) => SailingKm(o, x).CompareTo(SailingKm(o, y)));
                sorted[o] = c.ToArray();
                Console.WriteLine($"   {names[o]}:");
                for (int k = 0; k < c.Count; k++)
                {
                    PairRow r = rows[o, c[k]];
                    string slot = k <= 1 ? "가까움?" : k == 2 ? "중간  " : "먼고위험?";
                    Console.WriteLine($"     [{k}] {slot,-8} {names[c[k]],-10} 바닥 {r.BakedRouteKm,7:F1} km (직선 {r.StraightKm,7:F1}) / 폭풍 직선 {r.StraightStormKm,6:F1} 바닥 {r.BakedStormKm,6:F1} / 조우 {r.BakedEvents}");
                }
            }
            Console.WriteLine();

            // ── 3. 뽑기 시뮬 — RepairCostCheck.CheckDrawnContracts 그대로 ──
            Console.WriteLine("── 3. 뽑기 시뮬 System.Random(4242) × 항구당 250회 (RepairCostCheck 와 같은 순서·같은 난수 소비)");
            Simulate("지금 규칙 (바닥 km 정렬, 먼 고위험 = [3|4] 동전)", names, rows, sorted, Variant.Current);
            Console.WriteLine();

            Console.WriteLine("── 4. 세 길의 변형 (같은 씨앗·같은 표본)");
            Simulate("(b2) 정렬 키를 직선 km 로 되돌림 (ContractBoard.cs:440)", names, rows, SortBy(n, (o, d) => rows[o, d].StraightKm), Variant.Current);
            Simulate("(b1) 먼 고위험 후보 [3,4] 중 폭풍(바닥) 걸린 쪽 우선, 둘 다/둘 다 아니면 동전", names, rows, sorted, Variant.FarPreferStorm);
            Simulate("(b3) 검사가 재는 값을 직선 폭풍 → 바닥 폭풍(offer.StormKm) 으로 (뽑기는 그대로)", names, rows, sorted, Variant.Current, judgeByBaked: true);
            Simulate("(a) 상위 셋 [2,3,4] 중 폭풍(바닥) 최대 → 고위험, 동률이면 조우, 그다음 거리 / 나머지 둘 중 동전 → 중간", names, rows, sorted, Variant.RiskiestOfTopThree);
            Simulate("(a') 상위 셋 [2,3,4] 중 폭풍(직선) 최대 → 고위험 (검사 자와 같은 값으로 고름)", names, rows, sorted, Variant.RiskiestOfTopThreeStraight);

            return failures;
        }

        private enum Variant { Current, FarPreferStorm, RiskiestOfTopThree, RiskiestOfTopThreeStraight }

        private static int[][] SortBy(int n, Func<int, int, float> key)
        {
            var sorted = new int[n][];
            for (int o = 0; o < n; o++)
            {
                List<int> c = Enumerable.Range(0, n).Where(d => d != o).ToList();
                c.Sort((x, y) => key(o, x).CompareTo(key(o, y)));
                sorted[o] = c.ToArray();
            }
            return sorted;
        }

        private static void Simulate(string title, string[] names, PairRow[,] rows, int[][] sorted, Variant variant, bool judgeByBaked = false)
        {
            const int DrawsPerPort = 250;
            const string Near = "가까움", Middle = "중간", Far = "먼 고위험", Extra = "무작위";
            string[] slotNames = { Near, Middle, Far, Extra };

            var sum = new Dictionary<string, double>();
            var sumBaked = new Dictionary<string, double>();
            var sumEvents = new Dictionary<string, double>();
            var count = new Dictionary<string, int>();
            var stormHit = new Dictionary<string, int>();
            var composition = new Dictionary<string, Dictionary<string, int>>();
            foreach (string s in slotNames)
            {
                sum[s] = 0; sumBaked[s] = 0; sumEvents[s] = 0; count[s] = 0; stormHit[s] = 0;
                composition[s] = new Dictionary<string, int>();
            }

            var random = new System.Random(4242);
            int n = names.Length;
            for (int o = 0; o < n; o++)
            {
                int[] c = sorted[o];
                for (int i = 0; i < DrawsPerPort; i++)
                {
                    // ContractBoard.DrawNormal 의 난수 소비 순서 그대로:
                    // nearIndex, farIndex, extra, riskyPick, Shuffle(rest 3개: Next(0,3), Next(0,2))
                    int nearIndex = random.Next(0, 2);
                    int farIndex = 3 + random.Next(0, 2);
                    int near = c[nearIndex];
                    int middle = c[2];
                    int far = c[farIndex];
                    var leftovers = new List<int> { c[1 - nearIndex], c[3 + (4 - farIndex)] };

                    if (variant == Variant.FarPreferStorm)
                    {
                        bool s3 = rows[o, c[3]].BakedStormKm > 0f, s4 = rows[o, c[4]].BakedStormKm > 0f;
                        if (s3 != s4)
                        {
                            farIndex = s3 ? 3 : 4;
                            far = c[farIndex];
                            leftovers = new List<int> { c[1 - nearIndex], c[3 + (4 - farIndex)] };
                        }
                    }
                    else if (variant == Variant.RiskiestOfTopThree || variant == Variant.RiskiestOfTopThreeStraight)
                    {
                        Func<int, float> stormOf = variant == Variant.RiskiestOfTopThree
                            ? d => rows[o, d].BakedStormKm
                            : d => rows[o, d].StraightStormKm;
                        int[] top = { c[2], c[3], c[4] };
                        int riskiest = top.OrderByDescending(d => stormOf(d))
                                          .ThenByDescending(d => rows[o, d].BakedEvents)
                                          .ThenByDescending(d => rows[o, d].BakedRouteKm).First();
                        int[] others = top.Where(d => d != riskiest).ToArray();
                        far = riskiest;
                        // farIndex 의 동전(이미 소비됨)을 중간 고르기에 재사용 — 난수 소비 수는 같다.
                        middle = others[farIndex - 3];
                        leftovers = new List<int> { c[1 - nearIndex], others[1 - (farIndex - 3)] };
                    }

                    int extra = leftovers[random.Next(0, leftovers.Count)];
                    random.Next(0, 2);      // riskyPick
                    random.Next(0, 3);      // Shuffle i=2
                    random.Next(0, 2);      // Shuffle i=1

                    (string Slot, int Dest)[] picks = { (Near, near), (Middle, middle), (Far, far), (Extra, extra) };
                    foreach ((string slot, int dest) in picks)
                    {
                        PairRow r = rows[o, dest];
                        double costStraight = RepairFor(r.StraightStormKm);
                        double costBaked = RepairFor(r.BakedStormKm);
                        sum[slot] += costStraight;
                        sumBaked[slot] += costBaked;
                        sumEvents[slot] += r.BakedEvents;
                        count[slot]++;
                        if ((judgeByBaked ? costBaked : costStraight) > 0) { stormHit[slot]++; }
                        string key = $"{names[o]}→{names[dest]}";
                        composition[slot].TryGetValue(key, out int seen);
                        composition[slot][key] = seen + 1;
                    }
                }
            }

            Console.WriteLine($"   ▶ {title}");
            foreach (string s in slotNames)
            {
                double avg = (judgeByBaked ? sumBaked[s] : sum[s]) / count[s];
                Console.WriteLine($"     {s,-6} n={count[s],4}  평균 수리비 {Snapshot.Money(-(float)avg),9} (직선 {Snapshot.Money(-(float)(sum[s] / count[s])),9} / 바닥 {Snapshot.Money(-(float)(sumBaked[s] / count[s])),9})  폭풍 걸린 비율 {stormHit[s] * 100.0 / count[s],3:F0}%  평균 조우 {sumEvents[s] / count[s]:F2}");
            }

            double nearAvg = (judgeByBaked ? sumBaked[Near] : sum[Near]) / count[Near];
            double middleAvg = (judgeByBaked ? sumBaked[Middle] : sum[Middle]) / count[Middle];
            double farAvg = (judgeByBaked ? sumBaked[Far] : sum[Far]) / count[Far];
            bool pass = nearAvg < middleAvg && middleAvg <= farAvg;
            Console.WriteLine($"     판정 [수리비] 칸 이름이 위험 순서를 지킨다 — 가까움 {Snapshot.Money(-(float)nearAvg)} < 중간 {Snapshot.Money(-(float)middleAvg)} <= 먼 고위험 {Snapshot.Money(-(float)farAvg)} / {(pass ? "통과" : "실패")}");
            double ne = sumEvents[Near] / count[Near], me = sumEvents[Middle] / count[Middle], fe = sumEvents[Far] / count[Far];
            Console.WriteLine($"     참고 [계약뽑기] 칸 성격(평균 조우, 바닥) — 가까움 {ne:F2} < 중간 {me:F2} < 먼 고위험 {fe:F2} / {(ne < me && me < fe ? "통과" : "실패")}  (ContractDrawCheck 는 씨앗이 달라 값은 다르다)");

            foreach (string s in new[] { Middle, Far })
            {
                var parts = composition[s].OrderByDescending(kv => kv.Value)
                    .Select(kv =>
                    {
                        string[] od = kv.Key.Split('→');
                        int o = Array.IndexOf(names, od[0]), d = Array.IndexOf(names, od[1]);
                        return $"{kv.Key} ×{kv.Value} (폭풍 직선 {rows[o, d].StraightStormKm:F0})";
                    });
                Console.WriteLine($"     {s} 구성: {string.Join(", ", parts)}");
            }
        }
    }
}
