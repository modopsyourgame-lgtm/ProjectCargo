using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// <b>측정이 깔고 있는 전제를 런타임도 아는가.</b>
    ///
    /// ── 왜 이 검사가 있는가 ─────────────────────────────────────────
    ///
    /// 익스플로잇 ③(육지 관통, 2026-09-02)은 <b>검사가 못 잡았다.</b> 우연히 눈으로 봐서
    /// 나왔다. 균형은 전부 "배가 육지를 못 지난다"를 깔고 잰 값이었는데,
    /// <b>런타임 코드 어디에도 육지를 보는 자리가 없었다.</b> 배는 반도를 그냥 지났다.
    ///
    /// 열한 자리의 검사가 전부 통과하고 있었다. 검사끼리는 서로 맞았기 때문이다 —
    /// 아무도 <b>런타임과 검사가 같은 세계를 보는지</b>를 안 묻고 있었다.
    /// 그 물음을 판정으로 만든 것이 여기다.
    ///
    /// ── 어떻게 묻는가 ───────────────────────────────────────────────
    ///
    /// 균형 값을 <b>내는</b> 코드(<see cref="MeasuringFiles"/>)가 읽는 런타임 타입을 모은다.
    /// 그 타입들이 곧 값이 깔고 있는 전제다. 각각에 대해 묻는다 —
    /// <b>런타임(비-Editor) 코드도 이 타입을 읽는가?</b>
    /// 안 읽으면 잰 값은 플레이어가 사는 세계의 값이 아니다.
    ///
    /// ── 이 규칙이 진짜 무는지 확인했다 ──────────────────────────────
    ///
    /// <b>옛 커밋에 대고.</b> ③이 살아 있던 8f639c6 의 소스로 같은 규칙을 돌려 봤다.
    /// 후보 22개 중 <b>딱 하나</b>가 걸렸다:
    /// <code>LandMass  LandMass.cs  런타임 0   ← 런타임이 모른다</code>
    /// 지금(고친 뒤)은 후보 18개에 걸리는 것이 없다. 잡아야 할 것만 잡았다.
    ///
    /// <b>이 검사 자체가 무는지도.</b> <see cref="MeasuringFiles"/>에 SceneDefaultsCheck 를
    /// 잠깐 더해 돌렸더니 이렇게 나왔다 — 통과로 넘어가지 않았다:
    /// <code>SceneOverridesAttribute — 측정은 이걸 깔고 재는데 런타임은 모른다 / 실패
    /// 전제 20개를 런타임도 안다 — 모르는 것 1개 / 실패</code>
    /// 되돌려 놓았다.
    ///
    /// ── 왜 "검사만 아는 타입" 전부가 아닌가 ─────────────────────────
    ///
    /// 처음에는 일반형으로 세웠다 — 검사 코드는 쓰는데 런타임 코드는 안 쓰는 타입 전부.
    /// <b>31개가 걸려 쓸 수 없었다.</b> HullIndicator·StormIndicator 같은 표시용 부품은
    /// 씬에 붙어 Unity가 부르므로 코드에서 아무도 안 부르는 게 정상이다.
    ///
    /// 측정 코드로 좁히면 잡음이 사라진다. 측정이 읽는 타입만이 <b>값의 전제</b>이고,
    /// 그것만이 "런타임도 알아야 한다"가 참인 자리다.
    ///
    /// ── 글자를 세는 검사라는 것 ─────────────────────────────────────
    ///
    /// <b>이건 소스를 훑는 검사다.</b> "이름이 나온다"를 재지 "코드가 돈다"를 재지 않는다.
    /// 런타임이 타입을 들고만 있고 안 쓰면 여기서는 통과한다.
    /// 그 자리는 행동으로 물어야 하고, 육지는 실제로 그렇게 물고 있다
    /// (<c>LandCheck.CheckEveryWayShipMoves</c> — 배를 움직이는 <b>모든 방식</b>으로
    /// 육지에 처박아 보고 막히는지 잰다).
    ///
    /// 그러니 여기서 걸리면 "행동 판정이 아예 없다"는 뜻이고,
    /// 여기서 통과한다고 행동 판정이 있다는 뜻은 아니다. 그 둘은 다른 물음이다.
    /// </summary>
    public static class WorldRuleCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "세계규칙";

        private const string ScriptRoot = "Assets/Scripts";
        private const string EditorFolder = "Assets/Scripts/Editor";

        /// <summary>
        /// 균형 값을 <b>내는</b> 코드. 여기가 읽는 것이 곧 값의 전제다.
        ///
        /// <b>목록으로 두는 이유.</b> "SailableRoute 를 쓰는 검사 파일 전부"로 자동으로
        /// 잡아 봤더니 VoyageSceneBuilder·SceneDefaultsCheck 까지 딸려 와
        /// RouteRenderer·MinimapShipMarker·ShipHudGate 같은 표시용 부품 4개가 헛걸렸다.
        /// 값을 내는 자리는 좁고, 좁게 두어야 잡음이 없다.
        ///
        /// 새로 균형 값을 내는 파일을 만들면 여기 더할 것. 안 더하면 그 파일이 깔고 있는
        /// 전제는 아무도 안 묻는다 — 그게 ③이 났던 자리다.
        /// 목록이 비거나 낡는 것은 아래 <see cref="RequiredRules"/>가 잡는다.
        /// </summary>
        private static readonly string[] MeasuringFiles =
        {
            "Assets/Scripts/Editor/SailableRoute.cs",
            "Assets/Scripts/Editor/RouteOptimizer.cs",
            "Assets/Scripts/Editor/BalanceChecks.cs",
            "Assets/Scripts/Editor/BalanceLeverSweep.cs",
            "Assets/Scripts/Editor/StormBalanceCheck.cs",
        };

        /// <summary>
        /// 후보에 반드시 들어 있어야 할 세계 규칙.
        ///
        /// <b>목록이 조용히 비는 것을 막는다.</b> 측정 파일 하나를 지우거나 이름을 바꾸면
        /// 후보가 줄어들고, 그러면 "런타임이 모르는 것 0개"가 <b>아무것도 안 봐서</b> 나온다.
        /// 통과는 결과가 아니라 주장이라, 그 주장이 대상에 닿았다는 증거가 함께 있어야 한다.
        /// </summary>
        private static readonly string[] RequiredRules =
        {
            "LandMass", "DangerZone", "StormZone", "ContractBaseline",
        };

        private static readonly Regex Declaration = new Regex(
            @"\b(?:public|internal)\s+(?:sealed\s+|abstract\s+|static\s+|partial\s+)*" +
            @"(?:class|struct|enum|interface)\s+(\w+)");

        [MenuItem("Tools/Voyage/Run World Rule Check")]
        public static void Run()
        {
            var runtime = new Dictionary<string, string>();
            var home = new Dictionary<string, string>();

            foreach (string path in Directory.GetFiles(ScriptRoot, "*.cs", SearchOption.AllDirectories))
            {
                string tidy = path.Replace('\\', '/');
                if (tidy.StartsWith(EditorFolder))
                {
                    continue;
                }

                string text = File.ReadAllText(tidy);
                runtime[tidy] = text;

                foreach (Match match in Declaration.Matches(text))
                {
                    string name = match.Groups[1].Value;
                    if (!home.ContainsKey(name))
                    {
                        home[name] = tidy;
                    }
                }
            }

            var measured = new System.Text.StringBuilder();
            int missing = 0;
            foreach (string file in MeasuringFiles)
            {
                if (File.Exists(file))
                {
                    measured.Append(File.ReadAllText(file));
                }
                else
                {
                    missing++;
                    Verdict.Say(Tag, $"측정 코드 {file} 가 있다", false,
                                "없으면 그 파일이 깔던 전제를 아무도 안 묻게 된다");
                }
            }

            Verdict.Say(Tag, $"측정 코드 {MeasuringFiles.Length}개를 다 읽었다 — 못 읽은 것 {missing}개",
                        missing == 0);

            string blob = measured.ToString();
            Debug.Log($"[{Tag}] 런타임 타입 {home.Count}개 / 런타임 파일 {runtime.Count}개를 훑었다");

            // 측정이 읽는 타입만 후보다. 그것이 값의 전제다.
            var candidates = new List<string>();
            foreach (KeyValuePair<string, string> pair in home)
            {
                if (Regex.IsMatch(blob, $@"\b{Regex.Escape(pair.Key)}\b"))
                {
                    candidates.Add(pair.Key);
                }
            }

            candidates.Sort(System.StringComparer.Ordinal);

            foreach (string rule in RequiredRules)
            {
                Verdict.Say(Tag, $"{rule} 가 후보에 들어 있다", candidates.Contains(rule),
                            "안 들어 있으면 훑기가 세계에 안 닿은 것이다");
            }

            int unknown = 0;
            foreach (string name in candidates)
            {
                var word = new Regex($@"\b{Regex.Escape(name)}\b");
                int refs = 0;
                foreach (KeyValuePair<string, string> file in runtime)
                {
                    if (file.Key != home[name])
                    {
                        refs += word.Matches(file.Value).Count;
                    }
                }

                if (refs > 0)
                {
                    Debug.Log($"[{Tag}] {name,-20} {home[name],-40} 런타임 참조 {refs,3}");
                    continue;
                }

                unknown++;
                Verdict.Say(Tag,
                    $"{name} — 측정은 이걸 깔고 재는데 런타임은 모른다 " +
                    $"({home[name]} 밖에서 아무도 안 읽는다)",
                    false,
                    "잰 값이 플레이어가 사는 세계의 값이 아니다. ③ 육지 관통이 이 모양이었다");
            }

            Verdict.Say(Tag,
                $"측정이 깔고 있는 전제 {candidates.Count}개를 런타임도 안다 — 모르는 것 {unknown}개",
                unknown == 0);
        }
    }
}
