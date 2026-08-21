using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 항해 중에 조우를 일으키는 것. 해적 발동 지점도, 폭풍 구역 진입도 여기에 든다.
    ///
    /// 조우까지 기다려야 하는 구간은 언제나 건너뛸 수 있어야 한다. 그런데 종류마다
    /// 건너뛰기를 따로 만들면 새 이벤트를 더할 때 그 목록에 넣는 것을 빠뜨린다 —
    /// 실제로 폭풍을 지역 상태로 바꾸자 F10이 폭풍을 못 보게 됐다.
    ///
    /// 그래서 "다음 조우가 항로상 어디인가"만 묻고, 대답하는 쪽이 스스로 등록한다.
    /// 새 이벤트는 이 인터페이스만 구현하면 건너뛰기에 자동으로 포함된다.
    /// </summary>
    public interface IEncounterSource
    {
        /// <summary>
        /// 지금 위치 이후 가장 먼저 오는 조우의 항로상 거리(unit).
        /// 남은 조우가 없으면 false.
        /// </summary>
        bool TryGetNextEncounter(out float routeDistance, out string label);
    }

    /// <summary>
    /// 씬에 있는 조우 원천을 모아 "다음 조우"를 하나로 답한다.
    ///
    /// 지금은 테스트 단축키만 쓰지만, 정식 빌드에서 같은 것이 필요해지면
    /// (자동 항해 중 다음 사건까지 빨리 감기 같은 것) 이 함수를 그대로 쓰면 된다.
    /// </summary>
    public static class EncounterSchedule
    {
        /// <summary>가장 가까운 조우. 무엇이 일으키는지와 무관하게 하나로 답한다.</summary>
        public static bool TryGetNext(
            IEnumerable<IEncounterSource> sources, out float routeDistance, out string label)
        {
            routeDistance = float.PositiveInfinity;
            label = null;

            foreach (IEncounterSource source in sources)
            {
                if (source == null)
                {
                    continue;
                }

                if (source.TryGetNextEncounter(out float distance, out string name)
                    && distance < routeDistance)
                {
                    routeDistance = distance;
                    label = name;
                }
            }

            return label != null;
        }

        /// <summary>
        /// 진행도로 정해진 지점이 항로상 어느 거리인지 찾는다.
        ///
        /// 진행도는 목적지까지의 직선 거리로 재고 항로는 꺾인 폴리라인이라, 둘 사이에
        /// 닫힌 식이 없다. 우회가 심할수록 어긋나므로 항로를 따라 훑어 처음 넘어서는 곳을 잡는다.
        /// </summary>
        public static bool TryFindDistanceForProgress(
            VoyageRoute route, Vector3 destination, float contractDistance,
            float targetProgress, float fromDistance, out float routeDistance)
        {
            routeDistance = 0f;

            if (route == null || contractDistance <= 0f)
            {
                return false;
            }

            const int steps = 400;
            float span = route.Distance - fromDistance;
            if (span <= 0f)
            {
                return false;
            }

            Vector3 goal = new Vector3(destination.x, 0f, destination.z);

            for (int i = 1; i <= steps; i++)
            {
                float distance = fromDistance + span * i / steps;
                Vector3 point = route.PointAtDistance(distance);
                point.y = 0f;

                float progress = Mathf.Clamp01(1f - Vector3.Distance(point, goal) / contractDistance);
                if (progress >= targetProgress)
                {
                    routeDistance = distance;
                    return true;
                }
            }

            return false;
        }
    }
}
