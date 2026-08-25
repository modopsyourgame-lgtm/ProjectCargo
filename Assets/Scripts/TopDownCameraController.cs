using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 탑다운 직교 카메라의 줌·패닝·리셋을 담당한다.
    ///
    /// 화면 좌표를 픽셀이 아니라 뷰포트 비율(0~1)로 다루는 이유는,
    /// 해상도에 의존하지 않아 재생 없이도 카메라 동작을 검증할 수 있기 때문이다.
    /// 카메라가 회전 없이 바로 내려다보므로 화면 +X는 월드 +X, 화면 +Y는 월드 +Z에 그대로 대응한다.
    /// </summary>
    public class TopDownCameraController : MonoBehaviour
    {
        public Camera targetCamera;
        public VoyageRoute route;

        [Tooltip("끄면 줌·패닝·F 리셋이 전부 멈춘다. 미니맵일 때는 클릭만 받아야 한다")]
        public bool inputEnabled = true;

        [Header("줌 범위 (orthographic size)")]
        public float minSize = 20f;
        public float maxSize = 100f;

        [Tooltip("휠 한 칸당 변화량")]
        public float stepPerNotch = 5f;

        [Header("지도 경계")]
        public Vector2 mapCenter = Vector2.zero;

        [Tooltip("지도 한 변의 절반. 카메라 시야가 이 밖으로 나가지 않게 막는다")]
        public float mapHalfSize = 100f;

        [Header("F 키 리셋")]
        [Tooltip("항로 양 끝에서 남길 여백(unit)")]
        public float focusMargin = 10f;

        private bool isPanning;
        private Vector3 grabPoint;

        private void Reset()
        {
            targetCamera = GetComponent<Camera>();
        }

        private void Update()
        {
            if (targetCamera == null || !inputEnabled || Screen.width <= 0 || Screen.height <= 0)
            {
                isPanning = false;
                return;
            }

            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                Vector2 viewportPoint = ToViewport(mouse.position.ReadValue());
                HandleZoom(mouse, viewportPoint);
                HandlePan(mouse, viewportPoint);
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.fKey.wasPressedThisFrame)
            {
                FocusRoute();
            }
        }

        private void HandleZoom(Mouse mouse, Vector2 viewportPoint)
        {
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) < 0.01f)
            {
                return;
            }

            // 휠 delta 크기는 플랫폼마다 달라 부호만 쓴다. 위로 굴리면 확대 = size 감소.
            ZoomAtViewport(viewportPoint, -Mathf.Sign(scroll) * stepPerNotch);
        }

        private void HandlePan(Mouse mouse, Vector2 viewportPoint)
        {
            if (mouse.rightButton.wasPressedThisFrame)
            {
                isPanning = true;
                grabPoint = ViewportToGround(viewportPoint);
            }

            if (mouse.rightButton.wasReleasedThisFrame)
            {
                isPanning = false;
            }

            if (isPanning && mouse.rightButton.isPressed)
            {
                // 처음 붙잡은 지점이 계속 커서 아래에 오도록 카메라를 옮긴다.
                PlaceGroundPointAt(grabPoint, viewportPoint);
                ApplyBounds();
            }
        }

        /// <summary>커서 아래 지점이 확대·축소 후에도 같은 화면 위치에 남도록 줌한다.</summary>
        public void ZoomAtViewport(Vector2 viewportPoint, float sizeDelta)
        {
            Vector3 anchorBefore = ViewportToGround(viewportPoint);

            targetCamera.orthographicSize =
                Mathf.Clamp(targetCamera.orthographicSize + sizeDelta, minSize, maxSize);

            Vector3 anchorAfter = ViewportToGround(viewportPoint);
            Vector3 correction = anchorBefore - anchorAfter;

            Vector3 position = targetCamera.transform.position;
            targetCamera.transform.position = new Vector3(
                position.x + correction.x, position.y, position.z + correction.z);

            ApplyBounds();
        }

        /// <summary>항로 전체가 보이도록 카메라 위치와 size를 되돌린다.</summary>
        public void FocusRoute() => FocusRoute(grow: false);

        /// <summary>
        /// 항로가 통째로 들어오게 배율과 중심을 잡는다.
        ///
        /// 양 끝이 아니라 <b>폴리라인 전체</b>를 본다. 두 끝만 보면 크게 우회한 경유점이
        /// 화면 밖으로 나가고, 그러면 지도에서 자기가 그린 길을 못 본다.
        ///
        /// 배율을 어디서 끌어오는가가 이 함수의 전부다. 전에는 미니맵이 1525라는 고정값을
        /// 들고 있었는데, 그건 Singapore→Colombo 하나(가로 반경 1330 + 여백 195)에 맞춰
        /// 못 박은 값이었다. 그래서 그 계약에서만 맞고, 짧은 계약은 쓸모없이 넓고,
        /// Kolkata처럼 북쪽으로 먼 항구는 아예 화각 밖이었다.
        /// 지금은 여백만 상수(focusMargin)이고 나머지는 계약이 정한다.
        /// </summary>
        /// <param name="grow">
        /// 참이면 넓히기만 한다. 접힌 채로 게임이 항로를 바꾸는 경우(항로 되잡기 등)에 쓴다 —
        /// 그때 줄이기까지 하면 미니맵이 스스로 출렁인다. 다시 접거나 새 계약이 시작되면
        /// 거짓으로 불러 원래대로 잡는다. 그러지 않으면 한 번 넓어진 지도가 영영 넓게 남는다.
        /// </param>
        public void FocusRoute(bool grow)
        {
            if (route == null)
            {
                return;
            }

            IReadOnlyList<Vector3> points = route.Points;
            if (points.Count == 0)
            {
                return;
            }

            float minX = float.MaxValue, maxX = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (Vector3 point in points)
            {
                minX = Mathf.Min(minX, point.x);
                maxX = Mathf.Max(maxX, point.x);
                minZ = Mathf.Min(minZ, point.z);
                maxZ = Mathf.Max(maxZ, point.z);
            }

            var center = new Vector3((minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f);

            float halfDepth = (maxZ - minZ) * 0.5f;
            float halfWidth = (maxX - minX) * 0.5f;

            // 세로는 size가 그대로, 가로는 화면 비율로 나눈 값이 필요한 size가 된다.
            float required = Mathf.Max(halfDepth, halfWidth / targetCamera.aspect) + focusMargin;
            float size = Mathf.Clamp(required, minSize, maxSize);

            if (grow && size < targetCamera.orthographicSize)
            {
                size = targetCamera.orthographicSize;
            }

            targetCamera.orthographicSize = size;

            Vector3 position = targetCamera.transform.position;
            targetCamera.transform.position = new Vector3(center.x, position.y, center.z);

            ApplyBounds();
        }

        /// <summary>지정한 월드 지점이 지정한 화면 위치에 오도록 카메라를 옮긴다.</summary>
        public void PlaceGroundPointAt(Vector3 groundPoint, Vector2 viewportPoint)
        {
            Vector2 offset = ViewportOffset(viewportPoint);
            Vector3 position = targetCamera.transform.position;
            targetCamera.transform.position = new Vector3(
                groundPoint.x - offset.x, position.y, groundPoint.z - offset.y);
        }

        /// <summary>뷰포트 좌표(0~1)가 가리키는 지면(y=0) 위치.</summary>
        public Vector3 ViewportToGround(Vector2 viewportPoint)
        {
            Vector2 offset = ViewportOffset(viewportPoint);
            Vector3 position = targetCamera.transform.position;
            return new Vector3(position.x + offset.x, 0f, position.z + offset.y);
        }

        /// <summary>
        /// 카메라 시야가 지도 밖으로 나가지 않게 위치를 가둔다.
        /// 줌 아웃으로 시야가 지도보다 커지면 가둘 여지가 없으므로 지도 중앙에 맞춘다.
        /// </summary>
        public void ApplyBounds()
        {
            float halfHeight = targetCamera.orthographicSize;
            float halfWidth = halfHeight * targetCamera.aspect;

            Vector3 position = targetCamera.transform.position;
            targetCamera.transform.position = new Vector3(
                ClampAxis(position.x, mapCenter.x, halfWidth),
                position.y,
                ClampAxis(position.z, mapCenter.y, halfHeight));
        }

        private float ClampAxis(float value, float center, float halfExtent)
        {
            float limit = mapHalfSize - halfExtent;
            return limit <= 0f ? center : Mathf.Clamp(value, center - limit, center + limit);
        }

        /// <summary>화면 중심에서 뷰포트 지점까지의 월드 오프셋(x, z).</summary>
        private Vector2 ViewportOffset(Vector2 viewportPoint)
        {
            float halfHeight = targetCamera.orthographicSize;
            float halfWidth = halfHeight * targetCamera.aspect;
            return new Vector2(
                (viewportPoint.x * 2f - 1f) * halfWidth,
                (viewportPoint.y * 2f - 1f) * halfHeight);
        }

        /// <summary>
        /// 화면 픽셀을 이 카메라의 뷰포트 좌표(0~1)로 바꾼다.
        ///
        /// 화면을 꽉 채울 때는 화면 크기로 나누면 됐지만, 미니맵처럼 구석에 그릴 때는
        /// 카메라의 rect 안에서의 상대 위치를 내야 한다. 화면 크기로 나누면
        /// 커서가 미니맵 왼쪽 위에 있어도 뷰포트로는 오른쪽 위가 되어 줌·패닝이 엉뚱한 곳을 잡는다.
        /// </summary>
        public Vector2 ToViewport(Vector2 screenPosition)
        {
            Rect pixels = targetCamera.pixelRect;
            if (pixels.width <= 0f || pixels.height <= 0f)
            {
                return Vector2.zero;
            }

            return new Vector2(
                (screenPosition.x - pixels.x) / pixels.width,
                (screenPosition.y - pixels.y) / pixels.height);
        }

        /// <summary>커서가 이 카메라가 그려지는 영역 안에 있는지.</summary>
        public bool ContainsScreenPoint(Vector2 screenPosition)
        {
            return targetCamera != null && targetCamera.pixelRect.Contains(screenPosition);
        }
    }
}
