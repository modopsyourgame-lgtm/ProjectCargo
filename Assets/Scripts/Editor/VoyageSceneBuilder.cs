using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// Voyage 씬을 코드로 조립한다.
    /// 좌표·색·치수를 전부 여기에 모아 두면 씬을 언제든 같은 상태로 재생성할 수 있고,
    /// 배치모드에서 검증까지 자동으로 돌릴 수 있다.
    /// </summary>
    public static class VoyageSceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/Voyage.unity";
        private const string MaterialFolder = "Assets/Materials";
        private const string MeshFolder = "Assets/Meshes";
        private const string FontFolder = "Assets/Fonts";

        // TMP 기본 폰트(LiberationSans)에는 한글 글리프가 없어 HUD 라벨이 빈 사각형으로 나온다.
        // 나눔고딕은 OFL 라이선스라 프로젝트에 포함해 배포해도 문제가 없다.
        private const string SystemFontPath = @"C:\Windows\Fonts\NanumGothic.ttf";
        private const string ProjectFontPath = FontFolder + "/NanumGothic.ttf";
        private const string FontAssetPath = FontFolder + "/NanumGothic SDF.asset";

        // ── 색 (명세 지정) ──────────────────────────────────────────────
        // 보이기용 값은 VoyagePalette 에 있다 — 이 파일은 균형 도장이 보는 명단에 들어 있어
        // 색 하나를 고쳐도 도장이 깨지기 때문이다. 이유는 그쪽 주석에.
        private const string SeaHex = VoyagePalette.SeaHex;
        private const string BackgroundHex = VoyagePalette.BackgroundHex;
        private const string PortHex = "#FFA23A";
        private const string ShipHex = "#F2F2F2";
        private const string RemainingHex = "#FFFFFF";
        private const string TraveledHex = "#5A7A96";
        private const float TraveledAlpha = 0.5f;
        private const float HudPanelAlpha = 0.5f;

        // ── 축척 ────────────────────────────────────────────────────────
        // 1 unit = 1 km로 고정한다. 항구 좌표는 실제 위경도 차이에서 나온 값이다.
        //   Singapore 1.3521°N 103.8198°E / Colombo 6.9271°N 79.8612°E
        //   동서 2660 km, 남북 616 km → 항로 2730.4 unit (haversine 2715 km 대비 0.6% 오차)
        // Colombo가 서쪽이므로 x가 음수다.
        private static readonly Vector3 PortAPosition = new Vector3(1330f, 0f, -308f);
        private static readonly Vector3 PortBPosition = new Vector3(-1330f, 0f, 308f);

        private const string PortAName = "Singapore";
        private const string PortBName = "Colombo";

        // ── 항구 여섯 개 (인도양~말라카) ────────────────────────────────
        //
        // 좌표는 실제 위경도에서 낸다. 눈대중으로 흩어 놓으면 거리 폭도 위치 관계도 임의값이 되고,
        // 그 위에서 잡은 균형은 근거가 없다.
        //
        // 환산 기준은 이미 있던 두 항구다. Singapore(1330,-308)와 Colombo(-1330,308)를
        // 그대로 맞히는 축척을 쓰므로 그 둘은 한 자리도 움직이지 않는다 —
        // 위험 구역과 폭풍 구역이 그 두 점 위에 놓여 있고, 지금까지 잰 균형이 전부 거기 서 있다.
        //
        // 경도와 위도의 축척이 미세하게 다르다(110.97 vs 110.40 unit/도, 0.5% 차이).
        // 하나로 합치면 두 기준 항구가 각각 10 unit쯤 움직인다 — 그쪽이 지리적으로는 더 옳지만,
        // 기준점이 움직이면 지금까지 잰 값이 전부 어긋난다. 여기서는 기준점 보존을 택했다.
        private const float AnchorLon = 103.82f;    // Singapore
        private const float AnchorLat = 1.35f;
        private const float SecondLon = 79.85f;     // Colombo
        private const float SecondLat = 6.93f;

        // 축척은 적어 두지 않고 두 기준 항구에서 낸다.
        // 110.97처럼 반올림한 값을 적으면 Colombo가 0.05 unit 어긋난다 —
        // 눈에 보이지도 않는 크기지만, "기준점은 움직이지 않는다"가 규칙이면 지켜져야 확인이 된다.
        private static float LonPerUnit =>
            (PortBPosition.x - PortAPosition.x) / (SecondLon - AnchorLon);   // 110.9721

        private static float LatPerUnit =>
            (PortBPosition.z - PortAPosition.z) / (SecondLat - AnchorLat);   // 110.3943

        /// <summary>항구 하나의 정의. 이름과 실제 위경도만 든다 — 좌표는 여기서 낸다.</summary>
        private readonly struct PortSpec
        {
            public readonly string Name;
            public readonly float Latitude;
            public readonly float Longitude;

            public PortSpec(string name, float latitude, float longitude)
            {
                Name = name;
                Latitude = latitude;
                Longitude = longitude;
            }

            public Vector3 Position => new Vector3(
                (Longitude - AnchorLon) * LonPerUnit + PortAPosition.x, 0f,
                (Latitude - AnchorLat) * LatPerUnit + PortAPosition.z);
        }

        // ── 화물 네 종류 ────────────────────────────────────────────────
        //
        // 배수는 손실에 비례시키지 않는다. 비례시키면 네 화물이 한 점에서 동시에 갈려
        // 가운데 둘(의류·자동차)이 죽은 선택지가 된다. 비싼 쪽으로 갈수록 배수 증가폭을 줄여
        // 갈림점을 어긋나게 놓으면 네 칸이 각각 자기 실력 구간을 갖는다.
        //
        // 배수를 키우는 데도 상한이 있다. 손실 차이($32,000)가 이송 기준액($120,138)에 비해 커서,
        // 전자제품이 1.88배를 넘으면 무개입에서도 전자제품이 이득이 되어 선택이 사라진다.
        // 지금 값이면 실력 0~21% 곡물 / 21~49% 의류 / 49~77% 자동차 / 77~100% 전자제품이다.
        // ── 기준 계약 ───────────────────────────────────────────────────
        //
        // 계약 조건(배수·손실)은 화물표에서 온다. 여기서 정하는 것은 어느 화물이냐뿐이다.
        // 계약을 목록에서 골라 받는 일은 5-2c 이후다. 그때까지 기준 계약 하나를 둔다.
        private const string InitialCargoName = "곡물";

        private static readonly (string Name, float Loss, float Multiplier)[] Cargoes =
        {
            ("곡물", 8000f, 1.00f),
            ("의류", 14000f, 1.13f),
            ("자동차", 24000f, 1.27f),
            ("전자제품", 40000f, 1.37f),
        };

        private static readonly PortSpec[] Ports =
        {
            new PortSpec("Singapore", 1.35f, 103.82f),
            new PortSpec("Penang", 5.41f, 100.34f),
            new PortSpec("Yangon", 16.87f, 96.20f),
            new PortSpec("Kolkata", 22.57f, 88.36f),
            new PortSpec("Chennai", 13.08f, 80.27f),
            new PortSpec("Colombo", 6.93f, 79.85f),
        };

        // 카메라 기본 size. 항로 가로 반경 1330을 16:9로 담으면 748.125가 필요하고 여백 195를 더한 값이다.
        private const float CameraSize = 943.125f;

        // 화면에 보이는 치수는 카메라 size에 대한 비율로 정해진다.
        // 초기 프로토타입에서 승인받은 비례(카메라 size 45 기준)를 그대로 유지하기 위한 배율.
        private const float PrototypeCameraSize = 45f;
        private const float VisualScale = CameraSize / PrototypeCameraSize;       // 20.9583

        // ── 배치 ────────────────────────────────────────────────────────
        private const float MapSize = 200f * VisualScale;                         // 4191.67

        private const float PortOuterDiameter = 5f * VisualScale;                 // 104.79
        private const float PortRingThickness = 0.4f * VisualScale;               // 8.38
        private const float PortDotDiameter = 1.2f * VisualScale;                 // 25.15
        private const float PortLabelOffset = 3f * VisualScale;                   // 62.87

        private const float ShipLength = 6f * VisualScale;                        // 125.75
        private const float ShipBaseWidth = 3f * VisualScale;                     // 62.87

        private const float RouteLineWidth = 0.3f * VisualScale;                  // 6.29
        private const float RouteDashLength = 2f * VisualScale;                   // 41.92
        private const float RouteGapLength = 1.5f * VisualScale;                  // 31.44

        private const string SeaSceneName = "Sea";
        private const float FadeDuration = 0.5f;

        // 위험 구역이 없을 때의 대비책. 평소에는 DangerZone이 이 목록을 덮어쓴다.
        private static readonly float[] PirateTriggerProgress = { 0.25f, 0.5f, 0.75f };

        // ── 위험 구역 ───────────────────────────────────────────────────
        // 구역 셋. 직진하면 2519 km를 지나 3회, 하나만 피하면 2회, 둘을 피하면 1회다.
        //
        // 우회 비용은 '내가 설계한 항로'가 아니라 '경유점 5개로 낼 수 있는 최저 비용'으로 재야 한다.
        // 그 기준으로 다시 풀어 나온 배치다. 앞선 배치(17/50/83%, 반경 450)는
        // 완전 우회가 $5,520까지 떨어져 직진이 상위 3%만의 선택이었다.
        //
        // 작은 원 여섯 개를 항로 좌우로 엇갈리게 흩뿌린다. 큰 원 세 개가 겹쳐 붉은 띠가 되는 것이
        // 시각적으로 걸린다는 판단에 따른 배치다 — 하나당 화면폭이 36%에서 19%로 줄었다.
        //
        // 대가는 분명하다. 원이 작으면 조금만 비켜도 벗어나 직진의 이점이 사라진다
        // (직진이 유리해지는 문턱 84% -> 97%). 대신 여섯 개를 전부 벗어나기는 어려워
        // 부분 우회가 최적인 구간이 세 배 넓어진다(폭 0.11 -> 0.35).
        // 자주 마주치는 선택이 실제로 갈리는 쪽을 골랐다.
        //
        // 통과 거리는 합집합으로 세므로 겹친 자리를 두 번 세지 않는다.
        //
        // 우회가 싼 근본 원인은 항로가 길다는 것이고, 그건 5단계에서 계약이 여러 개
        // 생기면 짧은 항로가 나오면서 자연히 풀린다. 지금 항로 길이나 단가를 건드리지 않는다.
        // 좌표는 지도 절대 좌표다. 항로 비율로 저술하지 않는다.
        //
        // 예전에는 "항로의 13% 지점에서 옆으로 329 km"처럼 적었다. 그러면 기준 계약을 바꿔
        // 씬을 다시 만들 때 구역 여섯 개가 통째로 따라 옮겨간다 — 세계가 계약을 따라다니는 것이고,
        // 그러면 어느 항로를 골라도 위험이 똑같아 고를 이유가 사라진다. 세계가 먼저 있어야 한다.
        //
        // 앞의 여섯 개는 옛 항로 기준 값을 그대로 환산한 것이다. Singapore–Colombo 통과 거리가
        // 한 자리도 움직이지 않아야 지금까지 잰 균형이 그대로 선다 — 반올림해 적으면 미세하게
        // 달라지므로 왕복 표기 그대로 박았다.
        //
        // 수마트라 앞바다는 5-3에서 남서로 200 km 옮기고 반경을 300으로 줄였다. 원래 자리는
        // Penang을 52 km 삼키고 있어서 출항·정박이 위험 구역 안에서 일어났다 — 항구를 여섯 개로
        // 늘린 5-2a에서 구역과 대조하지 않아 생긴 상태다. 옮긴 김에 이름도 참말이 됐다:
        // 원래 중심은 3.71°N 98.56°E로 메단 부근 육지였고, 지금은 2.44°N 97.29°E 앞바다다.
        //
        // 뒤의 네 개는 5-3에서 더한 북쪽이다. 남쪽 여섯 개가 Singapore–Colombo 축에 일렬로
        // 깔려 있어 벵골만 북부가 통째로 비어 있었고, Yangon 출발 계약의 62%가 위험 구역에
        // 닿지 않았다. 넷 다 Singapore–Colombo 직선에서 멀리 떨어뜨려 그 축의 값을 건드리지 않는다.
        // 이름은 좌표를 위경도로 되돌려 그 자리의 실제 해역에서 땄다 (아래 주석의 위경도).
        private static readonly (string Name, float X, float Z, float Radius)[] DangerCircles =
        {
            ("말라카 해협", 909.9749f, -548.437744f, 325f),
            ("수마트라 앞바다", 605.724243f, -187.4653854f, 300f),   //  2.44°N,  97.29°E
            ("벵골만 동부", -2.19051361f, 353.611f, 325f),
            ("벵골만 서부", -137.12616f, -350.089142f, 325f),
            // ── 목 (해협) ───────────────────────────────────────────────
            //
            // 옛 「말라카 해협 북부」(1091.72, -31.48, r=180)를 갈아 끼운 것이다. 그 자리는
            // 3.86°N 101.67°E — 말레이 반도 **내륙**이었고, 주석에 "육지 통행 제한이 들어오면
            // 말라카 해협으로 옮겨야 한다"고 적혀 있었다. 육지가 들어왔으므로 옮긴다.
            //
            // 왜 원 하나가 아니라 셋이냐 — 이건 취향이 아니라 값이다.
            // 목이 조우 하나를 <b>물리려면</b> 해안을 바짝 붙어 지날 때의 통과 거리가
            // kilometresPerEvent(548 km)를 넘어야 한다. 해협 폭이 140 km이므로 원 하나로는
            // 2·sqrt(r² − 70²) > 548, 즉 r > 283이 필요하다. 그런데 해협이 140 km 폭에
            // Singapore–Penang이 592 km밖에 안 떨어져 있어서, r≥283짜리 원은 해협 어디에 놓아도
            // 항구를 삼킨다 (3.0°N 100.6°E r=325면 Penang이 원 안 57 km, 가장 좁은 곳 r=325면
            // Singapore가 원 안 28 km). 항구가 구역 안에 들어가면 출항·정박이 구역 안에서
            // 일어나고, 그건 5-3에서 한 번 고친 자리다.
            //
            // 한계값은 <b>합집합</b> 통과 거리에 걸린다. 그래서 작은 원 셋을 해협을 따라 늘어놓으면
            // 하나하나는 항구를 안 삼키면서 합쳐서 548을 넘긴다.
            //
            // 구운 씬에서 잰 값 (Singapore–Colombo, Tools/landprobe --tiers) —
            //   갈 수 있는 최단 2,775 km (계약 직선보다 +44) / 구역 1,971 km = 조우 4회
            //   조우 2회로 내리는 데 +105 km (-$576)  <- 부분 우회는 여전히 싸다
            //   조우 1회로 내리는 데 +1,392 km (-$7,659) <- 순다 해협으로 수마트라를 돈다
            //   부분 우회 칸 폭 0.832회 (겨냥 가능 최소 0.280). 육지 없을 때는 0.072였다.
            //   0.280은 직선으로 센 계약당 조우 평균에서 나온 값이다 — 바닥을 갈 수 있는
            //   최단으로 바꾸면 평균이 올라 최소가 조금 내려간다. 값은 지렛대 검사가 낸다.
            // 항구 여유는 원 가장자리에서 47.8 / 134.0 / 37.1 km다.
            //
            // 재 본 다른 후보: r=180 하나 0.228 / r=250 하나 0.254 / r=290 하나 0.853(Singapore 7 km) /
            // 원 둘 r=200 0.825(여유 35·22 km). 셋이 폭과 여유를 함께 가진 유일한 것이었다.
            ("말라카 해협 남", 1122.4819f, -241.76343f, 170f),   //  1.95°N, 101.95°E
            ("말라카 해협 중", 1022.6078f, -153.44803f, 170f),   //  2.75°N, 101.05°E
            ("말라카 해협 북", 917.18384f, -65.132645f, 170f),   //  3.55°N, 100.10°E

            ("스리랑카 동쪽", -931.698547f, 91.5596161f, 325f),
            ("콜롬보 앞바다", -991.3324f, 681.216f, 325f),

            // 태국만은 말레이 반도 **동쪽**이다. Singapore–Yangon 항로가 실제로는 말라카 해협과
            // 안다만해를 지나야 하는데 이 투영에서는 직선이 반도를 가로지르기 때문에 원이 여기 놓인다.
            // 이상한 것은 원이 아니라 항로다.
            // 육지 통행 제한이 들어오면 이 원은 안다만해(약 8.5°N 97.5°E)로 옮겨야 한다.
            // 지금 항로가 반도를 가로지르기 때문에 여기 있는 것이다.
            ("태국만", 900f, 550f, 325f),                    //  9.12°N,  99.95°E
            ("라카인 앞바다", 50f, 1720f, 325f),              // 19.72°N,  92.29°E
            ("벵골만 중부", -400f, 1200f, 325f),              // 15.01°N,  88.23°E
            ("비샤카파트남 앞바다", -835f, 1511f, 325f),        // 17.83°N,  84.31°E

            // ── 문 (새 해협을 막는 원, 6-4) ─────────────────────────────
            //
            // <b>육지만 더하면 우회가 오히려 싸진다.</b> 이번 측정의 값이다 —
            // 스리랑카만 넣었더니 Penang-Colombo 우회가 394 → 334 km, Yangon-Colombo가
            // 415 → 278 km로 <b>줄었다</b>. 목을 놓으면 감수 항로도 같이 길어지는데
            // 우회 폭은 (노출0 − 최단)이라 둘이 함께 오르면 차이가 준다.
            // 섬을 가운데 놓는 것은 두 항로를 똑같이 밀 뿐이다.
            //
            // <b>일은 우회 통로만 막는 것이다.</b> 좁아진 해협에 작은 원을 놓아 문을 잠그면
            // 그때 비로소 갈린다. 육지 다섯만으로는 열 쌍 중 2쌍이 문턱(경계 0.276)을 넘었고,
            // 문 원 셋을 더하니 5쌍이 됐다.
            //
            // 반지름이 작다 — 지금 원은 170~325인데 이것들은 60~130이다.
            // 해협 폭(팔크 102 · 텐디그리 150 · 그레이트채널 225 km)을 막을 만큼만이다.
            // 그래서 셋을 더해도 위험 원이 바다를 덮는 비율은 19.0% → 19.2%로 0.2%p만 오른다.
            ("팔크 해협 문", -1337.7188f, 600.5097f, 60f),     //  9.58°N,  79.78°E
            ("그레이트 채널 문", 291.3208f, 221.872f, 130f),    //  6.15°N,  94.46°E
            ("텐 디그리 문", 107.1106f, 635.8345f, 90f),       //  9.90°N,  92.80°E
        };

        private const float DangerKilometresPerEvent = 548f;
        private const int DangerBaseEvents = 1;

        /// <summary>
        /// 항구 쌍 전수에서 구역 안을 가장 많이 지나는 거리 (km). Singapore–Chennai가 그 쌍이다.
        ///
        /// <b>이 값은 씬의 사본이다. 진실은 씬이다.</b> 여기 적힌 수를 읽고 세계를 안다고
        /// 믿으면 안 된다 — 구역을 넓히거나 항구를 옮기면 씬 쪽이 올라가고 이 사본은 그대로다.
        /// 방금 kilometresPerEvent에서 정확히 그 일을 겪었다(코드 890 / 씬 548).
        ///
        /// 그래서 손으로 맞추지 않는다. BalanceLeverSweep이 씬에서 다시 재서 이 사본과
        /// 대조하고, 어긋나면 실패로 알린다. 사본을 두는 이유는 상한을 <b>씬을 굽기 전에</b>
        /// 정해야 하기 때문이다 — 굽는 순간 이미 값이 정해져 있어야 한다.
        ///
        /// <b>2026-09-22, 사본을 없애고 굽는 자리에서 직접 재는 방안을 검토했다 — 안 한다.</b>
        /// 기술적으로는 된다. landprobe가 이 전수 탐색(15쌍 최단 항로)을 6~8분에 끝내는 것을
        /// 이미 실측했다(이 파일의 다른 주석). 문제는 <b>언제 다시 재야 하느냐</b>다 — 이 값은
        /// 항구를 옮기거나 육지·위험 원을 바꿀 때만 움직이는데, 그건 드물고 의도적인 지도
        /// 편집이다. 씬 굽기는 그보다 훨씬 자주 일어난다(포트 문구 하나만 고쳐도 다시 굽는다).
        /// 굽는 자리에 6~8분을 매번 붙이면, 지도와 무관한 굽기 아홉 번에 <b>안 써먹는</b> 6~8분을
        /// 아홉 번 태우는 셈이다. 그리고 landprobe는 <b>저장소 소스를 그대로 링크한 별도 실행
        /// 파일</b>이라 굽는 자리(Unity 에디터 프로세스) 안에서 직접 부를 수 없다 — 셸아웃 +
        /// 지금 짓는 중인 지도의 스냅샷 내보내기/읽기 왕복까지 지어야 해서, 비용 대비 얻는 것이
        /// 작다.
        ///
        /// 그래서 사본은 남긴다. 대신 사본이 낡았을 때 <b>반드시 걸리게</b>만 만든다 — 아래
        /// 2026-09-22 항목과 <see cref="BalanceLeverSweep"/>의 "상한을 도출한 사본이 씬과
        /// 맞는다" 판정이 그 몫이다. 사본 + 강한 검증이 매 굽기 6~8분보다 싸다.
        /// </summary>
        /// <remarks>
        /// 5-5에서 1875 → 2097. 육지가 들어오면서 두 가지가 함께 올렸다 —
        /// 목 원 셋이 말라카 해협에 놓였고, 육지를 피하느라 항로가 길어져 구역을 더 지난다.
        ///
        /// <b>재는 대상도 바뀌었다.</b> 전에는 항구를 잇는 <b>직선</b>의 통과 거리였는데,
        /// 육지가 들어온 뒤로 그 직선은 15쌍 중 4쌍에서 아무도 갈 수 없는 길이다.
        /// 갈 수 없는 길의 위험은 상한을 정하는 근거가 못 된다.
        /// 그래서 지금은 <b>갈 수 있는 가장 짧은 항로</b>의 통과 거리로 잰다 (Singapore–Chennai).
        ///
        /// 2026-09-22에 2097 → 2223. 2026-09-14 같은 날 이어진 다른 배치(서쪽 육지 다섯 +
        /// 말라카 목 셋)가 이 사본이 겨눈 값을 다시 올렸는데, 그때는 kilometresPerEvent만
        /// 맞추고 이 사본은 놓쳤다. 8일 동안 조우 상한이 <b>이미 물린 채</b>로 있었다 —
        /// BalanceLeverSweep의 "조우 상한이 안 물린다" 판정이 계속 실패를 냈지만,
        /// "사본이 씬과 맞는다" 판정의 허용치(kilometresPerEvent*0.5 = 274 km)가 실제 여유
        /// (당시 95 km)보다 느슨해 그 실패의 원인을 짚어 주지 못했다. 허용치를 실제 여유
        /// 기준으로 고친 것은 <see cref="BalanceLeverSweep"/>의 해당 판정에 있다.
        /// </remarks>
        internal const float DangerWorstInsideKm = 2223f;

        /// <summary>
        /// 조우 상한.
        ///
        /// 상한이 왜 있느냐 — 한 계약에서 조우가 끝없이 늘어나면 전투만 하다 끝나고,
        /// 정박·정산·다음 계약이라는 판의 뼈대가 무너진다. 시간 상한이지 위험 상한이 아니다.
        ///
        /// 그런데 상한이 <b>실제로 물리면</b> 뜻이 뒤집힌다. 그 구간부터는 구역을 더 지나도
        /// 조우가 안 늘어 위험을 재는 자가 멈춘다 — 항구 화면의 "예상 조우"가 실제 노출을
        /// 못 나타내고, 그 구간을 피할 이유도 사라진다.
        /// 4였을 때 Singapore–Chennai에서 231 km가 그렇게 위험으로 안 세어지고 있었다.
        ///
        /// 그래서 근거 없는 상수로 두지 않는다. 씬에서 가장 많이 지나는 거리가 상한에 못 닿게
        /// 도출한다. EventsFor가 base + floor(inside / km)를 자르므로, 안 물리려면
        /// max > base + floor(worst / km) 여야 한다.
        ///
        /// 지금 값으로 1 + floor(2097 / 548) = 4 이므로 5다.
        /// 구역을 넓혀 worst가 2192를 넘으면 6으로 올려야 하고, BalanceLeverSweep이 그때 걸린다.
        /// <b>여유가 95 km밖에 안 남았다</b> — 원을 조금만 넓혀도 상한이 물린다.
        ///
        /// 마지막 +1이 여유 한 칸이다. 왜 하필 한 칸이냐 —
        /// 조우 하나가 늘어나는 데 548 km가 필요하고, 지금 가장 위험한 계약과 그다음 사이의
        /// 간격이 그보다 좁다. 여유가 0이면 "가장 위험한 계약이 곧 상한"이 되어, 구역을
        /// 조금만 넓혀도 바로 물린다. 두 칸을 두면 상한이 시간 제동으로서의 뜻을 잃는다 —
        /// 조우 6~7회짜리 계약이 실제로 나올 수 있게 되고, 그러면 전투만 하다 끝난다.
        /// 한 칸은 "지금 최악에서 한 걸음 더"라는 뜻이고, 그 한 걸음이 548 km다.
        /// </summary>
        private static readonly int DangerMaxEvents =
            DangerBaseEvents + Mathf.FloorToInt(DangerWorstInsideKm / DangerKilometresPerEvent) + 1;
        private const string DangerZoneHex = "#C23A3A";
        private const float DangerZoneAlpha = 0.2f;

        // ── 폭풍 구역 ───────────────────────────────────────────────────
        // 항로 35% 지점, 항로에서 +180 km. 위험 구역 1(17%)과 2(50%) 사이라
        // 위험 구역과 일부 겹친다 — 겹치는 자리는 둘 다 겪는다.
        //
        // 폭풍은 조우 횟수를 늘리지 않는다. 이미 정해진 조우 중 이 구역 안에서 터지는 것이
        // 해적 대신 폭풍이 될 뿐이라, 계약 시간이 늘지 않는다.
        //
        // 붉은색은 적, 회청색은 날씨다. 같은 지도 위에서 두 종류의 위험을 색으로 가른다.
        // 좌표는 지도 절대 좌표다. 위험 구역과 같은 이유로 항로 비율을 쓰지 않는다 —
        // 기준 계약을 바꿔 씬을 다시 만들면 날씨가 항로를 따라 옮겨 다니게 된다.
        //
        // 첫 번째는 옛 항로 기준 값을 그대로 환산한 것이다. Singapore–Colombo 폭풍 통과 거리
        // 669.33 km가 한 자리도 움직이지 않아야 지금까지 잰 폭풍 균형이 그대로 선다.
        // 이름은 고쳤다 — 그 자리(1.71°N 95.06°E)는 벵골만이 아니라 수마트라 서쪽 인도양 외해다.
        //
        // 뒤의 둘은 5-3(b)에서 더했다. 폭풍이 15쌍 중 1쌍에만 걸려 뽑힌 계약의 7.3%만 날씨를
        // 만나고 있었다 — 위험 구역 미배치와 같은 문제다. 둘 다 Singapore–Colombo 직선에
        // 닿지 않게 놓아 그 축의 값을 건드리지 않는다.
        private static readonly (string Name, float X, float Z, float Radius)[] StormCircles =
        {
            ("수마트라 서쪽 외해", 358.3905f, -267.759247f, 380f),   //  1.71°N,  95.06°E
            ("벵골만 저기압", -100f, 1250f, 380f),                   // 15.46°N,  90.93°E
            ("안다만해 스콜", 700f, 700f, 380f),                     // 10.48°N,  98.14°E
        };

        private const string StormZoneHex = "#7A8FA6";
        private const float StormZoneAlpha = 0.25f;

        // ── 육지 ────────────────────────────────────────────────────────
        //
        // 볼록 폴리곤 넷, 꼭짓점 열아홉. 좌표는 항구와 <b>같은 규칙</b>으로 실제 위경도에서 낸다 —
        // 눈대중으로 찍으면 해협 폭도 목의 자리도 임의값이 되고, 그 위에서 잰 균형은 근거가 없다.
        //
        // 왜 넷인가. 볼록 하나로는 오목한 해안을 못 만들고, 억지로 하나로 묶으면 볼록 껍질이
        // 바다를 메운다. 쪼개는 자리는 전부 값이 정했다.
        //   말레이 반도 / 인도차이나 남부 — 하나로 묶으면 안다만해 해안이 오목해서 볼록이 깨진다.
        //                                  껍질로 메우면 안다만해가 육지가 되고 그 앞 원들이 먹힌다.
        //   아시아 본토 — 이건 해안선이 아니라 <b>막이</b>다. 꼭짓점에 지형이 없다.
        //                 없이 재 봤더니 Singapore–Yangon의 "목을 피하는 길"이 태국만을 거슬러
        //                 인도차이나 북쪽을 돌아 내려왔다(+222 km). 실제로는 육지라 못 가는 길이고,
        //                 그 값은 배치가 아니라 지도에 뚫린 구멍이 낸 것이었다. 막고 다시 재니
        //                 +1,897 km다. 지도를 다 그리기 전까지 이 폴리곤이 그 자리를 대신한다.
        //
        // 볼록의 대가는 값으로 나와 있다. 태국만이 육지가 되고, 수마트라 서해안의 오목이
        // 바다 쪽으로 메워진다. 그래서 원 넷이 육지에 먹힌다 — 말라카 해협 46% / 수마트라 앞바다 33% /
        // 태국만 20%, 폭풍은 수마트라 서쪽 외해 8% / 안다만해 스콜 19%. <b>원 재배치는 아직 안 했다.</b>
        //
        // 꼭짓점 순서는 반시계다. 시계로 감기면 안팎이 뒤집혀 바다가 전부 육지가 된다 —
        // LandCheck가 볼록과 감김을 판정으로 확인한다.
        private static readonly (string Name, (float X, float Z)[] Vertices)[] LandPolygons =
        {
            ("수마트라", new[]
            {
                (386.7376f, 155.65594f),        // 반다아체        5.55°N  95.32°E
                (1156.8839f, -876.53046f),      // 벵쿨루         -3.80°N 102.26°E
                (1560.822f, -1108.3584f),       // 람풍 (순다 해협) -5.90°N 105.90°E
                (1066.996f, -271.5699f),        // 두마이          1.68°N 101.45°E
                (759.60376f, -39.741943f),      // 메단 (벨라완)    3.78°N  98.68°E
            }),
            ("말레이 반도", new[]
            {
                (1316.6831f, -241.76343f),      // 조호르 (남단)    1.95°N 103.70°E
                (1161.3229f, 227.41217f),       // 클란탄 (동해안)   6.20°N 102.30°E
                (828.40674f, 646.91034f),       // 춘폰 (태국만 서안) 10.00°N 99.30°E
                (767.37177f, 691.068f),         // 크라 지협 서안   10.40°N  98.75°E
                (1094.739f, -120.32976f),       // 셀랑고르 (클랑)   3.05°N 101.70°E
            }),
            ("인도차이나 남부", new[]
            {
                (784.01776f, 668.9892f),        // 크라 북서       10.20°N  98.90°E
                (1039.2529f, 1000.172f),        // 방콕 동         13.20°N 101.20°E
                (739.6287f, 1474.8673f),        // 몬주 내륙       17.50°N  98.50°E
                (628.6567f, 1331.3549f),        // 모울메인        16.20°N  97.50°E
            }),
            ("아시아 본토", new[]
            {
                (1039.2529f, 1000.172f),        // 방콕 동         13.20°N 101.20°E
                (1793.8632f, 1000.172f),        // 베트남 남부      13.20°N 108.00°E
                (1793.8632f, 2413.2185f),       // 중국 남부        26.00°N 108.00°E
                (351.22656f, 2413.2185f),       // 미얀마 북부      26.00°N  95.00°E
                (739.6287f, 1474.8673f),        // 몬주 내륙       17.50°N  98.50°E
            }),

            // ── 서쪽 육지 (6-4에서 더함) ─────────────────────────────────
            //
            // <b>지도 서쪽에 육지가 하나도 없었다.</b> 육지 x 범위가 351~1,794인데
            // Chennai(-1,283)·Colombo(-1,330)·Kolkata(-386)는 전부 그 서쪽이다.
            // 인도도 스리랑카도 안다만·니코바르도 없었고, 벵골만은 완전히 열린 물이었다.
            // 그래서 위험 원 사이를 그냥 빠져나갔고 <b>회피가 늘 쌌다</b> —
            // 5-4부터 단가에서 찾고 원 배치에서 찾고 탐색 품질에서 찾던 그 문제의 뿌리다.
            // 값과 후보 비교는 <see cref="BalanceLeverSweep"/> 주석에 있다.
            //
            // 좌표는 항구와 <b>같은 규칙</b>으로 실제 위경도에서 냈다.
            // 볼록·반시계이고 여섯 항구가 전부 물에 있다 — LandCheck가 확인한다.
            ("스리랑카", new[]
            {
                (-1307.7569f, 238.4305f),       // 골 서       6.30°N  80.05°E
                (-1252.2719f, 199.794f),        // 돈드라 곶    5.95°N  80.55°E
                (-1102.4624f, 304.6645f),       // 아루감 만    6.90°N  81.90°E
                (-1174.5929f, 597.198f),        // 트린코말리    9.55°N  81.25°E
                (-1291.1114f, 619.276f),        // 자프나       9.75°N  80.20°E
            }),
            ("인도 남부", new[]
            {
                (-1701.7004f, 933.8875f),       // 서고츠 남    12.60°N  76.50°E
                (-1657.3124f, 459.2105f),       // 트리반드룸    8.30°N  76.90°E
                (-1585.1819f, 434.9247f),       // 카냐쿠마리    8.08°N  77.55°E
                (-1385.4359f, 580.6395f),       // 라메스와람    9.40°N  79.35°E
                (-1335.4994f, 933.8875f),       // 첸나이 남    12.60°N  79.80°E
            }),
            ("인도 동해안", new[]
            {
                (-1757.1854f, 933.8875f),       // 데칸 서      12.60°N  76.00°E
                (-1390.9844f, 933.8875f),       // 첸나이 서    12.60°N  79.30°E
                (-469.9334f, 1927.3975f),       // 순다르반스   21.60°N  87.60°E
                (-1757.1854f, 1927.3975f),      // 인도 내륙    21.60°N  76.00°E
            }),
            ("안다만 제도", new[]
            {
                (57.1741f, 707.588f),           // 리틀안다만 남 10.55°N  92.35°E
                (134.8531f, 724.1465f),         // 리틀안다만 동 10.70°N  93.05°E
                (145.9501f, 1049.797f),         // 북안다만 동   13.65°N  93.15°E
                (90.4651f, 1049.797f),          // 북안다만 서   13.65°N  92.65°E
            }),
            ("니코바르 제도", new[]
            {
                (101.5621f, 564.081f),          // 카 니코바르   9.25°N  92.75°E
                (195.8866f, 288.106f),          // 그레이트니코바르 남 6.75°N 93.60°E
                (234.7261f, 321.223f),          // 그레이트니코바르 동 7.05°N 93.95°E
                (151.4986f, 564.081f),          // 카 니코바르 동 9.25°N  93.20°E
            }),
        };

        // 바다(#0E2A47)보다 밝고 따뜻한 쪽으로 잡되, 위에 얹히는 것들이 다 읽혀야 한다 —
        // 붉은 구역·회청 폭풍·흰 항로·흰 항구가 전부 이 위에 온다. 불투명이라 바다를 가린다.
        private const string LandHex = VoyagePalette.LandHex;
        private const string LandEdgeHex = VoyagePalette.LandEdgeHex;

        // 폭풍의 길이는 항로가 구역 안을 얼마나 지나느냐로 정해진다.
        // 직진으로 지날 때(669 km)가 바다 무대 382 m에 해당한다 — 최선 조작으로 90초쯤이다.
        // 얕게 스치면 짧아지지만, 들어선 이상 최소한은 겪는다.
        private const float StormReferenceInsideKm = 669f;
        private const float StormReferenceCrossing = 382f;
        private const float StormMinimumCrossing = 60f;

        // 손상은 통과 거리에만 비례한다. 직진(669 km)에서 10.0 = 수리비 $6,024다.
        private const float StormDamagePerInsideKm = 0.015f;

        private const float BaseSpeed = 1f;
        private static readonly float[] SpeedSteps = { 1f, 2f, 4f, 8f };

        // 3단계부터 배속이 곧 시점이다. 출항은 3인칭으로 바다를 보면서 시작하고,
        // 지루해지면 올려서 넘긴다. 넘기는 것이 기본이라는 전제는 그대로다.
        private const int StartSpeedIndex = 0;

        // 이 배속을 넘으면 지도로 넘어간다.
        private const float MapViewThreshold = 2f;

        // ── 미니맵 ──────────────────────────────────────────────────────
        // 정사각형이라 카메라 aspect가 1이 된다. 항로 가로 반경 1330이 들어가야 하므로
        // orthographic size도 그만큼 필요하다(세로 ±308은 여유롭게 들어간다).
        private const float MinimapSize = 260f;
        private const float MinimapMargin = 16f;
        private const float MinimapCameraDepth = 10f;

        private const float CameraMinSize = 20f * VisualScale;                    // 419.17
        private const float CameraMaxSize = 100f * VisualScale;                   // 2095.83
        private const float CameraHeight = 100f * VisualScale;                    // 2095.83
        private const float CameraFarClip = 3000f;
        private const float CameraZoomStep = 5f * VisualScale;                    // 104.79

        // 다른 값과 달리 배율이 아니라 고정값이다. 16:9에서 F 리셋이 승인된 943.125가 되도록 잡았다.
        private const float CameraFocusMargin = 195f;

        private const float LabelCapHeight = 3f * VisualScale;                    // 62.87

        // 이름표가 담기는 상자. 글자보다 좁으면 조용히 줄바꿈되므로 같이 커져야 한다.
        private const float LabelBoxWidth = 80f * VisualScale;                    // 1676.67
        private const float LabelBoxHeight = 12f * VisualScale;                   // 251.5

        // HUD는 화면 픽셀 기준이라 축척과 무관하다.
        private const float HudBodyFontSize = 16f;
        private const float HudMultiplierFontSize = 32f;
        private const float HudStateFontSize = 18f;
        private const float HudMargin = 16f;

        // ── 높이 레이어 (겹침 순서) ─────────────────────────────────────
        // 육지는 바다(0) 바로 위, 구역들 아래다. 구역이 육지 위로 올라와야
        // "이 원의 이만큼이 육지에 먹혔다"가 화면에서 보인다 — 값으로만 알면 안 된다.
        private const float LandHeight = 0.005f * VisualScale;                    // 0.105
        private const float LandEdgeHeight = 0.008f * VisualScale;                // 0.168
        private const float LandEdgeWidth = VoyagePalette.LandEdgeWidth;          // 3.14 (= 0.15 x VisualScale)
        private const float DangerZoneHeight = 0.02f * VisualScale;               // 0.42
        private const float StormZoneHeight = 0.03f * VisualScale;                // 0.63
        private const float RouteHeight = 0.05f * VisualScale;                    // 1.05
        private const float PortHeight = 0.10f * VisualScale;                     // 2.10
        private const float ShipHeight = 0.20f * VisualScale;                     // 4.19
        private const float LabelHeight = 0.30f * VisualScale;                    // 6.29

        [MenuItem("Tools/Voyage/Rebuild Voyage Scene")]
        public static void BuildVoyageScene()
        {
            if (CompileGuard.Busy("Rebuild Voyage Scene"))
            {
                return;
            }

            if (FindDefaultFont() == null)
            {
                Debug.LogError("TMP 기본 리소스가 없다. ImportTextMeshProResources를 먼저 실행할 것.");
                return;
            }

            EnsureFolder(MaterialFolder);
            EnsureFolder(MeshFolder);
            EnsureFolder("Assets/Scenes");

            TMP_FontAsset font = EnsureKoreanFontAsset();
            if (font == null)
            {
                return;
            }

            Materials materials = CreateMaterials();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            Camera camera = CreateCamera();
            CreateMap(materials);

            // 두 항구가 같은 메시 에셋을 공유한다. 항구마다 따로 저장하면 뒤에 만든 쪽이
            // 같은 경로의 에셋을 지우고 다시 만들어 앞선 항구의 참조가 끊긴다.
            Mesh ringMesh = SaveMesh(
                VoyageMeshFactory.CreateRing(PortOuterDiameter, PortRingThickness), "PortRing");
            Mesh dotMesh = SaveMesh(
                VoyageMeshFactory.CreateDisc(PortDotDiameter), "PortDot");

            var registryObject = new GameObject("Ports");
            PortRegistry registry = registryObject.AddComponent<PortRegistry>();

            foreach (PortSpec spec in Ports)
            {
                PortMarker marker = CreatePort(
                    spec.Name, spec.Position, materials, font, ringMesh, dotMesh);
                marker.transform.SetParent(registryObject.transform, worldPositionStays: true);
                registry.ports.Add(marker);
            }

            PortMarker portA = registry.Find(PortAName);
            PortMarker portB = registry.Find(PortBName);

            VerifyPorts(registry);

            var routeObject = new GameObject("Route");
            VoyageRoute route = routeObject.AddComponent<VoyageRoute>();
            route.lineHeight = RouteHeight;

            var systemsObject = new GameObject("Systems");

            CargoCatalog cargo = systemsObject.AddComponent<CargoCatalog>();
            foreach ((string name, float loss, float multiplier) in Cargoes)
            {
                cargo.cargoes.Add(new CargoType
                {
                    name = name,
                    raidLossPerEvent = loss,
                    shippingMultiplier = multiplier,
                });
            }

            // 지금 계약. 두 항구는 계약이 정하고 항로가 그걸 받는다 — 계약이 주인이다.
            // 항로에도 따로 적어 두면 둘이 어긋난 상태를 만들 수 있고, 그때 화면은
            // "Colombo행 계약인데 배는 Singapore로 간다"가 된다.
            //
            // 이송비 배수와 약탈 손실은 화물표에서 베껴 온다. 계약은 맺는 순간 조건이 확정되는
            // 것이라 값을 그때 들고, 이후 화물표를 손봐도 이미 맺은 계약이 뒤에서 바뀌지 않는다.
            CargoType initialCargo = cargo.Find(InitialCargoName);
            if (initialCargo == null)
            {
                throw new InvalidOperationException(
                    $"화물표에 \"{InitialCargoName}\"이 없다 — 기준 계약을 만들 수 없다");
            }

            ActiveContract activeContract = systemsObject.AddComponent<ActiveContract>();
            activeContract.Set(portA, portB, initialCargo.name,
                               initialCargo.shippingMultiplier, initialCargo.raidLossPerEvent);
            activeContract.ApplyToRoute(route);

            TimeAccelerator accelerator = systemsObject.AddComponent<TimeAccelerator>();
            accelerator.steps = SpeedSteps;
            accelerator.startIndex = StartSpeedIndex;

            VoyageEventHub eventHub = systemsObject.AddComponent<VoyageEventHub>();
            eventHub.timeAccelerator = accelerator;

            ShipController ship = CreateShip(route, accelerator, eventHub, materials);

            CombatSession combatSession = systemsObject.AddComponent<CombatSession>();
            combatSession.ship = ship;
            combatSession.timeAccelerator = accelerator;

            // 페이드는 전투 진입과 시점 전환이 함께 쓴다. 각자 들고 있으면 겹칠 때 깜빡인다.
            ScreenFader fader = CreateFader(systemsObject);
            combatSession.fader = fader;

            // 배속이 곧 시점이다. 1x·2x는 3인칭, 4x·8x는 지도.
            ViewDirector viewDirector = systemsObject.AddComponent<ViewDirector>();
            viewDirector.timeAccelerator = accelerator;
            viewDirector.mapThreshold = MapViewThreshold;
            viewDirector.fader = fader;
            combatSession.viewDirector = viewDirector;

            // 바다 무대는 출항과 함께 올라와 계약이 끝날 때까지 남는다.
            SeaStageLoader loader = systemsObject.AddComponent<SeaStageLoader>();
            loader.voyageShip = ship;
            loader.seaSceneName = SeaSceneName;
            loader.session = combatSession;
            loader.viewDirector = viewDirector;

            // 계약 목록. 만들기만 하고 아무것도 그리지 않는다 — 화면은 5-2d다.
            // 위험 구역과 소지금은 아래에서 만들어지므로 그때 이어 붙인다.
            ContractBoard board = systemsObject.AddComponent<ContractBoard>();
            board.ports = registry;
            board.catalog = cargo;

            ContractSummary summary = systemsObject.AddComponent<ContractSummary>();
            summary.ship = ship;
            summary.timeAccelerator = accelerator;
            summary.combatSession = combatSession;
            combatSession.summary = summary;

            PlayerFunds funds = systemsObject.AddComponent<PlayerFunds>();
            funds.startingFunds = StartingFunds;

            ContractLedger ledger = CreateContractResultPanel(
                systemsObject, summary, route, funds, font, out ContractResultPanel resultPanel);
            ledger.contract = activeContract;

            board.funds = funds;
            board.ledger = ledger;

            // 육지가 먼저다. 지날 수 없는 곳이 정해져야 그 위에 놓인 구역의 값이 뜻을 갖는다.
            LandMass land = CreateLand(systemsObject, route);

            // 위험 구역이 조우 횟수를 정한다. 직진은 지름을 통째로 지나 3회, 완전 우회는 1회다.
            DangerZone dangerZone = CreateDangerZone(systemsObject, route);
            board.dangerZone = dangerZone;

            // 폭풍 구역은 횟수가 아니라 성격을 바꾼다. 안에서 터지는 조우가 해적 대신 폭풍이 된다.
            StormZone stormZone = CreateStormZone(systemsObject, route);
            board.stormZone = stormZone;

            // 계약마다 갈 수 있는 가장 짧은 항로를 구해 담는다. 육지·구역·폭풍이 다 선 뒤여야 한다.
            board.baseline = BakeContractBaseline(
                systemsObject, route, registry, dangerZone, stormZone);

            PirateEventScheduler scheduler = systemsObject.AddComponent<PirateEventScheduler>();
            scheduler.ship = ship;
            scheduler.route = route;
            scheduler.eventHub = eventHub;
            scheduler.combatSession = combatSession;
            scheduler.dangerZone = dangerZone;
            scheduler.stormZone = stormZone;
            scheduler.triggerProgress = PirateTriggerProgress;

            // 폭풍은 지점이 아니라 지역이다. 구역에 들어서는 순간 시작된다.
            StormTrigger stormTrigger = systemsObject.AddComponent<StormTrigger>();
            stormTrigger.scheduler = scheduler;
            stormTrigger.ship = ship;
            stormTrigger.route = route;
            stormTrigger.stormZone = stormZone;
            stormTrigger.eventHub = eventHub;
            stormTrigger.combatSession = combatSession;
            stormTrigger.referenceInsideKm = StormReferenceInsideKm;
            stormTrigger.referenceCrossing = StormReferenceCrossing;
            stormTrigger.minimumCrossing = StormMinimumCrossing;
            stormTrigger.damagePerInsideKm = StormDamagePerInsideKm;
            combatSession.stormTrigger = stormTrigger;

            // 계약과 계약 사이를 잇는다. 소지금은 판을 이어야 뜻이 생긴다.
            ContractFlow flow = systemsObject.AddComponent<ContractFlow>();
            flow.summary = summary;
            flow.ledger = ledger;
            flow.panel = resultPanel;
            flow.funds = funds;
            flow.ship = ship;
            flow.route = route;
            flow.scheduler = scheduler;

            // 계약이 시작될 때 항로가 바닥 항로에서 서게 한다. 이 참조가 없으면
            // 직선으로 되돌아가고, 그 직선은 네 쌍에서 육지를 가로지른다.
            flow.baseline = board.baseline;
            flow.stormTrigger = stormTrigger;
            flow.timeAccelerator = accelerator;
            flow.session = combatSession;
            flow.contract = activeContract;
            flow.selectPanel = CreateContractSelectPanel(systemsObject, board, funds, font);
            resultPanel.flow = flow;

            // 테스트 전용. 정식 빌드에서는 이 한 줄과 Assets/Scripts/TestOnly 폴더를 지우면 된다.
            VoyageTestShortcuts shortcuts = systemsObject.AddComponent<VoyageTestShortcuts>();
            shortcuts.ship = ship;
            shortcuts.route = route;
            shortcuts.scheduler = scheduler;
            shortcuts.combatSession = combatSession;
            shortcuts.enableShortcuts = true;
            RouteRenderer routeRenderer = CreateRouteRenderer(routeObject, route, ship, materials);

            combatSession.sailingHudObject =
                CreateHud(ship, accelerator, funds, font, out TextMeshProUGUI sailingStateText);

            TopDownCameraController cameraController = camera.gameObject.AddComponent<TopDownCameraController>();
            cameraController.targetCamera = camera;
            cameraController.route = route;
            cameraController.minSize = CameraMinSize;
            cameraController.maxSize = CameraMaxSize;
            cameraController.stepPerNotch = CameraZoomStep;
            cameraController.mapCenter = Vector2.zero;
            cameraController.mapHalfSize = MapSize / 2f;
            cameraController.focusMargin = CameraFocusMargin;

            // 미니맵은 지도 카메라를 우측 상단으로 줄여 그린 것이다. 카메라를 하나 더 두면
            // 항로·항구·배가 두 번 그려지고 둘의 상태를 계속 맞춰 줘야 한다.
            // 3인칭 위에 겹쳐 그려야 하므로 바다 카메라(depth 0)보다 위로 올린다.
            camera.depth = MinimapCameraDepth;
            camera.clearFlags = CameraClearFlags.SolidColor;

            // 지도는 날씨 밖이다. 폭풍 안개는 전역 설정이라 카메라를 가리지 않아,
            // 2,096 unit 높이에서 내려다보는 지도 카메라가 통째로 안개색에 잠겼다.
            // 미니맵을 켜 두고도 안이 빈 네모였던 원인이다.
            MapFogGuard fogGuard = camera.gameObject.AddComponent<MapFogGuard>();
            fogGuard.mapCamera = camera;

            MinimapView minimap = systemsObject.AddComponent<MinimapView>();
            minimap.mapController = cameraController;
            minimap.viewDirector = viewDirector;
            minimap.route = route;
            minimap.session = combatSession;
            minimap.size = MinimapSize;
            minimap.margin = MinimapMargin;

            // A/D를 잡아 자동 항행과 수동 조종을 가른다. 방향 자체는 바다 무대의 조타가 들고 있다.
            SailingControl sailing = systemsObject.AddComponent<SailingControl>();
            // 배가 육지·지도 밖으로 못 나가게 한다. 없으면 관통한다.
            // 지도 경계는 경유점 편집과 <b>같은 곳</b>에서 읽는다 — 사본을 만들면 어긋난다.
            ship.land = land;
            ship.mapController = cameraController;

            sailing.ship = ship;
            sailing.route = route;
            sailing.timeAccelerator = accelerator;

            // 자동으로 돌아올 때 이월을 시켜야 한다. 없으면 수동을 껐다 켜는 것만으로
            // 조우 눈금이 0으로 떨어져 정원이 새어 나간다.
            sailing.scheduler = scheduler;
            sailing.session = combatSession;
            sailing.stateText = sailingStateText;
            sailing.noticeText = CreateCenterText(font, "Route Notice Canvas", "Notice",
                ManualNoticeFontSize, ManualNoticeOffset, 85);
            sailing.driftText = CreateCenterText(font, "Drift Warning Canvas", "Drift",
                DriftWarningFontSize, DriftWarningOffset, 84);
            sailing.driftSecondsToWarn = DriftSecondsToWarn;
            sailing.driftDistanceToWarn = DriftDistanceToWarn;
            sailing.driftColor = ParseColor(ManualNoticeHex);

            CreateMinimapShipMarker(systemsObject, minimap, cameraController, ship.transform);
            sailing.autoColor = ParseColor(AutoSailingHex);
            sailing.manualColor = ParseColor(PortHex);
            sailing.noticeColor = ParseColor(ManualNoticeHex);

            // 경유점 정리는 손해가 아니라 정리다. 자동 항행 표시와 같은 정보 계열 색을 쓴다.
            sailing.infoColor = ParseColor(AutoSailingHex);
            sailing.noticeSeconds = ManualNoticeSeconds;

            ledger.ship = ship;

            RouteEditor editor = CreateRouteEditor(systemsObject, route, cameraController, minimap,
                ledger, combatSession, materials, font);
            editor.sailing = sailing;
            editor.dangerZone = dangerZone;
            editor.scheduler = scheduler;
            editor.stormTrigger = stormTrigger;

            // 지도를 펴면 조타 막대를 숨긴다. 하단 항로 문구와 겹치는 자리다.
            ShipHudGate hudGate = systemsObject.AddComponent<ShipHudGate>();
            hudGate.minimap = minimap;
            hudGate.loader = loader;

            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterInBuildSettings();
            AssetDatabase.SaveAssets();

            // 씬을 저장한 다음에 내보낸다 — 스냅숏이 적는 해시가 방금 저장한 파일의 것이어야 한다.
            // 사람이 눌러야 하는 것으로 두면 언젠가 안 누르고, 그날부터 회귀 검사가 거짓말을 한다.
            WorldExport.ExportOpenScene();

            Verify(camera, route, ship, routeRenderer, font);
        }

        /// <summary>
        /// 배치모드 진입점. TMP 기본 리소스를 프로젝트에 임포트한다.
        ///
        /// ImportPackage는 비동기라 호출 직후 리턴한다. -quit과 같이 쓰면 임포트가 끝나기 전에
        /// 에디터가 종료돼 아무것도 남지 않는다. 그래서 -quit 없이 실행하고 완료 콜백에서 종료한다.
        /// </summary>
        public static void ImportTextMeshProResources()
        {
            if (FindDefaultFont() != null)
            {
                Debug.Log("TMP 리소스가 이미 있다. 건너뛴다.");
                EditorApplication.Exit(0);
                return;
            }

            AssetDatabase.importPackageCompleted += packageName =>
            {
                Debug.Log($"TMP Essential Resources 임포트 완료: {packageName}");
                AssetDatabase.Refresh();
                EditorApplication.Exit(0);
            };

            AssetDatabase.importPackageFailed += (packageName, message) =>
            {
                Debug.LogError($"TMP 임포트 실패: {packageName} / {message}");
                EditorApplication.Exit(1);
            };

            TMP_PackageResourceImporter.ImportResources(true, false, false);
        }

        /// <summary>
        /// TMP 기본 폰트를 안전하게 가져온다.
        /// TMP_Settings.defaultFontAsset은 설정 에셋이 아직 임포트되지 않았을 때
        /// null을 돌려주는 대신 내부 instance를 그대로 역참조해 NullReferenceException을 낸다.
        /// LoadDefaultSettings()는 없으면 null만 돌려주므로 이쪽을 먼저 통과시킨다.
        /// </summary>
        private static TMP_FontAsset FindDefaultFont()
        {
            return TMP_Settings.LoadDefaultSettings() == null ? null : TMP_Settings.defaultFontAsset;
        }

        /// <summary>
        /// 한글이 들어간 HUD 라벨을 그릴 수 있는 TMP 폰트 에셋을 준비한다.
        /// 이미 만들어 뒀으면 그대로 재사용해서 씬을 다시 지어도 아틀라스가 새로 생성되지 않게 한다.
        /// </summary>
        private static TMP_FontAsset EnsureKoreanFontAsset()
        {
            var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
            if (existing != null)
            {
                return existing;
            }

            EnsureFolder(FontFolder);

            if (!File.Exists(ProjectFontPath))
            {
                if (!File.Exists(SystemFontPath))
                {
                    Debug.LogError($"한글 폰트를 찾을 수 없다: {SystemFontPath}");
                    return null;
                }

                File.Copy(SystemFontPath, ProjectFontPath);
                AssetDatabase.ImportAsset(ProjectFontPath, ImportAssetOptions.ForceSynchronousImport);
            }

            var sourceFont = AssetDatabase.LoadAssetAtPath<Font>(ProjectFontPath);
            if (sourceFont == null)
            {
                Debug.LogError($"폰트 임포트 실패: {ProjectFontPath}");
                return null;
            }

            // Dynamic 모드라야 아틀라스에 없는 글자가 나와도 런타임에 채워 넣는다.
            TMP_FontAsset fontAsset = TMP_FontAsset.CreateFontAsset(
                sourceFont, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            fontAsset.name = "NanumGothic SDF";

            AssetDatabase.CreateAsset(fontAsset, FontAssetPath);

            // 아틀라스 텍스처와 머티리얼을 하위 에셋으로 붙이지 않으면 저장 후 참조가 끊긴다.
            foreach (Texture2D atlas in fontAsset.atlasTextures)
            {
                atlas.name = "Atlas";
                AssetDatabase.AddObjectToAsset(atlas, fontAsset);
            }
            fontAsset.material.name = "NanumGothic SDF Material";
            AssetDatabase.AddObjectToAsset(fontAsset.material, fontAsset);
            AssetDatabase.SaveAssets();

            return fontAsset;
        }

        // ────────────────────────────────────────────────────────────────

        private sealed class Materials
        {
            public Material Sea;
            public Material Port;
            public Material Ship;
            public Material RouteRemaining;
            public Material RouteBlocked;
            public Material RouteTraveled;
        }

        private static Materials CreateMaterials()
        {
            return new Materials
            {
                Sea = CreateUnlit("Sea", SeaHex, 1f),
                Port = CreateUnlit("Port", PortHex, 1f),
                Ship = CreateUnlit("Ship", ShipHex, 1f),
                RouteRemaining = CreateUnlit("RouteRemaining", RemainingHex, 1f),

                // 육지를 지나는 구간. 거부 알림과 같은 붉은색이라 "이래서 안 된다"가 이어진다.
                RouteBlocked = CreateUnlit("RouteBlocked", ManualNoticeHex, 1f),
                RouteTraveled = CreateUnlit("RouteTraveled", TraveledHex, TraveledAlpha),
            };
        }

        /// <summary>
        /// URP Unlit 머티리얼을 만든다. 조명 계산이 없어야 지정한 hex가 화면에 그대로 나온다.
        /// 절차적으로 만든 평면 메시는 감는 방향이 헷갈리기 쉬워 양면 렌더링(_Cull=0)으로 둔다.
        /// </summary>
        private static Material CreateUnlit(string assetName, string hex, float alpha)
        {
            if (!ColorUtility.TryParseHtmlString(hex, out Color color))
            {
                Debug.LogError($"색 파싱 실패: {hex}");
                color = Color.magenta;
            }
            color.a = alpha;

            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Cull", (float)CullMode.Off);

            if (alpha < 1f)
            {
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)RenderQueue.Transparent;
            }

            string path = $"{MaterialFolder}/{assetName}.mat";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static Camera CreateCamera()
        {
            // 항로 중점에 맞춰 두 항구가 화면 중앙에 오게 한다.
            Vector3 routeCenter = (PortAPosition + PortBPosition) * 0.5f;

            var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.transform.SetPositionAndRotation(
                new Vector3(routeCenter.x, CameraHeight, routeCenter.z), Quaternion.Euler(90f, 0f, 0f));

            Camera camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = CameraSize;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = ParseColor(BackgroundHex);
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = CameraFarClip;

            // 전투 무대는 Additive로 같은 월드 좌표에 올라온다. 지도 카메라가 그걸 찍지 않도록 뺀다.
            int combatLayer = VoyageAssetFactory.EnsureLayer(SeaSceneBuilder.SeaLayerName);
            if (combatLayer >= 0)
            {
                camera.cullingMask &= ~(1 << combatLayer);
            }

            return camera;
        }

        private static void CreateMap(Materials materials)
        {
            // Unity 기본 Plane은 한 변이 10 unit이라 200 unit에 맞추려면 스케일 20이 된다.
            var map = GameObject.CreatePrimitive(PrimitiveType.Plane);
            map.name = "Map";
            map.transform.localScale = new Vector3(MapSize / 10f, 1f, MapSize / 10f);
            map.GetComponent<MeshRenderer>().sharedMaterial = materials.Sea;

            // 물리를 쓰지 않으므로 콜라이더는 남기지 않는다.
            UnityEngine.Object.DestroyImmediate(map.GetComponent<MeshCollider>());
        }

        /// <summary>
        /// 항구 배치가 실제 지리와 맞는지, 지도 안에 들어오는지.
        /// 기준 항구 둘이 움직이면 지금까지 잰 균형이 전부 어긋나므로 그것부터 본다.
        /// </summary>
        private static void VerifyPorts(PortRegistry registry)
        {
            float half = MapSize / 2f;
            float margin = PortOuterDiameter * 0.5f;
            int outside = 0;

            foreach (PortMarker port in registry.ports)
            {
                Vector3 at = port.Position;
                bool inside = Mathf.Abs(at.x) + margin <= half && Mathf.Abs(at.z) + margin <= half;
                if (!inside)
                {
                    outside++;
                }

                Debug.Log($"[항구] {port.portName} — ({at.x:F0}, {at.z:F0}) / " +
                          $"지도 경계까지 x {half - Mathf.Abs(at.x):F0} · z {half - Mathf.Abs(at.z):F0} unit / " +
                          $"{(inside ? "안" : "밖")}");
            }

            Debug.Log($"[항구] 개수 {registry.Count}개 / 지도 밖 {outside}개 / " +
                      $"{(registry.Count == Ports.Length && outside == 0 ? "통과" : "실패")}");

            PortMarker anchorA = registry.Find(PortAName);
            PortMarker anchorB = registry.Find(PortBName);
            bool anchored = anchorA != null && anchorB != null
                            && Vector3.Distance(anchorA.Position, PortAPosition) < 0.01f
                            && Vector3.Distance(anchorB.Position, PortBPosition) < 0.01f;

            Debug.Log($"[항구] 기준 두 항구가 그대로 — " +
                      $"{PortAName} ({anchorA?.Position.x:F0}, {anchorA?.Position.z:F0}) / " +
                      $"{PortBName} ({anchorB?.Position.x:F0}, {anchorB?.Position.z:F0}) / " +
                      $"{(anchored ? "통과" : "실패")}");

            // 계약 거리 폭. 5-2d에서 "가까운 것 / 중간 / 먼 것"을 뽑을 근거가 된다.
            float shortest = float.PositiveInfinity;
            float longest = 0f;
            string shortestPair = string.Empty;
            string longestPair = string.Empty;

            for (int i = 0; i < registry.Count; i++)
            {
                for (int j = i + 1; j < registry.Count; j++)
                {
                    float km = registry.DistanceBetween(registry.ports[i], registry.ports[j]);
                    if (km < shortest)
                    {
                        shortest = km;
                        shortestPair = $"{registry.ports[i].portName}-{registry.ports[j].portName}";
                    }

                    if (km > longest)
                    {
                        longest = km;
                        longestPair = $"{registry.ports[i].portName}-{registry.ports[j].portName}";
                    }
                }
            }

            Debug.Log($"[항구] 계약 거리 폭 — 최단 {shortest:F0} km ({shortestPair}) / " +
                      $"최장 {longest:F0} km ({longestPair}) / " +
                      $"비율 {longest / shortest:F1}배 / 쌍 {registry.Count * (registry.Count - 1) / 2}개");
        }

        private static PortMarker CreatePort(
            string portName, Vector3 position, Materials materials, TMP_FontAsset font, Mesh ringMesh, Mesh dotMesh)
        {
            var portObject = new GameObject($"Port_{portName}");
            portObject.transform.position = position;

            PortMarker marker = portObject.AddComponent<PortMarker>();
            marker.portName = portName;
            marker.outerDiameter = PortOuterDiameter;
            marker.ringThickness = PortRingThickness;
            marker.centerDotDiameter = PortDotDiameter;
            marker.labelOffset = PortLabelOffset;

            CreateMeshChild(portObject.transform, "Ring", ringMesh, materials.Port, PortHeight);
            CreateMeshChild(portObject.transform, "Dot", dotMesh, materials.Port, PortHeight);

            CreateLabel(portObject.transform, portName, marker.LabelDistanceFromCenter, font);
            return marker;
        }

        /// <summary>
        /// 월드 스페이스 항구 이름표. 카메라와 같은 회전(X 90도)을 주면 탑다운에서 똑바로 읽힌다.
        /// TMP는 자기 forward가 시선과 같은 방향일 때 정면으로 보이기 때문이다.
        /// </summary>
        private static void CreateLabel(Transform parent, string text, float offset, TMP_FontAsset font)
        {
            var labelObject = new GameObject("Label");
            labelObject.transform.SetParent(parent, false);
            labelObject.transform.localPosition = new Vector3(0f, LabelHeight, offset);
            labelObject.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

            var label = labelObject.AddComponent<TextMeshPro>();
            label.font = font;
            label.color = ParseColor(RemainingHex);
            label.alignment = TextAlignmentOptions.Bottom;

            // 피벗을 아래로 두면 글자 아랫변이 마커에서 offset만큼 떨어진 지점에 놓인다.
            label.rectTransform.pivot = new Vector2(0.5f, 0f);
            label.rectTransform.sizeDelta = new Vector2(LabelBoxWidth, LabelBoxHeight);

            label.text = text;
            FitCapHeight(label, LabelCapHeight);
        }

        /// <summary>대문자 높이가 목표치가 되도록 fontSize를 맞춘다. 폰트마다 비율이 달라 실측이 안전하다.</summary>
        private static void FitCapHeight(TMP_Text label, float targetCapHeight)
        {
            string original = label.text;

            label.text = "H";
            label.ForceMeshUpdate();
            float measured = label.textBounds.size.y;
            if (measured > 1e-4f)
            {
                label.fontSize *= targetCapHeight / measured;
            }

            label.text = original;
            label.ForceMeshUpdate();
        }

        private static float MeasureCapHeight(TMP_Text label)
        {
            string original = label.text;
            label.text = "H";
            label.ForceMeshUpdate();
            float measured = label.textBounds.size.y;
            label.text = original;
            label.ForceMeshUpdate();
            return measured;
        }

        private static ShipController CreateShip(
            VoyageRoute route, TimeAccelerator accelerator, VoyageEventHub eventHub, Materials materials)
        {
            Mesh mesh = SaveMesh(VoyageMeshFactory.CreateTriangle(ShipLength, ShipBaseWidth), "Ship");

            var shipObject = new GameObject("Ship");
            shipObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            shipObject.AddComponent<MeshRenderer>().sharedMaterial = materials.Ship;

            ShipController ship = shipObject.AddComponent<ShipController>();
            ship.route = route;
            ship.timeAccelerator = accelerator;
            ship.eventHub = eventHub;
            ship.baseSpeed = BaseSpeed;
            ship.shipHeight = ShipHeight;

            // 재생 전에도 배가 출발 항구에 놓여 보이도록 초기 배치를 맞춰 둔다.
            Vector3 start = route.StartPoint;
            shipObject.transform.SetPositionAndRotation(
                new Vector3(start.x, ShipHeight, start.z),
                Quaternion.LookRotation(route.Direction, Vector3.up));
            return ship;
        }

        private static RouteRenderer CreateRouteRenderer(
            GameObject routeObject, VoyageRoute route, ShipController ship, Materials materials)
        {
            RouteRenderer renderer = routeObject.AddComponent<RouteRenderer>();
            renderer.route = route;
            renderer.ship = ship;
            renderer.lineWidth = RouteLineWidth;
            renderer.dashLength = RouteDashLength;
            renderer.gapLength = RouteGapLength;

            renderer.traveledFilter = CreateMeshChild(
                routeObject.transform, "Traveled", BakePreviewMesh(route, renderer, true),
                materials.RouteTraveled, 0f).GetComponent<MeshFilter>();

            renderer.remainingFilter = CreateMeshChild(
                routeObject.transform, "Remaining", BakePreviewMesh(route, renderer, false),
                materials.RouteRemaining, 0f).GetComponent<MeshFilter>();

            // 육지를 지나는 구간만 붉게. 새 화면이 아니라 항로선에 구간 하나를 더 그리는 것이다.
            // 항로선보다 살짝 위에 둔다 — 같은 높이면 어느 쪽이 보일지 정해지지 않는다.
            renderer.blockedFilter = CreateMeshChild(
                routeObject.transform, "Blocked", null,
                materials.RouteBlocked, 0.02f).GetComponent<MeshFilter>();

            renderer.land = UnityEngine.Object.FindFirstObjectByType<LandMass>();

            return renderer;
        }

        /// <summary>
        /// 재생 전에도 씬 뷰에서 항로가 보이도록 진행도 0 상태의 메시를 구워 둔다.
        /// 재생 중에는 RouteRenderer가 자기 메시로 갈아끼우므로 이 에셋은 건드려지지 않는다.
        /// </summary>
        private static Mesh BakePreviewMesh(VoyageRoute route, RouteRenderer renderer, bool traveled)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();

            if (!traveled)
            {
                VoyageMeshFactory.AppendDashes(
                    vertices, triangles, route.StartPoint, route.Direction,
                    0f, route.Distance, renderer.dashLength, renderer.gapLength, renderer.lineWidth);
            }

            var mesh = new Mesh { name = traveled ? "Route_Traveled_Preview" : "Route_Remaining_Preview" };
            VoyageMeshFactory.Fill(mesh, vertices, triangles);
            return SaveMesh(mesh, mesh.name);
        }

        private static GameObject CreateHud(
            ShipController ship, TimeAccelerator accelerator, PlayerFunds funds, TMP_FontAsset font,
            out TextMeshProUGUI stateText)
        {
            var canvasObject = new GameObject("HUD Canvas");
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            // 상수 픽셀 모드라야 명세의 16px / 32px이 화면에서 그대로 나온다.
            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            var panelObject = new GameObject("InfoPanel", typeof(RectTransform));
            panelObject.transform.SetParent(canvasObject.transform, false);
            var panelRect = (RectTransform)panelObject.transform;
            panelRect.anchorMin = new Vector2(0f, 1f);
            panelRect.anchorMax = new Vector2(0f, 1f);
            panelRect.pivot = new Vector2(0f, 1f);
            panelRect.anchoredPosition = new Vector2(HudMargin, -HudMargin);

            Image background = panelObject.AddComponent<Image>();
            background.color = new Color(0f, 0f, 0f, HudPanelAlpha);

            // 글자 길이가 변해도 패널이 따라 늘어나게 해서 크기를 임의로 정하지 않는다.
            var layout = panelObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(12, 12, 10, 10);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;

            var fitter = panelObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // 배속을 패널 안 맨 위에 둔다. HUD가 한 덩어리라야 월드 이름표가 늘어나도 겹침이 재발하지 않는다.
            TextMeshProUGUI multiplier = CreateUguiText(panelObject.transform, "Multiplier", HudMultiplierFontSize, font);
            multiplier.alignment = TextAlignmentOptions.TopLeft;
            multiplier.text = $"{SpeedSteps[StartSpeedIndex]:0.#}x";

            // 자동/수동은 배속 바로 아래다. 항상 떠 있어야 지금 어느 쪽인지 알 수 있다.
            TextMeshProUGUI state = CreateUguiText(panelObject.transform, "SailingState", HudStateFontSize, font);
            state.alignment = TextAlignmentOptions.TopLeft;
            state.text = "자동 항행";

            // 소지금은 자동/수동 바로 아래다. 지도에서 우회 비용을 볼 때 같은 화면에 있어야 한다.
            TextMeshProUGUI fundsLine = CreateUguiText(panelObject.transform, "Funds", HudStateFontSize, font);
            fundsLine.alignment = TextAlignmentOptions.TopLeft;
            fundsLine.text = "소지금   $0";

            TextMeshProUGUI body = CreateUguiText(panelObject.transform, "Body", HudBodyFontSize, font);
            body.alignment = TextAlignmentOptions.TopLeft;
            body.text = "남은 거리   0.0 unit\n남은 시간   00:00\n현재 속도   0.0 unit/s";

            stateText = state;

            VoyageHud hud = canvasObject.AddComponent<VoyageHud>();
            hud.ship = ship;
            hud.timeAccelerator = accelerator;
            hud.bodyText = body;
            hud.speedMultiplierText = multiplier;
            hud.fundsText = fundsLine;
            hud.funds = funds;
            hud.fundsColor = ParseColor(LedgerBalanceHex);
            hud.debtColor = ParseColor(LedgerExpenseHex);
            return canvasObject;
        }

        /// <summary>
        /// 전환용 검정 오버레이. HUD 캔버스와 분리하고 sortingOrder를 높여
        /// 페이드가 항상 모든 UI 위를 덮게 한다.
        /// </summary>
        // 정박 결과 패널. 해도 톤(#0E2A47)에 주황 테두리로, 항구·배속 표시와 같은 계열을 쓴다.
        // 수지가 위, 시간·전투 요약이 아래다 — 계약의 결론이 먼저 읽혀야 한다.
        private const float ResultPanelWidth = 560f;
        // 잔액 줄(구분선 + 이전/새)이 붙으면서 수지가 세 줄 늘었고, 빚일 때는 본문도 두 줄 는다.
        private const float ResultPanelHeight = 660f;
        private const float ResultPanelPadding = 28f;
        private const float ResultTitleSize = 32f;
        private const float ResultLedgerSize = 20f;
        private const float ResultBodySize = 16f;
        private const float ResultHintSize = 14f;
        private const float ResultBorder = 2f;
        private const string ResultPanelHex = "#0E2A47";

        // 패널 배경의 불투명도. 두 패널이 같은 값을 쓴다는 것이 코드에서 보여야 한다 —
        // 0.92f가 두 군데 적혀 있으면 한쪽만 고쳐져도 아무도 모른다.
        private const float ResultPanelAlpha = 0.92f;
        private const string ResultAccentHex = "#FFA23A";

        // 수지 영역의 높이. 11줄에 순수익 한 줄이 1.7배라 넉넉히 잡는다.
        private const float ResultLedgerHeight = 340f;

        // ── 항구 화면 (계약 선택) ───────────────────────────────────────
        //
        // 결과 패널(560x660)보다 넓다. 열이 일곱이라 560에 밀어 넣으면 글자를 줄여야 하고,
        // 그러면 계약끼리 값을 견주는 이 화면의 일이 어려워진다.
        //
        // 색과 테두리는 결과 패널과 같다. 같은 흐름에서 이어 뜨는 화면이라 다르게 할 이유가 없다.
        private const float SelectPanelWidth = 900f;
        // 420이던 것을 404로 줄였다. 아래 절반이 비어 있었는데, 빈자리를 채울 것을 지어내는 대신
        // 실제로 쓰는 만큼만 남긴다. 확인 문구와 단추가 들어갈 자리는 늘 비워 둔다 —
        // 확인할 때만 커지면 화면이 튀고, 방금 보던 줄이 어디였는지 다시 찾아야 한다.
        private const float SelectPanelHeight = 404f;
        private const float SelectTitleSize = 28f;
        private const float SelectDebtSize = 16f;
        private const float SelectRowSize = 18f;
        private const float SelectRowHeight = 34f;

        // 목록 위쪽 여백. 제목과 빚 줄 아래에서 머리글이 시작한다.
        private const float SelectRowsTop = 102f;

        // 머리글과 첫 계약 사이의 구분선. 기존 테두리색을 밝혀 쓴다 — 새 색을 만들지 않는다.
        private const float SelectDividerTop = SelectRowsTop + SelectRowHeight + 16f;
        private const float SelectDividerHeight = 1f;
        private const float SelectDividerLighten = 0.35f;

        // 안내/확인 문구와 예·아니오 단추.
        private const float SelectHintTop = 318f;
        private const float SelectButtonsTop = 350f;
        private const float SelectButtonHeight = 28f;
        private const float SelectButtonWidth = 96f;
        private const float SelectButtonGap = 20f;
        private const float SelectButtonSize = 18f;

        /// <summary>
        /// 테두리 안쪽의 높이. 패널 속 물건들은 전부 이 안에 놓인다.
        ///
        /// 바깥 높이로 자리를 잡으면 테두리 두께만큼 어긋난다. 글자는 위에서 붙으니 티가 안 나지만
        /// 구분선처럼 1px짜리는 높이가 음수가 되어 아예 안 그려진다 — 실제로 그랬다.
        /// 마우스 판정은 바깥 사각형 기준이라, 패널에 넘길 때 테두리만큼 더해 준다.
        /// </summary>
        private const float SelectInsideHeight = SelectPanelHeight - ResultBorder * 2f;

        /// <summary>열 일곱의 왼쪽 끝과 폭 (px). 표식·도착항·화물·거리·이송비·위험·폭풍.</summary>
        private static readonly (float Left, float Width, bool RightAligned)[] SelectColumns =
        {
            (0f, 26f, false),      // 표식 ▸
            (26f, 150f, false),    // 도착항
            (176f, 110f, false),   // 화물
            (286f, 120f, true),    // 거리
            (406f, 150f, true),    // 이송비
            (556f, 180f, true),    // 위험 구역
            (736f, 108f, true),    // 폭풍
        };

        // 수입 / 지출 / 순수익(흑자) 색.
        private const string LedgerIncomeHex = "#FFFFFF";
        private const string LedgerExpenseHex = "#C23A3A";
        private const string LedgerProfitHex = "#A3DAFF";

        // 잔액. 수입도 지출도 아니라 흰색이고, 마이너스일 때만 붉어진다 — 그때는 빚이다.
        private const string LedgerBalanceHex = "#FFFFFF";

        // 시작 자금. 계약 하나 순수익이 무개입 $12,306 / 완벽 방어 $60,052이라 그 중간쯤이다.
        private const float StartingFunds = 50000f;
        private const float LedgerTotalScale = 170f;

        /// <summary>
        /// 정박 결과를 화면 가운데에 띄우는 패널. 처음에는 꺼져 있다.
        /// 전환 페이드(sortingOrder 100)보다 아래에 둬야 암전이 결과를 덮지 않는다.
        /// </summary>
        // ── 경유점 편집 ─────────────────────────────────────────────────
        // 경유점은 항구(주황)와 헷갈리면 안 된다. 플레이어가 놓은 것이라는 뜻으로 하늘색을 쓴다.
        private const string WaypointHex = "#A3DAFF";
        private const float WaypointDiameter = 1.5f * VisualScale;    // 31.4 — 항구 안쪽 점보다 조금 크다

        // 미니맵(260 px에 지름 3,050 unit)에서는 원판이 2.7 px까지 줄어 점으로도 안 보인다.
        // 표적 링과 같은 방식으로 화면상 최소 지름을 보장한다. 잡는 반경(14 px)보다 작게 잡아,
        // 원판이 제 클릭 범위보다 커 보이는 일이 없게 한다.
        private const float WaypointMinPixels = 12f;
        private const float WaypointGrabPixels = 14f;
        private const int MaxWaypoints = 5;

        // 자동/수동 표시와 항로 취소 알림.
        private const string AutoSailingHex = "#A3DAFF";
        private const string ManualNoticeHex = "#C23A3A";
        private const float ManualNoticeSeconds = 1.6f;
        private const float ManualNoticeFontSize = 26f;
        private const float ManualNoticeOffset = 120f;

        // 항로 이탈 경고. 수동일 때만 본다 — 경유점 우회는 값을 보고 고른 선택이다.
        // 1x에서 초당 1 km라 90초는 90 km다. 180도 선회(60초)에는 안 뜨는 값이다.
        private const float DriftSecondsToWarn = 90f;
        private const float DriftDistanceToWarn = 100f;
        private const float DriftWarningFontSize = 22f;
        private const float DriftWarningOffset = 72f;

        // 미니맵 밖으로 나간 배를 가리키는 마커.
        private const string SpriteFolder = "Assets/UI";
        private const float MinimapMarkerWidth = 16f;
        private const float MinimapMarkerHeight = 18f;
        private const float MinimapMarkerEdgeMargin = 14f;
        private const int MinimapMarkerSortingOrder = 95;
        private const float RouteReadoutFontSize = 20f;
        private const float RouteReadoutBottomMargin = 32f;

        /// <summary>
        /// 위험 구역과 그 표시. 지도와 미니맵이 같은 카메라라 원판 하나면 양쪽에 다 나온다.
        ///
        /// 항로보다 낮게 깔아 둔다 — 위험 구역은 배경이고, 그 위에 그은 항로가 읽혀야 한다.
        /// </summary>
        /// <summary>
        /// 계약마다 <b>갈 수 있는 가장 짧은 항로</b>를 구해 씬에 담는다.
        ///
        /// 탐색은 비싸서 런타임에 못 돌린다. 계약 화면이 목록을 그릴 때마다 15쌍을 다시 풀 수는 없다.
        /// 그래서 굽는 자리에서 한 번 구해 담고, 읽는 쪽 다섯은 읽기만 한다.
        ///
        /// 대부분은 탐색이 필요 없다 — 직선이 육지에 안 닿으면 그 직선이 곧 바닥이다.
        /// 15쌍 중 11쌍이 그렇다. 나머지 넷만 실제로 푼다.
        ///
        /// 재시작을 얕게 도는 근거가 있다. 그 넷은 전부 "곶 하나를 돌아 나가는" 단순한 항로라
        /// 재시작 100·200·400·1600이 <b>한 자리도 다르지 않았다</b>(2026-08-27 전수 측정).
        /// 굽는 시간에 최적화 열다섯 번을 얹을 이유가 없다.
        /// </summary>
        private static ContractBaseline BakeContractBaseline(
            GameObject systemsObject, VoyageRoute route, PortRegistry registry,
            DangerZone zone, StormZone storm)
        {
            LandMass land = UnityEngine.Object.FindFirstObjectByType<LandMass>();
            ContractBaseline baseline = systemsObject.AddComponent<ContractBaseline>();
            baseline.entries.Clear();

            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;

            var clock = System.Diagnostics.Stopwatch.StartNew();
            int searched = 0;

            // 씨앗 길이는 담지 않는다. 굽는 로그에만 쓰려고 여기서만 들고 있는다.
            var seedKilometres = new Dictionary<ContractBaseline.Entry, float>();

            for (int a = 0; a < registry.ports.Count; a++)
            {
                for (int b = a + 1; b < registry.ports.Count; b++)
                {
                    route.origin = registry.ports[a];
                    route.destination = registry.ports[b];
                    route.ClearWaypoints();

                    var entry = new ContractBaseline.Entry
                    {
                        origin = registry.ports[a].portName,
                        destination = registry.ports[b].portName,
                    };

                    // 직선이 육지에 안 닿으면 그 직선이 곧 바닥이다.
                    //
                    // <b>해안에서 <see cref="LandMass.CoastClearance"/>(0.5 unit) 안쪽까지를 육지로 친다.</b> 0으로 굽던
                    // 바닥은 기하학적 최단이라 해안에 접해 있었고, 1x 에서 배가 걸음마다 부동소수 오차로 육지에 걸려
                    // 0.5 unit 씩 되밀렸다(Singapore–Colombo 9번, 도착 2.27 unit 일찍). 되미는 쪽과 같은 수를 쓰므로
                    // 이 바닥 위의 배는 되밀림 없이 간다. 플레이어가 그리는 항로·경유점의 자(진짜 해안)는 그대로다.
                    if (land != null && land.MeasureInside(route.Points, LandMass.CoastClearance) > 0f)
                    {
                        System.Func<float> passable =
                            () => land.MeasureInside(route.Points, LandMass.CoastClearance) * LandMass.ImpassablePenalty;

                        // <b>진짜 해안(띄움 0)의 최단을 먼저 찾아 씨앗으로 넘긴다.</b> 띄움을 넣은 채 무작위 재시작만으로
                        // 찾으면 말라카처럼 좁은 데서 합법인 출발 자리가 드물어 100회로 수렴하지 않았다 — Singapore–Colombo
                        // 2,836.8 km (400회 2,833.5, 3.3 km 더 내려감, 2026-09-15). 띄운 바닥은 같은 골짜기를 0.5 unit 밖으로
                        // 민 모양이라, 띄움 0 의 답이 그 골짜기를 가리키는 씨앗이다. 씨앗은 조건 미달이라도 위반이 줄어드는 쪽으로
                        // 옮겨 가며 다듬어진다(RouteOptimizer 씨앗 다듬기).
                        System.Func<float> passableTight =
                            () => land.MeasureInside(route.Points) * LandMass.ImpassablePenalty;
                        List<Vector3> tight = RouteOptimizer.Minimise(
                            route, passableTight, 1f, MaxWaypoints, restarts: BaselineRestarts);
                        route.ClearWaypoints();
                        var floorSeeds = tight != null ? new List<List<Vector3>> { tight } : null;

                        List<Vector3> best = RouteOptimizer.Minimise(
                            route, passable, 1f, MaxWaypoints, restarts: BaselineRestarts, seeds: floorSeeds);

                        if (best == null)
                        {
                            Debug.LogError($"[바닥항로] {entry.origin}–{entry.destination} — " +
                                           "갈 수 있는 항로를 못 찾았다");
                        }
                        else
                        {
                            entry.waypoints.AddRange(best);
                            route.SetWaypoints(best);
                            float shallow = route.Distance;
                            searched++;

                            // 지문은 "지도가 바뀌었다"만 잡는다. "탐색이 부족해졌다"는 못 잡는다.
                            // 6-4에서 목이 늘어 바닥 항로도 깊은 골짜기가 되면, 캐시가 조용히
                            // 부풀려진 값을 담고 그 위에서 균형이 잡힌다. 그래서 굽는 자리에서 대조한다.
                            List<Vector3> deeper = RouteOptimizer.Minimise(
                                route, passable, 1f, MaxWaypoints, restarts: BaselineRestarts * 4, seeds: floorSeeds);

                            route.ClearWaypoints();
                            if (deeper != null)
                            {
                                route.SetWaypoints(deeper);
                                float deep = route.Distance;
                                if (shallow - deep > BaselineTolerance)
                                {
                                    Debug.LogError(
                                        $"[바닥항로] {entry.origin}–{entry.destination} — " +
                                        $"재시작 {BaselineRestarts}에서 수렴하지 않는다: " +
                                        $"{shallow:F1} km / {BaselineRestarts * 4}회에서 {deep:F1} km " +
                                        $"({shallow - deep:F1} km 더 내려감, 허용 {BaselineTolerance:F1}) / 실패");
                                }
                            }

                            route.ClearWaypoints();
                            route.SetWaypoints(best);

                            // 공선 점을 뺀다. 탐색이 낸 5점 중 둘이 거의 한 직선 위에 있어도 소수점
                            // 둘째 자리가 내려가면 5점이 이기고, 그 5점이 플레이어의 정원(5)을 통째로 먹는다.
                            // 뺀 뒤의 항로로 아래 km·구역·폭풍을 잰다 — 담기는 것은 뺀 항로다.
                            int had = best.Count;
                            float hadKm = route.Distance;
                            float hadInside = zone.InsideDistance;
                            float hadStorm = storm.MeasureInside(route.Points);
                            List<Vector3> pruned = PruneCollinear(route, land, best);
                            route.ClearWaypoints();
                            route.SetWaypoints(pruned);

                            // 길이만 지키는 것이 아니라 <b>노출도</b> 지켜야 한다 — 구역·폭풍 km 가 조우 수와
                            // 수리비로 이어지는 균형 자료다. 길이 0.1 km 안이라도 점은 옆으로 몇 km 비켜 있을 수
                            // 있어(1,000 km 변에서 0.1 km 짧아지는 점은 7 km 옆이다) 노출이 조금 움직인다 —
                            // Singapore–Kolkata 5 → 1 이 구역 1540.15 → 1539.93 / 폭풍 1342.08 → 1342.17 이었다.
                            // 조우 수는 같아야 하고, 노출은 <see cref="FloorPruneExposureKm"/> 안이어야 한다.
                            bool exposureKept = zone.EventsFor(zone.InsideDistance) == zone.EventsFor(hadInside)
                                                && Mathf.Abs(zone.InsideDistance - hadInside) <= FloorPruneExposureKm
                                                && Mathf.Abs(storm.MeasureInside(route.Points) - hadStorm) <= FloorPruneExposureKm;
                            if (!exposureKept)
                            {
                                Debug.Log($"[바닥항로]   {entry.origin}–{entry.destination} 공선 점 안 뺌 — " +
                                          $"빼면 노출이 움직인다 (구역 {hadInside:F2} → {zone.InsideDistance:F2} km / " +
                                          $"폭풍 {hadStorm:F2} → {storm.MeasureInside(route.Points):F2} km)");
                                pruned = best;
                                route.ClearWaypoints();
                                route.SetWaypoints(pruned);
                            }

                            entry.waypoints.Clear();
                            entry.waypoints.AddRange(pruned);
                            if (pruned.Count < had)
                            {
                                Debug.Log($"[바닥항로]   {entry.origin}–{entry.destination} 공선 점 뺌 — " +
                                          $"경유점 {had} → {pruned.Count}개 / {hadKm:F2} → {route.Distance:F2} km " +
                                          $"({route.Distance - hadKm:+0.00;-0.00}, 허용 -{FloorPruneKm:F2}) / " +
                                          $"구역 {zone.InsideDistance:F2} km · 폭풍 {storm.MeasureInside(route.Points):F2} km 그대로");
                            }
                        }
                    }

                    entry.routeKm = route.Distance;
                    entry.insideKm = zone.InsideDistance;
                    entry.stormKm = storm.MeasureInside(route.Points);
                    entry.events = zone.EventsFor(entry.insideKm);

                    // 완전 우회도 담는다. 이건 값을 쓰려는 게 아니라 <b>씨앗</b>으로 쓰려는 것이다 —
                    // 순다 해협을 도는 깊고 좁은 골짜기라 매번 다시 찾느라 균형 검사가 80분을 쓴다.
                    route.ClearWaypoints();
                    float fullLimit = (1 - zone.baseEvents + 1) * zone.kilometresPerEvent;

                    // 알려진 최선을 씨앗으로 넣는다. 굽기는 재시작 400이라 깊은 골짜기를
                    // 스스로 못 찾는다 — 실제로 Singapore–Colombo에서 400이 낸 4,167이
                    // 12800의 3,653.7보다 513 km 비쌌다. 아는 것을 안 쓸 이유가 없다.
                    KnownRoutes.Entry knownFull =
                        KnownRoutes.Find(entry.origin, entry.destination, 1);

                    var fullSeeds = new List<List<Vector3>>();
                    if (knownFull != null && knownFull.Waypoints.Count > 0)
                    {
                        fullSeeds.Add(knownFull.Waypoints);
                    }

                    List<Vector3> full = RouteOptimizer.Minimise(
                        route,
                        () => zone.InsideDistance
                              + (land != null ? land.MeasureInside(route.Points) : 0f)
                                * LandMass.ImpassablePenalty,
                        fullLimit, MaxWaypoints, restarts: FullDetourRestarts,
                        seeds: fullSeeds.Count > 0 ? fullSeeds : null);

                    Debug.Log($"[바닥항로]   {entry.origin}–{entry.destination} 완전 우회 씨앗 — " +
                              $"{RouteOptimizer.LastSeeds}" +
                              (knownFull != null
                                  ? $" / 알려진 최선 {knownFull.RouteKm:F1} km ({knownFull.Source})"
                                  : " / 알려진 최선 없음"));

                    float seedKm = 0f;
                    if (full != null)
                    {
                        entry.fullDetourSeed.AddRange(full);
                        route.SetWaypoints(full);

                        // 로그에만 쓴다. 담지 않는 이유는 ContractBaseline 주석에 있다.
                        seedKm = route.Distance;
                    }

                    seedKilometres[entry] = seedKm;

                    baseline.entries.Add(entry);
                    route.ClearWaypoints();
                }
            }

            clock.Stop();

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();

            baseline.fingerprint = ContractBaseline.Fingerprint(registry, land, zone, storm);

            Debug.Log($"[바닥항로] {baseline.entries.Count}쌍 — 탐색이 필요한 쌍 {searched}개 / " +
                      $"{clock.Elapsed.TotalSeconds:F1}초 / 지문 {baseline.fingerprint}");

            foreach (ContractBaseline.Entry entry in baseline.entries)
            {
                Debug.Log($"[바닥항로]   {entry.origin}–{entry.destination} — " +
                          $"{entry.routeKm:F0} km {(entry.IsStraight ? "(직선)" : $"(경유점 {entry.waypoints.Count}개)")} / " +
                          $"구역 {entry.insideKm:F0} km = 조우 {entry.events}회 / 폭풍 {entry.stormKm:F0} km / " +
                          $"완전 우회 씨앗 {(seedKilometres[entry] > 0f ? $"{seedKilometres[entry]:F0} km" : "못 찾음")}");
            }

            return baseline;
        }

        /// <summary>
        /// 바닥 항로에서 <b>빼도 되는 점</b>을 뺀다 — 빼도 육지를 안 지나고 길이가 <see cref="FloorPruneKm"/>
        /// 안에서 같은 점. 한 번에 하나씩, 빼서 가장 덜 길어지는 점부터, 더 뺄 것이 없을 때까지.
        ///
        /// ── 왜 있는가 (2026-09-14, ㉮ 경유점 정원) ────────────────────────
        ///
        /// ㉪ 뒤 씬에 구운 바닥 항로 셋(Singapore–Kolkata · Singapore–Colombo · Kolkata–Chennai)이
        /// 경유점 5개였다. <c>RouteEditor.maxWaypoints</c>가 5라 그 계약에서는 <b>플레이어가 경유점을
        /// 한 개도 못 찍었다</b> — 항로를 그리는 것이 이 게임의 조작인데 그 여지가 0이었다.
        ///
        /// 5개가 필요해서가 아니었다. <see cref="RouteOptimizer.Minimise"/>는 개수 1..한도를 따로
        /// 탐색해 <b>엄격 부등호</b>로 가장 짧은 것을 고르므로, 공선에 가까운 점을 얹어 0.01 km 라도
        /// 내려가면 그 개수가 이긴다. Tools/landprobe 로 15쌍을 한도 1~8·재시작 100~6400 에서 전수로
        /// 재 봤더니(--floors) <b>한도 3이면 15쌍 전부 한도 5와 0.08 km 안에서 같고</b>, 한도 6·8로 늘려도
        /// 더 짧아지는 쌍이 없었다. Singapore–Colombo 의 구운 5점 중 앞 셋은 거의 한 직선 위다 —
        /// 부분집합 {1,4,5}가 2,832.44 km 로 <b>정확히 같은 값</b>이다.
        ///
        /// 세 길을 값으로 견줬다:
        ///   한도를 8·10 으로 올리기 — 바닥은 안 짧아지고, KnownRoutes 29줄 중 22줄이 5개 포화라
        ///        그 자료가 낡는다(--known 82분 + 균형 2시간 47분). 우회가 싸지는 쪽으로 균형이 움직인다.
        ///   바닥 점을 정원에서 빼기 — VoyageRoute.waypoints 가 한 목록이라 "바닥 몫" 표를 여섯 변이
        ///        자리에서 유지해야 하고, 균형이 잰 공간(총 5)과 플레이어 공간(바닥 n + 5)이 어긋난다.
        ///   <b>공선 점 빼기(이것)</b> — 바닥 km 가 0.1 km 안에서 그대로라 균형 자료가 한 줄도 안 움직인다.
        ///        바뀌는 것은 씬의 경유점 수뿐이다.
        ///
        /// 허용 0.1 km(짧아지는 쪽 — 빼면 길어질 수는 없다)인 근거: 공선 점을 빼면 길이 차가 0.00~0.01 km 다(측정). 0.1 은 그 열 배이고,
        /// 화면 표시(정수 km)와 계약 칸 정렬(가장 가까운 두 쌍의 간격 24 km)에 닿지 않는다.
        /// 수렴 대조 허용(<see cref="BaselineTolerance"/> 1 km)까지 열면 칸 정렬이 움직일 수 있어 안 연다.
        /// </summary>
        private static List<Vector3> PruneCollinear(VoyageRoute route, LandMass land, List<Vector3> best)
        {
            var kept = new List<Vector3>(best);
            route.ClearWaypoints();
            route.SetWaypoints(kept);
            float baseKm = route.Distance;

            // 경유점을 빼면 항로는 <b>짧아지거나 같아진다</b> — 두 변을 한 변으로 바꾸는 것이라(삼각 부등식)
            // 길어지는 길이 없다. 그래서 물을 것은 "얼마나 길어지나"가 아니라 "얼마나 짧아지나"다:
            // 공선 점은 0.00 km, 진짜 꺾인 점은 몇 km 다. 진짜 꺾인 점을 빼서 짧아지고도 육지를 안 지난다면
            // 그건 탐색이 놓친 더 짧은 바닥이라는 뜻이고, 여기서 조용히 바꿔 담을 일이 아니다 —
            // 바닥 km 를 지키는 것이 이 자리의 약속이다. 2026-09-14 첫 판은 "길어지는 한도"를 재고 있어
            // 그 관문이 죽은 코드였다(검토가 잡았다). 결과는 같았다 — 꺾인 점은 전부 육지가 막았다.
            while (kept.Count > 0)
            {
                // 빼도 가장 <b>덜 변하는</b> 점부터 — 공선에 가장 가까운 점이다.
                int flattest = -1;
                float flattestKm = float.NegativeInfinity;

                for (int i = 0; i < kept.Count; i++)
                {
                    var trial = new List<Vector3>(kept);
                    trial.RemoveAt(i);
                    route.ClearWaypoints();
                    route.SetWaypoints(trial);

                    // 빼서 육지(해안 띄움 포함 — 굽는 자와 같은 자)를 지나게 되면 그 점은 모양을 지고 있는 점이다.
                    if (land.MeasureInside(route.Points, LandMass.CoastClearance) > 0f)
                    {
                        continue;
                    }

                    if (route.Distance > flattestKm)
                    {
                        flattestKm = route.Distance;
                        flattest = i;
                    }
                }

                // 누적으로 잰다 — 원래 길이에서 허용 안에 있어야 한다. 한 점씩의 차로 재면
                // 0.09 씩 여럿을 빼서 합이 허용을 넘는 길이 열린다.
                if (flattest < 0 || baseKm - flattestKm > FloorPruneKm)
                {
                    break;
                }

                kept.RemoveAt(flattest);
            }

            route.ClearWaypoints();
            route.SetWaypoints(kept);
            return kept;
        }

        /// <summary>공선 점을 뺄 때 바닥 항로가 짧아져도 되는 한도 (km). 근거는 <see cref="PruneCollinear"/>.</summary>
        private const float FloorPruneKm = 0.1f;

        /// <summary>
        /// 공선 점을 뺄 때 구역·폭풍 노출이 움직여도 되는 한도 (km). 조우 수는 따로 같아야 한다.
        ///
        /// 1 km 인 근거: 구역 1 km 는 조우 한 회의 1/548(0.2%)이고 폭풍 1 km 는 수리비 $9 다 —
        /// 계약 한 판의 수리비가 $6,000 대인 자리에서 표시(정수 km·정수 달러)에 안 닿는다.
        /// 0.1 로 두었더니 Singapore–Kolkata 가 구역 0.22 km 차로 5점 그대로 남아 정원을 다시 다 먹었다(2026-09-14).
        /// </summary>
        private const float FloorPruneExposureKm = 1f;

        /// <summary>
        /// 바닥 항로를 구할 때 쓸 재시작 수. 얕게 도는 근거는 위 주석에 있다.
        /// 굽는 자리에서 네 배로 다시 돌려 대조하므로, 모자라지면 실패로 알린다.
        /// </summary>
        private const int BaselineRestarts = 100;

        /// <summary>바닥 항로 수렴 판정의 허용 오차 (km).</summary>
        private const float BaselineTolerance = 1f;

        /// <summary>
        /// 완전 우회를 구할 때 쓸 재시작 수.
        ///
        /// 담는 목적이 <b>값이 아니라 씨앗</b>이라 최저일 필요가 없다 — 올바른 골짜기 안에만
        /// 들어가면 된다. 재시작 400이면 Singapore–Colombo에서 순다 해협 골짜기를 찾는다
        /// (4,167 km. 6400에서야 4,029.5로 더 내려가지만 같은 골짜기다).
        /// </summary>
        private const int FullDetourRestarts = 400;

        /// <summary>
        /// 육지와 그 표시. 바다 바로 위에 깔아 구역·항로·항구가 전부 그 위에 오게 한다.
        ///
        /// 폴리곤 하나가 오브젝트 하나다. 메시는 지도 절대 좌표를 그대로 담고 오브젝트는
        /// 원점에 둔다 — 육지는 원과 달리 "중심"이라 할 자리가 없어서, 씬에 적힌 꼭짓점과
        /// 화면에 보이는 자리가 어긋날 여지를 아예 없애는 쪽을 골랐다.
        /// </summary>
        private static LandMass CreateLand(GameObject systemsObject, VoyageRoute route)
        {
            LandMass land = systemsObject.AddComponent<LandMass>();
            land.route = route;
            land.polygons.Clear();

            var holder = new GameObject("Land");
            Material fill = CreateUnlit("Land", LandHex, 1f);
            Material edge = CreateUnlit("LandEdge", LandEdgeHex, 1f);

            for (int i = 0; i < LandPolygons.Length; i++)
            {
                (string name, (float X, float Z)[] corners) = LandPolygons[i];

                var polygon = new LandMass.Polygon { name = name };
                foreach ((float x, float z) in corners)
                {
                    polygon.vertices.Add(new Vector3(x, 0f, z));
                }

                land.polygons.Add(polygon);

                var piece = new GameObject($"Land {i + 1} — {name}");
                piece.transform.SetParent(holder.transform, false);
                piece.transform.position = new Vector3(0f, LandHeight, 0f);
                piece.AddComponent<MeshFilter>().sharedMesh = SaveMesh(
                    VoyageMeshFactory.CreateConvexPolygon(polygon.vertices, $"Land_{i + 1}"),
                    $"Land_{i + 1}");

                MeshRenderer renderer = piece.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = fill;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;

                // 해안선. 채움만 있으면 육지끼리 겹친 자리(크라 지협)가 한 덩어리로 보여
                // 폴리곤이 몇 개인지, 어디서 이어졌는지가 화면에서 안 읽힌다.
                var outline = new GameObject($"Land {i + 1} Edge");
                outline.transform.SetParent(holder.transform, false);
                outline.transform.position = new Vector3(0f, LandEdgeHeight, 0f);

                var vertices = new List<Vector3>();
                var triangles = new List<int>();
                for (int v = 0; v < polygon.vertices.Count; v++)
                {
                    VoyageMeshFactory.AppendQuad(
                        vertices, triangles,
                        polygon.vertices[v],
                        polygon.vertices[(v + 1) % polygon.vertices.Count],
                        LandEdgeWidth);
                }

                var edgeMesh = new Mesh { name = $"LandEdge_{i + 1}" };
                VoyageMeshFactory.Fill(edgeMesh, vertices, triangles);
                outline.AddComponent<MeshFilter>().sharedMesh = SaveMesh(edgeMesh, $"LandEdge_{i + 1}");

                MeshRenderer edgeRenderer = outline.AddComponent<MeshRenderer>();
                edgeRenderer.sharedMaterial = edge;
                edgeRenderer.shadowCastingMode = ShadowCastingMode.Off;
                edgeRenderer.receiveShadows = false;
            }

            land.Rebuild();
            return land;
        }

        private static DangerZone CreateDangerZone(GameObject systemsObject, VoyageRoute route)
        {
            DangerZone zone = systemsObject.AddComponent<DangerZone>();
            zone.route = route;
            zone.kilometresPerEvent = DangerKilometresPerEvent;
            zone.baseEvents = DangerBaseEvents;
            zone.maxEvents = DangerMaxEvents;
            zone.circles.Clear();
            foreach ((string name, float x, float z, float radius) in DangerCircles)
            {
                zone.circles.Add(new DangerZone.Circle
                {
                    name = name,
                    center = new Vector3(x, 0f, z),
                    radius = radius,
                });
            }

            var holder = new GameObject("Danger Zones");
            Material material = CreateUnlit("DangerZone", DangerZoneHex, DangerZoneAlpha);

            for (int i = 0; i < zone.circles.Count; i++)
            {
                DangerZone.Circle circle = zone.circles[i];

                // 반경이 다르면 메시도 따로 저장해야 한다. 같은 이름으로 저장하면
                // 뒤에 만든 쪽이 앞선 에셋을 지우고 앞선 구역의 참조가 끊긴다.
                var disc = new GameObject($"Danger Zone {i + 1}");
                disc.transform.SetParent(holder.transform, false);
                disc.transform.position =
                    new Vector3(circle.center.x, DangerZoneHeight, circle.center.z);
                disc.AddComponent<MeshFilter>().sharedMesh =
                    SaveMesh(VoyageMeshFactory.CreateDisc(circle.radius * 2f), $"DangerZone_{i + 1}");

                MeshRenderer renderer = disc.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            return zone;
        }

        /// <summary>
        /// 폭풍 구역과 그 표시. 위험 구역과 같은 카메라를 쓰므로 미니맵에도 함께 나온다.
        /// 위험 구역보다 살짝 높게 깔아 겹치는 자리에서 회청색이 위에 오게 한다.
        /// </summary>
        private static StormZone CreateStormZone(GameObject systemsObject, VoyageRoute route)
        {
            StormZone zone = systemsObject.AddComponent<StormZone>();
            zone.route = route;
            zone.circles.Clear();
            foreach ((string name, float x, float z, float radius) in StormCircles)
            {
                zone.circles.Add(new DangerZone.Circle
                {
                    name = name,
                    center = new Vector3(x, 0f, z),
                    radius = radius,
                });
            }

            var holder = new GameObject("Storm Zones");
            Material material = CreateUnlit("StormZone", StormZoneHex, StormZoneAlpha);

            for (int i = 0; i < zone.circles.Count; i++)
            {
                DangerZone.Circle circle = zone.circles[i];

                var disc = new GameObject($"Storm Zone {i + 1}");
                disc.transform.SetParent(holder.transform, false);
                disc.transform.position =
                    new Vector3(circle.center.x, StormZoneHeight, circle.center.z);
                disc.AddComponent<MeshFilter>().sharedMesh =
                    SaveMesh(VoyageMeshFactory.CreateDisc(circle.radius * 2f), $"StormZone_{i + 1}");

                MeshRenderer renderer = disc.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            return zone;
        }

        /// <summary>
        /// 경유점 표시와 편집기. 표시는 상한만큼 미리 만들어 두고 켜고 끈다.
        /// </summary>
        private static RouteEditor CreateRouteEditor(
            GameObject systemsObject, VoyageRoute route, TopDownCameraController mapController,
            MinimapView minimap, ContractLedger ledger, CombatSession session,
            Materials materials, TMP_FontAsset font)
        {
            var holder = new GameObject("Waypoints");
            Mesh dotMesh = SaveMesh(VoyageMeshFactory.CreateDisc(WaypointDiameter), "WaypointDot");
            Material material = CreateUnlit("Waypoint", WaypointHex, 1f);

            RouteEditor editor = systemsObject.AddComponent<RouteEditor>();
            editor.markerMinPixels = WaypointMinPixels;
            editor.markerMeshDiameter = WaypointDiameter;
            editor.route = route;

            // 경유점을 육지 위에 못 찍게 한다. 배와 같은 자를 써야 그리지 못하는 항로를
            // 배가 따라가거나, 갈 수 있는 자리에 점을 못 찍는 일이 안 생긴다.
            editor.land = UnityEngine.Object.FindFirstObjectByType<LandMass>();

            editor.mapController = mapController;
            editor.minimap = minimap;
            editor.ledger = ledger;
            editor.session = session;
            editor.maxWaypoints = MaxWaypoints;
            editor.grabRadiusPixels = WaypointGrabPixels;
            editor.markerColor = ParseColor(WaypointHex);
            editor.draggingColor = ParseColor(PortHex);
            editor.markers.Clear();

            for (int i = 0; i < MaxWaypoints; i++)
            {
                var marker = new GameObject($"Waypoint_{i}");
                marker.transform.SetParent(holder.transform, false);
                marker.AddComponent<MeshFilter>().sharedMesh = dotMesh;

                MeshRenderer renderer = marker.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;

                marker.SetActive(false);
                editor.markers.Add(marker.transform);
            }

            // 우회의 대가는 찍는 순간 보여야 한다. 화면 하단 가운데에 늘 띄워 둔다.
            var canvasObject = new GameObject("Route Readout Canvas");
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 80;

            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            TextMeshProUGUI readout =
                CreateUguiText(canvasObject.transform, "Readout", RouteReadoutFontSize, font);
            readout.alignment = TextAlignmentOptions.Bottom;
            readout.text = string.Empty;

            var rect = readout.rectTransform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.sizeDelta = new Vector2(0f, 40f);
            rect.anchoredPosition = new Vector2(0f, RouteReadoutBottomMargin);

            editor.readoutText = readout;
            editor.readoutColor = ParseColor(RemainingHex);
            editor.warningColor = ParseColor(ManualNoticeHex);
            readout.gameObject.SetActive(false);
            return editor;
        }

        /// <summary>화면 가운데 문구. 항로 취소 알림과 이탈 경고가 같은 틀을 쓴다.</summary>
        private static TextMeshProUGUI CreateCenterText(
            TMP_FontAsset font, string canvasName, string textName,
            float fontSize, float verticalOffset, int sortingOrder)
        {
            var canvasObject = new GameObject(canvasName);
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;

            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            TextMeshProUGUI text = CreateUguiText(canvasObject.transform, textName, fontSize, font);
            text.alignment = TextAlignmentOptions.Center;
            text.text = string.Empty;

            // 화면 가운데서 위아래로 조금. 정가운데에 두면 3인칭에서 배와 겹친다.
            var rect = text.rectTransform;
            rect.anchorMin = new Vector2(0f, 0.5f);
            rect.anchorMax = new Vector2(1f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(0f, 48f);
            rect.anchoredPosition = new Vector2(0f, verticalOffset);

            text.gameObject.SetActive(false);
            return text;
        }

        /// <summary>
        /// 배가 미니맵 밖으로 나갔을 때 가장자리에 띄울 방향 마커.
        /// 전투의 화면 밖 적 마커와 같은 삼각형이고, 색만 배와 같은 흰색이다.
        /// </summary>
        private static void CreateMinimapShipMarker(
            GameObject systemsObject, MinimapView minimap,
            TopDownCameraController mapController, Transform ship)
        {
            var canvasObject = new GameObject("Minimap Marker Canvas");
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = MinimapMarkerSortingOrder;

            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            Sprite triangle = VoyageAssetFactory.CreateTriangleSprite(
                SpriteFolder, "MinimapShipMarker", 64);

            var markerObject = new GameObject("ShipMarker", typeof(RectTransform));
            markerObject.transform.SetParent(canvasObject.transform, false);

            // 화면 좌하단을 원점으로 두고 픽셀 좌표를 그대로 쓴다.
            var rect = (RectTransform)markerObject.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.zero;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(MinimapMarkerWidth, MinimapMarkerHeight);

            Image image = markerObject.AddComponent<Image>();
            image.sprite = triangle;
            image.color = ParseColor(ShipHex);
            image.raycastTarget = false;
            markerObject.SetActive(false);

            MinimapShipMarker component = systemsObject.AddComponent<MinimapShipMarker>();
            component.minimap = minimap;
            component.mapController = mapController;
            component.ship = ship;
            component.marker = rect;
            component.edgeMargin = MinimapMarkerEdgeMargin;
        }

        /// <summary>
        /// 항구 화면. 결과 패널과 같은 캔버스 위에, 그보다 위 순서로 둔다.
        ///
        /// 열마다 TMP를 따로 두는 것은 결과 패널이 수지를 두 컬럼으로 나눈 것과 같은 이유다 —
        /// 한 덩어리로 그리면 비례폭 글꼴에서 자릿수가 어긋나 계약끼리 값을 견줄 수 없다.
        /// </summary>
        private static ContractSelectPanel CreateContractSelectPanel(
            GameObject systemsObject, ContractBoard board, PlayerFunds funds, TMP_FontAsset font)
        {
            var canvasObject = new GameObject("Port Canvas");
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 95;

            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            Color panelColor = ParseColor(ResultPanelHex);
            panelColor.a = ResultPanelAlpha;

            GameObject borderObject = CreateFramedPanel(
                canvasObject.transform, "Panel", SelectPanelWidth, SelectPanelHeight,
                ParseColor(ResultAccentHex), panelColor, out GameObject backObject);

            TextMeshProUGUI title =
                CreateUguiText(backObject.transform, "Title", SelectTitleSize, font);
            title.color = ParseColor(ResultAccentHex);
            title.alignment = TextAlignmentOptions.TopLeft;
            Stretch(title.rectTransform, ResultPanelPadding, ResultPanelPadding,
                ResultPanelPadding, SelectInsideHeight - ResultPanelPadding - SelectTitleSize - 8f);

            TextMeshProUGUI debt =
                CreateUguiText(backObject.transform, "Debt", SelectDebtSize, font);
            debt.alignment = TextAlignmentOptions.TopLeft;
            debt.text = string.Empty;
            Stretch(debt.rectTransform, ResultPanelPadding, ResultPanelPadding,
                ResultPanelPadding + SelectTitleSize + 12f,
                SelectInsideHeight - ResultPanelPadding - SelectTitleSize - 12f - SelectDebtSize - 8f);

            var columns = new List<TMP_Text>();
            for (int i = 0; i < SelectColumns.Length; i++)
            {
                (float left, float width, bool rightAligned) = SelectColumns[i];

                TextMeshProUGUI column =
                    CreateUguiText(backObject.transform, $"Column{i}", SelectRowSize, font);
                column.alignment = rightAligned
                    ? TextAlignmentOptions.TopRight
                    : TextAlignmentOptions.TopLeft;
                column.text = string.Empty;

                // 그려지는 줄 높이를 마우스 판정과 같은 값으로 맞춘다. 이게 어긋나 있었다 —
                // 글꼴이 정한 줄 높이는 약 21px인데 판정은 34px로 세고 있어서,
                // 넷째 줄을 눌러도 둘째 줄이 잡혔다. 검사는 줄 번호를 직접 넘겨 부르니
                // 아무 말도 안 했다. 사람만 틀리는 자리였다.
                column.lineSpacing = LineSpacingFor(font, SelectRowSize, SelectRowHeight);

                float leftPad = ResultPanelPadding + left;
                float rightPad = SelectPanelWidth - leftPad - width;

                Stretch(column.rectTransform, leftPad, rightPad, SelectRowsTop,
                    SelectInsideHeight - SelectRowsTop
                    - SelectRowHeight * (ContractSelectPanel.HeaderLines + ContractBoard.SlotCount));

                columns.Add(column);
            }

            // 머리글과 첫 계약을 가른다. 전에는 머리글이 계약 줄과 똑같이 생겨서
            // 첫 줄을 계약으로 읽고 세는 일이 생겼다. 새 색을 만들지 않고 테두리색을 밝혀 쓴다.
            var dividerObject = new GameObject("Header Divider", typeof(RectTransform));
            dividerObject.transform.SetParent(backObject.transform, false);
            Stretch((RectTransform)dividerObject.transform,
                ResultPanelPadding, ResultPanelPadding, SelectDividerTop,
                SelectInsideHeight - SelectDividerTop - SelectDividerHeight);

            Image divider = dividerObject.AddComponent<Image>();
            divider.color = Color.Lerp(ParseColor(ResultAccentHex), Color.white, SelectDividerLighten);
            divider.raycastTarget = false;

            TextMeshProUGUI hint =
                CreateUguiText(backObject.transform, "Hint", ResultHintSize, font);
            hint.alignment = TextAlignmentOptions.TopLeft;
            Stretch(hint.rectTransform, ResultPanelPadding, ResultPanelPadding, SelectHintTop,
                SelectInsideHeight - SelectHintTop - ResultHintSize - 8f);

            // 예 / 아니오. 확인 중에만 글자가 들어가고, 자리는 늘 비워 둔다.
            TextMeshProUGUI yes = CreateSelectButton(backObject.transform, "Yes", 0, font);
            TextMeshProUGUI no = CreateSelectButton(backObject.transform, "No", 1, font);

            ContractSelectPanel panel = systemsObject.AddComponent<ContractSelectPanel>();
            panel.panelRoot = borderObject;
            panel.titleText = title;
            panel.debtText = debt;
            panel.hintText = hint;
            panel.yesText = yes;
            panel.noText = no;
            panel.columnTexts = columns;
            panel.board = board;
            panel.funds = funds;
            // 마우스 판정은 패널 바깥 사각형에서 재고, 글자는 테두리 안쪽에 놓인다.
            // 그 두께를 더하지 않으면 판정 사각형이 그려진 줄보다 위로 밀린다.
            panel.rowsTop = SelectRowsTop + ResultBorder;
            panel.rowHeight = SelectRowHeight;
            panel.buttonsTop = SelectButtonsTop + ResultBorder;
            panel.buttonHeight = SelectButtonHeight;
            panel.buttonsLeft = ResultPanelPadding + ResultBorder;
            panel.buttonWidth = SelectButtonWidth;
            panel.buttonGap = SelectButtonGap;

            borderObject.SetActive(false);
            return panel;
        }

        /// <summary>
        /// 확인 단추 하나. 패널이 마우스 위치를 가를 때 쓰는 수와 <b>같은 상수</b>로 놓는다 —
        /// 그림과 사각형이 따로 놀면 눌리는 자리와 보이는 자리가 어긋난다.
        /// </summary>
        private static TextMeshProUGUI CreateSelectButton(
            Transform parent, string name, int index, TMP_FontAsset font)
        {
            TextMeshProUGUI text = CreateUguiText(parent, name, SelectButtonSize, font);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.text = string.Empty;

            float left = ResultPanelPadding + (SelectButtonWidth + SelectButtonGap) * index;
            Stretch(text.rectTransform, left, SelectPanelWidth - left - SelectButtonWidth,
                SelectButtonsTop, SelectInsideHeight - SelectButtonsTop - SelectButtonHeight);

            return text;
        }

        private static ContractLedger CreateContractResultPanel(
            GameObject systemsObject, ContractSummary summary, VoyageRoute route,
            PlayerFunds funds, TMP_FontAsset font, out ContractResultPanel resultPanel)
        {
            var canvasObject = new GameObject("Result Canvas");
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 90;

            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            Color panelColor = ParseColor(ResultPanelHex);
            panelColor.a = ResultPanelAlpha;

            GameObject borderObject = CreateFramedPanel(
                canvasObject.transform, "Panel", ResultPanelWidth, ResultPanelHeight,
                ParseColor(ResultAccentHex), panelColor, out GameObject backObject);

            TextMeshProUGUI title = CreateUguiText(backObject.transform, "Title", ResultTitleSize, font);
            title.color = ParseColor(ResultAccentHex);
            title.alignment = TextAlignmentOptions.TopLeft;
            title.text = "계약 완료";
            Stretch(title.rectTransform, ResultPanelPadding, ResultPanelPadding,
                ResultPanelPadding, ResultPanelHeight - ResultPanelPadding - ResultTitleSize - 8f);

            // 수지: 이름과 금액을 두 컬럼으로 나눈다. 한 덩어리로 그리면 비례폭 글꼴에서
            // 자릿수가 어긋나 읽기 어렵다. 금액은 오른쪽 정렬이라 자리가 맞는다.
            float ledgerTop = ResultPanelPadding + ResultTitleSize + 20f;

            TextMeshProUGUI ledgerLabels =
                CreateUguiText(backObject.transform, "LedgerLabels", ResultLedgerSize, font);
            ledgerLabels.alignment = TextAlignmentOptions.TopLeft;
            ledgerLabels.richText = true;
            ledgerLabels.text = string.Empty;
            Stretch(ledgerLabels.rectTransform, ResultPanelPadding, ResultPanelWidth * 0.5f,
                ledgerTop, ResultPanelHeight - ledgerTop - ResultLedgerHeight);

            TextMeshProUGUI ledgerAmounts =
                CreateUguiText(backObject.transform, "LedgerAmounts", ResultLedgerSize, font);
            ledgerAmounts.alignment = TextAlignmentOptions.TopRight;
            ledgerAmounts.richText = true;
            ledgerAmounts.text = string.Empty;
            Stretch(ledgerAmounts.rectTransform, ResultPanelWidth * 0.4f, ResultPanelPadding,
                ledgerTop, ResultPanelHeight - ledgerTop - ResultLedgerHeight);

            TextMeshProUGUI body = CreateUguiText(backObject.transform, "Body", ResultBodySize, font);
            body.alignment = TextAlignmentOptions.TopLeft;
            body.text = string.Empty;
            Stretch(body.rectTransform, ResultPanelPadding, ResultPanelPadding,
                ledgerTop + ResultLedgerHeight, ResultPanelPadding + ResultHintSize + 12f);

            TextMeshProUGUI hint = CreateUguiText(backObject.transform, "Hint", ResultHintSize, font);
            Color hintColor = hint.color;
            hintColor.a = 0.6f;
            hint.color = hintColor;
            hint.alignment = TextAlignmentOptions.BottomRight;
            hint.text = "아무 키나 누르면 닫힙니다";
            Stretch(hint.rectTransform, ResultPanelPadding, ResultPanelPadding,
                ResultPanelHeight - ResultPanelPadding - ResultHintSize - 4f, ResultPanelPadding);

            ContractLedger ledger = systemsObject.AddComponent<ContractLedger>();
            ledger.summary = summary;
            ledger.route = route;
            ledger.funds = funds;

            ContractResultPanel panel = systemsObject.AddComponent<ContractResultPanel>();
            resultPanel = panel;
            panel.summary = summary;
            panel.ledger = ledger;
            panel.funds = funds;
            panel.panelRoot = borderObject;
            panel.titleText = title;
            panel.ledgerLabelText = ledgerLabels;
            panel.ledgerAmountText = ledgerAmounts;
            panel.bodyText = body;
            panel.hintText = hint;
            panel.incomeColor = ParseColor(LedgerIncomeHex);
            panel.expenseColor = ParseColor(LedgerExpenseHex);
            panel.profitColor = ParseColor(LedgerProfitHex);
            panel.balanceColor = ParseColor(LedgerBalanceHex);
            panel.totalScale = LedgerTotalScale;

            borderObject.SetActive(false);
            return ledger;
        }

        /// <summary>부모를 가득 채우되 네 방향으로 여백을 준다.</summary>
        private static void Stretch(RectTransform rect, float left, float right, float top, float bottom)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>전투 진입과 시점 전환이 함께 쓰는 페이드.</summary>
        private static ScreenFader CreateFader(GameObject systemsObject)
        {
            ScreenFader fader = systemsObject.AddComponent<ScreenFader>();
            fader.image = CreateFadeOverlay();
            fader.halfDuration = FadeDuration * 0.5f;
            return fader;
        }

        private static Image CreateFadeOverlay()
        {
            var canvasObject = new GameObject("Fade Canvas");
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;

            var imageObject = new GameObject("Fade", typeof(RectTransform));
            imageObject.transform.SetParent(canvasObject.transform, false);

            var rect = (RectTransform)imageObject.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            Image image = imageObject.AddComponent<Image>();
            image.color = new Color(0f, 0f, 0f, 0f);
            image.raycastTarget = false;
            return image;
        }

        private static TextMeshProUGUI CreateUguiText(Transform parent, string name, float fontSize, TMP_FontAsset font)
        {
            var textObject = new GameObject(name, typeof(RectTransform));
            textObject.transform.SetParent(parent, false);

            var text = textObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = fontSize;
            text.color = ParseColor(RemainingHex);
            return text;
        }

        private static GameObject CreateMeshChild(
            Transform parent, string name, Mesh mesh, Material material, float height)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent, false);
            child.transform.localPosition = new Vector3(0f, height, 0f);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>().sharedMaterial = material;
            return child;
        }

        private static Mesh SaveMesh(Mesh mesh, string assetName)
        {
            string path = $"{MeshFolder}/{assetName}.mesh";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            return AssetDatabase.LoadAssetAtPath<Mesh>(path);
        }

        private static string GetPath(Transform target)
        {
            return target.parent == null ? target.name : $"{GetPath(target.parent)}/{target.name}";
        }

        /// <summary>
        /// 테두리를 네 조각으로 두르고 그 안에 배경을 놓는다.
        ///
        /// 전에는 테두리 Image가 패널 사각형을 통째로 채우고 그 위에 배경을 2px 안쪽으로 얹었다.
        /// 그러면 배경의 투명도 8%가 바다가 아니라 <b>주황 테두리</b> 위에서 섞인다.
        /// 렌더링이 Linear 색공간이라 그 8%가 그냥 8%가 아니다 — 주황(#FFA23A)의 빨강은
        /// 선형에서 1.0이고, 0.08을 sRGB로 되돌리면 82가 된다.
        ///
        /// 그래서 #0E2A47(14,42,71)로 칠한 자리가 화면에서는 (81,63,70) 회갈색으로 그려졌다.
        /// 코드 값이 틀린 게 아니라 뒤에 무엇이 있느냐가 틀렸던 것이고, 결과 패널도 같은
        /// 구조라 똑같이 그랬다. sRGB로 섞였다면 (33,52,70)이라 거의 티가 안 났을 것이다.
        ///
        /// 네 조각으로 두르면 배경 뒤에 아무것도 없어, 적힌 대로 바다 위에서 92%로 섞인다.
        /// </summary>
        private static GameObject CreateFramedPanel(
            Transform parent, string name, float width, float height,
            Color frameColor, Color backColor, out GameObject background)
        {
            var root = new GameObject(name, typeof(RectTransform));
            root.transform.SetParent(parent, false);

            var rootRect = (RectTransform)root.transform;
            rootRect.anchorMin = new Vector2(0.5f, 0.5f);
            rootRect.anchorMax = new Vector2(0.5f, 0.5f);
            rootRect.pivot = new Vector2(0.5f, 0.5f);
            rootRect.sizeDelta = new Vector2(width, height);
            rootRect.anchoredPosition = Vector2.zero;

            background = new GameObject("Background", typeof(RectTransform));
            background.transform.SetParent(root.transform, false);

            var backRect = (RectTransform)background.transform;
            backRect.anchorMin = Vector2.zero;
            backRect.anchorMax = Vector2.one;
            backRect.offsetMin = new Vector2(ResultBorder, ResultBorder);
            backRect.offsetMax = new Vector2(-ResultBorder, -ResultBorder);

            Image back = background.AddComponent<Image>();
            back.color = backColor;
            back.raycastTarget = false;

            CreateFrameEdge(root.transform, "Edge Top", frameColor,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, ResultBorder));
            CreateFrameEdge(root.transform, "Edge Bottom", frameColor,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, ResultBorder));
            CreateFrameEdge(root.transform, "Edge Left", frameColor,
                new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f),
                new Vector2(ResultBorder, 0f));
            CreateFrameEdge(root.transform, "Edge Right", frameColor,
                new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f),
                new Vector2(ResultBorder, 0f));

            return root;
        }

        private static void CreateFrameEdge(
            Transform parent, string name, Color color,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 sizeDelta)
        {
            var edge = new GameObject(name, typeof(RectTransform));
            edge.transform.SetParent(parent, false);

            var rect = (RectTransform)edge.transform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.sizeDelta = sizeDelta;
            rect.anchoredPosition = Vector2.zero;

            Image image = edge.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
        }

        /// <summary>
        /// 한 줄이 정확히 rowHeight px를 차지하게 하는 TMP 줄 간격.
        ///
        /// TMP의 lineSpacing은 글꼴 크기에 대한 백분율로 <b>더해진다</b>. 그래서 글꼴이 정한
        /// 줄 높이를 먼저 구하고 모자란 만큼만 더한다. 숫자를 눈으로 맞춰 넣으면 글꼴이나
        /// 글자 크기가 바뀔 때 다시 어긋나고, 그때는 아무도 모른다.
        /// </summary>
        private static float LineSpacingFor(TMP_FontAsset font, float fontSize, float rowHeight)
        {
            if (font == null || font.faceInfo.pointSize <= 0)
            {
                return 0f;
            }

            float natural = font.faceInfo.lineHeight / (float)font.faceInfo.pointSize * fontSize;
            return (rowHeight - natural) / fontSize * 100f;
        }

        private static Color ParseColor(string hex)
        {
            return ColorUtility.TryParseHtmlString(hex, out Color color) ? color : Color.magenta;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            int split = path.LastIndexOf('/');
            AssetDatabase.CreateFolder(path.Substring(0, split), path.Substring(split + 1));
        }

        private static void RegisterInBuildSettings()
        {
            List<EditorBuildSettingsScene> scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Any(s => s.path == ScenePath))
            {
                return;
            }

            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        /// <summary>
        /// 씬을 열지 않고 확인할 수 있는 값들을 로그로 남긴다.
        /// 눈으로 볼 수 없는 항목(거리, 소요 시간, 카메라 시야, 글자 높이)은 전부 여기서 검증한다.
        /// </summary>
        private static void Verify(
            Camera camera, VoyageRoute route, ShipController ship, RouteRenderer renderer, TMP_FontAsset font)
        {
            // 메시 에셋 경로가 겹치면 나중에 만든 쪽이 앞선 참조를 끊는다. 눈으로 보기 전에 잡는다.
            int brokenFilters = 0;
            foreach (MeshFilter filter in UnityEngine.Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
            {
                if (filter.sharedMesh == null)
                {
                    Debug.LogError($"[검증] 메시 참조가 비어 있다: {GetPath(filter.transform)}");
                    brokenFilters++;
                }
            }
            Debug.Log($"[검증] 메시 참조 끊김 {brokenFilters}건");

            int brokenRenderers = 0;
            foreach (MeshRenderer meshRenderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (meshRenderer.sharedMaterial == null)
                {
                    Debug.LogError($"[검증] 머티리얼 참조가 비어 있다: {GetPath(meshRenderer.transform)}");
                    brokenRenderers++;
                }
            }
            Debug.Log($"[검증] 머티리얼 참조 끊김 {brokenRenderers}건");

            // HUD와 알림 문구에 실제로 쓰는 글자를 전부 넣는다. 한글 글리프가 빠지면
            // 콘솔에는 아무 말도 없이 화면에만 빈 사각형이 나온다.
            const string hudCharacters = "남은거리시간속도현재정박완료unit/s0123456789.:x "
                                         + "수동조종항로취소됨멀어지고있다"
                                         + "지나경유점개정리자행"
                                         + "예상우회비용추가—·()+";
            Debug.Log(font.TryAddCharacters(hudCharacters, out string missing)
                ? $"[검증] HUD 글자 {hudCharacters.Length}자 전부 렌더 가능 (폰트 {font.name})"
                : $"[검증] 폰트에 없는 글자 있음: '{missing}'");

            float distance = route.Distance;
            Debug.Log($"[검증] 항로 거리 = {distance:F2} unit");

            foreach (float multiplier in SpeedSteps)
            {
                Debug.Log($"[검증] {multiplier:0.#}x 소요 시간 = {distance / (ship.baseSpeed * multiplier):F1}초 " +
                          $"{(Mathf.Approximately(multiplier, SpeedSteps[StartSpeedIndex]) ? "(시작 배속)" : "")}");
            }

            float halfHeight = camera.orthographicSize;
            float halfWidth = halfHeight * 16f / 9f;
            Vector3 center = camera.transform.position;
            Debug.Log($"[검증] 기본 시야(16:9) x {center.x - halfWidth:F1}~{center.x + halfWidth:F1} / " +
                      $"z {center.z - halfHeight:F1}~{center.z + halfHeight:F1}");
            Debug.Log($"[검증] 항구 A {PortAPosition.x},{PortAPosition.z} / 항구 B {PortBPosition.x},{PortBPosition.z} / " +
                      $"지도 경계 ±{MapSize / 2f:F0}");

            // 최대 줌아웃에서는 클램프가 카메라를 지도 중앙으로 모으므로, 시야 반경만 지도 반경과 비교하면 된다.
            float maxHalfHeight = CameraMaxSize;
            float maxHalfWidth = maxHalfHeight * 16f / 9f;
            float mapHalf = MapSize / 2f;
            Debug.Log($"[검증] 최대 줌아웃(size {CameraMaxSize:F0}, 16:9) 시야 반경 좌우 {maxHalfWidth:F0} / " +
                      $"상하 {maxHalfHeight:F0} / 지도 반경 {mapHalf:F0} → 지도 밖 노출: " +
                      $"좌우 {(maxHalfWidth > mapHalf ? "예" : "아니오")} / " +
                      $"상하 {(maxHalfHeight > mapHalf ? "예" : "아니오")}");

            int dashCount = Mathf.CeilToInt(distance / (renderer.dashLength + renderer.gapLength));
            Debug.Log($"[검증] 점선 대시 개수 ≈ {dashCount} (주기 {renderer.dashLength + renderer.gapLength:F1} unit)");

            foreach (TextMeshPro label in UnityEngine.Object.FindObjectsByType<TextMeshPro>(FindObjectsSortMode.None))
            {
                float capHeight = MeasureCapHeight(label);
                label.ForceMeshUpdate();

                // 상자가 글자보다 좁으면 조용히 줄바꿈된다. 축척을 바꿀 때마다 재발할 수 있어 여기서 잡는다.
                int lineCount = label.textInfo.lineCount;
                string wrapState = lineCount > 1 ? $"줄바꿈 발생 ({lineCount}줄)" : "한 줄";
                if (lineCount > 1)
                {
                    Debug.LogError($"[검증] 이름표 '{label.text}'가 {lineCount}줄로 접혔다. 상자 폭을 늘릴 것.");
                }

                Debug.Log($"[검증] 이름표 '{label.text}' 대문자 높이 = {capHeight:F2} unit " +
                          $"(fontSize {label.fontSize:F2}) / 폭 {label.textBounds.size.x:F1} unit / {wrapState}");
            }
        }
    }
}
