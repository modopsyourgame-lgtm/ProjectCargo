using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// <b>색만 바꿔 끼우는 메뉴</b>(<see cref="VoyagePalette.Apply"/>)를 누른 뒤에도
    /// 화면이 살아 있는지 잰다.
    ///
    /// ── 왜 있는가 (2026-09-07) ──────────────────────────────────
    ///
    /// LandHex 를 바꾸고 메뉴를 누르자 지도가 통째로 마젠타가 됐다.
    /// 그런데 <b>파일은 전부 맞았다</b> — 셰이더 GUID 도, 색도, 재질 GUID 도 바뀐 게 없었다.
    /// 깨진 것은 파일이 아니라 <b>열려 있던 씬이 잡고 있던 재질 객체</b>였다.
    /// <c>DeleteAsset</c> 이 그 객체를 파괴했고 <c>CreateAsset</c> 이 같은 자리에 새 객체를 만들었지만,
    /// 씬의 렌더러는 죽은 객체를 그대로 가리켰다. 씬을 다시 열면 낫는 병이라 파일만 봐서는 안 잡힌다.
    ///
    /// 그래서 이 검사는 파일이 아니라 <b>렌더러가 잡은 것</b>을 본다 (<c>SilentShapes</c> ⑤ ⓐ):
    /// 씬을 열어 렌더러가 잡은 재질 객체를 적어 두고, 메뉴를 <b>실제로 누른</b> 뒤,
    /// 같은 객체를 여전히 잡고 있는지 · 그 객체의 색이 새 색인지 · 빈 칸이 생겼는지를 센다.
    /// 파일 쪽(셰이더·색·GUID)도 보되, 그건 누르기 전과 뒤 두 번 본다.
    ///
    /// ── 시험색을 먼저 끼운다 (2026-09-07 둘째 구멍) ──────────────
    ///
    /// 처음 판은 "렌더러 색이 팔레트다"를 봤는데, 파일 색이 <b>이미</b> 팔레트였다.
    /// 그래서 색이 한 번도 안 흘러가도 통과였다 — 바뀌지 않은 값을 "바뀌었다"로 읽은 것이다.
    /// 지금은 팔레트에 없는 시험색을 먼저 끼워 렌더러가 그 색이 되는지 보고, 그다음 팔레트로 되돌린다.
    /// 두 번 다 바뀌어야 통과다. 직전 실행이 시험색 단계에서 죽어 파일이 이미 시험색이면
    /// 다른 시험색을 쓴다 — 안 그러면 아무것도 안 바뀌어도 맞는 말이 된다.
    ///
    /// 검토(2026-09-07)에서 둘이 더 나왔다. 재질별 칸 수를 찍기만 하고 판정하지 않아
    /// 한 재질이 씬에서 사라져도 나머지로 "N칸 중 N칸"이 됐고, "파일 색" 판정이
    /// <c>LoadAssetAtPath</c> 로 얻은 <b>메모리의 같은 객체</b>를 읽고 있었다 —
    /// 렌더러 판정과 독립된 증거가 아니었다. 지금은 재질마다 칸 수를 판정하고,
    /// 디스크 색은 .mat 글자(<c>_BaseColor</c> 줄)를 직접 읽는다.
    ///
    /// ── 적대적 검토가 잡은 것 (2026-09-07, 검증까지 전부) ──────────
    ///
    /// <b>시험색을 되돌리는 자리가 Apply 하나뿐이었다.</b> 시험색은 <c>Overwrite</c> 안에서
    /// <c>SaveAssets</c> 까지 하므로 <b>그 자리에서 디스크에 쓰인다</b>. 그런데 되돌리는 길이
    /// <see cref="VoyagePalette.Apply"/> 뿐이었고, Apply 는 컴파일 중이면
    /// <see cref="CompileGuard"/> 에 걸려 <b>아무것도 안 하고 돌아온다</b> —
    /// 그러면 커밋 대상인 <c>Sea·Land·LandEdge.mat</c> 셋에 #123456 이 남는다.
    /// 검사가 중간에 던져도 같다. try/finally 도 없었다.
    ///
    /// 지금은 셋을 고쳤다 — 이 메뉴도 <see cref="CompileGuard"/> 를 먼저 보고,
    /// 시험색을 끼운 뒤는 <c>try/finally</c> 안이며, <c>Restore</c> 가 Apply 를 안 거치고
    /// 팔레트 색을 직접 다시 써 넣는다.
    ///
    /// 나머지 검토 결과는 <see cref="CompilerWarningCheck"/> 주석에 있다.
    /// </summary>
    public static class MapPaletteCheck
    {
        private const string Tag = "팔레트";
        private const string ScenePath = "Assets/Scenes/Voyage.unity";
        private const string MaterialFolder = "Assets/Materials";
        private const string UnlitShader = "Universal Render Pipeline/Unlit";

        /// <summary>팔레트에 없는 색. 이 색이 렌더러에 닿으면 길이 열린 것이다.</summary>
        private const string ProbeHex = "#123456";

        /// <summary>파일이 이미 <see cref="ProbeHex"/> 면 이걸 쓴다. 바뀌는 것을 봐야 하니까.</summary>
        private const string SpareProbeHex = "#654321";

        private static readonly Regex BaseColourLine = new Regex(
            @"_BaseColor: \{r: ([0-9.eE+-]+), g: ([0-9.eE+-]+), b: ([0-9.eE+-]+)", RegexOptions.Compiled);

        private static readonly (string Name, string Hex)[] Palette =
        {
            ("Sea", VoyagePalette.SeaHex),
            ("Land", VoyagePalette.LandHex),
            ("LandEdge", VoyagePalette.LandEdgeHex),
        };

        /// <summary>렌더러의 한 칸이 누르기 전에 무엇을 잡고 있었는지.</summary>
        private struct Slot
        {
            public Renderer Renderer;
            public int Index;
            public int InstanceId;
            public string Name;
        }

        [MenuItem("Tools/Voyage/Run Map Palette Check")]
        public static void Run()
        {
            // 이 검사도 <b>쓰는 메뉴</b>다 — 시험색을 디스크에 남긴다.
            // 컴파일 중에 누르면 뒤이은 Apply 가 가드에 걸려 시험색이 그대로 남는다.
            if (CompileGuard.Busy("Run Map Palette Check"))
            {
                return;
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            // ── 누르기 전 ─────────────────────────────────────────
            // 색은 판정하지 않는다 — 상수를 바꾸고 아직 안 누른 상태는 결함이 아니라 "누르기 전"이다.
            CheckShaders("누르기 전");
            ReportColours("누르기 전");
            Dictionary<string, string> guidsBefore = Guids();

            List<Slot> slots = FindSlots();
            Verdict.Say(Tag, $"팔레트 재질을 잡은 렌더러 칸이 있다 — {slots.Count}칸 " +
                             $"({Count(slots, "Sea")} 바다 / {Count(slots, "Land")} 육지 / " +
                             $"{Count(slots, "LandEdge")} 해안선)",
                        slots.Count > 0);
            foreach ((string name, string _) in Palette)
            {
                int held = Count(slots, name);
                Verdict.Say(Tag, $"{name} 을 잡은 렌더러 칸이 있다 — {held}칸", held > 0,
                            "하나라도 0이면 그 재질의 살아 있는 길은 한 번도 안 재고 나머지 칸으로 넘어간다");
            }

            int emptyBefore = CountEmptySlots();
            Verdict.Say(Tag, $"갓 연 씬에 빈 재질 칸이 없다 — {emptyBefore}칸", emptyBefore == 0);

            // ── 시험색을 먼저 끼운다 — 색이 실제로 흘러가는지 ──────────────
            string probe = ProbeHex;
            foreach ((string name, string _) in Palette)
            {
                if (DiskHex(name) == ProbeHex.TrimStart('#'))
                {
                    probe = SpareProbeHex;
                    Debug.Log($"[{Tag}] {name}.mat 이 이미 시험색 {ProbeHex} 다 (직전 실행이 중간에 끊긴 흔적) — 대신 {SpareProbeHex} 를 쓴다");
                }
            }

            foreach ((string name, string _) in Palette)
            {
                VoyageAssetFactory.CreateUnlit(MaterialFolder, name, probe);
            }

            // <b>여기서부터는 무슨 일이 있어도 팔레트로 되돌린다.</b> 시험색은 이미 디스크에
            // 쓰였고(Overwrite 가 SaveAssets 까지 한다) 그 파일 셋은 커밋 대상이다.
            // 되돌리는 자리가 Apply 하나뿐이면, Apply 가 가드에 걸리거나 그 전에 무엇이든
            // 던지는 순간 #123456 이 작업본에 남는다 — 검토에서 잡힌 자리다.
            try
            {
                RunProbedPart(slots, probe, guidsBefore);
            }
            finally
            {
                Restore();
            }
        }

        /// <summary>시험색을 끼운 뒤의 몫. 던져도 <see cref="Restore"/> 가 뒤를 맡는다.</summary>
        private static void RunProbedPart(List<Slot> slots, string probe,
                                          Dictionary<string, string> guidsBefore)
        {
            int probed = CountHolding(slots, probe.TrimStart('#').ToUpperInvariant());
            Verdict.Say(Tag, $"시험색 {probe} 이 렌더러까지 갔다 — {slots.Count}칸 중 {probed}칸",
                        probed == slots.Count,
                        "파일 색이 이미 팔레트면 '새 색이다'는 아무것도 안 바뀌어도 맞는 말이 된다 — 그래서 먼저 다른 색을 끼운다");

            // ── 누른다 — 사용자가 한 그대로 ──────────────────────────
            VoyagePalette.Apply();

            // ── 누른 뒤: 파일이 아니라 렌더러가 잡은 것을 본다 ─────────────
            int emptyAfter = CountEmptySlots();
            Verdict.Say(Tag, $"메뉴 뒤 빈 재질 칸이 없다 — {emptyAfter}칸 (빈 칸은 화면에서 마젠타다)",
                        emptyAfter == 0,
                        "재질 애셋을 지우고 새로 만들면 열려 있던 씬의 렌더러는 죽은 객체를 가리킨다");

            int lost = 0;
            int recoloured = 0;
            foreach (Slot slot in slots)
            {
                Material[] now = slot.Renderer.sharedMaterials;
                Material held = slot.Index < now.Length ? now[slot.Index] : null;
                if (held == null || held.GetInstanceID() != slot.InstanceId)
                {
                    lost++;
                    continue;
                }

                if (Hex(held) == Expected(slot.Name))
                {
                    recoloured++;
                }
            }

            Verdict.Say(Tag, $"렌더러가 잡은 재질 객체가 누르기 전과 같은 것이다 — " +
                             $"{slots.Count}칸 중 바뀐 것 {lost}칸",
                        lost == 0,
                        "객체가 바뀌면 씬을 다시 열기 전까지 화면이 깨진다");
            Verdict.Say(Tag, $"살아 있는 렌더러의 색이 새 팔레트다 — {slots.Count}칸 중 {recoloured}칸",
                        recoloured == slots.Count,
                        "파일에 색이 적혀도 렌더러가 잡은 객체가 그 색이 아니면 화면은 옛 색이다");

            CheckShaders("누른 뒤");
            CheckColours("누른 뒤");
            CheckDiskColours("누른 뒤");

            Dictionary<string, string> guidsAfter = Guids();
            int guidChanged = 0;
            foreach ((string name, string _) in Palette)
            {
                if (guidsBefore[name] != guidsAfter[name])
                {
                    guidChanged++;
                }
            }

            Verdict.Say(Tag, $"재질 GUID 가 그대로다 — 셋 중 바뀐 것 {guidChanged}개 " +
                             "(씬은 GUID 로 재질을 가리킨다)",
                        guidChanged == 0);
        }

        /// <summary>
        /// 팔레트 색을 디스크에 다시 써 넣는다. <see cref="VoyagePalette.Apply"/> 를 안 거친다 —
        /// 그건 컴파일 중이면 아무것도 안 하고 돌아오는데, 여기서는 그러면 안 된다.
        /// </summary>
        private static void Restore()
        {
            foreach ((string name, string hex) in Palette)
            {
                if (DiskHex(name) != hex.TrimStart('#').ToUpperInvariant())
                {
                    VoyageAssetFactory.CreateUnlit(MaterialFolder, name, hex);
                    Debug.Log($"[{Tag}] {name}.mat 을 팔레트 {hex} 로 되돌렸다");
                }
            }
        }

        // ── 파일 쪽 ────────────────────────────────────────────────

        private static void CheckShaders(string phase)
        {
            foreach ((string name, string _) in Palette)
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialFolder}/{name}.mat");
                if (material == null)
                {
                    Verdict.Say(Tag, $"{phase} — {name}.mat 이 있다", false);
                    continue;
                }

                string shader = material.shader != null ? material.shader.name : "없음";
                Verdict.Say(Tag, $"{phase} — {name}.mat 셰이더가 Unlit 이다 — {shader}",
                            shader == UnlitShader);
            }
        }

        /// <summary>
        /// <c>LoadAssetAtPath</c> 가 돌려주는 것은 <b>메모리에 올라온 그 객체</b>다 — 렌더러가 잡은 것과 같다.
        /// 그러니 이 판정은 렌더러 판정과 같은 것을 두 번 읽는 셈이고, 디스크의 증거는 아니다.
        /// 디스크는 <see cref="CheckDiskColours"/> 가 글자로 읽는다.
        /// </summary>
        private static void CheckColours(string phase)
        {
            foreach ((string name, string _) in Palette)
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialFolder}/{name}.mat");
                string hex = material != null ? Hex(material) : "없음";
                Verdict.Say(Tag, $"{phase} — {name}.mat 객체 색이 팔레트다 — {hex} (목표 {Expected(name)})",
                            hex == Expected(name));
            }
        }

        /// <summary>.mat 파일의 <c>_BaseColor</c> 줄을 글자로 읽는다. SaveAssets 가 못 썼으면 여기서 갈린다.</summary>
        private static void CheckDiskColours(string phase)
        {
            foreach ((string name, string _) in Palette)
            {
                string hex = DiskHex(name);
                Verdict.Say(Tag, $"{phase} — {name}.mat 디스크 색이 팔레트다 — {hex} (목표 {Expected(name)})",
                            hex == Expected(name),
                            "메모리 객체가 아니라 파일 글자를 읽는다 — 저장이 안 됐으면 객체 색과 여기가 갈린다");
            }
        }

        private static string DiskHex(string name)
        {
            string path = $"{MaterialFolder}/{name}.mat";
            if (!File.Exists(path))
            {
                return "없음";
            }

            Match match = BaseColourLine.Match(File.ReadAllText(path));
            if (!match.Success)
            {
                return "없음";
            }

            var colour = new Color(
                float.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                float.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
                float.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture));
            return ColorUtility.ToHtmlStringRGB(colour).ToUpperInvariant();
        }

        /// <summary>누르기 전 파일 색. 상수와 다를 수 있고 그건 결함이 아니다 — 값만 남긴다.</summary>
        private static void ReportColours(string phase)
        {
            var parts = new List<string>();
            foreach ((string name, string _) in Palette)
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialFolder}/{name}.mat");
                parts.Add($"{name} {(material != null ? Hex(material) : "없음")} (상수 {Expected(name)})");
            }

            Debug.Log($"[{Tag}] {phase} 파일 색 — {string.Join(" / ", parts)}");
        }

        /// <summary>누르기 전에 적어 둔 칸들이 지금 어떤 색의 <b>같은 객체</b>를 잡고 있는가.</summary>
        private static int CountHolding(List<Slot> slots, string hex)
        {
            int n = 0;
            foreach (Slot slot in slots)
            {
                Material[] now = slot.Renderer.sharedMaterials;
                Material held = slot.Index < now.Length ? now[slot.Index] : null;
                if (held != null && held.GetInstanceID() == slot.InstanceId && Hex(held) == hex)
                {
                    n++;
                }
            }

            return n;
        }

        private static Dictionary<string, string> Guids()
        {
            var guids = new Dictionary<string, string>();
            foreach ((string name, string _) in Palette)
            {
                guids[name] = AssetDatabase.AssetPathToGUID($"{MaterialFolder}/{name}.mat");
            }

            return guids;
        }

        // ── 씬 쪽 ─────────────────────────────────────────────────

        private static List<Slot> FindSlots()
        {
            var slots = new List<Slot>();
            foreach (Renderer renderer in AllRenderers())
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material material = materials[i];
                    if (material == null)
                    {
                        continue;
                    }

                    string path = AssetDatabase.GetAssetPath(material);
                    foreach ((string name, string _) in Palette)
                    {
                        if (path == $"{MaterialFolder}/{name}.mat")
                        {
                            slots.Add(new Slot
                            {
                                Renderer = renderer,
                                Index = i,
                                InstanceId = material.GetInstanceID(),
                                Name = name,
                            });
                        }
                    }
                }
            }

            return slots;
        }

        private static int CountEmptySlots()
        {
            int empty = 0;
            foreach (Renderer renderer in AllRenderers())
            {
                foreach (Material material in renderer.sharedMaterials)
                {
                    if (material == null)
                    {
                        empty++;
                    }
                }
            }

            return empty;
        }

        private static Renderer[] AllRenderers() =>
            Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        private static int Count(List<Slot> slots, string name)
        {
            int n = 0;
            foreach (Slot slot in slots)
            {
                if (slot.Name == name)
                {
                    n++;
                }
            }

            return n;
        }

        private static string Hex(Material material) =>
            material.HasProperty("_BaseColor")
                ? ColorUtility.ToHtmlStringRGB(material.GetColor("_BaseColor")).ToUpperInvariant()
                : "없음";

        private static string Expected(string name)
        {
            foreach ((string n, string hex) in Palette)
            {
                if (n == name)
                {
                    return hex.TrimStart('#').ToUpperInvariant();
                }
            }

            return "?";
        }
    }
}
