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


        /// <summary>지금 전체 화면 지도인지.</summary>
        public bool IsExpanded { get; private set; }

        /// <summary>지도가 화면을 꽉 채우고 있는지.</summary>
        public bool IsFullScreen => IsExpanded || (viewDirector != null && viewDirector.Mode == ViewMode.Map);

        /// <summary>
        /// 미니맵이 화면에 그려지고 있는지.
        ///
        /// 폭풍 중에는 켜 둔다. 폭풍은 앞을 안개로 막아 3인칭으로는 방향을 알 수 없게 만들고,
        /// 그 대신 지도를 보게 하는 것이 설계의 핵심이다 — 여기서 미니맵을 끄면
        /// 시야만 빼앗고 대안을 주지 않는 셈이 된다. 표시가 아니라 규칙이다.
        /// </summary>
        public bool IsMinimapVisible => !IsFullScreen && (!InCombat || InStorm);

        /// <summary>
        /// 지도가 화면에 그려지고 있는지. 전체 화면이든 우측 상단 미니맵이든 상관없다.
        ///
        /// 지도 위에 얹히는 것들(경유점 원판 등)의 표시 조건은 전부 이 하나를 본다.
        /// "지도를 켜는 것"과 "지도에 그려지는 것"을 따로 관리하면 한쪽만 고치는 실수가 난다 —
        /// 실제로 미니맵을 켜 두고도 안이 빈 네모였던 적이 있다.
        /// </summary>
        public bool IsMapOnScreen => IsFullScreen || IsMinimapVisible;

        private bool InCombat => session != null
                                 && session.Phase != ProjectCargo.Combat.VoyagePhase.Sailing;

        private bool InStorm => session != null && session.IsStorm;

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
            // 사각형이 먼저다. 화각 계산이 카메라 화면비를 읽으므로, 사각형이 정해지기 전에
            // 잡으면 잘못된 비율로 셈한다.
            ApplyRect();
            KeepRouteFramed();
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
            //
            // 폭풍은 예외다. 안개로 앞을 막고 대신 지도를 보게 하는 것이 설계의 핵심이라,
            // 여기서 끄면 시야만 빼앗고 대안을 주지 않는 셈이 된다.
            //
            // 판정은 IsMinimapVisible 하나로 한다. 전에는 그 속성만 고치고 이 분기를 두어
            // 재생에서는 여전히 꺼졌다 — 조건이 두 곳에 있으면 한쪽만 고치는 실수가 난다.
            if (!IsMinimapVisible)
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

        /// <summary>
        /// 접힌 채로 항로가 바뀌면 따라 잡는다.
        ///
        /// 사람이 경유점을 끄는 동안에는 안 탄다 — 편집은 지도를 펼쳐야 되고, 펼친 동안
        /// 카메라는 플레이어 것이다. 여기 걸리는 것은 게임이 항로를 바꾸는 경우다.
        ///
        /// 항구가 바뀌었으면 새 계약이므로 통째로 다시 잡는다. 같은 계약 안에서 항로만
        /// 바뀐 것이면 넓히기만 한다 — 미니맵이 스스로 줄었다 늘었다 하면 눈이 그걸 쫓게 된다.
        /// </summary>
        private void KeepRouteFramed()
        {
            if (IsExpanded || route == null || mapController == null)
            {
                return;
            }

            bool sameContract = route.origin == framedOrigin && route.destination == framedDestination;
            if (sameContract && Mathf.Approximately(route.Distance, framedDistance)
                && route.waypoints.Count == framedWaypoints)
            {
                return;
            }

            mapController.FocusRoute(grow: sameContract);
            RememberRoute();
        }

        private void RememberRoute()
        {
            if (route == null)
            {
                return;
            }

            framedOrigin = route.origin;
            framedDestination = route.destination;
            framedDistance = route.Distance;
            framedWaypoints = route.waypoints.Count;
        }

        private PortMarker framedOrigin;
        private PortMarker framedDestination;
        private float framedDistance = -1f;
        private int framedWaypoints = -1;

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

            // 사각형을 **먼저** 미니맵 크기로 되돌린다. 화각 계산이 카메라 화면비를 쓰는데,
            // 접기 전에는 그게 전체 화면 비율(예: 1.33)이라 가로가 그만큼 넉넉하다고 셈한다.
            // 그 상태로 잡으면 정사각형(1.00)으로 줄어드는 순간 가로가 잘려 항구가 밖으로 나간다.
            // 실제로 Singapore→Colombo에서 1525가 아니라 1193으로 잡혀 출발항이 잘렸다.
            ApplyRect();

            // 접는 순간이 곧 편집이 끝나는 때다. 여기서 다시 잡으면 크게 우회했다가 경유점을
            // 지운 뒤에도 배율이 원래대로 돌아온다 — 한 번 넓어진 채 영영 남지 않는다.
            //
            // 펼친 지도는 건드리지 않는다. 그쪽 카메라는 플레이어 것이다. 확대해 놓은 것을
            // 화면이 도로 끌어당기면, 우회 구간이 화각 밖으로 나가는 것보다 나쁘다.
            mapController.FocusRoute();
            RememberRoute();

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
