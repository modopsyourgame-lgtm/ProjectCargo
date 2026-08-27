using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ProjectCargo.Voyage;
using UnityEngine;

namespace LandProbeHarness
{
    /// <summary>
    /// 씬 스냅숏(world.json). Unity가 씬을 구울 때마다 다시 내보낸다.
    ///
    /// 값을 여기 손으로 베껴 두지 않는 이유가 있다. 베껴 두면 씬을 고쳤을 때 하네스는
    /// <b>옛 세계를 재면서 통과한다.</b> 회귀 검사가 있다고 믿게 되니까 실패보다 나쁘다.
    ///
    /// 그래서 스냅숏에 씬 파일의 해시가 함께 들어 있고, 여기서 그게 지금 씬과 맞는지 먼저 본다.
    /// 어긋나면 아무것도 재지 않고 실패로 끝난다.
    /// </summary>
    public sealed class Snapshot
    {
        public string SceneHash;
        public string ScenePath;

        public float ShippingPerKm, FuelPerKm, CrewPerKm, RepairPerHullDamage;
        public float RaidLossPerEvent, StormDamagePerInsideKm, KilometresPerEvent;
        public int BaseEvents, MaxEvents, MaxWaypoints;

        public readonly List<(string Name, float X, float Z)> Ports = new();
        public readonly List<(string Name, float X, float Z, float R)> DangerCircles = new();
        public readonly List<(string Name, float X, float Z, float R)> StormCircles = new();
        public readonly List<(string Name, List<Vector3> Vertices)> LandPolygons = new();

        /// <summary>스냅숏을 읽고 씬과 맞는지 본다. 어긋나면 왜 어긋났는지를 문장으로 낸다.</summary>
        public static Snapshot Load(string repoRoot, out string complaint)
        {
            complaint = null;
            string path = Path.Combine(repoRoot, "Tools", "landprobe", "world.json");
            if (!File.Exists(path))
            {
                complaint = $"{path} 이 없다 — Unity에서 씬을 굽거나 " +
                            "Tools/Voyage/Export World Snapshot 을 한 번 돌릴 것";
                return null;
            }

            var snapshot = new Snapshot();
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = document.RootElement;

            snapshot.SceneHash = root.GetProperty("sceneHash").GetString();
            snapshot.ScenePath = root.GetProperty("scenePath").GetString();

            JsonElement prices = root.GetProperty("prices");
            snapshot.ShippingPerKm = prices.GetProperty("shippingPerKm").GetSingle();
            snapshot.FuelPerKm = prices.GetProperty("fuelPerKm").GetSingle();
            snapshot.CrewPerKm = prices.GetProperty("crewPerKm").GetSingle();
            snapshot.RepairPerHullDamage = prices.GetProperty("repairPerHullDamage").GetSingle();
            snapshot.RaidLossPerEvent = prices.GetProperty("raidLossPerEvent").GetSingle();
            snapshot.StormDamagePerInsideKm = prices.GetProperty("stormDamagePerInsideKm").GetSingle();
            snapshot.KilometresPerEvent = prices.GetProperty("kilometresPerEvent").GetSingle();
            snapshot.BaseEvents = prices.GetProperty("baseEvents").GetInt32();
            snapshot.MaxEvents = prices.GetProperty("maxEvents").GetInt32();
            snapshot.MaxWaypoints = prices.GetProperty("maxWaypoints").GetInt32();

            foreach (JsonElement port in root.GetProperty("ports").EnumerateArray())
            {
                snapshot.Ports.Add((
                    port.GetProperty("name").GetString(),
                    port.GetProperty("x").GetSingle(),
                    port.GetProperty("z").GetSingle()));
            }

            ReadCircles(root, "dangerCircles", snapshot.DangerCircles);
            ReadCircles(root, "stormCircles", snapshot.StormCircles);

            foreach (JsonElement polygon in root.GetProperty("landPolygons").EnumerateArray())
            {
                var vertices = new List<Vector3>();
                foreach (JsonElement vertex in polygon.GetProperty("vertices").EnumerateArray())
                {
                    vertices.Add(new Vector3(
                        vertex[0].GetSingle(), 0f, vertex[1].GetSingle()));
                }

                snapshot.LandPolygons.Add((polygon.GetProperty("name").GetString(), vertices));
            }

            string scene = Path.Combine(repoRoot, snapshot.ScenePath.Replace('/', Path.DirectorySeparatorChar));
            string now = Hash(scene);
            if (now != snapshot.SceneHash)
            {
                complaint = $"씬이 스냅숏보다 새롭다 — 스냅숏 {Short(snapshot.SceneHash)} / " +
                            $"지금 씬 {Short(now)}. 씬을 다시 굽거나 " +
                            "Tools/Voyage/Export World Snapshot 을 돌릴 것 " +
                            "(낡은 스냅숏으로 재면 옛 세계를 재면서 통과한다)";
                return null;
            }

            return snapshot;
        }

