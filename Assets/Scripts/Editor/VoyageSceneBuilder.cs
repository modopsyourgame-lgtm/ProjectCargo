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
        private const string SeaHex = "#0E2A47";
        private const string BackgroundHex = "#081A2E";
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

        private const string CombatSceneName = "Combat";
        private const float FadeDuration = 0.5f;

        // 명세에 "항로 위 지정 지점"이라고만 되어 있어 항로를 넷으로 나눈 지점을 임시로 잡았다.
        // 인스펙터(PirateEventScheduler)에서 바꿀 수 있다.
        private static readonly float[] PirateTriggerProgress = { 0.25f, 0.5f, 0.75f };

        private const float BaseSpeed = 1f;
        private static readonly float[] SpeedSteps = { 1f, 2f, 4f, 8f };

        // 이동은 넘기는 게 이 게임의 전제라 최대 배속이 기본값이다.
        private const int StartSpeedIndex = 3;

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
        private const float HudMargin = 16f;

        // ── 높이 레이어 (겹침 순서) ─────────────────────────────────────
        private const float RouteHeight = 0.05f * VisualScale;                    // 1.05
        private const float PortHeight = 0.10f * VisualScale;                     // 2.10
        private const float ShipHeight = 0.20f * VisualScale;                     // 4.19
        private const float LabelHeight = 0.30f * VisualScale;                    // 6.29

        [MenuItem("Tools/Voyage/Rebuild Voyage Scene")]
        public static void BuildVoyageScene()
        {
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

            PortMarker portA = CreatePort(PortAName, PortAPosition, materials, font, ringMesh, dotMesh);
            PortMarker portB = CreatePort(PortBName, PortBPosition, materials, font, ringMesh, dotMesh);

            var routeObject = new GameObject("Route");
            VoyageRoute route = routeObject.AddComponent<VoyageRoute>();
            route.origin = portA;
            route.destination = portB;
            route.lineHeight = RouteHeight;

            var systemsObject = new GameObject("Systems");
            TimeAccelerator accelerator = systemsObject.AddComponent<TimeAccelerator>();
            accelerator.steps = SpeedSteps;
            accelerator.startIndex = StartSpeedIndex;

            VoyageEventHub eventHub = systemsObject.AddComponent<VoyageEventHub>();
            eventHub.timeAccelerator = accelerator;

            ShipController ship = CreateShip(route, accelerator, eventHub, materials);

            CombatSession combatSession = systemsObject.AddComponent<CombatSession>();
            combatSession.ship = ship;
            combatSession.timeAccelerator = accelerator;
            combatSession.mapCameraObject = camera.gameObject;
            combatSession.combatSceneName = CombatSceneName;
            combatSession.fadeImage = CreateFadeOverlay();
            combatSession.fadeDuration = FadeDuration;

            ContractSummary summary = systemsObject.AddComponent<ContractSummary>();
            summary.ship = ship;
            summary.timeAccelerator = accelerator;
            summary.combatSession = combatSession;
            combatSession.summary = summary;

            CreateContractResultPanel(systemsObject, summary, route, font);

            PirateEventScheduler scheduler = systemsObject.AddComponent<PirateEventScheduler>();
            scheduler.ship = ship;
            scheduler.route = route;
            scheduler.eventHub = eventHub;
            scheduler.combatSession = combatSession;
            scheduler.triggerProgress = PirateTriggerProgress;

            // 테스트 전용. 정식 빌드에서는 이 한 줄과 Assets/Scripts/TestOnly 폴더를 지우면 된다.
            VoyageTestShortcuts shortcuts = systemsObject.AddComponent<VoyageTestShortcuts>();
            shortcuts.ship = ship;
            shortcuts.route = route;
            shortcuts.scheduler = scheduler;
            shortcuts.combatSession = combatSession;
            shortcuts.enableShortcuts = true;
            RouteRenderer routeRenderer = CreateRouteRenderer(routeObject, route, ship, materials);

            combatSession.sailingHudObject = CreateHud(ship, accelerator, font);

            TopDownCameraController cameraController = camera.gameObject.AddComponent<TopDownCameraController>();
            cameraController.targetCamera = camera;
            cameraController.route = route;
            cameraController.minSize = CameraMinSize;
            cameraController.maxSize = CameraMaxSize;
            cameraController.stepPerNotch = CameraZoomStep;
            cameraController.mapCenter = Vector2.zero;
            cameraController.mapHalfSize = MapSize / 2f;
            cameraController.focusMargin = CameraFocusMargin;

            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterInBuildSettings();
            AssetDatabase.SaveAssets();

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
            int combatLayer = VoyageAssetFactory.EnsureLayer(CombatSceneBuilder.CombatLayerName);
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

        private static GameObject CreateHud(ShipController ship, TimeAccelerator accelerator, TMP_FontAsset font)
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

            TextMeshProUGUI body = CreateUguiText(panelObject.transform, "Body", HudBodyFontSize, font);
            body.alignment = TextAlignmentOptions.TopLeft;
            body.text = "남은 거리   0.0 unit\n남은 시간   00:00\n현재 속도   0.0 unit/s";

            VoyageHud hud = canvasObject.AddComponent<VoyageHud>();
            hud.ship = ship;
            hud.timeAccelerator = accelerator;
            hud.bodyText = body;
            hud.speedMultiplierText = multiplier;
            return canvasObject;
        }

        /// <summary>
        /// 전환용 검정 오버레이. HUD 캔버스와 분리하고 sortingOrder를 높여
        /// 페이드가 항상 모든 UI 위를 덮게 한다.
        /// </summary>
        // 정박 결과 패널. 해도 톤(#0E2A47)에 주황 테두리로, 항구·배속 표시와 같은 계열을 쓴다.
        // 수지가 위, 시간·전투 요약이 아래다 — 계약의 결론이 먼저 읽혀야 한다.
        private const float ResultPanelWidth = 560f;
        private const float ResultPanelHeight = 600f;
        private const float ResultPanelPadding = 28f;
        private const float ResultTitleSize = 32f;
        private const float ResultLedgerSize = 20f;
        private const float ResultBodySize = 16f;
        private const float ResultHintSize = 14f;
        private const float ResultBorder = 2f;
        private const string ResultPanelHex = "#0E2A47";
        private const string ResultAccentHex = "#FFA23A";

        // 수지 영역의 높이. 8줄에 순수익 한 줄이 1.7배라 넉넉히 잡는다.
        private const float ResultLedgerHeight = 300f;

        // 수입 / 지출 / 순수익(흑자) 색.
        private const string LedgerIncomeHex = "#FFFFFF";
        private const string LedgerExpenseHex = "#C23A3A";
        private const string LedgerProfitHex = "#A3DAFF";
        private const float LedgerTotalScale = 170f;

        /// <summary>
        /// 정박 결과를 화면 가운데에 띄우는 패널. 처음에는 꺼져 있다.
        /// 전환 페이드(sortingOrder 100)보다 아래에 둬야 암전이 결과를 덮지 않는다.
        /// </summary>
        private static void CreateContractResultPanel(
            GameObject systemsObject, ContractSummary summary, VoyageRoute route, TMP_FontAsset font)
        {
            var canvasObject = new GameObject("Result Canvas");
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 90;

            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            // 테두리를 별도 이미지로 두고 그 안에 본체를 넣는다. Image만으로는 외곽선이 안 나온다.
            var borderObject = new GameObject("Panel", typeof(RectTransform));
            borderObject.transform.SetParent(canvasObject.transform, false);

            var borderRect = (RectTransform)borderObject.transform;
            borderRect.anchorMin = new Vector2(0.5f, 0.5f);
            borderRect.anchorMax = new Vector2(0.5f, 0.5f);
            borderRect.pivot = new Vector2(0.5f, 0.5f);
            borderRect.sizeDelta = new Vector2(ResultPanelWidth, ResultPanelHeight);
            borderRect.anchoredPosition = Vector2.zero;

            Image border = borderObject.AddComponent<Image>();
            border.color = ParseColor(ResultAccentHex);
            border.raycastTarget = false;

            var backObject = new GameObject("Background", typeof(RectTransform));
            backObject.transform.SetParent(borderObject.transform, false);

            var backRect = (RectTransform)backObject.transform;
            backRect.anchorMin = Vector2.zero;
            backRect.anchorMax = Vector2.one;
            backRect.offsetMin = new Vector2(ResultBorder, ResultBorder);
            backRect.offsetMax = new Vector2(-ResultBorder, -ResultBorder);

            Color panelColor = ParseColor(ResultPanelHex);
            panelColor.a = 0.92f;

            Image background = backObject.AddComponent<Image>();
            background.color = panelColor;
            background.raycastTarget = false;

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

            ContractResultPanel panel = systemsObject.AddComponent<ContractResultPanel>();
            panel.summary = summary;
            panel.ledger = ledger;
            panel.panelRoot = borderObject;
            panel.titleText = title;
            panel.ledgerLabelText = ledgerLabels;
            panel.ledgerAmountText = ledgerAmounts;
            panel.bodyText = body;
            panel.hintText = hint;
            panel.incomeColor = ParseColor(LedgerIncomeHex);
            panel.expenseColor = ParseColor(LedgerExpenseHex);
            panel.profitColor = ParseColor(LedgerProfitHex);
            panel.totalScale = LedgerTotalScale;

            borderObject.SetActive(false);
        }

        /// <summary>부모를 가득 채우되 네 방향으로 여백을 준다.</summary>
        private static void Stretch(RectTransform rect, float left, float right, float top, float bottom)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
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

            const string hudCharacters = "남은거리시간속도현재정박완료unit/s0123456789.:x ";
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
