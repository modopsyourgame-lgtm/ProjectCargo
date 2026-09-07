namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// <b>지도에서 보이기만 하는 값들.</b> 균형에 안 들어간다.
    ///
    /// ── 왜 따로 있는가 ────────────────────────────────────────────
    ///
    /// 이 값들은 <c>VoyageSceneBuilder.cs</c> 안에 있었는데, 그 파일은
    /// <see cref="BalanceChecks"/>의 <c>BalanceCritical</c> 명단에 들어 있다.
    /// 항구·구역·육지 폴리곤을 놓는 자리라 균형에 정말로 들어가기 때문이다.
    ///
    /// 그래서 <b>색 하나만 바꿔도 균형 도장이 깨졌다.</b> 도장을 되살리려면
    /// 두 시간 넘게 걸리는 균형 검증을 다시 돌려야 했고, 그러니 색을 못 건드렸다.
    /// 눈으로 보고 고쳐야 하는 값이 가장 고치기 어려운 자리에 있었던 셈이다.
    ///
    /// 여기로 옮기면 색을 바꿔도 도장이 그대로다 — 이 파일은 명단에 없다.
    /// <b>그게 값으로 확인됐는지는</b> 아래 "확인한 것"을 보라.
    ///
    /// ── 여기 들어올 수 있는 것 ────────────────────────────────────
    ///
    /// <b>화면에만 영향을 주는 값.</b> 색·선 굵기·표시 크기.
    /// 어떤 항로가 싼지, 어떤 칸이 몇 회인지에 <b>손톱만큼도</b> 안 닿아야 한다.
    ///
    /// 넣기 전에 물을 것 — "이 값을 두 배로 하면 균형값이 바뀌는가?"
    /// 바뀌면 여기가 아니라 빌더에 남아야 한다. 예를 들어 육지 폴리곤의 꼭짓점은
    /// 색이 아니라 <b>세계</b>라서 여기 오면 안 된다.
    ///
    /// ── 확인한 것 (2026-09-07) ────────────────────────────────────
    ///
    /// 옮긴 뒤 <see cref="LandHex"/>를 바꿔 씬을 다시 굽고 균형 도장을 대조했다.
    /// 도장이 그대로였다 — 값은 커밋 메시지에 적었다.
    /// </summary>
    public static class VoyagePalette
    {
        // ── 바다와 배경 ──────────────────────────────────────────────

        /// <summary>바다. 육지 대비의 기준이 되는 색이다.</summary>
        public const string SeaHex = "#0E2A47";

        /// <summary>지도 밖 배경.</summary>
        public const string BackgroundHex = "#081A2E";

        // ── 육지 ─────────────────────────────────────────────────────

        /// <summary>
        /// 육지 채움. 지금은 D안(#3E5165)이다 — 바다와 1.78:1.
        ///
        /// 후보와 대비값은 <see cref="LandEdgeHex"/> 주석에 표로 적었다.
        /// </summary>
        public const string LandHex = "#3E5165";

        /// <summary>
        /// 해안선.
        ///
        /// ── 후보와 대비 (WCAG 상대 휘도 비, 바다 #0E2A47 기준) ───────
        ///
        /// <b>고른 것은 D다</b>(2026-09-07). 아래 표에서 육지/바다와 위험 구역이
        /// 함께 버티는 유일한 자리다.
        /// <code>
        ///  후보                        육지      육지/바다   해안선     해안선/바다  해안선/육지
        ///  옛것                        #2C3A4A   1.26:1    #465A6E   2.05:1    1.63:1
        ///  A 채움 한 단 밝게             #3E5165   1.78:1    #6E88A3   3.97:1    2.22:1
        ///  B map.svg 값                #857963   3.41:1    #D6C9A8   8.87:1    2.60:1
        ///  C 채움 그대로 + 밝은 해안선     #2C3A4A   1.26:1    #D6C9A8   8.87:1    7.06:1
        ///  <b>D 살짝 밝게 + 밝은 해안선   #3E5165   1.78:1    #D6C9A8   8.87:1    4.97:1</b>
        ///  E 시험한 초록                #4A5F42   2.09:1    #D6C9A8   8.87:1    4.25:1
        ///  F 회색 한 단                 #4A4A4A   1.64:1    #D6C9A8   8.87:1    5.39:1
        ///  G 푸른 회색                  #55606B   2.27:1    #D6C9A8   8.87:1    3.91:1
        /// </code>
        ///
        /// 겹쳐 그리는 것들이 <b>육지 위에서</b> 읽히는가 (채움색이 정한다):
        /// <code>
        ///                    옛것/C   A/D    B      E 초록  F 회색  G 푸른회색
        ///  위험 구역 #C23A3A   2.19    1.54   1.24   1.32   1.67   1.21
        ///  폭풍 구역 #7A8FA6   3.48    2.45   1.28   2.10   2.66   1.93
        ///  남은 항로 #FFFFFF  11.59    8.17   4.27   6.98   8.86   6.42
        ///  항구     #FFA23A   5.79    4.08   2.13   3.49   4.42   3.20
        ///  경유점   #A3DAFF   7.75    5.46   2.86   4.67   5.92   4.29
        /// </code>
        ///
        /// <b>채움을 밝힐수록 그 위의 것들이 안 읽힌다.</b> 두 요구가 서로 반대라
        /// 어느 후보도 둘 다 이기지 못한다. 실제로 눈으로 본 것 —
        /// <b>E(초록)를 화면에서 봤고 물렸다</b>: 육지는 더 잘 갈리지만(2.09:1)
        /// 위험 구역이 1.32:1 로 떨어져 붉은 원이 육지 위에서 뭉갠다.
        /// F·G도 표에서 같은 값을 낸다 — G는 위험이 1.21:1 로 더 나쁘고,
        /// F는 위험이 1.67:1 로 낫지만 육지/바다가 1.64:1 로 D보다 못하다.
        /// B는 육지를 가장 잘 가르지만 위험 1.24:1, 항구 2.13:1 이다 —
        /// 항구는 해안에 있으니 그 자리가 아프다.
        /// </summary>
        public const string LandEdgeHex = "#4A4A4A";

        /// <summary>
        /// 해안선 굵기 (지도 unit = km).
        ///
        /// ── 화면에서 몇 픽셀인가 ──────────────────────────────────
        /// <code>
        ///  전체 지도 (세로 1080px)   km당 0.573 px  →  3.14 km 는 1.80 px
        ///  미니맵   (세로  260px)   km당 0.085 px  →  3.14 km 는 0.27 px   ← 사라진다
        /// </code>
        ///
        /// 1 px 이 되려면 전체 지도는 1.7 km, <b>미니맵은 11.7 km</b>가 필요하다.
        /// 지금 값(3.14)은 전체 지도에는 맞고 미니맵에서는 안 보인다.
        ///
        /// 미니맵까지 보이게 하려면 4배(12.6)로 올려야 하는데, 그러면 전체 지도에서
        /// 7.2 px 짜리 굵은 테두리가 된다. <b>한 값으로 둘 다 맞출 수 없다</b> —
        /// 미니맵이 지도의 6.7분의 1 축척(0.085 / 0.573 px/km)이기 때문이다.
        /// 굵기를 화면마다 따로 두는 것은 6-4에서 볼 일이다.
        /// </summary>
        public const float LandEdgeWidth = 3.1437f;

        /// <summary>
        /// <b>색만 바꿔 끼운다.</b> 씬은 안 건드린다.
        ///
        /// ── 왜 따로 있는가 ────────────────────────────────────────
        ///
        /// 상수를 이 파일로 옮기니 <b>소스 쪽은</b> 균형 중요 파일을 하나도 안 건드리게 됐다
        /// (값으로 확인: LandHex 를 바꾸고 11개 전부 "같다").
        /// 그런데 색이 화면에 닿으려면 씬을 다시 구워야 했고,
        /// <b>굽기가 Voyage.unity 를 다시 쓴다</b> — 그 파일은 명단에 있다. 도장이 다시 깨졌다.
        ///
        /// 씬은 재질을 GUID 로 가리킬 뿐이라, <b>재질 애셋만 고쳐 쓰면</b> 색이 바로 바뀐다.
        /// 그러면 균형 중요 파일이 하나도 안 바뀐다.
        ///
        /// 굵기(<see cref="LandEdgeWidth"/>)는 메시에 구워지므로 여기서 못 바꾼다 —
        /// 그건 씬을 다시 구워야 하고, 그때는 도장도 다시 찍어야 한다.
        ///
        /// ── 컴파일 중에는 안 돈다 (2026-09-07) ────────────────────
        ///
        /// 상수를 고치고 <b>컴파일이 끝나기 전에</b> 눌러 옛 색이 그대로 끼워졌다.
        /// 로그에 순서가 남아 있다 — 메뉴가 옛 색을 찍은 줄(491)이
        /// 컴파일 요청(545)보다 앞이었다. 저장한 .cs 는 Unity 가 포커스를 받아야 읽고
        /// 3~6초 컴파일하는데, 그 사이 클릭은 <b>옛 어셈블리</b>로 돈다.
        /// 검사는 다른 프로세스에서 새로 컴파일하니 이걸 못 본다.
        /// </summary>
        [UnityEditor.MenuItem("Tools/Voyage/Apply Map Palette (색만)")]
        public static void Apply()
        {
            if (CompileGuard.Busy("Apply Map Palette"))
            {
                return;
            }

            VoyageAssetFactory.CreateUnlit(MaterialFolder, "Sea", SeaHex);
            VoyageAssetFactory.CreateUnlit(MaterialFolder, "Land", LandHex);
            VoyageAssetFactory.CreateUnlit(MaterialFolder, "LandEdge", LandEdgeHex);

            UnityEngine.Debug.Log(
                $"[팔레트] 색을 바꿔 끼웠다 — 바다 {SeaHex} / 육지 {LandHex} / 해안선 {LandEdgeHex}. " +
                "씬은 안 건드렸으니 균형 도장은 그대로다. " +
                $"굵기({LandEdgeWidth:F2} km)는 메시에 구워져 있어 여기서 못 바꾼다");

            ReportLiveScene();
        }

        /// <summary>
        /// 누른 직후 <b>열려 있는 씬의 렌더러</b>가 무엇을 잡고 있는지 값으로 남긴다.
        ///
        /// 2026-09-07 에 이 메뉴가 지도를 통째로 마젠타로 만들었다. 파일은 전부 맞았는데
        /// 씬이 잡고 있던 재질 객체가 파괴돼 있었다. 파일을 봐서는 안 보이는 병이라
        /// 렌더러 쪽 값을 여기서 바로 찍는다. 판정은 <c>MapPaletteCheck</c>가 맺는다.
        /// </summary>
        private static void ReportLiveScene()
        {
            int empty = 0;
            int total = 0;
            string landSeen = "안 보임";
            foreach (UnityEngine.Renderer renderer in UnityEngine.Object.FindObjectsByType<UnityEngine.Renderer>(
                         UnityEngine.FindObjectsInactive.Include, UnityEngine.FindObjectsSortMode.None))
            {
                foreach (UnityEngine.Material material in renderer.sharedMaterials)
                {
                    total++;
                    if (material == null)
                    {
                        empty++;
                    }
                    else if (material.name == "Land" && material.HasProperty("_BaseColor"))
                    {
                        landSeen = "#" + UnityEngine.ColorUtility.ToHtmlStringRGB(material.GetColor("_BaseColor"));
                    }
                }
            }

            UnityEngine.Debug.Log(
                $"[팔레트] 열려 있는 씬 — 재질 칸 {total}개 중 빈 칸 {empty}개 (빈 칸은 마젠타로 보인다) / " +
                $"렌더러가 잡은 육지 색 {landSeen} (목표 {LandHex})");
        }

        private const string MaterialFolder = "Assets/Materials";
    }
}
