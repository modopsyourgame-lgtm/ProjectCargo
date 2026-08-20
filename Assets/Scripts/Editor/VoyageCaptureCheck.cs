using System;
using System.IO;
using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// Voyage 씬을 오프스크린으로 렌더링해 PNG로 저장한다.
    /// 색이 지정한 hex대로 나오는지, 글자가 뒤집히지 않았는지 같은 렌더링 결과는
    /// 코드만 읽어서는 확정할 수 없어서 실제 픽셀을 뽑아 확인한다.
    /// </summary>
    public static class VoyageCaptureCheck
    {
        private const string ScenePath = "Assets/Scenes/Voyage.unity";
        private const int Width = 1600;
        private const int Height = 900;

        /// <summary>전투 무대를 3인칭 카메라 시점으로 렌더한다.</summary>
        [MenuItem("Tools/Voyage/Capture Combat Screenshot")]
        public static void CaptureCombat()
        {
            string outputPath = Environment.GetEnvironmentVariable("VOYAGE_CAPTURE_PATH");
            if (string.IsNullOrEmpty(outputPath))
            {
                outputPath = Path.Combine(Path.GetTempPath(), "combat_capture.png");
            }

            EditorSceneManager.OpenScene("Assets/Scenes/Sea.unity", OpenSceneMode.Single);

            var camera = UnityEngine.Object.FindFirstObjectByType<Camera>();
            if (camera == null)
            {
                Debug.LogError("[캡처] 전투 카메라를 찾지 못했다.");
                return;
            }

            // 씬을 다시 짓지 않고 배치 후보를 비교할 수 있게 환경변수로 덮어쓴다.
            var rig = UnityEngine.Object.FindFirstObjectByType<ProjectCargo.Combat.CombatCameraRig>();
            if (rig != null)
            {
                rig.distanceBehind = ReadOverride("VOYAGE_CAM_DIST", rig.distanceBehind);
                rig.height = ReadOverride("VOYAGE_CAM_HEIGHT", rig.height);
                rig.pitch = ReadOverride("VOYAGE_CAM_PITCH", rig.pitch);
                rig.sternOffset = ReadOverride("VOYAGE_CAM_STERN", rig.sternOffset);
                rig.Apply();
                Debug.Log($"[캡처] 카메라 기준점 {rig.sternOffset:F0} / 거리 {rig.distanceBehind:F0} / " +
                          $"높이 {rig.height:F0} / 각도 {rig.pitch:F0}° → 위치 " +
                          $"({rig.transform.position.x:F0}, {rig.transform.position.y:F0}, {rig.transform.position.z:F0})");
            }

            // 조타 지연이 보이도록 목표와 현재를 어긋나게 만들어 둔다.
            // 우현 최대를 지시한 지 1.2초 지난 시점, 속도는 75%로 내린 직후 상태.
            var helm = UnityEngine.Object.FindFirstObjectByType<ProjectCargo.Combat.CombatShipController>();
            var indicator = UnityEngine.Object.FindFirstObjectByType<ProjectCargo.Combat.CombatHelmIndicator>();
            var squad = UnityEngine.Object.FindFirstObjectByType<ProjectCargo.Combat.PirateSquad>();
            if (helm != null)
            {
                helm.RestoreHull();
                helm.ResetToCruise();
                helm.ChangeSpeedStage(-1);
                // 캡처는 매번 같은 그림이 나와야 이미지와 로그를 대조할 수 있다.
                if (squad != null)
                {
                    squad.sectorSeed = 1;
                    squad.Spawn();
                }

                // 보트가 붙을 때까지는 타를 중앙에 둔다. 돌려 두면 배가 화면에서 벗어난다.
                float seconds = ReadOverride("VOYAGE_BOAT_SECONDS", 0f);
                int steps = Mathf.RoundToInt(seconds * 60f);
                for (int i = 0; i < steps; i++)
                {
                    helm.Advance(1f / 60f);
                    squad?.Advance(1f / 60f);
                }

                // 그다음 우현을 지시하고 1.2초만 흘려 타각 지연을 눈에 보이게 만든다.
                helm.SetRudderInput(1f);
                for (int i = 0; i < 72; i++)
                {
                    helm.Advance(1f / 60f);
                    squad?.Advance(1f / 60f);
                }

                Debug.Log($"[캡처] 조타 상태 — 타각 현재 {helm.CurrentRudder:F2} / 목표 {helm.TargetRudder:F2} / " +
                          $"속도 {helm.CurrentSpeed:F1} → {helm.TargetSpeed:F1} m/s");

                if (squad != null)
                {
                    int alongside = 0;
                    float nearest = float.PositiveInfinity;
                    foreach (ProjectCargo.Combat.PirateBoat boat in squad.AliveBoats)
                    {
                        if (boat.IsAlongside) { alongside++; }
                        nearest = Mathf.Min(nearest, boat.DistanceToSlot);
                    }
                    Debug.Log($"[캡처] 보트 {seconds:F0}초 경과 — 붙은 보트 {alongside}척 / " +
                              $"가장 가까운 보트 슬롯까지 {nearest:F0} m");
                }

                // 궤적선은 0.08초만 보인다. 접근 시뮬 동안에는 사격을 돌리지 않고
                // 마지막에 한 번만 쏘게 해서 네 명의 궤적이 전부 화면에 남게 한다.
                // 갈고리·게이지 상태까지 보려면 승선 시스템도 함께 굴려야 한다.
                var boarding = UnityEngine.Object.FindFirstObjectByType<ProjectCargo.Combat.BoardingSystem>();
                if (boarding != null && ReadOverride("VOYAGE_BOARDING", 0f) > 0f)
                {
                    boarding.ResetSystem();
                    float boardingSeconds = ReadOverride("VOYAGE_BOARDING", 0f);
                    int boardingSteps = Mathf.RoundToInt(boardingSeconds * 60f);
                    for (int i = 0; i < boardingSteps; i++)
                    {
                        helm.Advance(1f / 60f);
                        squad?.Advance(1f / 60f);
                        boarding.Advance(1f / 60f);
                    }
                    Debug.Log($"[캡처] 승선 {boardingSeconds:F0}초 — 갈고리 {boarding.ActiveHookCount}개 / " +
                              $"약탈 {boarding.RaidCount}회");
                }

                var team = UnityEngine.Object.FindFirstObjectByType<ProjectCargo.Combat.SecurityTeam>();
                if (team != null)
                {
                    team.randomSeed = 1;
                    team.ResetTeam();
                    team.Advance(1f / 60f);

                    int firing = 0;
                    foreach (ProjectCargo.Combat.SecurityGuard g in team.guards)
                    {
                        if (g.CurrentTarget != null) { firing++; }
                    }
                    Debug.Log($"[캡처] 보안관 {team.guards.Count}명 중 표적 확보 {firing}명 / 발사 {team.TotalShots}발");
                }

                // 에디터에서는 리그의 LateUpdate가 돌지 않으므로 배를 움직인 뒤 직접 맞춰 준다.
                rig?.Apply();

                // 수동 조준 화면. 1이면 조준만, 2면 한 발 쏴서 명중 표시까지 남긴다.
                float manualMode = ReadOverride("VOYAGE_MANUAL", 0f);
                var manual = UnityEngine.Object.FindFirstObjectByType<ProjectCargo.Combat.ManualAiming>();
                if (manual != null && manualMode > 0f && squad != null)
                {
                    manual.ResetAiming();
                    manual.SetManual(true);

                    ProjectCargo.Combat.PirateBoat aimAt = null;
                    float best = float.PositiveInfinity;
                    foreach (ProjectCargo.Combat.PirateBoat boat in squad.AliveBoats)
                    {
                        Vector3 vp = camera.WorldToViewportPoint(boat.transform.position);
                        if (vp.z > 0f && vp.z < best) { best = vp.z; aimAt = boat; }
                    }

                    if (aimAt != null)
                    {
                        Vector3 vp = camera.WorldToViewportPoint(aimAt.transform.position);
                        manual.AimViewport = new Vector2(vp.x, vp.y);
                        manual.Advance(1f / 60f, firePressed: manualMode >= 2f);
                        Debug.Log($"[캡처] 수동 조준 — 표적 {(manual.AimTarget != null ? manual.AimTarget.name : "없음")} / " +
                                  $"발사 {manual.ShotsFired}발");
                    }
                }
            }

            // Overlay 캔버스는 RenderTexture에 안 잡힌다. 캡처 동안만 카메라 모드로 돌린다.
            var hudCanvas = UnityEngine.Object.FindFirstObjectByType<Canvas>();
            if (hudCanvas != null)
            {
                hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                hudCanvas.worldCamera = camera;
                hudCanvas.planeDistance = 1f;
            }

            if (indicator != null)
            {
                indicator.Refresh();
            }

            var offscreen = UnityEngine.Object.FindFirstObjectByType<ProjectCargo.Combat.OffscreenTargetIndicator>();
            if (offscreen != null)
            {
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(offscreen.area);
                offscreen.Refresh();

                var ringIndicator = UnityEngine.Object.FindFirstObjectByType<ProjectCargo.Combat.TargetRingIndicator>();
                ringIndicator?.Refresh();

                // 재생 없이 뽑으므로 LateUpdate에 기대는 표시들은 직접 한 번 돌린다.
                foreach (var board in UnityEngine.Object.FindObjectsByType<ProjectCargo.Combat.Billboard>(
                             FindObjectsSortMode.None))
                {
                    board.targetCamera = camera;
                    board.Apply();
                }

                foreach (var guardState in UnityEngine.Object.FindObjectsByType<ProjectCargo.Combat.GuardStateIndicator>(
                             FindObjectsSortMode.None))
                {
                    guardState.Refresh();
                }

                // 배치모드에서는 LateUpdate가 돌지 않아 수면이 평평한 채로 찍힌다.
                foreach (var surface in UnityEngine.Object.FindObjectsByType<ProjectCargo.Combat.SeaSurface>(
                             FindObjectsSortMode.None))
                {
                    surface.Displace(12.3f);
                }

                var alert = UnityEngine.Object.FindFirstObjectByType<ProjectCargo.Combat.BoardingAlert>();
                alert?.Refresh(0f);

                UnityEngine.Object.FindFirstObjectByType<ProjectCargo.Combat.HookGaugeIndicator>()?.Refresh();
                UnityEngine.Object.FindFirstObjectByType<ProjectCargo.Combat.GuardStatusIndicator>()?.Refresh();

                // 에디터에서는 UI 그래픽이 자동으로 리빌드되지 않아 메시가 비어 있다.
                foreach (RectTransform marker in offscreen.markers)
                {
                    marker?.GetComponent<UnityEngine.UI.Graphic>()?.SetAllDirty();
                }
                if (ringIndicator != null)
                {
                    foreach (RectTransform ring in ringIndicator.rings)
                    {
                        ring?.GetComponent<UnityEngine.UI.Graphic>()?.SetAllDirty();
                    }
                }
                Canvas.ForceUpdateCanvases();

                int activeRings = 0;
                if (ringIndicator != null)
                {
                    foreach (RectTransform ring in ringIndicator.rings)
                    {
                        if (ring != null && ring.gameObject.activeSelf) { activeRings++; }
                    }
                }
                Debug.Log($"[캡처] 표적 링 {activeRings}개 표시");

                int boatIndex = 0;
                foreach (ProjectCargo.Combat.PirateBoat boat in squad.AliveBoats)
                {
                    Vector3 vp = camera.WorldToViewportPoint(boat.transform.position);
                    bool inside = vp.z > 0f && vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f;
                    Debug.Log($"[캡처] 보트 {boatIndex} 뷰포트 ({vp.x:F2}, {vp.y:F2}) 거리 {vp.z:F0} m / " +
                              $"화면 안 {inside} / 붙음 {boat.IsAlongside}");
                    boatIndex++;
                }

                int active = 0;
                foreach (RectTransform marker in offscreen.markers)
                {
                    if (marker != null && marker.gameObject.activeSelf) { active++; }
                }

                var first = squad != null && squad.boats.Count > 0 ? squad.boats[0] : null;
                Vector3 viewport = first != null
                    ? camera.WorldToViewportPoint(first.transform.position)
                    : Vector3.zero;
                Debug.Log($"[캡처] 마커 영역 {offscreen.area.rect.size} / 활성 마커 {active}개 / " +
                          $"0번 보트 뷰포트 ({viewport.x:F2}, {viewport.y:F2}, {viewport.z:F0})");
            }

            var texture = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
            if (!TryRender(camera, texture))
            {
                UnityEngine.Object.DestroyImmediate(texture);
                return;
            }

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = texture;
            var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            image.Apply();
            RenderTexture.active = previous;

            File.WriteAllBytes(outputPath, image.EncodeToPNG());
            Debug.Log($"[캡처] 전투 화면 저장: {outputPath}");

            UnityEngine.Object.DestroyImmediate(image);
            UnityEngine.Object.DestroyImmediate(texture);
        }

        [MenuItem("Tools/Voyage/Capture Voyage Screenshot")]
        public static void Capture()
        {
            string outputPath = Environment.GetEnvironmentVariable("VOYAGE_CAPTURE_PATH");
            if (string.IsNullOrEmpty(outputPath))
            {
                outputPath = Path.Combine(Path.GetTempPath(), "voyage_capture.png");
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            var camera = UnityEngine.Object.FindFirstObjectByType<Camera>();
            if (camera == null)
            {
                Debug.LogError("[캡처] 카메라를 찾지 못했다.");
                return;
            }

            // 진행 중 상태를 보려면 배를 절반쯤 보내 두 구간이 다 보이게 해야 한다.
            var ship = UnityEngine.Object.FindFirstObjectByType<ShipController>();
            var route = UnityEngine.Object.FindFirstObjectByType<VoyageRoute>();
            var renderer = UnityEngine.Object.FindFirstObjectByType<RouteRenderer>();
            if (ship != null && route != null && renderer != null)
            {
                ship.ResetToStart();
                while (ship.TraveledDistance < route.Distance * 0.45f)
                {
                    ship.Advance(1f / 60f);
                }

                RebuildRouteForPreview(route, renderer, ship.TraveledDistance);
            }

            // Overlay 캔버스는 RenderTexture에 그려지지 않는다. 캡처 동안만 카메라 모드로 돌려
            // HUD도 같이 확인한다. 씬은 저장하지 않으므로 파일에는 영향이 없다.
            var canvas = UnityEngine.Object.FindFirstObjectByType<Canvas>();
            if (canvas != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1f;
            }

            var texture = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 1,
            };

            if (!TryRender(camera, texture))
            {
                UnityEngine.Object.DestroyImmediate(texture);
                return;
            }

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = texture;

            var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            image.Apply();

            RenderTexture.active = previous;

            File.WriteAllBytes(outputPath, image.EncodeToPNG());
            Debug.Log($"[캡처] 저장 완료: {outputPath}");

            ReportPixel(image, "화면 좌상단 바깥(배경)", 8, Height - 8);
            ReportPixel(image, "화면 중앙(바다)", Width / 2, Height / 2);

            UnityEngine.Object.DestroyImmediate(image);
            UnityEngine.Object.DestroyImmediate(texture);
        }

        /// <summary>
        /// 에디터에서는 RouteRenderer의 Awake가 돌지 않아 항로 메시가 진행도 0 상태로 남아 있다.
        /// 캡처용으로 현재 진행도에 맞는 메시를 임시로 만들어 끼운다.
        /// </summary>
        private static void RebuildRouteForPreview(VoyageRoute route, RouteRenderer renderer, float traveled)
        {
            var traveledVertices = new System.Collections.Generic.List<Vector3>();
            var traveledTriangles = new System.Collections.Generic.List<int>();
            VoyageMeshFactory.AppendQuad(
                traveledVertices, traveledTriangles,
                route.StartPoint, route.StartPoint + route.Direction * traveled, renderer.lineWidth);

            var remainingVertices = new System.Collections.Generic.List<Vector3>();
            var remainingTriangles = new System.Collections.Generic.List<int>();
            VoyageMeshFactory.AppendDashes(
                remainingVertices, remainingTriangles, route.StartPoint, route.Direction,
                traveled, route.Distance, renderer.dashLength, renderer.gapLength, renderer.lineWidth);

            var traveledMesh = new Mesh { name = "Capture_Traveled" };
            VoyageMeshFactory.Fill(traveledMesh, traveledVertices, traveledTriangles);
            renderer.traveledFilter.sharedMesh = traveledMesh;

            var remainingMesh = new Mesh { name = "Capture_Remaining" };
            VoyageMeshFactory.Fill(remainingMesh, remainingVertices, remainingTriangles);
            renderer.remainingFilter.sharedMesh = remainingMesh;
        }

        private static float ReadOverride(string variableName, float fallback)
        {
            string raw = Environment.GetEnvironmentVariable(variableName);
            return !string.IsNullOrEmpty(raw) && float.TryParse(raw, out float value) ? value : fallback;
        }

        /// <summary>
        /// 경유점을 크게 꺾어 놓고 그 코너를 확대해 찍는다.
        /// 폴리라인은 구간마다 사각형을 이어 붙이므로 바깥쪽에 홈이 남는데,
        /// 실제로 보이는 크기인지는 값으로 잴 수 없어 그림으로 확인해야 한다.
        /// </summary>
        [MenuItem("Tools/Voyage/Capture Route Corner")]
        public static void CaptureRouteCorner()
        {
            string outputPath = Environment.GetEnvironmentVariable("VOYAGE_CAPTURE_PATH");
            if (string.IsNullOrEmpty(outputPath))
            {
                outputPath = Path.Combine(Path.GetTempPath(), "route_corner.png");
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            var route = UnityEngine.Object.FindFirstObjectByType<VoyageRoute>();
            var renderer = UnityEngine.Object.FindFirstObjectByType<RouteRenderer>();
            var ship = UnityEngine.Object.FindFirstObjectByType<ShipController>();
            var camera = UnityEngine.Object.FindFirstObjectByType<Camera>();
            if (route == null || renderer == null || camera == null)
            {
                Debug.LogError("[캡처] 항로 구성 요소를 찾지 못했다.");
                return;
            }

            // 90도에 가깝게 꺾어 홈이 가장 커지는 상황을 만든다.
            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            // 코너가 대시 사이 빈틈에 놓이면 홈이 아예 안 보인다. 최악의 경우를 봐야 하므로
            // 꼭짓점까지의 호 길이가 대시 한가운데에 오도록 옆으로 밀어 가며 맞춘다.
            float period = renderer.dashLength + renderer.gapLength;
            float wanted = renderer.dashLength * 0.5f;
            Vector3 corner = Vector3.Lerp(start, end, 0.5f) + new Vector3(0f, 0f, 700f);
            float bestError = float.PositiveInfinity;
            Vector3 bestCorner = corner;

            for (int i = 0; i < 400; i++)
            {
                Vector3 candidate = Vector3.Lerp(start, end, 0.5f) + new Vector3(0f, 0f, 700f + i * 0.25f);
                route.SetWaypoints(new[] { candidate });

                float phase = route.CumulativeDistances[1] % period;
                float error = Mathf.Abs(phase - wanted);
                if (error < bestError)
                {
                    bestError = error;
                    bestCorner = candidate;
                }
            }

            corner = bestCorner;
            route.SetWaypoints(new[] { corner });
            Debug.Log($"[캡처] 코너 위상 — 꼭짓점까지 {route.CumulativeDistances[1]:F1} unit, " +
                      $"주기 {period:F1} 안에서 {route.CumulativeDistances[1] % period:F1} " +
                      $"(대시 한가운데 {wanted:F1} 목표, 오차 {bestError:F2})");

            // 배는 출발지에 두고 항로 전체가 점선으로 남게 한다.
            if (ship != null)
            {
                ship.ResetToStart();
            }

            // 재생 중이 아니면 RouteRenderer의 런타임 메시가 없다(Awake가 안 돈다).
            // 같은 팩토리로 직접 구워 필터에 끼운다 — 재생 때 나오는 것과 같은 형상이다.
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            VoyageMeshFactory.AppendPolylineDashes(
                vertices, triangles, route.Points, route.CumulativeDistances,
                0f, route.Distance, renderer.dashLength, renderer.gapLength, renderer.lineWidth);

            var dashMesh = new Mesh { name = "RouteCornerPreview" };
            VoyageMeshFactory.Fill(dashMesh, vertices, triangles);
            renderer.remainingFilter.sharedMesh = dashMesh;

            var emptyMesh = new Mesh { name = "RouteCornerEmpty" };
            renderer.traveledFilter.sharedMesh = emptyMesh;

            // 코너를 화면 가운데에 두고 바짝 당긴다.
            camera.orthographicSize = 120f;
            camera.transform.position = new Vector3(corner.x, camera.transform.position.y, corner.z);
            camera.rect = new Rect(0f, 0f, 1f, 1f);

            var texture = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 1,
            };

            if (!TryRender(camera, texture))
            {
                UnityEngine.Object.DestroyImmediate(texture);
                return;
            }

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = texture;

            var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            image.Apply();
            RenderTexture.active = previous;

            File.WriteAllBytes(outputPath, image.EncodeToPNG());

            float angle = Vector3.Angle(corner - start, end - corner);
            Debug.Log($"[캡처] 코너 저장 완료: {outputPath} / 꺾인 각 {angle:F0}° / " +
                      $"카메라 size {camera.orthographicSize:F0} (선 굵기 {renderer.lineWidth:F1} unit)");

            ReportPixel(image, "코너 바깥쪽", Width / 2 + 40, Height / 2 + 40);
            ReportPixel(image, "코너 안쪽", Width / 2 - 40, Height / 2 - 40);
            ReportPixel(image, "선 위", Width / 2, Height / 2);

            UnityEngine.Object.DestroyImmediate(image);
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(dashMesh);
            UnityEngine.Object.DestroyImmediate(emptyMesh);

            route.ClearWaypoints();
        }

        private static bool TryRender(Camera camera, RenderTexture texture)
        {
            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = texture };
            if (RenderPipeline.SupportsRenderRequest(camera, request))
            {
                RenderPipeline.SubmitRenderRequest(camera, request);
                return true;
            }

            Debug.LogError("[캡처] URP 렌더 요청이 지원되지 않는다.");
            return false;
        }

        private static void ReportPixel(Texture2D image, string label, int x, int y)
        {
            Color32 pixel = image.GetPixel(x, y);
            Debug.Log($"[캡처] {label} = #{pixel.r:X2}{pixel.g:X2}{pixel.b:X2}");
        }
    }
}
