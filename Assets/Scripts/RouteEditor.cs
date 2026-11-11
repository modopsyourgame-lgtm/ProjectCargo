using System.Collections.Generic;
using ProjectCargo.Combat;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 전체 화면 지도에서 경유점을 찍어 항로를 바꾼다.
    ///
    /// 순서를 고르게 하지 않는다 — 새 점은 가장 가까운 구간에 끼워 넣는다.
    /// 그러면 "항로 중간을 집어 당긴다"는 조작이 되고, 순서라는 개념 자체가 사라진다.
    ///
    /// 우회의 대가는 찍는 순간 보여야 판단이 된다. 그래서 편집이 가능한 동안에는
    /// 항행 거리와 추가 비용을 계속 띄워 둔다 — 드래그 중에만 보여주면 이미 늦다.
    /// </summary>
    public class RouteEditor : MonoBehaviour
    {
        public VoyageRoute route;
        public TopDownCameraController mapController;
        public MinimapView minimap;
        public ContractLedger ledger;
        public CombatSession session;
        public SailingControl sailing;

        [Tooltip("위험 구역. 예상 조우 횟수를 여기서 가져온다")]
        public DangerZone dangerZone;

        [Tooltip("발동 지점이 폭풍인지 해적인지 가르는 쪽")]
        public PirateEventScheduler scheduler;

        [Tooltip("폭풍 손상. 항로가 구역 안을 얼마나 지나는지에서 나온다")]
        public StormTrigger stormTrigger;

        [Tooltip("경유점 표시. 상한만큼 미리 만들어 두고 켜고 끈다")]
        public List<Transform> markers = new List<Transform>();

        [Tooltip("항행 거리와 추가 비용을 적을 곳")]
        public TMP_Text readoutText;

        [Header("규칙")]
        [Tooltip("경유점 상한. 넘으면 새로 찍히지 않는다")]
        public int maxWaypoints = 5;

        [Tooltip("경유점을 집을 수 있는 화면상 반경 (px). 줌과 무관하게 일정해야 한다")]
        public float grabRadiusPixels = 14f;

        [Header("원판 크기")]
        [Tooltip("경유점 원판의 화면상 최소 지름 (px). 배율이 작아도 이보다 작아지지 않는다")]
        public float markerMinPixels = 12f;

        [Tooltip("구워 둔 원판 메시의 지름 (unit). 스케일 1일 때의 크기다")]
        public float markerMeshDiameter = 31.4f;

        [Header("색")]
        public Color markerColor = new Color(0.639f, 0.855f, 1f, 1f);   // #A3DAFF
        public Color draggingColor = new Color(1f, 0.635f, 0.227f, 1f); // #FFA23A
        public Color warningColor = new Color(0.761f, 0.227f, 0.227f, 1f); // #C23A3A
        public Color readoutColor = new Color(0.949f, 0.949f, 0.949f, 1f);

        [Tooltip("거절 알림이 떠 있는 시간 (초)")]
        public float warningSeconds = 1.6f;

        /// <summary>
        /// 지도 한 변의 절반 (unit). 경유점은 이 밖으로 나가지 못한다.
        ///
        /// 바다 평면이 끝나는 자리다. 그 밖에는 아무것도 없고, 거기까지 항로를 늘일 수 있으면
        /// "최대 우회"가 정의되지 않는다 — 운항비 균형이 그 최댓값 위에 서 있으므로
        /// 묶어 두지 않으면 균형이 성립하지 않는다.
        /// </summary>
        public float MapHalfSize =>
            mapController != null ? mapController.mapHalfSize : float.PositiveInfinity;

        /// <summary>그 자리가 지도 밖인지.</summary>
        public bool IsOutsideMap(Vector3 point) =>
            Mathf.Abs(point.x) > MapHalfSize + 0.01f || Mathf.Abs(point.z) > MapHalfSize + 0.01f;

        /// <summary>지도 경계 안으로 끌어당긴다. 끌어도 경계에서 멈춘다.</summary>
        public Vector3 ClampToMap(Vector3 point) => new Vector3(
            Mathf.Clamp(point.x, -MapHalfSize, MapHalfSize), 0f,
            Mathf.Clamp(point.z, -MapHalfSize, MapHalfSize));

        [Tooltip("육지. 경유점을 육지 위에 못 찍게 막는다")]
        public LandMass land;

        /// <summary>
        /// 찍은 자리를 <b>바다 안으로</b> 되민다. 지도 밖과 육지를 같은 자리에서 막는다.
        ///
        /// 배와 같은 방식이다(<see cref="ShipController.KeepAtSea"/>). 한쪽만 막으면
        /// 그리지 못하는 항로를 배가 따라가거나, 갈 수 있는 자리에 점을 못 찍는다.
        ///
        /// <b>이것만으로는 항로가 육지를 안 지난다고 못 한다.</b> 경유점이 전부 바다에 있어도
        /// 그 사이 <b>선분</b>이 육지를 지날 수 있다 — 6-3에 "경유점을 육지 위에 못 찍게"만
        /// 적어 뒀던 것이 그래서 좁았다. 선분까지 막는 것은 <see cref="KeepRouteAtSea"/>가 한다.
        /// </summary>
        public Vector3 KeepAtSea(Vector3 point)
        {
            Vector3 clamped = ClampToMap(point);
            return land != null ? land.PushToSea(clamped) : clamped;
        }

        /// <summary>
        /// 지금 편집할 수 있는 상태인지. 전체 화면 지도여야 한다.
        ///
        /// 전투 중에는 막는다 — 실시간이라 지도를 열고 있을 여유가 없는 게 맞다.
        /// 폭풍은 연다. 폭풍은 손으로 할 일이 없는 구간이고 앞은 안개로 막혀 있다.
        /// 지도를 보고 탈출 경로를 그리는 것이 그 구간에서 플레이어가 하는 유일한 판단이라,
        /// 여기를 막으면 "앞이 안 보인다"가 대안 없는 불편으로 끝난다.
        /// </summary>
        public bool CanEdit => minimap != null && minimap.IsFullScreen
                               && (session == null
                                   || session.Phase == VoyagePhase.Sailing
                                   || session.IsStorm);

        /// <summary>
        /// 경유점 원판이 보여야 하는 상태인지. 편집 가능 여부와는 다른 질문이다.
        ///
        /// 원판은 손잡이이기 전에 "내가 그린 길"이라는 정보다. 지도가 화면에 있으면 보여야 한다.
        /// 전투 중에는 미니맵 자체가 사라지므로 따로 막을 것이 없다.
        /// </summary>
        public bool MarkersVisible => minimap == null || minimap.IsMapOnScreen;

        /// <summary>드래그 중인 경유점 인덱스. 없으면 -1.</summary>
        public int DraggingIndex { get; private set; } = -1;

        private float warningTimer;

        // 필드 초기값으로 만들면 MonoBehaviour 생성자에서 불려 Unity가 거부한다.
        private MaterialPropertyBlock block;

        private void Update()
        {
            warningTimer = Mathf.Max(0f, warningTimer - Time.unscaledDeltaTime);

            if (CanEdit)
            {
                HandleInput();
            }
            else
            {
                // 놓는 순간 판정한다. 육지를 지나면 끌기 전 자리로 되돌린다.
                if (land != null && land.RouteCrossesLand(route.Points)
                    && DraggingIndex >= 0 && DraggingIndex < route.waypoints.Count)
                {
                    route.waypoints[DraggingIndex] = dragStartedAt;
                    RebuildRoute();
                    Refuse("육지를 가로지른다");
                    Debug.Log($"[항로] 경유점 끌기 거부 — 육지를 지나 원래 자리로 되돌렸다 " +
                              $"({dragStartedAt.x:F0}, {dragStartedAt.z:F0})");
                }

                DraggingIndex = -1;
            }

            RefreshMarkers();
            RefreshReadout();
        }

        private void HandleInput()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                return;
            }

            Vector2 screenPoint = mouse.position.ReadValue();

            if (mouse.leftButton.wasPressedThisFrame)
            {
                int hit = FindWaypointAt(screenPoint);
                if (hit >= 0)
                {
                    // 집었다. 놓을 때까지 삭제인지 이동인지 모른다.
                    DraggingIndex = hit;
                    dragMoved = false;
                    dragStart = screenPoint;

                    // 놓을 때 육지를 지나면 여기로 되돌린다.
                    dragStartedAt = route.waypoints[hit];
                }
                else
                {
                    AddWaypoint(GroundAt(screenPoint));
                }

                return;
            }

            if (DraggingIndex >= 0 && mouse.leftButton.isPressed)
            {
                if ((screenPoint - dragStart).sqrMagnitude > grabRadiusPixels * grabRadiusPixels)
                {
                    dragMoved = true;
                }

                if (dragMoved)
                {
                    Vector3 target = GroundAt(screenPoint);
                    NoticeIfOutside(target);
                    // 끄는 동안은 막지 않는다 — 지나는 자리마다 튕기면 끌 수가 없다.
                    // 대신 걸리는 구간을 화면이 붉게 그리고, 놓을 때 판정한다.
                    route.waypoints[DraggingIndex] = KeepAtSea(target);
                    RebuildRoute();
                }

                return;
            }

            if (DraggingIndex >= 0 && mouse.leftButton.wasReleasedThisFrame)
            {
                // 움직이지 않았으면 삭제, 움직였으면 이동으로 끝난다.
                if (!dragMoved)
                {
                    Vector3 removed = route.waypoints[DraggingIndex];
                    route.waypoints.RemoveAt(DraggingIndex);
                    RebuildRoute();
                    Debug.Log($"[항로] 경유점 삭제 — ({removed.x:F0}, {removed.z:F0}) / " +
                              $"남은 {route.waypoints.Count}개");
                }
                else
                {
                    Debug.Log($"[항로] 경유점 이동 — 항행 {route.Distance:F0} unit " +
                              $"(우회 +{route.DetourDistance:F0})");
                }

                DraggingIndex = -1;
            }
        }

        /// <summary>가장 가까운 구간에 끼워 넣는다. 순서를 고를 필요가 없어진다.</summary>
        public void AddWaypoint(Vector3 groundPoint)
        {
            if (route.waypoints.Count >= maxWaypoints)
            {
                Refuse($"경유점은 {maxWaypoints}개까지");
                Debug.Log($"[항로] 경유점 상한 {maxWaypoints}개 — 더 찍을 수 없다");
                return;
            }

            NoticeIfOutside(groundPoint);
            groundPoint = KeepAtSea(groundPoint);

            // 수동 중이었다면 경유점을 찍는 순간 자동으로 돌아간다.
            sailing?.ResumeAuto();

            // 구간을 찾기 전에 출발점부터 배로 옮긴다. 옮기기 전의 구간 번호는
            // 이미 지나온 길까지 포함해 센 것이라, 배 뒤쪽 구간에 점이 끼워질 수 있다.
            // 여기서 정리된 점은 여기서 알려야 한다 — 뒤의 RebuildRoute는 이미 0을 본다.
            ShipController ship = sailing != null ? sailing.ship : null;
            if (ship != null)
            {
                // 재설정은 지나온 거리를 0으로 되돌린다. 조우 눈금이 그 거리에서 나오므로
                // 먼저 이월해 두지 않으면 눈금이 0으로 떨어져 조우를 통째로 넘길 수 있다.
                scheduler?.RetireForRebase();
                int dropped = ship.RebaseRouteToShip();
                if (dropped > 0)
                {
                    sailing.ShowInfo($"지나온 경유점 {dropped}개 정리됨");
                }
            }

            int segment = FindNearestSegment(groundPoint);
            route.waypoints.Insert(segment, groundPoint);

            // 점이 바다에 있어도 <b>선분</b>이 육지를 지날 수 있다. 그러면 되돌린다.
            // 되돌리는 이유를 말해 주지 않으면 조작이 씹힌 것으로 읽힌다.
            if (land != null && land.RouteCrossesLand(route.Points))
            {
                // 얼마나 지나는지는 <b>빼기 전에</b> 잰다 — 뺀 뒤에 재면 되돌린 항로(합법)의 0 km 가 찍힌다.
                // 실제로 "육지를 0 km 지난다"고 찍혀 몇백 m 스친 거부와 구별이 안 됐다(2026-09-15).
                float crossing = land.MeasureInside(route.Points);
                route.waypoints.RemoveAt(segment);
                RebuildRoute();
                Refuse("육지를 가로지른다");
                Debug.Log($"[항로] 경유점 거부 — ({groundPoint.x:F0}, {groundPoint.z:F0})를 " +
                          $"구간 {segment}에 넣으면 항로가 육지를 {crossing:F2} km 지난다 " +
                          $"(항로 점 {route.Points.Count + 1}개 중)");
                return;
            }

            RebuildRoute();

            Debug.Log($"[항로] 경유점 추가 — 구간 {segment}에 삽입 / {route.waypoints.Count}개 / " +
                      $"항행 {route.Distance:F0} unit (우회 +{route.DetourDistance:F0})");
        }

        /// <summary>
        /// 항로를 고친 뒤 반드시 거쳐야 하는 자리. 경유점을 바꾼 모든 경로가 여기로 모인다.
        ///
        /// 항로만 새로 잇고 끝내면 배가 튄다 — 자동 항행 중 배의 좌표는
        /// PointAtDistance(누적 거리)로 되짚어 낸 값이라, 항로가 바뀌면 같은 누적 거리가
        /// 다른 자리로 풀린다. 그래서 새 항로의 출발점을 배가 있는 자리로 옮기고 누적 거리를 0으로 둔다.
        ///
        /// 자동이든 수동이든 똑같이 한다. 3-5에서는 수동에서 돌아올 때만 이 처리를 했는데,
        /// 자동 항행 중에 경유점을 찍는 길에는 그게 빠져 있었다.
        ///
        /// 부르는 쪽에서 route를 만진 뒤 같은 호출 안에서 이어 불러야 한다.
        /// 사이에 프레임이 끼면 그 한 프레임 동안 배가 옛 누적 거리로 새 항로 위에 찍힌다.
        /// </summary>
        private void RebuildRoute()
        {
            route.Invalidate();

            ShipController ship = sailing != null ? sailing.ship : null;
            if (ship == null)
            {
                return;
            }

            scheduler?.RetireForRebase();
            int dropped = ship.RebaseRouteToShip();
            if (dropped > 0)
            {
                // 플레이어가 직접 찍은 점이 말없이 사라지면 조작이 씹힌 것으로 읽힌다.
                sailing.ShowInfo($"지나온 경유점 {dropped}개 정리됨");
            }
        }

        /// <summary>이 점에서 가장 가까운 구간의 인덱스. 그 구간 앞에 끼워 넣으면 된다.</summary>
        public int FindNearestSegment(Vector3 groundPoint) => NearestSegment(route.Points, groundPoint);

        /// <summary>
        /// <b>끼울 구간을 정하는 자 — 한 자리.</b> 선분까지의 수직 거리가 가장 짧은 구간이다.
        /// 검사 쪽(SeaFixture)이 "이 점을 넣으면 합법인가"를 미리 물을 때도 이걸 쓴다 — 저쪽이 다른 자
        /// (우회 길이가 가장 적게 느는 구간)를 쓰고 있어 같은 점을 놓고 예측은 합법, 편집은 거부가 났다(2026-09-15).
        /// </summary>
        public static int NearestSegment(IReadOnlyList<Vector3> points, Vector3 groundPoint)
        {
            float best = float.PositiveInfinity;
            int bestIndex = 0;

            for (int i = 0; i < points.Count - 1; i++)
            {
                float distance = DistanceToSegment(groundPoint, points[i], points[i + 1]);
                if (distance < best)
                {
                    best = distance;
                    bestIndex = i;
                }
            }

            return bestIndex;
        }

        /// <summary>선분까지의 최단 거리. 높이는 무시한다.</summary>
        private static float DistanceToSegment(Vector3 point, Vector3 a, Vector3 b)
        {
            Vector2 p = new Vector2(point.x, point.z);
            Vector2 s = new Vector2(a.x, a.z);
            Vector2 e = new Vector2(b.x, b.z);

            Vector2 delta = e - s;
            float lengthSquared = delta.sqrMagnitude;
            if (lengthSquared < 1e-8f)
            {
                return Vector2.Distance(p, s);
            }

            float t = Mathf.Clamp01(Vector2.Dot(p - s, delta) / lengthSquared);
            return Vector2.Distance(p, s + delta * t);
        }

        /// <summary>화면 지점 아래에 있는 경유점. 없으면 -1.</summary>
        public int FindWaypointAt(Vector2 screenPoint)
        {
            Camera camera = mapController.targetCamera;
            float radiusSquared = grabRadiusPixels * grabRadiusPixels;

            for (int i = 0; i < route.waypoints.Count; i++)
            {
                Vector3 world = route.waypoints[i];
                Vector3 screen = camera.WorldToScreenPoint(
                    new Vector3(world.x, route.lineHeight, world.z));

                if (((Vector2)screen - screenPoint).sqrMagnitude <= radiusSquared)
                {
                    return i;
                }
            }

            return -1;
        }

        private Vector3 GroundAt(Vector2 screenPoint)
        {
            return mapController.ViewportToGround(mapController.ToViewport(screenPoint));
        }

        private void RefreshMarkers()
        {
            for (int i = 0; i < markers.Count; i++)
            {
                Transform marker = markers[i];
                if (marker == null)
                {
                    continue;
                }

                bool used = MarkersVisible && i < route.waypoints.Count;
                if (marker.gameObject.activeSelf != used)
                {
                    marker.gameObject.SetActive(used);
                }

                if (!used)
                {
                    continue;
                }

                Vector3 world = route.waypoints[i];
                marker.position = new Vector3(world.x, route.lineHeight + 0.5f, world.z);
                marker.localScale = Vector3.one * MarkerScale();

                var renderer = marker.GetComponent<Renderer>();
                if (renderer != null)
                {
                    block ??= new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(block);
                    block.SetColor("_BaseColor", i == DraggingIndex ? draggingColor : markerColor);
                    renderer.SetPropertyBlock(block);
                }
            }
        }

        /// <summary>
        /// 원판에 걸 배율. 화면에서 최소 지름을 밑돌지 않게 키운다.
        ///
        /// 지도용 값과 미니맵용 값을 따로 두지 않는다 — 두 벌을 관리하면 한쪽만 고치는 실수가 난다.
        /// 표적 링과 같은 방식이다: 월드 크기는 하나만 두고, 화면에서 작아지는 만큼만 보정한다.
        /// 직교 카메라라 픽셀당 월드 길이가 orthographicSize와 뷰포트 높이로 바로 나온다.
        /// </summary>
        public float MarkerScale()
        {
            Camera camera = mapController != null ? mapController.targetCamera : null;
            if (camera == null || markerMeshDiameter <= 0f || camera.pixelHeight <= 1f)
            {
                return 1f;
            }

            // pixelHeight는 카메라 rect가 반영된 값이라 미니맵(260 px)과 전체 화면이 자동으로 갈린다.
            float unitsPerPixel = camera.orthographicSize * 2f / camera.pixelHeight;
            float minimumWorld = markerMinPixels * unitsPerPixel;
            return Mathf.Max(1f, minimumWorld / markerMeshDiameter);
        }

        /// <summary>
        /// 이 항로로 갈 때 폭풍에서 입을 손상과 그 수리비.
        ///
        /// 한동안 어디에도 띄우지 않았다. 손상이 진입 순간에 확정되어 조작으로 바꿀 수 없었고,
        /// 바꿀 수 없는 값을 보여줄 이유가 없었기 때문이다. 그 전제는 이제 뒤집혔다 —
        /// 폭풍 중에도 항로를 다시 그릴 수 있고, 그린 것이 손상을 바꾼다.
        /// 그러면 우회 비용과 같은 줄에 있어야 한다. 둘이 떨어져 있으면 견주는 일이 암산이 된다.
        ///
        /// 폭풍이 도는 중에는 이미 입은 몫이 되돌아오지 않으므로 그 아래로는 내려가지 않는다.
        /// </summary>
        public string BuildStormDamage()
        {
            if (stormTrigger == null || ledger == null)
            {
                return string.Empty;
            }

            StormRun run = stormTrigger.storm;
            bool running = run != null && run.IsRunning;
            // 폭풍이 진행되면 지도 배가 멈춰 있는 동안에도 무대의 잔여 손상은 줄어든다.
            float damage = running
                ? run.ProjectedDamage
                : StormDamage.ForInsideKm(stormTrigger.RemainingInsideKm(), stormTrigger.damagePerInsideKm);

            // 폭풍 근처가 아닌 항로에까지 "손상 0.0"을 달아 두면 문구만 길어진다.
            // 다만 폭풍이 도는 동안에는 0에 닿는 순간이 곧 "빠져나왔다"는 소식이라 항상 띄운다.
            if (!running && damage < 0.05f)
            {
                return string.Empty;
            }

            return $"   ·   폭풍 손상 {damage:F1} " +
                   $"({ContractLedger.FormatAmount(-damage * ledger.repairPerHullDamage)})";
        }

        private void RefreshReadout()
        {
            if (readoutText == null)
            {
                return;
            }

            bool show = CanEdit;
            if (readoutText.gameObject.activeSelf != show)
            {
                readoutText.gameObject.SetActive(show);
            }

            if (!show)
            {
                return;
            }

            if (warningTimer > 0f)
            {
                readoutText.color = warningColor;
                readoutText.text = warningMessage;
                return;
            }

            readoutText.color = readoutColor;
            readoutText.text = BuildReadout();
        }

        /// <summary>
        /// 지금 항로의 대가. 검증도 같은 문자열을 읽는다.
        ///
        /// 우회의 대가(추가 비용)와 이득(줄어든 조우)이 같은 줄에 있어야 판단이 된다 —
        /// 따로 떨어져 있으면 둘을 견주는 일이 플레이어의 암산이 되어 버린다.
        /// </summary>
        public string BuildReadout()
        {
            float sailed = route.Distance;
            float detour = route.DetourDistance;
            string encounters = string.Empty;
            if (dangerZone != null)
            {
                encounters = $"   ·   예상 조우 {dangerZone.ExpectedEvents}회";

                // 총 횟수만으로는 판단이 안 된다 — 해적과 폭풍은 대가의 성격이 다르고,
                // 잘하는 사람과 못하는 사람에게 유리한 쪽이 서로 반대다.
                if (scheduler != null && scheduler.stormZone != null)
                {
                    // 총계와 내역은 반드시 같은 값에서 나와야 한다.
                    // 총계는 위험 구역이, 내역은 발동 지점 목록이 들고 있어 잠깐 어긋날 수 있다 —
                    // 항로를 바꾼 프레임에 "2회 (해적 2 · 폭풍 1)"처럼 합이 안 맞는 문구가 나온다.
                    int total = dangerZone.ExpectedEvents;
                    int storms = Mathf.Clamp(scheduler.PlannedStorms(), 0, total);
                    if (storms > 0)
                    {
                        encounters += $" (해적 {total - storms} · 폭풍 {storms})";
                    }
                }
            }

            string storm = BuildStormDamage();

            if (detour < 1f)
            {
                return $"항행 거리 {sailed:N0} km   ·   " +
                       $"경유점 {route.waypoints.Count}/{maxWaypoints}{encounters}{storm}";
            }

            float extraCost = ledger != null ? ExtraCost() : 0f;
            return $"항행 거리 {sailed:N0} km (+{detour:N0} km)   ·   " +
                   $"추가 비용 {ContractLedger.FormatAmount(-extraCost)}   ·   " +
                   $"경유점 {route.waypoints.Count}/{maxWaypoints}{encounters}{storm}";
        }

        /// <summary>
        /// 우회로 더 드는 돈. 이송비는 계약 거리 기준이라 늘지 않고, 인건도 계약 고정이라 늘지 않는다.
        /// 식은 ContractLedger가 들고 있다 — 화면이 제 나름대로 곱하면 실제와 어긋난다.
        /// </summary>
        public float ExtraCost()
        {
            return ledger.DetourCostFor(route.DetourDistance);
        }

        /// <summary>거절을 화면에 알린다. 조작이 씹힌 것으로 읽히지 않게 이유를 적는다.</summary>
        private void Refuse(string message)
        {
            warningMessage = message;
            warningTimer = warningSeconds;
        }

        /// <summary>
        /// 지도 밖을 눌렀거나 끌었으면 한 번만 알린다.
        ///
        /// 끄는 동안 매 프레임 알리면 문구가 계속 되살아나 읽을 수가 없다.
        /// 밖으로 나가는 순간에만 띄우고, 다시 안으로 들어오면 다음을 위해 되돌린다.
        /// </summary>
        private void NoticeIfOutside(Vector3 point)
        {
            bool outside = IsOutsideMap(point);

            if (outside && !wasOutside)
            {
                Refuse("지도 밖으로는 나갈 수 없습니다");
                Debug.Log($"[항로] 지도 밖 ({point.x:F0}, {point.z:F0}) — " +
                          $"경계 ±{MapHalfSize:F0}에서 멈춘다");
            }

            wasOutside = outside;
        }

        private string warningMessage = string.Empty;
        private bool wasOutside;

        private Vector2 dragStart;
        private bool dragMoved;

        /// <summary>끌기를 시작한 자리. 놓을 때 육지를 지나면 여기로 되돌린다.</summary>
        private Vector3 dragStartedAt;
    }
}
