using System;
using System.Collections.Generic;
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
        private static readonly (string Name, Action Run)[] Checks =
        {
            ("ContractCheck", ContractCheck.Run),
            ("StormZoneCheck", StormZoneCheck.Run),
            ("StormTriggerCheck", StormTriggerCheck.Run),
            ("EncounterSkipCheck", EncounterSkipCheck.Run),
            ("SeaHudCheck", SeaHudCheck.Run),
            ("SceneReferenceCheck", SceneReferenceCheck.Run),
            ("BoardingCheck", BoardingCheck.Run),
            ("HullCheck", HullCheck.Run),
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
            ("PlayCheckStampCheck", PlayCheckStampCheck.Run),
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

        private static int failureLines;

        /// <summary>
        /// 판정 줄 수. "통과" 또는 "실패"가 적힌 줄을 센다.
        ///
        /// 검사가 몇 개를 봤는지가 여기 남는다. 0이면 검사가 대상에 닿지 않은 것이다 —
        /// 실제로 인자가 안 넘어가 Unity가 아무것도 안 하고 종료 0을 낸 적이 있고,
        /// 그때 22개가 7초 만에 "전부 통과"로 보였다. 통과는 결과가 아니라 주장이라,
        /// 그 주장이 대상에 닿았다는 증거가 함께 있어야 한다.
        /// </summary>
        private static int verdictLines;

        [MenuItem("Tools/Voyage/Run All Checks")]
        public static void Run()
        {
            var results = new List<(string Name, int Failures, int Verdicts, double Seconds, string Error)>();

            Application.logMessageReceived += Count;

            try
            {
                foreach ((string name, Action run) in Checks)
                {
                    int failuresBefore = failureLines;
                    int verdictsBefore = verdictLines;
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

                    results.Add((name, failureLines - failuresBefore, verdictLines - verdictsBefore,
                                 clock.Elapsed.TotalSeconds, error));
                }

                // 검사 명단도 검사 하나로 센다. 아무도 안 돌리는 검사가 있으면 여기서 걸린다 —
                // 목록에 자기를 넣으면 자기를 세게 되므로 밖에서 부른다.
                //
                // 판정 세는 구독이 살아 있는 동안 불러야 한다. finally 뒤로 빼 두었더니
                // 판정 두 줄을 찍고도 "판정 없음 — 대상에 닿지 않았다"로 세어졌다.
                results.Add(RosterResult());
            }
            finally
            {
                Application.logMessageReceived -= Count;
            }

            // 도장 판정을 요약 **앞에** 둔다. 뒤에 두면 "전부 통과"가 먼저 눈에 들어오고,
            // 그 아래 줄의 실패는 안 읽힌다 — 가른 검사에서 가장 위험한 오해가 그것이다.
            results.Add(BalanceStampResult());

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

            if (condition.Contains("통과") || condition.Contains("실패"))
            {
                verdictLines++;
            }

            if (condition.Contains("실패") && !condition.Contains("실패 0건"))
            {
                failureLines++;
            }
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

                Debug.Log($"[전체검증]   {name,-24} {verdict,-32} " +
                          $"판정 {verdicts,3}줄 / {seconds,6:F1}초");
            }

            // "전부 통과"라는 말 옆에 균형을 안 봤다는 사실을 붙여 둔다.
            // 이 줄만 읽고 균형까지 봤다고 오해할 여지를 남기지 않는다.
            Debug.Log($"[전체검증] 검사 {results.Count}개 / 문제 있는 검사 {failedChecks}개 " +
                      $"(그중 판정 없음 {silent}개) / 실패 줄 {totalFailures}개 / " +
                      $"판정 합계 {totalVerdicts}줄 / {totalSeconds:F1}초 / " +
                      $"{(failedChecks == 0 ? "전부 통과" : "확인 필요")} " +
                      "— 단, 균형(세 칸 비용·경계·폭풍 표)은 여기서 재지 않았다. " +
                      "그쪽은 Tools/Voyage/Run Balance Checks (느림) 이다");
        }
    }
}
