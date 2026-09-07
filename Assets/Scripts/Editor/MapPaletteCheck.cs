using System.Collections.Generic;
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
    /// </summary>
    public static class MapPaletteCheck
    {
        private const string Tag = "팔레트";
        private const string ScenePath = "Assets/Scenes/Voyage.unity";
        private const string MaterialFolder = "Assets/Materials";
        private const string UnlitShader = "Universal Render Pipeline/Unlit";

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
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            // ── 누르기 전 ─────────────────────────────────────────
            CheckFiles("누르기 전");
            Dictionary<string, string> guidsBefore = Guids();

            List<Slot> slots = FindSlots();
            Verdict.Say(Tag, $"팔레트 재질을 잡은 렌더러 칸이 있다 — {slots.Count}칸 " +
                             $"({Count(slots, "Sea")} 바다 / {Count(slots, "Land")} 육지 / " +
                             $"{Count(slots, "LandEdge")} 해안선)",
                        slots.Count > 0);

            int emptyBefore = CountEmptySlots();
            Verdict.Say(Tag, $"갓 연 씬에 빈 재질 칸이 없다 — {emptyBefore}칸", emptyBefore == 0);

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

            CheckFiles("누른 뒤");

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

        // ── 파일 쪽 ────────────────────────────────────────────────

        private static void CheckFiles(string phase)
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
                Verdict.Say(Tag, $"{phase} — {name}.mat 색이 팔레트다 — {Hex(material)} (목표 {Expected(name)})",
                            Hex(material) == Expected(name));
            }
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
