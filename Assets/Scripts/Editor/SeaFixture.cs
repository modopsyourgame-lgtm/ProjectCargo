using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 검사가 쓰는 <b>합법인 시험 자리</b>를 만든다.
    ///
    /// 5-5에서 항로가 육지를 지나면 편집이 거부된다. 그러자 검사 여럿이 한꺼번에 걸렸다 —
    /// 전부 "축에서 300 옆" 같은 <b>고정 좌표</b>를 쓰고 있었고, 그 자리가 육지였다.
    /// 그러면 검사가 재려던 것(상한·재설정·진행도)이 아니라 "육지라서 거부됨"을 재게 된다.
    ///
    /// 자리마다 좌표를 손으로 옮기지 않는 이유가 있다. 6-4에서 목을 더 놓으면 육지가 늘고
    /// 그 자리들이 <b>다시</b> 걸린다. 그때 또 하나씩 찾아 옮기게 된다.
    /// 여기 모아 두면 한 번 고치면 전부 따라온다 — 이 덩어리에서 "같은 것을 여러 곳에서
    /// 정한" 자리를 여섯 번 찾았고, 그 값은 매번 같았다.
    /// </summary>
    internal static class SeaFixture
    {
        /// <summary>
        /// 항로의 <paramref name="fraction"/> 지점에서 옆으로 <paramref name="offset"/> 떨어진,
        /// <b>항로를 위법으로 만들지 않는</b> 자리.
        ///
        /// 그 자리가 육지에 걸리면 옆으로 더, 그래도 안 되면 반대쪽으로 훑는다.
        /// 끝내 못 찾으면 원래 자리를 낸다 — 못 찾았다는 사실은 부르는 쪽 판정이 드러낸다.
        /// </summary>
        public static Vector3 SidePoint(
            VoyageRoute route, LandMass land, float fraction, float offset)
        {
            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            Vector3 axis = (end - start).normalized;
            var side = new Vector3(-axis.z, 0f, axis.x);
            Vector3 anchor = Vector3.Lerp(start, end, fraction);

            Vector3 first = anchor + side * offset;
            if (land == null)
            {
                return first;
            }

            foreach (float sign in new[] { 1f, -1f })
            {
                for (float reach = Mathf.Abs(offset); reach <= 1600f; reach += 80f)
                {
                    Vector3 candidate = anchor + side * (sign * reach);
                    if (IsLegal(route, land, candidate))
                    {
                        return candidate;
                    }
                }
            }

            return first;
        }

        /// <summary>이 점을 항로에 넣어도 항로가 육지를 안 지나는가.</summary>
        public static bool IsLegal(VoyageRoute route, LandMass land, Vector3 candidate)
        {
            if (land == null)
            {
                return true;
            }

            List<Vector3> points = InsertAtNearest(route.Points, candidate);
            return !land.RouteCrossesLand(points) && !land.Contains(candidate);
        }

        /// <summary>
        /// <see cref="SidePoint"/>를 <b>합법 판정과 같은 자리에 끼운</b> 경유점 목록.
        ///
        /// SidePoint 는 "가장 가까운 구간에 끼웠을 때" 합법인 점을 고르는데, 부르는 쪽이 그 점을
        /// 목록 <b>끝</b>에 붙이면 다른 항로가 된다 — 바닥 항로 마지막 점(도착항 앞)까지 갔다가 항로
        /// 중간의 옆 점으로 되돌아오는 되짚기다. 바닥이 경유점 1개일 때는 둘이 같아 안 드러났고,
        /// ㉪ 뒤 3개가 되자 폴리라인 진행도 판정이 계획 5,611 → 실제 7,121 unit(+1,511)로 어긋났다.
        /// 그래서 점만 주지 않고 <b>끼운 목록</b>을 준다. 부르는 쪽은 이걸 그대로 SetWaypoints 한다.
        /// </summary>
        public static List<Vector3> WithSidePoint(
            VoyageRoute route, LandMass land, float fraction, float offset)
        {
            Vector3 candidate = SidePoint(route, land, fraction, offset);
            List<Vector3> points = InsertAtNearest(route.Points, candidate);

            // route.Points 는 출발·도착 항구를 양끝에 든다. 경유점 목록은 그 사이만이다.
            points.RemoveAt(points.Count - 1);
            points.RemoveAt(0);
            return points;
        }

        /// <summary>가장 가까운 구간에 끼워 넣는다 — RouteEditor 가 넣는 자리와 같게 본다.</summary>
        private static List<Vector3> InsertAtNearest(IReadOnlyList<Vector3> routePoints, Vector3 candidate)
        {
            var points = new List<Vector3>(routePoints);

            int best = 1;
            float bestDistance = float.PositiveInfinity;
            for (int i = 0; i < points.Count - 1; i++)
            {
                float d = Vector3.Distance(points[i], candidate)
                          + Vector3.Distance(candidate, points[i + 1])
                          - Vector3.Distance(points[i], points[i + 1]);

                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = i + 1;
                }
            }

            points.Insert(best, candidate);
            return points;
        }
    }
}
