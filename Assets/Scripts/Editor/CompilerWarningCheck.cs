using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// <b>컴파일 경고를 전수로 세고, 기준선을 넘으면 실패한다.</b>
    ///
    /// ── 왜 있는가 (2026-09-07) ──────────────────────────────────
    ///
    /// 경고가 쌓이면 새 경고가 안 보인다 — 판정 없음이 통과처럼 보였던 자리와 같다.
    /// 검사 명단은 판정 수를 세는데 경고 수는 아무도 안 셌다.
    ///
    /// ── 왜 Unity 로그를 안 보는가 ──────────────────────────────
    ///
    /// Unity 는 <b>그 부팅에서 다시 컴파일된 어셈블리</b>의 경고만 로그에 남긴다.
    /// 소스가 안 바뀐 어셈블리는 캐시에서 올라오고 경고는 0줄이다.
    /// 값으로: 같은 날 다섯 로그 중 셋이 경고 0줄, 하나가 CS0618 만, 하나가 둘 다였다 —
    /// 저장소는 그동안 한 글자도 안 바뀌었다. 로그로 세면 부팅마다 다른 수가 나온다.
    ///
    /// ── 어떻게 세나 ─────────────────────────────────────────────
    ///
    /// Unity 가 컴파일할 때 Bee 가 <c>Library/Bee/artifacts/*/Assembly-CSharp.rsp</c> 에
    /// 소스 목록·참조·define·nowarn 을 전부 남긴다. 그 파일을 그대로 Unity 의 Roslyn
    /// (<c>Editor/Data/DotNetSdkRoslyn/csc.dll</c>)에 넘겨 다시 컴파일한다.
    /// 같은 컴파일러, 같은 옵션이니 Unity 가 보는 경고와 같은 경고가 나온다.
    /// 출력물만 <c>Library/WarningCensus/</c> 로 돌려 Unity 것과 겹치지 않게 한다.
    /// 어셈블리 하나에 1초쯤 걸린다.
    ///
    /// ── 기준선 (판정 수 장치와 같은 모양, 방향은 반대) ─────────────
    ///
    /// <c>Logs/warning-counts.txt</c> 에 코드별 <b>지금까지 본 최소 수</b>를 담는다.
    /// 판정 수는 줄어들면 실패고 기준선이 위로만 자란다. 경고 수는 <b>늘면 실패</b>고
    /// 기준선이 아래로만 내려간다. 규칙 줄이 다르면 옛 기준선은 버린다 — 다른 자로 잰 수다.
    /// </summary>
    public static class CompilerWarningCheck
    {
        private const string Tag = "컴파일경고";
        private const string BaselinePath = "Logs/warning-counts.txt";
        private const string RuleTag = "규칙: Unity 가 남긴 rsp 로 csc 를 다시 돌려 'warning' 줄을 코드별로 센다 (v1)";
        private const string TotalKey = "합계";
        private const string CensusFolder = "Library/WarningCensus";

        /// <summary>우리 소스가 들어가는 어셈블리. 패키지 어셈블리는 우리 경고가 아니다.</summary>
        private static readonly string[] Assemblies = { "Assembly-CSharp", "Assembly-CSharp-Editor" };

        /// <summary>영어 'warning' 만 본다. rsp 에 <c>/preferreduilang:en-US</c> 가 있어 컴파일러 출력은 늘 영어다.</summary>
        private static readonly Regex WarningLine = new Regex(@"\bwarning ([A-Z]+\d+)\b", RegexOptions.Compiled);
        private static readonly Regex ErrorLine = new Regex(@"\berror ([A-Z]+\d+)\b", RegexOptions.Compiled);

        [MenuItem("Tools/Voyage/Run Compiler Warning Check")]
        public static void Run()
        {
            string root = Path.GetDirectoryName(Application.dataPath);
            string contents = EditorApplication.applicationContentsPath;
            string dotnet = Path.Combine(contents, "NetCoreRuntime",
                Application.platform == RuntimePlatform.WindowsEditor ? "dotnet.exe" : "dotnet");
            string csc = Path.Combine(contents, "DotNetSdkRoslyn", "csc.dll");

            Verdict.Say(Tag, $"Roslyn 이 있다 — {csc}", File.Exists(csc));
            Verdict.Say(Tag, $"dotnet 이 있다 — {dotnet}", File.Exists(dotnet));
            if (!File.Exists(csc) || !File.Exists(dotnet))
            {
                return;
            }

            var counts = new Dictionary<string, int>();
            var lines = new List<string>();
            bool compiled = true;

            foreach (string assembly in Assemblies)
            {
                string rsp = FindResponseFile(root, assembly);
                Verdict.Say(Tag, $"{assembly} 의 rsp 를 찾았다 — {(rsp ?? "없음")}", rsp != null,
                            "Unity 가 한 번 컴파일해야 Bee 가 rsp 를 남긴다");
                if (rsp == null)
                {
                    compiled = false;
                    continue;
                }

                string copy = Redirect(root, rsp, assembly);
                (int exit, string output) = Compile(root, dotnet, csc, copy);

                int errors = 0;
                int warnings = 0;
                foreach (string raw in output.Split('\n'))
                {
                    string line = raw.TrimEnd('\r');
                    if (ErrorLine.IsMatch(line))
                    {
                        errors++;
                        Debug.Log($"[{Tag}]   {line}");
                        continue;
                    }

                    Match match = WarningLine.Match(line);
                    if (!match.Success)
                    {
                        continue;
                    }

                    warnings++;
                    string code = match.Groups[1].Value;
                    counts.TryGetValue(code, out int n);
                    counts[code] = n + 1;
                    lines.Add(line);
                    Debug.Log($"[{Tag}]   {line}");
                }

                Verdict.Say(Tag, $"{assembly} 컴파일이 에러 없이 끝났다 — 종료 코드 {exit} / 에러 {errors}줄 / 경고 {warnings}줄",
                            exit == 0 && errors == 0,
                            "에러가 있으면 경고 수는 뜻이 없다 — 컴파일러가 중간에 멈춘다");
                if (exit != 0 || errors > 0)
                {
                    compiled = false;
                }
            }

            if (!compiled)
            {
                Debug.Log($"[{Tag}] 컴파일이 온전하지 않아 기준선은 건드리지 않는다");
                return;
            }

            int total = 0;
            foreach (int n in counts.Values)
            {
                total += n;
            }

            counts[TotalKey] = total;
            CompareWithBaseline(root, counts, lines);
        }

        // ── 컴파일 ────────────────────────────────────────────────

        private static string FindResponseFile(string root, string assembly)
        {
            string artifacts = Path.Combine(root, "Library", "Bee", "artifacts");
            if (!Directory.Exists(artifacts))
            {
                return null;
            }

            // 플레이어 빌드도 같은 이름의 rsp 를 다른 dag 폴더에 남긴다 (define 이 다르다 — UNITY_EDITOR 가 없다).
            // 빌드 직후에는 그쪽이 더 새로우니, 에디터 구성(UNITY_EDITOR)인 것만 고른다.
            string newest = null;
            System.DateTime newestTime = System.DateTime.MinValue;
            foreach (string path in Directory.GetFiles(artifacts, assembly + ".rsp", SearchOption.AllDirectories))
            {
                if (!File.ReadAllText(path).Contains("-define:UNITY_EDITOR"))
                {
                    continue;
                }

                System.DateTime time = File.GetLastWriteTimeUtc(path);
                if (time > newestTime)
                {
                    newestTime = time;
                    newest = path;
                }
            }

            return newest;
        }

        /// <summary>출력물만 우리 폴더로 돌린다. 소스·참조·define·nowarn 은 Unity 것 그대로다.</summary>
        private static string Redirect(string root, string rsp, string assembly)
        {
            string folder = Path.Combine(root, CensusFolder);
            Directory.CreateDirectory(folder);

            var kept = new List<string>();
            foreach (string line in File.ReadAllLines(rsp))
            {
                if (line.StartsWith("-out:") || line.StartsWith("-refout:") ||
                    line.StartsWith("/out:") || line.StartsWith("/refout:"))
                {
                    continue;
                }

                kept.Add(line);
            }

            kept.Add($"-out:\"{CensusFolder}/{assembly}.dll\"");

            string copy = Path.Combine(folder, assembly + ".rsp");
            File.WriteAllLines(copy, kept, new UTF8Encoding(false));
            return copy;
        }

        private static (int Exit, string Output) Compile(string root, string dotnet, string csc, string rsp)
        {
            var start = new System.Diagnostics.ProcessStartInfo
            {
                FileName = dotnet,
                Arguments = $"\"{csc}\" -noconfig \"@{rsp}\"",
                WorkingDirectory = root,          // rsp 안의 경로가 프로젝트 루트 기준이다
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };

            using (var process = System.Diagnostics.Process.Start(start))
            {
                // 두 파이프를 차례로 다 읽으면 교착할 수 있다 — 컴파일러가 stderr 를 채우고
                // 우리가 stdout 을 기다리는 사이 stderr 버퍼가 차면 서로 기다린다.
                // stderr 는 다른 스레드로 미리 빨아들인다.
                System.Threading.Tasks.Task<string> error = process.StandardError.ReadToEndAsync();
                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return (process.ExitCode, output + "\n" + error.Result);
            }
        }

        // ── 기준선 ────────────────────────────────────────────────

        private static void CompareWithBaseline(string root, Dictionary<string, int> counts, List<string> lines)
        {
            string path = Path.Combine(root, BaselinePath);
            var baseline = new Dictionary<string, int>();
            bool sameRule = false;

            if (File.Exists(path))
            {
                string[] raw = File.ReadAllLines(path);
                foreach (string line in raw)
                {
                    if (line.Contains(RuleTag))
                    {
                        sameRule = true;
                        break;
                    }
                }

                if (sameRule)
                {
                    int rows = 0;
                    int unreadable = 0;
                    foreach (string line in raw)
                    {
                        string trimmed = line.Trim();
                        if (trimmed.Length == 0 || trimmed[0] == '#')
                        {
                            continue;
                        }

                        rows++;
                        string[] parts = trimmed.Split('|');
                        if (parts.Length >= 2 && int.TryParse(parts[1].Trim(), out int recorded))
                        {
                            baseline[parts[0].Trim()] = recorded;
                        }
                        else
                        {
                            unreadable++;
                        }
                    }

                    // 손으로 고친 줄이 형식에 안 맞으면 조용히 버려지고 아래에서 덮어써진다.
                    // 버리는 것은 맞지만 조용히는 안 된다.
                    Verdict.Say(Tag, $"기준선 줄을 전부 읽었다 — {rows}줄 중 못 읽은 줄 {unreadable}개", unreadable == 0,
                                "못 읽은 줄은 없는 것으로 치고 지금 수로 덮어쓴다");
                }
                else
                {
                    Debug.Log($"[{Tag}] 세는 규칙이 바뀌었다 — 기준선을 새로 잡는다 ({RuleTag})");
                }
            }
            else
            {
                Debug.Log($"[{Tag}] 기준선이 없다 — 지금 수로 새로 잡는다 ({BaselinePath})");
            }

            bool hadBaseline = baseline.Count > 0;
            var codes = new SortedSet<string>(System.StringComparer.Ordinal);
            foreach (string code in counts.Keys) { codes.Add(code); }
            foreach (string code in baseline.Keys) { codes.Add(code); }

            int rose = 0;
            int fell = 0;
            var next = new Dictionary<string, int>();
            foreach (string code in codes)
            {
                counts.TryGetValue(code, out int now);
                baseline.TryGetValue(code, out int best);

                if (!hadBaseline)
                {
                    next[code] = now;
                    continue;
                }

                if (now > best)
                {
                    rose++;
                    next[code] = best;
                    Verdict.Say(Tag, $"{code} 경고가 기준선을 넘지 않는다 — 지금 {now} / 기준선 {best}", false,
                                "새 경고다. 고치거나, 왜 남기는지 소스에 적고 기준선을 손으로 올릴 것");
                    continue;
                }

                if (now < best)
                {
                    fell++;
                }

                next[code] = now;
                Verdict.Say(Tag, $"{code} 경고가 기준선을 넘지 않는다 — 지금 {now} / 기준선 {best}", true);
            }

            counts.TryGetValue(TotalKey, out int totalNow);
            if (!hadBaseline)
            {
                Verdict.Say(Tag, $"경고 기준선을 잡았다 — 합계 {totalNow} / 종류 {codes.Count - 1}", true);
            }

            Write(path, next, lines);

            Debug.Log($"[{Tag}] 기준선을 넘은 코드 {rose}개 / 내려간 코드 {fell}개 / " +
                      $"지금 합계 {totalNow} (기준선은 {BaselinePath})");
        }

        private static void Write(string path, Dictionary<string, int> baseline, List<string> lines)
        {
            var text = new StringBuilder();
            text.Append("# 컴파일 경고 수 기준선. CompilerWarningCheck 가 만든다.\n");
            text.Append($"# {RuleTag}\n");
            text.Append("# 지금까지 본 <b>가장 적은</b> 수를 담는다 — 한 방향으로만 줄어든다.\n");
            text.Append("# 이 수를 넘으면 실패다. 경고가 쌓이면 새 경고가 안 보인다 —\n");
            text.Append("# 판정 없음이 통과처럼 보였던 자리와 같다.\n");
            text.Append("# 왜 로그로 안 세나: Unity 로그는 그 부팅에서 다시 컴파일된 어셈블리의 경고만 담는다.\n");
            text.Append("#\n");
            text.Append("# 형식: 경고 코드 | 지금까지 본 최소 수\n");
            text.Append("# \"합계\" 줄은 코드를 합친 수다.\n");
            text.Append("\n");

            var codes = new List<string>(baseline.Keys);
            codes.Sort(System.StringComparer.Ordinal);
            foreach (string code in codes)
            {
                text.Append(code).Append(" | ").Append(baseline[code]).Append('\n');
            }

            if (lines.Count > 0)
            {
                text.Append("\n# 마지막 실행에서 본 경고 (참고용. 대조에는 안 쓴다):\n");
                foreach (string line in lines)
                {
                    text.Append("#   ").Append(line).Append('\n');
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }
    }
}
