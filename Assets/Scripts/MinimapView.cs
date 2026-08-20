using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 지도 카메라를 우측 상단 미니맵으로 줄였다가 클릭하면 전체 화면으로 편다.
    ///
    /// 카메라를 하나 더 두지 않고 같은 카메라의 rect만 바꾼다 —
    /// 두 개를 두면 항로·항구·배가 두 번 그려지고, 둘의 상태를 계속 맞춰 줘야 한다.
    ///
    /// 미니맵일 때는 줌·패닝을 막는다. 클릭은 확대에만 쓴다.
    /// </summary>
    public class MinimapView : MonoBehaviour
    {
        public TopDownCameraController mapController;
        public ViewDirector viewDirector;
        public VoyageRoute route;

        [Tooltip("전투 중에는 미니맵을 숨긴다. 항해가 멈춰 있어 보여 줄 것도 없고 화면만 복잡해진다")]
        public ProjectCargo.Combat.CombatSession session;

        [Header("미니맵 (px)")]
        public float size = 260f;
        public float margin = 16f;

        [Tooltip("미니맵일 때의 orthographic size. 항로 전체가 정사각형 안에 들어와야 한다")]
        public float minimapOrthoSize = 1525f;

        /// <summary>지금 전체 화면 지도인지.</summary>
        public bool IsExpanded { get; private set; }

        /// <summary>지도가 화면을 꽉 채우고 있는지.</summary>
        public bool IsFullScreen => IsExpanded || (viewDirector != null && viewDirector.Mode == ViewMode.Map);

        /// <summary>미니맵이 화면에 그려지고 있는지. 3인칭 항해 중일 때만 뜬다.</summary>
        public bool IsMinimapVisible => !IsFullScreen && !InCombat;

        private bool InCombat => session != null
                                 && session.Phase != ProjectCargo.Combat.VoyagePhase.Sailing;

        // 전체 화면으로 폈다가 접을 때 원래 보던 자리로 돌려놓기 위해 기억한다.
        private float storedSize;
        private Vector3 storedPosition;
        private bool stored;

        private Camera Camera => mapController != null ? mapController.targetCamera : null;

        private void Start()
        {
            Collapse(instant: true);
        }

        private void LateUpdate()
        {
            ApplyRect();
            HandleClick();
        }

        /// <summary>
        /// 카메라가 그려질 영역을 정한다.
        /// 지도 시점(4x·8x)이거나 수동으로 폈으면 전체 화면, 아니면 우측 상단 정사각형이다.
        /// </summary>
        public void ApplyRect()
        {
            Camera camera = Camera;
            if (camera == null || Screen.width <= 0 || Screen.height <= 0)
            {
                return;
            }

            if (IsFullScreen)
            {
                camera.enabled = true;
                camera.rect = new Rect(0f, 0f, 1f, 1f);
                mapController.inputEnabled = true;
                return;
            }

            // 전투 중에는 아예 끈다. 항해가 멈춰 있어 보여 줄 것이 없다.
            if (InCombat)
            {
                camera.enabled = false;
                mapController.inputEnabled = false;
                return;
            }

            camera.enabled = true;

            float w = size / Screen.width;
            float h = size / Screen.height;
            camera.rect = new Rect(
                1f - (size + margin) / Screen.width,
                1f - (size + margin) / Screen.height,
                w, h);

            // 미니맵에서는 조작을 막는다. 클릭은 확대에만 쓴다.
            mapController.inputEnabled = false;
        }

        private void HandleClick()
        {
            // 접기는 ESC다. 전체 지도의 좌클릭은 경유점 편집이 가져갔다 —
            // 아무 데나 눌러 접히게 두면 경유점을 찍을 때마다 지도가 닫힌다.
            Keyboard keyboard = Keyboard.current;
            if (IsExpanded && keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                Collapse(instant: false);
                return;
            }

            Mouse mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame || IsExpanded)
            {
                return;
            }

            if (IsMinimapVisible && mapController.ContainsScreenPoint(mouse.position.ReadValue()))
            {
                Expand();
            }
        }

        /// <summary>미니맵을 전체 화면으로 편다.</summary>
        public void Expand()
        {
            if (IsExpanded)
            {
                return;
            }

            IsExpanded = true;
            viewDirector?.SetManualExpanded(true);

            Camera camera = Camera;
            if (camera != null)
            {
                // 폈을 때는 접기 전에 보던 배율을 되살린다. 처음이면 항로 전체를 잡는다.
                camera.rect = new Rect(0f, 0f, 1f, 1f);

                if (stored)
                {
                    camera.orthographicSize = storedSize;
                    camera.transform.position = storedPosition;
                    mapController.ApplyBounds();
                }
                else
                {
                    mapController.FocusRoute();
                }
            }

            mapController.inputEnabled = true;
            Debug.Log("[미니맵] 전체 지도로 확대");
        }

        /// <summary>전체 화면 지도를 미니맵으로 접는다.</summary>
        public void Collapse(bool instant)
        {
            Camera camera = Camera;

            if (IsExpanded && camera != null)
            {
                // 다음에 펼 때 같은 자리를 보여주려고 기억해 둔다.
                storedSize = camera.orthographicSize;
                storedPosition = camera.transform.position;
                stored = true;
            }

            IsExpanded = false;
            viewDirector?.SetManualExpanded(false);

            if (camera != null)
            {
                camera.orthographicSize = minimapOrthoSize;

                if (route != null)
                {
                    Vector3 center = (route.StartPoint + route.EndPoint) * 0.5f;
                    Vector3 position = camera.transform.position;
                    camera.transform.position = new Vector3(center.x, position.y, center.z);
                }
            }

            ApplyRect();

            if (!instant)
            {
                Debug.Log("[미니맵] 미니맵으로 복귀");
            }
        }

        /// <summary>미니맵이 차지하는 화면 픽셀 영역. 검증에서 클릭 위치를 만들 때 쓴다.</summary>
        public Rect MinimapPixelRect => new Rect(
            Screen.width - margin - size, Screen.height - margin - size, size, size);
    }
}
