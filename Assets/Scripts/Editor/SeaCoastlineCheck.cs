using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// <b>무대가 그리는 해안선과 지도가 재는 육지가 같은 자리에 있는가.</b>
    ///
    /// <c>landprobe</c>의 <c>RulesAgree()</c>와 같은 형태다 — 두 세계가 각자 아는 규칙을
    /// 나란히 놓고 대조한다. 그 형태가 필요한 이유는 <c>ExploitShapes</c>의 ③이다:
    /// 육지 관통은 <b>검사가 못 잡았고 우연히 눈으로 봐서</b> 나왔다.
    /// 런타임과 검사가 같은 세계를 보는지 아무도 안 묻고 있었기 때문이다.
    /// 여기서는 무대와 지도가 같은 세계를 보는지 묻는다.
    ///
    /// 사본이 생기면 이 판정이 잡는다. 무대가 시작할 때 좌표를 받아 들면 배가 움직여도
    /// 안 따라오고, 그러면 그린 해안선과 실제 육지가 어긋난다.
    /// </summary>
    public static class SeaCoastlineCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "해안선";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";
        private const string SeaScenePath = "Assets/Scenes/Sea.unity";

        private static int failures;

        [MenuItem("Tools/Voyage/Run Sea Coastline Check")]
        public static void Run()
        {
            failures = 0;

            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);
            EditorSceneManager.OpenScene(SeaScenePath, OpenSceneMode.Additive);

            var coastline = Object.FindFirstObjectByType<SeaCoastline>(FindObjectsInactive.Include);
            var land = Object.FindFirstObjectByType<LandMass>();
            var ship = Object.FindFirstObjectByType<ShipController>();
            var loader = Object.FindFirstObjectByType<SeaStageLoader>();

            if (coastline == null || land == null || ship == null)
            {
                Report($"해안선 — 구성 누락 (해안선 {coastline != null} / 육지 {land != null} / " +
                       $"배 {ship != null})", false);
                Debug.Log($"[해안선] 끝 — 실패 {failures}건");
                return;
            }

            // 무대가 올라온 뒤 꽂히는 참조다. 에디터에서는 로더를 직접 부른다.
            loader?.Bind();

            Report("무대가 지도의 육지를 직접 든다 — " +
                   $"{(coastline.land == land ? "같은 것을 든다" : "다른 것을 들거나 비었다")} " +
                   "(사본을 들면 지도를 고쳐도 안 따라온다)",
                   coastline.land == land);

            Report("무대가 지도의 배를 직접 든다 — " +
                   $"{(coastline.voyageShip == ship ? "같은 것을 든다" : "다른 것을 들거나 비었다")}",
                   coastline.voyageShip == ship);

            CheckScaleIsSingle();
            CheckDrawsWhereLandIs(coastline, land, ship);
            CheckQuietWhenFarFromLand(coastline, land, ship);
            CheckFollowsTheShip(coastline, land, ship);

            Debug.Log($"[해안선] 끝 — 실패 {failures}건");
        }

        /// <summary>축척이 한 자리에만 있는가. 두 곳에 박히면 그게 일곱 번째다.</summary>
        private static void CheckScaleIsSingle()
        {
            // 지도 1 unit이 무대에서 몇 m인지는 MapToStage가 유일한 출처다.
            // 값 자체도 확인한다 — 지도는 1 unit = 1 km, 무대는 1 unit = 1 m다.
            Report($"축척이 한 자리에서 온다 — MapToStage.MetresPerMapUnit = " +
                   $"{MapToStage.MetresPerMapUnit:N0} " +
                   "(지도 1 unit = 1 km / 무대 1 unit = 1 m)",
                   Mathf.Approximately(MapToStage.MetresPerMapUnit, 1000f));

            Report($"무대 반경이 바다 평면과 맞는다 — {MapToStage.StageRadiusMetres:N0} m " +
                   $"= 지도 {MapToStage.StageRadiusMapUnits:F1} unit " +
                   "(평면 8,000 m의 절반. 더 멀리 그리면 물 밖이라 안 보인다)",
                   Mathf.Approximately(MapToStage.StageRadiusMetres, 4000f));
        }

        /// <summary>배를 해안에 붙이면 그 해안을 그리는가. 그리고 거리가 맞는가.</summary>
        private static void CheckDrawsWhereLandIs(
            SeaCoastline coastline, LandMass land, ShipController ship)
        {
            // <b>변의 가운데</b> 바깥에 배를 놓는다. 꼭짓점 옆은 안 된다 —
            // 처음에 꼭짓점을 썼더니 육지 깊이는 −0.5 km인데 가장 가까운 <b>변</b>까지는
            // 4.2 km였다. SignedDepth는 반평면 거리라 꼭짓점 근처에서 실제 거리보다 작게 나온다.
            // 배가 실제로 해안을 긁는 자리는 변의 옆이다.
            Vector3 outside = BesideAnEdge(land, 0.5f, out _);

            ship.transform.position = new Vector3(outside.x, ship.transform.position.y, outside.z);
            coastline.Rebuild();

            float depth = land.DepthAt(ship.transform.position);

            Debug.Log($"[해안선] 해안에 붙였을 때 — 배 ({outside.x:F1}, {outside.z:F1}) / " +
                      $"육지 깊이 {depth:F3} km / 그린 조각 {coastline.DrawnEdges}개 / " +
                      $"가장 가까운 해안 {coastline.NearestCoastMapUnits:F3} km " +
                      $"(= 무대 {coastline.NearestCoastMapUnits * MapToStage.MetresPerMapUnit:F0} m)");

            Report($"해안에 붙으면 해안선을 그린다 — 조각 {coastline.DrawnEdges}개 " +
                   "(0이면 배는 미끄러지는데 화면에 이유가 없다)",
                   coastline.DrawnEdges > 0);

            // 되밀린 배는 해안에서 clearance(0.5 km = 500 m)쯤 떨어져 있어야 한다.
            float metres = coastline.NearestCoastMapUnits * MapToStage.MetresPerMapUnit;
            Report($"해안이 무대 안에 든다 — 배에서 {metres:F0} m " +
                   $"(바다 평면 반경 {MapToStage.StageRadiusMetres:N0} m. 밖이면 안 보인다)",
                   metres < MapToStage.StageRadiusMetres);

            // 둘은 <b>다른 것을 잰다.</b> DepthAt은 반평면 거리(꼭짓점 근처에서 작게 나온다),
            // 무대는 변까지의 실제 거리다. 그래서 "같다"가 아니라 "반평면이 더 작거나 같다"를 본다 —
            // 이게 깨지면 무대가 다른 육지를 보고 있는 것이다.
            Report($"무대가 재는 해안 거리가 지도의 반평면 깊이보다 작지 않다 — " +
                   $"무대 {coastline.NearestCoastMapUnits:F3} km / 지도 반평면 {-depth:F3} km " +
                   "(반평면은 꼭짓점 근처에서 실제보다 작게 나오므로 무대 쪽이 크거나 같아야 한다)",
                   coastline.NearestCoastMapUnits >= -depth - 0.01f);
        }

        /// <summary>육지에서 멀면 아무것도 안 그리는가. 평소에 그리면 비용이 헛돈다.</summary>
        private static void CheckQuietWhenFarFromLand(
            SeaCoastline coastline, LandMass land, ShipController ship)
        {
            // 지도 서쪽 끝 먼바다. 육지에서 수백 km 떨어진 자리다.
            var far = new Vector3(-1900f, ship.transform.position.y, 900f);
            ship.transform.position = far;
            coastline.Rebuild();

            Debug.Log($"[해안선] 먼바다에서 — 배 ({far.x:F0}, {far.z:F0}) / " +
                      $"그린 조각 {coastline.DrawnEdges}개 / " +
                      $"가장 가까운 해안 {coastline.NearestCoastMapUnits:F0} km");

            Report($"육지에서 멀면 아무것도 안 그린다 — 조각 {coastline.DrawnEdges}개 " +
                   $"(가장 가까운 해안 {coastline.NearestCoastMapUnits:F0} km)",
                   coastline.DrawnEdges == 0);
        }

        /// <summary>
        /// 배가 움직이면 해안선도 따라오는가. <b>사본을 들면 여기서 걸린다.</b>
        /// </summary>
        private static void CheckFollowsTheShip(
            SeaCoastline coastline, LandMass land, ShipController ship)
        {
            Vector3 near = BesideAnEdge(land, 0.5f, out Vector3 away);

            ship.transform.position = new Vector3(near.x, ship.transform.position.y, near.z);
            coastline.Rebuild();
            float atCoast = coastline.NearestCoastMapUnits;

            // 해안에서 <b>수직으로</b> 2 km 물러난다. 처음에는 PushToSea로 방향을 구했는데,
            // 배가 이미 바다에 있으면 그건 아무것도 안 밀어서 방향이 0이었다 —
            // 그러면 해안을 따라 옆으로 2 km 움직여 거리가 0.500 → 0.502로만 바뀌었다.
            // 변의 바깥 법선을 그대로 받아 쓴다.
            Vector3 back = near + away * 2f;
            ship.transform.position = new Vector3(back.x, ship.transform.position.y, back.z);
            coastline.Rebuild();
            float afterMoving = coastline.NearestCoastMapUnits;

            Debug.Log($"[해안선] 배가 움직이면 — 해안까지 {atCoast:F3} → {afterMoving:F3} km " +
                      $"(2 km 물러났으니 그만큼 멀어져야 한다)");

            Report($"배가 움직이면 해안선도 따라온다 — {atCoast:F3} → {afterMoving:F3} km " +
                   "(안 따라오면 무대가 좌표 사본을 들고 있는 것이다)",
                   afterMoving > atCoast + 1f);
        }

        /// <summary>
        /// 육지 <b>변의 가운데</b> 바깥 자리. 배가 실제로 해안을 긁는 모양이다.
        /// 가장 긴 변을 고른다 — 짧은 변은 꼭짓점 영향이 커서 시험 자리로 나쁘다.
        /// </summary>
        private static Vector3 BesideAnEdge(LandMass land, float clearance, out Vector3 outward)
        {
            LandMass.Polygon polygon = land.polygons[0];
            var corners = polygon.vertices;

            int best = 0;
            float longest = 0f;
            for (int i = 0; i < corners.Count; i++)
            {
                float length = Vector3.Distance(corners[i], corners[(i + 1) % corners.Count]);
                if (length > longest)
                {
                    longest = length;
                    best = i;
                }
            }

            Vector3 from = corners[best];
            Vector3 to = corners[(best + 1) % corners.Count];
            Vector3 middle = (from + to) * 0.5f;

            // 변에서 바깥으로. 반시계 감김이라 (-dz, dx)가 안쪽이니 그 반대가 바깥이다.
            Vector3 edge = to - from;
            outward = new Vector3(edge.z, 0f, -edge.x).normalized;

            return middle + outward * clearance;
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
