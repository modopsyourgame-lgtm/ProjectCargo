using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 계약마다 <b>갈 수 있는 가장 짧은 항로</b>를 담아 둔다. 씬에 구워 넣는다.
    ///
    /// 육지가 들어오기 전에는 이런 것이 필요 없었다 — 두 항구를 잇는 직선이 곧 가장 짧은 항로였고,
    /// 그래서 "직진"이 여러 곳에서 각자 직선을 그어 쓰고 있었다. 지금은 15쌍 중 4쌍에서
    /// 그 직선이 육지를 가로지른다. 아무도 갈 수 없는 길이고, 그 길로 잰 값은 거짓이다.
    ///
    /// 바닥 항로는 탐색으로만 나온다. 그런데 탐색은 비싸다 — 계약 화면이 목록을 그릴 때마다
    /// 돌릴 수 있는 것이 아니다. 그래서 <b>구울 때 한 번 구해 여기 담고, 쓰는 쪽은 읽기만 한다.</b>
    ///
    /// 읽는 쪽이 다섯이다.
    ///   계약 화면 — 예상 조우·구역 통과·폭풍 통과. <b>런타임이라 이게 캐시를 씬에 두는 이유다.</b>
    ///   위험 구역 검사 — 사다리의 바닥 칸
    ///   폭풍 균형 검사 — 표 1의 "통과" 갈래와 표 2의 진입 지점
    ///   지렛대 검사 — 조우 상한을 재는 기준
    ///   기준값 덤프 — "직진" 행
    ///
    /// 그리고 최저 우회 탐색이 이 항로를 <b>초기 씨앗</b>으로 쓴다. 무작위 출발만으로는
    /// 깊고 좁은 골짜기를 매번 다시 찾아야 하는데, 바닥 항로는 언제나 합법이라 안전한 출발점이다.
    ///
    /// <b>지도가 바뀌면 이 값은 조용히 거짓이 된다.</b> 항구를 옮기거나 육지 꼭짓점을 하나
    /// 건드리면 바닥 항로가 달라지는데 담긴 값은 그대로다. 그래서 만들 때 쓴 입력의 지문을
    /// 함께 담고, 검사가 살아 있는 씬에서 지문을 다시 계산해 대조한다 —
    /// world.json이 씬 해시를 들고 다니는 것과 같은 방식이다.
    /// </summary>
    public class ContractBaseline : MonoBehaviour
    {
        /// <summary>한 쌍의 바닥 항로.</summary>
        [Serializable]
        public class Entry
        {
            public string origin;
            public string destination;

            [Tooltip("바닥 항로의 경유점. 비어 있으면 직선이 곧 바닥이다")]
            public List<Vector3> waypoints = new List<Vector3>();

            [Tooltip("바닥 항로의 항행 거리 (km)")]
            public float routeKm;

            [Tooltip("바닥 항로가 위험 구역 안을 지나는 거리 (km)")]
            public float insideKm;

            [Tooltip("바닥 항로가 폭풍 구역 안을 지나는 거리 (km)")]
            public float stormKm;

            [Tooltip("바닥 항로에서 예상되는 조우 횟수")]
            public int events;

            /// <summary>
            /// 완전 우회 탐색의 <b>출발점</b>. 이름 그대로 씨앗이고, <b>값이 아니다.</b>
            ///
            /// 왜 필요한가 — 바닥 항로와 다른 골짜기이기 때문이다. Singapore–Colombo에서 바닥은
            /// 해협을 지나 곶을 돌지만 완전 우회는 <b>순다 해협으로 수마트라를 통째로 돈다.</b>
            /// 깊고 좁아 무작위 출발이 그 근처에 떨어져야 찾는다. 매번 다시 찾느라
            /// 균형 검사가 80분을 쓴다. 한 번 찾아 두고 거기서 시작하면 된다.
            ///
            /// <b>이 항로의 길이는 일부러 담지 않는다.</b> 담아 두면 균형 검사가 편의상 집어 쓰기
            /// 쉬운데, 이건 재시작 400짜리라 최저가 아니다. 균형은 1600으로 <b>스스로</b> 재야 한다 —
            /// 씨앗과 값을 한 자리에 두면 언젠가 섞인다. 그래서 섞일 수 있는 필드를 없앴다.
            /// 굽는 자리의 로그는 그때그때 재서 찍는다.
            ///
            /// 바닥 항로(<see cref="waypoints"/>)도 씨앗으로 함께 쓴다. 언제나 합법이라 손해가 없다.
            /// </summary>
            public List<Vector3> fullDetourSeed = new List<Vector3>();

            /// <summary>직선이 곧 바닥인지. 경유점이 없으면 그렇다.</summary>
            public bool IsStraight => waypoints == null || waypoints.Count == 0;

            /// <summary>
            /// <paramref name="from"/>에서 출발하는 방향으로 놓은 경유점.
            ///
            /// 캐시는 쌍마다 한 줄이고 그 줄은 <see cref="origin"/>→<see cref="destination"/> 순서로 담겼다.
            /// <see cref="ContractBaseline.Find"/>는 순서를 안 가리므로, 반대 방향 계약(예: Colombo→Singapore)에
            /// 담긴 순서 그대로 얹으면 배가 도착항 앞 점으로 먼저 갔다가 출발항 앞 점으로 되돌아오는
            /// <b>지그재그</b>가 된다. 경유점이 하나면 방향이 없어 안 드러나고, 둘 이상이면 드러난다.
            /// 2026-09-14 검토가 잡았다 — 첫 계약은 늘 Singapore 출발이라 배치 검사가 못 봤다.
            /// </summary>
            public List<Vector3> WaypointsFrom(string from) => Oriented(waypoints, from);

            /// <inheritdoc cref="WaypointsFrom"/>
            public List<Vector3> FullDetourSeedFrom(string from) => Oriented(fullDetourSeed, from);

            private List<Vector3> Oriented(List<Vector3> points, string from)
            {
                if (points == null || from == origin)
                {
                    return points;
                }

                var reversed = new List<Vector3>(points);
                reversed.Reverse();
                return reversed;
            }
        }

        public List<Entry> entries = new List<Entry>();

        /// <summary>
        /// 만들 때 쓴 입력의 지문. 항구 좌표 · 육지 꼭짓점 · 위험/폭풍 원에서 낸다.
        /// 살아 있는 씬에서 다시 계산한 값과 다르면 담긴 항로는 못 믿는다.
        /// </summary>
        public string fingerprint;

        /// <summary>두 항구 사이의 바닥 항로. 순서는 상관없다. 없으면 null.</summary>
        public Entry Find(string a, string b)
        {
            foreach (Entry entry in entries)
            {
                if ((entry.origin == a && entry.destination == b)
                    || (entry.origin == b && entry.destination == a))
                {
                    return entry;
                }
            }

            return null;
        }

        /// <summary>
        /// 바닥 항로를 정하는 입력의 지문.
        ///
        /// 항구가 어디 있고, 육지가 어디까지고, 원이 어디 있는지 — 이 셋이 바닥 항로를 정한다.
        /// 단가나 화물은 안 들어간다. 그것들이 바뀌어도 항로는 그대로이기 때문이다.
        ///
        /// 부동소수를 <b>비트 그대로</b> 섞는다. 소수점 아래가 한 자리만 달라져도 다른 지문이
        /// 나와야 한다 — 실제로 항구 좌표가 넷째 자리에서 다른 것만으로 완전 우회가
        /// 2,870에서 2,889 km로 간 적이 있다.
        /// </summary>
        public static string Fingerprint(
            PortRegistry ports, LandMass land, DangerZone zone, StormZone storm)
        {
            // FNV-1a 64비트. 외부 의존 없이 결정적이면 된다.
            ulong hash = 14695981039346656037UL;

            void Mix(float value)
            {
                uint bits = (uint)BitConverter.SingleToInt32Bits(value);
                for (int i = 0; i < 4; i++)
                {
                    hash ^= (byte)(bits >> (i * 8));
                    hash *= 1099511628211UL;
                }
            }

            void MixPoint(Vector3 point)
            {
                Mix(point.x);
                Mix(point.z);
            }

            if (ports != null)
            {
                foreach (PortMarker port in ports.ports)
                {
                    if (port != null)
                    {
                        MixPoint(port.Position);
                    }
                }
            }

            if (land != null)
            {
                foreach (LandMass.Polygon polygon in land.polygons)
                {
                    foreach (Vector3 vertex in polygon.vertices)
                    {
                        MixPoint(vertex);
                    }
                }
            }

            if (zone != null)
            {
                foreach (DangerZone.Circle circle in zone.circles)
                {
                    MixPoint(circle.center);
                    Mix(circle.radius);
                }

                Mix(zone.kilometresPerEvent);
                Mix(zone.baseEvents);
                Mix(zone.maxEvents);
            }

            if (storm != null)
            {
                foreach (DangerZone.Circle circle in storm.circles)
                {
                    MixPoint(circle.center);
                    Mix(circle.radius);
                }
            }

            return hash.ToString("x16");
        }

        /// <summary>지문이 살아 있는 씬과 맞는지. 안 맞으면 왜 안 맞는지를 문장으로 낸다.</summary>
        public bool Matches(
            PortRegistry ports, LandMass land, DangerZone zone, StormZone storm,
            out string complaint)
        {
            string now = Fingerprint(ports, land, zone, storm);
            if (now == fingerprint)
            {
                complaint = null;
                return true;
            }

            complaint = $"지도가 바뀌었다 — 담긴 지문 {fingerprint} / 지금 {now}. " +
                        "씬을 다시 구워야 바닥 항로가 맞는다 " +
                        "(항구·육지·원 중 하나가 움직이면 바닥 항로가 달라진다)";
            return false;
        }
    }
}
