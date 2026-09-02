using System;
using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 어떤 조건을 만족하는 가장 짧은 항로를 찾는다.
    ///
    /// 균형을 재는 값은 언제나 "가능한 최저 비용"이어야 한다.
    /// 내가 설계한 우회 항로의 비용을 재면 플레이어가 더 싼 길을 찾는 순간 균형이 무너진다 —
    /// 실제로 3-6에서 부분 우회를 $6,112로 보고했는데 진짜 최저는 $552였다.
    ///
    /// 플레이어가 할 수 있는 것은 경유점을 최대 다섯 개 찍는 것뿐이다. 그래서 탐색 공간도
    /// 그 좌표들이고, 여기서 찾은 최솟값이 곧 플레이어가 낼 수 있는 최저 비용이다.
    /// 격자 최단경로도 시도했지만 이산화 오차로 실제보다 비싸게 나와 쓰지 않는다.
    /// </summary>
    public static class RouteOptimizer
    {
        /// <summary>
        /// 균형을 잴 때 쓸 재시작 횟수.
        ///
        /// 이 값이 충분하다는 근거는 "400으로 정했다"가 아니라 "400 이후로 더 안 내려간다"이다.
        /// RouteOptimizerCheck가 400 · 800 · 1600을 실제로 돌려 그 수렴을 확인한다.
        ///
        /// 40으로 돌던 때 완전 우회를 $1,644로 보고했는데 진짜 최저는 $386이었다 — 4.3배다.
        /// 탐색이 모자라면 "우회가 비싸다"는 결론이 나오고, 그 위에서 잡은 균형은 플레이어가
        /// 더 싼 길을 찾는 순간 통째로 무너진다. 구조가 아니라 자가 틀린 경우다.
        /// </summary>
        public const int BalanceRestarts = 1600;

        /// <summary>
        /// 통과로 칠 여유값. 한계값에 비례시키되 한계값 자체를 넘지 않게 묶는다.
        ///
        /// 고정 0.5를 더하면 "통과 거리 0.5 km 미만" 같은 작은 한계에서 조건이 음수가 되어
        /// 어떤 항로도 통과하지 못한다 — 실제로 폭풍 우회가 그렇게 막혔다.
        ///
        /// 안에 숨기지 않고 낸 이유가 있다. RouteOptimizerCheck가 격자 전수와 견줄 때
        /// 같은 조건으로 재야 한다. 식을 저쪽에 베껴 두면 여기만 바뀌었을 때 조용히 어긋나고,
        /// 검사 쪽이 더 빡빡해지는 방향으로 어긋나면 격자가 답을 덜 찾아
        /// 최적화가 손쉽게 이긴다 — 통과했는데 아무것도 확인하지 않은 게 된다.
        /// </summary>
        public static float Epsilon(float limit) => Mathf.Min(limit * 0.01f, 0.5f);

        /// <summary>
        /// 통과 거리를 limit 아래로 내리는 가장 짧은 항로.
        /// </summary>
        /// <returns>찾지 못하면 null.</returns>
        /// <param name="checkpoints">
        /// 중간 재시작 수들. 각 지점까지만 돌았다면 얼마였을지를 <paramref name="checkpointBest"/>에 적는다.
        ///
        /// 표본이 포개지므로(개수마다 난수를 따로 열기 때문에) 재시작 R까지의 최선해는
        /// 재시작 R로 따로 돌린 결과와 정확히 같다. 그래서 수렴을 보려고 200·400·800을
        /// 세 번 돌릴 필요가 없다 — 800을 한 번 돌리면서 200과 400 지점을 적어 두면 된다.
        /// 세 값이 같은 실행에서 나오므로 포개짐이 논증이 아니라 구성으로 보장된다.
        /// </param>
        /// <param name="checkpointBest">체크포인트마다의 최단 거리. checkpoints와 길이가 같아야 한다.</param>
        /// <param name="seeds">
        /// 탐색을 시작할 후보 항로들. 씬에 구워 둔 바닥 항로와 완전 우회 씨앗이 여기로 들어온다.
        ///
        /// <b>왜 필요한가.</b> 완전 우회는 깊고 좁은 골짜기다 — Singapore–Colombo의 답은
        /// 순다 해협으로 수마트라를 통째로 도는 항로인데, 무작위 출발이 그 근처에 떨어져야
        /// 찾는다. 재시작 1600에서 4,167 km에 머물다 6400에서야 4,029.5 km로 내려갔다.
        /// 한 번 찾은 답을 출발점으로 주면 처음부터 그 안에서 다듬는다.
        ///
        /// <b>왜 뒤에 붙는가.</b> 씨앗을 무작위 출발 자리에 끼워 넣으면 ②③(흔들기·한 점 흔들기)이
        /// 다른 최선해에서 출발하게 되어, 옛 탐색이 보던 표본을 더 이상 그대로 보지 않는다.
        /// 그러면 "같은 재시작 수에서 값이 나빠질 수 없다"가 깨진다 — 그 보장은 논증이 아니라
        /// 구성으로 서 있어야 한다. 그래서 위 탐색은 <b>비트 하나 안 건드리고</b> 그대로 돌리고,
        /// 씨앗 다듬기는 끝난 뒤 자기 난수열로 따로 돈다. 결과는 min으로만 합쳐지므로
        /// 씨앗은 값을 낮추기만 하고 절대 올리지 못한다.
        /// </param>
        public static List<Vector3> Minimise(
            VoyageRoute route, Func<float> insideDistance, float limit,
            int maxWaypoints = 5, int restarts = 20, int seed = 12345,
            int[] checkpoints = null, float[] checkpointBest = null,
            IReadOnlyList<List<Vector3>> seeds = null)
        {
            if (checkpoints != null && checkpointBest != null)
            {
                for (int i = 0; i < checkpointBest.Length; i++)
                {
                    checkpointBest[i] = float.PositiveInfinity;
                }
            }

            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            Vector3 axis = (end - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);
            float length = Vector3.Distance(start, end);
            float epsilon = Epsilon(limit);

            List<Vector3> best = null;
            float bestLength = float.PositiveInfinity;

            for (int count = 1; count <= maxWaypoints; count++)
            {
                // 난수를 경유점 개수마다 새로 연다.
                //
                // 하나의 난수열을 통째로 쓰면, 재시작을 두 배로 늘렸을 때 count=2 이후의 표본이
                // 전부 다른 자리에서 시작한다 — 새 표본이 옛 표본을 **포함하지 않는다.**
                // 그러면 더 돌렸는데 더 나쁜 값이 나오고("1600회 3,054 km / 3200회 3,067 km"),
                // "더 돌려도 안 내려간다"를 근거로 쓸 수 없게 된다.
                // 개수마다 따로 열면 표본이 포개져 최솟값이 재시작에 대해 단조롭게 내려간다.
                var random = new System.Random(seed + count);

                // 흔들기용 난수는 따로 연다. 같은 열에서 뽑으면 출발점 열이 밀려
                // 옛 탐색과 같은 자리에서 시작하지 않게 되고, "옛것보다 나쁘지 않다"가 깨진다.
                var hopRandom = new System.Random(seed + count + HopSeedOffset);

                // 한 점만 흔드는 쪽도 자기 난수열을 쓴다. 위 두 열에 손대지 않아야
                // 이전 탐색의 표본을 그대로 포함한다.
                var nudgeRandom = new System.Random(seed + count + NudgeSeedOffset);

                List<Vector3> localBest = null;
                float localBestLength = float.PositiveInfinity;

                for (int attempt = 0; attempt < restarts; attempt++)
                {
                    // ① 옛 탐색과 똑같은 무작위 출발. 같은 난수열, 같은 순서다 —
                    //    그래서 새 탐색은 옛 탐색이 보던 것을 하나도 빠짐없이 보고,
                    //    같은 재시작 수에서 값이 옛것보다 나빠질 수 없다.
                    var points = new List<Vector3>();
                    for (int i = 0; i < count; i++)
                    {
                        float fraction = Mathf.Clamp(
                            (i + 1f) / (count + 1f) + (float)(random.NextDouble() - 0.5) * 0.3f,
                            0.05f, 0.95f);
                        float offset = (float)(random.NextDouble() - 0.5) * 2600f;
                        Vector3 p = start + axis * (length * fraction) + side * offset;
                        points.Add(new Vector3(p.x, 0f, p.z));
                    }

                    Consider(route, insideDistance, limit, epsilon, points,
                             ref localBest, ref localBestLength);

                    // ② 여기까지의 최선해를 흔들어 다시 다듬는다.
                    //
                    // 무작위 출발만 반복하면 좋은 골짜기를 찾고도 그 안을 더 파고들지 못한다.
                    // 매번 지도 전체에 다시 뿌리느라 이미 찾은 답 근처를 안 보기 때문이다.
                    // 재시작을 두 배로 늘려도 4~15 km씩 찔끔 내려가던 것이 그래서였다.
                    if (localBest != null)
                    {
                        float scale = HopMinKm + (HopMaxKm - HopMinKm) * (float)hopRandom.NextDouble();
                        var hopped = new List<Vector3>(localBest.Count);
                        foreach (Vector3 p in localBest)
                        {
                            hopped.Add(new Vector3(
                                p.x + (float)(hopRandom.NextDouble() - 0.5) * 2f * scale,
                                0f,
                                p.z + (float)(hopRandom.NextDouble() - 0.5) * 2f * scale));
                        }

                        Consider(route, insideDistance, limit, epsilon, hopped,
                                 ref localBest, ref localBestLength);

                        // ③ 경유점 **하나만** 흔들어 본다.
                        //
                        // ②는 다섯 개를 한꺼번에 흔든다. 그러면 이미 자리를 잘 잡은 네 개까지
                        // 함께 흐트러져, 한 점만 어긋난 해를 고치지 못한다.
                        // 원이 늘어 통로가 좁아질수록 그 "한 점만 어긋남"이 많아진다 —
                        // 실제로 원이 6개에서 11개가 되자 재시작 200이 수렴에 미달했다.
                        //
                        // ②를 대신하지 않고 덧붙인다. 난수도 따로 연다. 그래서 이 탐색은
                        // 이전 탐색이 보던 것을 하나도 빠짐없이 보고, 같은 재시작 수에서
                        // 값이 나빠질 수 없다 — 논증이 아니라 구성으로 보장된다.
                        int index = nudgeRandom.Next(0, localBest.Count);
                        float nudge = HopMinKm
                                      + (HopMaxKm - HopMinKm) * (float)nudgeRandom.NextDouble();

                        var one = new List<Vector3>(localBest);
                        Vector3 moved = one[index];
                        one[index] = new Vector3(
                            moved.x + (float)(nudgeRandom.NextDouble() - 0.5) * 2f * nudge,
                            0f,
                            moved.z + (float)(nudgeRandom.NextDouble() - 0.5) * 2f * nudge);

                        Consider(route, insideDistance, limit, epsilon, one,
                                 ref localBest, ref localBestLength);
                    }

                    // 이 개수에서 attempt+1번 돌았을 때의 최선해를 적어 둔다.
                    // 전체 최선해는 개수별 최선해 중 가장 작은 것이므로 여기서 min을 취한다.
                    if (checkpoints != null && checkpointBest != null)
                    {
                        for (int c = 0; c < checkpoints.Length && c < checkpointBest.Length; c++)
                        {
                            if (attempt + 1 == checkpoints[c])
                            {
                                checkpointBest[c] = Mathf.Min(checkpointBest[c], localBestLength);
                            }
                        }
                    }
                }

                if (localBest != null && localBestLength < bestLength)
                {
                    bestLength = localBestLength;
                    best = new List<Vector3>(localBest);
                }
            }

            // ── 씨앗 다듬기 ────────────────────────────────────────────────
            //
            // 위 탐색이 끝난 뒤에 돈다. 위를 건드리지 않으므로 "옛것보다 나쁘지 않다"가 그대로다.
            //
            // <b>조건 미달 씨앗도 버리지 않는다.</b> 처음엔 첫 Consider가 실패하면 localBest가
            // null로 남아 흔들기 200회가 <b>한 번도 안 돌았다.</b> 그래서 씨앗 기구가 통째로
            // 무동작이 되는데, 값은 무작위 탐색 결과가 그대로 나오므로 아무 표시도 안 났다.
            // 실제로 관문 열거의 씨앗 다섯 개가 전부 그렇게 조용히 버려졌고,
            // "배치를 바꿔도 값이 한 자리도 안 움직인다"로만 드러났다.
            //
            // 지금은 <b>고쳐 나가는 자리</b>(current)를 따로 든다. 아직 조건을 못 맞춘 씨앗은
            // 위반량이 줄어드는 쪽으로 옮겨 가고, 조건을 만족하는 순간부터 최선해로 들어간다.
            // 스케치로 그린 씨앗("이 관문으로 지나라")은 처음엔 거의 언제나 미달이다 —
            // 그걸 버리면 씨앗으로 뜻을 전할 방법이 없다.
            var report = new SeedReport();

            if (seeds != null)
            {
                // 씨앗 몫만 따로 센다. 여기에 bestLength(무작위 탐색까지 포함된 값)를 섞으면
                // 아래 체크포인트에 <b>가장 깊게 돈 값</b>이 적힌다 — 재시작 1600 칸에 6400의 답이
                // 들어가고, 세 칸이 나란한 것이 수렴의 증거가 아니라 같은 값을 세 번 쓴 것이 된다.
                // 실제로 그렇게 적었고, 그래서 통과하지 못할 판정이 통과했다.
                float seedBestLength = float.PositiveInfinity;
                List<Vector3> seedBest = null;

                for (int i = 0; i < seeds.Count; i++)
                {
                    List<Vector3> candidate = seeds[i];
                    if (candidate == null || candidate.Count == 0 || candidate.Count > maxWaypoints)
                    {
                        continue;
                    }

                    report.Given++;

                    var seedRandom = new System.Random(seed + SeedStreamOffset + i);
                    List<Vector3> localBest = null;
                    float localBestLength = float.PositiveInfinity;

                    var current = new List<Vector3>(candidate);
                    float currentViolation = Attempt(
                        route, insideDistance, limit, epsilon, current,
                        ref localBest, ref localBestLength);

                    if (localBest != null) { report.Feasible++; }

                    for (int round = 0; round < SeedRounds; round++)
                    {
                        report.Rounds++;

                        List<Vector3> from = localBest ?? current;

                        float scale = HopMinKm + (HopMaxKm - HopMinKm) * (float)seedRandom.NextDouble();
                        var hopped = new List<Vector3>(from.Count);
                        foreach (Vector3 p in from)
                        {
                            hopped.Add(new Vector3(
                                p.x + (float)(seedRandom.NextDouble() - 0.5) * 2f * scale,
                                0f,
                                p.z + (float)(seedRandom.NextDouble() - 0.5) * 2f * scale));
                        }

                        bool wasFeasible = localBest != null;
                        float violation = Attempt(
                            route, insideDistance, limit, epsilon, hopped,
                            ref localBest, ref localBestLength);

                        if (!wasFeasible && localBest != null) { report.Feasible++; }

                        // 아직 조건을 못 맞췄으면 위반이 줄어드는 쪽으로 옮겨 간다.
                        if (localBest == null && violation < currentViolation)
                        {
                            current = hopped;
                            currentViolation = violation;
                        }

                        from = localBest ?? current;
                        if (from.Count == 0) { continue; }

                        int index = seedRandom.Next(0, from.Count);
                        float nudge = HopMinKm
                                      + (HopMaxKm - HopMinKm) * (float)seedRandom.NextDouble();

                        var one = new List<Vector3>(from);
                        Vector3 moved = one[index];
                        one[index] = new Vector3(
                            moved.x + (float)(seedRandom.NextDouble() - 0.5) * 2f * nudge,
                            0f,
                            moved.z + (float)(seedRandom.NextDouble() - 0.5) * 2f * nudge);

                        wasFeasible = localBest != null;
                        violation = Attempt(
                            route, insideDistance, limit, epsilon, one,
                            ref localBest, ref localBestLength);

                        if (!wasFeasible && localBest != null) { report.Feasible++; }

                        if (localBest == null && violation < currentViolation)
                        {
                            current = one;
                            currentViolation = violation;
                        }
                    }

                    if (localBest != null && localBestLength < seedBestLength)
                    {
                        seedBestLength = localBestLength;
                        seedBest = new List<Vector3>(localBest);
                    }
                }

                if (seedBest != null && seedBestLength < bestLength)
                {
                    bestLength = seedBestLength;
                    best = seedBest;
                    report.Won++;
                }

                // 씨앗은 재시작 수와 무관하게 처음부터 손에 있다. 그러니 체크포인트마다
                // 똑같이 얹는다 — 안 그러면 "재시작 200에서는 못 찾았다"고 적히는데,
                // 실제로는 200에서도 씨앗이 있었다.
                //
                // 얹는 것은 <b>씨앗 몫뿐이다.</b> 재시작에 따라 달라지는 값을 여기 얹으면
                // 체크포인트가 전부 같은 값이 되어 수렴 판정이 죽는다.
                if (checkpoints != null && checkpointBest != null)
                {
                    for (int c = 0; c < checkpointBest.Length; c++)
                    {
                        checkpointBest[c] = Mathf.Min(checkpointBest[c], seedBestLength);
                    }
                }
            }

            LastSeeds = report;

            // 씨앗을 넘겼는데 하나도 조건을 못 맞췄으면 <b>씨앗이 아무 일도 안 한 것이다.</b>
            // 그 상태가 지금까지 무음이었다. 값은 무작위 탐색 결과가 그대로 나오므로
            // 부르는 쪽은 씨앗이 먹혔다고 믿는다 — 이 덩어리에서 같은 모양을 세 번 겪었다.
            if (report.Given > 0 && report.Feasible == 0)
            {
                Debug.Log($"[탐색] 씨앗 무동작 — {report} " +
                          "(넘긴 씨앗이 하나도 한계값을 못 맞췄다. 이 탐색은 씨앗 없이 돈 것과 같다)");
            }

            route.ClearWaypoints();
            return best;
        }

        /// <summary>
        /// 씨앗 기구가 <b>실제로 일했는지</b>를 담는 계수.
        ///
        /// 왜 세는가 — 이 덩어리에서 "조용히 아무것도 안 한다"를 세 번 겪었다.
        /// 눈금 이월 없이 정원만 세던 자리, 폭풍 예산을 안 물리던 자리, 그리고 여기다.
        /// 셋의 공통점은 버그가 아니라 <b>무동작이 표시가 안 난다</b>는 것이다.
        /// 값이 그럴듯하게 나오므로 부르는 쪽은 기구가 먹혔다고 믿는다.
        /// 그래서 결과가 아니라 <b>동작 자체</b>를 값으로 남긴다.
        /// </summary>
        public sealed class SeedReport
        {
            /// <summary>넘어온 씨앗 수 (경유점 한도를 넘는 것은 안 센다).</summary>
            public int Given;

            /// <summary>그중 한계값을 만족해 최선해 후보가 된 수.</summary>
            public int Feasible;

            /// <summary>흔들기가 실제로 돈 횟수.</summary>
            public int Rounds;

            /// <summary>씨앗이 무작위 탐색의 최선을 이긴 횟수.</summary>
            public int Won;

            public override string ToString() =>
                $"넘김 {Given} / 합격 {Feasible} / 흔들기 {Rounds} / 이김 {Won}";
        }

        /// <summary>가장 최근 Minimise 호출의 씨앗 계수. 부르는 쪽이 로그로 남긴다.</summary>
        public static SeedReport LastSeeds { get; private set; } = new SeedReport();

        /// <summary>
        /// 후보를 다듬어 보고, 조건을 만족하면 최선해로 삼는다.
        /// 만족 못 했으면 <b>얼마나 모자랐는지</b>를 낸다 — 그 값이 줄어드는 쪽으로 옮겨 간다.
        /// </summary>
        /// <returns>한계값 초과량. 만족하면 0.</returns>
        private static float Attempt(
            VoyageRoute route, Func<float> insideDistance, float limit, float epsilon,
            List<Vector3> points, ref List<Vector3> best, ref float bestLength)
        {
            Refine(route, insideDistance, limit - epsilon, points);

            route.SetWaypoints(points);
            float inside = insideDistance();

            if (inside < limit - epsilon)
            {
                if (route.Distance < bestLength)
                {
                    bestLength = route.Distance;
                    best = new List<Vector3>(points);
                }

                return 0f;
            }

            return inside - (limit - epsilon);
        }

        /// <summary>씨앗 다듬기 난수의 간격. 위 세 열과 또 달라야 한다.</summary>
        private const int SeedStreamOffset = 77003;

        /// <summary>
        /// 씨앗 하나를 몇 번 흔들어 볼지.
        ///
        /// 씨앗은 이미 골짜기 안이라 지도 전체에 뿌릴 필요가 없다. 골짜기 바닥까지
        /// 내려가는 데 필요한 만큼만 돈다.
        /// </summary>
        private const int SeedRounds = 200;

        /// <summary>흔들기 난수의 씨앗 간격. 출발점 난수열과 겹치지 않게만 하면 된다.</summary>
        private const int HopSeedOffset = 9973;

        /// <summary>한 점만 흔드는 쪽의 씨앗 간격. 위 둘과 또 달라야 한다.</summary>
        private const int NudgeSeedOffset = 31337;

        /// <summary>흔드는 폭 (km). 다듬기 보폭(320)보다 작게도, 크게도 흔들어야 골짜기를 넘는다.</summary>
        private const float HopMinKm = 40f;
        private const float HopMaxKm = 600f;

        /// <summary>다듬고, 조건을 지키면서 더 짧으면 최선해로 삼는다.</summary>
        private static void Consider(
            VoyageRoute route, Func<float> insideDistance, float limit, float epsilon,
            List<Vector3> points, ref List<Vector3> best, ref float bestLength)
        {
            Refine(route, insideDistance, limit - epsilon, points);

            route.SetWaypoints(points);
            if (insideDistance() < limit - epsilon && route.Distance < bestLength)
            {
                bestLength = route.Distance;
                best = new List<Vector3>(points);
            }
        }

        /// <summary>
        /// 패턴 탐색. 한 점씩 네 방향으로 밀어 보고 나아지면 옮긴다.
        /// 더 못 밀면 보폭을 줄인다. 미분이 없는 목적함수라 경사법을 쓸 수 없다.
        /// </summary>
        private static void Refine(
            VoyageRoute route, Func<float> insideDistance, float limit, List<Vector3> points)
        {
            float step = 320f;

            for (int pass = 0; pass < 80 && step > 0.5f; pass++)
            {
                bool improved = false;

                for (int i = 0; i < points.Count; i++)
                {
                    for (int dim = 0; dim < 2; dim++)
                    {
                        for (int sign = -1; sign <= 1; sign += 2)
                        {
                            Vector3 original = points[i];
                            Vector3 moved = original;
                            if (dim == 0) { moved.x += sign * step; } else { moved.z += sign * step; }

                            route.SetWaypoints(points);
                            float currentPenalty = Mathf.Max(0f, insideDistance() - limit);
                            float currentLength = route.Distance;

                            points[i] = moved;
                            route.SetWaypoints(points);
                            float movedPenalty = Mathf.Max(0f, insideDistance() - limit);
                            float movedLength = route.Distance;

                            // 조건을 지키는 쪽이 먼저고, 같으면 짧은 쪽이다.
                            bool better = movedPenalty < currentPenalty - 1e-4f
                                          || (movedPenalty <= currentPenalty + 1e-4f
                                              && movedLength < currentLength - 1e-4f);

                            if (better)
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
                    step *= 0.55f;
                }
            }
        }
    }
}
