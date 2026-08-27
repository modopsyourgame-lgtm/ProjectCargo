using System;
using System.Collections.Generic;
using System.Reflection;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 균형 수치의 <b>코드 기본값과 씬 직렬화 값이 다른지</b> 본다.
    ///
    /// 유니티는 컴포넌트를 씬에 심는 순간 그때의 필드 값을 직렬화한다. 그 뒤로 코드의
    /// 기본값을 바꿔도 이미 심긴 것은 안 바뀐다. 그래서 코드를 읽고 값을 안다고 믿으면 틀린다.
    ///
    /// 이 세션에서 같은 자리에 두 번 걸렸다.
    ///   연료 — 코드 3.1 / 씬 3.1이었는데, 코드만 5.5로 고치고 씬을 안 구웠으면 안 바뀔 뻔했다.
    ///   조우 간격 — 코드 890 / 씬 548. 890으로 읽고 "조우 상한은 안 물린다"고 계획에 적었는데
    ///               실제로는 물리고 있었다. 가장 위험한 계약에서 231 km가 위험으로 안 세어지고
    ///               있었고, 그걸 사후에야 잡았다.
    ///
    /// 두 번 걸렸으면 세 번째도 걸린다. 사람이 매번 씬을 열어 대조하는 방식으로는 안 된다.
    ///
    /// 다르게 두는 것이 맞는 필드도 있다. 그때는 <see cref="SceneOverridesAttribute"/>로
    /// 이유와 함께 표시하고 세는 데서 뺀다 — 명단 검사와 같은 모양이다.
    /// 표시 없이 다른 것만 실패로 센다. 표시는 면제가 아니라 <b>기록</b>이다.
    /// </summary>
    public static class SceneDefaultsCheck
    {
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>
        /// 대조할 컴포넌트. 균형 도장이 해시하는 파일들이 들고 있는 것들이다 —
        /// 그 파일이 균형에 닿는다고 이미 판단해 둔 목록이라 여기서 다시 고르지 않는다.
        /// </summary>
        private static readonly Type[] Watched =
        {
            typeof(ContractLedger),
            typeof(DangerZone),
            typeof(StormZone),
            typeof(LandMass),
            typeof(StormTrigger),
            typeof(ContractBoard),
            typeof(CargoCatalog),
        };

        private static int failures;

        [MenuItem("Tools/Voyage/Run Scene Defaults Check")]
        public static void Run()
        {
            failures = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var mismatched = new List<string>();
            var marked = new List<string>();
            int compared = 0;
            int found = 0;

            var probe = new GameObject("Defaults Probe");
            probe.SetActive(false);

            try
            {
                foreach (Type type in Watched)
                {
                    var live = UnityEngine.Object.FindFirstObjectByType(type, FindObjectsInactive.Include)
                        as MonoBehaviour;

                    if (live == null)
                    {
                        Report($"{type.Name} 을 씬에서 찾지 못했다", false);
                        continue;
                    }

                    found++;

                    // 갓 붙인 컴포넌트가 코드 기본값을 그대로 든다. 그것과 견준다.
                    var fresh = probe.AddComponent(type) as MonoBehaviour;

                    foreach (FieldInfo field in type.GetFields(
                                 BindingFlags.Public | BindingFlags.Instance))
                    {
                        if (!IsNumber(field.FieldType))
                        {
                            continue;
                        }

                        compared++;

                        object sceneValue = field.GetValue(live);
                        object codeValue = field.GetValue(fresh);

                        if (Equals(sceneValue, codeValue))
                        {
                            continue;
                        }

                        var note = field.GetCustomAttribute<SceneOverridesAttribute>();
                        string line = $"{type.Name}.{field.Name} — 코드 {codeValue} / 씬 {sceneValue}";

                        if (note != null)
                        {
                            marked.Add($"{line} (표시됨: {note.Why})");
                            continue;
                        }

                        mismatched.Add(line);
                    }

                    UnityEngine.Object.DestroyImmediate(fresh);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(probe);
            }

            foreach (string one in marked)
            {
                Debug.Log($"[씬기본값] 다르게 두기로 한 것 — {one}");
            }

            foreach (string one in mismatched)
            {
                Debug.Log($"[씬기본값] 어긋남 — {one}");
            }

            Report($"이 검사가 실제로 대조했다 — 컴포넌트 {found}/{Watched.Length}개 / 필드 {compared}개",
                   found == Watched.Length && compared > 0);

            Report($"코드 기본값과 씬 값이 같다 — 표시 없이 어긋난 것 {mismatched.Count}개 " +
                   $"[{string.Join(", ", mismatched)}] / 다르게 두기로 표시한 것 {marked.Count}개 " +
                   "(코드를 읽고 값을 안다고 믿으면 틀린다. 씬이 진실이다)",
                   mismatched.Count == 0);

            Debug.Log($"[씬기본값] 끝 — 실패 {failures}건");
        }

        private static bool IsNumber(Type type) =>
            type == typeof(float) || type == typeof(int) || type == typeof(bool);

        private static void Report(string message, bool passed)
        {
            if (!passed)
            {
                failures++;
            }

            Debug.Log($"[씬기본값] {message} / {(passed ? "통과" : "실패")}");
        }
    }
}
