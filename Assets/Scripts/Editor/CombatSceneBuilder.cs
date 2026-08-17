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
    public static class CombatSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Combat.unity";
        public const string CombatLayerName = "Combat";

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
        private const float SeaSize = 4000f;

        // ── 조타 (명세 지정) ────────────────────────────────────────────
        private const float MaxSpeed = 8f;
        private const float SecondsToMaxSpeed = 90f;
        private const float MaxTurnRate = 2f;
        private const float RudderTravelSeconds = 3f;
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
        private const float BoatWaveInterval = 20f;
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

        // ── 들이받기 ────────────────────────────────────────────────────
        private const float RudderSpeedFactor = 0.7f;
        private const float BoatContactRadius = 4.19f;   // 8 × 2.5 m 상자의 외접 반지름
        private const float BoatAlongsideCorrection = 1f;
        private const float BoatDetachDistance = 25f;

        // 접촉이 유지되는 동안 양쪽이 함께 깎인다. 즉시 격파는 손맛이 없었다.
        private const float ContactDamageToBoat = 8f;
        private const float ContactDamageToShip = 3f;
        private const float MaxHullIntegrity = 100f;

        // 닿는 순간의 충격. 지속 손상만으로는 언제 깎이는지 읽히지 않는다.
        private const float ContactImpactToShip = 6f;

        // ── 화물선 내구도 표시 ──────────────────────────────────────────
        // 하단 구석에서는 찾지 못한다는 판단이 나와 상단 중앙으로 올리고 크게 키웠다.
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

        // 마커가 이 표시 위로 올라오지 않게 비워 둘 높이.
        private const float HudTopReserve = HullTopMargin + HullPanelHeight + 16f;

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
        // 왼쪽 끝이 접촉, 오른쪽 끝이 끊김이라 마커가 가는 방향이 곧 지금 하는 일이다.
        private const float DistanceBarWidth = 80f;
        private const float DistanceBarHeight = 4f;
        private const float DistanceBarGap = 6f;
        private const float DistanceMarkerWidth = 3f;
        private const float DistanceMarkerHeight = 10f;
        private const float ImminentContactDistance = 3f;
        private const float ImminentBlinkSeconds = 0.3f;

        // 선회 축 근처라 어느 쪽으로 틀어도 못 미는 자리. 조타로 할 게 없다는 걸 색으로 말한다.
        private const string UnreachableHex = "#7A8590";

        // 접촉 순간의 화면 가장자리 번쩍임.
        private const float ContactFlashSeconds = 0.15f;
        private const float ContactFlashAlpha = 0.55f;
        private const float ContactVignetteEdge = 0.18f;

        // 닿아 있는 동안 씌울 굵은 링. 평상시 2 px에서 4 px로 두꺼워진다.
        private const float TouchingRingBand = 4f;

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
            int combatLayer = VoyageAssetFactory.EnsureLayer(CombatLayerName);
            if (combatLayer < 0)
            {
                return;
            }

            VoyageAssetFactory.EnsureFolder(MaterialFolder);

            Material sea = VoyageAssetFactory.CreateUnlit(MaterialFolder, "CombatSea", SeaHex);
            Material hull = VoyageAssetFactory.CreateLit(MaterialFolder, "Hull", HullHex);
            Material containerA = VoyageAssetFactory.CreateLit(MaterialFolder, "ContainerA", ContainerHexA);
            Material containerB = VoyageAssetFactory.CreateLit(MaterialFolder, "ContainerB", ContainerHexB);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var root = new GameObject("CombatStage");
            GameObject seaObject = CreateSea(root.transform, sea);
            CreateSun(root.transform);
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
            CreateHelmIndicator(root.transform, helm, squad, rig.GetComponent<Camera>(), boarding);

            VoyageAssetFactory.SetLayerRecursively(root, combatLayer);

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
        /// 선체와 컨테이너에 Lit 머티리얼을 쓰므로 방향광이 필요하다.
        /// 각도는 명세에 없어 임시로 잡았다.
        /// </summary>
        private static void CreateSun(Transform parent)
        {
            var sunObject = new GameObject("Sun");
            sunObject.transform.SetParent(parent, false);
            sunObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.2f;
            sun.shadows = LightShadows.Soft;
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
            squad.boatContactRadius = BoatContactRadius;
            squad.contactDamageToBoat = ContactDamageToBoat;
            squad.contactDamageToShip = ContactDamageToShip;
            squad.contactImpactToShip = ContactImpactToShip;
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

        private static void CreateHelmIndicator(
            Transform parent, CombatShipController helm, PirateSquad squad, Camera camera,
            BoardingSystem boarding)
        {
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

            // 트랙: 화면 하단 중앙에서 40 px 띄운다.
            var track = CreateUiImage(canvasObject.transform, "RudderTrack",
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

            CreateHullIndicator(canvasObject, helm, font);

            CreateOffscreenMarkers(canvasObject, squad, camera);
            CreateManualAiming(canvasObject, squad, camera, helm);
            CreateBoardingAlert(canvasObject, boarding, camera);
            CreateHookGauges(canvasObject, boarding, camera);
            CreateGuardDots(canvasObject, boarding.team, camera);
            CreateTargetRings(canvasObject, squad, camera, boarding);
            CreateContactFlash(canvasObject, squad);

            // 겹칠 때의 순서. 뒤로 보낼수록 위에 그려진다.
            // 접촉 번쩍임 < 보안관 점 < 보트 링·체력바·거리 바 < 배너 < 게이지 < 십자선
            Order(canvasObject, "ContactFlash", "GuardDots", "TargetRings",
                "BoardingAlert", "HookGauges", "ManualAim");
            VerifyIndicatorGlyphs(font);
        }

        /// <summary>
        /// 접촉 순간의 화면 가장자리 번쩍임.
        ///
        /// 들이받는 순간 시선은 보트에 가 있어 상단 숫자를 못 본다.
        /// 가운데를 비운 비네트라 선체를 가리지 않으면서 주변시로 잡힌다.
        /// </summary>
        private static void CreateContactFlash(GameObject canvasObject, PirateSquad squad)
        {
            var holder = new GameObject("ContactFlash", typeof(RectTransform));
            holder.transform.SetParent(canvasObject.transform, false);

            var rect = (RectTransform)holder.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            Sprite vignette = VoyageAssetFactory.CreateVignetteSprite(
                SpriteFolder, "ContactVignette", 256, ContactVignetteEdge);

            Image image = holder.AddComponent<Image>();
            image.sprite = vignette;
            image.color = VoyageAssetFactory.ParseColor(HullWarnHex);
            image.raycastTarget = false;
            holder.SetActive(false);

            ContactFlash flash = canvasObject.AddComponent<ContactFlash>();
            flash.squad = squad;
            flash.vignette = image;
            flash.flashSeconds = ContactFlashSeconds;
            flash.peakAlpha = ContactFlashAlpha;
            flash.flashColor = VoyageAssetFactory.ParseColor(HullWarnHex);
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
            rings.closingColor = VoyageAssetFactory.ParseColor(GaugeFillHex);
            rings.alongsideColor = VoyageAssetFactory.ParseColor(GuardHex);

            Color separating = VoyageAssetFactory.ParseColor(GuardHex);
            separating.a = 0.25f;
            rings.separatingColor = separating;

            RamPrediction prediction = canvasObject.AddComponent<RamPrediction>();
            prediction.ship = squad.ship;
            prediction.squad = squad;
            rings.prediction = prediction;

            // 흰 띠 2 px에 검정 외곽선 1 px. 알파는 스프라이트에 구워 넣으므로 색은 흰색 그대로 쓴다.
            Sprite ringSprite = VoyageAssetFactory.CreateRingSprite(
                SpriteFolder, "TargetRing", 128, RingMinDiameter, 2f, 1f, RingAlpha);
            Color ringColor = VoyageAssetFactory.ParseColor(RingHex);

            // 닿아 있는 동안 씌울 굵은 링. 손상이 들어가는 중이라는 걸 링 자체가 말한다.
            Sprite touchingSprite = VoyageAssetFactory.CreateRingSprite(
                SpriteFolder, "TargetRingTouching", 128, RingMinDiameter, TouchingRingBand, 1f, 1f);
            rings.normalRingSprite = ringSprite;
            rings.touchingRingSprite = touchingSprite;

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
        /// 밀착 보트마다 붙는 양방향 거리 바.
        ///
        /// 왼쪽 절반이 접촉 쪽(#C23A3A), 오른쪽 절반이 끊김 쪽(#A3DAFF)이다.
        /// 경계는 한계 거리의 절반으로 잡았다 — 어느 쪽이 가까운지가 한눈에 갈리는 유일한 지점이다.
        /// </summary>
        private static void CreateDistanceBars(
            Transform holder, TargetRingIndicator rings, int count)
        {
            rings.distanceBars.Clear();
            rings.distanceBarGap = DistanceBarGap;
            rings.imminentDistance = ImminentContactDistance;
            rings.imminentBlinkSeconds = ImminentBlinkSeconds;
            rings.markerColor = VoyageAssetFactory.ParseColor(HudCurrentHex);
            rings.imminentColor = VoyageAssetFactory.ParseColor(HullWarnHex);
            rings.unreachableColor = VoyageAssetFactory.ParseColor(UnreachableHex);
            rings.contactSideColor = VoyageAssetFactory.ParseColor(HullWarnHex);
            rings.tearSideColor = VoyageAssetFactory.ParseColor(TornOffHex);

            Color contactSide = VoyageAssetFactory.ParseColor(HullWarnHex);
            Color tearSide = VoyageAssetFactory.ParseColor(TornOffHex);
            float half = DistanceBarWidth * 0.5f;

            for (int i = 0; i < count; i++)
            {
                RectTransform root = CreateUiImage(holder, $"Distance_{i}",
                    new Vector2(DistanceBarWidth, DistanceBarHeight), new Color(0f, 0f, 0f, 0.5f));
                root.anchorMin = new Vector2(0.5f, 0.5f);
                root.anchorMax = new Vector2(0.5f, 0.5f);
                root.pivot = new Vector2(0.5f, 0.5f);

                RectTransform left = CreateUiImage(root, "ContactSide",
                    new Vector2(half, DistanceBarHeight), contactSide);
                left.anchorMin = new Vector2(0.5f, 0.5f);
                left.anchorMax = new Vector2(0.5f, 0.5f);
                left.pivot = new Vector2(0.5f, 0.5f);
                left.anchoredPosition = new Vector2(-half * 0.5f, 0f);

                RectTransform right = CreateUiImage(root, "TearSide",
                    new Vector2(half, DistanceBarHeight), tearSide);
                right.anchorMin = new Vector2(0.5f, 0.5f);
                right.anchorMax = new Vector2(0.5f, 0.5f);
                right.pivot = new Vector2(0.5f, 0.5f);
                right.anchoredPosition = new Vector2(half * 0.5f, 0f);

                // 마커는 바보다 높게 만들어 위아래로 삐져나오게 한다. 4 px 안에 두면 묻힌다.
                RectTransform marker = CreateUiImage(root, "Marker",
                    new Vector2(DistanceMarkerWidth, DistanceMarkerHeight),
                    VoyageAssetFactory.ParseColor(HudCurrentHex));
                marker.anchorMin = new Vector2(0.5f, 0.5f);
                marker.anchorMax = new Vector2(0.5f, 0.5f);
                marker.pivot = new Vector2(0.5f, 0.5f);

                root.gameObject.SetActive(false);
                rings.distanceBars.Add(new TargetRingIndicator.DistanceBar
                {
                    root = root,
                    marker = marker,
                    markerImage = marker.GetComponent<Image>(),
                    contactSideImage = left.GetComponent<Image>(),
                    tearSideImage = right.GetComponent<Image>(),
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
