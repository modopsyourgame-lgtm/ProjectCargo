using System.Collections.Generic;
using System.Linq;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 전투 무대 씬을 코드로 조립한다. 이 씬의 좌표는 1 unit = 1 m다.
    /// 지도 씬(1 unit = 1 km)과 Additive로 같은 공간에 올라오므로,
    /// 서로 보이지 않게 하는 것은 Combat 레이어와 카메라 culling mask다.
    /// </summary>
    public static class SeaSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Sea.unity";
        public const string SeaLayerName = "Sea";

        private const string MaterialFolder = "Assets/Materials/Combat";
        private const string SpriteFolder = "Assets/UI";
        private const string MeshFolder = "Assets/Meshes";

        // ── 색 (명세 지정) ──────────────────────────────────────────────
        private const string SeaHex = "#0E2A47";
        private const string HullHex = "#6E7377";
        private const string ContainerHexA = "#C25E3A";
        private const string ContainerHexB = "#3A6E8C";

        // ── 화물선 (명세 지정, 단위 m) ──────────────────────────────────
        private const float HullLength = 260f;
        private const float HullWidth = 32f;
        private const float HullHeight = 12f;   // 수면 위 높이

        // ── 컨테이너 스택 ───────────────────────────────────────────────
        // 명세는 "단순 박스"와 색만 정해져 있다. 아래 치수·배열은 ISO 컨테이너(12.2 × 2.44 × 2.59 m)
        // 3단 적재를 기준으로 잡은 임시값이며, 갑판 양옆에 보안관이 설 자리를 남겨 뒀다.
        private const float StackLength = 12.2f;
        private const float StackWidth = 2.44f;
        private const float StackHeight = 7.8f;
        private const int StackColumns = 8;
        private const int StackRows = 12;
        private const float StackGapX = 0.3f;
        private const float StackGapZ = 0.5f;

        // 바다 평면. 보안관 사거리 400 m보다 충분히 넓게 잡은 임시값이다.
        // 바다 평면은 SeaFollow가 배 밑에 붙여 두므로, 필요한 건 "한 화면에 담기는 넓이"뿐이다.
        //
        // 지금 카메라(내려보기 50°)로는 배 기준 뒤 150 m ~ 앞 364 m, 좌우 ±788 m(21:9 기준)면
        // 충분하다 — 1,576 m면 된다.
        //
        // 그런데 항해용 카메라를 24°로 들면 화면 위쪽이 수평선을 넘어서고,
        // 그때부터는 물이 수평선까지 이어진다. 어떤 유한한 평면도 그걸 덮지 못한다.
        // 그래서 거리 안개로 물을 하늘색에 녹여 평면 가장자리를 감추는 쪽으로 간다.
        // 지금 4,000 m를 1,576 m로 줄였다가 카메라를 든 뒤 다시 늘릴 이유가 없어 한 번에 잡는다.
        // ── 폭풍 ────────────────────────────────────────────────────────
        // 통과 거리는 최선 조작(속도 75%, 45도 틀기)으로 90초쯤 걸리도록 잡았다.
        // 전투 한 판이 약 103초이므로 조금 짧다.
        private const float StormCrossingDistance = 382f;

        // 파도가 나갈 방향에서 어긋난 각. 0이면 정면이 곧 최선이라 판단이 없고,
        // 90이면 정면을 보는 순간 전진이 멈춰 선택지가 아니게 된다.
        private const float StormWaveOffset = 60f;

        // 파도 방향이 흔들리는 폭과 주기. 둘이 최대 각속도를 정하고,
        // 그 값이 "어느 속도까지 따라갈 수 있는가"를 가른다.
        private const float StormSwingDegrees = 40f;
        private const float StormSwingSeconds = 186f;

        // 손상률 = (상수 + 속도계수 × 속도²) × 각도배수.
        //
        // 처음에는 파도가 고정된 상태에서 최선 10 / 무개입 19가 되도록 잡았다. 그런데 파도를
        // 흔들자 값이 14.9 / 22.4로 올랐다 — 흔들리는 파도를 쫓느라 타를 계속 쓰고,
        // 타를 쓰면 속도가 70%로 떨어져 더 오래 갇히기 때문이다.
        //
        // 그래서 두 계수를 0.67배 했다. 수리비 $6,000은 부분 우회 비용과 같은 크기여야 한다는
        // 이유로 정한 값이라, 그게 어긋나면 플레이어가 두 시스템을 같은 감각으로 견줄 수 없다.
        // 비율을 건드리지 않고 함께 줄였으므로 최적의 위치와 최적권의 넓이는 그대로다.
        // ── 폭풍 표시 ───────────────────────────────────────────────────
        // 내구도 표시 바로 아래에 붙인다. 둘 다 "지금 배가 어떤 상태인가"라서
        // 시선이 한 곳에 모이는 편이 낫다.
        private static readonly float StormPanelTop =
            HullTopMargin + HullPanelHeight + 14f;

        private const float StormPanelWidth = 280f;
        // 내용이 끝나는 지점까지 재서 잡는다. 방위판 88 + 각도 22 + 손상 22 +
        // 손상 막대 10 + 진행 막대 6 + 사이 여백 = 아래로 176, 여기에 아래 여백 10을 더한다.
        private const float StormPanelHeight = 200f;
        private const float StormDialSize = 88f;
        private const float StormDialRadius = 34f;
        private const float StormMarkerSize = 14f;
        private const float StormBarWidth = 220f;
        private const float StormRateBarHeight = 10f;
        private const float StormProgressBarHeight = 6f;
        private const float StormFontSize = 16f;

        // 날씨는 회청색, 손실은 붉은색, 플레이어가 나아간 몫은 정보색.
        private const string StormCalmHex = "#7A8FA6";
        private const string StormSevereHex = "#C23A3A";
        private const string StormProgressHex = "#A3DAFF";

        private const float StormBaseDamageRate = 0.026532f;
        private const float StormSpeedDamageFactor = 0.00103515f;
        private const float StormSideMultiplier = 3.5f;

        private const float SeaSize = 8000f;

        // ── 수면 ────────────────────────────────────────────────────────
        // 6 m 간격을 지키면서 정점 총량을 1만으로 묶으면 한 변이 100개, 폭 594 m가 된다.
        private const float SurfaceSpan = 594f;
        private const int SurfaceVerticesPerSide = 100;   // 100 × 100 = 10,000 정점
        private const float SurfaceLift = 0.05f;

        private const float WaveAmplitude = 1.5f;
        private const float WaveLength = 60f;
        private const float WaveSpeed = 7f;
        private const float WaveDirection = 20f;

        // ── 빛 (낮) ─────────────────────────────────────────────────────
        // 승인된 값 그대로다. 시간대 곡선의 낮 지점으로 들어간다.
        private static readonly Vector3 SunAngles = new Vector3(50f, -30f, 0f);
        private const float SunIntensity = 1.2f;
        private const string AmbientHex = "#0E141C";

        // 조명을 받은 결과가 #0E2A47로 읽히도록 잡은 albedo. 렌더해서 픽셀로 맞춘 값이다.
        private const string SeaAlbedoHex = "#002547";

        // 8 km 평면의 가장자리를 하늘에 녹인다. ExponentialSquared 기준.
        private const float FogDensity = 0.00035f;

        // ── 조타 (명세 지정) ────────────────────────────────────────────
        private const float MaxSpeed = 8f;
        private const float SecondsToMaxSpeed = 90f;

        // 들이받기를 지우면서 조타의 용도가 갈고리 끊기 하나로 줄었다.
        // 2.0°/초·3초 지연으로는 한 번 끊는 데 9~12초가 걸려 손이 답답했다.
        // 2-3에서 잡은 "무거운 대형선" 감각을 일부 포기한 값이다 — 지금은 조작감이 먼저다.
        private const float MaxTurnRate = 3f;
        private const float RudderTravelSeconds = 2f;
        private const int StartSpeedStage = 4;
        private const float MinTurnRate = 0.3f;
        private static readonly float[] SpeedStages = { 0f, 0.25f, 0.5f, 0.75f, 1f };

        // ── 해적 보트 (명세 지정) ───────────────────────────────────────
        private const string BoatHex = "#3A3F45";
        private const float BoatLength = 8f;
        private const float BoatWidth = 2.5f;
        private const float BoatHeight = 1.5f;
        // 척수를 튜닝 대상으로 올렸으므로 씬에는 최대치를 만들어 두고,
        // 편대가 boatCount만큼만 투입한다. 마커와 표적 링도 최대치에 맞춰 생성된다.
        private const int BoatPoolSize = 12;
        private const int BoatCount = 6;
        private const float BoatSpeed = 15f;
        private const float BoatStandoff = 15f;
        private const int BoatDisableDamage = 22;
        private const float BoatMinSeparation = 12f;

        private const int BoatsPerWave = 2;
        // 20초는 전투가 116초까지 늘어졌다. 목표는 90초 근처다.
        private const float BoatWaveInterval = 15f;
        private const float BoatSpawnDistanceMin = 400f;
        private const float BoatSpawnDistanceMax = 450f;

        // 선미는 순수 추격이라 실효 접근속도가 7 m/s로 떨어진다. 400 m면 65초가 걸려
        // 게이지 단계에 쓸 시간이 남지 않았다.
        private const float BoatSternSpawnDistance = 200f;
        // 현측당 6자리. 간격 40 m로 최소 간격 12 m를 넉넉히 넘는다.
        private static readonly float[] BoatSlotAlong = { 100f, 60f, 20f, -20f, -60f, -100f };

        // 한 파 안에서 두 척을 벌리는 각도. 명세에 없는 임시값이다.
        private const float BoatSpawnSpread = 15f;

        // ── 보안관 (명세 지정) ──────────────────────────────────────────
        private const string GuardHex = "#FFA23A";
        private const float GuardHeight = 1.8f;
        private const float GuardDiameter = 0.5f;
        private const float GuardRange = 400f;
        private const float GuardFireInterval = 1.2f;
        // 명중률 곡선은 균형 탐색으로 다시 잡았다. 원래 값(200 m 100% / 400 m 50%)은
        // 자동 사격만으로 6척을 45초에 전멸시켜, 플레이어가 개입할 여지가 없었다.
        // 지금 값은 원거리 사격이 사실상 견제이고 붙은 뒤에야 확실히 듣는 형태다.
        private const float GuardFullAccuracyRange = 50f;
        private const float GuardAccuracyAtMaxRange = 0.04f;

        // 명세는 "갑판 가장자리, 선수·선미 쪽으로 벌려서"까지다. 아래 좌표는 컨테이너 블록(z ±76)
        // 바깥이면서 현측 난간 안쪽이 되도록 잡은 임시값이다.
        private const float GuardLateralOffset = 15f;
        private const float GuardForeAft = 90f;

        // ── 사격 표현 (명세 지정) ───────────────────────────────────────
        private const string TracerHex = "#FFFFFF";
        private const float TracerWidth = 0.1f;
        // 0.08초는 너무 짧아 사격 자체가 눈에 안 들어왔다.
        private const float TracerDuration = 0.15f;

        // ── 표적 링 (명세 지정) ─────────────────────────────────────────
        private const string RingHex = "#FFFFFF";
        private const float RingAlpha = 0.6f;
        private const float RingMinDiameter = 24f;

        // ── 수동 조준 ───────────────────────────────────────────────────
        // 명세는 "화면 중앙 십자선 + 표적에 굵은 주황 원"까지다. 치수는 임시값이다.
        private const float CrosshairSize = 28f;
        private const float CrosshairThickness = 2f;
        private const float ManualRingDiameter = 44f;

        // 수동은 자동보다 짧다. 화력 차이가 아니라 클릭 조작감 때문이고,
        // 이 값이라야 22발 처리가 13.2초가 되어 게이지 20초와 경주가 된다.
        private const float ManualFireInterval = 0.6f;

        // ── 전투 피드백 (명세에 색·모양이 없어 임시로 잡은 값 포함) ─────
        private const float HealthBarHeight = 4f;
        private const string HealthLostHex = "#C23A3A";
        private const string HealthRemainHex = "#FFFFFF";
        private const float HitMarkerSize = 18f;
        private const float HitMarkerThickness = 3f;
        private const float KillMarkerSize = 34f;
        private const float KillMarkerThickness = 4f;
        private const float HitDuration = 0.15f;
        private const float KillDuration = 0.3f;
        private const float FlashDuration = 0.1f;
        private const float BannerFontSize = 16f;
        private const float BannerWidth = 280f;
        private const float BannerRowHeight = 22f;
        private const float BannerMargin = 16f;
        private const float HookMarkerSize = 20f;

        // 게이지와 보안관 표시는 화면 좌표다. 카메라가 300 m 밖이라
        // 월드 크기로는 각각 10 px, 3 px이 되어 읽을 수 없었다.
        private const float ScreenGaugeWidth = 80f;
        private const float ScreenGaugeHeight = 8f;
        private const float DefenderLabelFontSize = 12f;
        private const float GuardDotSize = 8f;

        // ── 승선 게이지 (명세 지정) ─────────────────────────────────────
        private const int MaxHooks = 4;
        private const float HookRingDiameter = 3f;
        private const float GaugeWidth = 4f;
        private const float GaugeHeight = 0.6f;
        private const float GaugeAboveHook = 3f;
        private const string GaugeFillHex = "#C23A3A";
        private const float HookDelay = 5f;
        private const float GaugeFillPerSecond = 5f;
        private const float GaugeSuppressPerGuard = 4f;
        private const int MaxGuardsPerHook = 2;
        private const float GuardMoveSpeed = 5f;

        // ── 격퇴 조건 (명세 지정) ───────────────────────────────────────
        private const float RoutWindow = 20f;
        private const float RoutFraction = 0.5f;

        // 마지막 보트가 결판난 뒤 이만큼 두고 끝낸다. 즉시 암전되면 뚝 끊긴다.
        private const float CombatEndDelay = 2f;
        // 카메라가 선체 좌우 177 m를 담으므로 250 m면 이미 화면 밖이다.
        // 700 m로 두면 결판난 보트가 멀어지는 데만 47초가 걸려 전투가 늘어졌다.
        private const float BoatLeaveDistance = 250f;

        // ── 밀착 ────────────────────────────────────────────────────────
        private const float RudderSpeedFactor = 0.7f;
        private const float BoatAlongsideCorrection = 1f;
        private const float BoatDetachDistance = 25f;

        // ── 화물선 내구도 표시 ──────────────────────────────────────────
        // 4단계에서 켰다. 선체가 계약 단위 자원이 되어 폭풍과 전투 손상이 함께 쌓이고,
        // 그 값이 정박 때 수리비로 청구된다 — 이제 변하는 숫자다.
        // ShipHud 묶음 안에 있어 지도를 펴면 함께 숨는다.
        private const bool ShowHullIndicator = true;
        private const float MaxHullIntegrity = 100f;
        private const float HullTopMargin = 28f;
        private const float HullPanelWidth = 320f;
        private const float HullPanelHeight = 52f;
        private const float HullFontSize = 40f;
        private const float HullDeltaFontSize = 28f;
        private const float HullDeltaGap = 16f;
        private const float HullFlashSeconds = 0.25f;
        private const float HullPunchScale = 1.15f;
        private const float HullDeltaFadeSeconds = 0.8f;
        private const float HullDeltaRise = 24f;

        // 마커가 이 표시 위로 올라오지 않게 비워 둘 높이. 표시를 끄면 비울 이유도 없다.
        private const float HudTopReserve =
            ShowHullIndicator ? HullTopMargin + HullPanelHeight + 16f : 0f;

        // 이 아래로 떨어지면 화면에서 경고한다.
        private const float HullWarnThreshold = 20f;
        private const string HullWarnHex = "#C23A3A";
        private const float HullWarnBlinkSeconds = 0.8f;
        private const float HullWarnMinAlpha = 0.35f;

        // ── 갈고리 ──────────────────────────────────────────────────────
        // 줄에 길이가 있어야 반대로 틀어 뜯어내는 수가 생긴다.
        // 25 m면 최대 타각으로 약 9.4초. 게이지 20초 대비 여유가 있어 "끊겼나"를 확인할 틈이 남는다.
        private const float HookMaxDistance = 25f;
        private const int HookGiveUpAttempts = 3;
        private const float TornOffNoticeSeconds = 1.6f;
        private const string TornOffHex = "#A3DAFF";

        // 끊기까지 9초 남짓 걸린다. 그동안 진행이 보여야 조타를 계속 걸 이유가 생긴다.
        // 0 m에서 비고 한계 거리에서 가득 찬다 — 가득 차는 순간이 끊기는 순간이다.
        private const float DistanceBarWidth = 80f;
        private const float DistanceBarHeight = 4f;
        private const float DistanceBarGap = 6f;

        // ── 화면 밖 적 마커 (명세 지정 색) ──────────────────────────────
        private const string MarkerHex = "#C23A3A";

        // 명세는 크기·투명도를 고정하라는 것까지다. 실제 치수는 임시값이다.
        private const float MarkerWidth = 22f;
        private const float MarkerHeight = 18f;
        private const float MarkerEdgeMargin = 28f;

        // ── 조타 표시 ───────────────────────────────────────────────────
        private const string FontAssetPath = "Assets/Fonts/NanumGothic SDF.asset";
        private const float TrackWidth = 400f;
        private const float TrackHeight = 12f;
        private const float TargetMarkWidth = 3f;
        private const float TargetMarkHeight = 20f;
        private const float HudBottomMargin = 40f;

        private const string HudCurrentHex = "#F2F2F2";   // 현재 타각 막대·눈금·글자
        private const string HudTargetHex = "#FFA23A";    // 목표 타각 세로선

        // 명세에 없는 값. 막대 오른쪽에 붙인 간격과 글자 크기다.
        private const float HudTextGap = 24f;
        private const float HudFontSize = 16f;

        // ── 3인칭 카메라 ────────────────────────────────────────────────
        // 기준점은 선체 중심(0,0,0).
        // 조건: 선체 260 m가 화면 세로의 60% 이상 / 선체 좌우 수면 각 80 m 이상 / 선미 뒤 여백 30 m 이내.
        // 세 번째 조건이 카메라를 선미 쪽으로 당기고, 그 덕에 배가 커진다.
        // 결과: 세로 점유 67.1% / 선미 좌우 수면 177.5 m / 선미 뒤 여백 19.7 m
        private const float CameraSternOffset = 0f;
        private const float CameraDistanceBehind = 185f;
        private const float CameraHeight = 200f;
        private const float CameraPitch = 50f;

        // 명세에 없는 값들. 수평선 위로는 배경색이 보인다.
        private const float CameraFieldOfView = 60f;
        private const float CameraNearClip = 0.3f;
        private const float CameraFarClip = 5000f;
        private const string SkyHex = "#081A2E";

        [MenuItem("Tools/Voyage/Rebuild Combat Scene")]
        public static void BuildCombatScene()
        {
            int combatLayer = VoyageAssetFactory.EnsureLayer(SeaLayerName);
            if (combatLayer < 0)
            {
                return;
            }

            VoyageAssetFactory.EnsureFolder(MaterialFolder);

            // 바다만 Unlit이면 배와 라이팅이 어긋난다. 정점을 출렁이게 해도 단색이라 보이지도 않는다.
            Material sea = VoyageAssetFactory.CreateLit(MaterialFolder, "CombatSea", SeaHex);
            Material hull = VoyageAssetFactory.CreateLit(MaterialFolder, "Hull", HullHex);
            Material containerA = VoyageAssetFactory.CreateLit(MaterialFolder, "ContainerA", ContainerHexA);
            Material containerB = VoyageAssetFactory.CreateLit(MaterialFolder, "ContainerB", ContainerHexB);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var root = new GameObject("CombatStage");
            GameObject seaObject = CreateSea(root.transform, sea);
            GameObject surfaceObject = CreateSeaSurface(root.transform, sea);
            Light sun = CreateSun(root.transform);
            GameObject ship = CreateCargoShip(root.transform, hull, containerA, containerB);
            CombatCameraRig rig = CreateCamera(root.transform, ship.transform, combatLayer);

            CombatShipController helm = ship.AddComponent<CombatShipController>();
            helm.maxSpeed = MaxSpeed;
            helm.secondsToMaxSpeed = SecondsToMaxSpeed;
            helm.speedStages = SpeedStages;
            helm.startStage = StartSpeedStage;
            helm.maxTurnRate = MaxTurnRate;
            helm.rudderTravelSeconds = RudderTravelSeconds;
            helm.minTurnRate = MinTurnRate;
            helm.fullRudderSpeedFactor = RudderSpeedFactor;
            helm.maxHullIntegrity = MaxHullIntegrity;

            seaObject.AddComponent<SeaFollow>().target = ship.transform;
            surfaceObject.GetComponent<SeaSurface>().target = ship.transform;

            // 조명·안개·수면·하늘을 한 곡선에서 뽑는다. 지금은 낮에 고정이고,
            // 시간대 단계에서 time을 항로 진행도에 물리면 곡선이 그대로 이어진다.
            TimeOfDay timeOfDay = root.AddComponent<TimeOfDay>();
            timeOfDay.sun = sun;
            timeOfDay.seaCamera = rig.GetComponent<Camera>();
            timeOfDay.seaRenderers = new[]
            {
                seaObject.GetComponent<Renderer>(),
                surfaceObject.GetComponent<Renderer>(),
            };
            timeOfDay.day.sunAngles = SunAngles;
            timeOfDay.day.sunIntensity = SunIntensity;
            timeOfDay.day.skyColor = VoyageAssetFactory.ParseColor(SkyHex);
            timeOfDay.day.seaColor = VoyageAssetFactory.ParseColor(SeaAlbedoHex);
            timeOfDay.day.ambientColor = VoyageAssetFactory.ParseColor(AmbientHex);
            timeOfDay.day.fogDensity = FogDensity;
            timeOfDay.day.reflectionIntensity = 0f;
            timeOfDay.time = 0f;
            timeOfDay.Apply();

            Material boatMaterial = VoyageAssetFactory.CreateLit(MaterialFolder, "PirateBoat", BoatHex);
            PirateSquad squad = CreatePirateSquad(root.transform, helm, boatMaterial);
            SecurityTeam team = CreateSecurityTeam(ship.transform, squad, rig.GetComponent<Camera>());
            BoardingSystem boarding = CreateBoardingSystem(
                ship.transform, helm, squad, team, rig.GetComponent<Camera>());

            CombatResolution resolution = boarding.gameObject.AddComponent<CombatResolution>();
            resolution.squad = squad;
            resolution.boarding = boarding;
            resolution.ship = helm;
            resolution.routWindow = RoutWindow;
            resolution.routFraction = RoutFraction;
            resolution.endDelay = CombatEndDelay;
            CreateHelmIndicator(root.transform, helm, squad, rig.GetComponent<Camera>(), boarding,
                out GameObject shipHud, out GameObject combatHud, out GameObject stormHud);

            // 무대는 항해 내내 떠 있고 전투 계통만 켜고 끈다.
            // 컴포넌트를 꺼 두면 Start도 안 돌아서, 보트가 출항과 함께 나타나는 일이 없다.
            SeaStage stage = root.AddComponent<SeaStage>();
            stage.helm = helm;
            stage.squad = squad;
            stage.team = team;
            stage.boarding = boarding;
            stage.resolution = resolution;
            stage.aiming = Object.FindFirstObjectByType<ManualAiming>();
            stage.combatHud = combatHud;
            stage.shipHud = shipHud;

            // 폭풍은 전투와 같은 자리에서 켜고 꺼진다. 보트 대신 파도가 상대다.
            StormRun storm = root.AddComponent<StormRun>();
            storm.helm = helm;
            storm.crossingDistance = StormCrossingDistance;
            storm.waveOffsetDegrees = StormWaveOffset;
            storm.swingDegrees = StormSwingDegrees;
            storm.swingSeconds = StormSwingSeconds;
            storm.baseDamageRate = StormBaseDamageRate;
            storm.speedDamageFactor = StormSpeedDamageFactor;
            storm.sideMultiplier = StormSideMultiplier;
            storm.enabled = false;
            stage.storm = storm;
            stage.stormHud = stormHud;
            stormHud.GetComponent<StormIndicator>().storm = storm;
            stormHud.SetActive(false);

            squad.enabled = false;
            team.enabled = false;
            boarding.enabled = false;
            resolution.enabled = false;
            if (stage.aiming != null) { stage.aiming.enabled = false; }

            VoyageAssetFactory.SetLayerRecursively(root, combatLayer);

            // 빌드 중 검증이 첫 파를 스폰해 둔다. 그대로 저장하면 출항하자마자
            // 보트 두 척이 바다에 떠 있게 된다 — 저장 직전에 전부 재운다.
            foreach (PirateBoat boat in squad.boats)
            {
                if (boat != null)
                {
                    boat.gameObject.SetActive(false);
                }
            }

            // 전투 UI도 같은 이유로 재운다. Awake의 ApplyMode가 어차피 꺼 주지만,
            // 켜진 채로 저장하면 씬을 열어 봤을 때 화면이 실제와 달라 판단을 흐린다.
            combatHud.SetActive(false);

            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterInBuildSettings();
            AssetDatabase.SaveAssets();

            VerifyStage(ship, combatLayer);
            Verify(ship, combatLayer, rig);
        }

        private static GameObject CreateSea(Transform parent, Material material)
        {
            var sea = GameObject.CreatePrimitive(PrimitiveType.Plane);
            sea.name = "Sea";
            sea.transform.SetParent(parent, false);
            sea.transform.localScale = new Vector3(SeaSize / 10f, 1f, SeaSize / 10f);
            sea.GetComponent<MeshRenderer>().sharedMaterial = material;
            Object.DestroyImmediate(sea.GetComponent<MeshCollider>());
            return sea;
        }

        /// <summary>
        /// 배 주위의 출렁이는 격자. 평평한 바다 평면 바로 위에 겹쳐 깐다.
        ///
        /// 두 겹인 이유는 정점 비용 때문이다. 8 km를 6 m 간격으로 채우면 176만 정점이 되는데,
        /// 셰이더 없이 CPU로 출렁이는 구조라 그건 감당할 수 없다.
        /// 멀리 있는 물은 화면에서 몇 픽셀이라 평평해도 모르고, 경계는 거리 안개가 덮는다.
        /// </summary>
        private static GameObject CreateSeaSurface(Transform parent, Material material)
        {
            var surface = new GameObject("SeaSurface");
            surface.transform.SetParent(parent, false);

            // 평면과 같은 높이면 z-fighting이 난다. 파고보다 낮게 살짝 띄운다.
            surface.transform.localPosition = new Vector3(0f, SurfaceLift, 0f);
            surface.AddComponent<MeshFilter>();

            MeshRenderer renderer = surface.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            SeaSurface waves = surface.AddComponent<SeaSurface>();
            waves.span = SurfaceSpan;
            waves.verticesPerSide = SurfaceVerticesPerSide;
            waves.amplitude = WaveAmplitude;
            waves.wavelength = WaveLength;
            waves.speed = WaveSpeed;
            waves.direction = WaveDirection;
            waves.Build();

            return surface;
        }

        /// <summary>
        /// 선체와 컨테이너에 Lit 머티리얼을 쓰므로 방향광이 필요하다.
        /// 각도는 명세에 없어 임시로 잡았다.
        /// </summary>
        private static Light CreateSun(Transform parent)
        {
            var sunObject = new GameObject("Sun");
            sunObject.transform.SetParent(parent, false);
            sunObject.transform.rotation = Quaternion.Euler(SunAngles);

            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = SunIntensity;
            sun.shadows = LightShadows.Soft;
            return sun;
        }

        /// <summary>선수는 +Z를 향한다. 지도 씬의 배 아이콘과 방향 규칙을 맞춘 것이다.</summary>
        private static GameObject CreateCargoShip(
            Transform parent, Material hull, Material containerA, Material containerB)
        {
            var ship = new GameObject("CargoShip");
            ship.transform.SetParent(parent, false);

            // 흘수선이 y=0이 되도록 선체를 물 위로만 올린다.
            VoyageAssetFactory.CreateBox(
                "Hull",
                new Vector3(HullWidth, HullHeight, HullLength),
                new Vector3(0f, HullHeight * 0.5f, 0f),
                hull,
                ship.transform);

            var stacks = new GameObject("ContainerStacks");
            stacks.transform.SetParent(ship.transform, false);

            float pitchX = StackWidth + StackGapX;
            float pitchZ = StackLength + StackGapZ;
            float originX = -(StackColumns - 1) * pitchX * 0.5f;
            float originZ = -(StackRows - 1) * pitchZ * 0.5f;

            for (int column = 0; column < StackColumns; column++)
            {
                for (int row = 0; row < StackRows; row++)
                {
                    Material material = (column + row) % 2 == 0 ? containerA : containerB;
                    VoyageAssetFactory.CreateBox(
                        $"Stack_{column}_{row}",
                        new Vector3(StackWidth, StackHeight, StackLength),
                        new Vector3(
                            originX + column * pitchX,
                            HullHeight + StackHeight * 0.5f,
                            originZ + row * pitchZ),
                        material,
                        stacks.transform);
                }
            }

            return ship;
        }

        /// <summary>
        /// 3인칭 카메라. culling mask를 Combat 레이어로만 좁혀, 같은 좌표에 겹쳐 있는
        /// 지도 오브젝트(4191 unit짜리 평면 등)가 화면에 들어오지 않게 한다.
        /// </summary>
        private static CombatCameraRig CreateCamera(Transform parent, Transform ship, int combatLayer)
        {
            var cameraObject = new GameObject("CombatCamera");
            cameraObject.transform.SetParent(parent, false);

            Camera camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = false;
            camera.fieldOfView = CameraFieldOfView;
            camera.nearClipPlane = CameraNearClip;
            camera.farClipPlane = CameraFarClip;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = VoyageAssetFactory.ParseColor(SkyHex);
            camera.cullingMask = 1 << combatLayer;

            CombatCameraRig rig = cameraObject.AddComponent<CombatCameraRig>();
            rig.target = ship;
            rig.sternOffset = CameraSternOffset;
            rig.distanceBehind = CameraDistanceBehind;
            rig.height = CameraHeight;
            rig.pitch = CameraPitch;
            rig.Apply();

            return rig;
        }

        /// <summary>
        /// 타각·속도 표시. 화면 하단 중앙에 가로 막대를 두고, 목표와 현재를 겹쳐 보여준다.
        /// 전투 씬에 두므로 전투가 끝나 씬이 내려가면 같이 사라진다.
        /// </summary>
        /// <summary>
        /// 보트를 미리 만들어 두고 편대에 넘긴다. 런타임 생성 대신 정적으로 두면
        /// 씬 뷰에서도 보이고 재생 없이 검증을 돌릴 수 있다.
        /// </summary>
        private static PirateSquad CreatePirateSquad(Transform parent, CombatShipController ship, Material material)
        {
            var squadObject = new GameObject("PirateSquad");
            squadObject.transform.SetParent(parent, false);

            PirateSquad squad = squadObject.AddComponent<PirateSquad>();
            squad.ship = ship;
            squad.boatCount = BoatCount;
            squad.boatsPerWave = BoatsPerWave;
            squad.waveInterval = BoatWaveInterval;
            squad.spawnDistanceMin = BoatSpawnDistanceMin;
            squad.spawnDistanceMax = BoatSpawnDistanceMax;
            squad.sternSpawnDistance = BoatSternSpawnDistance;
            squad.spawnSpread = BoatSpawnSpread;
            squad.slotLateralOffset = HullWidth * 0.5f + BoatStandoff;
            squad.slotAlong = BoatSlotAlong;
            squad.slotHeight = BoatHeight * 0.5f;
            squad.minSeparation = BoatMinSeparation;
            squad.hullHalfLength = HullLength * 0.5f;
            squad.hullHalfWidth = HullWidth * 0.5f;
            squad.boats.Clear();

            for (int i = 0; i < BoatPoolSize; i++)
            {
                GameObject boatObject = VoyageAssetFactory.CreateBox(
                    $"Boat_{i}",
                    new Vector3(BoatWidth, BoatHeight, BoatLength),
                    Vector3.zero,
                    material,
                    squadObject.transform);

                PirateBoat boat = boatObject.AddComponent<PirateBoat>();
                boat.targetShip = ship;
                boat.speed = BoatSpeed;
                boat.disableDamage = BoatDisableDamage;
                boat.minSeparation = BoatMinSeparation;
                boat.alongsideCorrectionSpeed = BoatAlongsideCorrection;
                boat.detachDistance = BoatDetachDistance;
                boat.leaveDistance = BoatLeaveDistance;

                HitFlash flash = boatObject.AddComponent<HitFlash>();
                flash.target = boatObject.GetComponent<Renderer>();
                flash.duration = FlashDuration;
                flash.baseColor = VoyageAssetFactory.ParseColor(BoatHex);
                squad.boats.Add(boat);
            }

            squad.Spawn();
            return squad;
        }

        /// <summary>
        /// 보안관 넷. 배에 붙여야 선회할 때 같이 돌고 갑판 위 자리가 유지된다.
        /// 좌현·우현에 둘씩, 컨테이너 블록 바깥으로 선수·선미 쪽에 벌려 세운다.
        /// </summary>
        /// <summary>
        /// 갈고리 넷을 미리 만들어 두고 필요할 때 켠다. 개수가 곧 동시 최대치다.
        /// 링과 게이지는 수면과 나란한 평면으로 둔다 — 카메라가 50도 위에서 내려다보므로 읽힌다.
        /// </summary>
        private static BoardingSystem CreateBoardingSystem(
            Transform ship, CombatShipController helm, PirateSquad squad, SecurityTeam team, Camera camera)
        {
            Material ringMaterial = VoyageAssetFactory.CreateUnlit(MaterialFolder, "HookRing", GuardHex);
            Material trackMaterial = VoyageAssetFactory.CreateUnlit(MaterialFolder, "GaugeTrack", "#000000", 0.5f);
            Material fillMaterial = VoyageAssetFactory.CreateUnlit(MaterialFolder, "GaugeFill", GaugeFillHex);

            Mesh ringMesh = VoyageAssetFactory.SaveMesh(
                VoyageMeshFactory.CreateRing(HookRingDiameter, 0.4f), MeshFolder, "HookRing");

            var systemObject = new GameObject("BoardingSystem");
            systemObject.transform.SetParent(ship, false);

            BoardingSystem system = systemObject.AddComponent<BoardingSystem>();
            system.ship = helm;
            system.squad = squad;
            system.team = team;
            system.hookDelay = HookDelay;
            system.fillPerSecond = GaugeFillPerSecond;
            system.suppressPerGuard = GaugeSuppressPerGuard;
            system.maxGuardsPerHook = MaxGuardsPerHook;
            system.hookMaxDistance = HookMaxDistance;
            system.hookGiveUpAttempts = HookGiveUpAttempts;
            system.defendLateralOffset = GuardLateralOffset;
            system.deckHeight = HullHeight + GuardHeight * 0.5f;
            system.hooks.Clear();

            var fillScale = new Vector3(GaugeWidth, 1f, GaugeHeight);

            for (int i = 0; i < MaxHooks; i++)
            {
                var hookObject = new GameObject($"Hook_{i}");
                hookObject.transform.SetParent(systemObject.transform, false);

                var ring = new GameObject("Ring");
                ring.transform.SetParent(hookObject.transform, false);
                ring.AddComponent<MeshFilter>().sharedMesh = ringMesh;
                ring.AddComponent<MeshRenderer>().sharedMaterial = ringMaterial;

                BoardingHook hook = hookObject.AddComponent<BoardingHook>();
                hook.Detach();

                system.hooks.Add(hook);
            }

            return system;
        }

        /// <summary>대문자 높이를 목표치에 맞춘다. 폰트마다 비율이 달라 실측이 안전하다.</summary>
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

        /// <summary>이름 순서대로 형제 순번을 다시 매긴다. UI는 뒤에 있는 것이 위에 그려진다.</summary>
        /// <summary>
        /// 화면 전체를 덮는 빈 묶음. 자식들이 자기 앵커로 자리를 잡으므로
        /// 부모는 화면과 같은 크기여야 위치가 달라지지 않는다.
        /// </summary>
        private static GameObject CreateFullRect(Transform parent, string name)
        {
            var holder = new GameObject(name, typeof(RectTransform));
            holder.transform.SetParent(parent, false);

            var rect = (RectTransform)holder.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            return holder;
        }

        private static void Order(GameObject canvasObject, params string[] names)
        {
            foreach (string name in names)
            {
                Transform child = canvasObject.transform.Find(name);
                if (child != null)
                {
                    child.SetAsLastSibling();
                }
            }
        }

        /// <summary>갈고리 지점 위에 뜨는 화면 좌표 게이지.</summary>
        private static void CreateHookGauges(GameObject canvasObject, BoardingSystem boarding, Camera camera)
        {
            var holder = new GameObject("HookGauges", typeof(RectTransform));
            holder.transform.SetParent(canvasObject.transform, false);

            var holderRect = (RectTransform)holder.transform;
            holderRect.anchorMin = Vector2.zero;
            holderRect.anchorMax = Vector2.one;
            holderRect.offsetMin = Vector2.zero;
            holderRect.offsetMax = Vector2.zero;

            TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);

            HookGaugeIndicator indicator = canvasObject.AddComponent<HookGaugeIndicator>();
            indicator.targetCamera = camera;
            indicator.boarding = boarding;
            indicator.area = holderRect;
            indicator.lowColor = VoyageAssetFactory.ParseColor(GuardHex);
            indicator.dangerColor = VoyageAssetFactory.ParseColor(GaugeFillHex);
            indicator.gauges.Clear();

            for (int i = 0; i < boarding.hooks.Count; i++)
            {
                RectTransform root = CreateUiImage(holder.transform, $"Gauge_{i}",
                    new Vector2(ScreenGaugeWidth, ScreenGaugeHeight), new Color(0f, 0f, 0f, 0.5f));
                root.anchorMin = new Vector2(0.5f, 0.5f);
                root.anchorMax = new Vector2(0.5f, 0.5f);
                root.pivot = new Vector2(0.5f, 0.5f);

                RectTransform fill = CreateUiImage(root, "Fill",
                    new Vector2(0f, ScreenGaugeHeight), VoyageAssetFactory.ParseColor(GuardHex));
                fill.anchorMin = new Vector2(0.5f, 0.5f);
                fill.anchorMax = new Vector2(0.5f, 0.5f);
                fill.pivot = new Vector2(0.5f, 0.5f);

                var labelObject = new GameObject("Defenders", typeof(RectTransform));
                labelObject.transform.SetParent(root, false);
                var labelRect = (RectTransform)labelObject.transform;
                labelRect.anchorMin = new Vector2(1f, 0.5f);
                labelRect.anchorMax = new Vector2(1f, 0.5f);
                labelRect.pivot = new Vector2(0f, 0.5f);
                labelRect.sizeDelta = new Vector2(24f, 16f);
                labelRect.anchoredPosition = new Vector2(6f, 0f);

                var label = labelObject.AddComponent<TextMeshProUGUI>();
                label.font = font;
                label.fontSize = DefenderLabelFontSize;
                label.color = VoyageAssetFactory.ParseColor(HudCurrentHex);
                label.alignment = TextAlignmentOptions.Left;
                label.text = "-";

                root.gameObject.SetActive(false);
                indicator.gauges.Add(new HookGaugeIndicator.Gauge
                {
                    root = root,
                    fill = fill,
                    fillImage = fill.GetComponent<Image>(),
                    defenderLabel = label,
                    width = ScreenGaugeWidth,
                    height = ScreenGaugeHeight,
                });
            }
        }

        /// <summary>보안관 머리 위 8 px 점. 색이 곧 상태다.</summary>
        private static void CreateGuardDots(GameObject canvasObject, SecurityTeam team, Camera camera)
        {
            var holder = new GameObject("GuardDots", typeof(RectTransform));
            holder.transform.SetParent(canvasObject.transform, false);

            var holderRect = (RectTransform)holder.transform;
            holderRect.anchorMin = Vector2.zero;
            holderRect.anchorMax = Vector2.one;
            holderRect.offsetMin = Vector2.zero;
            holderRect.offsetMax = Vector2.zero;

            Sprite disc = VoyageAssetFactory.CreateRingSprite(
                SpriteFolder, "GuardDot", 64, GuardDotSize, GuardDotSize, 0.5f, 1f);

            GuardStatusIndicator indicator = canvasObject.AddComponent<GuardStatusIndicator>();
            indicator.targetCamera = camera;
            indicator.team = team;
            indicator.area = holderRect;
            indicator.dots.Clear();

            for (int i = 0; i < team.guards.Count; i++)
            {
                RectTransform dot = CreateUiImage(holder.transform, $"GuardDot_{i}",
                    Vector2.one * GuardDotSize, Color.white);
                dot.anchorMin = new Vector2(0.5f, 0.5f);
                dot.anchorMax = new Vector2(0.5f, 0.5f);
                dot.pivot = new Vector2(0.5f, 0.5f);

                Image image = dot.GetComponent<Image>();
                image.sprite = disc;
                indicator.dots.Add(image);
            }
        }

        private static SecurityTeam CreateSecurityTeam(Transform ship, PirateSquad squad, Camera camera)
        {
            Material guardMaterial = VoyageAssetFactory.CreateLit(MaterialFolder, "Guard", GuardHex);
            Material tracerMaterial = VoyageAssetFactory.CreateUnlit(MaterialFolder, "Tracer", TracerHex);

            var teamObject = new GameObject("SecurityTeam");
            teamObject.transform.SetParent(ship, false);

            SecurityTeam team = teamObject.AddComponent<SecurityTeam>();
            team.pirates = squad;
            team.guards.Clear();

            (string name, float x, float z)[] posts =
            {
                ("PortFore", -GuardLateralOffset, GuardForeAft),
                ("PortAft", -GuardLateralOffset, -GuardForeAft),
                ("StarboardFore", GuardLateralOffset, GuardForeAft),
                ("StarboardAft", GuardLateralOffset, -GuardForeAft),
            };

            foreach ((string name, float x, float z) in posts)
            {
                var guardObject = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                guardObject.name = $"Guard_{name}";
                guardObject.transform.SetParent(teamObject.transform, false);

                // 기본 캡슐은 높이 2, 지름 1이라 명세 치수에 맞춰 줄인다.
                guardObject.transform.localScale =
                    new Vector3(GuardDiameter, GuardHeight * 0.5f, GuardDiameter);
                guardObject.transform.localPosition =
                    new Vector3(x, HullHeight + GuardHeight * 0.5f, z);
                guardObject.GetComponent<MeshRenderer>().sharedMaterial = guardMaterial;
                Object.DestroyImmediate(guardObject.GetComponent<CapsuleCollider>());

                SecurityGuard guard = guardObject.AddComponent<SecurityGuard>();
                guard.range = GuardRange;
                guard.fireInterval = GuardFireInterval;
                guard.fullAccuracyRange = GuardFullAccuracyRange;
                guard.accuracyAtMaxRange = GuardAccuracyAtMaxRange;
                guard.ship = ship;
                guard.restrictToOwnSide = true;
                guard.sideSign = Mathf.Sign(x);
                guard.isAft = z < 0f;
                guard.sternCoverageZ = -HullLength * 0.5f;
                guard.tracer = CreateTracer(guardObject.transform, tracerMaterial);
                guard.moveSpeed = GuardMoveSpeed;
                guard.postLocal = guardObject.transform.localPosition;

                team.guards.Add(guard);
            }

            return team;
        }

        private static Tracer CreateTracer(Transform parent, Material material)
        {
            var tracerObject = new GameObject("Tracer");
            tracerObject.transform.SetParent(parent, false);

            LineRenderer line = tracerObject.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.widthMultiplier = TracerWidth;
            line.positionCount = 2;
            line.useWorldSpace = true;
            line.enabled = false;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;

            Tracer tracer = tracerObject.AddComponent<Tracer>();
            tracer.line = line;
            tracer.duration = TracerDuration;
            return tracer;
        }

        /// <summary>
        /// 바다 무대의 화면 표시를 만든다. 두 묶음으로 나눠 돌려준다.
        ///
        /// shipHud   — 타각 막대·속도·내구도. 3인칭에서 배 상태를 읽는 것들이다.
        ///             지도를 펴면 숨긴다(하단 항로 문구와 겹친다).
        /// combatHud — 표적 링·게이지·배너·조준선. 항해 중에는 통째로 끈다.
        ///
        /// 묶음으로 나누지 않으면 끄고 켜는 쪽이 개별 오브젝트를 이름으로 찾아야 하고,
        /// 새 표시를 추가할 때마다 그 목록을 같이 고쳐야 한다 — 빠뜨리면 조용히 남는다.
        /// </summary>
        private static void CreateHelmIndicator(
            Transform parent, CombatShipController helm, PirateSquad squad, Camera camera,
            BoardingSystem boarding, out GameObject shipHud, out GameObject combatHud,
            out GameObject stormHud)
        {
            shipHud = null;
            combatHud = null;
            stormHud = null;

            TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
            if (font == null)
            {
                Debug.LogError($"폰트 에셋을 찾지 못했다: {FontAssetPath}");
                return;
            }

            var canvasObject = new GameObject("CombatHud");
            canvasObject.transform.SetParent(parent, false);
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            shipHud = CreateFullRect(canvasObject.transform, "ShipHud");
            combatHud = CreateFullRect(canvasObject.transform, "CombatOnly");

            // 트랙: 화면 하단 중앙에서 40 px 띄운다.
            var track = CreateUiImage(shipHud.transform, "RudderTrack",
                new Vector2(TrackWidth, TrackHeight), new Color(0f, 0f, 0f, 0.5f));
            track.anchorMin = new Vector2(0.5f, 0f);
            track.anchorMax = new Vector2(0.5f, 0f);
            track.pivot = new Vector2(0.5f, 0f);
            track.anchoredPosition = new Vector2(0f, HudBottomMargin);

            // 현재 타각: 트랙 중앙에서 좌우로 자란다.
            var fill = CreateUiImage(track, "RudderFill",
                new Vector2(0f, TrackHeight), VoyageAssetFactory.ParseColor(HudCurrentHex));
            CenterInParent(fill);

            var centerTick = CreateUiImage(track, "CenterTick",
                new Vector2(1f, TrackHeight), VoyageAssetFactory.ParseColor(HudCurrentHex));
            CenterInParent(centerTick);

            // 목표 타각: 입력하면 즉시 여기로 튄다. 흰 막대와의 간격이 지연이다.
            var targetMark = CreateUiImage(track, "RudderTarget",
                new Vector2(TargetMarkWidth, TargetMarkHeight), VoyageAssetFactory.ParseColor(HudTargetHex));
            CenterInParent(targetMark);

            var textObject = new GameObject("SpeedText", typeof(RectTransform));
            textObject.transform.SetParent(track, false);
            var textRect = (RectTransform)textObject.transform;
            textRect.anchorMin = new Vector2(1f, 0.5f);
            textRect.anchorMax = new Vector2(1f, 0.5f);
            textRect.pivot = new Vector2(0f, 0.5f);
            textRect.sizeDelta = new Vector2(260f, 24f);
            textRect.anchoredPosition = new Vector2(HudTextGap, 0f);

            var speedText = textObject.AddComponent<TextMeshProUGUI>();
            speedText.font = font;
            speedText.fontSize = HudFontSize;
            speedText.color = VoyageAssetFactory.ParseColor(HudCurrentHex);
            speedText.alignment = TextAlignmentOptions.Left;
            speedText.text = "■■■■  8.0 / 8.0 m/s";

            CombatHelmIndicator indicator = canvasObject.AddComponent<CombatHelmIndicator>();
            indicator.helm = helm;
            indicator.rudderFill = fill;
            indicator.rudderTargetMark = targetMark;
            indicator.trackHalfWidth = TrackWidth * 0.5f;
            indicator.fillHeight = TrackHeight;
            indicator.speedText = speedText;

            indicator.speedBoxes = SpeedStages.Length - 1;

            CreateHullIndicator(shipHud, helm, font);
            stormHud = CreateStormHud(canvasObject, font);

            CreateOffscreenMarkers(combatHud, squad, camera);
            CreateManualAiming(combatHud, squad, camera, helm);
            CreateBoardingAlert(combatHud, boarding, camera);
            CreateHookGauges(combatHud, boarding, camera);
            CreateGuardDots(combatHud, boarding.team, camera);
            CreateTargetRings(combatHud, squad, camera, boarding);

            // 겹칠 때의 순서. 뒤로 보낼수록 위에 그려진다.
            // 보안관 점 < 보트 링·체력바·거리 바 < 배너 < 게이지 < 십자선
            Order(combatHud, "GuardDots", "TargetRings", "BoardingAlert", "HookGauges", "ManualAim");
            VerifyIndicatorGlyphs(font);
        }

        /// <summary>
        /// 폭풍 표시. 파도 방향·각도·손상률·남은 구간을 한 묶음으로 상단 중앙에 둔다.
        ///
        /// 손상률이 이 묶음의 핵심이다. 최적권이 다섯 칸인데 지금 어디에 있는지 모르면
        /// 고를 수가 없다 — 조작을 바꾼 순간 값과 색이 움직여야 더듬어 찾을 수 있다.
        /// </summary>
        private static GameObject CreateStormHud(GameObject canvasObject, TMP_FontAsset font)
        {
            var holder = new GameObject("StormHud", typeof(RectTransform));
            holder.transform.SetParent(canvasObject.transform, false);

            var holderRect = (RectTransform)holder.transform;
            holderRect.anchorMin = new Vector2(0.5f, 1f);
            holderRect.anchorMax = new Vector2(0.5f, 1f);
            holderRect.pivot = new Vector2(0.5f, 1f);
            holderRect.sizeDelta = new Vector2(StormPanelWidth, StormPanelHeight);
            holderRect.anchoredPosition = new Vector2(0f, -StormPanelTop);

            // 다른 HUD보다 진하게 깐다. 이 패널은 선체 바로 위에 놓여서
            // 반투명하면 회색 컨테이너가 비쳐 글자가 읽히지 않는다.
            Image background = holder.AddComponent<Image>();
            background.color = new Color(0f, 0f, 0f, 0.78f);

            // 방위판. 뱃머리가 위다.
            Sprite ring = VoyageAssetFactory.CreateRingSprite(
                SpriteFolder, "StormDial", 128, StormDialSize, 2f, 0f, 1f);

            RectTransform dial = CreateUiImage(holder.transform, "Dial",
                new Vector2(StormDialSize, StormDialSize),
                VoyageAssetFactory.ParseColor(StormCalmHex));
            dial.GetComponent<Image>().sprite = ring;
            dial.anchorMin = new Vector2(0.5f, 1f);
            dial.anchorMax = new Vector2(0.5f, 1f);
            dial.pivot = new Vector2(0.5f, 1f);
            dial.anchoredPosition = new Vector2(0f, -8f);

            // 뱃머리 눈금. 위쪽이 배가 향한 방향이라는 것을 알린다.
            RectTransform bow = CreateUiImage(dial, "BowTick", new Vector2(2f, 9f),
                new Color(0.949f, 0.949f, 0.949f, 1f));
            bow.anchorMin = new Vector2(0.5f, 1f);
            bow.anchorMax = new Vector2(0.5f, 1f);
            bow.pivot = new Vector2(0.5f, 1f);
            bow.anchoredPosition = new Vector2(0f, 1f);

            // 파도 표. 배 쪽을 가리키는 삼각형이 방위판 위를 돈다.
            Sprite triangle = VoyageAssetFactory.CreateTriangleSprite(
                SpriteFolder, "StormWaveMarker", 32);

            RectTransform marker = CreateUiImage(dial, "WaveMarker",
                new Vector2(StormMarkerSize, StormMarkerSize),
                VoyageAssetFactory.ParseColor(StormCalmHex));
            marker.GetComponent<Image>().sprite = triangle;
            CenterInParent(marker);

            TextMeshProUGUI angle = CreateUguiText(holder.transform, "Angle", StormFontSize, font);
            angle.alignment = TextAlignmentOptions.Center;
            angle.text = "파도 0°";
            var angleRect = angle.rectTransform;
            angleRect.anchorMin = new Vector2(0f, 1f);
            angleRect.anchorMax = new Vector2(1f, 1f);
            angleRect.pivot = new Vector2(0.5f, 1f);
            angleRect.sizeDelta = new Vector2(0f, 22f);
            angleRect.anchoredPosition = new Vector2(0f, -(StormDialSize + 16f));

            TextMeshProUGUI rate = CreateUguiText(holder.transform, "Rate", StormFontSize, font);
            rate.alignment = TextAlignmentOptions.Center;
            rate.text = "손상 0.00/초";
            var rateRect = rate.rectTransform;
            rateRect.anchorMin = new Vector2(0f, 1f);
            rateRect.anchorMax = new Vector2(1f, 1f);
            rateRect.pivot = new Vector2(0.5f, 1f);
            rateRect.sizeDelta = new Vector2(0f, 22f);
            rateRect.anchoredPosition = new Vector2(0f, -(StormDialSize + 42f));

            RectTransform rateTrack = CreateUiImage(holder.transform, "RateTrack",
                new Vector2(StormBarWidth, StormRateBarHeight), new Color(0f, 0f, 0f, 0.6f));
            rateTrack.anchorMin = new Vector2(0.5f, 1f);
            rateTrack.anchorMax = new Vector2(0.5f, 1f);
            rateTrack.pivot = new Vector2(0.5f, 1f);
            rateTrack.anchoredPosition = new Vector2(0f, -(StormDialSize + 74f));

            RectTransform rateFill = CreateUiImage(rateTrack, "RateFill",
                new Vector2(0f, StormRateBarHeight), VoyageAssetFactory.ParseColor(StormCalmHex));
            rateFill.anchorMin = new Vector2(0f, 0.5f);
            rateFill.anchorMax = new Vector2(0f, 0.5f);
            rateFill.pivot = new Vector2(0f, 0.5f);
            rateFill.anchoredPosition = Vector2.zero;

            RectTransform progressTrack = CreateUiImage(holder.transform, "ProgressTrack",
                new Vector2(StormBarWidth, StormProgressBarHeight), new Color(0f, 0f, 0f, 0.6f));
            progressTrack.anchorMin = new Vector2(0.5f, 1f);
            progressTrack.anchorMax = new Vector2(0.5f, 1f);
            progressTrack.pivot = new Vector2(0.5f, 1f);
            progressTrack.anchoredPosition = new Vector2(0f, -(StormDialSize + 96f));

            RectTransform progressFill = CreateUiImage(progressTrack, "ProgressFill",
                new Vector2(0f, StormProgressBarHeight),
                VoyageAssetFactory.ParseColor(StormProgressHex));
            progressFill.anchorMin = new Vector2(0f, 0.5f);
            progressFill.anchorMax = new Vector2(0f, 0.5f);
            progressFill.pivot = new Vector2(0f, 0.5f);
            progressFill.anchoredPosition = Vector2.zero;

            // 막대를 먼저, 글자를 나중에 그린다. 형제 순서가 곧 그리는 순서다.
            angle.transform.SetAsLastSibling();
            rate.transform.SetAsLastSibling();

            StormIndicator indicator = holder.AddComponent<StormIndicator>();
            indicator.waveMarker = marker;
            indicator.dialRadius = StormDialRadius;
            indicator.angleText = angle;
            indicator.rateText = rate;
            indicator.rateFill = rateFill;
            indicator.progressFill = progressFill;
            indicator.barWidth = StormBarWidth;
            indicator.calmColor = VoyageAssetFactory.ParseColor(StormCalmHex);
            indicator.severeColor = VoyageAssetFactory.ParseColor(StormSevereHex);
            indicator.progressColor = VoyageAssetFactory.ParseColor(StormProgressHex);

            return holder;
        }

        /// <summary>
        /// 화물선 내구도. 화면 상단 중앙에 크게 둔다.
        ///
        /// 하단 구석에 두었을 때는 찾지 못한다는 판단이 나왔다. 전투 중 시선은 선체와 십자선,
        /// 즉 화면 가운데에 머무르므로 세로로만 올린다 — 좌우로 옮기면 눈이 옆으로 새야 한다.
        /// </summary>
        private static void CreateHullIndicator(
            GameObject canvasObject, CombatShipController helm, TMP_FontAsset font)
        {
            var holder = new GameObject("HullIndicator", typeof(RectTransform));
            holder.transform.SetParent(canvasObject.transform, false);

            var holderRect = (RectTransform)holder.transform;
            holderRect.anchorMin = new Vector2(0.5f, 1f);
            holderRect.anchorMax = new Vector2(0.5f, 1f);
            holderRect.pivot = new Vector2(0.5f, 1f);
            holderRect.sizeDelta = new Vector2(HullPanelWidth, HullPanelHeight);
            holderRect.anchoredPosition = new Vector2(0f, -HullTopMargin);

            var valueObject = new GameObject("Value", typeof(RectTransform));
            valueObject.transform.SetParent(holder.transform, false);
            var valueRect = (RectTransform)valueObject.transform;
            valueRect.anchorMin = Vector2.zero;
            valueRect.anchorMax = Vector2.one;
            valueRect.offsetMin = Vector2.zero;
            valueRect.offsetMax = Vector2.zero;

            var valueText = valueObject.AddComponent<TextMeshProUGUI>();
            valueText.font = font;
            valueText.fontSize = HullFontSize;
            valueText.color = VoyageAssetFactory.ParseColor(HudCurrentHex);
            valueText.alignment = TextAlignmentOptions.Center;
            valueText.text = "선체 100<size=55%> / 100</size>";

            // 감소량은 숫자 오른쪽에서 떠오른다. 값을 가리지 않는 자리다.
            var deltaObject = new GameObject("Delta", typeof(RectTransform));
            deltaObject.transform.SetParent(holder.transform, false);
            var deltaRect = (RectTransform)deltaObject.transform;
            deltaRect.anchorMin = new Vector2(1f, 0.5f);
            deltaRect.anchorMax = new Vector2(1f, 0.5f);
            deltaRect.pivot = new Vector2(0f, 0.5f);
            deltaRect.sizeDelta = new Vector2(90f, 36f);
            deltaRect.anchoredPosition = new Vector2(HullDeltaGap, 0f);

            var deltaText = deltaObject.AddComponent<TextMeshProUGUI>();
            deltaText.font = font;
            deltaText.fontSize = HullDeltaFontSize;
            deltaText.color = VoyageAssetFactory.ParseColor(HullWarnHex);
            deltaText.alignment = TextAlignmentOptions.Left;
            deltaText.text = "-6";
            deltaObject.SetActive(false);

            HullIndicator hull = canvasObject.AddComponent<HullIndicator>();
            hull.helm = helm;
            hull.showIndicator = ShowHullIndicator;
            hull.root = holderRect;
            hull.valueText = valueText;
            hull.punchRoot = valueRect;
            hull.deltaText = deltaText;
            hull.deltaRoot = deltaRect;
            hull.normalColor = VoyageAssetFactory.ParseColor(HudCurrentHex);
            hull.damageColor = VoyageAssetFactory.ParseColor(HullWarnHex);
            hull.flashSeconds = HullFlashSeconds;
            hull.punchScale = HullPunchScale;
            hull.deltaFadeSeconds = HullDeltaFadeSeconds;
            hull.deltaRise = HullDeltaRise;
            hull.warnThreshold = HullWarnThreshold;
            hull.warnBlinkSeconds = HullWarnBlinkSeconds;
            hull.warnMinAlpha = HullWarnMinAlpha;
            holder.SetActive(ShowHullIndicator);
        }

        /// <summary>
        /// 화면 밖 보트를 가리킬 삼각형 마커. 보트 수만큼 미리 만들어 두고 켜고 끈다.
        /// </summary>
        private static void CreateOffscreenMarkers(GameObject canvasObject, PirateSquad squad, Camera camera)
        {
            var holder = new GameObject("OffscreenMarkers", typeof(RectTransform));
            holder.transform.SetParent(canvasObject.transform, false);

            var holderRect = (RectTransform)holder.transform;
            holderRect.anchorMin = Vector2.zero;
            holderRect.anchorMax = Vector2.one;
            holderRect.offsetMin = Vector2.zero;
            holderRect.offsetMax = Vector2.zero;

            OffscreenTargetIndicator indicator = canvasObject.AddComponent<OffscreenTargetIndicator>();
            indicator.targetCamera = camera;
            indicator.squad = squad;
            indicator.area = holderRect;
            indicator.edgeMargin = MarkerEdgeMargin;

            // 타각 막대(아래에서 40 px, 목표 표시가 위로 10 px 더 올라옴) 위로 마커가 들어가지 않게 한다.
            indicator.bottomReserve = HudBottomMargin + TargetMarkHeight + 20f;
            indicator.topReserve = HudTopReserve;
            indicator.markers.Clear();

            Sprite triangle = VoyageAssetFactory.CreateTriangleSprite(SpriteFolder, "TriangleMarker", 64);

            for (int i = 0; i < squad.boats.Count; i++)
            {
                var markerObject = new GameObject($"Marker_{i}", typeof(RectTransform));
                markerObject.transform.SetParent(holder.transform, false);

                var rect = (RectTransform)markerObject.transform;
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = new Vector2(MarkerWidth, MarkerHeight);

                Image image = markerObject.AddComponent<Image>();
                image.sprite = triangle;
                image.color = VoyageAssetFactory.ParseColor(MarkerHex);
                image.raycastTarget = false;

                indicator.markers.Add(rect);
            }

            indicator.Refresh();
        }

        /// <summary>
        /// 수동 조준 표시. 화면 중앙 십자선과, 잡은 표적에 씌우는 굵은 주황 원이다.
        /// 자동 조준의 얇은 흰 원과 굵기·색으로 구분된다.
        /// </summary>
        private static void CreateManualAiming(
            GameObject canvasObject, PirateSquad squad, Camera camera, CombatShipController helm)
        {
            var holder = new GameObject("ManualAim", typeof(RectTransform));
            holder.transform.SetParent(canvasObject.transform, false);

            var holderRect = (RectTransform)holder.transform;
            holderRect.anchorMin = Vector2.zero;
            holderRect.anchorMax = Vector2.one;
            holderRect.offsetMin = Vector2.zero;
            holderRect.offsetMax = Vector2.zero;

            // 십자선: 가로·세로 막대 두 개.
            var crosshair = new GameObject("Crosshair", typeof(RectTransform));
            crosshair.transform.SetParent(holder.transform, false);
            var crosshairRect = (RectTransform)crosshair.transform;
            CenterInParent(crosshairRect);
            crosshairRect.sizeDelta = Vector2.one * CrosshairSize;

            Color crosshairColor = VoyageAssetFactory.ParseColor(HudCurrentHex);
            RectTransform horizontal = CreateUiImage(crosshairRect, "Horizontal",
                new Vector2(CrosshairSize, CrosshairThickness), crosshairColor);
            CenterInParent(horizontal);
            RectTransform vertical = CreateUiImage(crosshairRect, "Vertical",
                new Vector2(CrosshairThickness, CrosshairSize), crosshairColor);
            CenterInParent(vertical);

            crosshair.SetActive(false);

            // 표적 원: 자동 조준 링보다 굵고 주황이다.
            Sprite thickRing = VoyageAssetFactory.CreateRingSprite(
                SpriteFolder, "ManualTargetRing", 128, ManualRingDiameter, 4f, 1f, 1f);

            var ringObject = new GameObject("ManualTargetRing", typeof(RectTransform));
            ringObject.transform.SetParent(holder.transform, false);
            var ringRect = (RectTransform)ringObject.transform;
            CenterInParent(ringRect);
            ringRect.sizeDelta = Vector2.one * ManualRingDiameter;

            Image ringImage = ringObject.AddComponent<Image>();
            ringImage.sprite = thickRing;
            ringImage.color = VoyageAssetFactory.ParseColor(HudTargetHex);
            ringImage.raycastTarget = false;
            ringObject.SetActive(false);

            ManualAiming aiming = canvasObject.AddComponent<ManualAiming>();
            aiming.targetCamera = camera;
            aiming.squad = squad;
            aiming.helm = helm;
            aiming.reference = helm.GetComponentInChildren<SecurityGuard>();
            aiming.crosshair = crosshair;
            aiming.targetRing = ringRect;
            aiming.area = holderRect;
            aiming.targetRingDiameter = ManualRingDiameter;
            aiming.fireInterval = ManualFireInterval;
            aiming.muzzleHeight = HullHeight + 2f;
            aiming.tracer = CreateTracer(holder.transform,
                VoyageAssetFactory.CreateUnlit(MaterialFolder, "ManualTracer", TracerHex));

            // 명중·격파 표시. 빗나가면 아무것도 뜨지 않는 게 이 표시의 요점이다.
            CombatFeedback feedback = canvasObject.AddComponent<CombatFeedback>();
            feedback.targetCamera = camera;
            feedback.area = holderRect;
            feedback.hitDuration = HitDuration;
            feedback.killDuration = KillDuration;
            feedback.hitMarker = CreateCross(holder.transform, "HitMarker",
                HitMarkerSize, HitMarkerThickness, VoyageAssetFactory.ParseColor(HudCurrentHex));
            feedback.killMarker = CreateCross(holder.transform, "KillMarker",
                KillMarkerSize, KillMarkerThickness, VoyageAssetFactory.ParseColor(GaugeFillHex));

            aiming.feedback = feedback;
        }

        /// <summary>
        /// 갈고리 경고와 화면 밖 갈고리 마커.
        /// 보트 마커(삼각형)와 달리 마름모를 써서 "적"이 아니라 "승선 지점"임을 구분한다.
        /// </summary>
        private static void CreateBoardingAlert(
            GameObject canvasObject, BoardingSystem boarding, Camera camera)
        {
            var holder = new GameObject("BoardingAlert", typeof(RectTransform));
            holder.transform.SetParent(canvasObject.transform, false);

            var holderRect = (RectTransform)holder.transform;
            holderRect.anchorMin = Vector2.zero;
            holderRect.anchorMax = Vector2.one;
            holderRect.offsetMin = Vector2.zero;
            holderRect.offsetMax = Vector2.zero;

            TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);

            var rows = new List<GameObject>();
            var lines = new List<TMP_Text>();

            for (int i = 0; i < boarding.hooks.Count; i++)
            {
                RectTransform row = CreateUiImage(holder.transform, $"BannerRow_{i}",
                    new Vector2(BannerWidth, BannerRowHeight), new Color(0f, 0f, 0f, 0.5f));
                row.anchorMin = new Vector2(0f, 1f);
                row.anchorMax = new Vector2(0f, 1f);
                row.pivot = new Vector2(0f, 1f);
                row.anchoredPosition = new Vector2(
                    BannerMargin, -BannerMargin - i * (BannerRowHeight + 4f));

                var textObject = new GameObject("Text", typeof(RectTransform));
                textObject.transform.SetParent(row, false);
                var textRect = (RectTransform)textObject.transform;
                textRect.anchorMin = Vector2.zero;
                textRect.anchorMax = Vector2.one;
                textRect.offsetMin = new Vector2(8f, 0f);
                textRect.offsetMax = Vector2.zero;

                var text = textObject.AddComponent<TextMeshProUGUI>();
                text.font = font;
                text.fontSize = BannerFontSize;
                text.color = VoyageAssetFactory.ParseColor(GaugeFillHex);
                text.alignment = TextAlignmentOptions.Left;
                text.text = "승선 시도  우현 중앙";

                row.gameObject.SetActive(false);
                rows.Add(row.gameObject);
                lines.Add(text);
            }

            BoardingAlert alert = canvasObject.AddComponent<BoardingAlert>();
            alert.targetCamera = camera;
            alert.boarding = boarding;
            alert.area = holderRect;
            alert.bannerRows = rows;
            alert.bannerLines = lines;
            alert.bottomReserve = HudBottomMargin + TargetMarkHeight + 20f;
            alert.topReserve = HudTopReserve;
            alert.noticeColor = VoyageAssetFactory.ParseColor(GaugeFillHex);
            alert.tornOffNoticeSeconds = TornOffNoticeSeconds;
            alert.tornOffColor = VoyageAssetFactory.ParseColor(TornOffHex);
            alert.markers.Clear();

            Sprite diamond = VoyageAssetFactory.CreateTriangleSprite(SpriteFolder, "HookMarker", 64);

            for (int i = 0; i < boarding.hooks.Count; i++)
            {
                var markerObject = new GameObject($"HookMarker_{i}", typeof(RectTransform));
                markerObject.transform.SetParent(holder.transform, false);

                var rect = (RectTransform)markerObject.transform;
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = Vector2.one * HookMarkerSize;

                // 삼각형 스프라이트를 45도 돌려 마름모로 쓴다.
                rect.localRotation = Quaternion.Euler(0f, 0f, 45f);

                Image image = markerObject.AddComponent<Image>();
                image.sprite = diamond;
                image.color = VoyageAssetFactory.ParseColor(GuardHex);
                image.raycastTarget = false;
                markerObject.SetActive(false);

                alert.markers.Add(rect);
            }
        }

        /// <summary>
        /// 보트마다 표적 링. 화면 좌표에 그려야 멀어져도 최소 지름이 보장된다.
        /// 링은 마커보다 아래 계층에 둬서 가장자리 삼각형이 항상 위에 오게 한다.
        /// </summary>
        private static void CreateTargetRings(
            GameObject canvasObject, PirateSquad squad, Camera camera, BoardingSystem boarding)
        {
            var holder = new GameObject("TargetRings", typeof(RectTransform));
            holder.transform.SetParent(canvasObject.transform, false);
            holder.transform.SetAsFirstSibling();

            var holderRect = (RectTransform)holder.transform;
            holderRect.anchorMin = Vector2.zero;
            holderRect.anchorMax = Vector2.one;
            holderRect.offsetMin = Vector2.zero;
            holderRect.offsetMax = Vector2.zero;

            TargetRingIndicator rings = canvasObject.AddComponent<TargetRingIndicator>();
            rings.targetCamera = camera;
            rings.squad = squad;
            rings.area = holderRect;
            rings.minDiameter = RingMinDiameter;
            rings.targetSize = BoatLength;
            rings.boarding = boarding;
            rings.rings.Clear();
            rings.alongsideColor = VoyageAssetFactory.ParseColor(GuardHex);

            // 흰 띠 2 px에 검정 외곽선 1 px. 알파는 스프라이트에 구워 넣으므로 색은 흰색 그대로 쓴다.
            Sprite ringSprite = VoyageAssetFactory.CreateRingSprite(
                SpriteFolder, "TargetRing", 128, RingMinDiameter, 2f, 1f, RingAlpha);
            Color ringColor = VoyageAssetFactory.ParseColor(RingHex);

            for (int i = 0; i < squad.boats.Count; i++)
            {
                var ringObject = new GameObject($"Ring_{i}", typeof(RectTransform));
                ringObject.transform.SetParent(holder.transform, false);

                var rect = (RectTransform)ringObject.transform;
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = Vector2.one * RingMinDiameter;

                Image image = ringObject.AddComponent<Image>();
                image.sprite = ringSprite;
                image.color = ringColor;
                image.raycastTarget = false;

                rings.rings.Add(rect);
            }

            // 링마다 체력바를 붙인다. 링 위 5 px 지점에 링 지름만큼의 폭으로 놓인다.
            Color lostColor = VoyageAssetFactory.ParseColor(HealthLostHex);
            Color remainColor = VoyageAssetFactory.ParseColor(HealthRemainHex);
            rings.healthBars.Clear();

            for (int i = 0; i < squad.boats.Count; i++)
            {
                RectTransform root = CreateUiImage(holder.transform, $"Health_{i}",
                    new Vector2(RingMinDiameter, HealthBarHeight), new Color(0f, 0f, 0f, 0.5f));
                root.anchorMin = new Vector2(0.5f, 0.5f);
                root.anchorMax = new Vector2(0.5f, 0.5f);
                root.pivot = new Vector2(0.5f, 0.5f);

                RectTransform lost = CreateUiImage(root, "Lost",
                    new Vector2(RingMinDiameter, HealthBarHeight), lostColor);
                CenterInParent(lost);

                RectTransform remaining = CreateUiImage(root, "Remaining",
                    new Vector2(RingMinDiameter, HealthBarHeight), remainColor);
                remaining.anchorMin = new Vector2(0.5f, 0.5f);
                remaining.anchorMax = new Vector2(0.5f, 0.5f);
                remaining.pivot = new Vector2(0.5f, 0.5f);

                root.gameObject.SetActive(false);
                rings.healthBars.Add(new TargetRingIndicator.HealthBar
                {
                    root = root,
                    remaining = remaining,
                    height = HealthBarHeight,
                });
            }

            CreateDistanceBars(holder.transform, rings, squad.boats.Count);
            rings.Refresh();
        }

        /// <summary>
        /// 밀착 보트마다 붙는 거리 바. 갈고리를 안 건 보트에도 붙는다.
        /// 0 m에서 비고 한계 거리에서 가득 찬다 — 가득 차는 순간이 갈고리가 끊기는 순간이다.
        /// </summary>
        private static void CreateDistanceBars(
            Transform holder, TargetRingIndicator rings, int count)
        {
            rings.distanceBars.Clear();
            rings.distanceBarGap = DistanceBarGap;
            rings.distanceColor = VoyageAssetFactory.ParseColor(TornOffHex);

            for (int i = 0; i < count; i++)
            {
                RectTransform root = CreateUiImage(holder, $"Distance_{i}",
                    new Vector2(DistanceBarWidth, DistanceBarHeight), new Color(0f, 0f, 0f, 0.5f));
                root.anchorMin = new Vector2(0.5f, 0.5f);
                root.anchorMax = new Vector2(0.5f, 0.5f);
                root.pivot = new Vector2(0.5f, 0.5f);

                RectTransform fill = CreateUiImage(root, "Fill",
                    new Vector2(0f, DistanceBarHeight), VoyageAssetFactory.ParseColor(TornOffHex));
                fill.anchorMin = new Vector2(0.5f, 0.5f);
                fill.anchorMax = new Vector2(0.5f, 0.5f);
                fill.pivot = new Vector2(0.5f, 0.5f);

                root.gameObject.SetActive(false);
                rings.distanceBars.Add(new TargetRingIndicator.DistanceBar
                {
                    root = root,
                    fill = fill,
                    fillImage = fill.GetComponent<Image>(),
                    width = DistanceBarWidth,
                    height = DistanceBarHeight,
                });
            }
        }

        /// <summary>가운데서 교차하는 X 모양. 명중·격파 표시에 쓴다.</summary>
        private static RectTransform CreateCross(
            Transform parent, string name, float size, float thickness, Color color)
        {
            var crossObject = new GameObject(name, typeof(RectTransform));
            crossObject.transform.SetParent(parent, false);

            var rect = (RectTransform)crossObject.transform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = Vector2.one * size;

            RectTransform first = CreateUiImage(rect, "A", new Vector2(size, thickness), color);
            CenterInParent(first);
            first.localRotation = Quaternion.Euler(0f, 0f, 45f);

            RectTransform second = CreateUiImage(rect, "B", new Vector2(size, thickness), color);
            CenterInParent(second);
            second.localRotation = Quaternion.Euler(0f, 0f, -45f);

            crossObject.SetActive(false);
            return rect;
        }

        /// <summary>화면 좌표 글자 하나. 폭풍 표시가 쓴다.</summary>
        private static TextMeshProUGUI CreateUguiText(
            Transform parent, string name, float fontSize, TMP_FontAsset font)
        {
            var textObject = new GameObject(name, typeof(RectTransform));
            textObject.transform.SetParent(parent, false);

            var text = textObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = fontSize;
            text.color = new Color(0.949f, 0.949f, 0.949f, 1f);
            text.enableWordWrapping = false;
            return text;
        }

        private static RectTransform CreateUiImage(Transform parent, string name, Vector2 size, Color color)
        {
            var imageObject = new GameObject(name, typeof(RectTransform));
            imageObject.transform.SetParent(parent, false);

            var rect = (RectTransform)imageObject.transform;
            rect.sizeDelta = size;

            Image image = imageObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return rect;
        }

        private static void CenterInParent(RectTransform rect)
        {
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
        }

        /// <summary>칸 문자가 폰트에 실제로 있는지 확인한다. 없으면 화면에 네모 대신 빈칸이 뜬다.</summary>
        private static void VerifyIndicatorGlyphs(TMP_FontAsset font)
        {
            const string glyphs = "■□0123456789. /ms";
            Debug.Log(font.TryAddCharacters(glyphs, out string missing)
                ? $"[전투검증] 표시 글자 전부 렌더 가능 (폰트 {font.name})"
                : $"[전투검증] 폰트에 없는 글자: '{missing}'");
        }

        /// <summary>수면 위 한 점이 화면 세로 어디에 찍히는지. -1이 화면 아래 끝, +1이 위 끝.</summary>
        private static float ScreenY(float z, Vector3 cameraPosition, float sin, float cos, float halfVertical)
        {
            float depth = cameraPosition.y * sin + (z - cameraPosition.z) * cos;
            float vertical = -cameraPosition.y * cos + (z - cameraPosition.z) * sin;
            return vertical / depth / halfVertical;
        }

        private static void RegisterInBuildSettings()
        {
            List<EditorBuildSettingsScene> scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Any(s => s.path == ScenePath))
            {
                return;
            }

            scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        /// <summary>씬을 열지 않고 확인할 수 있는 값들을 로그로 남긴다.</summary>
        private static void Verify(GameObject ship, int combatLayer, CombatCameraRig rig)
        {
            Vector3 cameraPosition = rig.transform.position;
            float sternZ = -HullLength * 0.5f;
            float bowZ = HullLength * 0.5f;
            float aim = rig.AimDistanceOnWater;
            Debug.Log($"[전투검증] 카메라 위치 ({cameraPosition.x:F1}, {cameraPosition.y:F1}, {cameraPosition.z:F1}) / " +
                      $"각도 {rig.transform.eulerAngles.x:F1}° / 선미 z={sternZ:F0} 에서 {sternZ - cameraPosition.z:F0} m 뒤 / " +
                      $"선체 안({sternZ:F0}~{bowZ:F0}) 침범: {(cameraPosition.z > sternZ ? "예" : "아니오")}");
            Debug.Log($"[전투검증] 시선이 수면과 만나는 지점 카메라 앞 {aim:F1} m " +
                      $"(z={cameraPosition.z + aim:F1}, 선수 z={bowZ:F0}) / " +
                      $"조준점이 선체 위인가: {(cameraPosition.z + aim >= sternZ && cameraPosition.z + aim <= bowZ ? "예" : "아니오")}");

            Camera camera = rig.GetComponent<Camera>();
            Debug.Log($"[전투검증] 카메라 culling mask {camera.cullingMask} " +
                      $"(Combat 레이어만: {(camera.cullingMask == 1 << combatLayer ? "예" : "아니오")}) / " +
                      $"FOV {camera.fieldOfView:F0}° / 원근 투영 {!camera.orthographic}");

            // 좌우 가시 범위. 카메라에 가까운 선미가 가장 좁아 여기가 조건을 좌우한다.
            const float aspect = 16f / 9f;
            float halfVertical = Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float halfHorizontal = halfVertical * aspect;
            float sin = Mathf.Sin(rig.pitch * Mathf.Deg2Rad);
            float cos = Mathf.Cos(rig.pitch * Mathf.Deg2Rad);
            // 승선 게이지가 붙는 선체 옆 15 m 지점과 그 바깥이 읽혀야 한다.
            const float requiredWater = 80f;
            float required = HullWidth * 0.5f + requiredWater;

            foreach ((string label, float z) in new[]
                     { ("선미", sternZ), ("중앙", 0f), ("선수", bowZ) })
            {
                float depth = cameraPosition.y * sin + (z - cameraPosition.z) * cos;
                float lateral = depth * halfHorizontal;
                float water = lateral - HullWidth * 0.5f;
                Debug.Log($"[전투검증] {label} z={z:F0} — 좌우 가시 ±{lateral:F1} m / 선체 옆 수면 {water:F1} m / " +
                          $"{requiredWater:F0} m 이상: {(lateral >= required ? "예" : "아니오")}");
            }

            float nearWater = cameraPosition.z + rig.height / Mathf.Tan((rig.pitch + camera.fieldOfView * 0.5f) * Mathf.Deg2Rad);
            Debug.Log($"[전투검증] 화면 아래 끝 수면 z={nearWater:F1} (선미 {sternZ:F0}) → 선미 뒤 여백 {sternZ - nearWater:F1} m / " +
                      $"30 m 이내: {(sternZ - nearWater >= 0f && sternZ - nearWater <= 30f ? "예" : "아니오")}");

            // 선체가 화면 세로를 얼마나 차지하는지. 조준 대상의 크기를 좌우하는 값이다.
            float sternY = ScreenY(sternZ, cameraPosition, sin, cos, halfVertical);
            float bowY = ScreenY(bowZ, cameraPosition, sin, cos, halfVertical);
            float occupancy = Mathf.Abs(bowY - sternY) * 0.5f;
            Debug.Log($"[전투검증] 선체 화면 세로 점유 {occupancy * 100f:F1}% " +
                      $"(선미 {(sternY + 1f) * 50f:F1}% / 선수 {(bowY + 1f) * 50f:F1}% 높이) / " +
                      $"60% 이상: {(occupancy >= 0.6f ? "예" : "아니오")}");
        }

        private static void VerifyStage(GameObject ship, int combatLayer)
        {
            Transform hull = ship.transform.Find("Hull");
            Vector3 size = hull.localScale;
            Debug.Log($"[전투검증] 선체 길이 {size.z:F1} / 폭 {size.x:F1} / 수면 위 높이 {size.y:F1} m " +
                      $"(흘수선 y=0, 갑판 y={hull.localPosition.y + size.y * 0.5f:F1})");

            Transform stacks = ship.transform.Find("ContainerStacks");
            int stackCount = stacks.childCount;
            float spanX = (StackColumns - 1) * (StackWidth + StackGapX) + StackWidth;
            float spanZ = (StackRows - 1) * (StackLength + StackGapZ) + StackLength;
            Debug.Log($"[전투검증] 컨테이너 스택 {stackCount}개 ({StackColumns}열 × {StackRows}행) / " +
                      $"차지 폭 {spanX:F1} m (선폭 {HullWidth} 중 여유 {(HullWidth - spanX) / 2f:F1} m씩) / " +
                      $"차지 길이 {spanZ:F1} m (선체 {HullLength} 중 여유 {(HullLength - spanZ) / 2f:F1} m씩)");

            int wrongLayer = 0;
            foreach (Transform child in ship.GetComponentsInChildren<Transform>())
            {
                if (child.gameObject.layer != combatLayer)
                {
                    wrongLayer++;
                }
            }
            Debug.Log($"[전투검증] Combat 레이어(index {combatLayer}) 미지정 오브젝트 {wrongLayer}건");

            bool registered = EditorBuildSettings.scenes.Any(s => s.path == ScenePath && s.enabled);
            Debug.Log($"[전투검증] 빌드 세팅 등록: {(registered ? "예" : "아니오")} " +
                      $"(런타임에 이름으로 Additive 로드하려면 등록돼 있어야 한다)");
        }
    }
}
