using System.Collections;
using ProjectCargo.Combat;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 바다 무대를 출항과 함께 올리고 계약이 끝날 때까지 내리지 않는다.
    ///
    /// 3단계 전에는 전투 때만 올렸다 내렸다. 3인칭이 기본이 되면서 무대가 항상 필요해졌다.
    /// 지도와 바다는 월드 좌표를 공유하지만 축척이 다르다(1 unit이 각각 1 km와 1 m) —
    /// 서로 보이지 않는 것은 좌표가 아니라 레이어와 카메라 culling mask가 보장한다.
    /// </summary>
    public class SeaStageLoader : MonoBehaviour
    {
        [Tooltip("Additive로 올릴 바다 씬 이름. 빌드 세팅에 등록돼 있어야 한다")]
        public string seaSceneName = "Sea";

        [Tooltip("무대가 올라온 뒤 연결해 줄 대상")]
        public CombatSession session;

        public ViewDirector viewDirector;

        [Tooltip("수동 조종 방향을 바다 무대의 조타에서 가져오게 연결한다")]
        public ShipController voyageShip;

        /// <summary>무대가 올라와 준비됐는지.</summary>
        public bool IsReady { get; private set; }

        /// <summary>올라온 무대. 씬이 다르므로 빌드 시점에는 연결할 수 없다.</summary>
        public SeaStage Stage { get; private set; }

        public bool IsStageLoaded => SceneManager.GetSceneByName(seaSceneName).isLoaded;

        private IEnumerator Start()
        {
            // 에디터에서 두 씬을 함께 열어 둔 채 재생하면 이미 올라와 있다.
            if (!IsStageLoaded)
            {
                AsyncOperation operation = SceneManager.LoadSceneAsync(seaSceneName, LoadSceneMode.Additive);
                if (operation == null)
                {
                    Debug.LogError($"[바다] 무대를 올리지 못했다: {seaSceneName} (빌드 세팅 등록 확인)");
                    yield break;
                }

                while (!operation.isDone)
                {
                    yield return null;
                }
            }

            // 무대의 부품은 씬이 올라온 뒤에야 찾을 수 있다.
            yield return null;
            Bind();
        }

        /// <summary>무대의 부품을 항해 쪽에 연결한다.</summary>
        public void Bind()
        {
            var stage = FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);
            if (stage == null)
            {
                Debug.LogError("[바다] 무대는 올라왔는데 SeaStage를 찾지 못했다.");
                return;
            }

            Stage = stage;

            // 복원한 선체부터 연결해 이번 계약에서 입은 손상과 구분한다.
            if (stage.helm != null && TryGetComponent(out PlayerFunds funds))
            {
                System.Action hullDepleted = TryGetComponent(out ContractFlow flow) ? flow.RequestForcedReturn : null;
                funds.BindHull(stage.helm, hullDepleted);
            }

            if (session != null)
            {
                session.stage = stage;
                session.summary?.BindHelm(stage.helm);
            }

            // 폭풍 진행은 바다 무대에 있고, 그걸 띄우는 쪽은 항해 씬에 있다.
            var stormTrigger = FindFirstObjectByType<StormTrigger>();
            if (stormTrigger != null)
            {
                stormTrigger.storm = stage.storm;
            }

            // 방향 주인은 하나다. 수동 조종 중 지도 위 배는 이 조타의 방향을 따른다.
            if (voyageShip != null)
            {
                voyageShip.helm = stage.helm;
            }

            // 해안선에 지도 쪽을 꽂는다. <b>값이 아니라 참조를 준다</b> —
            // 무대가 좌표를 받아 들면 그 순간 두 벌이 되고, 배가 움직여도 안 따라온다.
            // 규칙은 MapToStage 주석에 있다.
            var coastline = FindFirstObjectByType<SeaCoastline>(FindObjectsInactive.Include);
            if (coastline != null)
            {
                coastline.land = FindFirstObjectByType<LandMass>();
                coastline.voyageShip = voyageShip;

                // 띠를 매달 자리. 무대 배는 원점에서 걸어 나가므로 여기 안 매달면 띠가 뒤로 흐른다.
                coastline.stageShip = stage.helm;

                if (stage.helm == null)
                {
                    Debug.LogError("[바다] 해안선 — 무대에 배가 없다. " +
                                   "띠가 원점에 박혀 배가 멀어질수록 뒤로 흘러간다");
                }

                if (coastline.land == null)
                {
                    Debug.LogError("[바다] 해안선 — 지도에 LandMass가 없다. " +
                                   "3인칭에서 육지가 안 보이고, 배는 미끄러지는데 이유가 화면에 없다");
                }
            }

            viewDirector?.ApplyImmediate();
            IsReady = true;

            Debug.Log($"[바다] 무대 준비 완료 — 모드 {stage.Mode} / " +
                      $"시점 {(viewDirector != null ? viewDirector.Mode.ToString() : "미연결")}");
        }
    }
}
