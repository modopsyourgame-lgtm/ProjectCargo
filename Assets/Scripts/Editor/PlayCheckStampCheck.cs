using System;
using System.Collections.Generic;
using System.Reflection;
using ProjectCargo.Combat;
using UnityEditor;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 창 전용 검사를 언제 재 봤는지 본다. 균형 도장과 같은 방식이다.
    ///
    /// 배치에서는 Input System이 재생용 이벤트를 처리하지 않아 가상 키·클릭이 게임 코드에
    /// 닿지 않는다. 그래서 그런 검사는 배치에서 건너뛴다 — 거짓 실패를 쌓지 않으려는 것이다.
    ///
    /// 그런데 건너뛰기만 하면 아무도 창에서 안 돌리는 순간 다시 잠든다. 진입점 없이 여섯이
    /// 잠들어 있던 그 병이고, 이번에 그걸 고쳤는데 다른 모양으로 되돌아가는 셈이다.
    ///
    /// 도장이 그걸 막는다. 창에서 돌면 그 검사가 닿는 파일들의 해시가 찍히고, 여기서 대조한다.
    /// 도장이 없거나 그 파일이 도장 이후에 바뀌었으면 실패다 — 어느 파일인지 이름까지 댄다.
    /// </summary>
    public static class PlayCheckStampCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "창검사도장";

        /// <summary>
        /// 창 전용 검사와 그것이 닿는 파일들.
        ///
        /// 창 전용이라는 사실은 검사 쪽 표시가, 닿는 파일은 검사 쪽 목록이 든다.
        /// 여기는 그 둘을 이어 주기만 한다 — 그리고 표시와 이 명단이 어긋나지 않는지 본다.
        /// </summary>
        public static readonly (Type Type, string[] Files)[] Registry =
        {
            (typeof(ContractChainCheck), ContractChainCheck.WatchedFiles),
            (typeof(StormRouteEditCheck), StormRouteEditCheck.WatchedFiles),
            (typeof(SeaCoastlineLiveRunner), SeaCoastlineLiveRunner.WatchedFiles),
        };

        private static int failures;

        [MenuItem("Tools/Voyage/Run Play Check Stamp Check")]
        public static void Run()
        {
            failures = 0;

            CheckRegistryMatchesMarks();

            foreach ((Type type, string[] files) in Registry)
            {
                Debug.Log($"[창검사도장] {type.Name} — 닿는 파일 {files.Length}개 / " +
                          $"{PlayCheckStamp.Notes(type.Name)}");

                bool fresh = PlayCheckStamp.Matches(type.Name, files, out string detail);
                Report($"{type.Name} — 지금 코드로 창에서 돌려 봤다" +
                       (fresh ? string.Empty : $" ({detail})"), fresh);

                int stamped = PlayCheckStamp.StampedFailures(type.Name);
                Report($"{type.Name} — 그때 실패가 없었다 — " +
                       (stamped < 0 ? "도장이 없어 알 수 없다" : $"실패 {stamped}건"),
                       stamped == 0);
            }

            Debug.Log($"[창검사도장] 끝 — 실패 {failures}건");
        }

        /// <summary>
        /// 표시와 명단이 어긋나지 않는지.
        ///
        /// windowOnly로 표시했는데 여기 없으면 그 검사는 배치에서 건너뛰기만 하고 도장이
        /// 없어서 조용히 잠든다 — 정확히 막으려던 상태다. 반대로 여기 있는데 표시가 없으면
        /// 배치에서 그대로 돌아 거짓 실패를 쌓는다.
        /// </summary>
        private static void CheckRegistryMatchesMarks()
        {
            var marked = new List<Type>();
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = assembly.GetName().Name;
                if (name != "Assembly-CSharp" && name != "Assembly-CSharp-Editor")
                {
                    continue;
                }

                foreach (Type type in assembly.GetTypes())
                {
                    var play = type.GetCustomAttribute<PlayModeCheckAttribute>();
                    if (play != null && play.WindowOnly)
                    {
                        marked.Add(type);
                    }
                }
            }

            var listed = new List<Type>();
            foreach ((Type type, string[] _) in Registry)
            {
                listed.Add(type);
            }

            var missing = marked.FindAll(t => !listed.Contains(t));
            var extra = listed.FindAll(t => !marked.Contains(t));

            Report($"창 전용 표시가 붙은 검사는 전부 도장 명단에 있다 — 빠진 것 {missing.Count}개 " +
                   $"[{string.Join(", ", missing.ConvertAll(t => t.Name))}]", missing.Count == 0);
            Report($"도장 명단에 표시 없는 검사가 없다 — {extra.Count}개 " +
                   $"[{string.Join(", ", extra.ConvertAll(t => t.Name))}]", extra.Count == 0);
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
