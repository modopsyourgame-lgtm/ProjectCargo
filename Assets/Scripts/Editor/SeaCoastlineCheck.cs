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

            CheckMaterial(coastline);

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
            CheckVertexPlacement(coastline, land, ship);
            CheckBandFollowsStageShip(coastline, land, ship);
            CheckDriftByAngle(coastline, land, ship);
            CheckAxesAgree(coastline, land, ship);
            CheckStillMeansStill(coastline, land, ship);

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

            // <b>상수끼리 견주면 아무것도 안 본 것이다.</b> 예전에는 4000f 를 4000f 와 견줬다.
            // 씬의 바다 평면을 실제로 재서 견준다 — 평면을 키우면 여기서 걸려야 한다.
            // 처음엔 SeaSurface 와 견줬는데 그건 배 주변 파도 격자(594 m)라 물 평면이 아니었다.
            // 물 평면은 SeaFollow 가 붙은 "Sea" 오브젝트다 — 그 렌더러 크기를 그대로 잰다.
            var follow = Object.FindFirstObjectByType<SeaFollow>(FindObjectsInactive.Include);
            var planeRenderer = follow != null ? follow.GetComponent<MeshRenderer>() : null;
            float planeRadius = planeRenderer != null ? planeRenderer.bounds.extents.x : -1f;

            Report($"그릴 범위가 실제 바다 평면에서 온다 — 무대 반경 {MapToStage.StageRadiusMetres:N0} m / " +
                   $"평면 {(planeRenderer != null ? planeRenderer.bounds.size.x : 0f):N0} m 의 절반 " +
                   $"{planeRadius:N0} m (둘이 다르면 띠가 물 한가운데서 끊기거나 물 밖으로 나간다. " +
                   "SeaSurface 는 배 주변 파도 격자라 물 평면이 아니다)",
                   planeRenderer != null
                   && Mathf.Abs(planeRadius - MapToStage.StageRadiusMetres) < 1f);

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

        /// <summary>
        /// <b>재질이 그림을 정한다.</b> 값이 다 맞아도 여기가 틀리면 화면은 틀린다.
        ///
        /// 실제로 그랬다 (2026-09-03) — 정점도 거리도 조각 수도 전부 맞는데
        /// 셰이더가 Lit 이라 무대 조명이 덮여 <b>새까맣게</b> 나왔다.
        /// 판정 아홉이 전부 통과였다. 아홉 중 재질을 보는 것이 하나도 없었기 때문이다.
        /// </summary>
        private static void CheckMaterial(SeaCoastline coastline)
        {
            var renderer = coastline.GetComponent<MeshRenderer>();
            if (renderer == null || renderer.sharedMaterial == null)
            {
                Report("해안선 재질이 있다 — 렌더러나 재질이 없다", false);
                return;
            }

            Material material = renderer.sharedMaterial;
            string shader = material.shader != null ? material.shader.name : "없음";

            Report($"해안선 재질이 Unlit이다 — 셰이더 {shader} " +
                   "(Lit이면 무대 조명이 덮여 새까맣게 나온다. 해안선은 거리를 읽는 표시지 " +
                   "빛을 받는 물체가 아니다)",
                   shader.Contains("Unlit"));

            Color colour = material.HasProperty("_BaseColor")
                ? material.GetColor("_BaseColor") : Color.magenta;
            string hex = ColorUtility.ToHtmlStringRGB(colour);

            Report($"해안선 색이 회청색이다 — _BaseColor {hex} (목표 {CoastlineHex})",
                   string.Equals(hex, CoastlineHex, System.StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>화면에서 회청색으로 보여야 하는 색. 씬 빌더와 같은 값이어야 한다.</summary>
        private const string CoastlineHex = "465A6E";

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
        /// <b>조각의 수가 아니라 정점이 어디에 놓이는지.</b>
        ///
        /// 아홉 중 여섯이 <c>DrawnEdges</c>와 <c>NearestCoastMapUnits</c>만 봤다.
        /// 둘 다 <b>스칼라</b>라, 띠가 배에서 어느 쪽 얼마나 떨어져 그려지는지는 아무도 안 봤다.
        /// 그 사이로 두 가지가 빠져나갔다 — 홀더가 원점에 박힌 것과, 축척이 크기의 자였던 것.
        /// </summary>
        private static void CheckVertexPlacement(
            SeaCoastline coastline, LandMass land, ShipController ship)
        {
            Vector3 near = BesideAnEdge(land, 0.5f, out Vector3 _);
            ship.transform.position = new Vector3(near.x, ship.transform.position.y, near.z);
            coastline.Rebuild();

            Mesh mesh = coastline.coastFilter != null ? coastline.coastFilter.sharedMesh : null;
            if (mesh == null || mesh.vertexCount == 0)
            {
                Report($"해안 0.5 km에서 정점을 그린다 — 정점 {(mesh == null ? -1 : 0)}개", false);
                return;
            }

            // 배를 원점으로 놓은 상대 좌표라, 정점의 크기가 곧 "배에서 몇 m"다.
            float nearest = float.PositiveInfinity;
            float farthest = 0f;
            foreach (Vector3 point in mesh.vertices)
            {
                float side = new Vector2(point.x, point.z).magnitude;
                nearest = Mathf.Min(nearest, side);
                farthest = Mathf.Max(farthest, side);


            }

            // 배(원점)에서 띠까지의 <b>수직</b> 거리. 정점의 크기를 그냥 쓰면 변을 따라 자른
            // 몫(5.7 km)이 섞여 "선체 밖인가"를 못 묻는다 — 띠가 배를 관통해도 통과가 된다.
            // 띠는 사각형이라 꼭짓점 쌍이 만드는 선분 중 가장 가까운 것을 잰다.
            float perpendicular = float.PositiveInfinity;
            Vector3[] corners = mesh.vertices;
            for (int i = 0; i < corners.Length; i++)
            {
                for (int j = i + 1; j < corners.Length; j++)
                {
                    perpendicular = Mathf.Min(
                        perpendicular,
                        SeaCoastline.DistanceToSegment(Vector3.zero, corners[i], corners[j]));
                }
            }

            Debug.Log($"[해안선] 정점 자리 — {mesh.vertexCount}개 / 배에서 " +
                      $"{nearest:F1} ~ {farthest:F1} m / 수직 {perpendicular:F1} m / " +
                      $"움직임의 자 {coastline.MotionScale:F5}");

            // 선체가 260 m다. 그보다 가까우면 띠가 배 안에 박힌다.
            Report($"띠가 선체 밖에 있다 — 배에서 수직 {perpendicular:F1} m (선체 260 m, 반 130 m). " +
                   "정점 크기가 아니라 수직 거리로 잰다 — 크기는 변을 따라 자른 몫이 섞여 " +
                   "띠가 배를 관통해도 커 보인다",
                   perpendicular >= 130f);

            // 물 끝까지가 한계다. 평면이 정사각형이라 대각선 쪽 물 끝은 반경의 √2배다.
            // 그보다 멀면 띠가 물 밖 허공에 뜬다 — 실제로 6,021 m 까지 나가 있었다.
            float waterEdge = MapToStage.StageRadiusMetres * SeaCoastline.PlaneHalfDiagonal;
            Report($"띠가 물 밖으로 안 나간다 — 가장 먼 정점 {farthest:F1} m / " +
                   $"물 끝 {waterEdge:F0} m (평면 반경 {MapToStage.StageRadiusMetres:N0} m 의 √2배. " +
                   "반경으로만 자르면 대각선 방향에서 띠가 물 위에서 끊긴다)",
                   farthest <= waterEdge + coastline.lineWidth);

            // <b>계산한 값이 아니라 실제로 곱해진 값을 본다.</b>
            // 되돌림 시험에서 이 판정이 통과로 남았다 — 자를 계산은 했는데 안 곱한 상태였다.
            // 그건 "적혀 있으면 확인된 것처럼 보인다"와 같은 모양이라, 정점에서 되짚는다.
            //
            float applied = coastline.NearestCoastMapUnits > 0.0001f
                ? perpendicular / (coastline.NearestCoastMapUnits * MapToStage.MetresPerMapUnit)
                : float.NaN;

            Report($"정점에 크기의 자가 곱해졌다 — 잰 배수 {applied:F3} (기대 1.000) / " +
                   $"움직임의 자는 {coastline.MotionScale:F5}로 재기만 한다 " +
                   "(배수가 1이어야 띠의 끝이 물의 끝과 겹친다. 그릴 범위 4 지도 unit 이 " +
                   "평면 반경 4,000 m 를 크기의 자로 나눈 값이기 때문이다. " +
                   "왜 움직임의 자를 안 쓰는지는 SeaCoastline 주석에 값과 함께 적었다)",
                   !float.IsNaN(applied) && Mathf.Abs(applied - 1f) < 0.05f);
        }

        /// <summary>
        /// <b>프레임이 흐르는 동안 띠가 배를 따라오는가.</b>
        ///
        /// 아홉은 전부 <c>Rebuild()</c>를 직접 부르고 한 프레임만 봤다.
        /// 그러면 <b>무대 배가 원점에서 걸어 나가는 일이 검사 안에서 안 일어난다.</b>
        /// 실제 화면에서는 그것이 40초에 (-180,114) 만큼 일어났고, 띠는 그동안 0 m 움직였다 —
        /// 배가 띠를 두고 걸어 나갔다.
        ///
        /// 재생 없이 그 일을 일으키려면 무대 배를 손으로 옮기고 다시 그리면 된다.
        /// 옮긴 뒤 띠의 <b>세계 좌표</b>가 같이 옮겨졌는지 본다.
        /// </summary>
        private static void CheckBandFollowsStageShip(
            SeaCoastline coastline, LandMass land, ShipController ship)
        {
            if (coastline.stageShip == null)
            {
                Report("무대 배를 든다 — 없다 (없으면 띠가 원점에 박혀 배가 멀어질수록 뒤로 흐른다)",
                       false);
                return;
            }

            Vector3 near = BesideAnEdge(land, 0.5f, out Vector3 _);
            ship.transform.position = new Vector3(near.x, ship.transform.position.y, near.z);

            Transform helm = coastline.stageShip.transform;
            helm.position = Vector3.zero;
            coastline.Rebuild();
            Vector3 before = FirstVertexInWorld(coastline);

            // 무대 배를 200 m 옮긴다. 실제로 40초에 그만큼 걸어 나간다.
            var walked = new Vector3(200f, 0f, 120f);
            helm.position = walked;
            coastline.Rebuild();
            Vector3 after = FirstVertexInWorld(coastline);

            Vector3 moved = after - before;
            float error = (moved - walked).magnitude;

            Debug.Log($"[해안선] 무대 배가 걸어 나가면 — 배 {walked} / 띠 {moved} / 어긋남 {error:F1} m");

            Report($"무대 배가 걸어 나가면 띠도 같이 간다 — 배 {walked.magnitude:F0} m 이동 / " +
                   $"띠 {moved.magnitude:F0} m 이동 / 어긋남 {error:F1} m " +
                   "(안 따라가면 띠가 무대 원점에 박힌 것이다. 화면에서는 배가 띠를 두고 걸어 나간다)",
                   error < 1f);

            helm.position = Vector3.zero;
        }

        /// <summary>
        /// <b>띠가 화면에서 초당 몇 m 흐르는가.</b> 각도별로.
        ///
        /// ── 왜 각도별인가 ──────────────────────────────────────────
        ///
        /// 재생 중에 재 보니 <b>나란히 갈 때는 0.0 m/초</b>였다. 그런데 화면에서는 흐른다.
        /// 각도를 바꿔 가며 재니 답이 나왔다 — 흐름은 <b>수직 성분</b>에서만 온다:
        /// <code>
        ///   0도    0 m/초      안 나감
        ///   5도   82 m/초      2초 만에 4 km 밖
        ///  15도  259 m/초 (셈) 1초
        ///  45도  707 m/초 (셈) 1초
        ///  90도 1000 m/초 (셈) 1초
        /// </code>
        /// 1,000 x sin(각도) 다. 지도 배가 1x에서 1 km/초로 가기 때문이다.
        ///
        /// 그래서 <b>나란히</b>는 판정으로 붙잡고(0이어야 한다), <b>비껴 갈 때</b>는
        /// 값으로만 남긴다 — 그건 축척으로 못 고치는 자리라 5-8에서 정할 일이다.
        /// </summary>
        private static void CheckDriftByAngle(
            SeaCoastline coastline, LandMass land, ShipController ship)
        {
            Vector3 near = BesideAnEdge(land, 0.5f, out Vector3 away);
            Vector3 along = new Vector3(-away.z, 0f, away.x).normalized;

            Transform helm = coastline.stageShip != null ? coastline.stageShip.transform : null;
            Vector3 helmAt = helm != null ? helm.position : Vector3.zero;

            // 한 걸음 = 1x 지도 속도 1초치(baseSpeed). 배를 옮기고 다시 그려 띠의 <b>화면</b> 자리를 본다.
            float step = ship.baseSpeed;

            float parallel = DriftPerStep(coastline, ship, near, along, step, helmAt);
            float oblique = DriftPerStep(coastline, ship, near,
                                         Vector3.Slerp(along, away, 5f / 90f).normalized,
                                         step, helmAt);
            float square = DriftPerStep(coastline, ship, near, away, step, helmAt);

            Debug.Log($"[해안선] 띠의 화면 흐름 — 나란히 {parallel:F1} / 5도 {oblique:F1} / " +
                      $"수직 {square:F1} m/초 (한 걸음 = 1x 한 초 = {step:F1} km)");

            // 무대 배는 초당 7 m 쯤 간다. 그 1.5배(10.5 m)를 넘으면 흐르는 무늬로 보인다.
            const float Allowed = 10.5f;
            Report($"해안과 나란히 갈 때 띠가 안 흐른다 — {parallel:F1} m/초 (허용 {Allowed:F1}) " +
                   "(무대 배가 초당 7 m 쯤 가므로 그 1.5배를 넘으면 배보다 빨리 흘러 " +
                   "고정된 육지가 아니라 흐르는 무늬로 보인다)",
                   parallel <= Allowed);

            Debug.Log($"[해안선] 비껴 갈 때의 흐름은 판정으로 안 붙잡는다 — " +
                      $"1,000 x sin(각도) m/초이고 축척으로는 못 고친다. " +
                      $"지도 배가 1x에서 1 km/초로 가기 때문이다 (5-8에서 정할 것)");
        }

        /// <summary>배를 한 걸음 옮기고 띠가 화면에서 얼마나 갔는지. 못 그리면 NaN.</summary>
        private static float DriftPerStep(
            SeaCoastline coastline, ShipController ship,
            Vector3 from, Vector3 heading, float step, Vector3 helmAt)
        {
            ship.transform.position = new Vector3(from.x, ship.transform.position.y, from.z);
            coastline.Rebuild();
            Vector3 before = FirstVertexInWorld(coastline) - helmAt;
            if (float.IsNaN(before.x)) { return float.NaN; }

            Vector3 next = from + heading * step;
            ship.transform.position = new Vector3(next.x, ship.transform.position.y, next.z);
            coastline.Rebuild();
            Vector3 after = FirstVertexInWorld(coastline) - helmAt;
            if (float.IsNaN(after.x)) { return float.PositiveInfinity; }

            Vector3 moved = after - before;
            return new Vector2(moved.x, moved.z).magnitude;
        }

        /// <summary>
        /// <b>띠가 실제 해안 쪽을 가리키는가.</b> 지도 축과 무대 축이 같은 방향인가.
        ///
        /// 부호가 하나만 뒤집혀도 띠는 <b>반대편</b>에 그려진다. 거리는 맞으므로
        /// 지금까지의 판정(거리·조각 수)은 전부 통과한다 — 눈으로만 틀린 자리다.
        ///
        /// 지도에서 배→최근접점 벡터를 크기의 자로 옮긴 것이, 무대에서 배→띠 벡터와
        /// 같은 방향·같은 크기여야 한다.
        /// </summary>
        private static void CheckAxesAgree(
            SeaCoastline coastline, LandMass land, ShipController ship)
        {
            Vector3 near = BesideAnEdge(land, 2f, out Vector3 _);
            ship.transform.position = new Vector3(near.x, ship.transform.position.y, near.z);
            coastline.Rebuild();

            Mesh mesh = coastline.coastFilter != null ? coastline.coastFilter.sharedMesh : null;
            if (mesh == null || mesh.vertexCount == 0)
            {
                Report("띠가 해안 쪽을 가리킨다 — 그린 것이 없다", false);
                return;
            }

            // 지도 쪽: 배에서 가장 가까운 해안 점까지의 벡터.
            Vector3 shipAt = SeaCoastline.Flatten(ship.transform.position);
            Vector3 toCoast = SeaCoastline.Flatten(NearestCoastPoint(land, shipAt) - shipAt);

            // 무대 쪽: 배(=홀더)에서 띠까지의 <b>수직</b> 벡터. 정점 쌍이 만드는 선분에 내린 발.
            Vector3[] corners = mesh.vertices;
            Vector3 foot = Vector3.zero;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < corners.Length; i++)
            {
                for (int j = i + 1; j < corners.Length; j++)
                {
                    Vector3 point = ClosestOnSegment(Vector3.zero, corners[i], corners[j]);
                    float distance = point.magnitude;
                    if (distance < nearest) { nearest = distance; foot = point; }
                }
            }

            Vector3 expected = toCoast * MapToStage.MetresPerMapUnit;
            float angle = Vector3.Angle(
                new Vector3(expected.x, 0f, expected.z), new Vector3(foot.x, 0f, foot.z));
            float sizeGap = Mathf.Abs(foot.magnitude - expected.magnitude);

            Debug.Log($"[해안선] 축 대응 — 지도 배→해안 ({toCoast.x:F3},{toCoast.z:F3}) km " +
                      $"= 무대 기대 ({expected.x:F0},{expected.z:F0}) m / " +
                      $"실제 띠 ({foot.x:F0},{foot.z:F0}) m");

            // 띠 두께의 절반(12 m)만큼은 어긋난다 — 띠는 선이 아니라 사각형이라 안쪽 변을 잰다.
            Report($"띠가 실제 해안 쪽을 가리킨다 — 방향 차 {angle:F1}도 / " +
                   $"거리 차 {sizeGap:F1} m (띠 두께의 절반 {coastline.lineWidth * 0.5f:F0} m 만큼은 어긋난다. " +
                   "부호가 하나만 뒤집혀도 띠는 반대편에 그려지는데 거리는 맞아서 " +
                   "다른 판정은 전부 통과한다)",
                   angle < 1f && sizeGap <= coastline.lineWidth);
        }

        /// <summary>선분 위에서 점에 가장 가까운 자리.</summary>
        private static Vector3 ClosestOnSegment(Vector3 point, Vector3 from, Vector3 to)
        {
            Vector3 span = to - from;
            float length2 = span.sqrMagnitude;
            if (length2 <= 1e-9f) { return from; }

            float t = Mathf.Clamp01(Vector3.Dot(point - from, span) / length2);
            return from + span * t;
        }

        /// <summary>가장 가까운 육지 위의 점.</summary>
        private static Vector3 NearestCoastPoint(LandMass land, Vector3 shipAt)
        {
            Vector3 best = Vector3.zero;
            float nearest = float.PositiveInfinity;

            foreach (LandMass.Polygon polygon in land.polygons)
            {
                for (int i = 0; i < polygon.vertices.Count; i++)
                {
                    Vector3 point = ClosestOnSegment(
                        shipAt,
                        SeaCoastline.Flatten(polygon.vertices[i]),
                        SeaCoastline.Flatten(polygon.vertices[(i + 1) % polygon.vertices.Count]));

                    float distance = Vector3.Distance(shipAt, point);
                    if (distance < nearest) { nearest = distance; best = point; }
                }
            }

            return best;
        }

        /// <summary>
        /// <b>배가 안 움직이면 띠도 안 움직인다.</b>
        ///
        /// 화면에서 "배 속도가 0인데 띠가 움직인다"가 나왔던 자리다.
        /// 원인은 지도 배가 안 멈춘 것이었고(무대만 0 m/초였다), 그건 ShipController 쪽에서 막았다.
        /// 여기서는 <b>그리는 쪽</b>을 붙잡는다 — 같은 지도 자리에서 두 번 그리면 같아야 한다.
        ///
        /// 무대 배가 걷는 몫은 홀더가 따라가므로 화면에서는 안 움직인다.
        /// 그래서 무대 배도 함께 옮겨 놓고 <b>배 기준</b>으로 잰다.
        /// </summary>
        private static void CheckStillMeansStill(
            SeaCoastline coastline, LandMass land, ShipController ship)
        {
            Vector3 near = BesideAnEdge(land, 0.5f, out Vector3 _);
            ship.transform.position = new Vector3(near.x, ship.transform.position.y, near.z);

            Transform helm = coastline.stageShip != null ? coastline.stageShip.transform : null;
            if (helm == null)
            {
                Report("배가 안 움직이면 띠도 안 움직인다 — 무대 배가 없다", false);
                return;
            }

            helm.position = Vector3.zero;
            coastline.Rebuild();
            Vector3 before = FirstVertexInWorld(coastline) - helm.position;

            // 지도 배는 그대로 두고 무대 배만 걷게 한다. 화면(배 기준)에서는 안 움직여야 한다.
            helm.position = new Vector3(140f, 0f, 90f);
            coastline.Rebuild();
            Vector3 after = FirstVertexInWorld(coastline) - helm.position;

            float moved = new Vector2(after.x - before.x, after.z - before.z).magnitude;

            Debug.Log($"[해안선] 지도 배 정지 — 무대 배만 {helm.position.magnitude:F0} m 걸었을 때 " +
                      $"띠가 배 기준으로 {moved:F3} m");

            Report($"지도 배가 안 움직이면 띠도 화면에서 안 움직인다 — {moved:F3} m " +
                   "(무대 배가 걸어도 홀더가 따라가므로 배 기준으로는 그대로여야 한다. " +
                   "화면에서 \"배 속도가 0인데 띠가 흐른다\"가 나왔던 자리다)",
                   moved < 0.01f);

            helm.position = Vector3.zero;
        }

        /// <summary>그린 첫 정점의 무대 세계 좌표. 안 그렸으면 NaN.</summary>
        private static Vector3 FirstVertexInWorld(SeaCoastline coastline)
        {
            Mesh mesh = coastline.coastFilter != null ? coastline.coastFilter.sharedMesh : null;
            if (mesh == null || mesh.vertexCount == 0)
            {
                return new Vector3(float.NaN, float.NaN, float.NaN);
            }

            return coastline.transform.TransformPoint(mesh.vertices[0]);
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
