using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using ProjectCargo.Combat;


namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 배치 검증을 한 번의 Unity 실행 안에서 전부 돌린다.
    ///
    /// 검사 하나당 25초가 드는데 그중 실제 검사는 1~3초다. 나머지는 전부 에디터 부팅과
    /// 에셋 DB 갱신, 스크립트 도메인 로드다 — 22번 켜면 그 25초를 22번 다시 낸다.
    ///
    /// 켜는 횟수를 줄이면 시간만 주는 게 아니다. 배치 실행 중에 사용자가 에디터를 열면
    /// 두 Unity가 라이선스 채널을 두고 충돌해 배치 쪽이 무한 재시도 루프에 빠진다
    /// (실제로 2시간 40분을 그렇게 돌았다). 겹칠 수 있는 창이 22번에서 1번으로 준다.
    ///
    /// 검사 로직은 하나도 건드리지 않는다. 각 검사가 시작할 때 씬을 Single로 다시 열므로
    /// 앞 검사가 남긴 씬 변경은 이어지지 않는다 — 따로 실행할 때와 같은 조건에서 돈다.
    /// </summary>
    [NotACheck("검사가 아니라 검사 목록 자체다")]
    public static class RunAllChecks
    {
        /// <summary>실행 순서. 가벼운 것부터가 아니라 서로 얽힌 순서대로 둔다.</summary>
        private static readonly List<(string Name, Action Run)> Checks = new List<(string, Action)>
        {
            ("ContractCheck", ContractCheck.Run),
            ("StormZoneCheck", StormZoneCheck.Run),
            ("StormTriggerCheck", StormTriggerCheck.Run),
            ("EncounterSkipCheck", EncounterSkipCheck.Run),
            ("SeaHudCheck", SeaHudCheck.Run),
            ("SceneReferenceCheck", SceneReferenceCheck.Run),
            ("BoardingCheck", BoardingCheck.Run),
            ("HullCheck", HullCheck.Run),
            ("LandCheck", LandCheck.Run),
            ("DangerZoneCheck", DangerZoneCheck.Run),
            ("RouteRebaseCheck", RouteRebaseCheck.Run),
            ("UiLayoutCheck", UiLayoutCheck.Run),
            ("SeaFollowCheck", SeaFollowCheck.Run),
            ("SeaSurfaceCheck", SeaSurfaceCheck.Run),
            ("RouteCheck", RouteCheck.Run),
            ("CombatSimulationCheck", CombatSimulationCheck.Run),
            ("HookSteeringCheck", HookSteeringCheck.Run),
            ("ManualSailingCheck", ManualSailingCheck.Run),
            ("VoyageSimulationCheck", VoyageSimulationCheck.Run),
            ("FundsCheck", FundsCheck.Run),
            ("OperatingCostCheck", OperatingCostCheck.Run),
            ("CargoCheck", CargoCheck.Run),
            ("ContractDataCheck", ContractDataCheck.Run),
            ("ContractDrawCheck", ContractDrawCheck.Run),
            ("ContractSelectCheck", ContractSelectCheck.Run),
            ("SceneDefaultsCheck", SceneDefaultsCheck.Run),
            ("SeaCoastlineCheck", SeaCoastlineCheck.Run),
            ("RepairCostCheck", RepairCostCheck.Run),
            ("MapFramingCheck", MapFramingCheck.Run),
            ("UiRenderCheck", UiRenderCheck.Run),
            ("PlayCheckStampCheck", PlayCheckStampCheck.Run),
        };

        /// <summary>일부만 돌았는지. 요약이 이걸 크게 적는다.</summary>
        private static bool partial_run;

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

        private static int failureLines;

        /// <summary>
        /// 판정 줄 수. <b>낱말이 아니라 자리로 센다</b> — <see cref="VerdictMark"/>를 보라.
        ///
        /// 검사가 몇 개를 봤는지가 여기 남는다. 0이면 검사가 대상에 닿지 않은 것이다 —
        /// 실제로 인자가 안 넘어가 Unity가 아무것도 안 하고 종료 0을 낸 적이 있고,
        /// 그때 22개가 7초 만에 "전부 통과"로 보였다. 통과는 결과가 아니라 주장이라,
        /// 그 주장이 대상에 닿았다는 증거가 함께 있어야 한다.
        /// </summary>
        private static int verdictLines;

        /// <summary>
        /// 검사별 <see cref="Verdict.Say"/> 호출 수. <b>낱말이 아니라 호출로 센 판정 수다.</b>
        ///
        /// 위의 <see cref="verdictLines"/>와 나란히 찍는다. 두 수의 차이가 곧 남은 일이며,
        /// 차이가 0이 되면 세는 자를 이쪽으로 바꾼다 — 그 전에 바꾸면 아직 안 옮긴 검사의
        /// 판정이 통째로 사라져 "판정 없음" 장치가 옮기는 일 자체를 막는다.
        /// </summary>
        private static readonly Dictionary<string, int> structuredVerdicts =
            new Dictionary<string, int>();

        /// <summary>
        /// 판정을 가르는 자리. <b>낱말이 어디에 있느냐로 센다.</b>
        ///
        /// ── 왜 "통과가 들어 있으면"이 아닌가 ────────────────────────
        ///
        /// 2026-09-02에 같은 뿌리에서 두 가지가 한꺼번에 드러났다.
        ///
        ///   ContractCheck — "목표 대조 — 총 10분 안팎 <b>통과</b> / 전투 4~5분 벗어남"이
        ///        판정 한 줄로 세어지고 있었다. 판정이 아니라 측정 문구인데, 셋 중 하나가
        ///        목표에 들면 "통과"라는 낱말이 우연히 들어갔다. 셋 다 벗어나자 그 낱말이
        ///        사라져 <b>판정 0개</b>가 됐다 — 검사는 그대로 돌고 있었는데도.
        ///
        ///   SceneReferenceCheck — 빈 참조 2건을 <b>제대로 찾고도</b> "확인 필요"라고 적어
        ///        판정으로 안 세어졌다. 잡은 것이 안 잡은 것처럼 보였다.
        ///
        /// 그리고 이 저장소에서 <b>통과는 도메인 낱말이기도 하다</b> —
        /// "구역 통과 1,971 km"의 통과는 판정이 아니라 지나간 거리다.
        /// DangerZoneCheck를 전부 <see cref="Verdict.Say"/>로 옮긴 뒤 재 보니
        /// <b>판정 45줄 중 16줄</b>이 그런 줄이었다 — 자리 규칙으로도 안 걸러진다.
        /// " / "를 도메인 문구가 이미 쓰고 있기 때문이다 ("... km / 통과 1,971 km").
        ///
        /// 그래서 낱말이 <b>" / " 뒤에</b> 올 때만 판정으로 센다. 그 자리는 우연히 채워지지 않는다.
        /// 검사가 판정을 낼 때는 줄 끝을 <c>" / 통과"</c> 또는 <c>" / 실패"</c>로 맺는다
        /// (뒤에 괄호로 이유를 붙이는 것은 괜찮다).
        ///
        /// <b>이건 아직 절반이다.</b> 자리를 정해 두었을 뿐 강제하지는 못하고,
        /// 위에서 봤듯 자리 규칙만으로는 도메인 낱말도 못 거른다.
        /// 끝은 <see cref="Verdict.Count"/>로 세는 것이다 — 낱말을 아예 안 보는 자.
        /// 그러려면 33개 검사를 다 옮겨야 한다. 하나만 옮긴 채로 자를 바꾸면
        /// 나머지 32개가 "판정 없음"으로 잡혀 옮기는 일 자체가 막힌다.
        /// </summary>
        private const string VerdictMark = " / ";

        [MenuItem("Tools/Voyage/Run All Checks")]
        public static void Run()
        {
            RunSubset(null);
        }

        /// <summary>
        /// 이름으로 지목한 검사만 돌린다. 환경변수 VOYAGE_CHECK에 쉼표로 적는다.
        ///
        /// 한 화면만 고칠 때 27개를 매번 돌릴 이유가 없다. 배치 한 번이 부팅에만 40~60초를
        /// 쓰는데 그 대부분이 안 건드린 검사를 다시 도는 데 간다.
        ///
        /// <b>커밋 전에는 전체를 한 번 돌린다.</b> 이건 고치는 동안 빨리 되짚기 위한 길이지
        /// 전체를 대신하는 길이 아니다. 그래서 요약 줄에 "일부만 돌았다"를 크게 적는다 —
        /// 일부 통과를 전체 통과로 읽는 순간 이 진입점은 해가 된다.
        ///
        /// 이름을 못 찾으면 실패로 끝낸다. 오타로 0개를 돌고 "전부 통과"가 나오는 것이
        /// 가장 나쁘다 — 판정 0줄과 같은 계열이다.
        /// </summary>
        [MenuItem("Tools/Voyage/Run One Check (VOYAGE_CHECK)")]
        public static void RunOne()
        {
            string wanted = Environment.GetEnvironmentVariable("VOYAGE_CHECK");
            if (string.IsNullOrWhiteSpace(wanted))
            {
                Debug.LogError("[전체검증] VOYAGE_CHECK 가 비어 있다 — 돌릴 검사 이름을 쉼표로 적을 것 / 실패");
                Names();
                return;
            }

            var names = new List<string>();
            foreach (string piece in wanted.Split(','))
            {
                string trimmed = piece.Trim();
                if (trimmed.Length > 0)
                {
                    names.Add(trimmed);
                }
            }

            var unknown = new List<string>();
            foreach (string name in names)
            {
                if (!Checks.Exists(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    unknown.Add(name);
                }
            }

            if (unknown.Count > 0)
            {
                Debug.LogError($"[전체검증] 그런 검사가 없다 — [{string.Join(", ", unknown)}] / 실패");
                Names();
                return;
            }

            RunSubset(names);
        }

        private static void Names()
        {
            var names = new List<string>();
            foreach ((string name, Action _) in Checks)
            {
                names.Add(name);
            }

            Debug.Log($"[전체검증] 돌릴 수 있는 검사 {names.Count}개 — {string.Join(", ", names)}");
        }

        /// <param name="only">돌릴 검사 이름. null이면 전부.</param>
        private static void RunSubset(List<string> only)
        {
            var results = new List<(string Name, int Failures, int Verdicts, double Seconds, string Error)>();

            Application.logMessageReceived += Count;
            partial_run = only != null;

            try
            {
                foreach ((string name, Action run) in Checks)
                {
                    if (only != null && !only.Exists(
                            n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    int failuresBefore = failureLines;
                    int verdictsBefore = verdictLines;
                    Verdict.Reset();
                    string error = null;

                    Debug.Log($"[전체검증] ── {name} ──");
                    var clock = System.Diagnostics.Stopwatch.StartNew();

                    try
                    {
                        run();
                    }
                    catch (Exception exception)
                    {
                        // 하나가 터져도 나머지는 돌린다. 따로 실행할 때는 그 하나만 죽고
                        // 나머지가 돌았으므로, 여기서 멈추면 오히려 덜 보게 된다.
                        error = exception.GetType().Name + ": " + exception.Message;
                        Debug.LogError($"[전체검증] {name} 실행 중 예외 — {error}");
                    }

                    clock.Stop();

                    structuredVerdicts[name] = Verdict.Count;
                    results.Add((name, failureLines - failuresBefore,
                                 Verdicts(Verdict.Count, verdictLines - verdictsBefore),
                                 clock.Elapsed.TotalSeconds, error));
                }

                // 검사 명단도 검사 하나로 센다. 아무도 안 돌리는 검사가 있으면 여기서 걸린다 —
                // 목록에 자기를 넣으면 자기를 세게 되므로 밖에서 부른다.
                //
                // 판정 세는 구독이 살아 있는 동안 불러야 한다. finally 뒤로 빼 두었더니
                // 판정 두 줄을 찍고도 "판정 없음 — 대상에 닿지 않았다"로 세어졌다.
                if (!partial_run)
                {
                    results.Add(RosterResult());
                }
            }
            finally
            {
                Application.logMessageReceived -= Count;
            }

            // 도장 판정을 요약 **앞에** 둔다. 뒤에 두면 "전부 통과"가 먼저 눈에 들어오고,
            // 그 아래 줄의 실패는 안 읽힌다 — 가른 검사에서 가장 위험한 오해가 그것이다.
            if (!partial_run)
            {
                results.Add(BalanceStampResult());
            }

            Summarise(results);
        }

        /// <summary>검사 명단. 아무도 안 돌리는 검사가 있는지 센다.</summary>
        private static (string, int, int, double, string) RosterResult()
        {
            int failuresBefore = failureLines;
            int verdictsBefore = verdictLines;
            var clock = System.Diagnostics.Stopwatch.StartNew();

            Debug.Log("[전체검증] ── CheckRosterCheck ──");
            CheckRosterCheck.Run();
            clock.Stop();

            return ("CheckRosterCheck", failureLines - failuresBefore,
                    verdictLines - verdictsBefore, clock.Elapsed.TotalSeconds, null);
        }

        /// <summary>
        /// 균형을 다시 재야 하는지. 검사 하나로 세어 요약에 함께 들어가게 한다.
        ///
        /// 검사를 빠른 쪽·느린 쪽으로 가르면 "전부 통과"가 균형까지 봤다는 뜻으로 읽힌다.
        /// 그 오해가 이번 사고(부풀려진 우회 비용 위에서 균형을 판단한 일)를 다시 부른다.
        /// 세계가 바뀌었으면 여기서 실패로 알린다 — 사람의 기억에 맡기지 않는다.
        /// </summary>
        private static (string, int, int, double, string) BalanceStampResult()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            bool fresh = BalanceChecks.StampMatches(out string detail);
            clock.Stop();

            Debug.Log($"[전체검증] 균형 도장 — {(fresh ? "지금 내용과 맞는다" : detail)} / " +
                      $"{(fresh ? "통과" : "실패")}");

            if (!fresh)
            {
                Debug.Log("[전체검증] 균형 도장 — Tools/Voyage/Run Balance Checks (느림) 를 돌려야 한다");
            }
            else
            {
                // 도장이 맞다는 것은 "재 봤다"지 "괜찮았다"가 아니다.
                // 그때 무엇이 나왔는지를 여기 그대로 펼쳐, 알고 남긴 실패가 묻히지 않게 한다.
                Debug.Log($"[전체검증] 마지막 균형 검증 기록 —\n{BalanceChecks.StampNotes()}");
            }

            return ("BalanceStamp", fresh ? 0 : 1, 1, clock.Elapsed.TotalSeconds, null);
        }

        /// <summary>
        /// 검사 하나의 판정 수. <b>구조로 낸 것이 하나라도 있으면 구조로만 센다.</b>
        ///
        /// ── 왜 섞어 쓰는가 ────────────────────────────────────────
        ///
        /// 33개 검사를 한 번에 다 옮길 수는 없다. 그렇다고 다 옮길 때까지 낱말로만 세면,
        /// 옮긴 검사에서도 도메인 낱말이 계속 판정 행세를 한다 —
        /// DangerZoneCheck를 전부 옮긴 뒤에도 45줄 중 <b>16줄</b>이 그랬다.
        /// "덮개 Singapore–Colombo 2,948 km / 통과 1,971 km"의 통과는 지나간 거리다.
        /// 자리 규칙(" / " 뒤)으로도 안 걸린다 — 측정 문구가 이미 " / "를 칸막이로 쓴다.
        ///
        /// 그래서 옮긴 검사는 옮긴 즉시 정확해지고, 안 옮긴 검사는 하던 대로 센다.
        ///
        /// ── 규칙: 한 검사는 한 번에 다 옮긴다 ──────────────────────
        ///
        /// <b>반쯤 옮기면 안 된다.</b> 구조 판정이 하나라도 생기는 순간 이 자리가 낱말을
        /// 통째로 버리므로, 아직 안 옮긴 판정이 수에서 전부 사라진다.
        /// 판정 19줄짜리 검사에서 3줄만 옮기면 19 → 3이 되고,
        /// <see cref="VerdictFloorFraction"/> 문턱에 걸려 실패로 잡힌다.
        ///
        /// <b>그건 맞는 동작이다</b> — 실제로 17줄이 안 세어지고 있으니까.
        /// 장치를 피하려고 문턱을 낮추지 말고, 그 검사를 마저 옮겨라.
        /// </summary>
        private static int Verdicts(int structured, int worded)
        {
            return structured > 0 ? structured : worded;
        }

        /// <summary>
        /// 실패 줄을 센다. 로그를 나중에 훑는 대신 여기서 세는 이유는,
        /// 요약과 판정이 같은 자에서 나와야 둘이 어긋나지 않기 때문이다.
        /// </summary>
        private static void Count(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                failureLines++;
                return;
            }

            if (condition.Contains(VerdictMark + "통과") || condition.Contains(VerdictMark + "실패"))
            {
                verdictLines++;
            }

            if (condition.Contains("실패") && !condition.Contains("실패 0건"))
            {
                failureLines++;
            }
        }

        /// <summary>판정 수 기준선을 적어 두는 곳. 줄어들면 무언가 끊긴 것이다.</summary>
        private const string VerdictBaselinePath = "Logs/verdict-counts.txt";

        /// <summary>
        /// 이만큼 아래로 떨어지면 실패. 기준선의 몫이다.
        ///
        /// <b>왜 절반인가 — 값으로 정했다.</b> 12번 실행의 검사별 판정 수를 나란히 놓아 보니
        /// 33개 중 <b>27개가 폭 0</b>이었다. 안 흔들린다. 흔들린 여섯 중 넷은 내가 판정을
        /// 더한 것이고(8→18, 6→12, 14→19, 58→60), <b>줄어든 것은 둘뿐이며 둘 다 1→0</b>이었다
        /// (ContractCheck·SceneReferenceCheck — 둘 다 실제로 끊긴 자리다).
        ///
        /// 다만 실패 줄도 판정으로 세므로, 실패를 고치면 수가 <b>줄어든다.</b>
        /// 실제로 DangerZoneCheck가 58 → 60 → 58로 움직였는데 그건 실패 두 줄이 생겼다 사라진 것이다.
        /// 그런 정상적인 감소(−3%)는 안 잡고, 끊김(−100%)은 잡는 자리가 절반이다.
        /// </summary>
        private const float VerdictFloorFraction = 0.5f;

        /// <summary>
        /// 지금 판정을 세는 규칙의 이름. 기준선 파일에 함께 적는다.
        ///
        /// 규칙이 바뀌면 옛 기준선은 <b>다른 자로 잰 수</b>라 견줄 수 없다.
        /// 그대로 두면 전부 "줄어들었다"로 잡혀 진짜 끊김이 그 안에 묻힌다.
        /// </summary>
        /// <summary>기준선 줄에 붙는 표. 그 검사가 <see cref="Verdict.Say"/>로 옮겨졌다는 뜻.</summary>
        private const string StructuredMark = "구조";

        private const string VerdictRuleTag = "규칙: \" / 통과\" 또는 \" / 실패\"로 맺는 줄만 센다 (v2)";

        /// <summary>
        /// <b>판정 수가 줄어든 검사가 있는가.</b>
        ///
        /// 판정 0개는 이미 "대상에 닿지 않았다"로 잡힌다. 그런데 <b>줄어드는 것</b>은 안 잡혔다.
        /// 12개 돌던 검사가 2개만 돌아도 "통과"로 보인다 — 열 자리가 조용히 안 재지고 있어도.
        ///
        /// 이걸 세우는 이유가 값에 있다. 바다 씬을 다시 구우면서 SceneReferenceCheck가
        /// 1 → 0으로 떨어졌는데, <b>이번 작업 전에는 12번 내리 1이었다.</b>
        /// 판정 0개짜리가 하나 늘었다는 것은 이 상태가 실제로 회귀를 숨긴다는 증거다.
        /// 장치 없이 그 둘만 고치면 다음에 또 생기고 그때도 아무도 모른다.
        ///
        /// 기준선은 <b>한 방향으로만</b> 자란다 — KnownRoutes와 같은 모양이다.
        /// 늘어난 것은 조용히 담고(판정을 더하는 것은 정상이다), 줄어든 것만 실패로 낸다.
        /// </summary>
        private static void CheckVerdictCounts(
            List<(string Name, int Failures, int Verdicts, double Seconds, string Error)> results)
        {
            var baseline = new Dictionary<string, int>();
            bool sameRule = false;

            if (File.Exists(VerdictBaselinePath))
            {
                // <b>세는 규칙이 바뀌면 기준선을 버린다.</b> 옛 규칙으로 센 수를 새 규칙과
                // 견주면 전부 "줄어들었다"로 잡힌다 — 실제로 낱말 세기에서 자리 세기로 바꾸며
                // 424 → 385로 떨어졌고, 그건 끊긴 게 아니라 안 세어야 할 줄을 뺀 것이다.
                foreach (string raw in File.ReadAllLines(VerdictBaselinePath))
                {
                    if (raw.Contains(VerdictRuleTag))
                    {
                        sameRule = true;
                        break;
                    }
                }

                if (!sameRule)
                {
                    Debug.Log($"[전체검증] 판정 세는 규칙이 바뀌었다 — 기준선을 새로 잡는다 " +
                              $"({VerdictRuleTag}). 옛 수와 견주면 전부 줄어든 것으로 잡힌다");
                }
            }

            if (sameRule)
            {
                foreach (string raw in File.ReadAllLines(VerdictBaselinePath))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#')
                    {
                        continue;
                    }

                    string[] parts = line.Split('|');
                    if (parts.Length < 2 || !int.TryParse(parts[1].Trim(), out int recorded))
                    {
                        continue;
                    }

                    // <b>검사 하나가 낱말에서 구조로 넘어가면 그 검사의 기준선은 버린다.</b>
                    // 같은 검사인데 다른 자로 잰 수다 — DangerZoneCheck는 낱말 45, 구조 29다.
                    // 옛 45와 견주면 "줄어들었다"로 잡히는데, 빠진 16은 끊긴 판정이 아니라
                    // 애초에 판정이 아니었던 측정 줄이다.
                    string name = parts[0].Trim();
                    bool wasStructured = parts.Length >= 3 && parts[2].Trim() == StructuredMark;
                    bool isStructured = structuredVerdicts.TryGetValue(name, out int now) && now > 0;
                    if (wasStructured != isStructured)
                    {
                        continue;
                    }

                    baseline[name] = recorded;
                }
            }

            int shrank = 0;
            int grew = 0;
            var complaints = new List<string>();

            foreach ((string name, int failures, int verdicts, double seconds, string error) in results)
            {
                baseline.TryGetValue(name, out int best);

                if (verdicts > best)
                {
                    baseline[name] = verdicts;
                    grew++;
                    continue;
                }

                int floor = Mathf.Max(1, Mathf.CeilToInt(best * VerdictFloorFraction));
                if (best > 0 && verdicts < floor)
                {
                    shrank++;
                    complaints.Add($"{name} {best}→{verdicts}");
                }
            }

            var text = new StringBuilder();
            text.Append("# 검사별 판정 수 기준선. RunAllChecks가 만든다.\n");
            text.Append($"# {VerdictRuleTag}\n");
            text.Append("# 지금까지 본 <b>가장 많은</b> 수를 담는다 — 한 방향으로만 자란다.\n");
            text.Append("# 이 수가 절반 아래로 떨어지면 실패다. 판정이 0개인 것은 따로 잡힌다.\n");
            text.Append("# 왜 필요한가: 12개 돌던 검사가 2개만 돌아도 \"통과\"로 보인다.\n");
            text.Append("#\n");
            text.Append("# 형식: 검사 이름 | 지금까지 본 최대 판정 수 | 구조\n");
            text.Append("# \"구조\"는 그 검사를 Verdict.Say로 옮겼다는 뜻이다.\n");
            text.Append("# 이 표가 붙고 안 붙고가 바뀌면 그 검사의 기준선은 버린다 — 다른 자로 잰 수다.\n");
            text.Append("\n");

            var names = new List<string>(baseline.Keys);
            names.Sort(System.StringComparer.Ordinal);
            foreach (string name in names)
            {
                text.Append(name).Append(" | ").Append(baseline[name]);
                if (structuredVerdicts.TryGetValue(name, out int structured) && structured > 0)
                {
                    text.Append(" | ").Append(StructuredMark);
                }

                text.Append('\n');
            }

            Directory.CreateDirectory(Path.GetDirectoryName(VerdictBaselinePath));
            File.WriteAllText(VerdictBaselinePath, text.ToString(), new UTF8Encoding(false));

            string verdict = shrank == 0 ? "통과" : "실패";
            Debug.Log($"[전체검증] 판정 수가 줄어든 검사 — {shrank}개" +
                      (shrank > 0 ? $" ({string.Join(" / ", complaints)})" : string.Empty) +
                      $" / 기준선을 올린 검사 {grew}개 / 문턱 {VerdictFloorFraction:P0} / {verdict} " +
                      "(줄어들면 그 검사가 대상에 덜 닿고 있는 것이다. " +
                      $"기준선은 {VerdictBaselinePath})");
        }

        private static void Summarise(
            List<(string Name, int Failures, int Verdicts, double Seconds, string Error)> results)
        {
            Debug.Log("[전체검증] ═══ 요약 ═══");

            int failedChecks = 0;
            int totalFailures = 0;
            int totalVerdicts = 0;
            int totalStructured = 0;
            double totalSeconds = 0f;
            int silent = 0;

            foreach ((string name, int failures, int verdicts, double seconds, string error) in results)
            {
                totalFailures += failures;
                totalVerdicts += verdicts;
                totalSeconds += seconds;

                // 아무 판정도 남기지 않은 검사는 통과가 아니다. 대상에 닿지 않았다는 뜻이다.
                bool reached = verdicts > 0;
                if (!reached)
                {
                    silent++;
                }

                if (failures > 0 || error != null || !reached)
                {
                    failedChecks++;
                }

                string verdict = error != null ? $"예외 ({error})"
                    : !reached ? "판정 없음 — 대상에 닿지 않았다"
                    : failures > 0 ? $"실패 {failures}줄" : "통과";

                structuredVerdicts.TryGetValue(name, out int structured);
                totalStructured += structured;

                // 구조로 옮긴 검사는 그렇다고 적어 둔다. 안 적으면 수가 왜 달라졌는지 안 보인다.
                string counted = structured > 0
                    ? $"판정 {verdicts,3}줄 (구조)"
                    : $"판정 {verdicts,3}줄";

                Debug.Log($"[전체검증]   {name,-24} {verdict,-32} " +
                          $"{counted,-22} / {seconds,6:F1}초");
            }

            // 판정 수가 <b>줄어든</b> 검사를 잡는다. 0개는 위에서 이미 잡히지만,
            // 12개 돌던 것이 2개가 되는 것은 아무 데도 안 걸린다.
            if (!partial_run)
            {
                CheckVerdictCounts(results);
            }

            // 판정을 낱말에서 구조로 옮기는 일이 어디까지 왔는지. 차이가 0이 되면
            // 세는 자를 Verdict.Count 로 바꾸고 이 줄을 지운다.
            if (!partial_run && totalStructured > 0)
            {
                int worded = totalVerdicts - totalStructured;
                Debug.Log($"[전체검증] 판정을 구조로 옮기는 중 — 구조 {totalStructured}줄 / " +
                          $"아직 낱말 {worded}줄 (합계 {totalVerdicts}). " +
                          "낱말이 0이 되면 세는 자를 Verdict.Count 로 바꾸고 이 줄을 지운다");
            }

            // "전부 통과"라는 말 옆에 균형을 안 봤다는 사실을 붙여 둔다.
            // 이 줄만 읽고 균형까지 봤다고 오해할 여지를 남기지 않는다.
            // "전부 통과"를 전체 통과로 읽으면 안 되는 경우를 문장 맨 앞에 세운다.
            // 뒤에 붙이면 앞의 "전부 통과"가 먼저 눈에 들어와 안 읽힌다.
            string scope = partial_run
                ? $"[일부만 돌았다 — {results.Count}개. 커밋 전에는 Run All Checks 를 돌릴 것] "
                : string.Empty;

            Debug.Log($"[전체검증] {scope}검사 {results.Count}개 / 문제 있는 검사 {failedChecks}개 " +
                      $"(그중 판정 없음 {silent}개) / 실패 줄 {totalFailures}개 / " +
                      $"판정 합계 {totalVerdicts}줄 / {totalSeconds:F1}초 / " +
                      $"{(failedChecks == 0 ? "전부 통과" : "확인 필요")} " +
                      "— 단, 균형(세 칸 비용·경계·폭풍 표)은 여기서 재지 않았다. " +
                      "그쪽은 Tools/Voyage/Run Balance Checks (느림) 이다");
        }
    }
}
