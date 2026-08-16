using System;
using System.IO;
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
