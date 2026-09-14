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
            ("WorldRuleCheck", WorldRuleCheck.Run),
            ("CompilerWarningCheck", CompilerWarningCheck.Run),
            ("DataFileCheck", DataFileCheck.Run),
            ("MapPaletteCheck", MapPaletteCheck.Run),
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
        /// 검사별 판정 수 — <see cref="Verdict.Say"/>가 불린 횟수다.
        ///
        /// 검사가 몇 개를 봤는지가 여기 남는다. 0이면 검사가 대상에 닿지 않은 것이다 —
        /// 실제로 인자가 안 넘어가 Unity가 아무것도 안 하고 종료 0을 낸 적이 있고,
        /// 그때 22개가 7초 만에 "전부 통과"로 보였다. 통과는 결과가 아니라 주장이라,
        /// 그 주장이 대상에 닿았다는 증거가 함께 있어야 한다.
        ///
        /// <b>새 검사가 Verdict.Say 를 안 쓰면 여기서 0이 되고 "판정 없음"으로 잡힌다.</b>
        /// 그게 지금 이 구조의 강제력이다 — 낱말로 셀 때는 아무 줄에나 "통과"를 적으면
        /// 세어졌으므로 강제가 없었다.
        ///
        /// <b>무는지 실제로 확인했다.</b> SeaFollowCheck 의 판정 둘을 옛 방식으로 되돌려
        /// 돌려 봤더니, 로그에는 "… / 통과"가 두 줄 찍혔는데도 이렇게 나왔다:
        /// <code>SeaFollowCheck  판정 없음 — 대상에 닿지 않았다  판정 0줄</code>
        /// 옛 규칙이었으면 판정 2줄에 "통과"로 읽혔을 자리다.
        /// </summary>
        private static readonly Dictionary<string, int> structuredVerdicts =
            new Dictionary<string, int>();

        /// <summary>
        /// 실패 줄의 출처. <b>"실패 57줄"이라는 수 하나로는 위험이 안 보인다.</b>
        ///
        /// -nographics 에서 SeaSurfaceCheck 하나가 50줄, 즉 88%를 차지하는데
        /// 그 50 중 49가 Unity 자신이 내는 RenderTexture 오류다. 검사가 잡은 것은 1줄.
        /// 그러니 57이라는 수는 실제 위험을 가리는 쪽으로 움직인다.
        ///
        /// 네 갈래로 나눠 센다:
        ///   판정   — <see cref="Verdict.Say"/>가 어긋났다고 찍은 줄. 진짜 잡은 것.
        ///   내 오류 — 우리 코드가 낸 LogError. 자취에 저장소 이름이 있다.
        ///   엔진   — Unity가 낸 오류. 배치·화면 없음 같은 환경 탓이 대부분이다.
        ///   낱말   — 판정도 오류도 아닌데 "실패"가 적힌 줄. 남아 있으면 안 되는 것이다.
        /// </summary>
        private static int engineErrorLines;

        /// <inheritdoc cref="engineErrorLines"/>
        private static int ownErrorLines;

        /// <inheritdoc cref="engineErrorLines"/>
        private static int wordFailureLines;

        /// <summary>검사별 실패 출처 — (판정, 내 오류, 엔진, 낱말).</summary>
        private static readonly Dictionary<string, (int Verdict, int Own, int Engine, int Word)>
            failureSources = new Dictionary<string, (int, int, int, int)>();

        /// <summary>
        /// 검사별로 거둔 <b>실패 줄 안의 수</b> — <see cref="Verdict.FailedValues"/>를 검사가 끝날 때 옮겨 담는다.
        /// <see cref="FailedValuesResult"/>가 기준선과 견준다. 이번 실행에서 안 돈 검사는 여기 없다.
        /// </summary>
        private static readonly Dictionary<string, List<(string Head, float Value, float Tolerance)>>
            failedValues = new Dictionary<string, List<(string, float, float)>>();

        /// <summary>검사별로 값을 들고 <b>통과한</b> 줄의 앞머리 — 기준선에서 줄을 빼는 유일한 근거다.</summary>
        private static readonly Dictionary<string, List<string>> passedValueHeads =
            new Dictionary<string, List<string>>();

        /// <summary>그 검사의 실패 출처. 안 재 본 검사(고리 밖)는 전부 0이다.</summary>
        private static (int Verdict, int Own, int Engine, int Word) Split(string name)
        {
            return failureSources.TryGetValue(name, out var found) ? found : (0, 0, 0, 0);
        }

        /// <summary>실패 줄 옆에 붙는 출처 쪽지. 0인 갈래는 안 적는다.</summary>
        private static string Sources(string name)
        {
            (int fromVerdict, int own, int engine, int word) = Split(name);
            var parts = new List<string>();
            if (fromVerdict > 0)
            {
                parts.Add($"판정 {fromVerdict}");
            }

            if (own > 0)
            {
                parts.Add($"내 오류 {own}");
            }

            if (engine > 0)
            {
                parts.Add($"엔진 {engine}");
            }

            if (word > 0)
            {
                parts.Add($"낱말 {word}");
            }

            return parts.Count == 0 ? string.Empty : "(" + string.Join(" / ", parts) + ")";
        }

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
                    int engineBefore = engineErrorLines;
                    int ownBefore = ownErrorLines;
                    int wordBefore = wordFailureLines;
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
                    failureSources[name] = (Verdict.Failed,
                                            ownErrorLines - ownBefore,
                                            engineErrorLines - engineBefore,
                                            Mathf.Max(0, wordFailureLines - wordBefore - Verdict.Failed));
                    failedValues[name] = new List<(string, float, float)>(Verdict.FailedValues);
                    passedValueHeads[name] = new List<string>(Verdict.PassedValueHeads);
                    results.Add((name, failureLines - failuresBefore, Verdict.Count,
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

                // 실패 줄 안의 수도 검사 하나로 센다. 일부만 돌 때도 센다 — 그래야 고치는 동안
                // 그 검사의 값이 움직인 것을 그 자리에서 본다. 안 돈 검사의 기준선은 그대로 둔다.
                results.Add(FailedValuesResult());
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
            int engineBefore = engineErrorLines;
            int ownBefore = ownErrorLines;
            int wordBefore = wordFailureLines;
            Verdict.Reset();
            var clock = System.Diagnostics.Stopwatch.StartNew();

            Debug.Log("[전체검증] ── CheckRosterCheck ──");
            CheckRosterCheck.Run();
            clock.Stop();
            structuredVerdicts["CheckRosterCheck"] = Verdict.Count;
            failureSources["CheckRosterCheck"] = (Verdict.Failed,
                                                  ownErrorLines - ownBefore,
                                                  engineErrorLines - engineBefore,
                                                  Mathf.Max(0, wordFailureLines - wordBefore - Verdict.Failed));

            return ("CheckRosterCheck", failureLines - failuresBefore,
                    Verdict.Count, clock.Elapsed.TotalSeconds, null);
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
            int engineBefore = engineErrorLines;
            int ownBefore = ownErrorLines;
            int wordBefore = wordFailureLines;
            Verdict.Reset();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            bool fresh = BalanceChecks.StampMatches(out string detail);
            clock.Stop();

            Verdict.Say(Tag, $"균형 도장 — {(fresh ? "지금 내용과 맞는다" : detail)}", fresh);
            structuredVerdicts["BalanceStamp"] = Verdict.Count;
            // 낱말 몫이 <b>음수</b>가 될 수 있다. 이 자리는 로그 구독을 뗀 뒤에 돌기 때문이다 —
            // Verdict.Failed 는 올라가는데 wordFailureLines 는 안 올라간다.
            // 안 막았더니 "우리 것 7"이라고 찍혔다. 실제로는 8이다.
            failureSources["BalanceStamp"] = (Verdict.Failed,
                                              ownErrorLines - ownBefore,
                                              engineErrorLines - engineBefore,
                                              Mathf.Max(0, wordFailureLines - wordBefore - Verdict.Failed));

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

            return ("BalanceStamp", fresh ? 0 : 1, Verdict.Count, clock.Elapsed.TotalSeconds, null);
        }

        /// <summary>실패 줄 안의 수를 적어 두는 곳. 움직이면 무언가 바뀐 것이다.</summary>
        private const string FailedValuesPath = "Assets/Editor/FailedValues.txt";

        /// <summary>
        /// 실패 줄의 수를 적는 규칙의 이름. 판정 수 기준선과 같은 이유로 파일에 함께 적는다 —
        /// 규칙이 바뀌면 옛 수는 다른 자로 잰 수라 견줄 수 없다.
        /// </summary>
        private const string FailedValueRuleTag =
            "규칙: 어긋난 판정이 Verdict.Say 에 넘긴 value 를 (검사·물음) 열쇠로 적는다 — 낱말은 안 본다 (v1)";

        /// <summary>
        /// <b>실패한 판정 안의 수가 움직였는가.</b> SilentShapes ⑦의 장치다.
        ///
        /// 판정 수 기준선은 "판정이 줄었나"를, 경고 수 기준선은 "경고가 늘었나"를 본다.
        /// 둘 다 통과/실패만 센다. 그런데 <b>이미 실패한 줄</b>은 그 안의 수가 뒤집혀도
        /// 통과/실패가 그대로라 아무 장치도 안 울었다 — 계약 길이가 11분 20초에서
        /// 60분 00초가 되는 동안 로그 12개(2026-09-07 ~ 09-09)가 그냥 지나갔다.
        /// 그 줄은 8월부터 실패 중이었고(목표값에 근거가 없다), 실패 목록에 계속 있었다.
        ///
        /// 그래서 오래 갈 실패는 <see cref="Verdict.Say"/>에 값을 넘기고, 여기서
        /// (검사·물음) → 값을 기준선에 적어 다음 실행과 견준다.
        ///
        /// <b>양방향이다.</b> 판정 수 기준선은 한 방향(늘면 조용히 담고 줄면 실패)인데
        /// 여기서는 늘어도 줄어도 문턱을 넘으면 실패다 — 어느 쪽이든 "무언가 바뀌었다"이고,
        /// 좋아진 것인지 나빠진 것인지는 그 줄을 열어 봐야 안다.
        ///
        /// <b>문턱은 값마다 다르다.</b> 부르는 자리가 실측 흔들림 위에서 정해 넘긴다
        /// (<c>tolerance</c>). 20% 같은 비율은 감이다 — 계약 길이와 좌표 오차와 달러는
        /// 흔들리는 폭이 다르다. 2026-09-14에 아홉 값을 다섯 번씩 다시 재 봤더니 표시 자리까지 같았고,
        /// 왕복 표기(R)로도 그 뒤 실행들에서 같은 값이 나왔다. 그래서 문턱은 "흔들림"이 아니라
        /// "표시 단위 하나"에서 왔다 — 각 자리 주석에 있다.
        ///
        /// <b>움직임은 그 실행에서 한 번 실패로 난다.</b> 그 뒤 기준선은 새 값으로 갱신된다 —
        /// 안 갱신하면 다음 움직임을 옛 값과 견주게 된다. 대신 파일이 커밋 대상이라
        /// 움직임은 git 의 파일 변경으로 남는다. 커밋할 때 그 변경 줄을 읽을 것.
        ///
        /// 줄이 통과로 돌아서면 기준선에서 빠진다. 다시 실패하면 새 줄로 든다 —
        /// 그건 실패 줄 수가 늘어난 것이라 이미 요약에 보인다.
        /// </summary>
        private static (string, int, int, double, string) FailedValuesResult()
        {
            int failuresBefore = failureLines;
            int engineBefore = engineErrorLines;
            int ownBefore = ownErrorLines;
            int wordBefore = wordFailureLines;
            Verdict.Reset();
            var clock = System.Diagnostics.Stopwatch.StartNew();

            // 열쇠는 (검사, 물음). 순서를 지키려고 목록으로 들고 사전으로 찾는다.
            var baseline = new List<(string Check, string Head, float Value, float Tolerance)>();
            bool sameRule = false;

            if (File.Exists(FailedValuesPath))
            {
                foreach (string raw in File.ReadAllLines(FailedValuesPath))
                {
                    if (raw.Contains(FailedValueRuleTag))
                    {
                        sameRule = true;
                        break;
                    }
                }

                if (!sameRule)
                {
                    Debug.Log($"[전체검증] 어긋난 줄의 수를 적는 규칙이 바뀌었다 — 기준선을 새로 잡는다 " +
                              $"({FailedValueRuleTag})");
                }
            }

            if (sameRule)
            {
                foreach (string raw in File.ReadAllLines(FailedValuesPath))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#')
                    {
                        continue;
                    }

                    string[] parts = line.Split('|');
                    if (parts.Length < 4
                        || !float.TryParse(parts[2].Trim(), System.Globalization.NumberStyles.Float,
                                           System.Globalization.CultureInfo.InvariantCulture, out float value)
                        || !float.TryParse(parts[3].Trim(), System.Globalization.NumberStyles.Float,
                                           System.Globalization.CultureInfo.InvariantCulture, out float tolerance))
                    {
                        continue;
                    }

                    baseline.Add((parts[0].Trim(), parts[1].Trim(), value, tolerance));
                }
            }

            int Find(string check, string head) =>
                baseline.FindIndex(b => b.Check == check && b.Head == head);

            string R(float f) => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

            var moved = new List<string>();
            var added = new List<string>();
            var gone = new List<string>();
            var missing = new List<string>();
            var retuned = new List<string>();
            int measured = 0;

            foreach (KeyValuePair<string, List<(string Head, float Value, float Tolerance)>> ran in failedValues)
            {
                string check = ran.Key;
                passedValueHeads.TryGetValue(check, out List<string> passedHeads);

                // 이 검사의 옛 줄 중 이번에 어긋난 줄로 안 나온 것. 둘로 가른다 —
                //   통과로 돌아섰다  → 기준선에서 뺀다. 그 줄이 값을 들고 통과로 찍힌 것을 봤다.
                //   아예 안 나왔다   → <b>빼지 않고 어긋남으로 낸다.</b> 검사가 그 줄에 닿기 전에 되돌아갔거나
                //                      (배가 안 움직여 도착 판정에 못 닿는 것이 ⑦의 회귀 그 모양이다) 판정을 지운 것이다.
                //                      조용히 빼면 회귀를 지나는 동안 값이 바뀐 것을 다음 실행이 못 본다.
                //                      판정을 일부러 지웠으면 이 기준선의 줄도 같은 커밋에서 지운다.
                for (int i = baseline.Count - 1; i >= 0; i--)
                {
                    if (baseline[i].Check != check)
                    {
                        continue;
                    }

                    string head = baseline[i].Head;
                    if (ran.Value.Exists(v => v.Head == head))
                    {
                        continue;
                    }

                    if (passedHeads != null && passedHeads.Contains(head))
                    {
                        gone.Add($"{check}「{head}」 {R(baseline[i].Value)}");
                        baseline.RemoveAt(i);
                    }
                    else
                    {
                        missing.Add($"{check}「{head}」 (마지막 값 {R(baseline[i].Value)})");
                    }
                }

                foreach ((string head, float value, float tolerance) in ran.Value)
                {
                    measured++;
                    int at = Find(check, head);
                    if (at < 0)
                    {
                        added.Add($"{check}「{head}」 {R(value)} (문턱 ±{R(tolerance)})");
                        baseline.Add((check, head, value, tolerance));
                        continue;
                    }

                    (string _, string _, float old, float oldTolerance) = baseline[at];
                    // NaN 은 어느 쪽이든 "움직임"이다 — NaN 과의 비교는 늘 거짓이라 조용히 눌러앉는다.
                    if (float.IsNaN(value) || float.IsNaN(old) || Mathf.Abs(value - old) > tolerance)
                    {
                        moved.Add($"{check}「{head}」 {R(old)} → {R(value)} (문턱 ±{R(tolerance)})");
                    }

                    // 문턱은 부르는 자리가 정한다. 파일의 문턱은 사본이라 코드가 이기되,
                    // 바뀐 것은 적어 둔다 — 문턱을 넓혀 덮는 일이 조용히 지나가면 안 된다.
                    if (!Mathf.Approximately(oldTolerance, tolerance))
                    {
                        retuned.Add($"{check}「{head}」 ±{R(oldTolerance)} → ±{R(tolerance)}");
                    }

                    baseline[at] = (check, head, value, tolerance);
                }
            }

            // 낱말 세기에 안 걸리게 이 줄들에는 판정 낱말을 안 쓴다 — "어긋난 줄"이라 부른다.
            Verdict.Say(Tag,
                $"어긋난 판정 안의 수가 그대로다 — 지켜보는 줄 {baseline.Count}개 / " +
                $"이번에 잰 줄 {measured}개 / 움직인 줄 {moved.Count}개" +
                (moved.Count > 0 ? $" [{string.Join(" · ", moved)}]" : string.Empty),
                moved.Count == 0,
                "어긋난 채로 오래 가는 판정은 배경이 되어 안의 수가 뒤집혀도 아무도 안 읽는다. " +
                "문턱은 값마다 실측 위에서 정했다. 움직였으면 그 줄의 검사를 열어 무엇이 바뀌었는지 볼 것 — " +
                $"기준선은 이 실행의 값으로 갱신되고, 움직임은 {FailedValuesPath} 의 git 변경으로 남는다");

            // 물음이 다르므로 줄을 따로 낸다 (⑦-ⓐ). 안 나온 줄은 ①-b 다 — 없으면 없다고 말해야 한다.
            Verdict.Say(Tag,
                $"지켜보던 어긋난 줄이 이번 실행에 다 나왔다 — 안 나온 줄 {missing.Count}개" +
                (missing.Count > 0 ? $" [{string.Join(" · ", missing)}]" : string.Empty),
                missing.Count == 0,
                "어긋난 줄로도, 값을 들고 맞은 줄로도 안 찍혔다는 것은 검사가 그 줄에 닿기 전에 되돌아갔거나 판정을 지웠다는 뜻이다. " +
                "되돌아간 것이면 그 검사의 오류 줄을 볼 것. 판정을 지운 것이면 기준선 파일에서 그 줄을 같이 지울 것 — " +
                "지우기 전까지 이 줄은 계속 난다");

            if (added.Count > 0)
            {
                Debug.Log($"[전체검증] 새로 지켜보는 줄 {added.Count}개 — {string.Join(" · ", added)}");
            }

            if (gone.Count > 0)
            {
                Debug.Log($"[전체검증] 통과로 돌아서서 지켜보기를 그친 줄 {gone.Count}개 — " +
                          string.Join(" · ", gone));
            }

            if (retuned.Count > 0)
            {
                Debug.Log($"[전체검증] 문턱이 바뀐 줄 {retuned.Count}개 — {string.Join(" · ", retuned)}");
            }

            if (baseline.Count == 0)
            {
                // 지켜볼 줄이 없으면 파일도 없다. 빈 표를 두면 DataFileCheck 가 "자료 0줄"로 잡는다 —
                // 그게 맞다. 없는 것은 없다고 남긴다.
                if (File.Exists(FailedValuesPath))
                {
                    // .meta 도 같이 지운다 — 남기면 Unity 가 고아 .meta 경고를 내고 guid 를 다시 만든다.
                    File.Delete(FailedValuesPath);
                    if (File.Exists(FailedValuesPath + ".meta"))
                    {
                        File.Delete(FailedValuesPath + ".meta");
                    }

                    Debug.Log($"[전체검증] 지켜볼 어긋난 줄이 없다 — {FailedValuesPath} 를 지웠다");
                }
            }
            else
            {
                var text = new StringBuilder();
                text.Append("# 어긋난 채로 오래 가는 판정이 담은 수의 기준선. RunAllChecks가 만든다.\n");
                text.Append("# 값은 손으로 고치지 말 것. 줄이 빠지는 것은 그 판정이 통과로 찍힐 때뿐이다 —\n");
                text.Append("# 판정 자체를 지웠으면 그 줄을 같은 커밋에서 손으로 지운다 (지우기 전까지 \"안 나온 줄\"로 난다).\n");
                text.Append($"# {FailedValueRuleTag}\n");
                text.Append("# 왜 필요한가: 어긋난 판정은 배경이 된다. 계약 길이가 11분 20초에서 60분 00초가 되는 동안\n");
                text.Append("# 로그 12개가 그냥 지나갔다 (SilentShapes 7). 통과/어긋남만 세는 장치는 이걸 못 본다.\n");
                text.Append("# 양방향이다 — 늘어도 줄어도 문턱을 넘으면 그 실행의 요약에 어긋남으로 난다. 그 뒤 이 파일은\n");
                text.Append("# 새 값으로 갱신되므로 움직임은 이 파일의 git 변경으로 남는다. 커밋할 때 그 변경 줄을 읽을 것.\n");
                text.Append("# 줄이 통과로 돌아서면 여기서 빠진다. 값은 부동소수 왕복 표기(R).\n");
                text.Append("# 문턱은 부르는 자리(Verdict.Say 의 tolerance)가 값마다 실측 위에서 정한다. 여기 적힌 것은 그 사본이다.\n");
                text.Append("#\n");
                text.Append("# 형식: 검사 | 물음 | 값 | 문턱\n");
                text.Append("\n");

                baseline.Sort((a, b) =>
                {
                    int byCheck = string.CompareOrdinal(a.Check, b.Check);
                    return byCheck != 0 ? byCheck : string.CompareOrdinal(a.Head, b.Head);
                });

                foreach ((string check, string head, float value, float tolerance) in baseline)
                {
                    text.Append(check).Append(" | ").Append(head)
                        .Append(" | ").Append(R(value))
                        .Append(" | ").Append(R(tolerance))
                        .Append('\n');
                }

                Directory.CreateDirectory(Path.GetDirectoryName(FailedValuesPath));
                File.WriteAllText(FailedValuesPath, text.ToString(), new UTF8Encoding(false));
            }

            clock.Stop();
            structuredVerdicts["FailedValues"] = Verdict.Count;
            failureSources["FailedValues"] = (Verdict.Failed,
                                              ownErrorLines - ownBefore,
                                              engineErrorLines - engineBefore,
                                              Mathf.Max(0, wordFailureLines - wordBefore - Verdict.Failed));

            return ("FailedValues", failureLines - failuresBefore, Verdict.Count,
                    clock.Elapsed.TotalSeconds, null);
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

                // <b>우리가 낸 오류인지 엔진이 낸 오류인지 가른다.</b>
                // 이걸 안 가르면 -nographics 의 RenderTexture 오류가 실패 수를 지배한다 —
                // 실제로 57줄 중 49줄이 그것이었다.
                //
                // 처음에는 "자취에 저장소 이름이 있으면 우리 것"으로 갈랐는데 <b>틀렸다.</b>
                // 엔진 오류도 우리가 부른 자리에서 터지므로 자취에 우리 프레임이 들어 있다.
                // 실제로 49줄이 전부 "우리 것"으로 세어졌다.
                //
                // 물어야 할 것은 <b>누가 Debug를 불렀나</b>이다. 우리가 Debug.LogError 를
                // 부르면 자취 첫 줄이 UnityEngine.Debug:Log… 이고,
                // 엔진이 스스로 낸 것은 Debug:ExtractStackTraceNoAlloc 로 시작한다.
                if (stackTrace != null && stackTrace.StartsWith("UnityEngine.Debug:Log"))
                {
                    ownErrorLines++;
                }
                else
                {
                    engineErrorLines++;
                }

                return;
            }

            // <b>실패 줄은 아직 낱말로 센다.</b> 판정 수는 구조로 옮겼지만 이쪽은 안 옮겼다.
            // 그래서 <see cref="Verdict.Say"/>의 문구에 "실패"를 쓰면 통과한 판정이
            // 실패로 세어진다 — 실제로 세 번 밟았다(설명에서 한 번, 메시지에서 두 번). 거기서 막고 있고,
            // 규칙은 <see cref="Verdict.CountsAsFailureLine"/> 한 자리다(균형 쪽 FailureCounter 도 같은 것을 부른다).
            // 다음 차례는 이 자리다: 실패도 Verdict.Say(passed: false) 에서 세면
            // 낱말을 아예 안 보게 된다. 지금 실패 57줄 중 얼마가 판정에서 오는지 먼저 잴 것.
            if (Verdict.CountsAsFailureLine(condition))
            {
                failureLines++;
                wordFailureLines++;
            }
        }

        /// <summary>판정 수 기준선을 적어 두는 곳. 줄어들면 무언가 끊긴 것이다.</summary>
        private const string VerdictBaselinePath = "Assets/Editor/VerdictCounts.txt";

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
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "전체검증";

        /// <summary>기준선 줄에 붙는 표. 그 검사가 <see cref="Verdict.Say"/>로 옮겨졌다는 뜻.</summary>
        private const string StructuredMark = "구조";

        private const string VerdictRuleTag = "규칙: Verdict.Say 가 불린 횟수를 센다 — 낱말은 안 본다 (v3)";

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
            text.Append("# 형식: 검사 이름 | 지금까지 본 최대 판정 수 | 세는 방식\n");
            text.Append("# 세는 방식이 \"구조\"면 Verdict.Say 호출을 센 것, \"낱말\"이면 옛 방식이다.\n");
            text.Append("# 이 표가 붙고 안 붙고가 바뀌면 그 검사의 기준선은 버린다 — 다른 자로 잰 수다.\n");
            text.Append("\n");

            var names = new List<string>(baseline.Keys);
            names.Sort(System.StringComparer.Ordinal);
            foreach (string name in names)
            {
                // 칸은 <b>늘</b> 적는다. 있을 때만 적으면 줄마다 칸 수가 달라지고,
                // 그러면 "형식과 같은가"를 물을 수 없다.
                bool structured = structuredVerdicts.TryGetValue(name, out int count) && count > 0;
                text.Append(name).Append(" | ").Append(baseline[name])
                    .Append(" | ").Append(structured ? StructuredMark : "낱말")
                    .Append('\n');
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
            double totalSeconds = 0f;
            int silent = 0;
            int ownFailures = 0;
            int engineFailures = 0;
            var blame = new List<string>();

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
                    : failures > 0 ? $"실패 {failures}줄 {Sources(name)}" : "통과";

                if (failures > 0)
                {
                    (int fromVerdict, int own, int engine, int word) = Split(name);
                    ownFailures += fromVerdict + own + word;
                    engineFailures += engine;
                    blame.Add($"{name} {failures}");
                }

                Debug.Log($"[전체검증]   {name,-24} {verdict,-44} " +
                          $"판정 {verdicts,3}줄 / {seconds,6:F1}초");
            }

            // 판정 수가 <b>줄어든</b> 검사를 잡는다. 0개는 위에서 이미 잡히지만,
            // 12개 돌던 것이 2개가 되는 것은 아무 데도 안 걸린다.
            if (!partial_run)
            {
                CheckVerdictCounts(results);
            }

            // "전부 통과"라는 말 옆에 균형을 안 봤다는 사실을 붙여 둔다.
            // 이 줄만 읽고 균형까지 봤다고 오해할 여지를 남기지 않는다.
            // "전부 통과"를 전체 통과로 읽으면 안 되는 경우를 문장 맨 앞에 세운다.
            // 뒤에 붙이면 앞의 "전부 통과"가 먼저 눈에 들어와 안 읽힌다.
            string scope = partial_run
                ? $"[일부만 돌았다 — {results.Count}개. 커밋 전에는 Run All Checks 를 돌릴 것] "
                : string.Empty;

            // <b>실패를 검사별로 펼친다.</b> "실패 57줄"이라는 수 하나는 위험을 가린다 —
            // 그 57 중 49가 -nographics 에서 Unity가 내는 RenderTexture 오류였고,
            // 검사 하나(SeaSurfaceCheck)가 88%를 차지했다.
            // 어느 검사에서 몇 줄인지 옆에 두면 그 쏠림이 바로 보인다.
            if (totalFailures > 0)
            {
                Debug.Log($"[전체검증] 실패 {totalFailures}줄이 어디서 왔나 — " +
                          $"{string.Join(" · ", blame)} " +
                          $"(우리 것 {ownFailures} / 엔진 {engineFailures})");
            }

            Debug.Log($"[전체검증] {scope}검사 {results.Count}개 / 문제 있는 검사 {failedChecks}개 " +
                      $"(그중 판정 없음 {silent}개) / " +
                      $"실패 줄 {totalFailures}개 (우리 것 {ownFailures} / 엔진 {engineFailures}) / " +
                      $"판정 합계 {totalVerdicts}줄 / {totalSeconds:F1}초 / " +
                      $"{(failedChecks == 0 ? "전부 통과" : "확인 필요")} " +
                      "— 단, 균형(세 칸 비용·경계·폭풍 표)은 여기서 재지 않았다. " +
                      "그쪽은 Tools/Voyage/Run Balance Checks (느림) 이다");
        }
    }
}
