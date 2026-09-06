using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// <b>지도와 바다 무대 사이의 통로.</b> 축척은 여기 한 자리에만 있다.
    ///
    /// ── 왜 통로가 필요했나 ──────────────────────────────────────────
    ///
    /// 무대는 지도를 <b>아예 몰랐다.</b> 무대에 있는 것을 전수로 세어 보면
    /// 배·컨테이너·해적·보안팀·HUD뿐이고, 지도에서 온 것은 하나도 없었다.
    /// 폭풍만 예외인데 그것도 좌표가 아니라 <c>StormTrigger</c>가 밀어 넣는 on/off 한 비트다.
    ///
    /// 그래서 3인칭에서 배가 육지에 되밀릴 때 <b>미끄러지는 이유가 화면에 없었다.</b>
    /// 배가 저 혼자 옆으로 밀리면 조작이 씹힌 것으로 읽힌다.
    /// 막는 방식으로 "경계에서 멈춤" 대신 "미끄러짐"을 고른 이유가 "왜 안 가지가 남는다"였는데,
    /// 미끄러지는 이유가 안 보이면 똑같은 자리에 다시 선다.
    ///
    /// ── 사본을 만들지 않는다 ────────────────────────────────────────
    ///
    /// 이 덩어리에서 "같은 것을 여러 곳에서 정한" 자리를 <b>여섯 번</b> 찾았다.
    /// 통로는 그것을 만들기 가장 쉬운 자리다 — 무대가 시작할 때 지도 값을 받아 들고 있으면
    /// 그 순간 두 벌이 된다. 그래서 규칙을 셋 둔다.
    ///
    ///   ① 무대는 <b>매 프레임 지도 쪽을 읽는다.</b> 받아 들고 있지 않는다.
    ///   ② 축척은 <see cref="MetresPerMapUnit"/> <b>한 자리</b>에만 있다.
    ///   ③ 육지 폴리곤도 <b>사본을 갖지 않는다.</b> <c>LandMass</c>를 그대로 읽는다.
    ///
    /// 셋이 지켜지는지는 <c>SeaCoastlineCheck</c>가 판정한다 —
    /// 무대가 그리는 해안선과 LandMass가 재는 육지가 같은 자리에 있는지 대조한다.
    /// landprobe의 <c>RulesAgree()</c>와 같은 형태다.
    /// </summary>
    public static class MapToStage
    {
        /// <summary>
        /// <b>크기의 자.</b> 지도 1 unit이 무대에서 몇 m인가.
        ///
        /// 지도는 1 unit = 1 km다(1x에서 초당 1 km). 무대는 1 unit = 1 m다
        /// (선체 260 m · 보안관 사거리 400 m · 폭풍 통과 382 m).
        /// <b>이 값이 두 곳에 박히면 그게 일곱 번째다.</b>
        ///
        /// <see cref="MotionScale"/>와 헷갈리면 안 된다. 이것은 <b>같은 것을 두 자로 잰</b> 값이라
        /// 1 km = 1,000 m 라는 사실 하나뿐이고, 저것은 <b>두 세계가 다른 속도로 흐른다</b>는
        /// 사실이다. 하나는 자의 눈금이고 하나는 시계의 속도다.
        /// </summary>
        public const float MetresPerMapUnit = 1000f;

        /// <summary>
        /// <b>움직임의 자.</b> 무대가 지도보다 몇 배 느리게 흐르는가.
        ///
        /// ── 왜 필요한가 ────────────────────────────────────────────
        ///
        /// 두 세계의 시계가 다르다. 값으로 쟀다 (2026-09-03):
        /// <code>
        ///   배속   지도 배        무대 배      비율
        ///   1x     1.000 km/초    7.21 m/초    1/139
        ///   2x     1.998 km/초    7.18 m/초    1/278
        ///   4x     3.996 km/초    7.10 m/초    1/563
        ///   8x     7.996 km/초    7.27 m/초    1/1101
        /// </code>
        /// <b>시간 가속은 지도 배에만 걸린다.</b> 무대 배는 <c>TimeAccelerator</c>를 아예 안 읽는다.
        /// 그래서 비율을 상수로 박으면 가속할 때마다 어긋난다 — 그래서 안 박고 <b>속도에서 끌어온다.</b>
        ///
        /// ── 어디에 쓰나 ────────────────────────────────────────────
        ///
        /// 지도에서 온 것을 무대에 그릴 때, 크기의 자만 쓰면 초당 1,000 m로 지나간다.
        /// 화면의 배는 초당 7.2 m로 간다. 그러면 배는 서 있는데 육지만 총알처럼 흐른다.
        /// 이 자를 곱하면 지나가는 속도가 배의 겉보기 속도에 맞는다.
        ///
        /// <b>거리는 정직하지 않게 된다.</b> 3인칭 무대는 이미 정직한 축척이 아니고
        /// (지도 1 km/초가 무대 7.2 m/초다), 거기에 해안선만 정직하게 맞추면 안 맞는다.
        ///
        /// ── [5-8] 두 속도가 143배 어긋난다 ─────────────────────────
        ///
        /// <c>ShipController.baseSpeed</c> = 1 unit/초 · <c>CombatShipController.maxSpeed</c> = 8 m/초.
        /// <b>둘 다 툴팁에 단위만 있고 어디서 나왔는지가 없다</b> — 실측이 아니다.
        /// 그 143배가 화면에서 처음 드러난 자리가 해안선이다.
        ///
        /// 이걸 그리는 쪽으로는 못 고친다 — 배수를 바꾸면 자리가 틀리고 안 바꾸면 속도가 틀린다.
        /// 고치려면 두 속도 중 하나를 정해야 하고, 그건 계약 길이·전투 사거리·선회 반경이
        /// 전부 얹혀 있는 값이라 5-8 일이다.
        ///
        /// 다만 <b>흐름이 어색하게 읽히는 것</b>은 속도 문제가 아닐 수도 있다 —
        /// 무대에 배가 나아간다는 단서가 파도(초당 7 m)뿐이라 그렇다.
        /// 전수와 값은 <c>SeaSurface.speed</c> 주석(3-8)에 있다.
        /// </summary>
        /// <param name="mapMetresPerSecond">지도 배가 초당 가는 거리를 무대 미터로 바꾼 것.</param>
        /// <param name="stageMetresPerSecond">무대 배가 초당 가는 거리 (m).</param>
        public static float MotionScale(float mapMetresPerSecond, float stageMetresPerSecond)
        {
            // 둘 중 하나라도 0이면 비율이 뜻을 잃는다. 나누지 않고 1을 준다 —
            // 그러면 크기의 자만 쓴 것과 같아지고, 적어도 폭발하지는 않는다.
            if (mapMetresPerSecond <= 0.001f || stageMetresPerSecond <= 0.001f)
            {
                return 1f;
            }

            return stageMetresPerSecond / mapMetresPerSecond;
        }

        /// <summary>
        /// 바다 평면의 반경 (m). 이보다 먼 것은 그릴 이유가 없다 —
        /// 어차피 물 밖이고, 거리 안개가 덮는다.
        /// </summary>
        public const float StageRadiusMetres = 4000f;

        /// <summary>그 반경을 지도 단위로. 배 주변 이만큼만 본다.</summary>
        public static float StageRadiusMapUnits => StageRadiusMetres / MetresPerMapUnit;

        /// <summary>
        /// 지도 좌표를 무대 좌표로. <b>배를 원점으로 놓은 상대 좌표</b>다.
        ///
        /// 절대 좌표로 옮기면 지도 끝(2,096 km)이 무대에서 209만 m가 되어
        /// 부동소수 정밀도가 무너진다. 상대로 두면 언제나 ±4,000 m 안이다.
        /// </summary>
        public static Vector3 ToStage(Vector3 mapPoint, Vector3 mapShip, float height = 0f)
        {
            return ToStage(mapPoint, mapShip, 1f, height);
        }

        /// <summary>
        /// 지도 좌표를 무대 좌표로, <paramref name="motionScale"/>을 곱해서.
        ///
        /// 1을 주면 크기의 자만 쓴다(정직한 거리). <see cref="MotionScale"/>가 낸 값을 주면
        /// 지나가는 속도가 배의 겉보기 속도에 맞는다 — 대신 거리가 정직하지 않게 된다.
        /// 어느 쪽을 쓸지는 <b>부르는 쪽이 정한다.</b> 두 뜻이 한 함수에 섞이지 않게 인자로 받는다.
        /// </summary>
        public static Vector3 ToStage(
            Vector3 mapPoint, Vector3 mapShip, float motionScale, float height)
        {
            float scale = MetresPerMapUnit * motionScale;
            return new Vector3(
                (mapPoint.x - mapShip.x) * scale,
                height,
                (mapPoint.z - mapShip.z) * scale);
        }
    }
}
