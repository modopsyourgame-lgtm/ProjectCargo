using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 씬을 Tools/landprobe 하네스가 읽을 수 있는 꼴로 내보낸다.
    ///
    /// 하네스는 Unity 밖에서 도는 콘솔 프로그램이라 씬(YAML)을 직접 못 읽는다. 그렇다고
    /// 씬 값을 하네스 안에 손으로 베껴 두면, 씬을 고쳤을 때 하네스는 <b>옛 세계를 재면서
    /// 통과한다.</b> 그건 실패보다 나쁘다 — 회귀 검사가 있다고 믿게 되니까.
    ///
    /// 그래서 씬 파일의 해시를 함께 적는다. 하네스는 돌기 전에 그 해시가 지금 씬과 맞는지
    /// 먼저 보고, 어긋나면 아무것도 재지 않고 실패로 끝난다. 균형 도장과 같은 방식이다.
    ///
    /// 씬을 구울 때마다 자동으로 다시 나간다. 사람이 기억해서 눌러야 하는 것으로 두면
    /// 언젠가 안 누르고, 그날부터 회귀 검사는 거짓말을 시작한다.
    /// </summary>
    [NotACheck("검사가 아니라 씬을 하네스가 읽을 꼴로 내보내는 도구다")]
    public static class WorldExport
    {
        public const string OutputPath = "Tools/landprobe/world.json";
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        [MenuItem("Tools/Voyage/Export World Snapshot")]
        public static void Export()
        {
            if (CompileGuard.Busy("Export World Snapshot"))
            {
                return;
            }

            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);
            ExportOpenScene();
        }

        /// <summary>이미 열려 있는 씬을 내보낸다. 빌더가 씬을 저장한 직후에 부른다.</summary>
        public static void ExportOpenScene()
        {
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var zone = Object.FindFirstObjectByType<DangerZone>();
            var storm = Object.FindFirstObjectByType<StormZone>();
            var land = Object.FindFirstObjectByType<LandMass>();
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var trigger = Object.FindFirstObjectByType<StormTrigger>();
            var contract = Object.FindFirstObjectByType<ActiveContract>();
            var editor = Object.FindFirstObjectByType<RouteEditor>();

            if (route == null || zone == null || storm == null || land == null
                || registry == null || ledger == null || trigger == null
                || contract == null || editor == null)
            {
                Debug.LogError("[내보내기] 구성 누락 — 씬 스냅숏을 내보내지 못했다");
                return;
            }

            var json = new StringBuilder();
            json.Append("{\n");
            json.Append($"  \"sceneHash\": \"{Hash(VoyageScenePath)}\",\n");
            json.Append($"  \"scenePath\": \"{VoyageScenePath}\",\n");

            json.Append("  \"prices\": {\n");
            json.Append($"    \"shippingPerKm\": {N(ledger.shippingPerKm)},\n");
            json.Append($"    \"fuelPerKm\": {N(ledger.fuelPerKm)},\n");
            json.Append($"    \"crewPerKm\": {N(ledger.crewPerKm)},\n");
            json.Append($"    \"repairPerHullDamage\": {N(ledger.repairPerHullDamage)},\n");
            json.Append($"    \"raidLossPerEvent\": {N(contract.RaidLossPerEvent)},\n");
            json.Append($"    \"stormDamagePerInsideKm\": {N(trigger.damagePerInsideKm)},\n");
            json.Append($"    \"kilometresPerEvent\": {N(zone.kilometresPerEvent)},\n");
            json.Append($"    \"baseEvents\": {zone.baseEvents},\n");
            json.Append($"    \"maxEvents\": {zone.maxEvents},\n");
            json.Append($"    \"maxWaypoints\": {editor.maxWaypoints}\n");
            json.Append("  },\n");

            json.Append("  \"ports\": [\n");
            for (int i = 0; i < registry.ports.Count; i++)
            {
                PortMarker port = registry.ports[i];
                json.Append($"    {{ \"name\": \"{port.portName}\", " +
                            $"\"x\": {N(port.Position.x)}, \"z\": {N(port.Position.z)} }}" +
                            (i < registry.ports.Count - 1 ? "," : string.Empty) + "\n");
            }

            json.Append("  ],\n");

            AppendCircles(json, "dangerCircles", zone.circles, comma: true);
            AppendCircles(json, "stormCircles", storm.circles, comma: true);

            json.Append("  \"landPolygons\": [\n");
            for (int i = 0; i < land.polygons.Count; i++)
            {
                LandMass.Polygon polygon = land.polygons[i];
                json.Append($"    {{ \"name\": \"{polygon.name}\", \"vertices\": [");
                for (int v = 0; v < polygon.vertices.Count; v++)
                {
                    json.Append($"[{N(polygon.vertices[v].x)}, {N(polygon.vertices[v].z)}]" +
                                (v < polygon.vertices.Count - 1 ? ", " : string.Empty));
                }

                json.Append("] }" + (i < land.polygons.Count - 1 ? "," : string.Empty) + "\n");
            }

            json.Append("  ]\n");
            json.Append("}\n");

            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
            File.WriteAllText(OutputPath, json.ToString(), new UTF8Encoding(false));

            Debug.Log($"[내보내기] {OutputPath} — 항구 {registry.ports.Count}개 / " +
                      $"위험 원 {zone.circles.Count}개 / 폭풍 원 {storm.circles.Count}개 / " +
                      $"육지 {land.polygons.Count}개 / 씬 해시 {Hash(VoyageScenePath).Substring(0, 8)}");
        }

        private static void AppendCircles(
            StringBuilder json, string key, List<DangerZone.Circle> circles, bool comma)
        {
            json.Append($"  \"{key}\": [\n");
            for (int i = 0; i < circles.Count; i++)
            {
                DangerZone.Circle circle = circles[i];
                json.Append($"    {{ \"name\": \"{circle.name}\", " +
                            $"\"x\": {N(circle.center.x)}, \"z\": {N(circle.center.z)}, " +
                            $"\"r\": {N(circle.radius)} }}" +
                            (i < circles.Count - 1 ? "," : string.Empty) + "\n");
            }

            json.Append("  ]" + (comma ? "," : string.Empty) + "\n");
        }

        /// <summary>왕복하는 표기. 마지막 자리가 깎이면 통과 거리 앵커에서만 드러난다.</summary>
        private static string N(float value) =>
            value.ToString("R", CultureInfo.InvariantCulture);

        /// <summary>
        /// 지금 씬 파일의 해시. 도장을 읽는 쪽이 "이 도장이 지금 지도를 잰 것인가"를 볼 때 쓴다.
        /// </summary>
        public static string SceneHash() => Hash(VoyageScenePath);

        private static string Hash(string path)
        {
            if (!File.Exists(path))
            {
                return "없음";
            }

            using (var sha = SHA1.Create())
            {
                byte[] bytes = sha.ComputeHash(File.ReadAllBytes(path));
                var text = new StringBuilder(bytes.Length * 2);
                foreach (byte b in bytes)
                {
                    text.Append(b.ToString("x2"));
                }

                return text.ToString();
            }
        }
    }
}
