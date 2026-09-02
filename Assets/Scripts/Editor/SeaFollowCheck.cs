using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 바다 평면이 배를 놓치지 않는지 확인한다.
    ///
    /// 앞서 "배가 평면 밖으로 나갈 수 있다"고 의심했는데 틀렸다 — SeaFollow가 이미 붙어 있었다.
    /// 의심을 사실로 바꾸려면 재 봐야 한다는 걸 다시 확인한 셈이라, 그 측정을 여기 남긴다.
    ///
    /// 계약 한 판만큼(전투 세 판 × 100여 초) 최고 속도로 몰아 보고,
    /// 배가 평면 중심에서 얼마나 벗어나는지 최댓값을 잰다.
    /// </summary>
    public static class SeaFollowCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "바다검증";

        [MenuItem("Tools/Voyage/Run Sea Follow Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Single);

            var stage = Object.FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);
            var follow = Object.FindFirstObjectByType<SeaFollow>(FindObjectsInactive.Include);
            if (stage == null || follow == null || stage.helm == null)
            {
                Debug.LogError("[바다검증] 무대나 바다 평면을 찾지 못했다.");
                return;
            }

            float size = follow.transform.localScale.x * 10f;
            Verdict.Say(Tag,
                $"평면 {size:F0}×{size:F0} m / 따라다니는 대상 " +
                $"{(follow.target != null ? follow.target.name : "없음")}",
                follow.target == stage.helm.transform);

            CombatShipController helm = stage.helm;
            stage.BeginCombat();
            helm.RestoreHull();
            helm.ResetToCruise();

            float worst = 0f;
            float travelled = 0f;

            // 전투 세 판 남짓. 끝까지 최대 타각으로 돌려 가장 크게 벗어나는 경우를 만든다.
            for (int i = 0; i < 3000; i++)
            {
                helm.SetRudderInput(i % 400 < 200 ? 1f : -1f);
                helm.Advance(0.1f);
                travelled += helm.CurrentSpeed * 0.1f;

                follow.Apply();
                Vector3 shipFlat = new Vector3(helm.transform.position.x, 0f, helm.transform.position.z);
                Vector3 seaFlat = new Vector3(follow.transform.position.x, 0f, follow.transform.position.z);
                worst = Mathf.Max(worst, Vector3.Distance(shipFlat, seaFlat));
            }

            stage.EndCombat();

            Verdict.Say(Tag,
                $"300초 최대 타각 항주 — 이동 {travelled:F0} m / " +
                $"배가 평면 중심에서 벗어난 최대 거리 {worst:F2} m / " +
                $"평면 반경 {size / 2f:F0} m",
                worst < size / 2f);
        }
    }
}
