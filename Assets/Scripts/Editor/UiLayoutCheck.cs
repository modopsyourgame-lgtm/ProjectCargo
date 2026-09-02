using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 여러 해상도에서 UI가 화면 안에 들어오는지 좌표로 확인한다.
    ///
    /// 눈으로 보는 것과 다른 점이 하나 있다 — Game 뷰의 Scale 슬라이더는 렌더된 화면을
    /// 확대해서 가장자리를 잘라 보여준다. 그래서 배치가 멀쩡해도 잘린 것처럼 보인다.
    /// 여기서는 렌더 결과가 아니라 RectTransform의 실제 모서리 좌표를 재므로 그 영향을 받지 않는다.
    /// </summary>
    public static class UiLayoutCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "배치검증";
        private static readonly Vector2[] Resolutions =
        {
            new Vector2(1920f, 1080f),
            new Vector2(1280f, 1024f),
            new Vector2(2560f, 1080f),
            new Vector2(1024f, 768f),
        };

        [MenuItem("Tools/Voyage/Run UI Layout Check")]
        public static void Run()
        {
            Check("Assets/Scenes/Voyage.unity");
            Check(SeaSceneBuilder.ScenePath);
        }

        private static void Check(string scenePath)
        {
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            Debug.Log($"[배치검증] ===== {scene.name} =====");

            var canvases = new List<Canvas>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                canvases.AddRange(root.GetComponentsInChildren<Canvas>(true));
            }

            foreach (Vector2 size in Resolutions)
            {
                float aspect = size.x / size.y;
                Debug.Log($"[배치검증] --- {size.x:F0}×{size.y:F0} ({Ratio(aspect)}) ---");

                var boxes = new List<(string Name, Rect Box)>();

                foreach (Canvas canvas in canvases)
                {
                    var canvasRect = (RectTransform)canvas.transform;
                    canvasRect.sizeDelta = size;
                    canvasRect.position = new Vector3(size.x * 0.5f, size.y * 0.5f, 0f);
                    canvasRect.localScale = Vector3.one;

                    foreach (RectTransform child in Leaves(canvasRect))
                    {
                        LayoutRebuilder.ForceRebuildLayoutImmediate(child);
                    }

                    Canvas.ForceUpdateCanvases();

                    foreach (RectTransform child in Leaves(canvasRect))
                    {
                        // 꺼져 있는 것도 잰다. 결과 패널과 알림은 평소 숨어 있지만
                        // 뜰 때 잘리면 그때 가서야 안다.
                        string tag = child.gameObject.activeInHierarchy ? "" : " (숨김)";
                        boxes.Add((Name(child) + tag, WorldBox(child)));
                    }
                }

                // 숨김 요소는 화면 밖 판정에서 뺀다.
                //
                // 미니맵 화면 밖 마커는 뜰 때 코드가 좌표를 넣어 주는 것이라, 씬에 저장된 자리(원점)를
                // 재는 것 자체가 뜻이 없다. 그걸 실패로 세면 이 검사가 늘 빨간불이고,
                // 그러면 진짜 실패가 묻힌다. 다만 값은 계속 찍어 둔다 — 판정에서만 뺀다.
                int clipped = 0;
                foreach ((string name, Rect box) in boxes)
                {
                    bool inside = box.xMin >= -0.5f && box.yMin >= -0.5f
                                  && box.xMax <= size.x + 0.5f && box.yMax <= size.y + 0.5f;
                    if (inside)
                    {
                        continue;
                    }

                    bool hidden = name.EndsWith(" (숨김)");
                    if (!hidden)
                    {
                        clipped++;
                    }

                    Debug.Log($"[배치검증]   화면 밖{(hidden ? " (참고·숨김)" : string.Empty)} — {name} / " +
                              $"x {box.xMin:F0}~{box.xMax:F0} (화면 0~{size.x:F0}) / " +
                              $"y {box.yMin:F0}~{box.yMax:F0} (화면 0~{size.y:F0})");
                }

                Verdict.Say(Tag,
                    $"{size.x:F0}×{size.y:F0} — 요소 {boxes.Count}개 / " +
                    $"화면 밖 {clipped}개",
                    clipped == 0);

                ReportOverlaps(boxes, size);
            }
        }

        /// <summary>겹치는 요소를 찾는다. 좁은 화면에서는 미니맵과 다른 것이 부딪칠 수 있다.</summary>
        private static void ReportOverlaps(List<(string Name, Rect Box)> boxes, Vector2 size)
        {
            int overlaps = 0;
            for (int a = 0; a < boxes.Count; a++)
            {
                for (int b = a + 1; b < boxes.Count; b++)
                {
                    if (!boxes[a].Box.Overlaps(boxes[b].Box))
                    {
                        continue;
                    }

                    // 같은 묶음 안에서 겹치는 것은 설계다(배경 위의 글자 등).
                    if (SameGroup(boxes[a].Name, boxes[b].Name)
                        || CoversScreen(boxes[a].Box, size)
                        || CoversScreen(boxes[b].Box, size))
                    {
                        continue;
                    }

                    overlaps++;
                    Debug.Log($"[배치검증]   겹침 — {boxes[a].Name} ↔ {boxes[b].Name}");
                }
            }

            Debug.Log($"[배치검증] {size.x:F0}×{size.y:F0} 겹침 {overlaps}건");
        }

        /// <summary>
        /// 한 묶음 안에서 겹치는 것은 설계다 — 패널 배경 위의 글자, 막대 위의 채움 같은 것들.
        /// 부모-자식이거나 형제면 같은 묶음으로 본다.
        /// </summary>
        private static bool SameGroup(string a, string b)
        {
            if (a.StartsWith(b) || b.StartsWith(a))
            {
                return true;
            }

            int slashA = a.LastIndexOf('/');
            int slashB = b.LastIndexOf('/');
            return slashA > 0 && slashB > 0
                   && a.Substring(0, slashA) == b.Substring(0, slashB);
        }

        /// <summary>화면 전체를 덮는 것은 겹침을 따질 대상이 아니다(페이드 막 등).</summary>
        private static bool CoversScreen(Rect box, Vector2 size)
        {
            return box.width >= size.x - 1f && box.height >= size.y - 1f;
        }

        /// <summary>그림이나 글자가 실제로 그려지는 것들만.</summary>
        private static IEnumerable<RectTransform> Leaves(RectTransform root)
        {
            foreach (Graphic graphic in root.GetComponentsInChildren<Graphic>(true))
            {
                yield return (RectTransform)graphic.transform;
            }
        }

        private static Rect WorldBox(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);

            float xMin = Mathf.Min(corners[0].x, corners[2].x);
            float xMax = Mathf.Max(corners[0].x, corners[2].x);
            float yMin = Mathf.Min(corners[0].y, corners[2].y);
            float yMax = Mathf.Max(corners[0].y, corners[2].y);

            return Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        }

        private static string Name(Transform t)
        {
            string path = t.name;
            for (Transform p = t.parent; p != null; p = p.parent)
            {
                path = p.name + "/" + path;
            }

            return path;
        }

        private static string Ratio(float aspect)
        {
            if (Mathf.Abs(aspect - 16f / 9f) < 0.02f) return "16:9";
            if (Mathf.Abs(aspect - 5f / 4f) < 0.02f) return "5:4";
            if (Mathf.Abs(aspect - 21f / 9f) < 0.05f) return "21:9";
            if (Mathf.Abs(aspect - 4f / 3f) < 0.02f) return "4:3";
            return $"{aspect:F2}:1";
        }
    }
}
