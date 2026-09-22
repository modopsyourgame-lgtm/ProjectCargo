using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 해적이 자주 나오는 구역. 항로가 이 안을 얼마나 지나느냐로 조우 횟수가 정해진다.
    ///
    /// 우회는 못하는 사람의 보험이고 직진은 잘하는 사람의 수익이다.
    /// 구역을 하나가 아니라 셋으로 나눈 이유는 그 사이에 한 칸을 더 만들기 위해서다 —
    /// 전부 피하거나 전부 통과하는 두 갈래뿐이면 판단이 한 번에 끝난다.
    /// 하나만 피하는 선택이 생기면 완전 우회 · 부분 우회 · 직진 세 칸이 되고,
    /// 실력이 늘수록 한 칸씩 옮겨 가는 길이 된다.
    ///
    /// 바깥 두 구역이 항구 가까이 붙어 있는 것은 의도다. 항구에서 먼 구역은
    /// 지렛대가 길어 거의 공짜로 비켜 갈 수 있다 — 그러면 우회가 대가 없는 정답이 된다.
    /// </summary>
    public class DangerZone : MonoBehaviour
    {
        /// <summary>구역 하나. 인스펙터에서 직접 만지라고 전부 공개한다.</summary>
        [Serializable]
        public class Circle
        {
            public string name = "구역";
            public Vector3 center;
            public float radius = 450f;
        }

        public VoyageRoute route;

        [Tooltip("위험 구역들. 서로 겹치지 않아야 통과 거리가 두 번 세어지지 않는다")]
        public List<Circle> circles = new List<Circle>();

        [Header("조우 횟수")]
        [Tooltip("어디로 가든 최소 이만큼은 만난다")]
        public int baseEvents = 1;

        [Tooltip("구역 통과 거리 이만큼마다 조우가 하나 늘어난다 (km)")]
        public float kilometresPerEvent = 548f;

        [Tooltip("조우 횟수 상한")]
        // 이 기본값은 새로 붙인 컴포넌트가 굽기 전까지 드는 값일 뿐이다. 진짜 값은
        // VoyageSceneBuilder.DangerMaxEvents(런타임 어셈블리라 여기서 직접 참조는 못 한다)가
        // 굽는 순간 씬에 박아 넣는다. 두 값이 갈라지면 SceneDefaultsCheck가 잡는다 —
        // 2026-09-22, DangerWorstInsideKm 2097→2223으로 maxEvents가 5→6이 될 때
        // 여기를 안 맞춰서 실제로 걸렸다. 같은 것을 두 곳에서 정한 여덟 번째다
        // (SilentShapes ⑨ — 못 합치면 판정으로 묶는다). 씬 값을 고칠 때는 항상 이 줄도 같이 볼 것.
        public int maxEvents = 6;

        /// <summary>통과 거리를 조우 수로 바꿀 때의 반올림 방식.</summary>
        public enum Rounding
        {
            Floor,
            Round,
        }

        public Rounding rounding = Rounding.Floor;

        /// <summary>지금 항로가 구역 안을 지나는 거리 (km).</summary>
        public float InsideDistance => MeasureInside(route.Points);

        /// <summary>
        /// "노출 0" 항로를 찾을 때 탐색에 주는 한계이자, 찾은 항로가 정말 노출 0 인지 판정하는 문턱 (km).
        ///
        /// <b>한 자리에서만 정한다.</b> 2026-09-14 까지 이 수는 두 곳에 있었다 — Unity 검사(DangerZoneCheck)는
        /// 0.08, landprobe(--known·--recover·측정 모드들)는 1. 같은 것을 두 곳에서 정한 일곱 번째였다.
        /// 같은 "노출 0"을 두 자로 재면 한쪽이 합격시킨 항로를 다른 쪽이 떨어뜨린다.
        ///
        /// 엄격한 쪽(0.08)으로 맞췄다. 근거: 항행 4,236 km 에서 중간 눈금을 0.500 ±0.01 안에 두려면 노출이
        /// 0.0865 km 아래여야 하고 그 아래의 둥근 수다. 반지름 325 km 원에서 0.08 km 의 통과 거리는 침투
        /// 2.5 mm(c²/8R) — 그 좌표의 float32 한 눈금(약 120 mm)보다 곱다. 그래서 여기서 "0"은 "식이 0 을
        /// 냈다"이지 "기하가 mm 로 맞았다"가 아니다. KnownRoutes 의 노출 0 15줄은 전부 구역 0 이라 이 안에 든다.
        ///
        /// landprobe 는 이 파일을 그대로 링크해 같은 기호를 쓴다. --recover 도장에 이 값을 적고
        /// RouteOptimizerCheck 가 지금 코드의 값과 대조한다 — 옛 하네스로 찍은 도장이 남지 않게.
        /// </summary>
        public const float ZeroExposureKm = 0.08f;

        /// <summary>지금 항로에서 예상되는 조우 횟수.</summary>
        public int ExpectedEvents => EventsFor(InsideDistance);

        /// <summary>통과 거리에 대응하는 조우 횟수.</summary>
        public int EventsFor(float insideDistance)
        {
            if (kilometresPerEvent <= 0f)
            {
                return baseEvents;
            }

            float quotient = insideDistance / kilometresPerEvent;
            int extra = rounding == Rounding.Floor
                ? Mathf.FloorToInt(quotient)
                : Mathf.RoundToInt(quotient);

            return Mathf.Clamp(baseEvents + Mathf.Max(0, extra), baseEvents, maxEvents);
        }

        /// <summary>
        /// 폴리라인이 구역 안을 지나는 총 길이. 겹치는 자리는 한 번만 센다.
        ///
        /// 원마다 따로 재서 더하면 두 구역이 겹친 자리를 두 번 센다. 그러면 같은 항로가
        /// 구역 배치에 따라 다른 값을 내고, 화면에 보이는 붉은 넓이와 셈이 어긋난다.
        /// 3-6에서 겹침을 아예 금지했던 것도 이 때문이었는데, 금지하면 원을 크게 키울 수 없어
        /// 우회가 너무 싸진다. 합집합으로 세면 겹쳐도 값이 정확해진다.
        /// </summary>
        public float MeasureInside(IReadOnlyList<Vector3> points)
        {
            float total = 0f;
            for (int i = 0; i < points.Count - 1; i++)
            {
                total += UnionInside(points[i], points[i + 1]);
            }

            return total;
        }

        /// <summary>선분 하나가 모든 구역의 합집합 안에 있는 길이.</summary>
        public float UnionInside(Vector3 from, Vector3 to)
        {
            float length = Vector3.Distance(
                new Vector3(from.x, 0f, from.z), new Vector3(to.x, 0f, to.z));
            if (length < 1e-6f || circles.Count == 0)
            {
                return 0f;
            }

            spans ??= new List<Vector2>();
            spans.Clear();

            foreach (Circle circle in circles)
            {
                if (SegmentSpan(circle.center, circle.radius, from, to, out Vector2 span))
                {
                    spans.Add(span);
                }
            }

            if (spans.Count == 0)
            {
                return 0f;
            }

            spans.Sort((a, b) => a.x.CompareTo(b.x));

            float covered = 0f;
            float low = spans[0].x;
            float high = spans[0].y;

            for (int i = 1; i < spans.Count; i++)
            {
                if (spans[i].x > high)
                {
                    covered += high - low;
                    low = spans[i].x;
                    high = spans[i].y;
                }
                else if (spans[i].y > high)
                {
                    high = spans[i].y;
                }
            }

            covered += high - low;
            return covered * length;
        }

        // 합집합 계산에서 매 프레임 새 리스트를 만들지 않도록 재사용한다.
        private List<Vector2> spans;

        /// <summary>선분이 원을 지나는 구간을 0~1 매개변수로. 지나지 않으면 false.</summary>
        public static bool SegmentSpan(
            Vector3 center, float radius, Vector3 from, Vector3 to, out Vector2 span)
        {
            span = Vector2.zero;

            Vector2 a = new Vector2(from.x, from.z);
            Vector2 b = new Vector2(to.x, to.z);
            Vector2 c = new Vector2(center.x, center.z);

            Vector2 d = b - a;
            float qa = Vector2.Dot(d, d);
            if (qa < 1e-12f)
            {
                return false;
            }

            Vector2 f = a - c;
            float qb = 2f * Vector2.Dot(f, d);
            float qc = Vector2.Dot(f, f) - radius * radius;

            float discriminant = qb * qb - 4f * qa * qc;
            if (discriminant <= 0f)
            {
                return false;
            }

            float root = Mathf.Sqrt(discriminant);
            float enter = Mathf.Max(0f, (-qb - root) / (2f * qa));
            float exit = Mathf.Min(1f, (-qb + root) / (2f * qa));

            if (exit <= enter)
            {
                return false;
            }

            span = new Vector2(enter, exit);
            return true;
        }

        /// <summary>
        /// 항로 시작부터 <paramref name="distance"/>까지의 통과 거리 (km).
        /// 배가 <b>여기까지 오는 동안 위험을 얼마나 지났는가</b>이다.
        ///
        /// 프레임마다 더해 쌓지 않고 위치에서 그때그때 낸다. 쌓아 두면 배를 순간이동시키는
        /// 배치 검사에서 값이 어긋나고, 항로를 다시 그렸을 때 지나온 몫도 다시 세어야 한다.
        /// ShipController.Progress가 위치에서 나오는 것과 같은 성질로 맞춘 것이다.
        /// </summary>
        public float MeasureInsideUpTo(VoyageRoute route, float distance)
        {
            if (route == null || distance <= 0f)
            {
                return 0f;
            }

            IReadOnlyList<Vector3> points = route.Points;
            IReadOnlyList<float> cumulative = route.CumulativeDistances;

            prefix ??= new List<Vector3>();
            prefix.Clear();
            prefix.Add(points[0]);

            for (int i = 1; i < points.Count; i++)
            {
                if (cumulative[i] >= distance)
                {
                    prefix.Add(route.PointAtDistance(distance));
                    break;
                }

                prefix.Add(points[i]);
            }

            return MeasureInside(prefix);
        }

        // 앞부분 폴리라인을 매 프레임 새로 만들지 않도록 재사용한다.
        private List<Vector3> prefix;

        /// <summary>이 구역 하나만 놓고 본 통과 거리.</summary>
        public float MeasureInside(Circle circle, IReadOnlyList<Vector3> points)
        {
            float total = 0f;
            for (int i = 0; i < points.Count - 1; i++)
            {
                total += SegmentInside(circle, points[i], points[i + 1]);
            }

            return total;
        }

        /// <summary>
        /// 선분이 구역 안에 있는 길이. 높이는 무시하고 평면에서 푼다.
        ///
        /// |a + t·d − c|² = r² 를 t에 대해 풀어 [0,1]과 겹치는 구간의 길이를 낸다.
        /// 선분을 잘게 쪼개 세는 방법도 있지만, 통과 거리가 조우 수의 경계와 맞닿아 있어
        /// 근삿값을 쓰면 같은 항로가 프레임마다 다른 횟수를 낸다.
        /// </summary>
        public float SegmentInside(Circle circle, Vector3 from, Vector3 to)
        {
            return SegmentInside(circle.center, circle.radius, from, to);
        }

        /// <summary>원 하나와 선분의 겹침 길이. 폭풍 구역도 같은 계산을 쓴다.</summary>
        public static float SegmentInside(Vector3 center, float radius, Vector3 from, Vector3 to)
        {
            Vector2 a = new Vector2(from.x, from.z);
            Vector2 b = new Vector2(to.x, to.z);
            Vector2 c = new Vector2(center.x, center.z);

            Vector2 d = b - a;
            float length = d.magnitude;
            if (length < 1e-6f)
            {
                return 0f;
            }

            Vector2 f = a - c;
            float qa = Vector2.Dot(d, d);
            float qb = 2f * Vector2.Dot(f, d);
            float qc = Vector2.Dot(f, f) - radius * radius;

            float discriminant = qb * qb - 4f * qa * qc;
            if (discriminant <= 0f)
            {
                return 0f;
            }

            float root = Mathf.Sqrt(discriminant);
            float t1 = (-qb - root) / (2f * qa);
            float t2 = (-qb + root) / (2f * qa);

            float enter = Mathf.Max(0f, Mathf.Min(t1, t2));
            float exit = Mathf.Min(1f, Mathf.Max(t1, t2));

            return exit <= enter ? 0f : (exit - enter) * length;
        }

        /// <summary>두 구역이 겹치는지. 겹치면 통과 거리가 두 번 세어진다.</summary>
        public float OverlapGap(int a, int b)
        {
            return Vector3.Distance(circles[a].center, circles[b].center)
                   - (circles[a].radius + circles[b].radius);
        }
    }
}
