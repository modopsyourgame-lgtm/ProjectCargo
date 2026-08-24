using System;
using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// ContractRuntimeCheck를 배치에서 돌리기 위한 진입점.
    ///
    /// 정박·정산·결과 패널은 Update가 돌아야 일어나는 일이라 편집 모드 검사로는 닿지 않는다.
    /// 그렇다고 사람이 재생을 켜고 전투를 치러 줘야 하면 그건 검사가 아니다 —
    /// 여기서 환경변수를 켜고 재생으로 들어가면, 검사가 스스로 항해·전투·정박까지 진행시킨다.
    ///
    /// 환경변수를 사람이 기억해서 켜야 하는 구조로 두지 않는다. 그걸 빠뜨리면 재생은 되는데
    /// 검사만 조용히 안 도는 상태가 되고, 그건 "통과"와 화면에서 구별되지 않는다.
    ///
    /// 종료는 검사가 맡는다(EditorApplication.Exit). 그래서 <b>-quit 없이</b> 실행해야 한다.
    /// -quit을 주면 재생이 시작되기 전에 에디터가 닫혀 아무것도 확인하지 못한 채 0으로 끝난다.
    /// </summary>
    [LaunchesPlayModeCheck("VOYAGE_CONTRACT_CHECK")]
    public static class ContractPlayCheck
    {
        private const string ScenePath = "Assets/Scenes/Voyage.unity";

        [MenuItem("Tools/Voyage/Run Contract Runtime Check (Play)")]
        public static void Run()
        {
            // 재생 진입은 도메인을 다시 로드한다. SessionState는 그걸 건너 살아남는 자리다.
            // 환경변수도 함께 켜 둔다 — 밖에서 넘겨 도는 길과 표식을 하나로 맞춰 둔다.
            SessionState.SetBool(ContractRuntimeCheck.Flag, true);
            Environment.SetEnvironmentVariable(ContractRuntimeCheck.Flag, "1");

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            Debug.Log($"[계약재생] {ScenePath} 를 열고 재생으로 들어간다 — " +
                      $"{ContractRuntimeCheck.Flag} 표식 켬 / " +
                      $"{(Application.isBatchMode ? "배치: 검사가 프로세스를 끝낸다" : "에디터: 검사가 재생만 끈다")}");

            EditorApplication.EnterPlaymode();
        }

        /// <summary>
        /// 표식을 끈다. 한 번 켜 두면 그 뒤로 평소에 재생할 때마다 검사가 끼어들어
        /// 배가 제멋대로 달리고 재생이 저절로 꺼진다 — 그 상태를 스스로 알아채기 어렵다.
        /// </summary>
        [MenuItem("Tools/Voyage/Clear Contract Runtime Check Flag")]
        public static void ClearFlag()
        {
            SessionState.SetBool(ContractRuntimeCheck.Flag, false);
            Environment.SetEnvironmentVariable(ContractRuntimeCheck.Flag, null);
            Debug.Log($"[계약재생] {ContractRuntimeCheck.Flag} 표식을 껐다 — 이제 평소처럼 재생된다");
        }
    }
}
