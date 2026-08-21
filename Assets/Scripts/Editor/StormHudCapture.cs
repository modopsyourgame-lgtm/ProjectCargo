using System.IO;
using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 폭풍 화면을 뽑는다. 좋은 각도와 나쁜 각도를 각각 한 장씩.
    ///
    /// 손상률 표시가 조작에 따라 실제로 움직이는지는 두 장을 나란히 놓아야 보인다.
    /// 값이 같아 보이면 표시가 죽어 있다는 뜻이다.
    /// </summary>
    public static class StormHudCapture
    {
        private const int Width = 1600;
        private const int Height = 900;

        [MenuItem("Tools/Voyage/Capture Storm Screens")]
        public static void Capture()
        {
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Single);

            var stage = Object.FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);
            var rig = Object.FindFirstObjectByType<CombatCameraRig>(FindObjectsInactive.Include);
            if (stage == null || stage.storm == null || rig == null)
            {
                Debug.LogError("[폭풍캡처] 컴포넌트를 찾지 못했다.");
                return;
            }

            string folder = Path.Combine(Path.GetTempPath(), "storm");
            Directory.CreateDirectory(folder);

            // 좋은 각도 — 최적권 안(파도와 15°, 속도 50%)
            Shoot(stage, rig, folder, "storm_good.png", targetAngle: 15f, speedFraction: 0.5f);

            // 나쁜 각도 — 옆구리로 받는다(파도와 90°, 속도 100%)
            Shoot(stage, rig, folder, "storm_bad.png", targetAngle: 90f, speedFraction: 1f);
        }

        private static void Shoot(
            SeaStage stage, CombatCameraRig rig, string folder, string fileName,
            float targetAngle, float speedFraction)
        {
            StormRun storm = stage.storm;
            CombatShipController helm = stage.helm;

            stage.EndCombat();
            stage.BeginStorm();

            helm.RestoreHull();
            helm.transform.rotation = Quaternion.identity;
            helm.ResetToCruise();
            helm.SetSpeedDirect(helm.maxSpeed * speedFraction);

            // 폭풍 한가운데로. 절반쯤 건넌 상태에서 잡는다.
            storm.Advance(0.0001f);
            int guard = 0;
            while (storm.Progress < 0.5f && guard++ < 100000)
            {
                storm.Advance(0.05f);
                helm.SetSpeedDirect(helm.maxSpeed * speedFraction);
            }

            // 파도와 원하는 각을 이루도록 뱃머리를 세운다.
            float sign = Mathf.Sign(Mathf.DeltaAngle(storm.ExitHeading, storm.WaveHeading));
            helm.transform.rotation =
                Quaternion.Euler(0f, storm.WaveHeading - sign * targetAngle, 0f);
            helm.SetSpeedDirect(helm.maxSpeed * speedFraction);

            rig.Apply();

            var indicator = Object.FindFirstObjectByType<StormIndicator>(FindObjectsInactive.Include);
            indicator?.Refresh();

            // 배치모드에서는 Update가 돌지 않아 타각·속도 표시가 옛 값 그대로 찍힌다.
            foreach (var helmHud in Object.FindObjectsByType<CombatHelmIndicator>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                helmHud.Refresh();
            }

            foreach (var hull in Object.FindObjectsByType<HullIndicator>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                hull.ResetIndicator();
            }

            foreach (var surface in Object.FindObjectsByType<SeaSurface>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                surface.Displace(12.3f);
            }

            Debug.Log($"[폭풍캡처] {fileName} — 파도와 {storm.AngleToWaves:F0}° / " +
                      $"속도 {helm.CurrentSpeed:F1} m/s / 손상률 {storm.DamageRate:F3}/초 / " +
                      $"진행 {storm.Progress * 100f:F0}% / 선체 {helm.HullIntegrity:F0}");

            string path = Path.Combine(folder, fileName);
            Render(rig.GetComponent<Camera>(), path);
            Debug.Log($"[폭풍캡처] 저장: {path}");
        }

        /// <summary>
        /// Overlay 캔버스는 RenderTexture에 잡히지 않는다. 캡처 동안만 카메라 모드로 돌린다.
        /// </summary>
        private static void Render(Camera camera, string path)
        {
            var canvases = Object.FindObjectsByType<Canvas>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            var modes = new RenderMode[canvases.Length];

            for (int i = 0; i < canvases.Length; i++)
            {
                modes[i] = canvases[i].renderMode;
                canvases[i].renderMode = RenderMode.ScreenSpaceCamera;
                canvases[i].worldCamera = camera;
                canvases[i].planeDistance = 1f;
            }

            Canvas.ForceUpdateCanvases();

            var texture = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);

            camera.targetTexture = texture;
            camera.Render();
            camera.targetTexture = null;

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = texture;
            image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            image.Apply();
            RenderTexture.active = previous;

            File.WriteAllBytes(path, image.EncodeToPNG());

            for (int i = 0; i < canvases.Length; i++)
            {
                canvases[i].renderMode = modes[i];
            }

            Object.DestroyImmediate(image);
            Object.DestroyImmediate(texture);
        }
    }
}
