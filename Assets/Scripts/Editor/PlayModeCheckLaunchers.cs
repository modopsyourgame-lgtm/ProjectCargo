using System;
using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 재생 전용 검사를 켜고 재생으로 들어가는 진입점들.
    ///
    /// 정박·전투·폭풍·화면 조작은 Update가 돌아야 일어나는 일이라 편집 모드 검사로는 닿지 않는다.
    /// 그렇다고 사람이 재생을 켜고 직접 몰아 줘야 하면 그건 검사가 아니다 — 여기서 표식을 켜고
    /// 재생으로 들어가면, 검사가 스스로 항해·전투·정박까지 진행시킨다.
    ///
    /// 이 자리가 없어서 일곱 중 여섯이 잠들어 있었다. 표시는 붙어 있고 코드도 있는데 켤 사람이
    /// 없었다 — 화면에서는 통과와 구별되지 않는다. 그중 하나는 깨진 채였다.
    ///
    /// 배치에서 돌릴 때는 <b>-quit 없이</b> 실행해야 한다. -quit을 주면 재생이 시작되기 전에
    /// 에디터가 닫혀 아무것도 확인하지 못한 채 0으로 끝난다. 종료는 검사가 맡는다.
    /// </summary>
    [LaunchesPlayModeCheck(AutoHelmCheck.Flag)]
    [LaunchesPlayModeCheck(ContractChainCheck.Flag)]
    [LaunchesPlayModeCheck(ContractRuntimeCheck.Flag)]
    [LaunchesPlayModeCheck(MinimapContentCheck.Flag)]
    [LaunchesPlayModeCheck(SeaCoastlineProbe.Flag)]
    [LaunchesPlayModeCheck(SeaStageRuntimeCheck.Flag)]
    [LaunchesPlayModeCheck(StormRouteEditCheck.Flag)]
    [LaunchesPlayModeCheck(StormRuntimeCheck.Flag)]
    public static class PlayModeCheckLaunchers
    {
        private const string ScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>
        /// 전부. 하나를 켤 때 나머지를 내리는 데 쓴다.
        ///
        /// 표식이 둘 켜져 있으면 검사 둘이 같이 깨어나 서로 배를 조종한다. 그러면 둘 다
        /// 엉뚱한 것을 재는데 로그는 양쪽 다 남아서, 어느 쪽을 믿어야 하는지 알 수 없게 된다.
        /// </summary>
        private static readonly string[] AllFlags =
        {
            AutoHelmCheck.Flag,
            ContractChainCheck.Flag,
            ContractRuntimeCheck.Flag,
            MinimapContentCheck.Flag,
            SeaCoastlineProbe.Flag,
            SeaStageRuntimeCheck.Flag,
            StormRouteEditCheck.Flag,
            StormRuntimeCheck.Flag,
        };

        [MenuItem("Tools/Voyage/Run Auto Helm Check (Play)")]
        public static void AutoHelm() => Launch(AutoHelmCheck.Flag, "자동조타");

        [MenuItem("Tools/Voyage/Run Contract Chain Check (Play)")]
        public static void ContractChain() => Launch(ContractChainCheck.Flag, "계약연결");

        [MenuItem("Tools/Voyage/Run Contract Runtime Check (Play)")]
        public static void ContractRuntime() => Launch(ContractRuntimeCheck.Flag, "계약런타임");

        [MenuItem("Tools/Voyage/Run Minimap Content Check (Play)")]
        public static void MinimapContent() => Launch(MinimapContentCheck.Flag, "미니맵내용");

        [MenuItem("Tools/Voyage/Run Sea Coastline Probe (Play)")]
        public static void SeaCoastline() => Launch(SeaCoastlineProbe.Flag, "해안탐침");

        [MenuItem("Tools/Voyage/Run Sea Stage Runtime Check (Play)")]
        public static void SeaStageRuntime() => Launch(SeaStageRuntimeCheck.Flag, "무대검증");

        [MenuItem("Tools/Voyage/Run Storm Route Edit Check (Play)")]
        public static void StormRouteEdit() => Launch(StormRouteEditCheck.Flag, "폭풍편집");

        [MenuItem("Tools/Voyage/Run Storm Runtime Check (Play)")]
        public static void StormRuntime() => Launch(StormRuntimeCheck.Flag, "폭풍런타임");

        /// <summary>
        /// 표식을 전부 내린다.
        ///
        /// 검사가 중간에 끊기면(예외, 사람이 재생을 손으로 끔) 표식이 켜진 채 남는다.
        /// 그러면 다음에 그냥 재생을 눌렀을 때도 검사가 끼어들어 배가 제멋대로 달리고
        /// 재생이 저절로 꺼진다 — 그 상태를 스스로 알아채기 어렵다. 빠져나올 자리가 필요하다.
        /// </summary>
        [MenuItem("Tools/Voyage/Clear Play Check Flags")]
        public static void ClearAll()
        {
            foreach (string flag in AllFlags)
            {
                PlayCheckExit.Clear(flag);
            }

            Debug.Log($"[재생진입] 표식 {AllFlags.Length}개를 전부 내렸다 — 이제 평소처럼 재생된다");
        }

        private static void Launch(string flag, string tag)
        {
            // 켜기 전에 전부 내린다. 앞서 돌린 검사의 표식이 남아 있으면 둘이 같이 깨어난다.
            ClearAll();

            // 재생 진입은 도메인을 다시 로드한다. 환경변수는 프로세스에 걸리므로 그걸 건너 살아남고,
            // 밖에서 -executeMethod 없이 환경변수만 넘겨 도는 길과도 표식이 하나로 맞는다.
            Environment.SetEnvironmentVariable(flag, "1");

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            Debug.Log($"[재생진입] {tag} — {ScenePath} 를 열고 재생으로 들어간다 / {flag} 켬 / " +
                      $"{(Application.isBatchMode ? "배치: 검사가 프로세스를 끝낸다" : "에디터: 검사가 재생만 끈다")}");

            EditorApplication.EnterPlaymode();
        }
    }
}
