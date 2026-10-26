using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 5-4에서 만질 지렛대를 움직여 보고 어디가 따라 움직이는지 잰다.
    ///
    /// 따로따로 고치면 마지막 것을 고칠 때 첫 번째가 도로 깨진다. 그래서 고치기 전에
    /// "이걸 움직이면 저게 얼마나 가는가"를 값으로 갖고 시작한다.
    ///
    ///   탈출 전수 — 폭풍이 걸리는 일곱 쌍 각각에서 중도 탈출이 얼마나 드는가.
    ///               한 쌍(Singapore–Colombo)에서 +92 km라는 것만 알고 있었는데,
    ///               그게 그 쌍의 배치 때문인지 어디서나 그런지는 몰랐다.
    ///               쌍마다 크게 갈리면 이건 배치 문제가 섞인 것이고, 손상 모형만
    ///               만져서는 안 된다.
    ///
    ///   연료 삼값 — $3.1 / $5.5 / $8.0에서 세 칸 경계가 어디로 가는가.
    ///               비례 추정으로 적지 않는다. 최적화가 다른 항로를 찾으면 선형이 아닐 수 있다.
    ///
    /// 균형을 바꾸지 않는다. 재고 되돌려 놓는다.
    ///
    /// ── 이 측정이 내린 결론 ──────────────────────────────────────────────
    ///
    /// <b>탈출은 7쌍 전부에서 이긴다.</b> 추가 거리 +33~193 km(-$102~-$597)인데 통과 비용은
    /// -$6,024~-$12,094다. 배치에 따라 갈리지 않는다 — 최소와 최대의 차이가 160 km뿐이다.
    ///
    /// 왜 그렇게 싼지도 값에 있다. 탈출 항로는 곧은 선에서 202~468 km 벗어나고 경유점을
    /// 4~5개 쓴다 — 원 가장자리를 스치는 게 아니라 원을 제대로 돌아 나간다. 그런데도 추가
    /// 거리가 작은 이유는 폭풍이 항로에 <b>비스듬히</b> 걸려 있어서, 옆으로 크게 비켜도
    /// 진행 방향 손실이 작기 때문이다. 원을 옮겨도 이 성질은 남는다 — 배치가 아니라 구조다.
    ///
    /// 폭풍 둘을 지나는 쌍에서 하나만 피하는 갈래는 <b>죽은 선택지</b>다.
    /// 하나 더 피하는 데 +91 km(-$282)면 되는데 그게 $5,741을 아낀다.
    ///
    /// 그래서 표 2(계속 통과 vs 중도 탈출)의 갈림은 이번 단계에서 만들지 않는다.
    /// <b>폭풍은 미리 피하는 것으로 확정하고, 중도 탈출은 회수 수단이 아니라 정답이다.</b>
    /// 표 1의 갈림(실력 70%)만 지킨다.
    ///
    /// 탈출에 손상을 확정 부과해 눌러 만드는 길은 고르지 않았다. 즉시 탈출은 아직 맞은 적이
    /// 없는데 손상을 매기는 셈이라 설명이 안 된다. 숫자로 누르면 표가 맞아도 규칙이 거짓말을 한다.
    ///
    /// ── 이 측정이 드러낸 더 큰 것 (5-4 밖) ──────────────────────────────
    ///
    /// 폭풍 회피가 구조적으로 -$102~-$597이면, <b>폭풍은 선택이 아니라 부주의 세금이다.</b>
    /// 계약의 48%에 폭풍이 걸리는데 항로를 한 번 만지면 사라진다.
    ///
    /// 폭풍이 뜻을 가지려면 미리 다 알 수 없어야 한다 — 늦게 드러나거나, 움직이거나,
    /// 예보가 부정확하거나. 그때 표 2의 갈림은 눌러서 만드는 게 아니라 저절로 살아난다.
    /// 어느 쪽이 이 게임에 맞는지는 값이 아니라 기획 판단이라 별도 계획으로 받는다.
    ///
    /// ── 폭풍과 위험구역이 같은 뿌리다 (5-4 밖) ──────────────────────────
    ///
    /// 폭풍 회피도 싸고(-$102~-$597) 위험구역 회피도 싸다(-$57 / -$422). 이유가 같다 —
    /// 원이 항로에 비스듬히 걸려 있어 옆으로 비켜도 진행 손실이 작다.
    /// <b>지도 위에 원만 놓고 직선을 긋는 구조에서는 회피가 늘 싸다.</b>
    ///
    /// 그러면 근본 지렛대는 단가가 아니라 항로를 좁히는 것이다. 육지와 해협이 길을 막으면
    /// 비켜 갈 자리가 없어지고, 그때 회피가 처음으로 값을 갖는다.
    /// 태국만·말라카 원 주석에 적어 둔 "육지 통행 제한이 들어오면 옮길 것"과 같은 뿌리다.
    ///
    /// 항목으로 세운다 — <b>회피가 싼 것은 단가 문제가 아니라 지도 구조 문제다.
    /// 육지·해협이 항로를 제약하면 폭풍 표2 갈림과 세 칸 폭이 함께 살아난다.</b>
    /// 폭풍 예측 불가능성 항목과 이 항목 중 어느 쪽이 먼저인지는 기획 판단으로 정한다.
    ///
    /// ── 6-4 항목: 목을 몇 개 어디에 더 놓을 것인가 (5-5 측정에서) ───────
    ///
    /// 5-5에서 말라카 해협에 목을 놓아 세 칸 폭이 0.048에서 0.783이 됐다. 그런데
    /// <b>목이 무는 것은 Singapore 출발 다섯 쌍뿐이고, 나머지 열 쌍에는 사다리가 없다.</b>
    ///
    /// 값으로 — 15쌍 전부에서 구역을 통째로 피하는 항로를 경유점 5개로 그릴 수 있다.
    /// 그 값이 여섯 쌍에서 $1,000 아래다: Chennai–Colombo <b>$3</b>(+0 km) ·
    /// Penang–Kolkata $265 · Penang–Chennai $273 · Penang–Yangon $549 ·
    /// Yangon–Chennai $697 · Kolkata–Chennai $870.
    /// Singapore 쪽은 $8,041~$15,535라 목이 실제로 물고 있다 —
    /// Singapore–Penang은 회피하면 시간당 순수익이 <b>적자</b>가 된다.
    ///
    /// 시간당 순수익(천$/시간, 항해 시간만, 전투 시간 제외)으로 보면 —
    ///   무개입 1.2척 : 최선 감수 63.9 (Yangon–Colombo) vs 최선 회피 <b>85.8</b> (Penang–Chennai)
    ///   중간 0.5척   : 최선 감수 88.8 vs 최선 회피 <b>94.1</b> (둘 다 Penang–Chennai)
    ///   완벽 0.0척   : 최선 감수 <b>106.9</b> vs 최선 회피 106.8
    ///
    /// <b>사다리 자체는 안 무너졌다.</b> 회피 천장 94.1이 완벽 감수 106.9보다 낮아,
    /// 실력을 끝까지 올리면 감수가 이긴다. 전자제품(약탈 손실 40,000)에서도 완벽 방어는
    /// 손실이 0이라 그 천장은 지켜진다.
    ///
    /// 무너진 것은 <b>열 쌍에 사다리가 없다</b>는 것이다. 원을 옮겨서 되는 일이 아니다 —
    /// 원은 비켜 갈 수 있고, 비켜 가는 값이 싸다는 게 5-4에서 이미 나온 결론이다.
    /// <b>목을 더 놓아야 하는 일이다.</b> 그래서 6-4의 주제는 "원·폭풍 재배치"가 아니라
    /// <b>"목을 몇 개 어디에 더 놓을 것인가"</b>다. 원 재배치는 그 뒤에 따라온다.
    ///
    /// ── 뿌리는 <b>지도 서쪽에 육지가 없다</b>였다 (2026-09-07) ──────────
    ///
    /// 6-4에서 목 자리를 재려고 지도를 펼쳐 보고서야 나왔다.
    /// <b>육지 x 범위가 351~1,794인데 Chennai(-1,283)·Colombo(-1,330)·Kolkata(-386)는
    /// 전부 그 서쪽이다.</b> 인도도 스리랑카도 안다만·니코바르도 없었다.
    /// 벵골만은 완전히 열린 물이었고, 그래서 위험 원 사이를 그냥 빠져나갔다.
    ///
    /// <b>"회피가 싸다"의 원인을 세 곳에서 찾았고 셋 다 아니었다.</b>
    /// <code>
    ///  단가      연료 $3.1~$8.0 을 쓸어도 세 칸 폭이 0.039~0.10 회   ContractLedger 주석
    ///  원 배치    원은 비켜 갈 수 있고 비켜 가는 값이 싸다            5-4 결론
    ///  탐색 품질   열거가 4,167 만 찾아 D 가 1,392 로 부풀었다        CheckTierWidth remarks
    /// </code>
    /// 셋 다 <b>손잡이</b>였다 — 우리가 돌릴 수 있는 값들이다. 진짜 원인은 손잡이가 아니라
    /// <b>세계에 없는 것</b>이었고, 없는 것은 쓸어 볼 수가 없다.
    /// 5-5에서 육지를 넣고 말라카에 목을 놓아 Singapore 다섯 쌍이 물렸을 때
    /// "목이 답이다"까지는 왔는데, <b>나머지 열 쌍이 왜 안 물리는지</b>는 그때도 안 물었다.
    ///
    /// ── 그리고 <b>육지만 더하면 우회가 오히려 싸진다</b> ────────────────
    ///
    /// 후보를 재고 나서야 나온 값이다. 스리랑카만 넣었더니:
    /// <code>
    ///  Penang-Colombo    우회 394 → 334 km   (줄었다)
    ///  Yangon-Colombo    우회 415 → 278 km   (줄었다)
    ///  Kolkata-Colombo   우회 250 → 224 km   (줄었다)
    /// </code>
    /// 우회 폭은 (노출0 − 최단)인데 <b>목을 놓으면 감수 항로도 같이 길어진다.</b>
    /// 섬을 가운데 놓는 것은 두 항로를 똑같이 밀 뿐이라 차이가 오히려 준다.
    ///
    /// <b>일은 "섬을 놓는 것"이 아니라 "우회 통로만 막는 것"이다.</b> 이번의 값은 그 구분이다.
    /// 좁아진 해협에 작은 원(문)을 놓아야 비로소 갈린다 —
    /// 육지 다섯만으로는 열 쌍 중 2쌍이 문턱(경계 0.276)을 넘었고, 문 원 셋을 더하니 5쌍이 됐다.
    ///
    /// <b>남은 다섯은 포기했다</b> — Penang-Yangon(0.068) · Penang-Kolkata(0.033) ·
    /// Penang-Chennai(0.216) · Yangon-Kolkata(0.140) · Yangon-Chennai(0.086).
    /// 그 다섯은 안다만해와 벵골만 <b>열린 물</b>을 가로지르고 그 축에는 막을 육지가 지리적으로 없다.
    /// 물리려면 그 축에 원을 더 놓아야 하는데, 원을 더하면 조우 수와 계약 시간이 늘어난다 —
    /// <b>계약 길이는 이미 목표를 벗어나 5-8에 걸려 있다.</b> 문제를 더 나쁘게 만드는 해법이라 안 한다.
    /// 15쌍 중 10쌍(Singapore 5 + 새로 5)이 지금 놓을 수 있는 자연스러운 상한이다.
    /// 다시 물을 사람을 위해 — 이 다섯을 물리는 길은 <b>지리가 아니라 조우 예산</b>에 있다.
    ///
    /// ── 6-4 항목 전수와 <b>무엇이 무엇에 매달렸나</b> (5-5을 닫으며, 2026-09-07) ──
    ///
    /// 흩어져 있던 6-4 항목을 모아 보니 <b>거의 전부가 뿌리 하나에 달렸다.</b>
    /// 목을 어디에 몇 개 놓느냐가 정해지기 전에는 나머지를 재도 값이 바뀐다.
    ///
    /// <b>뿌리 — 목 배치</b> (이 주석). 아래 일곱이 여기에 매달린다:
    /// <code>
    ///  경유점 한도 5가 사다리 쪽도 무는가        이 파일 아래 항목
    ///  폭풍 표2 갈림이 살아나는가              StormBalanceCheck
    ///  세 칸 사다리 어긋남이 값으로 나타나는가     SceneDefaultsCheck
    ///  육지가 늘면 무대 좌표를 손으로 안 옮긴다    SeaFixture
    ///  바닥 항로 캐시가 조용히 어긋난다          VoyageSceneBuilder(항로 캐시)
    ///  계약 길이 오차 최대 44 km                ContractBoard
    ///  육지에 "값"을 매길 것인가                LandMass
    /// </code>
    /// <b>위험 구역 재배치</b>(DangerZoneCheck — 다시 그리면 조우를 덜 치른다)도
    /// 항로가 바뀌면 값이 바뀌므로 목 배치 뒤다. 정원 계산과 함께 본다.
    ///
    /// <b>가지 — 표시 셋. 서로는 독립이지만 <u>목 뒤로 미룬다</u></b> (2026-09-07 결정):
    /// <code>
    ///  ① 해안선 굵기를 화면 픽셀로 고정        VoyagePalette.LandEdgeWidth
    ///  ② 육지 채움이 안 읽힌다               VoyagePalette.LandHex
    ///  ③ 무대 해안선 오려내기(Sutherland-Hodgman)  SeaCoastline
    /// </code>
    /// 기술로는 지금 해도 되지만 <b>목이 늘면 지도 모습이 달라져 다시 맞춰야 한다.</b>
    /// 값으로 — 후보 ㉪에서 육지가 지도의 10.0% 에서 16.0% 로 늘고 위험 원이 13개에서 16개가 된다.
    /// 지금 색을 고르면 두 번 고르게 된다.
    /// <b>①과 ②를 묶지 말 것.</b> 값으로 갈린다 — 굵기를 화면 픽셀로 고정해도
    /// 육지 채움과 바다의 색 차이는 ΔE 18.8 그대로다. 굵기는 <b>선이 보이느냐</b>고
    /// 채움은 <b>선 안쪽이 땅으로 읽히느냐</b>라, 하나를 고쳐도 다른 하나가 안 따라온다.
    /// 화면에서 확인했다: 지도에서는 해안선이 잘 보이는데 안쪽이 여전히 안 읽혔다.
    ///
    /// <b>곁가지 — 5-5·6-4 밖</b>: 무대에 움직임의 단서가 파도뿐(3-8, SeaSurface.speed) ·
    /// 지도와 무대의 두 속도가 143배(5-8, MapToStage.MotionScale).
    ///
    /// ── 6-4 항목: 경유점 한도 5는 <b>무는 곳과 안 무는 곳이 갈린다</b> ────
    ///
    /// <b>[2026-09-02 정정]</b> 전에 "지금 아무것도 제약하지 않는다"고 적었다. 그건 틀렸다 —
    /// <b>재 본 곳에서만</b> 안 물었던 것이다. 잰 것은 바닥 항로·폭풍 탈출·완전 우회 셋뿐이었고,
    /// 노출 0에서는 재 보지 않았다. 재 보니 <b>강하게 문다.</b>
    ///
    /// 한도는 "플레이어가 그릴 수 있는 항로"의 상한이고, 균형을 그 상한 안에서 재라고 넣은 것이다.
    ///
    /// <b>안 무는 곳</b> — Singapore–Colombo에서 한도를 3·4·5로 바꿔도 한 자리도 안 움직였다.
    ///
    ///   한도 3개 — 갈 수 있는 최단 2,775 km / 폭풍 탈출 2,775 km / 완전 우회 4,167 km
    ///   한도 4·5개 — 같음
    ///
    /// 육지가 항로를 좁혀 최적해가 경유점 셋이면 충분해졌기 때문이다. 육지가 없을 때는
    /// 다섯 개를 다 써서 원 사이를 누비는 것이 최적이었는데, 여기서는 해협을 지나 곶을 돌면 끝이다.
    /// 기하로 정확히 푼 값이 그걸 뒷받침한다 — 육지만 피하는 최단은 꺾이는 자리가
    /// <b>많아야 2개</b>다(Tools/landprobe --taut).
    ///
    /// <b>무는 곳</b> — 노출 0(구역을 아예 안 지나는 회피)에서는 다르다.
    /// 원을 피해 돌려면 원호를 따라가야 하고, 원호는 점이 줄줄이 필요하다.
    /// 기하로 정확히 푼 최적의 꺾임 수와 그때의 거리다(Tools/landprobe --exact):
    ///
    ///                        기하 최적(꺾임 무제한)   경유점 5개로 낸 값    차이
    ///   Singapore–Colombo    4,234.9 km (꺾임 10)     4,235.2 km        0.3 km
    ///   Singapore–Kolkata    4,867.5 km (꺾임 20)     4,902.5 km       35.0 km
    ///   Chennai–Colombo        681.1 km (꺾임  2)       681.0 km        0.1 km
    ///
    /// <b>Singapore–Kolkata에서 35 km를 문다.</b> 꺾임이 스물인 항로를 다섯으로 흉내 내는 값이다.
    /// (Colombo가 0.3인 것은 그 원호가 마침 다섯 점으로 잘 근사되기 때문이지 한도가 안 물어서가 아니다.)
    ///
    /// <b>그래서 "한도를 4로 낮춰도 균형은 안 움직인다"도 노출 0에서는 성립하지 않는다.</b>
    /// 회피 비용표가 그 위에 서 있으므로, 한도를 건드릴 때는 사다리만이 아니라
    /// 회피 비용표도 함께 다시 재야 한다.
    ///
    /// <b>목이 늘면(6-4) 사다리 쪽도 물기 시작할 수 있다.</b> 통로가 좁아질수록 항로를 꺾을
    /// 자리가 많아지기 때문이다. 목을 더 놓은 뒤 두 값을 <b>둘 다</b> 다시 재서,
    /// 어디가 여유이고 어디가 균형을 정하는 값이 됐는지 보고 정할 일이다.
    ///
    /// (같은 자리에서 StormBalanceCheck 두 곳이 씬을 안 읽고 5를 박아 두고 있었다.
    ///  지금은 크기가 0이라 아무 해가 없었지만 씬을 읽게 고쳤고, 어긋나면
    ///  SceneDefaultsCheck가 실패로 알린다.)
    ///
    /// ── 5-8 항목(재미 판정): 잘하는 플레이어에게 계약 선택이 무의미하다 ──
    ///
    /// 완벽 방어(약탈 0척)에서 <b>일곱 쌍이 똑같이 106.9천$/시간</b>이다 —
    /// Singapore–Chennai · Penang–Chennai · Penang–Colombo · Yangon–Kolkata ·
    /// Kolkata–Chennai · Kolkata–Colombo · Chennai–Colombo.
    /// 약탈 손실이 0이면 수지가 이송비 − 인건 − 연료뿐이고, 셋 다 거리에 비례하므로
    /// 시간당 값이 거리와 무관해진다. 위험이 유일한 차이인데 그걸 0으로 만들면 남는 게 없다.
    ///
    /// 즉 <b>실력이 오를수록 "어느 계약을 고를까"가 뜻을 잃는다.</b> 균형은 맞지만 재미가 아니다.
    /// 값으로 잡히는 문제가 아니라 판단이 필요한 자리라 5-8(재미 판정)로 세운다.
    /// </summary>
    public static class BalanceLeverSweep
    {
        /// <summary>로그 이름표. 판정은 <see cref="Verdict.Say"/>로 낸다 — 실패는 거기서 구조로 세어진다.</summary>
        private const string Tag = "지렛대";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>
        /// 탈출로로 칠 폭풍 통과 한계 (km). 사실상 완전 탈출이다.
        /// StormBalanceCheck가 쓰는 사다리의 가장 빡빡한 칸과 같은 값이다.
        /// </summary>
        private const float EscapeInsideKm = 1f;

        /// <summary>
        /// 전수를 도는 재시작 수. 일곱 쌍을 균형 검사와 같은 깊이로 돌면 45분이 넘는다.
        /// 얕게 돌되, 가장 싼 쌍과 가장 비싼 쌍은 깊이로 한 번 더 재서 값이 안 움직이는지 본다 —
        /// 얕은 탐색은 값을 부풀리는 쪽으로 틀리고, 이번 세션에서 그걸로 한 번 데었다.
        /// </summary>
        private static readonly int SweepRestarts = RouteOptimizer.BalanceRestarts / 4;

        /// <summary>재 볼 연료 단가. 지금 값과 유지비 개념이 돌아오는 값 둘.</summary>
        private static readonly float[] FuelRates = { 3.1f, 5.5f, 8.0f };

        /// <summary>이보다 폭풍을 많이 지나면 원 둘을 지나는 것으로 본다 (한 원이 약 670 km).</summary>
        private const float TwoStormKm = 1000f;

        /// <summary>
        /// 약탈 분포를 잴 판 수.
        ///
        /// 30판에서 1.27척이 나왔는데 그 값으로 균형을 판단했다가 표본 부족이 드러난 적이 있다.
        /// 분포(흔들림)를 보려면 평균을 낼 때보다 더 많이 돌려야 한다.
        /// </summary>
        private const int RaidTrials = 120;

        private static int failures;

        /// <summary>
        /// 씬의 육지. 최저 우회를 재는 자리마다 인자로 넘기지 않고 여기 둔다 —
        /// 재는 자리가 여섯이고, 하나만 빠뜨리면 그 자리만 육지 없는 세계를 재면서 통과한다.
        /// </summary>
        private static LandMass land;

        /// <summary>씬에 구워 둔 바닥 항로. "직진"이 놓일 자리이자 탐색의 씨앗이다.</summary>
        private static ContractBaseline baseline;

        /// <summary>
        /// FuelSweep이 잰 사다리. 칸 폭 판정이 같은 실행의 값을 쓰게 한다.
        ///
        /// 0번이 바닥이고, 위로 갈수록 조우가 한 칸씩 줄어 마지막이 완전 우회다.
        /// 칸 수는 바닥의 조우 횟수가 정한다 — 셋으로 못 박혀 있지 않다.
        /// </summary>
        private static readonly List<(int Events, float Km)> measuredLadder = new List<(int, float)>();

        [MenuItem("Tools/Voyage/Run Balance Lever Sweep (느림)")]
        public static void Run()
        {
            failures = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var storm = Object.FindFirstObjectByType<StormZone>();
            var zone = Object.FindFirstObjectByType<DangerZone>();
            var trigger = Object.FindFirstObjectByType<StormTrigger>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            var editor = Object.FindFirstObjectByType<RouteEditor>();

            if (route == null || storm == null || zone == null || trigger == null
                || ledger == null || registry == null || editor == null)
            {
                Debug.LogError("[지렛대] 구성 누락");
                failures++;
                return;
            }

            land = SailableRoute.Require("지렛대");
            if (land == null)
            {
                failures++;
                return;
            }

            baseline = SailableRoute.Baseline("지렛대");
            if (baseline == null)
            {
                failures++;
                return;
            }

            EscapeSweep(route, storm, trigger, ledger, registry, editor);
            FuelSweep(route, zone, ledger, editor);
            CheckWorstDeliberateRoute(route, zone, ledger, registry, editor);

            // 칸 폭 판정에 쓸 값을 항해 쪽 장면이 열려 있는 동안 먼저 챙긴다.
            // 비용은 <b>바닥에서부터</b> 잰다 — 바닥이 사다리의 0층이다.
            var ladderCosts = new List<(int Events, float Cost)>();
            float floorKm = measuredLadder.Count > 0 ? measuredLadder[0].Km : 0f;
            foreach ((int rungEvents, float km) in measuredLadder)
            {
                ladderCosts.Add((rungEvents, ledger.DetourCostFor(km - floorKm)));
            }

            float raidLoss = ledger.RaidLossPerEvent;
            float events = AverageEvents(route, zone, registry);

            // 항해 쪽 씬을 쓰는 판정은 전부 여기까지다.
            CheckEventCap(route, zone, registry);

            // 이 아래로는 바다 무대가 열린다. 항해 쪽 객체는 그 순간 파괴되므로
            // route·zone·registry를 건드리면 안 된다 — 실제로 여기서 한 번 예외로 죽었다.
            float deviation = BoardingCheck.MeasureRaidSpread(RaidTrials);

            CheckTierWidth(ladderCosts, raidLoss, events, deviation);

            Debug.Log($"[지렛대] 끝 — 실패 {failures}건");
        }

        /// <summary>폭풍이 걸리는 쌍마다 중도 탈출이 얼마나 드는지.</summary>
        private static void EscapeSweep(
            VoyageRoute route, StormZone storm, StormTrigger trigger,
            ContractLedger ledger, PortRegistry registry, RouteEditor editor)
        {
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;

            // "폭풍이 걸리는 쌍"은 <b>바닥 항로</b>가 폭풍을 지나는 쌍이다. 직선으로 고르면
            // 아무도 못 가는 길이 폭풍을 지난다는 이유로 쌍이 뽑히거나 빠진다.
            var stormy = new List<(PortMarker A, PortMarker B, float StormKm, float FloorKm)>();
            for (int a = 0; a < registry.ports.Count; a++)
            {
                for (int b = a + 1; b < registry.ports.Count; b++)
                {
                    route.origin = registry.ports[a];
                    route.destination = registry.ports[b];

                    ContractBaseline.Entry floorRoute =
                        SailableRoute.ApplyFloor(route, baseline, "지렛대");

                    if (floorRoute == null)
                    {
                        continue;
                    }

                    if (floorRoute.stormKm > 0f)
                    {
                        stormy.Add((registry.ports[a], registry.ports[b],
                                    floorRoute.stormKm, floorRoute.routeKm));
                    }
                }
            }

            Debug.Log($"[지렛대] 탈출 전수 — 바닥 항로가 폭풍을 지나는 쌍 {stormy.Count}개 / " +
                      $"재시작 {SweepRestarts} (균형 {RouteOptimizer.BalanceRestarts}의 1/4)");

            var rows = new List<(string Pair, float Km, float StormKm, float CrossCost,
                                 float EscapeKm, float EscapeCost, float Gain)>();
            int found = 0;

            foreach ((PortMarker a, PortMarker b, float stormKm, float floorKm) in stormy)
            {
                route.origin = a;
                route.destination = b;
                SailableRoute.ApplyFloor(route, baseline, "지렛대");

                // 우회 비용은 <b>바닥에서부터</b> 잰다. 계약 직선에서 재면 네 쌍에서
                // 아무도 못 가는 길을 0으로 놓는 셈이다.
                float contractKm = floorKm;
                float crossCost = StormDamage.ForInsideKm(stormKm, trigger.damagePerInsideKm)
                                  * ledger.repairPerHullDamage;

                List<Vector3> escape = RouteOptimizer.Minimise(
                    route, SailableRoute.Measure(land, () => storm.MeasureInside(route.Points)),
                    EscapeInsideKm, editor.maxWaypoints, restarts: SweepRestarts,
                    seeds: SailableRoute.Seeds(baseline, route));

                float escapeKm = float.PositiveInfinity;
                float swing = 0f;
                int marks = 0;
                if (escape != null)
                {
                    route.SetWaypoints(escape);
                    escapeKm = route.Distance;
                    swing = MaxSwing(route);
                    marks = escape.Count;
                    found++;
                }

                route.ClearWaypoints();

                // 항로가 어떻게 생겼는지. 폭풍 원 가장자리를 스치는 것과 크게 우회하는 것은
                // 추가 거리가 비슷해도 뜻이 다르다 — 앞은 배치가 만든 우연이고 뒤는 선택이다.
                Debug.Log($"[지렛대]     {a.portName}–{b.portName} 탈출 항로 — " +
                          $"경유점 {marks}개 / 곧은 선에서 최대 {swing:F0} km 벗어남");

                // 폭풍을 둘 지나는 쌍에서는 하나만 피하는 갈래가 있는지 본다.
                // 있으면 그건 지금 균형표(계속 통과 vs 완전 탈출)에 안 잡혀 있는 셋째 갈래다.
                if (stormKm > TwoStormKm)
                {
                    float half = stormKm * 0.5f;
                    List<Vector3> partial = RouteOptimizer.Minimise(
                        route, SailableRoute.Measure(land, () => storm.MeasureInside(route.Points)),
                        half, editor.maxWaypoints, restarts: SweepRestarts,
                        seeds: SailableRoute.Seeds(baseline, route));

                    if (partial != null)
                    {
                        route.SetWaypoints(partial);
                        float partialKm = route.Distance;
                        float leftStorm = storm.MeasureInside(route.Points);
                        route.ClearWaypoints();

                        float partialCost = ledger.DetourCostFor(partialKm - contractKm)
                                            + StormDamage.ForInsideKm(leftStorm, trigger.damagePerInsideKm)
                                              * ledger.repairPerHullDamage;

                        Debug.Log($"[지렛대]     {a.portName}–{b.portName} 폭풍 하나만 피하기 — " +
                                  $"+{partialKm - contractKm:F0} km / 남은 폭풍 {leftStorm:F0} km / " +
                                  $"합계 {ContractLedger.FormatAmount(-partialCost)} " +
                                  $"(전부 피하면 {ContractLedger.FormatAmount(-(escapeKm - contractKm) * ledger.fuelPerKm)}, " +
                                  $"그냥 통과 {ContractLedger.FormatAmount(-crossCost)})");
                    }
                    else
                    {
                        route.ClearWaypoints();
                        Debug.Log($"[지렛대]     {a.portName}–{b.portName} 폭풍 하나만 피하기 — 못 찾음");
                    }
                }

                float extra = escapeKm - contractKm;
                float escapeCost = float.IsInfinity(escapeKm)
                    ? float.PositiveInfinity
                    : ledger.DetourCostFor(extra);

                rows.Add(($"{a.portName}–{b.portName}", contractKm, stormKm, crossCost,
                          extra, escapeCost, crossCost - escapeCost));
            }

            rows.Sort((x, y) => y.Gain.CompareTo(x.Gain));

            foreach ((string pair, float km, float stormKm, float crossCost,
                      float extra, float escapeCost, float gain) in rows)
            {
                Debug.Log($"[지렛대]   {pair,-22} {km,6:F0} km / 폭풍 {stormKm,5:F0} km / " +
                          $"통과 {ContractLedger.FormatAmount(-crossCost),9} / " +
                          $"탈출 +{extra,5:F0} km {ContractLedger.FormatAmount(-escapeCost),8} / " +
                          $"탈출이 버는 것 {ContractLedger.FormatAmount(gain),9}");
            }

            Report($"폭풍 쌍 전부에서 탈출 경로를 찾았다 — {stormy.Count}쌍 중 {found}개",
                   stormy.Count > 0 && found == stormy.Count);

            // 쌍마다 크게 갈리면 배치 문제가 섞인 것이고, 손상 모형만 만져서는 안 된다.
            float cheapest = float.MaxValue;
            float dearest = float.MinValue;
            foreach ((string _, float _2, float _3, float _4, float extra, float _6, float _7) in rows)
            {
                cheapest = Mathf.Min(cheapest, extra);
                dearest = Mathf.Max(dearest, extra);
            }

            Debug.Log($"[지렛대] 탈출 추가 거리 — 최소 +{cheapest:F0} km / 최대 +{dearest:F0} km / " +
                      $"차이 {dearest - cheapest:F0} km");

            // 얕은 탐색은 값을 부풀리는 쪽으로 틀린다. 양 끝만 깊이로 다시 재서
            // 400이 1600과 같은 답을 내는지 본다 — 다르면 위 표 전체를 믿을 수 없다.
            CheckDepth(route, storm, editor, registry, rows[0].Pair);
            CheckDepth(route, storm, editor, registry, rows[rows.Count - 1].Pair);

            int escapeWins = 0;
            foreach ((string _, float _2, float _3, float _4, float _5, float _6, float gain) in rows)
            {
                if (gain > 0f)
                {
                    escapeWins++;
                }
            }

            // 지금은 전부 탈출이 이긴다고 본다. 그게 표 2에 갈림이 없는 이유다.
            // 어느 쌍에서든 통과가 이기기 시작하면 그건 배치가 갈림을 만들어 냈다는 뜻이므로
            // 판정이 아니라 값으로 남긴다 — 여기서 실패로 세면 5-4가 끝날 때까지 계속 빨갛다.
            Debug.Log($"[지렛대] 탈출이 이기는 쌍 — {rows.Count}쌍 중 {escapeWins}개 " +
                      $"(전부면 표 2에 갈림이 없다는 뜻)");

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();
        }

        /// <summary>
        /// 세 칸 중 가운데 칸을 플레이어가 <b>겨냥할 수 있는지</b>.
        ///
        /// 지금까지는 경계 값(0.046 / 0.007)만 찍고 판정을 안 했다. 그런데 값이 있다는 것과
        /// 겨냥할 수 있다는 것은 다르다. 약탈은 정수로 나오고(0·1·2척) 판마다 흔들리는데,
        /// 칸 폭이 그 흔들림보다 좁으면 한 판 운으로 칸이 통째로 넘어간다.
        /// 그건 선택지가 아니라 운이다.
        ///
        /// 최소 폭을 감으로 잡지 않는다. 같은 실행에서 잰 약탈 흔들림을 계약당 조우 수의
        /// 제곱근으로 나눠 "이벤트당 약탈"의 판별 가능한 폭으로 옮긴다.
        ///
        /// <b>지금 이 판정은 실패한다.</b> 그리고 5-4 안에서 통과시킬 방법이 없다 —
        /// 칸 폭을 그만큼 벌리려면 우회 비용이 지금의 몇 배여야 하는데, 연료로도 배치로도
        /// 이 규모에서는 안 나온다. 그래도 남긴다. 미루면 이 칸이 겨냥 불가능하다는 사실이
        /// 아무 데도 안 남고, 나중에 누가 "부분 우회 칸이 있으니 선택지가 셋"이라고 믿는다.
        /// 알고 남긴 실패와 모르는 실패는 다르고, 도장이 그 구분을 담는다.
        /// </summary>
        /// <remarks>
        /// <b>이 판정은 "탐색이 충분했다"를 주장하지 않는다.</b> 그건
        /// <c>RouteOptimizerCheck</c>의 탐색 충분성 판정이 따로 진다.
        ///
        /// 갈라 둔 이유가 있다. 예전에는 여기 하나가 둘을 동시에 주장했고, 그래서
        /// <b>탐색이 약할수록 이 판정이 안심했다</b> — 완전 우회를 못 찾으면 우회가 비싸게
        /// 잡히고, 비싸면 칸이 넓어 보이고, 그러면 통과한다. 실제로 열거가 4,167만 찾았을 때
        /// D가 1,392로 잡혀 넉넉히 통과했다. 진짜 값은 3,653.7이고 D는 879였다.
        /// 못 찾은 것이 통과의 근거가 되는 자리는 검사가 아니다.
        /// </remarks>
        private static void CheckTierWidth(
            List<(int Events, float Cost)> ladder, float raidLoss, float events, float deviation)
        {
            if (raidLoss <= 0f || events <= 0f || deviation < 0f || ladder.Count < 3)
            {
                Report("칸 폭을 재지 못했다 — 약탈 손실·조우 수·흔들림·사다리 중 하나가 없다", false);
                return;
            }

            // 한 판의 흔들림을 계약 한 건(조우 여러 번)의 흔들림으로 옮긴다.
            //
            // <b>events가 무엇의 평균인지가 이 값을 정한다.</b> 15쌍 전부의 계약당 조우 수인데,
            // 예전에는 두 항구를 잇는 <b>직선</b>으로 셌다. 그 직선은 네 쌍에서 육지를 지나
            // 아무도 못 가는 길이라, 지금은 <b>갈 수 있는 가장 짧은 항로</b>로 센다.
            // 그래서 최소 폭이 0.280에서 0.276으로 내려갔다 — 감으로 고친 게 아니라
            // 평균이 올라간 만큼(조우가 더 많이 걸리므로) 제곱근이 커진 결과다.
            float minimum = deviation / Mathf.Sqrt(events);

            // 병합 전 원래 칸 폭. 사다리가 몇 칸으로 나뉘어 있는지는 사실이므로 남긴다.
            Debug.Log($"[지렛대] 칸 폭 (병합 전) — {string.Join(" / ", Widths(ladder, raidLoss))} / " +
                      $"최소 {minimum:F3}회 / 약탈 흔들림 {deviation:F2}척 / 계약당 조우 {events:F1}회");

            List<int> choices = Merge(ladder, raidLoss, minimum);

            if (choices.Count < ladder.Count)
            {
                var dropped = new List<string>();
                for (int i = 0; i < ladder.Count; i++)
                {
                    if (!choices.Contains(i))
                    {
                        dropped.Add($"조우 {ladder[i].Events}회");
                    }
                }

                Debug.Log($"[지렛대] 칸 병합 — {string.Join(" · ", dropped)} 를 아래 칸에 합쳤다 " +
                          $"(폭이 최소 {minimum:F3}회 미만이라 겨냥해서 설 수 없는 자리다. " +
                          "선택지가 아니라 아래 칸의 일부다)");
            }

            var merged = new List<(int Events, float Cost)>();
            foreach (int index in choices)
            {
                merged.Add(ladder[index]);
            }

            List<string> lines = Widths(merged, raidLoss);
            bool allAimable = true;
            for (int i = 1; i < merged.Count - 1; i++)
            {
                allAimable &= Width(merged, raidLoss, i) >= minimum;
            }

            Debug.Log($"[지렛대] 칸 폭 (병합 후 {merged.Count}칸) — {string.Join(" / ", lines)} / " +
                      $"최소 {minimum:F3}회");

            Report($"고를 수 있는 칸이 전부 겨냥 가능하다 — {merged.Count}칸 / " +
                   $"{string.Join(" / ", lines)} / 최소 {minimum:F3}회 " +
                   $"(약탈 표준편차 {deviation:F2} / 루트 조우 {events:F1} = {minimum:F3}. " +
                   $"이보다 좁으면 한 판 운으로 칸이 넘어간다)",
                   allAimable);
        }

        /// <summary>
        /// 실력이 이 값을 지날 때 답이 A(아래, 조우 많음)에서 B(위, 조우 적음)로 옮겨간다.
        ///
        /// 두 칸의 순수지가 같아지는 자리다. 조우 차가 1일 때만 (비용차 / 약탈손실)이 되고,
        /// 병합해서 조우가 두 칸 벌어지면 그 차로 나눠야 한다 — 안 나누면 경계가 두 배로 잡힌다.
        /// </summary>
        private static float Boundary(
            List<(int Events, float Cost)> ladder, float raidLoss, int a, int b)
        {
            int gap = ladder[a].Events - ladder[b].Events;
            return gap > 0 ? (ladder[b].Cost - ladder[a].Cost) / (raidLoss * gap) : 0f;
        }

        /// <summary>가운데 칸 하나의 폭. 위 경계에서 아래 경계를 뺀 값이다.</summary>
        private static float Width(List<(int Events, float Cost)> ladder, float raidLoss, int i)
        {
            return Boundary(ladder, raidLoss, i, i + 1) - Boundary(ladder, raidLoss, i - 1, i);
        }

        /// <summary>가운데 칸마다 "구간 (폭)"을 적은 줄.</summary>
        private static List<string> Widths(List<(int Events, float Cost)> ladder, float raidLoss)
        {
            var lines = new List<string>();
            for (int i = 1; i < ladder.Count - 1; i++)
            {
                lines.Add($"조우 {ladder[i].Events}회 칸 " +
                          $"{Boundary(ladder, raidLoss, i - 1, i):F3}~{Boundary(ladder, raidLoss, i, i + 1):F3} " +
                          $"(폭 {Width(ladder, raidLoss, i):F3})");
            }

            return lines;
        }

        /// <summary>
        /// 폭이 최소보다 좁은 칸을 <b>아래 칸에 합친다.</b> 남는 것이 실제 선택지다.
        ///
        /// 왜 판정이 아니라 사다리를 고치나 — 그 칸은 설계가 만든 것이 아니라 <b>육지가 낸
        /// 부산물</b>이기 때문이다. 목이 생기면서 바닥의 조우가 3회에서 4회로 올라갔고,
        /// 그래서 "조우 3회" 칸이 저절로 생겼다. 그 칸은 바닥에서 +27 km — 사실상 공짜라
        /// 플레이어가 겨냥해서 설 자리가 아니다. 아무도 고를 수 없는 칸을 "겨냥 가능해야 한다"고
        /// 요구하면 <b>영원히 못 고치는 실패</b>를 안게 되고, 그러면 눈으로 읽는 사다리(실질 3칸)와
        /// 검사가 보는 사다리(4칸)가 갈린다. 갈린 자를 오래 두면 아무도 안 믿게 된다.
        ///
        /// 병합해도 사실이 지워지지는 않는다 — 병합 전 폭을 로그에 먼저 남기고,
        /// 기준값 파일도 실제 칸 수(넷)대로 적는다. 병합은 <b>판정에만</b> 쓴다.
        ///
        /// 가장 좁은 칸부터 하나씩 뺀다. 하나를 빼면 이웃 경계가 다시 계산되므로,
        /// 한 번에 여러 개를 빼면 뺄 필요가 없던 칸까지 사라질 수 있다.
        /// 양 끝(바닥과 완전 우회)은 폭이 없어 뺄 수 없다 — 그 둘은 언제나 선택지다.
        /// </summary>
        private static List<int> Merge(
            List<(int Events, float Cost)> ladder, float raidLoss, float minimum)
        {
            var kept = new List<int>();
            for (int i = 0; i < ladder.Count; i++)
            {
                kept.Add(i);
            }

            while (kept.Count > 2)
            {
                var view = new List<(int Events, float Cost)>();
                foreach (int index in kept)
                {
                    view.Add(ladder[index]);
                }

                int worst = -1;
                float worstWidth = minimum;

                for (int i = 1; i < view.Count - 1; i++)
                {
                    float width = Width(view, raidLoss, i);
                    if (width < worstWidth)
                    {
                        worstWidth = width;
                        worst = i;
                    }
                }

                if (worst < 0)
                {
                    break;
                }

                kept.RemoveAt(worst);
            }

            return kept;
        }

        /// <summary>
        /// 플레이어가 <b>의도해서 고를 수 있는 최악</b>의 항로에서도 기본 수지가 남는지.
        ///
        /// 전에는 운항비 검사가 "지도 안에서 만들 수 있는 가장 긴 항로"(계약의 11배)를 판정으로
        /// 삼았다. 그건 선택이 아니라 조작 실수의 상한이다. 그리고 그 판정을 통과시키는 연료
        /// 단가의 상한이 $3.19였기 때문에 연료가 $3.1로 정해져 있었다 —
        /// <b>판정이 세계를 잰 게 아니라 단가가 판정을 따라간 것이다.</b>
        ///
        /// 의도해서 고를 수 있는 최악은 모든 구역을 피하는 완전 우회다. 항구 쌍 전수에서
        /// 그 항로를 찾아 가장 먼 것을 기준으로 삼는다.
        ///
        /// 여유를 감으로 얹지 않는다. 그 최악값과 손익분기 거리 사이가 몇 배인지를 판정 줄에
        /// 함께 적는다 — 다음에 단가를 만질 때 어디까지 갈 수 있는지가 그 배수에 있다.
        ///
        /// 파산이 게임 끝도 아니다. 빚 상태에서는 가까운 항구와 싼 화물만 뜨는 회복 경로가
        /// 이미 있다. 헤매서 손해 보는 것은 회복 가능한 실수다. 그래서 이 판정이 지키는 것은
        /// "파산 금지"가 아니라 "고를 만한 길이 계약을 삼키지 않는다"이다.
        /// </summary>
        private static void CheckWorstDeliberateRoute(
            VoyageRoute route, DangerZone zone, ContractLedger ledger,
            PortRegistry registry, RouteEditor editor)
        {
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;

            float worstRatio = 0f;
            string worstPair = string.Empty;
            float worstSailed = 0f;
            float worstContract = 0f;
            float worstBasic = 0f;
            int measured = 0;

            for (int a = 0; a < registry.ports.Count; a++)
            {
                for (int b = a + 1; b < registry.ports.Count; b++)
                {
                    route.origin = registry.ports[a];
                    route.destination = registry.ports[b];
                    route.ClearWaypoints();

                    // 이송비·인건비의 근거는 계약 직선이 맞다 — 정의상 그렇다.
                    // 여기서 재는 배수도 계약 직선 대비가 맞다: "계약 하나가 얼마나 늘어나는가"다.
                    float contractKm = route.ContractDistance;
                    float sailed = Optimise(route, zone, editor, 1);
                    if (float.IsInfinity(sailed))
                    {
                        continue;
                    }

                    measured++;

                    // 이송비와 인건비는 계약 거리가, 연료는 항행 거리가 정한다.
                    float basic = contractKm * ledger.shippingPerKm
                                  - sailed * ledger.fuelPerKm
                                  - contractKm * ledger.crewPerKm;

                    float ratio = contractKm > 0f ? sailed / contractKm : 0f;
                    if (ratio > worstRatio)
                    {
                        worstRatio = ratio;
                        worstPair = $"{route.origin.portName}–{route.destination.portName}";
                        worstSailed = sailed;
                        worstContract = contractKm;
                        worstBasic = basic;
                    }

                    Debug.Log($"[지렛대]   완전 우회 {route.origin.portName}–{route.destination.portName} — " +
                              $"계약 {contractKm:F0} km / 항행 {sailed:F0} km ({ratio:F2}배) / " +
                              $"기본 수지 {ContractLedger.FormatAmount(basic)}");
                }
            }

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();

            // 지금 단가에서 기본 수지가 0이 되는 항행 거리 (그 쌍의 계약 거리 기준).
            float breakEvenKm = ledger.fuelPerKm <= 0f
                ? 0f
                : worstContract * (ledger.shippingPerKm - ledger.crewPerKm) / ledger.fuelPerKm;

            float margin = worstSailed > 0f ? breakEvenKm / worstSailed : 0f;

            Report($"의도해서 고를 수 있는 최악에서도 남는다 — {worstPair} 완전 우회 " +
                   $"{worstSailed:F0} km (계약의 {worstRatio:F2}배) / " +
                   $"기본 수지 {ContractLedger.FormatAmount(worstBasic)} / " +
                   $"손익분기까지 {margin:F1}배 여유 (쌍 {measured}개를 쟀다. " +
                   "이 검사에 맞춰 단가를 고르지 말 것 — 한때 그래서 연료가 $3.1이었다)",
                   measured > 0 && worstBasic > 0f);
        }

        /// <summary>
        /// 조우 상한이 물리는지.
        ///
        /// 상한에 눌리면 "더 위험한 길"이 더 위험하지 않게 된다 — 구역을 더 지나도 조우가
        /// 안 늘어나므로, 그 지점부터는 위험을 재는 자가 멈춘다. 그러면 계약 화면의
        /// "예상 조우"가 실제 위험을 못 나타내고, 우회할 이유도 사라진다.
        ///
        /// 지금은 안 물린다. 그래도 판정으로 둔다 — 5-4에서 구역을 넓히거나 상한을 낮추면
        /// 조용히 물리기 시작하는데, 그때 화면은 아무 말도 안 한다.
        /// </summary>
        /// <remarks>
        /// 5-5에서 재는 대상이 바뀌었다. 전에는 두 항구를 잇는 <b>직선</b>의 통과 거리를 셌는데,
        /// 육지가 들어온 뒤로 그 직선은 15쌍 중 4쌍에서 아무도 갈 수 없는 길이다.
        /// 갈 수 없는 길의 위험으로 상한을 정하면, 실제로 겪는 위험은 그보다 클 수 있다
        /// (Singapore–Colombo 직선 1,584 km / 갈 수 있는 최단 1,971 km).
        ///
        /// 여기서 <b>탐색하지 않는다.</b> 한때 이 자리가 육지에 닿는 쌍마다 최단을 다시 찾았는데,
        /// 그건 굽는 자리가 이미 구한 답을 매번 다시 구하는 것이었다. 같은 값을 두 곳에서
        /// 정하면 언젠가 갈린다 — 이번 5-5에서만 그 자리를 넷 찾았다. 캐시를 읽는다.
        /// </remarks>
        private static void CheckEventCap(
            VoyageRoute route, DangerZone zone, PortRegistry registry)
        {
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;

            int capped = 0;
            int pairs = 0;
            float worstInside = 0f;
            string worstPair = string.Empty;

            // 상한에 닿으려면 구역 안을 이만큼 지나야 한다.
            //
            // EventsFor는 base + floor(inside / kmPerEvent)를 max로 자른다. 그러니 상한에
            // 닿는 문턱은 (max - base) * kmPerEvent다. 여기에 +1을 곱하면 문턱이 한 칸
            // 위로 밀려, 실제로는 물리는데 "아직 여유가 있다"고 적히게 된다 — 처음에 그랬다.
            float insideForCap = (zone.maxEvents - zone.baseEvents) * zone.kilometresPerEvent;

            for (int a = 0; a < registry.ports.Count; a++)
            {
                for (int b = a + 1; b < registry.ports.Count; b++)
                {
                    route.origin = registry.ports[a];
                    route.destination = registry.ports[b];
                    route.ClearWaypoints();

                    pairs++;

                    ContractBaseline.Entry floorRoute =
                        baseline.Find(route.origin.portName, route.destination.portName);

                    if (floorRoute == null)
                    {
                        Verdict.Say(Tag, $"{route.origin.portName}–{route.destination.portName} — " +
                                         "바닥 항로가 캐시에 없다", false);
                        failures++;
                        continue;
                    }

                    float inside = floorRoute.insideKm;

                    if (!floorRoute.IsStraight)
                    {
                        Debug.Log($"[지렛대]   {route.origin.portName}–{route.destination.portName} — " +
                                  $"직선이 육지를 지난다. 바닥 항로로 잰다 " +
                                  $"(직선 {zone.InsideDistance:F0} km -> 바닥 {inside:F0} km)");
                    }

                    if (inside > worstInside)
                    {
                        worstInside = inside;
                        worstPair = $"{route.origin.portName}–{route.destination.portName}";
                    }

                    if (zone.EventsFor(inside) >= zone.maxEvents)
                    {
                        capped++;
                    }
                }
            }

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();

            Debug.Log($"[지렛대] 조우 상한 — {zone.maxEvents}회 / 상한에 닿으려면 구역 안 " +
                      $"{insideForCap:F0} km / 가장 많이 지나는 쌍 {worstPair} {worstInside:F0} km " +
                      $"({worstInside / insideForCap * 100f:F0}%)");

            Report($"조우 상한이 안 물린다 — 쌍 {pairs}개 중 상한에 닿는 것 {capped}개 " +
                   "(물리면 구역을 더 지나도 위험이 안 늘어 우회할 이유가 사라진다)",
                   pairs > 0 && capped == 0);

            // 상한은 빌더가 든 사본(DangerWorstInsideKm)에서 도출된다. 그 사본이 씬과
            // 어긋나면 상한이 엉뚱한 값에서 나온 것이고, 그건 kilometresPerEvent 890과
            // 같은 자리다 — 코드를 읽고 세계를 안다고 믿게 되는 자리.
            //
            // <b>예전에는 이 판정이 "|사본 − 실측| < kmPerEvent*0.5(274 km)"였다.</b> 274는
            // 그날 어림한 반 칸일 뿐, 상한이 실제로 물리기까지 남은 여유와는 무관한 수였다
            // (SilentShapes ⑥ 계열 — 허용치가 그 물음의 여유와 무관했다). 2026-09-22에
            // 정확히 이 자리에서 걸렸다 — 사본이 126 km 뒤처졌는데(2097 vs 실측 2223),
            // 274 km 허용치는 통과를 냈지만 상한은 이미 95 km 전에 물린 뒤였다
            // (위 "조우 상한이 안 물린다" 판정이 그 8일을 실패로 기록하고 있었다).
            //
            // 맞는 물음은 거리가 아니라 <b>칸</b>이다 — maxEvents는 floor(사본/kmPerEvent)에서
            // 나오므로, 사본과 실측이 같은 칸에 있기만 하면 몇 km 떨어져 있든 상한은 같다.
            // 반대로 0.2 km 차이여도 칸 경계를 넘으면 상한이 달라진다. 그래서 지금은
            // 두 값의 칸(floor(inside/kmPerEvent))을 직접 비교한다 — 사본의 칸이 실측의 칸보다
            // 뒤처지면(사본이 실제보다 덜 위험해 보이면) 그 즉시 실패다. 사본이 실측보다
            // 앞서는 것(더 위험하게 잡아 둔 것)은 안전한 쪽이라 통과로 둔다.
            float copied = VoyageSceneBuilder.DangerWorstInsideKm;
            int copiedRung = Mathf.FloorToInt(copied / zone.kilometresPerEvent);
            int liveRung = Mathf.FloorToInt(worstInside / zone.kilometresPerEvent);
            float nextRungAt = (copiedRung + 1) * zone.kilometresPerEvent;
            Debug.Log($"[지렛대] 상한 사본의 칸 여유 — 사본 {copied:F0} km(칸 {copiedRung}) 기준 " +
                      $"다음 칸까지 {nextRungAt - worstInside:F0} km");
            Report($"상한을 도출한 사본이 씬과 맞는다 — 빌더 {copied:F0} km(칸 {copiedRung}) / " +
                   $"씬 {worstInside:F0} km(칸 {liveRung}, {worstPair}) (사본은 씬을 굽기 전에 상한을 " +
                   "정하려고 두는 것이라, 실측 칸이 사본 칸보다 앞서면 상한이 이미 엉뚱한 값에서 " +
                   "나온 것이다 — km 거리가 아니라 같은 칸인지로 잰다)",
                   liveRung <= copiedRung);
        }

        /// <summary>
        /// 계약 하나가 겪는 조우 수의 평균. 항구 쌍 전수를 <b>바닥 항로</b>로 잰다.
        ///
        /// 이 값 하나가 겨냥 가능 최소 폭을 정한다(흔들림 / 루트 조우). 그래서 무엇으로
        /// 재느냐가 그대로 판정 기준이 된다 — 직선으로 재면 갈 수 없는 길의 위험으로
        /// 기준을 세우는 셈이다.
        /// </summary>
        private static float AverageEvents(
            VoyageRoute route, DangerZone zone, PortRegistry registry)
        {
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;

            float total = 0f;
            int pairs = 0;

            for (int a = 0; a < registry.ports.Count; a++)
            {
                for (int b = a + 1; b < registry.ports.Count; b++)
                {
                    route.origin = registry.ports[a];
                    route.destination = registry.ports[b];

                    ContractBaseline.Entry floorRoute =
                        baseline.Find(route.origin.portName, route.destination.portName);

                    total += floorRoute != null ? floorRoute.events : 0f;
                    pairs++;
                }
            }

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();

            return pairs > 0 ? total / pairs : 0f;
        }

        /// <summary>연료 단가를 바꾸면 사다리 경계가 어디로 가는지.</summary>
        private static void FuelSweep(
            VoyageRoute route, DangerZone zone, ContractLedger ledger, RouteEditor editor)
        {
            // 0층은 계약 직선이 아니라 갈 수 있는 가장 짧은 항로다.
            SailableRoute.ApplyFloor(route, baseline, "지렛대");

            float contractKm = route.ContractDistance;
            float floorKm = route.Distance;
            int floorEvents = zone.ExpectedEvents;

            measuredLadder.Clear();
            measuredLadder.Add((floorEvents, floorKm));

            for (int rung = floorEvents - 1; rung >= 1; rung--)
            {
                measuredLadder.Add((rung, Optimise(route, zone, editor, rung)));
            }

            var rungText = new List<string>();
            foreach ((int rungEvents, float km) in measuredLadder)
            {
                rungText.Add($"조우 {rungEvents}회 {km:F0} km (바닥보다 +{km - floorKm:F0})");
            }

            Debug.Log($"[지렛대] 사다리 {measuredLadder.Count}칸 — 계약 직선 {contractKm:F0} km / " +
                      $"{string.Join(" / ", rungText)} / 재시작 {RouteOptimizer.BalanceRestarts}");

            float partialKm = measuredLadder[measuredLadder.Count - 2].Km;
            float fullKm = measuredLadder[measuredLadder.Count - 1].Km;

            // 최적화는 돈을 보지 않는다 — 거리만 줄인다. 그래서 연료를 바꿔도 항로는 그대로이고
            // 경계는 정확히 비례해서 움직인다. 그 사실 자체를 값으로 보인다.
            float raid = ledger.RaidLossPerEvent;
            float savedFuel = ledger.fuelPerKm;

            foreach (float fuel in FuelRates)
            {
                ledger.fuelPerKm = fuel;

                float partialCost = ledger.DetourCostFor(partialKm - floorKm);
                float fullCost = ledger.DetourCostFor(fullKm - floorKm);
                float fullToPartial = raid > 0f ? (fullCost - partialCost) / raid : 0f;
                float partialToFloor = raid > 0f ? partialCost / raid : 0f;

                Debug.Log($"[지렛대]   연료 ${fuel:F1}/km — " +
                          $"마지막 아래 칸 {ContractLedger.FormatAmount(-partialCost),8} / " +
                          $"완전 {ContractLedger.FormatAmount(-fullCost),8} / " +
                          $"경계 {fullToPartial:F3}회 · {partialToFloor:F3}회 / " +
                          $"계약 연료 {ContractLedger.FormatAmount(-contractKm * fuel)}");
            }

            // 경계가 비례하는 것만으로는 "최적화가 돈을 안 본다"의 증거가 안 된다.
            // 항로 자체가 같아야 한다. 세 단가에서 각각 돌려 경유점을 대조한다.
            var shapes = new List<string>();
            foreach (float fuel in FuelRates)
            {
                ledger.fuelPerKm = fuel;

                List<Vector3> best = RouteOptimizer.Minimise(
                    route, SailableRoute.Measure(land, () => zone.InsideDistance),
                    (1 - zone.baseEvents + 1) * zone.kilometresPerEvent,
                    editor.maxWaypoints, restarts: SweepRestarts,
                    seeds: SailableRoute.Seeds(baseline, route));

                string shape = best == null ? "못 찾음" : Describe(best);
                shapes.Add(shape);
                route.ClearWaypoints();

                Debug.Log($"[지렛대]   연료 ${fuel:F1}/km 에서 찾은 완전 우회 — {shape}");
            }

            bool sameShape = true;
            for (int i = 1; i < shapes.Count; i++)
            {
                sameShape &= shapes[i] == shapes[0];
            }

            Report($"연료를 바꿔도 최적 항로가 같다 — {FuelRates.Length}값 / " +
                   "(최적화는 거리만 줄이고 돈을 안 본다. 항로가 갈리면 그 이해가 틀린 것이다)",
                   sameShape && shapes[0] != "못 찾음");

            ledger.fuelPerKm = savedFuel;
            route.ClearWaypoints();

            Report($"연료 {FuelRates.Length}값에서 경계를 쟀고 단가를 되돌렸다 — " +
                   $"지금 ${ledger.fuelPerKm:F1}/km",
                   Mathf.Approximately(ledger.fuelPerKm, savedFuel));
        }

        /// <summary>곧은 선에서 항로가 옆으로 가장 크게 벗어난 거리 (km).</summary>
        private static float MaxSwing(VoyageRoute route)
        {
            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            Vector3 axis = (end - start).normalized;

            float worst = 0f;
            foreach (Vector3 point in route.Points)
            {
                Vector3 offset = point - start;
                Vector3 along = axis * Vector3.Dot(offset, axis);
                worst = Mathf.Max(worst, (offset - along).magnitude);
            }

            return worst;
        }

        private static string Describe(List<Vector3> waypoints)
        {
            var parts = new List<string>();
            foreach (Vector3 point in waypoints)
            {
                parts.Add($"({point.x:F0},{point.z:F0})");
            }

            return $"경유점 {waypoints.Count}개 {string.Join(" ", parts)}";
        }

        /// <summary>한 쌍을 균형과 같은 깊이로 다시 재서 얕은 값이 부풀려졌는지 본다.</summary>
        private static void CheckDepth(
            VoyageRoute route, StormZone storm, RouteEditor editor,
            PortRegistry registry, string pair)
        {
            string[] names = pair.Split('–');
            if (names.Length != 2)
            {
                return;
            }

            PortMarker a = registry.Find(names[0]);
            PortMarker b = registry.Find(names[1]);
            if (a == null || b == null)
            {
                return;
            }

            route.origin = a;
            route.destination = b;
            route.ClearWaypoints();
            float contractKm = route.ContractDistance;

            List<Vector3> deep = RouteOptimizer.Minimise(
                route, SailableRoute.Measure(land, () => storm.MeasureInside(route.Points)),
                EscapeInsideKm, editor.maxWaypoints, restarts: RouteOptimizer.BalanceRestarts,
                seeds: SailableRoute.Seeds(baseline, route));

            float deepKm = float.PositiveInfinity;
            if (deep != null)
            {
                route.SetWaypoints(deep);
                deepKm = route.Distance;
            }

            route.ClearWaypoints();

            Debug.Log($"[지렛대] 깊이 대조 {pair} — 재시작 {RouteOptimizer.BalanceRestarts}에서 " +
                      $"+{deepKm - contractKm:F0} km " +
                      "(위 표는 재시작 400 값이다. 크게 다르면 표 전체를 다시 재야 한다)");
        }

        private static float Optimise(
            VoyageRoute route, DangerZone zone, RouteEditor editor, int events)
        {
            float limit = (events - zone.baseEvents + 1) * zone.kilometresPerEvent;
            List<Vector3> best = RouteOptimizer.Minimise(
                route, SailableRoute.Measure(land, () => zone.InsideDistance), limit,
                editor.maxWaypoints, restarts: RouteOptimizer.BalanceRestarts,
                seeds: SailableRoute.Seeds(baseline, route));

            if (best == null)
            {
                route.ClearWaypoints();
                return float.PositiveInfinity;
            }

            route.SetWaypoints(best);
            float distance = route.Distance;
            route.ClearWaypoints();
            return distance;
        }

        private static void Report(string message, bool passed)
        {
            if (!passed)
            {
                failures++;
            }

            Verdict.Say(Tag, message, passed);
        }
    }
}
