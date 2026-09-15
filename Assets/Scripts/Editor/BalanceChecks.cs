using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using ProjectCargo.Combat;


namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 균형 검증. 느리다 — 세계를 바꿨을 때만 돌린다.
    ///
    /// 최저 우회 비용을 재려면 탐색을 깊게 돌려야 하고, 그건 몇 분이 든다. 그 값을 매번
    /// 재느라 평소 검증이 15분짜리가 되면 아무도 안 돌리게 되고, 그러면 안 돌린 것과 같다.
    /// 그래서 구조·연결·회귀를 보는 빠른 쪽(RunAllChecks)과 균형을 재는 이 느린 쪽을 가른다.
    ///
    /// 가르면 새 위험이 생긴다 — 세계를 바꾸고도 느린 쪽을 안 돌린 채 "전부 통과"를 보는 것이다.
    /// 그건 사람의 기억에 맡길 일이 아니므로 도장으로 강제한다. 여기서 통과하면 균형에 닿는
    /// 파일들의 해시를 찍어 두고, 빠른 쪽이 그 도장을 대조해 어긋나면 실패로 알린다.
    /// </summary>
    [NotACheck("검사가 아니라 느린 검사 목록 자체다")]
    public static class BalanceChecks
    {
        /// <summary>
        /// 도장 파일. Logs/는 커밋되지 않는다 — 이 도장이 답하는 것은
        /// "이 기계에서, 지금 이 내용으로 균형을 재 봤는가"라는 국지적 사실이기 때문이다.
        /// 받아 온 저장소에서 빠른 쪽이 실패하는 것은 옳다. 아직 안 재 봤으니까.
        /// </summary>
        public const string StampPath = "Logs/balance-stamp.txt";

        /// <summary>
        /// 균형에 닿는 파일들. 이 중 하나라도 바뀌면 균형을 다시 재야 한다.
        ///
        /// 구역·항구·화물 배치(빌더와 씬), 단가(수지), 화물표, 계약 뽑기, 구역 계산,
        /// 그리고 재는 자 자체(RouteOptimizer)다. 자가 바뀌면 값이 바뀌므로 자도 포함한다.
        ///
        /// 육지도 여기 든다. 육지는 값을 바꾸는 게 아니라 갈 수 있는 곳을 바꾸는데,
        /// 최저 우회는 갈 수 있는 곳 위에서만 뜻이 있다 — 해안을 한 자리 움직이면
        /// 완전 우회가 통째로 다른 항로가 된다.
        /// </summary>
        private static readonly string[] BalanceCritical =
        {
            "Assets/Scenes/Voyage.unity",
            "Assets/Scripts/Editor/VoyageSceneBuilder.cs",
            "Assets/Scripts/Editor/RouteOptimizer.cs",
            "Assets/Scripts/Combat/ContractLedger.cs",
            "Assets/Scripts/Combat/CargoCatalog.cs",
            "Assets/Scripts/Combat/Contract.cs",
            "Assets/Scripts/Combat/ContractBoard.cs",
            "Assets/Scripts/DangerZone.cs",
            "Assets/Scripts/LandMass.cs",
            "Assets/Scripts/StormZone.cs",

            // 알려진 최선 항로. 균형값이 이 파일에서 나오므로 도장이 이걸 안 보면
            // 파일이 바뀌어도 도장이 신선하다고 말한다.
            "Assets/Editor/KnownRoutes.txt",
        };

        private static readonly (string Name, Action Run)[] Checks =
        {
            ("RouteOptimizerCheck", RouteOptimizerCheck.Run),
            ("DangerZoneBalance", DangerZoneCheck.RunBalance),
            ("StormBalanceCheck", StormBalanceCheck.Run),
            ("BalanceLeverSweep", BalanceLeverSweep.Run),
        };

        /// <summary>
        /// 이 목록이 부르는 검사들. CheckRosterCheck가 "누가 안 돌고 있나"를 셀 때 쓴다.
        ///
        /// 이름이 아니라 타입으로 낸다 — 이름으로 맞추면 검사 이름을 바꿨을 때 조용히 어긋나고,
        /// 그러면 목록에 든 검사가 "명단에 없다"로 잘못 걸린다.
        /// </summary>
        public static IEnumerable<Type> ListedTypes
        {
            get
            {
                foreach ((string _, Action run) in Checks)
                {
                    yield return run.Method.DeclaringType;
                }
            }
        }

        [MenuItem("Tools/Voyage/Run Balance Checks (느림)")]
        public static void Run()
        {
            int failuresBefore = FailureCounter.Total;
            BalanceFindings.Clear();
            FailureCounter.Begin();

            try
            {
                foreach ((string name, Action run) in Checks)
                {
                    Debug.Log($"[균형검증] ── {name} ──");
                    Verdict.Reset();
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    run();
                    clock.Stop();
                    FailureCounter.TakeVerdicts(name);
                    Debug.Log($"[균형검증] {name} — {clock.Elapsed.TotalSeconds:F1}초 / " +
                              $"판정 {Verdict.Count}줄 / 어긋남 {Verdict.Failed}줄");
                }
            }
            finally
            {
                FailureCounter.End();
            }

            int failures = FailureCounter.Total - failuresBefore;

            // 실패해도 도장은 찍는다. 도장이 답하는 것은 "괜찮았는가"가 아니라
            // **"지금 이 내용으로 재 봤는가"** 이기 때문이다.
            //
            // 처음엔 실패하면 안 찍게 했는데, 그러면 알고 남겨 둔 실패(폭풍 표2 갈림 소실)
            // 하나가 도장을 영영 막고, 빠른 쪽까지 "안 재 봤다"로 빨개진다.
            // 그러면 진짜로 안 잰 것과 알고 남긴 것이 구별되지 않는다 — 더 나쁘다.
            //
            // 대신 실패를 도장에 적어 두고 빠른 쪽이 그걸 그대로 물고 나온다.
            // 정보를 숨기는 게 아니라 사람이 보는 자리로 옮기는 것이다.
            WriteStamp(failures);
            Debug.Log($"[균형검증] 실패 {failures}줄 / 도장을 찍었다 — {StampPath}");
        }

        /// <summary>
        /// 대조에 쓰는 부분. 파일마다 해시 한 줄이고, 이것만 비교한다.
        /// 잰 시각이나 값이 아래에 붙어도 대조는 이 부분만 본다.
        /// </summary>
        public static string CurrentStamp()
        {
            var lines = new List<string>();
            foreach (string path in BalanceCritical)
            {
                lines.Add($"{path} {Hash(path)}");
            }

            return string.Join("\n", lines);
        }

        /// <summary>
        /// 도장을 찍는다. 해시 아래에 "언제 무엇으로 쟀는지"를 적어 둔다 —
        /// 나중에 도장 하나만 보고도 그때의 균형을 알 수 있어야 한다.
        /// 저장소에 남길 증거는 커밋 메시지가 맡는다. 이 파일은 커밋되지 않는다.
        /// </summary>
        private static void WriteStamp(int failures)
        {
            var text = new StringBuilder();
            text.Append(CurrentStamp()).Append('\n');

            text.Append("\n--- 잰 내용 (대조에는 쓰지 않는다) ---\n");
            text.Append($"잰 시각 {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");
            text.Append($"재시작 {RouteOptimizer.BalanceRestarts}\n");
            text.Append($"실패 {failures}줄\n");

            foreach (string line in FailureCounter.Lines)
            {
                text.Append($"  실패: {line}\n");
            }

            foreach ((string key, string value) in BalanceFindings.All)
            {
                text.Append($"{key} {value}\n");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(StampPath));
            File.WriteAllText(StampPath, text.ToString(), new UTF8Encoding(false));
        }

        /// <summary>
        /// 도장에 적힌 "잰 내용" 부분. 빠른 쪽이 이걸 그대로 물고 나와 사람 눈앞에 둔다.
        /// </summary>
        public static string StampNotes()
        {
            if (!File.Exists(StampPath))
            {
                return string.Empty;
            }

            string whole = File.ReadAllText(StampPath).Replace("\r\n", "\n");
            int cut = whole.IndexOf("\n---", StringComparison.Ordinal);
            return cut >= 0 ? whole.Substring(cut).Trim() : string.Empty;
        }

        /// <summary>
        /// 도장이 지금 내용과 맞는지. 빠른 쪽이 이걸 판정으로 쓴다.
        /// </summary>
        /// <param name="detail">어긋난 이유. 맞으면 빈 문자열.</param>
        public static bool StampMatches(out string detail)
        {
            if (!File.Exists(StampPath))
            {
                detail = "아직 한 번도 재지 않았다";
                return false;
            }

            string whole = File.ReadAllText(StampPath).Replace("\r\n", "\n");
            int cut = whole.IndexOf("\n---", StringComparison.Ordinal);
            string stamped = (cut >= 0 ? whole.Substring(0, cut) : whole).Trim();
            string now = CurrentStamp().Trim();

            if (stamped == now)
            {
                detail = string.Empty;
                return true;
            }

            // 어느 파일이 바뀌었는지까지 알려 준다. "뭔가 바뀌었다"만으로는 되짚을 수 없다.
            var changed = new List<string>();
            var old = new Dictionary<string, string>();
            foreach (string line in stamped.Split('\n'))
            {
                int space = line.LastIndexOf(' ');
                if (space > 0)
                {
                    old[line.Substring(0, space)] = line.Substring(space + 1);
                }
            }

            foreach (string path in BalanceCritical)
            {
                string hash = Hash(path);
                if (!old.TryGetValue(path, out string was) || was != hash)
                {
                    changed.Add(Path.GetFileName(path));
                }
            }

            detail = changed.Count > 0
                ? string.Join(", ", changed) + " 가 바뀌었다"
                : "도장 형식이 다르다";
            return false;
        }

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

    /// <summary>
    /// 느린 쪽의 실패 세기. <see cref="RunAllChecks"/>와 같은 자다 — <b>어긋난 판정은 구조로</b>
    /// (<see cref="Verdict.Failed"/>·<see cref="Verdict.FailedLines"/>), <b>오류는 로그 종류로.</b>
    /// 2026-09-15 까지는 "실패"가 적힌 로그 줄을 셌고, 그 자로는 통과한 판정의 문구("…실패로 둔다")와
    /// 검사 끝의 되울림 줄("끝 — 실패 N건")이 실패로 세어져 도장의 실패 수가 판정보다 늘 컸다(8줄 중 3줄).
    /// </summary>
    public static class FailureCounter
    {
        public static int Total { get; private set; }

        private static readonly List<string> Failures = new List<string>();

        /// <summary>실패한 판정 줄들. 도장에 적어 두면 무엇이 걸렸는지 나중에 알 수 있다.</summary>
        public static IReadOnlyList<string> Lines => Failures;

        public static void Begin()
        {
            Failures.Clear();
            Application.logMessageReceived += Count;
        }

        public static void End() => Application.logMessageReceived -= Count;

        /// <summary>
        /// 검사 하나가 끝난 자리에서 어긋난 판정을 거둔다. 판정이 하나도 없으면 그것도 실패다 —
        /// 대상에 닿지 않은 검사는 통과가 아니다(빠른 쪽의 "판정 없음"과 같은 자).
        /// </summary>
        public static void TakeVerdicts(string name)
        {
            Total += Verdict.Failed;
            Failures.AddRange(Verdict.FailedLines);
            if (Verdict.Count == 0)
            {
                Total++;
                Failures.Add($"[균형검증] {name} 판정 없음 — 대상에 닿지 않았다");
            }
        }

        private static void Count(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                Total++;
                Failures.Add(condition);
            }
        }
    }
}
