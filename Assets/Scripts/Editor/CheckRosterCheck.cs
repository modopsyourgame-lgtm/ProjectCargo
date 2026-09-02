using System;
using System.Collections.Generic;
using System.Reflection;
using ProjectCargo.Combat;
using UnityEditor;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 아무도 안 돌리는 검사가 있는지 본다. 검사가 아니라 **검사 명단**을 보는 검사다.
    ///
    /// 판정 0줄과 같은 계열의 구멍이다. 판정 0줄은 "검사가 대상에 안 닿았다"이고,
    /// 이건 "검사가 아예 안 돈다"이다. 둘 다 화면에서는 통과와 구별되지 않는다.
    ///
    /// 실제로 재생 전용 검사 일곱 중 여섯이 환경변수를 사람이 손으로 켜야만 도는 상태였고,
    /// 그중 ContractChainCheck는 깨진 채로 잠들어 있었다. 배치 검사 중에도 목록에 없는 것이
    /// 하나 있었는데, 그건 돌리면 무조건 실패하는 낡은 기준을 들고 있었다.
    ///
    /// 두 가지를 센다.
    ///   표시 없음 — 목록에도 없고 어떤 표시도 없는 것. 새 검사를 만들고 목록에 안 넣으면 여기 걸린다.
    ///   진입점 없음 — 재생 전용이라고 표시만 하고 켜 줄 사람이 없는 것. **이쪽이 핵심이다.**
    ///                 표시는 면제가 아니다. 표시해 두고 아무도 안 부르면 잠든 것과 같다.
    /// </summary>
    [NotACheck("검사 명단을 보는 검사라 목록에 자기를 넣으면 자기를 세게 된다. RunAllChecks가 따로 부른다")]
    public static class CheckRosterCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "검사명단";

        /// <summary>검사로 볼 메뉴 경로 앞머리. 이 프로젝트의 관례다.</summary>
        private const string RunMenuPrefix = "Tools/Voyage/Run ";

        private static int failures;

        [MenuItem("Tools/Voyage/Run Check Roster Check")]
        public static void Run()
        {
            failures = 0;

            var listed = new HashSet<Type>();
            listed.UnionWith(RunAllChecks.ListedTypes);
            listed.UnionWith(BalanceChecks.ListedTypes);

            var launched = new HashSet<string>();
            var playChecks = new List<(Type Type, string Flag, bool WindowOnly)>();
            var unmarked = new List<Type>();
            var tools = new List<(Type Type, string Why)>();

            foreach (Type type in AllTypes())
            {
                var notACheck = type.GetCustomAttribute<NotACheckAttribute>();
                if (notACheck != null)
                {
                    tools.Add((type, notACheck.Why));
                }

                // 진입점 하나가 검사 여럿을 켤 수 있으므로 표시가 여러 개 붙는다.
                // GetCustomAttribute<T>() 단수형은 그때 AmbiguousMatchException으로 터진다 —
                // 명단을 세는 검사가 명단이 커졌다는 이유로 죽는 셈이라, 복수형으로 훑는다.
                bool isLauncher = false;
                foreach (LaunchesPlayModeCheckAttribute launcher in
                         type.GetCustomAttributes<LaunchesPlayModeCheckAttribute>())
                {
                    launched.Add(launcher.Flag);
                    isLauncher = true;
                }

                var play = type.GetCustomAttribute<PlayModeCheckAttribute>();
                if (play != null)
                {
                    playChecks.Add((type, play.Flag, play.WindowOnly));
                    continue;
                }

                // 진입점은 검사가 아니다. 자기가 켜는 검사가 명단에 이미 들어 있고,
                // 진입점을 또 세면 같은 것을 두 번 세는 셈이 된다.
                if (notACheck != null || isLauncher || listed.Contains(type))
                {
                    continue;
                }

                if (LooksLikeCheck(type))
                {
                    unmarked.Add(type);
                }
            }

            int windowOnly = playChecks.FindAll(p => p.WindowOnly).Count;
            Debug.Log($"[검사명단] 목록에 든 검사 {listed.Count}개 / " +
                      $"재생 전용 {playChecks.Count}개 (배치에서 도는 것 {playChecks.Count - windowOnly}개 / " +
                      $"창 전용 {windowOnly}개) / 검사 아님 표시 {tools.Count}개");

            foreach ((Type type, string why) in tools)
            {
                Debug.Log($"[검사명단] 검사 아님 — {type.Name} ({why})");
            }

            // ── 표시 없음 ───────────────────────────────────────────────
            foreach (Type type in unmarked)
            {
                Debug.Log($"[검사명단] 표시 없음 — {type.Name} 은 어느 목록에도 없고 표시도 없다");
            }

            Report($"어느 목록에도 없는 검사가 없다 — {unmarked.Count}개 " +
                   $"[{string.Join(", ", unmarked.ConvertAll(t => t.Name))}]",
                   unmarked.Count == 0);

            // ── 진입점 없음 ─────────────────────────────────────────────
            //
            // 표시는 면제가 아니다. 재생 전용이라고 적어 두고 켜 줄 사람이 없으면 잠든 것이다.
            var asleep = new List<string>();
            foreach ((Type type, string flag, bool onlyInWindow) in playChecks)
            {
                bool hasLauncher = launched.Contains(flag);

                // 창 전용은 진입점이 있어도 배치에서는 건너뛴다. 그래서 진입점만으로는
                // "돌고 있다"가 안 된다 — 도장 상태까지 봐야 한다.
                string stamp = onlyInWindow ? $" / {StampState(type)}" : string.Empty;

                Debug.Log($"[검사명단] 재생 전용 — {type.Name} ({flag}) / " +
                          $"{(onlyInWindow ? "창 전용" : "배치 가능")} / " +
                          $"진입점 {(hasLauncher ? "있음" : "없음")}{stamp}");

                if (!hasLauncher)
                {
                    asleep.Add(type.Name);
                }
            }

            Report($"재생 전용 검사에 진입점이 다 있다 — 없는 것 {asleep.Count}개 " +
                   $"[{string.Join(", ", asleep)}]", asleep.Count == 0);

            // 짝 없는 진입점도 본다. 검사를 지웠는데 진입점만 남으면 아무 일도 안 하고 통과한다.
            var orphans = new List<string>();
            foreach (string flag in launched)
            {
                bool used = playChecks.Exists(p => p.Flag == flag);
                if (!used)
                {
                    orphans.Add(flag);
                }
            }

            Report($"짝 없는 진입점이 없다 — {orphans.Count}개 [{string.Join(", ", orphans)}]",
                   orphans.Count == 0);

            Debug.Log($"[검사명단] 끝 — 실패 {failures}건");
        }

        /// <summary>
        /// 창 전용 검사의 도장 상태를 한 마디로. 판정은 PlayCheckStampCheck가 낸다 —
        /// 여기서는 명단을 읽는 사람이 같은 자리에서 보게만 한다.
        /// </summary>
        private static string StampState(Type type)
        {
            foreach ((Type listed, string[] files) in PlayCheckStampCheck.Registry)
            {
                if (listed != type)
                {
                    continue;
                }

                return PlayCheckStamp.Matches(type.Name, files, out string detail)
                    ? $"도장 최신 ({PlayCheckStamp.Notes(type.Name)})"
                    : $"도장 낡음 — {detail}";
            }

            return "도장 명단에 없다";
        }

        /// <summary>
        /// 메뉴에서 "Tools/Voyage/Run ..."으로 부를 수 있으면 검사로 본다.
        /// 이 프로젝트의 관례이고, 그래서 새 검사를 만들면 자동으로 명단에 든다.
        /// </summary>
        private static bool LooksLikeCheck(Type type)
        {
            foreach (MethodInfo method in
                     type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                foreach (MenuItem menu in method.GetCustomAttributes<MenuItem>())
                {
                    if (menu.menuItem != null && menu.menuItem.StartsWith(RunMenuPrefix, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static IEnumerable<Type> AllTypes()
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = assembly.GetName().Name;

                // 이 프로젝트가 쓴 코드만 본다. 유니티와 패키지까지 훑을 이유가 없다.
                if (name != "Assembly-CSharp" && name != "Assembly-CSharp-Editor")
                {
                    continue;
                }

                foreach (Type type in assembly.GetTypes())
                {
                    yield return type;
                }
            }
        }

        private static void Report(string message, bool passed)
        {
            if (!passed)
            {
                failures++;
            }

            Verdict.Say(Tag, message, passed);
        }
    }
}
