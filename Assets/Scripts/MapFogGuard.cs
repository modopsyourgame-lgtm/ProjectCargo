using ProjectCargo.Combat;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 지도 카메라를 날씨 밖에 둔다.
    ///
    /// 폭풍 안개는 RenderSettings에 걸리는 전역 설정이라 카메라를 가리지 않는다.
    /// 바다 카메라는 배에서 200 m를 보지만 지도 카메라는 2,096 unit 높이에서 내려다본다 —
    /// 같은 밀도(0.006)를 먹으면 exp(-(0.006 x 2096)^2)이 사실상 0이 되어
    /// 항로도 항구도 구역도 전부 안개색 한 장으로 덮인다. 미니맵이 빈 네모가 됐던 이유다.
    ///
    /// 오브젝트를 끈 곳은 없었다. 폭풍이 "화면 전체"에 건 것이 지도까지 삼킨 것이다.
    /// 그래서 여기서는 지도 카메라가 그려지는 동안만 평상시 밀도로 되돌린다.
    /// 값은 TimeOfDay가 하나만 들고 있고(CalmFogDensity) 여기서 상수를 복제하지 않는다.
    ///
    /// 폭풍의 시야 제한은 3인칭에만 남는다. 앞이 안 보이니 지도를 본다 —
    /// 그 지도까지 비면 시야만 빼앗고 대안을 주지 않는 셈이라 설계가 성립하지 않는다.
    /// </summary>
    public class MapFogGuard : MonoBehaviour
    {
        [Tooltip("날씨를 태우지 않을 카메라. 지도(미니맵과 전체 지도가 같은 카메라다)")]
        public Camera mapCamera;

        [Tooltip("평상시 안개 밀도를 들고 있는 곳. 바다 씬이 Additive라 재생 중에 찾는다")]
        [RuntimeBound("바다 씬이 Additive로 올라온 뒤 찾는다")]
        public TimeOfDay timeOfDay;

        /// <summary>지금 지도 카메라를 위해 안개를 바꿔 둔 상태인지.</summary>
        public bool IsSwapped { get; private set; }

        /// <summary>지도 카메라가 실제로 쓴 안개 밀도. 검증이 읽는다.</summary>
        public float LastMapFogDensity { get; private set; }

        private float savedDensity;

        private void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            RenderPipelineManager.endCameraRendering += OnEndCamera;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            RenderPipelineManager.endCameraRendering -= OnEndCamera;
            Restore();
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera != mapCamera || IsSwapped)
            {
                return;
            }

            savedDensity = RenderSettings.fogDensity;
            IsSwapped = true;
            RenderSettings.fogDensity = CalmDensity();
            LastMapFogDensity = RenderSettings.fogDensity;
        }

        private void OnEndCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera == mapCamera)
            {
                Restore();
            }
        }

        /// <summary>지도가 쓸 밀도. 폭풍이 없으면 지금 값 그대로다.</summary>
        public float CalmDensity()
        {
            if (timeOfDay == null)
            {
                // 바다 씬은 Additive라 시작 직후에는 아직 없다. 찾을 때까지 지금 값을 쓴다.
                timeOfDay = FindFirstObjectByType<TimeOfDay>();
            }

            return timeOfDay != null ? timeOfDay.CalmFogDensity : RenderSettings.fogDensity;
        }

        private void Restore()
        {
            if (!IsSwapped)
            {
                return;
            }

            RenderSettings.fogDensity = savedDensity;
            IsSwapped = false;
        }
    }
}
