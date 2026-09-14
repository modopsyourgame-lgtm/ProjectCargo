using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// <b>탐색이 출발점으로 쓸 모양.</b> <c>Tools/landprobe --rcsp</c> 가 만든다.
    ///
    /// ── 무엇인가 ────────────────────────────────────────────────────
    ///
    /// 노출과 경유점 수를 <b>상태의 좌표</b>로 넣고 푼 자원제약 최단경로다.
    /// 마디 자리(육지 꼭짓점·원 둘레·바다 격자)에 묶여 있어 그대로는 최선이 아니지만,
    /// <b>어느 목을 지나고 어느 원을 뚫는지</b>가 거기 있다.
    ///
    /// ── 왜 필요한가 ────────────────────────────────────────────────
    ///
    /// 무작위 재시작은 Singapore–Colombo 완전 우회에서 4,167 km 골짜기에 갇혔다.
    /// 자료의 답은 3,653.7 km 이고, 재시작 12,800번에서야 겨우 나왔다.
    ///
    /// 원인을 값으로 찾았다 — <b>답의 경유점이 장애물 둘레 위에 없다.</b>
    /// 둘레에만 후보를 두면 경유점 5개로 4,171 km 가 한계다. 열린 바다에도 후보를 깔면
    /// 3,731 km 가 나오고, 그 모양에서 출발한 탐색은 3,656 km 로 간다 (+2.4).
    ///
    /// ── 자료의 답을 씨앗으로 쓰는 것과 다르다 ──────────────────────
    ///
    /// 이 모양은 <b>기하로 따로 계산한 것</b>이다. 알려진 최선을 베낀 것이 아니라서,
    /// "탐색이 알려진 최선을 되찾는가"라는 물음이 그대로 살아 있다.
    /// 자료를 씨앗으로 넣으면 그 물음이 없어진다 — 그건 안 한다.
    /// </summary>
    public static class SeedShapes
    {
        /// <summary>모양 자료가 있는 곳.</summary>
        public const string Path = "Assets/Editor/SeedShapes.txt";

        /// <summary>모양 한 줄.</summary>
        public sealed class Entry
        {
            public string Origin;
            public string Destination;
            public int Events;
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
        private static string mapPrint;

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

                foreach (string raw in File.ReadAllLines(Path))
                {
                    string line = raw.Trim();
                    if (line.StartsWith("# 지도 "))
                    {
                        mapPrint = line.Substring("# 지도 ".Length).Trim();
                        continue;
                    }

                    if (line.Length == 0 || line[0] == '#')
                    {
                        continue;
                    }

                    string[] parts = line.Split('|');
                    if (parts.Length < 4)
                    {
                        Debug.LogWarning($"[모양] 줄을 못 읽었다 — {line}");
                        continue;
                    }

                    var entry = new Entry
                    {
                        Origin = parts[0],
                        Destination = parts[1],
                        Events = int.Parse(parts[2], CultureInfo.InvariantCulture),
                    };

                    foreach (string pair in parts[3].Split(';'))
                    {
                        if (pair.Length == 0) { continue; }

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

        /// <summary>머리에 적힌 지도 지문. 다르면 이 모양들은 다른 세계의 것이다.</summary>
        public static string MapPrint
        {
            get
            {
                _ = All;
                return mapPrint;
            }
        }

        /// <summary>그 쌍의 모양. 방향은 안 따진다.</summary>
        public static Entry Find(string a, string b, int events)
        {
            foreach (Entry entry in All)
            {
                if (entry.Events != events) { continue; }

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
