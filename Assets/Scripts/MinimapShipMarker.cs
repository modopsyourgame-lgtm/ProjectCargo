using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 배가 미니맵 밖으로 나가면 가장자리에 방향 마커를 남긴다.
    ///
    /// 수동으로 항로를 벗어나면 배가 미니맵 시야 밖으로 나간다. 그때 배가 어디 있는지 모르면
    /// 돌아올 방향도 모른다 — 지도를 펴 봐야 아는 건 늦다.
    /// 전투의 화면 밖 적 마커와 같은 방식이고, 색만 배와 같은 흰색으로 구분한다.
    /// </summary>
    public class MinimapShipMarker : MonoBehaviour
    {
        public MinimapView minimap;
        public TopDownCameraController mapController;
        public Transform ship;

        [Tooltip("가장자리에서 안쪽으로 들여놓을 거리 (px)")]
        public float edgeMargin = 14f;

        public RectTransform marker;

        /// <summary>지금 마커가 떠 있는지.</summary>
        public bool IsShowing { get; private set; }

        private void LateUpdate()
        {
            Refresh();
        }

        /// <summary>마커를 지금 상태에 맞춘다. 재생 없이도 위치를 검증할 수 있게 분리했다.</summary>
        public void Refresh()
        {
            if (marker == null || minimap == null || mapController == null || ship == null)
            {
                return;
            }

            Camera camera = mapController.targetCamera;

            // 전체 화면이거나 전투 중이면 미니맵 자체가 없다.
            if (camera == null || !minimap.IsMinimapVisible)
            {
                Hide();
                return;
            }

            Vector3 viewport = camera.WorldToViewportPoint(ship.position);
            bool onScreen = viewport.z > 0f
                            && viewport.x >= 0f && viewport.x <= 1f
                            && viewport.y >= 0f && viewport.y <= 1f;

            if (onScreen)
            {
                Hide();
                return;
            }

            Vector2 direction = new Vector2(viewport.x, viewport.y) - new Vector2(0.5f, 0.5f);
            if (viewport.z < 0f)
            {
                direction = -direction;
            }

            if (direction.sqrMagnitude < 1e-8f)
            {
                direction = Vector2.up;
            }

            // 미니맵 사각형의 경계에 닿을 때까지 방향 벡터를 늘린다.
            Rect pixels = minimap.MinimapPixelRect;
            float halfWidth = pixels.width * 0.5f - edgeMargin;
            float halfHeight = pixels.height * 0.5f - edgeMargin;

            float scaleX = Mathf.Abs(direction.x) < 1e-6f
                ? float.PositiveInfinity
                : halfWidth / Mathf.Abs(direction.x * pixels.width);
            float scaleY = Mathf.Abs(direction.y) < 1e-6f
                ? float.PositiveInfinity
                : halfHeight / Mathf.Abs(direction.y * pixels.height);

            float scale = Mathf.Min(scaleX, scaleY);
            Vector2 offset = new Vector2(direction.x * pixels.width, direction.y * pixels.height) * scale;

            // 마커가 놓인 캔버스는 화면 전체라, 미니맵 중심을 화면 좌표로 옮겨 더한다.
            Vector2 center = new Vector2(pixels.x + pixels.width * 0.5f, pixels.y + pixels.height * 0.5f);
            Vector2 screenPoint = center + offset;

            marker.gameObject.SetActive(true);
            IsShowing = true;

            // 캔버스가 화면 좌하단 기준이므로 픽셀 좌표를 그대로 쓴다.
            marker.anchoredPosition = screenPoint;
            marker.localRotation = Quaternion.Euler(
                0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f);
        }

        private void Hide()
        {
            if (marker.gameObject.activeSelf)
            {
                marker.gameObject.SetActive(false);
            }

            IsShowing = false;
        }
    }
}
