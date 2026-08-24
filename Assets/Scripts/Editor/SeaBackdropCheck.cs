using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 3인칭 화면이 실제로 무엇을 담고 있는지 잰다.
    ///
    /// 배경을 만들기 전에 이걸 먼저 알아야 한다 — 수평선이 화면에 없으면
    /// 하늘을 아무리 잘 만들어도 한 픽셀도 보이지 않는다.
    /// </summary>
    [NotACheck("판정을 내지 않는다. 배경을 만들기 전에 3인칭 화면이 무엇을 담는지 재는 도구다")]
    public static class SeaBackdropCheck
    {
        [MenuItem("Tools/Voyage/Run Sea Backdrop Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Single);

            var rig = Object.FindFirstObjectByType<CombatCameraRig>();
            var camera = rig != null ? rig.GetComponent<Camera>() : null;
            if (rig == null || camera == null)
            {
                Debug.LogError("[배경검증] 카메라 리그를 찾지 못했다.");
                return;
            }

            float pitch = rig.pitch;
            float halfFov = camera.fieldOfView * 0.5f;

            // 화면 위쪽 끝 광선이 수평선보다 아래를 향하면 하늘은 한 픽셀도 안 나온다.
            float topRayBelowHorizon = pitch - halfFov;
            bool skyVisible = topRayBelowHorizon <= 0f;

            float nearWater = rig.height / Mathf.Tan((pitch + halfFov) * Mathf.Deg2Rad);
            float farWater = topRayBelowHorizon > 0.01f
                ? rig.height / Mathf.Tan(topRayBelowHorizon * Mathf.Deg2Rad)
                : float.PositiveInfinity;

            Debug.Log($"[배경검증] 카메라 — 높이 {rig.height:F0} m / 뒤로 {rig.distanceBehind:F0} m / " +
                      $"내려보기 {pitch:F0}° / FOV {camera.fieldOfView:F0}° (수직 반각 {halfFov:F0}°)");
            Debug.Log($"[배경검증] 화면 위쪽 끝 광선 — 수평선보다 {topRayBelowHorizon:F0}° 아래 / " +
                      $"하늘 보임 {(skyVisible ? "예" : "아니오")}");
            Debug.Log($"[배경검증] 보이는 물 범위 — 카메라 앞 {nearWater:F0} m ~ " +
                      $"{(float.IsInfinity(farWater) ? "수평선" : farWater.ToString("F0") + " m")}");

            var seaObject = GameObject.Find("Sea");
            if (seaObject != null)
            {
                float size = seaObject.transform.localScale.x * 10f;
                Renderer renderer = seaObject.GetComponent<Renderer>();
                Debug.Log($"[배경검증] 바다 — 평면 {size:F0}×{size:F0} m / " +
                          $"셰이더 {renderer.sharedMaterial.shader.name} / " +
                          $"버텍스 {seaObject.GetComponent<MeshFilter>().sharedMesh.vertexCount}개");
                Debug.Log($"[배경검증] 바다 평면이 시야를 덮는가 — 필요 {farWater:F0} m / " +
                          $"보유 {size / 2f:F0} m / " +
                          $"{(size / 2f >= farWater ? "덮는다" : "모자라다")}");
            }

            Debug.Log($"[배경검증] 하늘 — clearFlags {camera.clearFlags} / " +
                      $"배경색 {ColorUtility.ToHtmlStringRGB(camera.backgroundColor)}");

            // 배 길이 260 m와 견줘 화면에 얼마나 물이 들어오는지.
            float ahead = farWater - rig.distanceBehind;
            Debug.Log($"[배경검증] 배 앞으로 보이는 물 — " +
                      $"{(float.IsInfinity(ahead) ? "수평선까지" : ahead.ToString("F0") + " m")} " +
                      $"(선체 길이 260 m 기준 {(float.IsInfinity(ahead) ? "-" : (ahead / 260f).ToString("F1") + "배")})");
        }
    }
}
