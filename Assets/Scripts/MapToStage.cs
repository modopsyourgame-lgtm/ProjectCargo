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
        /// 지도 1 unit이 무대에서 몇 m인가.
        ///
        /// 지도는 1 unit = 1 km다(1x에서 초당 1 km). 무대는 1 unit = 1 m다
        /// (선체 260 m · 보안관 사거리 400 m · 폭풍 통과 382 m).
        /// <b>이 값이 두 곳에 박히면 그게 일곱 번째다.</b>
        /// </summary>
        public const float MetresPerMapUnit = 1000f;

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
            return new Vector3(
                (mapPoint.x - mapShip.x) * MetresPerMapUnit,
                height,
                (mapPoint.z - mapShip.z) * MetresPerMapUnit);
        }
    }
}