        private static void ReadCircles(
            JsonElement root, string key, List<(string, float, float, float)> into)
        {
            foreach (JsonElement circle in root.GetProperty(key).EnumerateArray())
            {
                into.Add((
                    circle.GetProperty("name").GetString(),
                    circle.GetProperty("x").GetSingle(),
                    circle.GetProperty("z").GetSingle(),
                    circle.GetProperty("r").GetSingle()));
            }
        }

        private static string Short(string hash) =>
            hash != null && hash.Length >= 8 ? hash.Substring(0, 8) : hash;

        private static string Hash(string path)
        {
            if (!File.Exists(path))
            {
                return "없음";
            }

            using var sha = SHA1.Create();
            byte[] bytes = sha.ComputeHash(File.ReadAllBytes(path));
            var text = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes)
            {
                text.Append(b.ToString("x2"));
            }

            return text.ToString();
        }

        // ── 씬을 살아 있는 객체로 ────────────────────────────────────────

        public PortRegistry BuildPorts()
        {
            var registry = new PortRegistry();
            foreach ((string name, float x, float z) in Ports)
            {
                var marker = new PortMarker { portName = name };
                marker.transform.position = new Vector3(x, 0f, z);
                registry.ports.Add(marker);
            }

            return registry;
        }

        public DangerZone BuildZone(
            VoyageRoute route, List<(string Name, float X, float Z, float R)> circles = null)
        {
            var zone = new DangerZone
            {
                route = route,
                baseEvents = BaseEvents,
                kilometresPerEvent = KilometresPerEvent,
                maxEvents = MaxEvents,
            };

            foreach ((string name, float x, float z, float r) in circles ?? DangerCircles)
            {
                zone.circles.Add(new DangerZone.Circle
                {
                    name = name,
                    center = new Vector3(x, 0f, z),
                    radius = r,
                });
            }

            return zone;
        }

        public StormZone BuildStorm(VoyageRoute route)
        {
            var storm = new StormZone { route = route };
            foreach ((string name, float x, float z, float r) in StormCircles)
            {
                storm.circles.Add(new DangerZone.Circle
                {
                    name = name,
                    center = new Vector3(x, 0f, z),
                    radius = r,
                });
            }

            return storm;
        }

        public LandMass BuildLand()
        {
            var land = new LandMass();
            foreach ((string name, List<Vector3> vertices) in LandPolygons)
            {
                var polygon = new LandMass.Polygon { name = name };
                polygon.vertices.AddRange(vertices);
                land.polygons.Add(polygon);
            }

            land.Rebuild();
            return land;
        }

        public float DetourCost(float extraKm) => extraKm * FuelPerKm;

        public static string Money(float amount) =>
            (amount < 0f ? "-" : "+") + "$" + Mathf.Abs(amount).ToString("N0");
    }
}
