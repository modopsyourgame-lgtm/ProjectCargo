using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// <b>자료 파일의 모든 칸은 누군가 읽는다. 아니면 지운다.</b>
    ///
    /// ── 왜 이 규칙이 있는가 ─────────────────────────────────────────
    ///
    /// <b>적혀 있으면 확인된 것처럼 보인다.</b> 이 저장소에서 계속 나오는 무음의 한 갈래다.
    /// 하루에 같은 모양을 두 번 밟았다 (2026-09-02):
    ///
    ///   KnownRoutes.txt 의 구역km 칸에 <c>0.42884642</c> 라고 적혀 있었다.
    ///        그 줄은 "노출 0"이라고 이름 붙은 줄이다. 값이 이름과 다른데 아무도 안 봤다.
    ///        기하로 다시 재기 전까지 아무도 몰랐다.
    ///
    ///   KnownRoutes.txt 머리에 씬 파일 SHA1이 적혀 있었다. <b>읽는 자리가 없었다.</b>
    ///        게다가 그 자료는 육지가 들어오기 전에 기록된 것이다. 출처가 적혀 있으니
    ///        확인된 것처럼 보이지만, 확인하는 코드가 없으면 적혀 있기만 한 것이다.
    ///
    /// 둘 다 <b>거짓말하는 값</b>이 아니라 <b>아무도 안 보는 값</b>이었다.
    /// 값이 틀린 것은 검사가 잡는다. 아무도 안 보는 값은 아무것도 안 잡는다.
    ///
    /// ── 규칙 ────────────────────────────────────────────────────────
    ///
    ///   ① 자료 파일이 <c># 형식:</c> 줄로 칸 이름을 밝힌다.
    ///   ② 그 파일을 읽는 소스 어딘가가 칸마다 <c>parts[i]</c> 로 집는다.
    ///   ③ 사람만 읽는 칸은 <b>파일 안에</b> 그렇게 적는다 (예: "참고용. 대조에는 안 쓴다").
    ///      적어 두면 무음이 아니다 — 안 읽는다는 사실이 읽히니까.
    ///   ④ 셋 다 아니면 지운다.
    ///
    /// 이 검사는 ①②를 기계로 본다. ③은 사람이 파일에 적는 것이고, 적혀 있으면 ②를 면제한다.
    ///
    /// ── 무엇을 안 보는가 ───────────────────────────────────────────
    ///
    /// world.json 은 여기서 안 본다. 볼 필요가 없다 —
    /// <c>Snapshot.Load</c> 가 칸마다 <c>GetProperty</c> 로 집어내므로,
    /// 안 읽는 칸이 있으면 그건 애초에 거기 없다. 파일 형식이 스스로 강제한다.
    ///
    /// Logs/ 아래 도장 파일도 안 본다. Logs 는 커밋되지 않아 이 검사가 도는 기계마다
    /// 있고 없고가 갈린다. 그쪽은 각자의 소비자(RouteOptimizerCheck·BalanceChecks)가 읽는다.
    /// </summary>
    public static class DataFileCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "자료칸";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";
        private const string DataFolder = "Assets/Editor";
        private const string SourceRoot = "Assets/Scripts";
        private const string HarnessRoot = "Tools";

        /// <summary>
        /// 기하와 견줄 때 쓰는 허용치. 하네스 <c>--exact</c> 와 <b>같은 값이어야 한다</b> —
        /// 원 둘레를 180점으로 나누고 1.5 km 밀어낸 이산화 오차보다 크게 잡은 값이다.
        /// 두 쪽이 다른 값을 쓰면 같은 자료를 놓고 다른 답을 낸다.
        /// </summary>
        private const float ZeroFloorTolerance = 2f;

        [MenuItem("Tools/Voyage/Run Data File Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            CheckEveryFieldIsRead();
            CheckDataIsAboutThisMap();
        }

        // ── ① 칸마다 읽는 자리가 있는가 ───────────────────────────────

        private static void CheckEveryFieldIsRead()
        {
            var sources = new Dictionary<string, string>();
            foreach (string root in new[] { SourceRoot, HarnessRoot })
            {
                if (!Directory.Exists(root)) { continue; }

                foreach (string path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
                {
                    sources[path.Replace('\\', '/')] = File.ReadAllText(path);
                }
            }

            string[] files = Directory.GetFiles(DataFolder, "*.txt", SearchOption.TopDirectoryOnly);
            Verdict.Say(Tag, $"자료 파일을 찾았다 — {files.Length}개 ({DataFolder})", files.Length > 0);

            foreach (string path in files)
            {
                string name = Path.GetFileName(path);
                string[] lines = File.ReadAllLines(path);

                string format = null;
                foreach (string line in lines)
                {
                    if (line.StartsWith("# 형식:"))
                    {
                        format = line.Substring("# 형식:".Length).Trim();
                        break;
                    }
                }

                if (format == null)
                {
                    Verdict.Say(Tag, $"{name} 이 칸 이름을 밝힌다 — \"# 형식:\" 줄이 없다", false,
                                "칸 이름이 없으면 무엇이 안 읽히는지 셀 수 없다");
                    continue;
                }

                string[] fields = format.Split('|');

                // 이 파일을 건드리는 소스만 본다. 아무 소스의 parts[0] 이나 세면 안 된다.
                var readers = new List<string>();
                foreach (KeyValuePair<string, string> source in sources)
                {
                    if (source.Value.Contains(name))
                    {
                        readers.Add(source.Key);
                    }
                }

                var unread = new List<string>();
                for (int i = 0; i < fields.Length; i++)
                {
                    bool read = false;
                    foreach (string reader in readers)
                    {
                        if (sources[reader].Contains($"parts[{i}]"))
                        {
                            read = true;
                            break;
                        }
                    }

                    if (!read)
                    {
                        unread.Add($"[{i}] {fields[i].Trim()}");
                    }
                }

                Verdict.Say(Tag,
                    $"{name} — 칸 {fields.Length}개를 읽는 자리가 있다 " +
                    $"(읽는 소스 {readers.Count}개) / 안 읽히는 칸 {unread.Count}개 " +
                    $"[{string.Join(", ", unread)}]",
                    unread.Count == 0,
                    "안 읽히는 칸은 읽게 하거나 지운다. 적혀 있으면 확인된 것처럼 보이기 때문이다");

                // 줄 너비가 형식과 같은지. 형식만 고치고 자료를 안 고치면 여기서 걸린다.
                int rows = 0;
                int wrong = 0;
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#') { continue; }

                    rows++;
                    if (line.Split('|').Length != fields.Length) { wrong++; }
                }

                Verdict.Say(Tag,
                    $"{name} — 자료 {rows}줄의 칸 수가 형식과 같다 / 어긋난 줄 {wrong}개",
                    rows > 0 && wrong == 0);
            }
        }

        // ── ② 자료가 지금 지도의 것인가 ───────────────────────────────

        /// <summary>
        /// <b>양쪽이 다 물어야 한다.</b> 하네스는 <c>--verify</c>·<c>--exact</c> 로 이걸 보지만,
        /// 하네스만 보면 지도가 바뀌었을 때 하네스만 알고 Unity는 모른다.
        /// 균형값을 이 자료 위에 세우는 것은 양쪽 다이므로 양쪽 다 물어야 한다.
        /// </summary>
        private static void CheckDataIsAboutThisMap()
        {
            var ports = Object.FindFirstObjectByType<PortRegistry>();
            var zone = Object.FindFirstObjectByType<DangerZone>();
            var storm = Object.FindFirstObjectByType<StormZone>();
            var land = Object.FindFirstObjectByType<LandMass>();

            if (ports == null || zone == null || land == null)
            {
                Verdict.Say(Tag, "지도를 찾았다 — 항구·구역·육지 중 없는 것이 있다", false);
                return;
            }

            string now = ContractBaseline.Fingerprint(ports, land, zone, storm);

            Verdict.Say(Tag,
                $"알려진 항로 자료가 지금 지도의 것이다 — 머리 {KnownRoutes.MapPrint ?? "없음"} / 지금 {now}",
                KnownRoutes.MapPrint == now,
                "씬 파일 해시가 아니라 지도 알맹이 지문이다. 다르면 Tools/landprobe --verify 를 돌릴 것");

            List<ZeroFloorRow> floor = ReadZeroFloor(out string floorPrint);

            Verdict.Say(Tag,
                $"기하 바닥 자료가 지금 지도의 것이다 — 머리 {floorPrint ?? "없음"} / 지금 {now}",
                floorPrint == now,
                "다르면 Tools/landprobe --exact 를 다시 돌릴 것");

            // 기하가 <b>그릴 수 있는</b> 답을 낸 쌍에서는 그것이 곧 답이다.
            // 거기서 알려진 항로가 기하와 다르면 둘 중 하나가 틀렸다.
            int drawable = 0;
            var complaints = new List<string>();

            foreach (ZeroFloorRow row in floor)
            {
                if (!row.WithinWaypointLimit) { continue; }

                drawable++;
                KnownRoutes.Entry known = KnownRoutes.Find(row.Origin, row.Destination, 0);
                if (known == null)
                {
                    complaints.Add($"{row.Origin}-{row.Destination} 알려진 항로가 없다");
                    continue;
                }

                if (Mathf.Abs(known.RouteKm - row.ExactKm) > ZeroFloorTolerance)
                {
                    complaints.Add($"{row.Origin}-{row.Destination} " +
                                   $"알려진 {known.RouteKm:F1} / 기하 {row.ExactKm:F1}");
                }
            }

            Verdict.Say(Tag,
                $"기하가 그릴 수 있는 답을 낸 쌍에서 알려진 항로가 그것과 같다 — " +
                $"그릴 수 있는 쌍 {drawable}개 / 어긋난 것 {complaints.Count}개 " +
                $"[{string.Join(", ", complaints)}]",
                drawable > 0 && complaints.Count == 0,
                $"허용치 {ZeroFloorTolerance:F0} km. 꺾인 자리가 경유점 한도 안에 들면 기하가 곧 답이다 — " +
                "탐색이 그걸 못 찾으면 탐색이 모자란 것이다");
        }

        /// <summary>기하 바닥 자료 한 줄.</summary>
        private sealed class ZeroFloorRow
        {
            public string Origin;
            public string Destination;
            public float ExactKm;
            public bool WithinWaypointLimit;
        }

        /// <summary>기하 바닥 자료가 있는 곳. Tools/landprobe --exact 가 만든다.</summary>
        private const string ZeroFloorPath = "Assets/Editor/ZeroFloor.txt";

        private static List<ZeroFloorRow> ReadZeroFloor(out string mapPrint)
        {
            mapPrint = null;
            var rows = new List<ZeroFloorRow>();
            if (!File.Exists(ZeroFloorPath))
            {
                return rows;
            }

            foreach (string raw in File.ReadAllLines(ZeroFloorPath))
            {
                string line = raw.Trim();
                if (line.StartsWith("# 지도 "))
                {
                    mapPrint = line.Substring("# 지도 ".Length).Trim();
                    continue;
                }

                if (line.Length == 0 || line[0] == '#') { continue; }

                string[] parts = line.Split('|');
                if (parts.Length < 5) { continue; }

                rows.Add(new ZeroFloorRow
                {
                    Origin = parts[0],
                    Destination = parts[1],
                    ExactKm = float.Parse(parts[2], CultureInfo.InvariantCulture),
                    WithinWaypointLimit = parts[4].Trim() == "1",
                });
            }

            return rows;
        }
    }
}
