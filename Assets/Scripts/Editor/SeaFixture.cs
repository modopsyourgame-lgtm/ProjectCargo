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
            VoyageRoute route, LandMass land, float fraction, float offset) =>
            SidePoint(route, land, null, fraction, offset);

        /// <summary>
        /// <see cref="SidePoint(VoyageRoute, LandMass, float, float)"/>와 같되, <b>항해 중인 배</b>가 찍을 자리다.
        ///
        /// RouteEditor.AddWaypoint 는 점을 끼우기 <b>전에</b> 항로를 배 자리에서 다시 잇는다(출발점 = 배, 지나온 경유점
        /// 버림). 그러니 합법인지도 그 항로에서 물어야 한다 — 편집과 같은 항로, 같은 구간 규칙(RouteEditor.NearestSegment)으로.
        /// 자가 다르면 검사가 재려던 것 대신 자의 차이를 잰다 (2026-09-15 바닥 항로 10% 에서 셋이 한꺼번에 갈렸다 —
        /// 닻이 직선 위·구간 규칙이 다름·재설정 전 항로로 물음 — 그래서 예측은 합법인데 편집은 377 km 로 거부했다).
        /// </summary>
        public static Vector3 SidePoint(
            VoyageRoute route, LandMass land, ShipController ship, float fraction, float offset)
        {
            // 닻은 <b>항로 위</b> 지점이다 — 두 항구를 잇는 직선의 지점이 아니다. 바닥 항로는 꺾여 있어 직선의 10% 는
            // 수마트라 위이고, 거기서 옆으로 1,600 까지 훑어도 합법인 자리가 없었다(RouteRebaseCheck 10%, 2026-09-15).
            // 경유점이 없는 항로에서는 둘이 같다.
            float along = route.Distance * fraction;
            Vector3 anchor = route.PointAtDistance(along);
            Vector3 axis = route.DirectionAtDistance(along).normalized;
            var side = new Vector3(-axis.z, 0f, axis.x);
            anchor = new Vector3(anchor.x, 0f, anchor.z);

            Vector3 first = anchor + side * offset;
            if (land == null)
            {
                return first;
            }

            IReadOnlyList<Vector3> points = ship != null ? PointsAfterRebase(route, ship) : route.Points;

            // 바깥으로 훑고, 없으면 안쪽으로도 훑는다. 말라카 해협에서는 항로 옆 400 이 양쪽 다 육지라(수마트라·말레이 반도)
            // 바깥으로만 훑으면 합법인 자리가 없다(바닥 항로 10%, 2026-09-15). 옆으로 얼마나 벗어났는지는 이 자리들이
            // 재는 것이 아니다 — 재는 것은 "합법인 점을 하나 찍었을 때"다.
            var reaches = new List<float>();
            for (float reach = Mathf.Abs(offset); reach <= 1600f; reach += 80f) { reaches.Add(reach); }
            for (float reach = Mathf.Abs(offset) - 40f; reach >= 40f; reach -= 40f) { reaches.Add(reach); }

            foreach (float reach in reaches)
            {
                foreach (float sign in new[] { 1f, -1f })
                {
                    Vector3 candidate = anchor + side * (sign * reach);
                    if (IsLegal(points, land, candidate))
                    {
                        return candidate;
                    }
                }
            }

            return first;
        }

        /// <summary>이 점을 항로에 넣어도 항로가 육지를 안 지나는가.</summary>
        public static bool IsLegal(VoyageRoute route, LandMass land, Vector3 candidate) =>
            IsLegal(route.Points, land, candidate);

        private static bool IsLegal(IReadOnlyList<Vector3> routePoints, LandMass land, Vector3 candidate)
        {
            if (land == null)
            {
                return true;
            }

            List<Vector3> points = InsertAtNearest(routePoints, candidate);
            return !land.RouteCrossesLand(points) && !land.Contains(candidate);
        }

        /// <summary>
        /// 배 자리에서 다시 이은 뒤의 항로 점들 — [배, 아직 안 지난 경유점…, 도착점].
        /// ShipController.RebaseRouteToShip 과 같은 자로 지나온 점을 가른다(누적 거리 ≤ 진척이면 지나온 것).
        /// </summary>
        private static IReadOnlyList<Vector3> PointsAfterRebase(VoyageRoute route, ShipController ship)
        {
            Vector3 here = ship.transform.position;
            var points = new List<Vector3> { new Vector3(here.x, 0f, here.z) };
            IReadOnlyList<float> cumulative = route.CumulativeDistances;
            for (int j = 0; j < route.waypoints.Count; j++)
            {
                if (j + 1 < cumulative.Count && cumulative[j + 1] <= ship.TraveledDistance)
                {
                    continue;
                }

                points.Add(route.waypoints[j]);
            }

            points.Add(route.EndPoint);
            return points;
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

        /// <summary>
        /// 가장 가까운 구간에 끼워 넣는다 — <b>RouteEditor 와 같은 자</b>(<see cref="RouteEditor.NearestSegment"/>).
        /// 처음에는 여기서 "우회가 가장 적게 느는 구간"으로 골랐는데 편집은 "수직 거리가 가장 짧은 구간"에 넣는다.
        /// 둘이 갈리는 점에서 예측은 합법, 편집은 거부가 났다(RouteRebaseCheck 10%, 2026-09-15). 자를 하나로 모은다.
        /// </summary>
        private static List<Vector3> InsertAtNearest(IReadOnlyList<Vector3> routePoints, Vector3 candidate)
        {
            var points = new List<Vector3>(routePoints);
            points.Insert(RouteEditor.NearestSegment(points, candidate) + 1, candidate);
            return points;
        }
    }
}
