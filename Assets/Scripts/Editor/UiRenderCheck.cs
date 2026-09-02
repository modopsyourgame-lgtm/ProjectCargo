using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 화면이 <b>적힌 대로 그려지는지</b> 본다. 보기 좋은지가 아니라, 코드가 말한 것과
    /// 실제로 그려진 것이 같은지다.
    ///
    /// 항구 화면을 만들면서 다섯 가지가 나왔는데 넷이 검사가 전부 통과하는 상태에서
    /// 화면에만 있었다. 값도 로직도 멀쩡하고 로그도 조용해서, 사람이 볼 때까지 아무도 몰랐다.
    /// 그중 기계가 볼 수 있는 것을 여기 내린다.
    ///
    ///   면적 — 그리는 사각형의 폭이나 높이가 0 이하인가.
    ///          구분선을 404 기준으로 놓았는데 부모가 400이라 높이가 -3이 되어, 코드는 있는데
    ///          화면에는 아무것도 안 나왔다. 안 그려진 것과 안 만든 것이 구별되지 않는다.
    ///
    ///   글자 — 화면에 쓰는 문자가 글꼴에 있는가.
    ///          선택 표식으로 쓴 ▸(U+25B8)가 NanumGothic에 없어 네모 두부로 떴다.
    ///          TMP는 경고 한 줄만 남기고 대체 문자를 그린다.
    ///
    ///   합성 — 반투명한 <b>면</b>이 무엇 위에서 섞이는가. 글자는 보지 않는다 —
    ///          글자가 패널 위에 앉는 것은 정상이고, 그걸 세면 검사가 옳은 것을 틀렸다고 한다.
    ///          패널 배경(#0E2A47 92%)이 바다가 아니라 그 아래 깔린 주황 테두리 위에서 섞였다.
    ///          Linear 색공간이라 8%가 8%로 안 끝나서, 남색 자리가 회갈색으로 그려졌다.
    ///
    /// 보기 좋은가, 답답한가, 색이 마음에 드는가는 여기서 보지 않는다. 그건 사람 몫이다.
    /// </summary>
    public static class UiRenderCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "화면그리기";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>겹침으로 칠 최소 넓이 비율. 모서리가 1px 스치는 것까지 세지 않는다.</summary>
        private const float OverlapShare = 0.5f;

        private static int failures;

        /// <summary>
        /// 실제로 몇 개를 봤는지. 셋 중 하나라도 0이면 이 검사는 아무것도 확인하지 않은 것이다.
        ///
        /// 화면 글자는 패널을 띄워야 채워지고, 반투명 요소는 그 패널이 있어야 나온다.
        /// 그 순서가 코드 어딘가에서 바뀌면 검사는 조용히 빈 통과가 된다 — 판정 0줄과 같은 계열인데,
        /// 판정 줄은 멀쩡히 세 줄이 나와서 그쪽 그물에는 안 걸린다. 그래서 여기서 따로 센다.
        /// </summary>
        private static int seenRects;
        private static int seenChars;
        private static int seenTranslucent;

        [MenuItem("Tools/Voyage/Run Ui Render Check")]
        public static void Run()
        {
            failures = 0;
            seenRects = 0;
            seenChars = 0;
            seenTranslucent = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            // 글자는 화면이 떠야 채워진다. 빈 글자판만 보면 무엇을 쓰는지 알 수 없다.
            FillPanels();

            CheckRectsHaveArea();
            CheckGlyphsExist();
            CheckTranslucentHasNothingBehind();

            Report($"이 검사가 실제로 무언가를 봤다 — 사각형 {seenRects}개 / " +
                   $"문자 {seenChars}자 / 반투명 {seenTranslucent}개",
                   seenRects > 0 && seenChars > 0 && seenTranslucent > 0);

            Debug.Log($"[화면그리기] 끝 — 실패 {failures}건");
        }

        /// <summary>
        /// 패널들을 실제로 띄워 글자를 채운다.
        ///
        /// 빌드 직후의 글자판은 비어 있다. 그 상태로 글꼴을 보면 "쓰는 문자가 하나도 없다"가
        /// 되어 늘 통과한다 — 아무것도 확인하지 않은 통과다.
        /// </summary>
        private static void FillPanels()
        {
            var select = Object.FindFirstObjectByType<ContractSelectPanel>(FindObjectsInactive.Include);
            var registry = Object.FindFirstObjectByType<PortRegistry>(FindObjectsInactive.Include);

            if (select != null && registry != null && registry.ports.Count > 0)
            {
                PortMarker origin = registry.Find("Singapore") ?? registry.ports[0];
                select.Show(origin, null, new System.Random(5));

                // 확인 문구와 예/아니오까지 글자가 들어간 상태로 본다.
                select.Advance(select.inputDelay + 0.1f, 1, ContractSelectPanel.NoButton,
                    true, ContractSelectPanel.Nav.None);
            }

            var result = Object.FindFirstObjectByType<ContractResultPanel>(FindObjectsInactive.Include);
            if (result != null)
            {
                result.Show();
            }
        }

        /// <summary>그리는 사각형에 면적이 있는지.</summary>
        private static void CheckRectsHaveArea()
        {
            var empty = new List<string>();
            int looked = 0;

            foreach (Graphic graphic in Object.FindObjectsByType<Graphic>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                RectTransform rect = graphic.rectTransform;
                looked++;
                seenRects++;

                if (rect.rect.width > 0f && rect.rect.height > 0f)
                {
                    continue;
                }

                empty.Add($"{Path(rect)} {rect.rect.width:F0}x{rect.rect.height:F0}");
            }

            foreach (string one in empty)
            {
                Debug.Log($"[화면그리기] 면적 없음 — {one}");
            }

            Report($"그리는 사각형에 면적이 있다 — {looked}개 중 0 이하 {empty.Count}개", empty.Count == 0);
        }

        /// <summary>
        /// 화면에 쓰는 문자가 글꼴에 있는지.
        ///
        /// 글꼴 자산에 물어보는 것(HasCharacter)으로는 답이 안 나온다. 동적 글꼴은 그리는
        /// 순간에 아틀라스를 채우므로, 아직 안 구운 글자는 "없음"이라고 답한다 —
        /// 실제로 멀쩡히 그려지는 ↑↓도 없음으로 나왔다.
        /// 그래서 직접 그려 보고 TMP가 남기는 "없는 문자" 경고를 잡는다.
        /// </summary>
        private static void CheckGlyphsExist()
        {
            var missing = new List<string>();

            void Catch(string message, string stack, LogType type)
            {
                if (type == LogType.Warning && message.Contains("was not found"))
                {
                    missing.Add(message.Trim());
                }
            }

            TMP_Text[] texts = Object.FindObjectsByType<TMP_Text>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            // 지금 씬에 들어 있는 글자와, 화면들이 만들어 낼 수 있는 글자를 함께 본다.
            // 씬 글자만 보면 아직 안 뜬 화면(폭풍 손상, 항로 문구, 결과 수지)은 영영 안 걸린다.
            var sources = new List<(string Where, string Text)>();
            foreach (TMP_Text text in texts)
            {
                if (!string.IsNullOrEmpty(text.text))
                {
                    sources.Add((Path(text.transform), text.text));
                }
            }

            sources.AddRange(BuiltStrings());

            int written = 0;
            var probe = new GameObject("Glyph Probe");
            Application.logMessageReceived += Catch;
            try
            {
                TextMeshPro pen = probe.AddComponent<TextMeshPro>();
                pen.font = texts.Length > 0 ? texts[0].font : null;

                foreach ((string where, string text) in sources)
                {
                    written++;
                    seenChars += text.Length;

                    pen.text = text;
                    pen.ForceMeshUpdate();
                }

                // 씬 글자는 자기 글꼴로 한 번 더 본다. 글자판마다 글꼴이 다를 수 있다.
                foreach (TMP_Text text in texts)
                {
                    if (!string.IsNullOrEmpty(text.text))
                    {
                        text.ForceMeshUpdate();
                    }
                }
            }
            finally
            {
                Application.logMessageReceived -= Catch;
                Object.DestroyImmediate(probe);
            }

            foreach (string one in missing)
            {
                Debug.Log($"[화면그리기] 없는 문자 — {one}");
            }

            Debug.Log($"[화면그리기] 글자 출처 {sources.Count}곳 — " +
                      $"씬 글자판 {texts.Length}개 / 화면이 만들어 내는 문구 " +
                      $"{sources.Count - CountSceneSources(texts)}개");

            Report($"화면에 쓰는 문자가 글꼴에 다 있다 — 출처 {written}곳 / " +
                   $"{seenChars}자 / 없는 문자 {missing.Count}건", missing.Count == 0);
        }

        private static int CountSceneSources(TMP_Text[] texts)
        {
            int count = 0;
            foreach (TMP_Text text in texts)
            {
                if (!string.IsNullOrEmpty(text.text))
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// 화면들이 만들어 내는 문구. 아직 안 뜬 화면의 글자도 여기서 걸린다.
        ///
        /// 하나가 터져도 나머지는 본다. 편집 모드라 살아 있는 상태가 없어서 못 만드는 문구가
        /// 있는데, 그걸로 검사 전체가 멎으면 나머지 화면을 하나도 못 보게 된다.
        /// 대신 못 만든 자리는 그대로 적는다 — 조용히 건너뛰면 덜 본 것이 통과로 보인다.
        /// </summary>
        private static List<(string Where, string Text)> BuiltStrings()
        {
            var built = new List<(string, string)>();

            void Take(string where, System.Func<string> make)
            {
                try
                {
                    string text = make();
                    if (!string.IsNullOrEmpty(text))
                    {
                        built.Add((where, text));
                    }
                }
                catch (System.Exception exception)
                {
                    Debug.Log($"[화면그리기] 문구를 못 만들었다 — {where} " +
                              $"({exception.GetType().Name}) / 이 자리는 못 봤다");
                }
            }

            var select = Object.FindFirstObjectByType<ContractSelectPanel>(FindObjectsInactive.Include);
            if (select != null)
            {
                for (int column = 0; column < ContractSelectPanel.ColumnCount; column++)
                {
                    int index = column;
                    Take($"항구 화면 {index}열", () => select.BuildColumn(index));
                }

                Take("항구 화면 빚 줄", () => select.BuildDebtLine());
                Take("항구 화면 안내", () => select.BuildHint());
                Take("항구 화면 예", () => select.BuildButton(ContractSelectPanel.ButtonYes));
                Take("항구 화면 아니오", () => select.BuildButton(ContractSelectPanel.ButtonNo));
            }

            var result = Object.FindFirstObjectByType<ContractResultPanel>(FindObjectsInactive.Include);
            if (result != null)
            {
                Take("결과 패널 이름 열", () => result.BuildLedgerColumn(amounts: false));
                Take("결과 패널 금액 열", () => result.BuildLedgerColumn(amounts: true));
                Take("결과 패널 본문", () => result.BuildBody());
            }

            var summary = Object.FindFirstObjectByType<ContractSummary>(FindObjectsInactive.Include);
            if (summary != null)
            {
                Take("계약 집계", () => summary.BuildSummary());
            }

            var ledger = Object.FindFirstObjectByType<ContractLedger>(FindObjectsInactive.Include);
            if (ledger != null)
            {
                Take("수지 한 줄", () => ledger.BuildOneLine());
            }

            var editor = Object.FindFirstObjectByType<RouteEditor>(FindObjectsInactive.Include);
            if (editor != null)
            {
                Take("항로 편집 문구", () => editor.BuildReadout());
                Take("항로 편집 폭풍 손상", () => editor.BuildStormDamage());
            }

            var hud = Object.FindFirstObjectByType<VoyageHud>(FindObjectsInactive.Include);
            if (hud != null)
            {
                Take("HUD 소지금", () => hud.BuildFunds());
                Take("HUD 본문", () => hud.BuildBody());
            }

            return built;
        }

        /// <summary>
        /// 반투명한 것 뒤에 다른 UI가 깔려 있지 않은지.
        ///
        /// 반투명은 "뒤가 비친다"는 뜻이고, 그 뒤가 무엇이냐가 곧 화면에 나오는 색이다.
        /// 코드에 적은 색과 다르게 보이면 값이 틀린 게 아니라 뒤가 틀린 것이다.
        /// 같은 캔버스에서 먼저 그려진 UI가 같은 자리를 덮고 있으면 여기서 걸린다.
        /// </summary>
        private static void CheckTranslucentHasNothingBehind()
        {
            var pairs = new List<string>();
            int translucent = 0;

            foreach (Canvas canvas in Object.FindObjectsByType<Canvas>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                // 같은 캔버스 안에서는 계층 순서가 곧 그리는 순서다.
                var drawn = new List<Graphic>(canvas.GetComponentsInChildren<Graphic>(true));

                for (int i = 0; i < drawn.Count; i++)
                {
                    Graphic front = drawn[i];

                    // 면만 본다. 글자는 원래 UI 위에 앉는 것이라 "뒤에 뭐가 깔렸다"가 흠이 아니다 —
                    // 결과 패널의 흐린 안내 문구(흰색 60%)가 제 패널 배경 위에 있는 것을
                    // 실패로 세다가, 검사가 옳은 것을 틀렸다고 하는 자리가 됐다.
                    // 흠이 되는 것은 반투명한 **면** 아래 다른 면이 깔린 경우다. 그때는
                    // 뒤가 비치라고 준 투명도가 장면이 아니라 그 면을 비추게 된다.
                    if (front is not Image || front.color.a >= 1f)
                    {
                        continue;
                    }

                    translucent++;
                    seenTranslucent++;
                    Rect frontRect = WorldRect(front.rectTransform);

                    for (int j = 0; j < i; j++)
                    {
                        Graphic back = drawn[j];
                        if (back is not Image || back.color.a <= 0f)
                        {
                            continue;
                        }

                        Rect backRect = WorldRect(back.rectTransform);
                        float share = OverlapShareOf(frontRect, backRect);
                        if (share < OverlapShare)
                        {
                            continue;
                        }

                        pairs.Add($"{Path(front.rectTransform)} " +
                                  $"(알파 {front.color.a:0.00}, #{ColorUtility.ToHtmlStringRGB(front.color)}) " +
                                  $"뒤에 {Path(back.rectTransform)} " +
                                  $"(#{ColorUtility.ToHtmlStringRGB(back.color)}) 가 " +
                                  $"{share * 100f:F0}% 깔려 있다");
                    }
                }
            }

            foreach (string one in pairs)
            {
                Debug.Log($"[화면그리기] 뒤에 깔림 — {one}");
            }

            Report($"반투명한 면 뒤에 다른 면이 없다 — 반투명한 면 {translucent}개 / " +
                   $"깔린 것 {pairs.Count}건 (글자는 보지 않는다 — 글자는 UI 위에 앉는 것이 정상이다)",
                   pairs.Count == 0);
        }

        /// <summary>앞 사각형 넓이 중 뒤 사각형과 겹치는 비율.</summary>
        private static float OverlapShareOf(Rect front, Rect back)
        {
            float width = Mathf.Min(front.xMax, back.xMax) - Mathf.Max(front.xMin, back.xMin);
            float height = Mathf.Min(front.yMax, back.yMax) - Mathf.Max(front.yMin, back.yMin);

            if (width <= 0f || height <= 0f)
            {
                return 0f;
            }

            float area = front.width * front.height;
            return area <= 0f ? 0f : width * height / area;
        }

        private static Rect WorldRect(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);

            return Rect.MinMaxRect(
                Mathf.Min(corners[0].x, corners[2].x), Mathf.Min(corners[0].y, corners[2].y),
                Mathf.Max(corners[0].x, corners[2].x), Mathf.Max(corners[0].y, corners[2].y));
        }

        private static string Path(Transform node)
        {
            string path = node.name;
            for (Transform up = node.parent; up != null; up = up.parent)
            {
                path = up.name + "/" + path;
            }

            return path;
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
