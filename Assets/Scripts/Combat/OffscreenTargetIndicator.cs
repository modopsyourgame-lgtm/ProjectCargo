using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 화면 밖에 있는 보트를 화면 가장자리 삼각형으로 알린다.
    ///
    /// 접근 거리가 400~600 m인데 카메라가 담는 건 그보다 좁아, 초반에는 대부분이 화면 밖에 있다.
    /// 거리에 따라 크기나 투명도를 바꾸지 않는다. 화면 안으로 들어오면 마커는 사라진다.
    /// </summary>
    public class OffscreenTargetIndicator : MonoBehaviour
    {
        public Camera targetCamera;
        public PirateSquad squad;

        [Tooltip("마커가 놓일 캔버스 영역")]
        public RectTransform area;

        public List<RectTransform> markers = new List<RectTransform>();

        [Tooltip("화면 가장자리에서 띄울 거리 (px)")]
        public float edgeMargin = 24f;

        [Tooltip("화면 아래쪽에 비워 둘 높이 (px). 타각 막대 위로 마커가 올라오지 않게 한다")]
        public float bottomReserve = 80f;

        [Tooltip("화면 위쪽에 비워 둘 높이 (px). 선체 표시 위로 마커가 올라오지 않게 한다")]
        public float topReserve = 96f;

        private void LateUpdate()
        {
            Refresh();
        }

        /// <summary>마커 위치를 지금 상태에 맞춘다. 재생 없이 화면을 뽑을 때도 쓴다.</summary>
        public void Refresh()
        {
            if (targetCamera == null || squad == null || area == null)
            {
                return;
            }

            Vector2 areaSize = area.rect.size;
            float halfWidth = areaSize.x * 0.5f - edgeMargin;
            float halfHeight = areaSize.y * 0.5f - edgeMargin;

            int markerIndex = 0;
            foreach (PirateBoat boat in squad.AliveBoats)
            {
                if (markerIndex >= markers.Count)
                {
                    break;
                }

                RectTransform marker = markers[markerIndex];
                if (marker == null)
                {
                    markerIndex++;
                    continue;
                }

                if (TryPlace(boat.transform.position, halfWidth, halfHeight, out Vector2 position, out float angle))
                {
                    marker.gameObject.SetActive(true);
                    marker.anchoredPosition = position;
                    marker.localRotation = Quaternion.Euler(0f, 0f, angle);
                }
                else
                {
                    marker.gameObject.SetActive(false);
                }

                markerIndex++;
            }

            for (; markerIndex < markers.Count; markerIndex++)
            {
                if (markers[markerIndex] != null)
                {
                    markers[markerIndex].gameObject.SetActive(false);
                }
            }
        }

        /// <summary>화면 밖이면 가장자리 위치와 회전을 낸다. 화면 안이면 false.</summary>
        private bool TryPlace(Vector3 worldPosition, float halfWidth, float halfHeight,
            out Vector2 position, out float angle)
        {
            position = Vector2.zero;
            angle = 0f;

            Vector3 viewport = targetCamera.WorldToViewportPoint(worldPosition);
            bool behind = viewport.z < 0f;

            Vector2 point = new Vector2(viewport.x, viewport.y);
            if (behind)
            {
                // 카메라 뒤에 있으면 투영이 뒤집히므로 반대편으로 되돌린다.
                point = new Vector2(1f - point.x, 1f - point.y);
            }

            bool onScreen = !behind && point.x >= 0f && point.x <= 1f && point.y >= 0f && point.y <= 1f;
            if (onScreen)
            {
                return false;
            }

            Vector2 direction = point - new Vector2(0.5f, 0.5f);
            if (direction.sqrMagnitude < 1e-8f)
            {
                direction = Vector2.up;
            }

            // 화면 사각형의 경계에 닿을 때까지 방향 벡터를 늘린다.
            // 위는 선체 표시, 아래는 타각 막대만큼 일찍 멈춰야 하므로 한계를 따로 둔다.
            float limitY = direction.y >= 0f
                ? Mathf.Max(1f, halfHeight - topReserve)
                : Mathf.Max(1f, halfHeight - bottomReserve);

            float scaleX = Mathf.Abs(direction.x) < 1e-6f ? float.PositiveInfinity : halfWidth / Mathf.Abs(direction.x * areaWidthFactor);
            float scaleY = Mathf.Abs(direction.y) < 1e-6f ? float.PositiveInfinity : limitY / Mathf.Abs(direction.y * areaHeightFactor);
            float scale = Mathf.Min(scaleX, scaleY);

            position = new Vector2(direction.x * areaWidthFactor, direction.y * areaHeightFactor) * scale;
            angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f;
            return true;
        }

        // 뷰포트 비율(0~1)을 캔버스 픽셀로 바꾸는 계수. 방향만 쓰므로 크기는 상쇄된다.
        private float areaWidthFactor => area.rect.size.x;
        private float areaHeightFactor => area.rect.size.y;
    }
}
