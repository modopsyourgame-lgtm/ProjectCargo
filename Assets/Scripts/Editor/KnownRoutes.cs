using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// <b>지금까지 발견된 가장 싼 항로들.</b> 검사 자료이자 씨앗 공급원이다.
    ///
    /// ── 왜 있나 ─────────────────────────────────────────────────────
    ///
    /// 완전 우회의 바닥을 <b>모른다.</b> Singapore–Colombo에서 재시작을 올리며 재 보면
    /// 값이 평평하다가 뚝 떨어지기를 반복한다 — 6400에서 4,167 → 4,029.5,
    /// 12800에서 다시 3,653.7. 절벽이 몇 개 더 있는지 알 방법이 없다.
    ///
    /// 그 상태에서 "재시작 N이면 충분하다"는 <b>쓸 수 없는 문장</b>이다. 평평함은 수렴의
    /// 증거가 아니기 때문이다(<see cref="RouteOptimizer.BalanceRestarts"/> 주석에 값이 있다).
    /// 대신 쓸 수 있는 문장이 하나 있다 — <b>"지금까지 발견된 것은 전부 되찾는다."</b>
    /// 그러려면 발견된 것을 어딘가 적어 둬야 하고, 그 파일이 이것이다.
    ///
    /// ── 두 가지로 쓴다 ──────────────────────────────────────────────
    ///
    ///   씨앗 — 굽는 자리와 균형 검사가 여기 담긴 항로에서 출발한다. 그래서 균형은
    ///          <b>탐색이 오늘 그 골짜기를 다시 찾아내는지와 무관하게</b> 이미 아는 최선 위에 선다.
    ///          이게 중요하다. 열거가 3,653.7을 못 찾는 것은 열거의 품질 문제이지,
    ///          균형이 4,167(513 km 비싼 값) 위에 서야 할 이유가 아니다.
    ///
    ///   판정 — 열거·탐색이 이 목록을 전부 되찾아야 통과한다
    ///          (<see cref="RouteOptimizerCheck"/>의 탐색 충분성 판정).
    ///          못 되찾으면 실패로 남지만 균형을 멈추지는 않는다.
    ///
    /// ── 완전 우회(조우 1회)와 노출 0은 <b>다른 항로다</b> ──────────────
    ///
    /// 같은 칸인데 항로가 전혀 다르다. <c>baseEvents = 1</c>이라
    /// <c>EventsFor = 1 + floor(통과/548)</c>이고, 통과 547 km도 통과 0 km도 <b>둘 다 조우 1회</b>다.
    /// 사다리의 맨 위 칸은 "통과를 547 아래로 내린다"이지 "구역을 안 지난다"가 아니다.
    ///
    ///   Singapore–Kolkata  조우 1회 2,948 km (통과 547)  /  노출 0  4,902 km (통과 0)
    ///
    /// 2,000 km 차이다. 2026-08-29에 이 둘을 같은 것으로 보고 "회피 비용표가 완전 우회 값과
    /// 어긋난다"고 판단할 뻔했다. 어긋난 게 아니라 <b>다른 것을 재고 있었다.</b>
    /// 그래서 이 파일은 목표(<see cref="Entry.Events"/>)를 줄마다 함께 담는다 —
    /// 0은 노출 0, 1은 조우 1회다. 목표를 안 보고 거리만 견주면 같은 실수를 반복한다.
    /// ── 폭 판정과의 관계 ────────────────────────────────────────────
    ///
    /// 칸 폭 판정(<see cref="BalanceLeverSweep"/>)과 <b>일부러 갈라 두었다.</b>
    /// 예전에는 폭 판정 하나가 두 가지를 동시에 주장했다 — "칸 간격이 넓다"와 "탐색이 충분했다".
    /// 뒤엣것은 아무도 안 봤고, 그래서 <b>탐색이 약할수록 검사가 안심하는</b> 구조였다.
    /// 실제로 열거가 4,167만 찾았을 때 D가 1,392로 잡혀 폭 판정이 넉넉히 통과했다.
    /// 못 찾은 것이 통과의 근거가 된 것이다. 지금은 그 주장을 이 파일이 따로 진다.
    /// </summary>
    internal static class KnownRoutes
    {
        /// <summary>
        /// 파일 자리. <c>Assets/</c> 안에 두는 이유는 씬을 굽는 자리와 검사가 둘 다 읽기 때문이다.
        /// Tools/landprobe --known 이 만든다. 손으로 고치지 말 것.
        /// </summary>
        public const string Path = "Assets/Editor/KnownRoutes.txt";

        /// <summary>한 줄. 어떤 쌍에서 어떤 목표로 찾은 최선 항로와 그 출처.</summary>
        public sealed class Entry
        {
            public string Origin;
            public string Destination;

            /// <summary>
            /// 이 항로가 목표한 조우 횟수.
            ///
            ///   1 — 완전 우회. 구역을 <b>547 km까지 지나도 된다</b> (그래도 조우는 1회).
            ///   0 — 노출 0. 구역을 <b>아예 안 지난다.</b>
            ///
            /// 둘은 같은 칸이지만 전혀 다른 항로다. 자세한 것은 이 클래스 주석에 있다.
            /// </summary>
            public int Events;

            public float RouteKm;
            public float InsideKm;

            /// <summary>어떻게 찾았는지. 값만 남고 근거가 사라지는 것을 막는다.</summary>
            public string Source;

            public List<Vector3> Waypoints = new List<Vector3>();

            /// <summary>
            /// <paramref name="from"/>에서 출발하는 방향으로 놓은 경유점. Find 는 순서를 안 가리는데
            /// 경유점 목록은 순서가 있다 — 반대 방향 계약에 담긴 순서 그대로 넘기면 뒤집힌 씨앗(또는 지그재그)이 된다.
            /// ContractBaseline.Entry.WaypointsFrom 과 같은 모양이다 (2026-09-15).
            /// </summary>
            public List<Vector3> WaypointsFrom(string from)
            {
                if (from == Origin)
                {
                    return Waypoints;
                }

                var reversed = new List<Vector3>(Waypoints);
                reversed.Reverse();
                return reversed;
            }
        }

        private static List<Entry> cache;

        /// <summary>파일 맨 앞의 주석 줄들. 다시 쓸 때 그대로 되돌린다.</summary>
        private static List<string> header = new List<string>();

        /// <summary>파일을 읽는다. 없으면 빈 목록 — 없다는 사실은 부르는 쪽이 판정한다.</summary>
        public static List<Entry> All
        {
            get
            {
                if (cache != null)
                {
                    return cache;
                }

                cache = new List<Entry>();
                if (!File.Exists(Path))
                {
                    return cache;
                }

                header = new List<string>();
                bool stillHeader = true;

                foreach (string raw in File.ReadAllLines(Path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#')
                    {
                        if (stillHeader)
                        {
                            header.Add(raw);
                        }

                        continue;
                    }

                    stillHeader = false;

                    string[] parts = line.Split('|');
                    if (parts.Length < 7)
                    {
                        Debug.LogWarning($"[알려진항로] 줄을 못 읽었다 — {line}");
                        continue;
                    }

                    var entry = new Entry
                    {
                        Origin = parts[0],
                        Destination = parts[1],
                        Events = int.Parse(parts[2], CultureInfo.InvariantCulture),
                        RouteKm = float.Parse(parts[3], CultureInfo.InvariantCulture),
                        InsideKm = float.Parse(parts[4], CultureInfo.InvariantCulture),
                        Source = parts[5],
                    };

                    foreach (string pair in parts[6].Split(';'))
                    {
                        if (pair.Length == 0)
                        {
                            continue;
                        }

                        string[] xz = pair.Split(',');
                        entry.Waypoints.Add(new Vector3(
                            float.Parse(xz[0], CultureInfo.InvariantCulture), 0f,
                            float.Parse(xz[1], CultureInfo.InvariantCulture)));
                    }

                    cache.Add(entry);
                }

                return cache;
            }
        }

        /// <summary>다시 읽게 한다. 파일을 새로 기록한 뒤에 부른다.</summary>
        public static void Forget() => cache = null;

        /// <summary>
        /// 더 싼 항로를 찾았을 때 자료에 담는다. <b>더 싼 것만 담는다 — 규칙이 느슨해질 수 없다.</b>
        ///
        /// 왜 자동으로 쓰나 — 로그로만 남기고 사람이 나중에 <c>--known</c>을 다시 돌리는 구조는,
        /// 그 사이에 아무도 안 돌리면 판정이 <b>이미 넘어선 기준</b>으로 통과한다.
        /// 이 덩어리에서 다섯 번째로 같은 모양이다: 표시가 안 나거나, 나더라도 아무도 안 보면
        /// 무음과 같다. 그래서 사람 손을 빼고 파일이 스스로 자라게 한다.
        ///
        /// 그런데 <b>쓴 실행 자체는 통과시키면 안 된다.</b> 검사가 자기가 재는 자료를 고쳐
        /// 통과하는 것은 검사가 아니다. 그래서 담되 그 실행은 실패로 남긴다 —
        /// 다시 돌리면 통과한다. 담는 것과 통과하는 것을 갈라 둔다.
        ///
        /// 방향이 한쪽뿐이라 안전하다. 더 싼 것만 들어오므로 기준은 <b>빡빡해지기만</b> 한다.
        /// </summary>
        /// <returns>실제로 담았으면 true.</returns>
        public static bool Improve(
            string origin, string destination, int events,
            float routeKm, float insideKm, List<Vector3> waypoints, string source)
        {
            Entry existing = Find(origin, destination, events);
            if (existing != null && routeKm >= existing.RouteKm)
            {
                return false;
            }

            if (existing == null)
            {
                existing = new Entry { Origin = origin, Destination = destination, Events = events };
                All.Add(existing);
            }

            existing.RouteKm = routeKm;
            existing.InsideKm = insideKm;
            existing.Source = source;
            existing.Waypoints = new List<Vector3>(waypoints);

            Write();
            return true;
        }

        private static void Write()
        {
            var text = new System.Text.StringBuilder();

            if (header.Count == 0)
            {
                text.Append("# 알려진 최선 항로. 검사 자료이자 씨앗 공급원이다.\n");
                text.Append("# 형식: 출발|도착|목표조우|항행km|구역km|출처|경유점 x,z;x,z;...\n");
            }

            foreach (string line in header)
            {
                text.Append(line).Append('\n');
            }

            text.Append('\n');

            foreach (Entry entry in All)
            {
                var points = new List<string>();
                foreach (Vector3 p in entry.Waypoints)
                {
                    points.Add(p.x.ToString("R", CultureInfo.InvariantCulture) + "," +
                               p.z.ToString("R", CultureInfo.InvariantCulture));
                }

                text.Append(entry.Origin).Append('|')
                    .Append(entry.Destination).Append('|')
                    .Append(entry.Events.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(entry.RouteKm.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                    .Append(entry.InsideKm.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                    .Append(entry.Source).Append('|')
                    .Append(string.Join(";", points))
                    .Append('\n');
            }

            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            File.WriteAllText(Path, text.ToString(), new System.Text.UTF8Encoding(false));
        }

        /// <summary>이 쌍·이 목표의 알려진 최선. 없으면 null.</summary>
        /// <summary>
        /// 머리에 적힌 지도 지문. <b>적혀만 있고 아무도 안 읽던 칸이었다.</b>
        ///
        /// 예전에는 씬 파일 SHA1이 적혀 있었는데 읽는 자리가 없었다.
        /// 그래서 육지가 들어온 뒤에도 자료가 어느 지도의 것인지 물을 수 없었다.
        /// 지금은 Tools/landprobe --verify 가 값으로 확인하고 찍고,
        /// RouteOptimizerCheck 가 지금 지도와 같은지 판정한다.
        /// </summary>
        public static string MapPrint
        {
            get
            {
                _ = All;   // 머리를 읽어 두게 한다
                if (header == null) { return null; }

                foreach (string line in header)
                {
                    string tidy = line.Trim();
                    if (tidy.StartsWith("# 지도 "))
                    {
                        return tidy.Substring("# 지도 ".Length).Trim();
                    }
                }

                return null;
            }
        }

        public static Entry Find(string a, string b, int events)
        {
            foreach (Entry entry in All)
            {
                if (entry.Events != events)
                {
                    continue;
                }

                if ((entry.Origin == a && entry.Destination == b)
                    || (entry.Origin == b && entry.Destination == a))
                {
                    return entry;
                }
            }

            return null;
        }
    }
}
