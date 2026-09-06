#if UNITY_EDITOR
using System;
using System.Collections;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// <b>해안선이 화면에서 왜 틀렸는지 값으로 잰다.</b> 고치지 않는다 — 재기만 한다.
    ///
    /// ── 왜 필요한가 ────────────────────────────────────────────────
    ///
    /// <c>SeaCoastlineCheck</c>의 판정 아홉이 전부 통과인데 눈으로 보면 셋이 틀렸다.
    ///   ① 색이 회청색이 아니라 새까맣다
    ///   ② 띠가 화면 위에서 아래로 흘러간다 — 500 m 앞에 고정돼야 하는 자리다
    ///   ③ 배가 육지 근처가 아닌데도 띠가 보인다
    ///
    /// 배치 검사는 <b>재생 없이 씬만 열고 Rebuild를 직접 부른다.</b> 그러면
    /// 무대 배가 안 움직이고, 카메라가 안 돌고, 조명이 안 걸리고, 프레임이 안 흐른다.
    /// 그래서 "정지한 한 프레임의 정점 좌표"만 맞으면 통과한다 —
    /// 화면에 나오는 것은 그것 말고도 <b>재질·부모·움직임</b>이 정한다.
    ///
    /// 여기서 재는 것은 그 셋이다. 매 초 찍는다:
    ///   배의 지도 좌표와 가장 가까운 육지까지의 거리 (띠가 보이는 동안 정말 4 km 안인가)
    ///   그린 조각의 <b>무대 세계 좌표</b> (배 기준 어디에 놓이는가)
    ///   띠가 흘러가는 속도와 방향 (배 속도와 같은가 다른가 반대인가)
    ///   재질의 셰이더와 색 (Unlit 인가, 색이 무엇으로 들어가 있는가)
    ///
    /// ── SeaCoastlineLiveCheck 와 무엇이 다른가 ─────────────────────
    ///
    /// 여기는 <b>원인을 찾는</b> 자다 — 값을 찍기만 하고 판정하지 않는다.
    /// 무엇이 변하는지 모를 때 전수로 찍어 보는 데 쓴다. 다 찾고 나면 지워도 되는 자리다.
    ///
    /// 저쪽은 <b>고친 것을 붙잡는</b> 자다 — 판정을 내고 도장을 찍고, <b>뷰포트 좌표</b>까지 본다.
    /// 여기는 카메라 좌표까지만 본다. 화각·투영이 끼어드는 마지막 한 걸음은 저쪽에만 있다.
    ///
    /// 환경변수 VOYAGE_COAST_PROBE=1 일 때만 동작한다.
    /// </summary>
    [PlayModeCheck("VOYAGE_COAST_PROBE")]
    public static class SeaCoastlineProbe
    {
        /// <summary>이 탐침을 켜는 환경변수 이름.</summary>
        public const string Flag = "VOYAGE_COAST_PROBE";

        private const float TimeoutSeconds = 30f;
        private const int Ticks = 3;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Environment.GetEnvironmentVariable(Flag) != "1")
            {
                return;
            }

            var host = new GameObject("SeaCoastlineProbe");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Runner>();
        }

        private class Runner : MonoBehaviour
        {
            private IEnumerator Start()
            {
                var loader = UnityEngine.Object.FindFirstObjectByType<SeaStageLoader>();
                var accelerator = UnityEngine.Object.FindFirstObjectByType<TimeAccelerator>();
                var voyageShip = UnityEngine.Object.FindFirstObjectByType<ShipController>();
                var land = UnityEngine.Object.FindFirstObjectByType<LandMass>();

                if (loader == null || accelerator == null || voyageShip == null || land == null)
                {
                    Debug.LogError($"[해안탐침] 구성 누락 — loader {loader != null} / " +
                                   $"accel {accelerator != null} / 배 {voyageShip != null} / " +
                                   $"육지 {land != null}");
                    Quit();
                    yield break;
                }

                float waited = 0f;
                while (!loader.IsReady && waited < TimeoutSeconds)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                var coastline =
                    UnityEngine.Object.FindFirstObjectByType<SeaCoastline>(FindObjectsInactive.Include);
                var stage = UnityEngine.Object.FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);

                if (coastline == null || stage == null)
                {
                    Debug.LogError($"[해안탐침] 무대 누락 — 해안선 {coastline != null} / 무대 {stage != null}");
                    Quit();
                    yield break;
                }

                ReportMaterial(coastline);
                ReportParents(coastline, stage);

                // <b>해안 2 km 앞에 놓고 시작한다.</b> 계약 시작 자리는 육지에서 67 km라
                // 40초를 달려도 61 km까지밖에 안 줄어든다 — 아무것도 안 그리니 잴 것이 없다.
                // 그래서 그리는 자리로 옮긴 뒤, 멀어지는 쪽으로 달리게 한다.
                PlaceNearCoast(voyageShip, land, coastline);

                Debug.Log("[해안탐침] ── 매 초 (1x, 해안과 나란히) ──");
                Debug.Log("[해안탐침] " +
                          "초 | 지도배(x,z) | 육지km | 조각 | 무대배(x,z) | " +
                          "띠(배기준) | 화면이동m/초 | 배이동m/초");

                Vector3 lastBand = Vector3.positiveInfinity;
                Vector3 lastHelm = Vector3.positiveInfinity;
                float screenTotal = 0f;
                float screenWorst = 0f;
                float helmTotal = 0f;
                int samples = 0;

                for (int tick = 0; tick < Ticks; tick++)
                {
                    float slept = 0f;
                    while (slept < 1f)
                    {
                        slept += Time.unscaledDeltaTime;
                        yield return null;
                    }

                    Vector3 mapAt = voyageShip.transform.position;
                    Vector3 helmAt = stage.helm != null ? stage.helm.transform.position : Vector3.zero;

                    // <b>화면 기준이다.</b> 카메라가 무대 배를 따라가므로, 눈에 보이는 흐름은
                    // 띠의 세계 좌표가 아니라 <b>배에서 본 상대 좌표</b>의 변화다.
                    Vector3 band = Flat(FirstVertexInWorld(coastline) - helmAt);

                    string bandText = float.IsNaN(band.x) ? "없음" : $"({band.x:F0},{band.z:F0})";
                    string bandMoved = "—";
                    string helmMoved = "—";
                    string angle = "—";

                    if (!float.IsNaN(band.x) && !float.IsInfinity(lastBand.x) && !float.IsNaN(lastBand.x))
                    {
                        float screenStep = Flat(band - lastBand).magnitude;
                        float helmStep = Flat(helmAt - lastHelm).magnitude;
                        bandMoved = $"{screenStep:F1}";
                        helmMoved = $"{helmStep:F1}";

                        screenTotal += screenStep;
                        screenWorst = Mathf.Max(screenWorst, screenStep);
                        helmTotal += helmStep;
                        samples++;
                    }

                    // 자주 찍으면 60줄이 로그를 덮는다. 다섯 초마다 한 줄.
                    if (tick % 5 == 0)
                    {
                        Debug.Log($"[해안탐침] {tick,2} | ({mapAt.x:F1},{mapAt.z:F1}) | " +
                                  $"{coastline.NearestCoastMapUnits,6:F2} | {coastline.DrawnEdges,2} | " +
                                  $"({helmAt.x:F0},{helmAt.z:F0}) | {bandText,-16} | " +
                                  $"{bandMoved,8} | {helmMoved,6}");
                    }

                    lastBand = band;
                    lastHelm = helmAt;

                    // 3인칭을 유지한다. 배속을 올리면 지도로 넘어가 무대가 안 돈다.
                    accelerator.SelectStep(0);

                    // 배가 스스로 항로를 따라가면 다시 해안으로 붙는다. 멀어지는 쪽으로 붙잡는다.
                    // (자동 항행은 그대로 둔다 — 실제로 도는 대로 재야 한다)
                }

                if (samples > 0)
                {
                    float screenAverage = screenTotal / samples;
                    float helmAverage = helmTotal / samples;
                    Debug.Log($"[해안탐침] ── {samples}초 요약 ──");
                    Debug.Log($"[해안탐침] 띠의 화면상 이동 — 평균 {screenAverage:F1} m/초 / " +
                              $"최대 {screenWorst:F1} m/초");
                    Debug.Log($"[해안탐침] 무대 배 이동 — 평균 {helmAverage:F1} m/초");
                    Debug.Log($"[해안탐침] 비 — 띠 / 배 = " +
                              $"{(helmAverage > 0.01f ? screenAverage / helmAverage : float.NaN):F2}배 " +
                              "(1.5배를 넘으면 흐르는 무늬로 보인다)");
                }

                yield return ProveStopCause(voyageShip, land, coastline, stage);
                yield return CheckWhileStopped(voyageShip, land, coastline, stage);
                yield return CheckAngles(voyageShip, land, coastline, stage);
                yield return CheckFarAway(voyageShip, coastline);
                ReportMinimapScale();
                yield return CheckAcceleration(voyageShip, stage, accelerator);
                ReportSpeedSources(voyageShip, stage);

                Quit();
            }

            /// <summary>
            /// <b>"무대만 0인데 지도는 1 km/초로 달렸다"가 정말 원인이었는지 값으로 본다.</b>
            ///
            /// ShipController 주석이 그렇게 <b>단정</b>하는데 측정 기록이 없다.
            /// 셋을 잰다 —
            ///   ⓐ 배를 세우면 지도 배가 정말 멈추는가
            ///   ⓑ 고치기 전에는 얼마로 달렸는가 (IsHelmStopped 를 잠깐 무력화해서)
            ///   ⓒ 그 상태에서 띠가 실제로 멈추는가 / 돌아오는가
            ///
            /// ⓑ가 원인 증명이다. 끄면 증상이 돌아오고 켜면 사라져야 원인이다.
            /// 안 돌아오면 그 주석은 틀린 것이고, 진짜 원인은 다른 데 있다.
            /// </summary>
            private IEnumerator ProveStopCause(
                ShipController ship, LandMass land, SeaCoastline coastline, SeaStage stage)
            {
                Debug.Log("[해안탐침] ── 정지 원인을 껐다 켜서 확인한다 ──");

                PlaceNearCoast(ship, land, coastline);
                for (int f = 0; f < 5; f++) { yield return null; }

                CombatShipController helm = stage.helm;
                if (helm == null)
                {
                    Debug.LogError("[해안탐침] 무대 배가 없다 — 정지 원인을 못 잰다");
                    yield break;
                }

                // ── 켠 상태: 무대 배를 세운다 ──
                helm.ChangeSpeedStage(-helm.SpeedStage);
                helm.SetSpeedDirect(0f);
                for (int f = 0; f < 5; f++) { yield return null; }

                yield return Sample("고침 뒤 (IsHelmStopped 켜짐)", ship, helm, coastline, stage);

                // ── 끈 상태: 옛 규칙을 흉내 낸다 ──
                //
                // IsHelmStopped 는 private 이라 못 끈다. 대신 <b>그 조건을 깨뜨린다</b> —
                // 무대 배의 목표 속도를 양수로 두면 CurrentSpeed 는 0이어도
                // TargetSpeed > 0 이라 IsHelmStopped 가 false 가 된다.
                // 그게 곧 고치기 전 상태다: 무대는 0 m/초인데 지도는 계속 달린다.
                helm.SetSpeedDirect(0f);
                helm.ChangeSpeedStage(4);
                for (int f = 0; f < 2; f++) { yield return null; }
                helm.SetSpeedDirect(0f);

                yield return Sample("고치기 전 흉내 (무대 0 m/초 · 목표 > 0)",
                                    ship, helm, coastline, stage);

                helm.ResetToCruise();
            }

            /// <summary>
            /// 30프레임 동안 지도 배·무대 배·띠가 얼마나 가는지. 한 상태를 재는 자.
            /// </summary>
            private IEnumerator Sample(
                string label, ShipController ship, CombatShipController helm,
                SeaCoastline coastline, SeaStage stage)
            {
                Vector3 mapFrom = ship.transform.position;
                Vector3 helmFrom = helm.transform.position;
                Vector3 bandFrom = FirstVertexInWorld(coastline) - helm.transform.position;
                float seconds = 0f;

                for (int f = 0; f < 30; f++)
                {
                    seconds += Time.deltaTime;
                    yield return null;
                }

                Vector3 bandTo = FirstVertexInWorld(coastline) - helm.transform.position;
                float mapMoved = Flat(ship.transform.position - mapFrom).magnitude;
                float helmMoved = Flat(helm.transform.position - helmFrom).magnitude;
                float bandMoved = float.IsNaN(bandFrom.x) || float.IsNaN(bandTo.x)
                    ? float.NaN : Flat(bandTo - bandFrom).magnitude;

                Debug.Log($"[해안탐침] {label}");
                Debug.Log($"[해안탐침]   {seconds:F2}초 동안 — 지도 배 {mapMoved * 1000f:F1} m " +
                          $"({mapMoved / Mathf.Max(0.0001f, seconds) * 1000f:F0} m/초) / " +
                          $"무대 배 {helmMoved:F2} m / 띠(화면) {bandMoved:F1} m");
                Debug.Log($"[해안탐침]   지도 선속 {ship.CruiseSpeed:F3} unit/초 / " +
                          $"지도 이동속도 {ship.CurrentSpeed:F3} / " +
                          $"무대 선속 {helm.CurrentSpeed:F2} m/초 / 목표 {helm.TargetSpeed:F2} m/초 / " +
                          $"육지 {coastline.NearestCoastMapUnits:F3} km");
            }

            /// <summary>
            /// <b>배를 세우고 매 프레임 전수로 찍는다.</b>
            ///
            /// 지도 배가 안 움직이면 지도 오프셋도 안 변하니 띠는 멈춰야 한다.
            /// 그런데 화면에서는 움직인다 — 그러면 원인은 지도 쪽이 아니다.
            /// 무엇이 변하는지 <b>전부</b> 찍어서 찾는다. 후보를 미리 정하지 않는다.
            /// </summary>
            private IEnumerator CheckWhileStopped(
                ShipController ship, LandMass land, SeaCoastline coastline, SeaStage stage)
            {
                Debug.Log("[해안탐침] ── 배를 세우고 매 프레임 (원인 찾기) ──");

                Vector3 near = PlaceNearCoast(ship, land, coastline);
                ship.IsPaused = true;

                var rig = UnityEngine.Object.FindFirstObjectByType<CombatCameraRig>(
                    FindObjectsInactive.Include);
                Camera camera = rig != null ? rig.GetComponentInChildren<Camera>(true) : null;

                // 부모 사슬을 한 번 통째로 찍는다. 중간에 움직이는 것이 끼어 있으면 여기서 보인다.
                var chain = new System.Text.StringBuilder();
                for (Transform at = coastline.transform; at != null; at = at.parent)
                {
                    chain.Insert(0, $"{at.name}{at.position} <- ");
                }

                Debug.Log($"[해안탐침] 띠 부모 사슬 — {chain}");
                Debug.Log($"[해안탐침] 카메라 — {(camera != null ? camera.name : "없음")} / " +
                          $"리그 {(rig != null ? rig.name : "없음")}");

                Debug.Log("[해안탐침] 프레임 | 지도배 | 무대배 | 무대배각 | 카메라 | 카메라각 | " +
                          "홀더 | 띠정점 | 최근접점 | 육지km");

                for (int frame = 0; frame < 12; frame++)
                {
                    yield return null;

                    Vector3 helmAt = stage.helm != null
                        ? stage.helm.transform.position : Vector3.zero;
                    float helmYaw = stage.helm != null
                        ? stage.helm.transform.eulerAngles.y : 0f;
                    Vector3 cameraAt = camera != null ? camera.transform.position : Vector3.zero;
                    float cameraYaw = camera != null ? camera.transform.eulerAngles.y : 0f;
                    Vector3 vertex = FirstVertexInWorld(coastline);
                    Vector3 closest = NearestCoastPoint(land, ship.transform.position);

                    Debug.Log($"[해안탐침] {frame,2} | " +
                              $"({ship.transform.position.x:F2},{ship.transform.position.z:F2}) | " +
                              $"({helmAt.x:F1},{helmAt.z:F1}) | {helmYaw,6:F1} | " +
                              $"({cameraAt.x:F1},{cameraAt.z:F1}) | {cameraYaw,6:F1} | " +
                              $"({coastline.transform.position.x:F1},{coastline.transform.position.z:F1}) | " +
                              $"({vertex.x:F1},{vertex.z:F1}) | " +
                              $"({closest.x:F2},{closest.z:F2}) | " +
                              $"{coastline.NearestCoastMapUnits:F3}");
                }

                // <b>카메라 기준</b>으로도 본다. 눈에 보이는 것은 이쪽이다.
                Debug.Log("[해안탐침] ── 같은 12프레임을 카메라 기준으로 ──");
                Vector3 lastSeen = Vector3.positiveInfinity;
                float seenTotal = 0f;
                int seenSamples = 0;

                for (int frame = 0; frame < 12; frame++)
                {
                    yield return null;

                    Vector3 vertex = FirstVertexInWorld(coastline);
                    if (float.IsNaN(vertex.x) || camera == null) { continue; }

                    // 카메라 좌표계로 옮긴다 — 화면에서 어디에 보이는지.
                    Vector3 seen = camera.transform.InverseTransformPoint(vertex);
                    if (!float.IsInfinity(lastSeen.x))
                    {
                        float moved = (seen - lastSeen).magnitude;
                        seenTotal += moved;
                        seenSamples++;
                        Debug.Log($"[해안탐침] {frame,2} | 카메라 기준 ({seen.x:F1},{seen.z:F1}) / " +
                                  $"한 프레임에 {moved:F2} m / dt {Time.deltaTime * 1000f:F0} ms");
                    }

                    lastSeen = seen;
                }

                if (seenSamples > 0)
                {
                    Debug.Log($"[해안탐침] 배가 <b>정지</b>인데 띠가 카메라 기준으로 " +
                              $"한 프레임에 평균 {seenTotal / seenSamples:F2} m 움직인다");
                }

                ship.IsPaused = false;
            }

            /// <summary>가장 가까운 육지 위의 점. 띠가 그쪽을 가리키는지 보려고.</summary>
            private static Vector3 NearestCoastPoint(LandMass land, Vector3 shipAt)
            {
                Vector3 best = Vector3.zero;
                float nearest = float.PositiveInfinity;
                Vector3 flat = SeaCoastline.Flatten(shipAt);

                foreach (LandMass.Polygon polygon in land.polygons)
                {
                    for (int i = 0; i < polygon.vertices.Count; i++)
                    {
                        Vector3 from = SeaCoastline.Flatten(polygon.vertices[i]);
                        Vector3 to = SeaCoastline.Flatten(
                            polygon.vertices[(i + 1) % polygon.vertices.Count]);

                        Vector3 span = to - from;
                        float length2 = span.sqrMagnitude;
                        float t = length2 <= 1e-9f
                            ? 0f : Mathf.Clamp01(Vector3.Dot(flat - from, span) / length2);
                        Vector3 point = from + span * t;
                        float distance = Vector3.Distance(flat, point);

                        if (distance < nearest) { nearest = distance; best = point; }
                    }
                }

                return best;
            }

            /// <summary>
            /// <b>흐름이 어느 각도에서 오는가.</b>
            ///
            /// 해안과 나란히 갈 때는 0.0 m/초였다. 그런데 화면에서는 흐른다.
            /// 그러면 흐름은 <b>수직 성분</b>에서 온다는 뜻이다 — 항로가 해안을 비껴 지날 때다.
            ///
            /// 배를 각도마다 <b>손으로</b> 옮긴다. 자동 항행에 맡기면 해안에 붙어 미끄러져
            /// 언제나 나란히가 되고, 그러면 재려던 각도를 못 잰다.
            /// 지도 배의 1x 속도(1 km/초)로 그 각도로 밀어 놓고 띠가 화면에서 얼마나 가는지 본다.
            /// </summary>
            private IEnumerator CheckAngles(
                ShipController ship, LandMass land, SeaCoastline coastline, SeaStage stage)
            {
                Debug.Log("[해안탐침] ── 흐름이 어느 각도에서 오는가 (손으로 민다) ──");
                Debug.Log("[해안탐침] 각도 | 시작 육지km | 띠 화면이동 m/초 | 조각 | 몇 초 만에 4km 밖");

                Vector3 edgeFrom = Vector3.zero;
                Vector3 edgeTo = Vector3.zero;
                Vector3 outward = Vector3.forward;
                float longest = -1f;

                foreach (LandMass.Polygon polygon in land.polygons)
                {
                    Vector3 centre = Vector3.zero;
                    foreach (Vector3 v in polygon.vertices) { centre += v; }
                    centre /= Mathf.Max(1, polygon.vertices.Count);

                    for (int i = 0; i < polygon.vertices.Count; i++)
                    {
                        Vector3 a = polygon.vertices[i];
                        Vector3 b = polygon.vertices[(i + 1) % polygon.vertices.Count];
                        float length = Vector3.Distance(a, b);
                        if (length <= longest) { continue; }

                        longest = length;
                        edgeFrom = a;
                        edgeTo = b;
                        outward = SeaCoastline.Flatten(((a + b) * 0.5f) - centre).normalized;
                    }
                }

                Vector3 along = SeaCoastline.Flatten(edgeTo - edgeFrom).normalized;
                Vector3 middle = (edgeFrom + edgeTo) * 0.5f;

                // <b>자동 항행을 멈춘다.</b> 안 멈추면 배가 항로로 돌아가 버려 재려던 각도를 못 잰다 —
                // 실제로 2 km 앞에 놓았더니 1초 만에 0.5 km 로 붙어 언제나 나란히가 됐다.
                // ShipController.Update 가 Advance 를 부르고 ApplyPosition 이 항로에서 자리를
                // 다시 계산한다 — 옮겨 놓은 것을 매 프레임 지운다. 그래서 부품을 끈다.
                var sailing = UnityEngine.Object.FindFirstObjectByType<SailingControl>();
                bool sailingWas = sailing != null && sailing.enabled;
                if (sailing != null) { sailing.enabled = false; }
                bool shipWas = ship.enabled;
                ship.enabled = false;

                foreach (float degrees in new[] { 0f, 5f, 15f, 45f, 90f })
                {
                    // 해안에서 3.9 km — 그리는 한계(4 km) 바로 안쪽에서 시작한다.
                    Vector3 at = SeaCoastline.Flatten(middle + outward * 3.9f);
                    // 해안에서 <b>멀어지는</b> 쪽으로 민다. 가까워지면 KeepAtSea 가 끼어든다.
                    Vector3 heading = Quaternion.AngleAxis(degrees, Vector3.up) * along;
                    heading = (heading + outward * Mathf.Sin(degrees * Mathf.Deg2Rad)).normalized;
                    heading = Vector3.Slerp(along, outward, degrees / 90f).normalized;

                    float total = 0f;
                    int samples = 0;
                    int drawn = 0;
                    float leftAt = -1f;
                    Vector3 last = Vector3.positiveInfinity;

                    for (int step = 0; step < 12; step++)
                    {
                        ship.transform.position =
                            new Vector3(at.x, ship.transform.position.y, at.z);
                        ship.transform.rotation = Quaternion.LookRotation(heading, Vector3.up);

                        // 프레임을 흘려 LateUpdate 가 돌게 한다. 직접 Rebuild 를 부르면
                        // "부르면 그려진다"만 재게 된다.
                        for (int f = 0; f < 3; f++) { yield return null; }

                        Vector3 helm = stage.helm != null
                            ? stage.helm.transform.position : Vector3.zero;
                        Vector3 band = Flat(FirstVertexInWorld(coastline) - helm);
                        drawn = coastline.DrawnEdges;

                        if (drawn > 0 && !float.IsInfinity(last.x) && !float.IsNaN(last.x)
                            && !float.IsNaN(band.x))
                        {
                            total += Flat(band - last).magnitude;
                            samples++;
                        }

                        if (drawn == 0 && leftAt < 0f) { leftAt = step; }

                        if (step == 0 || step == 3)
                        {
                            Debug.Log($"[해안탐침]   {degrees:F0}도 {step}초 — 배 " +
                                      $"({ship.transform.position.x:F1},{ship.transform.position.z:F1}) / " +
                                      $"육지 {coastline.NearestCoastMapUnits:F2} km / 조각 {drawn} / " +
                                      $"띠(배기준) ({band.x:F0},{band.z:F0})");
                        }
                        last = float.IsNaN(band.x) ? Vector3.positiveInfinity : band;

                        // 1x 지도 속도로 1초치를 민다.
                        at = SeaCoastline.Flatten(at + heading * ship.baseSpeed);
                    }

                    float perSecond = samples > 0 ? total / samples : float.NaN;
                    Debug.Log($"[해안탐침] {degrees,3:F0}도 | {3.9f,10:F1} | {perSecond,14:F1} | " +
                              $"{drawn,3} | {(leftAt < 0f ? "안 나감" : leftAt + "초")}");
                }

                if (sailing != null) { sailing.enabled = sailingWas; }
                ship.enabled = shipWas;
            }

            /// <summary>
            /// <b>멀어지면 정말 지워지는가.</b> ③의 물음이다.
            ///
            /// 배를 육지에서 멀리 옮기고 <b>프레임이 흐르게 둔다.</b> Rebuild 를 직접 부르면
            /// "부르면 지워진다"만 재게 된다 — 화면이 틀린 자리는 <b>안 불릴 때</b>다.
            /// </summary>
            private IEnumerator CheckFarAway(ShipController ship, SeaCoastline coastline)
            {
                Debug.Log("[해안탐침] ── 멀어지면 지워지는가 ──");

                int before = VertexCount(coastline);
                Debug.Log($"[해안탐침] 옮기기 전 — 가장 가까운 육지 {coastline.NearestCoastMapUnits:F2} km / " +
                          $"조각 {coastline.DrawnEdges}개 / 정점 {before}개");

                Vector3 far = new Vector3(1500f, ship.transform.position.y, -1500f);
                ship.transform.position = far;

                // 프레임을 몇 장 흘린다. LateUpdate 가 도는지 여기서 갈린다.
                for (int i = 0; i < 5; i++) { yield return null; }

                Debug.Log($"[해안탐침] 옮긴 뒤(프레임만 흘림) — 자리 ({far.x:F0},{far.z:F0}) / " +
                          $"가장 가까운 육지 {coastline.NearestCoastMapUnits:F2} km / " +
                          $"조각 {coastline.DrawnEdges}개 / 정점 {VertexCount(coastline)}개 / " +
                          $"렌더러 켜짐 {IsRendering(coastline)}");

                // 부품을 꺼 보고, 그 상태에서 다시 가까이 옮긴다 — 멈춘 동안 남는 그림이 있는지.
                coastline.enabled = false;
                ship.transform.position = new Vector3(1072.4f, ship.transform.position.y, 2415.2f);
                for (int i = 0; i < 5; i++) { yield return null; }

                Debug.Log($"[해안탐침] 부품을 끄고 가까이 — 가장 가까운 육지 " +
                          $"{coastline.NearestCoastMapUnits:F2} km / 조각 {coastline.DrawnEdges}개 / " +
                          $"정점 {VertexCount(coastline)}개 (꺼져 있으면 값이 안 바뀐다)");

                coastline.enabled = true;
                for (int i = 0; i < 5; i++) { yield return null; }

                Debug.Log($"[해안탐침] 다시 켜고 — 조각 {coastline.DrawnEdges}개 / " +
                          $"정점 {VertexCount(coastline)}개");
            }

            /// <summary>
            /// <b>시간 가속이 두 속도에 똑같이 걸리는가.</b>
            ///
            /// 비율을 상수로 박기 전에 물어야 한다. 한쪽에만 걸리면 가속할 때마다 어긋난다.
            /// 배속마다 두 배의 실제 이동을 재서 비율이 유지되는지 본다.
            /// </summary>
            private IEnumerator CheckAcceleration(
                ShipController ship, SeaStage stage, TimeAccelerator accelerator)
            {
                Debug.Log("[해안탐침] ── 시간 가속이 두 속도에 같이 걸리는가 ──");
                Debug.Log("[해안탐침] 배속 | 지도배 km/초 | 무대배 m/초 | 무대(m) / 지도(m) 비율");

                // 먼바다에 둔다 — 해안에 붙어 미끄러지면 속도가 아니라 미끄러짐을 재게 된다.
                ship.transform.position = new Vector3(1500f, ship.transform.position.y, -1500f);
                for (int i = 0; i < 3; i++) { yield return null; }

                foreach (int step in new[] { 0, 1, 2, 3 })
                {
                    accelerator.SelectStep(step);
                    for (int i = 0; i < 3; i++) { yield return null; }

                    Vector3 mapFrom = ship.transform.position;
                    Vector3 helmFrom = stage.helm != null
                        ? stage.helm.transform.position : Vector3.zero;

                    float slept = 0f;
                    while (slept < 2f)
                    {
                        slept += Time.unscaledDeltaTime;
                        yield return null;
                    }

                    float mapPerSecond = Flat(ship.transform.position - mapFrom).magnitude / slept;
                    float helmPerSecond = stage.helm != null
                        ? Flat(stage.helm.transform.position - helmFrom).magnitude / slept : 0f;

                    // 지도 이동을 무대 미터로 바꿔 견준다. 0으로 나누지 않는다.
                    float mapMetres = mapPerSecond * MapToStage.MetresPerMapUnit;
                    string ratio = mapMetres > 0.001f
                        ? $"{helmPerSecond / mapMetres:F5} (1/{mapMetres / Mathf.Max(0.001f, helmPerSecond):F0})"
                        : "지도가 안 움직였다";

                    Debug.Log($"[해안탐침] {accelerator.Multiplier,3:0.#}x | {mapPerSecond,10:F3} | " +
                              $"{helmPerSecond,9:F2} | {ratio}");
                }

                accelerator.SelectStep(0);
            }

            /// <summary>두 속도가 어디서 정해졌는지. 실측인지 그냥 들어온 값인지.</summary>
            private static void ReportSpeedSources(ShipController ship, SeaStage stage)
            {
                Debug.Log("[해안탐침] ── 두 속도의 출처 ──");
                Debug.Log($"[해안탐침] 지도 ShipController.baseSpeed = {ship.baseSpeed} unit/초 " +
                          "(1 unit = 1 km)");

                if (stage.helm != null)
                {
                    Debug.Log($"[해안탐침] 무대 CombatShipController.maxSpeed = {stage.helm.maxSpeed} m/초 / " +
                              $"단계 {stage.helm.SpeedStage} / 지금 {stage.helm.CurrentSpeed:F2} m/초 / " +
                              $"목표 {stage.helm.TargetSpeed:F2} m/초");
                }

                Debug.Log($"[해안탐침] 설정값에서 끌어온 비율 — " +
                          $"maxSpeed {(stage.helm != null ? stage.helm.maxSpeed : 0f)} / " +
                          $"(baseSpeed {ship.baseSpeed} x {MapToStage.MetresPerMapUnit}) = " +
                          $"{(ship.baseSpeed > 0f && stage.helm != null ? stage.helm.maxSpeed / (ship.baseSpeed * MapToStage.MetresPerMapUnit) : 0f):F5}");
            }

            /// <summary>4 km 가 미니맵에서 몇 픽셀인가. ③이 "안 보이는 거리"인지 가른다.</summary>
            private static void ReportMinimapScale()
            {
                var minimap = UnityEngine.Object.FindFirstObjectByType<MinimapView>();
                var controller = UnityEngine.Object.FindFirstObjectByType<TopDownCameraController>();
                if (controller == null || controller.targetCamera == null)
                {
                    Debug.LogError("[해안탐침] 미니맵 축척 — 지도 카메라를 못 찾았다");
                    return;
                }

                Camera map = controller.targetCamera;
                Rect view = map.rect;
                float heightPixels = Screen.height * view.height;
                float kmPerScreen = map.orthographicSize * 2f;
                float pixelsPerKm = heightPixels / Mathf.Max(0.0001f, kmPerScreen);

                Debug.Log($"[해안탐침] 미니맵 축척 — 화면 {Screen.width}x{Screen.height} / " +
                          $"뷰포트 {view} / 세로 {heightPixels:F0}px / " +
                          $"세로가 담는 거리 {kmPerScreen:F0} km / km당 {pixelsPerKm:F3}px");
                Debug.Log($"[해안탐침] 미니맵에서 4 km — {pixelsPerKm * 4f:F2}px " +
                          $"(미니맵 켜짐 {(minimap != null ? minimap.isActiveAndEnabled.ToString() : "없음")})");
            }

            private static int VertexCount(SeaCoastline coastline)
            {
                return coastline.coastFilter != null && coastline.coastFilter.sharedMesh != null
                    ? coastline.coastFilter.sharedMesh.vertexCount : -1;
            }

            private static string IsRendering(SeaCoastline coastline)
            {
                var renderer = coastline.GetComponent<MeshRenderer>();
                return renderer == null ? "없음" : renderer.enabled.ToString();
            }

            /// <summary>
            /// 배를 해안 2 km 앞에 놓고, <b>멀어지는 쪽</b>으로 달리게 한다.
            ///
            /// 가까워지는 쪽으로 두면 육지에 처박혀 미끄러지기 시작하고, 그러면 재는 것이
            /// "해안선이 어떻게 보이는가"가 아니라 "미끄러짐이 어떻게 도는가"가 된다.
            /// </summary>
            private static Vector3 PlaceNearCoast(
                ShipController ship, LandMass land, SeaCoastline coastline)
            {
                Vector3 best = Vector3.zero;
                Vector3 outward = Vector3.forward;
                float longest = -1f;

                foreach (LandMass.Polygon polygon in land.polygons)
                {
                    Vector3 centre = Vector3.zero;
                    foreach (Vector3 v in polygon.vertices) { centre += v; }
                    centre /= Mathf.Max(1, polygon.vertices.Count);

                    for (int i = 0; i < polygon.vertices.Count; i++)
                    {
                        Vector3 from = polygon.vertices[i];
                        Vector3 to = polygon.vertices[(i + 1) % polygon.vertices.Count];
                        float length = Vector3.Distance(from, to);
                        if (length <= longest) { continue; }

                        longest = length;
                        Vector3 middle = (from + to) * 0.5f;
                        Vector3 away = SeaCoastline.Flatten(middle - centre).normalized;
                        best = middle;
                        outward = away;
                    }
                }

                Vector3 at = SeaCoastline.Flatten(best + outward * 2f);
                ship.transform.position = new Vector3(at.x, ship.transform.position.y, at.z);
                ship.transform.rotation = Quaternion.LookRotation(outward, Vector3.up);

                coastline.Rebuild();
                Debug.Log($"[해안탐침] 배를 옮겼다 — 가장 긴 변 {longest:F0} km 의 가운데에서 " +
                          $"바깥으로 2 km / 자리 ({at.x:F1},{at.z:F1}) / " +
                          $"육지 안 {land.Contains(at)} / 가장 가까운 육지 {coastline.NearestCoastMapUnits:F2} km / " +
                          $"조각 {coastline.DrawnEdges}개");
                return at;
            }

            /// <summary>재질이 무엇인지. Unlit 인가, 색이 실제로 무엇으로 들어가 있는가.</summary>
            private static void ReportMaterial(SeaCoastline coastline)
            {
                var renderer = coastline.GetComponent<MeshRenderer>();
                if (renderer == null || renderer.sharedMaterial == null)
                {
                    Debug.LogError("[해안탐침] 재질 — 렌더러나 재질이 없다");
                    return;
                }

                Material material = renderer.sharedMaterial;
                string shader = material.shader != null ? material.shader.name : "없음";
                Color baseColour = material.HasProperty("_BaseColor")
                    ? material.GetColor("_BaseColor") : Color.magenta;

                Debug.Log($"[해안탐침] 재질 — 이름 {material.name} / 셰이더 {shader} / " +
                          $"Unlit {shader.Contains("Unlit")}");
                Debug.Log($"[해안탐침] 재질 색 — _BaseColor {ColorUtility.ToHtmlStringRGB(baseColour)} " +
                          $"(r{baseColour.r:F3} g{baseColour.g:F3} b{baseColour.b:F3}) / 목표 465A6E");
                Debug.Log($"[해안탐침] 재질 그림자 — 드리움 {renderer.shadowCastingMode} / " +
                          $"받음 {renderer.receiveShadows} / 큐 {material.renderQueue}");
            }

            /// <summary>띠가 무엇에 매달려 있는지. 배에 매달렸는지 무대 원점에 매달렸는지.</summary>
            private static void ReportParents(SeaCoastline coastline, SeaStage stage)
            {
                Transform holder = coastline.transform;
                var chain = new System.Text.StringBuilder(holder.name);
                for (Transform at = holder.parent; at != null; at = at.parent)
                {
                    chain.Insert(0, at.name + " / ");
                }

                Debug.Log($"[해안탐침] 띠의 부모 사슬 — {chain}");
                Debug.Log($"[해안탐침] 띠 홀더 위치 — 세계 {holder.position} / 지역 {holder.localPosition}");

                if (stage.helm != null)
                {
                    Debug.Log($"[해안탐침] 무대 배 위치 — 세계 {stage.helm.transform.position}");
                }

                var follow = UnityEngine.Object.FindFirstObjectByType<SeaFollow>(FindObjectsInactive.Include);
                Debug.Log($"[해안탐침] 바다 평면 따라다니기 — {(follow != null ? follow.name : "없음")} / " +
                          $"대상 {(follow != null && follow.target != null ? follow.target.name : "없음")}");
            }

            /// <summary>그린 첫 조각의 정점을 무대 세계 좌표로. 안 그렸으면 NaN.</summary>
            private static Vector3 FirstVertexInWorld(SeaCoastline coastline)
            {
                if (coastline.coastFilter == null || coastline.coastFilter.sharedMesh == null)
                {
                    return new Vector3(float.NaN, float.NaN, float.NaN);
                }

                Vector3[] points = coastline.coastFilter.sharedMesh.vertices;
                if (points.Length == 0)
                {
                    return new Vector3(float.NaN, float.NaN, float.NaN);
                }

                return coastline.transform.TransformPoint(points[0]);
            }

            private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

            private static void Quit()
            {
                Debug.Log("[해안탐침] 끝");
                UnityEditor.EditorApplication.isPlaying = false;
            }
        }
    }
}
#endif
