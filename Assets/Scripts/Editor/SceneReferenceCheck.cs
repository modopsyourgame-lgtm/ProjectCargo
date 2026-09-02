using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 씬 안의 연결이 실제로 이어져 있는지 훑는다.
    ///
    /// SeaStage.combatHud가 한 번도 연결되지 않은 채로 남아 있었다.
    /// "null이면 건너뛴다"는 방어 코드가 있으면 빠진 연결이 에러를 내지 않고 조용히 사라진다 —
    /// 항해 내내 전투 UI가 떠 있었는데 콘솔은 깨끗했다.
    ///
    /// 그래서 사람이 눈으로 확인할 일이 아니라 기계가 훑을 일이다.
    /// 우리 코드(ProjectCargo.*)의 직렬화된 참조 필드만 본다 — Unity 내장 컴포넌트는
    /// 비워 두는 게 정상인 필드가 많아 같이 보면 잡음에 묻힌다.
    /// </summary>
    public static class SceneReferenceCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "참조검증";
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";
        private const string SeaScenePath = "Assets/Scenes/Sea.unity";

        [MenuItem("Tools/Voyage/Run Scene Reference Check")]
        public static void Run()
        {
            int total = 0;
            total += Scan(VoyageScenePath, OpenSceneMode.Single);
            total += Scan(SeaScenePath, OpenSceneMode.Single);

            // <b>"확인 필요"라고 적으면 안 된다.</b> 전체 검증은 "통과"나 "실패"가 적힌 줄을
            // 판정으로 세는데, 이 문구는 둘 다 아니라서 <b>문제를 찾은 실행이 "판정 없음"으로
            // 세어졌다.</b> 실제로 빈 참조 2건을 제대로 잡고도 요약에는 "대상에 닿지 않았다"로 떴다 —
            // 잡은 것이 안 잡은 것처럼 보이는 자리다.
            Verdict.Say(Tag, $"두 씬 합계 빈 참조 {total}건", total == 0);
        }

        private static int Scan(string scenePath, OpenSceneMode mode)
        {
            Scene scene = EditorSceneManager.OpenScene(scenePath, mode);
            var findings = new List<string>();
            var expected = new HashSet<string>();
            int fieldsChecked = 0;
            int componentsChecked = 0;

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (MonoBehaviour behaviour in
                         root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour == null)
                    {
                        findings.Add($"{Path(root.transform)} — 스크립트가 깨진 컴포넌트가 있다");
                        continue;
                    }

                    Type type = behaviour.GetType();
                    if (type.Namespace == null || !type.Namespace.StartsWith("ProjectCargo"))
                    {
                        continue;
                    }

                    componentsChecked++;

                    foreach (FieldInfo field in Fields(type))
                    {
                        fieldsChecked++;
                        object value = field.GetValue(behaviour);

                        if (typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType))
                        {
                            if (value != null && (UnityEngine.Object)value != null)
                            {
                                continue;
                            }

                            // 재생 중에 연결된다고 표시해 둔 것은 비어 있는 게 정상이다.
                            var runtime = field.GetCustomAttribute<ProjectCargo.RuntimeBoundAttribute>();
                            if (runtime != null)
                            {
                                expected.Add($"{type.Name}.{field.Name} — {runtime.Reason}");
                                continue;
                            }

                            findings.Add($"{Path(behaviour.transform)} / {type.Name}.{field.Name} " +
                                         $"({field.FieldType.Name}) 가 비어 있다");

                            continue;
                        }

                        // 리스트 안의 빈 칸도 같은 문제를 낸다.
                        if (value is IList list && IsUnityObjectList(field.FieldType))
                        {
                            for (int i = 0; i < list.Count; i++)
                            {
                                if (list[i] == null || (UnityEngine.Object)list[i] == null)
                                {
                                    findings.Add($"{Path(behaviour.transform)} / " +
                                                 $"{type.Name}.{field.Name}[{i}] 가 비어 있다");
                                }
                            }
                        }
                    }
                }
            }

            Debug.Log($"[참조검증] {scene.name} — 컴포넌트 {componentsChecked}개 / " +
                      $"참조 필드 {fieldsChecked}개 검사 / 빈 참조 {findings.Count}건 / " +
                      $"재생 중 연결 {expected.Count}종");

            foreach (string reason in expected)
            {
                Debug.Log($"[참조검증]   재생 중 연결 (의도) — {reason}");
            }

            foreach (string finding in findings)
            {
                Debug.Log($"[참조검증]   비어 있음 — {finding}");
            }

            return findings.Count;
        }

        /// <summary>인스펙터에 실제로 저장되는 필드만. private이라도 [SerializeField]면 포함한다.</summary>
        private static IEnumerable<FieldInfo> Fields(Type type)
        {
            for (Type t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
            {
                foreach (FieldInfo field in t.GetFields(
                             BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                             | BindingFlags.DeclaredOnly))
                {
                    bool serialized = field.IsPublic
                                      ? field.GetCustomAttribute<NonSerializedAttribute>() == null
                                      : field.GetCustomAttribute<SerializeField>() != null;

                    if (serialized)
                    {
                        yield return field;
                    }
                }
            }
        }

        private static bool IsUnityObjectList(Type fieldType)
        {
            if (fieldType.IsArray)
            {
                return typeof(UnityEngine.Object).IsAssignableFrom(fieldType.GetElementType());
            }

            return fieldType.IsGenericType
                   && typeof(UnityEngine.Object).IsAssignableFrom(fieldType.GetGenericArguments()[0]);
        }

        private static string Path(Transform transform)
        {
            string path = transform.name;
            for (Transform t = transform.parent; t != null; t = t.parent)
            {
                path = t.name + "/" + path;
            }

            return path;
        }
    }
}
