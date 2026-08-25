using System.Collections.Generic;
using ProjectCargo.Combat;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 화면에 쓰는 글자가 실제로 그려지는지 본다.
    ///
    /// 없는 글자를 쓰면 네모 두부(□)가 그려진다. 코드에는 아무 이상이 없고 로그도 조용해서,
    /// 사람이 화면을 볼 때까지 아무도 모른다 — 실제로 선택 표식 ▸가 그렇게 두부로 떴다.
    ///
    /// 글꼴 자산에 물어보는 것(HasCharacter)만으로는 답이 안 나온다. 동적 글꼴은 그리는
    /// 순간에 OS 글꼴까지 뒤져서 채우기 때문에, HasCharacter가 "없음"이라고 한 ↑↓가
    /// 화면에는 멀쩡히 뜬다. 그래서 여기서는 <b>실제로 글자를 앉혀 보고</b> 결과를 읽는다.
    /// </summary>
    [NotACheck("판정을 내지 않는다. 어떤 글자가 실제로 그려지는지 표로 내는 도구다")]
    public static class GlyphProbe
    {
        private static readonly (string Name, char Glyph)[] Candidates =
        {
            ("▸ 작은 채운 삼각", '▸'),
            ("▶ 채운 삼각", '▶'),
            ("▷ 빈 삼각", '▷'),
            ("► 채운 삼각(둥근)", '►'),
            ("● 채운 원", '●'),
            ("○ 빈 원", '○'),
            ("◆ 마름모", '◆'),
            ("■ 채운 네모", '■'),
            ("★ 별", '★'),
            ("→ 오른쪽 화살표", '→'),
            ("↑ 위 화살표", '↑'),
            ("↓ 아래 화살표", '↓'),
            ("· 가운뎃점", '·'),
            ("» 겹화살괄호", '»'),
            ("> 부등호", '>'),
        };

        [MenuItem("Tools/Voyage/Probe Font Glyphs")]
        public static void Run()
        {
            TMP_FontAsset font = FindFont("NanumGothic");
            if (font == null)
            {
                Debug.LogError("[글자] NanumGothic SDF를 찾지 못했다");
                return;
            }

            // 그리는 동안 TMP가 남기는 "없는 글자" 경고를 잡는다. 그게 두부의 정체다.
            var missing = new HashSet<char>();
            void Catch(string message, string stack, LogType type)
            {
                if (type != LogType.Warning || !message.Contains("was not found"))
                {
                    return;
                }

                foreach ((string _, char glyph) in Candidates)
                {
                    if (message.Contains($"\\u{(int)glyph:X4}") || message.Contains($"{(int)glyph}"))
                    {
                        missing.Add(glyph);
                    }
                }
            }

            var host = new GameObject("Glyph Probe");
            try
            {
                TextMeshPro text = host.AddComponent<TextMeshPro>();
                text.font = font;
                text.fontSize = 24f;

                Application.logMessageReceived += Catch;
                foreach ((string _, char glyph) in Candidates)
                {
                    text.text = glyph.ToString();
                    text.ForceMeshUpdate();
                }

                Application.logMessageReceived -= Catch;

                Debug.Log($"[글자] {font.name} ({font.atlasPopulationMode}) — " +
                          $"후보 {Candidates.Length}개 중 못 그린 것 {missing.Count}개");

                foreach ((string name, char glyph) in Candidates)
                {
                    bool asset = font.HasCharacter(glyph, searchFallbacks: true);
                    bool drawn = !missing.Contains(glyph);
                    Debug.Log($"[글자]   U+{(int)glyph:X4} {name} — " +
                              $"실제로 그려짐 {(drawn ? "예" : "아니오")} " +
                              $"(글꼴 자산에 있음 {(asset ? "예" : "아니오")})");
                }
            }
            finally
            {
                Application.logMessageReceived -= Catch;
                Object.DestroyImmediate(host);
            }
        }

        private static TMP_FontAsset FindFont(string namePart)
        {
            foreach (string guid in AssetDatabase.FindAssets("t:TMP_FontAsset"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
                if (font != null && font.name.Contains(namePart))
                {
                    return font;
                }
            }

            return null;
        }
    }
}
