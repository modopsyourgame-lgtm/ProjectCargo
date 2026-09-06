using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// <b>실제로 그려진 프레임을 기록한다.</b> Rebuild·Advance·카메라 Apply 를 <b>절대 안 부른다.</b>
    ///
    /// ── 왜 따로 있는가 ────────────────────────────────────────────
    ///
    /// 배치 검사(<see cref="SeaCoastlineCheck"/>)는 씬만 열고 <c>Rebuild()</c>를 직접 부른다.
    /// 그러면 "부르면 그려진다"만 재게 된다 — 화면이 틀린 자리는 <b>안 불릴 때</b>와
    /// <b>여러 프레임에 걸쳐</b> 생긴다. 실제로 판정 열일곱이 전부 통과인데 화면은 틀렸다.
    ///
    /// 그래서 여기는 아무것도 부르지 않고 <b>보기만</b> 한다.
    /// 게임이 스스로 돌린 프레임의 결과를 <c>frames.jsonl</c>로 남기고, 그 위에서 판정한다.
    ///
    /// ── <see cref="ProjectCargo.Combat.SeaCoastlineProbe"/>와 무엇이 다른가 ──
    ///
    /// 탐침은 <b>원인을 찾는</b> 자다 — 값을 찍기만 하고 판정하지 않는다.
    /// 무엇이 변하는지 모를 때 전수로 찍어 보는 데 쓴다. 필요 없어지면 지운다.
    ///
    /// 여기는 <b>고친 것을 붙잡는</b> 자다 — 판정을 내고 도장을 찍는다.
    /// 그리고 탐침이 못 보는 것을 본다: <b>뷰포트 좌표</b>. 눈에 보이는 자리는 그쪽이다.
    /// 카메라 좌표까지는 같지만, 화각·투영이 끼어드는 마지막 한 걸음은 여기서만 잰다.
    ///
    /// 창이 있어야 돈다(<c>windowOnly</c>) — 배치에는 렌더가 없어 프레임이 안 생긴다.
    /// </summary>
    [InitializeOnLoad]
    [LaunchesPlayModeCheck(Flag)]
    public static class SeaCoastlineLiveCheck
    {
        public const string Flag = "VOYAGE_COAST_LIVE_CHECK";
        const string PreviewFlag = "SeaCoastlineLiveCheck.Preview";

        static SeaCoastlineLiveCheck()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Flag, false)) return;
                SessionState.SetBool(Flag, false);
                var runner = new GameObject("Sea Coastline Live Check").AddComponent<SeaCoastlineLiveRunner>();
                runner.preview = SessionState.GetBool(PreviewFlag, false);
                SessionState.SetBool(PreviewFlag, false);
            };
        }

        [MenuItem("Tools/Voyage/Run Sea Coastline Live Check (Play) %#l")]
        public static void Run() => Launch(false);

        [MenuItem("Tools/Voyage/Preview Coastline Approach (Play) %#j")]
        public static void Preview() => Launch(true);

        [MenuItem("Tools/Voyage/Run Coastline Related Checks %#k")]
        public static void RelatedChecks()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play before launching checks.");
            SeaCoastlineCheck.Run();
            ManualSailingCheck.Run();
            LandCheck.Run();
            VoyageSimulationCheck.Run();
            CheckRosterCheck.Run();
            Debug.Log($"[해안실측] Balance stamp unchanged: {BalanceChecks.StampMatches(out string detail)} {detail}");
        }

        static void Launch(bool preview)
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play before launching the check.");
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            PlayModeCheckLaunchers.ClearAll();
            SessionState.SetBool(Flag, true);
            SessionState.SetBool(PreviewFlag, preview);
            EditorSceneManager.OpenScene("Assets/Scenes/Voyage.unity");
            EditorApplication.EnterPlaymode();
        }
    }

    [PlayModeCheck(SeaCoastlineLiveCheck.Flag, windowOnly: true)]
    public class SeaCoastlineLiveRunner : MonoBehaviour
    {
        public static readonly string[] WatchedFiles = {
            "Assets/Scripts/Editor/SeaCoastlineLiveCheck.cs", "Assets/Scripts/ShipController.cs",
            "Assets/Scripts/Combat/SeaCoastline.cs", "Assets/Scripts/MapToStage.cs",
            "Assets/Scripts/Combat/CombatShipController.cs", "Assets/Scripts/Combat/SeaFollow.cs",
            "Assets/Scripts/Combat/CombatCameraRig.cs", "Assets/Scripts/SeaStageLoader.cs",
            "Assets/Scenes/Voyage.unity", "Assets/Scenes/Sea.unity"
        };
        public bool preview;
        [Serializable] class Pose
        {
            public string name;
            public Vector3 position, scale;
            public Quaternion rotation;
            public Pose(Transform t)
            {
                name = t.name; position = t.position; rotation = t.rotation; scale = t.lossyScale;
            }
        }

        [Serializable] class Frame
        {
            public string phase;
            public int frame, edge, polygon;
            public float time, multiplier, mapSpeed, stageSpeed, targetSpeed, distance, landDepth, coastDistance;
            public bool manual, paused;
            public Vector3 map, stage, camera, holder, nearest, edgeFrom, edgeTo, sea;
            public Quaternion mapRotation, stageRotation, cameraRotation;
            public Pose[] parents;
            public Vector3[] worldVertices, cameraVertices, viewportVertices;
        }

        ShipController ship;
        CombatShipController helm;
        SeaCoastline coast;
        Camera seaCamera;
        LandMass land;
        SeaFollow follow;
        TimeAccelerator accelerator;
        StreamWriter writer;
        string phase;
        float phaseStart;
        int lastFrame = -1;
        Vector3 midpoint, outward, tangent;
        readonly List<Frame> samples = new List<Frame>();
        string output;
        int failures, verdicts;
        bool previewReady;

        IEnumerator Start()
        {
            Object.DontDestroyOnLoad(gameObject);
            var loader = Object.FindFirstObjectByType<SeaStageLoader>();
            float deadline = Time.realtimeSinceStartup + 60f;
            while ((loader == null || !loader.IsReady) && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                loader = Object.FindFirstObjectByType<SeaStageLoader>();
            }
            ship = Object.FindFirstObjectByType<ShipController>();
            coast = Object.FindFirstObjectByType<SeaCoastline>();
            land = Object.FindFirstObjectByType<LandMass>();
            helm = loader != null ? loader.Stage?.helm : null;
            accelerator = Object.FindFirstObjectByType<TimeAccelerator>();
            var rig = Object.FindFirstObjectByType<CombatCameraRig>();
            seaCamera = rig != null ? rig.GetComponent<Camera>() : null;
            follow = Object.FindFirstObjectByType<SeaFollow>();
            if (ship == null || coast == null || helm == null || land == null || seaCamera == null)
                throw new InvalidOperationException("Live coastline check: missing scene references.");

            accelerator.SelectStep(0);
            Object.FindFirstObjectByType<SailingControl>().GoManual();
            FindFixture();
            if (preview)
            {
                StopPreview();
                previewReady = true;
                Debug.Log("[해안실측] 접근 미리보기 준비됨 — Game 창의 버튼을 쓸 것. 씬은 저장하지 않는다");
                yield break;
            }
            output = Path.GetFullPath("Logs/CoastlineLive/" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(output);
            writer = new StreamWriter(Path.Combine(output, "frames.jsonl"));
            RenderPipelineManager.endCameraRendering += Capture;
            Debug.Log("[해안실측] Output: " + output);

            // Settle only once; both movement controllers remain enabled for every recorded frame.
            Place(2f, -outward);
            helm.ChangeSpeedStage(-helm.SpeedStage);
            helm.SetSpeedDirect(0f);
            yield return Measure("stage-zero", 30f);

            ship.SetManual(false);
            yield return Measure("auto-zero", 30f);
            ship.SetManual(true);

            // Control experiment: a paused map and a stopped helm, still using real LateUpdate/render.
            Place(0.5f, -outward);
            ship.IsPaused = true;
            yield return Measure("both-zero", 30f);

            ship.IsPaused = false;
            Place(0.5f, tangent);
            helm.ChangeSpeedStage(helm.speedStages.Length - 1);
            helm.SetSpeedDirect(helm.TargetSpeed);
            yield return Measure("parallel", 15f);

            // Exercise the same stop-stage command as S, then allow normal Update deceleration.
            helm.ChangeSpeedStage(-helm.SpeedStage);
            float stopDeadline = Time.realtimeSinceStartup + helm.secondsToMaxSpeed + 10f;
            while (helm.CurrentSpeed > 0f && Time.realtimeSinceStartup < stopDeadline) yield return null;
            Check("정상 감속이 0에 닿는다", helm.CurrentSpeed == 0f);
            yield return Measure("decelerated-zero", 30f);

            Place(MapToStage.StageRadiusMapUnits, -outward);
            ship.IsPaused = true;
            helm.ChangeSpeedStage(-helm.SpeedStage);
            helm.SetSpeedDirect(0f);
            yield return Measure("range-four-km", 2f);

            writer.Dispose(); writer = null;
            RenderPipelineManager.endCameraRendering -= Capture;
            File.WriteAllText(Path.Combine(output, "complete.txt"), $"verdicts={verdicts} failures={failures}\nReal rendered frames recorded. See summaries and frames.jsonl.");
            PlayCheckStamp.Write(nameof(SeaCoastlineLiveRunner), WatchedFiles, verdicts, failures);
            Debug.Log($"[해안실측] COMPLETE verdicts={verdicts} failures={failures} " + output);
            EditorApplication.isPlaying = false;
        }

        void FindFixture()
        {
            float best = -1f;
            foreach (var polygon in land.polygons)
            for (int i = 0; i < polygon.vertices.Count; i++)
            {
                Vector3 a = SeaCoastline.Flatten(polygon.vertices[i]);
                Vector3 b = SeaCoastline.Flatten(polygon.vertices[(i + 1) % polygon.vertices.Count]);
                Vector3 d = (b - a).normalized;
                Vector3 n = new Vector3(d.z, 0f, -d.x);
                Vector3 middle = (a + b) * 0.5f;
                Vector3 at = middle + n * MapToStage.StageRadiusMapUnits;
                if (Mathf.Abs(at.x) > ship.MapHalfSize - 20f || Mathf.Abs(at.z) > ship.MapHalfSize - 20f
                    || land.Contains(at) || Vector3.Distance(at, ship.route.EndPoint) < ship.dockRadius + 50f) continue;
                if ((b - a).magnitude <= best) continue;
                best = (b - a).magnitude; midpoint = middle; outward = n; tangent = d;
            }
            if (best < 0f) throw new InvalidOperationException("No coast fixture inside map bounds.");
            Debug.Log($"[해안실측] Fixture midpoint={midpoint:R} tangent={tangent:R} outward={outward:R}");
        }

        void Place(float km, Vector3 heading)
        {
            Vector3 at = midpoint + outward * km;
            at.y = ship.shipHeight;
            ship.transform.SetPositionAndRotation(at, Quaternion.LookRotation(heading));
            helm.transform.rotation = ship.transform.rotation;
            helm.SetRudderInput(0f);
        }

        IEnumerator Measure(string name, float seconds)
        {
            phase = null;
            for (int i = 0; i < 3; i++) yield return null;
            samples.Clear(); phaseStart = Time.realtimeSinceStartup; phase = name;
            while (samples.Count < 2 || samples[samples.Count - 1].time - samples[0].time < seconds)
            {
                if (Time.realtimeSinceStartup - phaseStart > seconds + 15f)
                    throw new InvalidOperationException("그려진 프레임이 없다 — Game 창을 열어야 한다");
                yield return null;
            }
            phase = null;
            writer.Flush();
            if (samples.Count < 2) throw new InvalidOperationException("No rendered frames: open Game view.");
            Frame first = samples[0], last = samples[samples.Count - 1];
            float cameraDrift = 0f, viewportDrift = 0f, stageDrift = 0f, mapDrift = 0f;
            bool sameCount = true;
            foreach (Frame f in samples)
            {
                stageDrift = Mathf.Max(stageDrift, Vector3.Distance(first.stage, f.stage));
                mapDrift = Mathf.Max(mapDrift, Vector3.Distance(first.map, f.map));
                if (f.cameraVertices.Length != first.cameraVertices.Length) { sameCount = false; continue; }
                for (int i = 0; i < f.cameraVertices.Length; i++)
                {
                    cameraDrift = Mathf.Max(cameraDrift, Vector3.Distance(first.cameraVertices[i], f.cameraVertices[i]));
                    viewportDrift = Mathf.Max(viewportDrift, Vector3.Distance(first.viewportVertices[i], f.viewportVertices[i]));
                }
            }
            string summary = $"{name}: frames={samples.Count} seconds={last.time-first.time:R} " +
                $"mapDisplacementKm={mapDrift:R} stageDisplacementM={stageDrift:R} " +
                $"cameraVertexDisplacementM={cameraDrift:R} viewportDisplacement={viewportDrift:R} sameVertexCount={sameCount} " +
                $"mapSpeed={first.mapSpeed:R}->{last.mapSpeed:R} stageSpeed={first.stageSpeed:R}->{last.stageSpeed:R} " +
                $"distanceKm={first.distance:R}->{last.distance:R}";
            File.WriteAllText(Path.Combine(output, name + ".txt"), summary);
            Debug.Log("[해안실측] " + summary);
            Check(name + " — 실제로 그려진 시간이 찼다", last.time - first.time >= seconds);
            Check(name + " — 부품과 카메라가 살아 있었다 (꺼 놓고 통과하는 것을 막는다)", ship.enabled && helm.enabled && coast.enabled && seaCamera.enabled);
            Check(name + " — 띠가 내내 보였다", sameCount && first.worldVertices.Length >= 4);
            if (name.EndsWith("zero"))
            {
                Check(name + " — 지도·무대·그려진 정점이 전부 멈춰 있다",
                    mapDrift == 0f && stageDrift == 0f && cameraDrift == 0f && viewportDrift == 0f && sameCount);
                Check(name + " — 두 속도 표시가 0이다", first.mapSpeed == 0f && last.mapSpeed == 0f);
            }
            if (name == "parallel")
            {
                float elapsed = last.time - first.time;
                Check("나란히 — 실제로 움직였다 (안 움직이고 통과하는 것을 막는다)", stageDrift / elapsed > 6f && mapDrift / elapsed > 0.5f);
                Check("나란히 — 띠가 무대 배 이동의 1.5배를 안 넘는다", cameraDrift <= stageDrift * 1.5f);
            }
            if (name == "both-zero") Check("해안 0.5 km에서 띠가 선체 260 m 밖에 있다", RibbonDistance(first) > 260f);
            if (name == "range-four-km")
            {
                bool inside = true;
                foreach (Vector3 vertex in first.worldVertices)
                {
                    Vector3 relative = vertex - first.sea;
                    inside &= Mathf.Abs(relative.x) <= MapToStage.StageRadiusMetres + 0.001f
                        && Mathf.Abs(relative.z) <= MapToStage.StageRadiusMetres + 0.001f
                        && SeaCoastline.Flatten(relative).magnitude <= MapToStage.StageRadiusMetres * Mathf.Sqrt(2f) + 0.001f;
                }
                Check("4 km 한계에서 띠가 실제 물 사각형 안에 있다", inside && Mathf.Abs(first.distance - MapToStage.StageRadiusMapUnits) < 0.001f);
            }
            Check(name + " — 해안선이 지금 LandMass 거리를 그대로 읽는다", Mathf.Abs(first.distance - first.coastDistance) < 0.001f);
        }

        static float RibbonDistance(Frame frame)
        {
            float distance = float.PositiveInfinity;
            for (int i = 0; i < frame.worldVertices.Length; i++)
                distance = Mathf.Min(distance, SeaCoastline.DistanceToSegment(frame.stage,
                    frame.worldVertices[i], frame.worldVertices[(i + 1) % frame.worldVertices.Length]));
            return distance;
        }

        void Check(string message, bool passed)
        {
            verdicts++;
            if (!passed) failures++;
            string line = $"{(passed ? "PASS" : "FAIL")} {message}";
            File.AppendAllText(Path.Combine(output, "verdicts.txt"), line + "\n");
            Verdict.Say("해안실측", message, passed);
        }

        void StopPreview()
        {
            ship.IsPaused = false;
            Place(3.9f, -outward);
            helm.ChangeSpeedStage(-helm.SpeedStage);
            helm.SetSpeedDirect(0f);
        }

        void OnGUI()
        {
            if (!previewReady) return;
            GUILayout.BeginArea(new Rect(12f, Screen.height - 105f, 490f, 100f), GUI.skin.box);
            GUILayout.Label("Coast approach / 1x / real map and stage movement");
            GUILayout.Label($"Map {ship.CurrentSpeed:F2} km/s | Stage {helm.CurrentSpeed:F2} m/s | Coast {coast.NearestCoastMapUnits:F3} km");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Start approach"))
            {
                StopPreview();
                helm.ChangeSpeedStage(helm.speedStages.Length - 1);
                helm.SetSpeedDirect(helm.TargetSpeed);
            }
            if (GUILayout.Button("Reset stopped at 3.9 km")) StopPreview();
            GUILayout.EndHorizontal(); GUILayout.EndArea();
        }

        void Capture(ScriptableRenderContext context, Camera camera)
        {
            if (camera != seaCamera || phase == null || lastFrame == Time.frameCount) return;
            lastFrame = Time.frameCount;
            var f = new Frame { phase = phase, frame = Time.frameCount, time = Time.realtimeSinceStartup,
                multiplier = accelerator.Multiplier, mapSpeed = ship.CurrentSpeed, stageSpeed = helm.CurrentSpeed,
                targetSpeed = helm.TargetSpeed, manual = ship.IsManual, paused = ship.IsPaused,
                map = ship.transform.position, stage = helm.transform.position, camera = camera.transform.position,
                holder = coast.coastFilter.transform.position, sea = follow.transform.position,
                mapRotation = ship.transform.rotation, stageRotation = helm.transform.rotation,
                cameraRotation = camera.transform.rotation, landDepth = land.DepthAt(ship.transform.position),
                coastDistance = coast.NearestCoastMapUnits };
            f.distance = float.PositiveInfinity;
            for (int p = 0; p < land.polygons.Count; p++)
            {
                var corners = land.polygons[p].vertices;
                for (int e = 0; e < corners.Count; e++)
                {
                    Vector3 a = SeaCoastline.Flatten(corners[e]), b = SeaCoastline.Flatten(corners[(e + 1) % corners.Count]);
                    Vector3 d = b - a, at = SeaCoastline.Flatten(f.map);
                    Vector3 nearest = a + d * Mathf.Clamp01(Vector3.Dot(at - a, d) / Mathf.Max(d.sqrMagnitude, 1e-12f));
                    float distance = Vector3.Distance(at, nearest);
                    if (distance >= f.distance) continue;
                    f.distance = distance; f.nearest = nearest; f.edgeFrom = a; f.edgeTo = b; f.polygon = p; f.edge = e;
                }
            }
            var parents = new List<Pose>();
            for (Transform t = coast.coastFilter.transform; t != null; t = t.parent) parents.Add(new Pose(t));
            f.parents = parents.ToArray();
            Vector3[] vertices = coast.coastFilter.sharedMesh.vertices;
            f.worldVertices = new Vector3[vertices.Length]; f.cameraVertices = new Vector3[vertices.Length];
            f.viewportVertices = new Vector3[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 world = coast.coastFilter.transform.TransformPoint(vertices[i]);
                f.worldVertices[i] = world; f.cameraVertices[i] = camera.transform.InverseTransformPoint(world);
                f.viewportVertices[i] = camera.WorldToViewportPoint(world);
            }
            writer.WriteLine(JsonUtility.ToJson(f)); samples.Add(f);
        }

        void OnDestroy()
        {
            RenderPipelineManager.endCameraRendering -= Capture;
            writer?.Dispose(); writer = null;
        }
    }
}
