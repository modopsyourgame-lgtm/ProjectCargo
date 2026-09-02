using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 지도가 <b>고른 계약</b>을 담는지 본다.
    ///
    /// 전에는 미니맵이 orthographic size 1525를 고정으로 들고 있었다. 그 값은
    /// Singapore→Colombo 하나(가로 반경 1330 + 여백 195)에 맞춰 못 박은 것이라,
    /// 그 계약에서만 맞았다. 짧은 계약은 쓸모없이 넓었고 — Penang→Singapore는 항로가
    /// 미니맵 260px 중 50px로 그려졌다 — Kolkata는 아예 화각 밖이었다.
    ///
    /// 지금은 여백만 상수이고 배율과 중심은 계약이 정한다. 그러면 계약이 늘거나 항구가
    /// 바뀔 때마다 "이 계약도 화면에 들어오나"를 다시 확인해야 하는데, 사람이 열다섯 쌍을
    /// 눈으로 볼 일이 아니다. 여기서 전수로 본다.
    ///
    /// 넓어진 채 남지 않는 것도 함께 본다. 크게 우회했다가 경유점을 지우면 배율이
    /// 원래대로 돌아와야 한다 — 안 그러면 한 번 우회한 뒤로 지도가 영영 넓게 남는다.
    /// </summary>
    public static class MapFramingCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "지도배율";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>
        /// 우회 경유점을 지금 화각의 몇 배 밖에 놓을지.
        ///
        /// 이 값을 정하면서 시험이 두 번 무너졌다. 둘 다 같은 교훈으로 모인다 —
        /// <b>시험이 쓰는 값은 화각에서 끌어오되, 지도 경계 안이어야 한다.</b>
        ///
        /// 처음에는 1200 km로 못 박았다. 그런데 화각은 계약마다 다르다.
        /// Singapore–Colombo(화각 1525)에서는 1200이 화각 <b>안</b>이라, 우회를 만들지도
        /// 못한 채 "넓어졌다"를 확인 안 하고 통과할 뻔했다. 아무것도 안 보는 통과다.
        ///
        /// 그래서 화각에 비례시켰더니 이번엔 지도 경계(mapHalfSize) 밖으로 나갔다.
        /// RouteEditor.ClampToMap 때문에 사람은 지도 밖에 경유점을 못 찍는다 —
        /// 사람이 할 수 없는 조작으로 시험하면 통과해도 뜻이 없고, 실패해도 코드 탓인지
        /// 시험 탓인지 가릴 수 없다. 카메라가 경계에 걸려 따라오지 못하는 것도 마찬가지다.
        ///
        /// 지금은 화각에서 끌어온 뒤 경계로 자른다. 그리고 잘린 뒤에도 옛 화각 밖인지를
        /// 판정에 넣는다 — 잘려서 안쪽에 떨어지면 시험이 성립하지 않았다는 뜻이므로.
        /// </summary>
        private const float DetourReach = 1.5f;

        private static int failures;

        [MenuItem("Tools/Voyage/Run Map Framing Check")]
        public static void Run()
        {
            failures = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var controller = Object.FindFirstObjectByType<TopDownCameraController>();
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            var minimap = Object.FindFirstObjectByType<MinimapView>();

            if (route == null || controller == null || registry == null || minimap == null)
            {
                Debug.LogError($"[지도배율] 구성 누락 — 항로 {route != null} / 카메라 {controller != null} / " +
                               $"항구 {registry != null} / 미니맵 {minimap != null}");
                failures++;
                return;
            }

            Camera camera = controller.targetCamera;

            // 미니맵 사각형은 size x size라 화면비가 1이다. 배치에서는 ApplyRect가 안 돌아
            // 카메라가 화면비를 그대로 들고 있으므로, 재는 동안만 1로 맞춘다.
            float savedAspect = camera.aspect;
            camera.aspect = 1f;

            try
            {
                CheckEveryPair(route, controller, registry, minimap);
                CheckDetourGrowsAndReturns(route, controller, registry, minimap);
            }
            finally
            {
                camera.ResetAspect();
                camera.aspect = savedAspect;
            }

            Debug.Log($"[지도배율] 끝 — 실패 {failures}건");
        }

        /// <summary>항구 쌍 전수. 두 항구와 항로가 다 들어오는지, 그리고 쓸모 있는 크기인지.</summary>
        private static void CheckEveryPair(
            VoyageRoute route, TopDownCameraController controller,
            PortRegistry registry, MinimapView minimap)
        {
            Camera camera = controller.targetCamera;
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;

            var rows = new List<(float Km, string Pair, float Size, float Pixels, bool Fits)>();
            int missed = 0;
            int pairs = 0;

            for (int a = 0; a < registry.ports.Count; a++)
            {
                for (int b = a + 1; b < registry.ports.Count; b++)
                {
                    pairs++;
                    route.origin = registry.ports[a];
                    route.destination = registry.ports[b];
                    route.ClearWaypoints();
                    controller.FocusRoute();

                    bool fits = InView(camera, route.origin.Position)
                                && InView(camera, route.destination.Position)
                                && PolylineInView(camera, route);

                    if (!fits)
                    {
                        missed++;
                    }

                    // 미니맵 한 변이 size px이고 세로로 보이는 세계가 2 x orthographicSize다.
                    float kmPerPixel = 2f * camera.orthographicSize / minimap.size;
                    rows.Add((route.ContractDistance,
                              $"{route.origin.portName}–{route.destination.portName}",
                              camera.orthographicSize,
                              route.ContractDistance / kmPerPixel,
                              fits));
                }
            }

            rows.Sort((x, y) => x.Km.CompareTo(y.Km));
            foreach ((float km, string pair, float size, float pixels, bool fits) in rows)
            {
                Debug.Log($"[지도배율]   {pair,-22} {km,6:F0} km / 배율 {size,6:F0} / " +
                          $"미니맵에서 {pixels,4:F0} px / {(fits ? "들어옴" : "밖으로 나감")}");
            }

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();
            controller.FocusRoute();

            Report($"항구 쌍 전수에서 두 항구와 항로가 화각 안에 있다 — {pairs}쌍 중 나간 것 {missed}쌍",
                   pairs > 0 && missed == 0);

            // 다 들어오기만 하면 되는 게 아니라 읽을 수 있어야 한다. 지도에 15px짜리 선을
            // 그려 놓고 "들어왔다"고 하면 화면이 못 지킬 약속을 하는 것이다.
            float shortest = float.MaxValue;
            string worst = string.Empty;
            foreach ((float _, string pair, float _2, float pixels, bool _3) in rows)
            {
                if (pixels < shortest)
                {
                    shortest = pixels;
                    worst = pair;
                }
            }

            Report($"가장 짧은 계약도 미니맵에서 읽을 만하다 — 최소 {shortest:F0} px " +
                   $"({worst}) / 미니맵 한 변 {minimap.size:F0} px",
                   shortest >= minimap.size * 0.4f);
        }

        /// <summary>
        /// 크게 우회하면 넓어지고, 경유점을 지우면 원래대로 돌아오는지.
        ///
        /// 돌아오는 쪽이 핵심이다. 넓어지기만 하고 안 돌아오면 한 번 우회한 뒤로 지도가
        /// 영영 넓게 남아, 그 뒤의 모든 계약이 쓸모없이 넓은 지도에서 시작된다.
        /// </summary>
        private static void CheckDetourGrowsAndReturns(
            VoyageRoute route, TopDownCameraController controller,
            PortRegistry registry, MinimapView minimap)
        {
            Camera camera = controller.targetCamera;

            // 가장 짧은 계약에서 본다. 가장 긴 계약(Singapore–Colombo)에서는 옆으로 아무리
            // 벗어나도 가로 폭이 이미 지배적이라 배율이 안 변하고, 지도 경계(mapHalfSize) 밖으로
            // 나가면 카메라가 경계에 걸려 따라가지도 못한다 — 시험이 성립하지 않는다.
            route.origin = registry.Find("Chennai") ?? registry.ports[0];
            route.destination = registry.Find("Colombo") ?? registry.ports[1];
            route.ClearWaypoints();
            controller.FocusRoute();
            float plain = camera.orthographicSize;

            // 항로 한가운데에서 옆으로 크게 벗어난 경유점. 화각을 넘겨야 뜻이 있다.
            Vector3 start = route.StartPoint;
            Vector3 end = route.EndPoint;
            Vector3 axis = (end - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);
            Vector3 far = (start + end) * 0.5f + side * (camera.orthographicSize * DetourReach);

            // 지도 밖에는 경유점을 못 찍는다(RouteEditor.ClampToMap). 사람이 할 수 없는 조작으로
            // 시험하면 통과해도 뜻이 없고, 실패해도 코드 탓인지 시험 탓인지 알 수 없다.
            float bound = controller.mapHalfSize;
            far = new Vector3(Mathf.Clamp(far.x, -bound, bound), 0f, Mathf.Clamp(far.z, -bound, bound));

            route.SetWaypoints(new List<Vector3> { far });
            bool outsideBefore = !InView(camera, far);

            controller.FocusRoute();
            float detoured = camera.orthographicSize;

            Debug.Log($"[지도배율] 우회 — 곧게 {plain:F0} / 우회 후 {detoured:F0} / " +
                      $"경유점이 옛 화각 밖이었나 {outsideBefore}");

            Report($"크게 우회하면 지도가 넓어지고 경유점이 화각 안에 들어온다 — " +
                   $"{plain:F0} → {detoured:F0} / 경유점 화각 안 {InView(camera, far)} / " +
                   $"우회점이 옛 화각 밖이었나 {outsideBefore} " +
                   "(이게 거짓이면 우회를 만들지도 못한 것이라 통과해도 뜻이 없다)",
                   outsideBefore && detoured > plain && InView(camera, far));

            // 넓히기만 하는 길: 경유점을 지워도 줄지 않아야 한다.
            route.ClearWaypoints();
            controller.FocusRoute(grow: true);
            float kept = camera.orthographicSize;

            Report($"넓히기만 부르면 줄지 않는다 — 우회 {detoured:F0} / 지운 뒤 {kept:F0}",
                   Mathf.Approximately(kept, detoured));

            // 다시 잡는 길: 접거나 새 계약이 시작되면 원래대로 돌아와야 한다.
            controller.FocusRoute();
            float back = camera.orthographicSize;

            Report($"경유점을 지우고 다시 잡으면 배율이 원래대로 돌아온다 — " +
                   $"곧게 {plain:F0} / 우회 {detoured:F0} / 돌아온 뒤 {back:F0}",
                   Mathf.Approximately(back, plain));
        }

        private static bool PolylineInView(Camera camera, VoyageRoute route)
        {
            foreach (Vector3 point in route.Points)
            {
                if (!InView(camera, point))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool InView(Camera camera, Vector3 world)
        {
            Vector3 viewport = camera.WorldToViewportPoint(world);
            return viewport.z > 0f
                   && viewport.x >= 0f && viewport.x <= 1f
                   && viewport.y >= 0f && viewport.y <= 1f;
        }

        private static void Report(string message, bool passed)
        {
            if (!passed)
            {
                failures++;
            }

            Verdict.Say(Tag, message, passed);
        }
    }
}
