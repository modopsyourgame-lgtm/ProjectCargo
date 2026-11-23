using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 선체 내구도가 계약 한 판을 통틀어 하나뿐인 자원인지 확인한다.
    ///
    /// 전에는 전투가 시작될 때마다 100으로 되돌아갔다. 그래서 무엇으로 깎아도
    /// 다음 전투에서 지워졌고, 수리비 칸은 계약 내내 $0이었다.
    /// 폭풍이 들어오려면 손상이 계약 끝까지 남아 있어야 한다.
    /// </summary>
    public static class HullCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "선체검증";
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        [MenuItem("Tools/Voyage/Run Hull Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Additive);

            var summary = Object.FindFirstObjectByType<ContractSummary>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var flow = Object.FindFirstObjectByType<ContractFlow>();
            var stage = Object.FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);

            if (summary == null || ledger == null || flow == null || stage == null || stage.helm == null)
            {
                Debug.LogError("[선체검증] 컴포넌트를 찾지 못했다.");
                return;
            }

            CombatShipController helm = stage.helm;
            summary.helm = helm;

            CheckSurvivesCombat(summary, helm, stage);
            CheckLedger(summary, ledger, helm, stage);
            CheckBreach(flow, helm, stage);
        }

        /// <summary>전투를 두 번 치러도 손상이 지워지지 않아야 한다.</summary>
        private static void CheckSurvivesCombat(
            ContractSummary summary, CombatShipController helm, SeaStage stage)
        {
            helm.RestoreHull();
            summary.ResetContract();
            float start = helm.HullIntegrity;

            // 첫 전투에서 15 깎는다.
            stage.BeginCombat();
            helm.ResetToCruise();
            float afterReset = helm.HullIntegrity;
            helm.TakeHullDamage(15f);
            summary.Advance(0.1f);
            stage.EndCombat();

            float afterFirst = helm.HullIntegrity;

            // 둘째 전투가 시작돼도 되돌아가면 안 된다.
            stage.BeginCombat();
            helm.ResetToCruise();
            float afterSecondStart = helm.HullIntegrity;
            helm.TakeHullDamage(10f);
            summary.Advance(0.1f);
            stage.EndCombat();

            Verdict.Say(Tag,
                $"계약 시작 {start:F0} / 전투 시작 직후 {afterReset:F0} / " +
                $"15 맞은 뒤 {afterFirst:F0} / 둘째 전투 시작 직후 {afterSecondStart:F0}",
                Mathf.Approximately(afterSecondStart, afterFirst),
                Mathf.Approximately(afterSecondStart, afterFirst) ? null : "되돌아갔다");

            Verdict.Say(Tag,
                $"최종 선체 {helm.HullIntegrity:F0} (기대 75) / " +
                $"누적 손상 {summary.TotalHullDamage:F0} (기대 25)",
                Mathf.Abs(summary.TotalHullDamage - 25f) < 0.01f);
        }

        /// <summary>손상량의 수리 견적과 계약 정산을 각각 확인한다.</summary>
        private static void CheckLedger(
            ContractSummary summary, ContractLedger ledger, CombatShipController helm, SeaStage stage)
        {
            float expected = summary.TotalHullDamage * ledger.repairPerHullDamage;
            Verdict.Say(Tag,
                $"수리비 — 손상 {summary.TotalHullDamage:F0} × " +
                $"${ledger.repairPerHullDamage:F0} = {ContractLedger.FormatAmount(-ledger.RepairCost(summary.TotalHullDamage))}",
                Mathf.Abs(ledger.RepairCost(summary.TotalHullDamage) - expected) < 0.01f
                && Mathf.Approximately(ledger.Net, ledger.Shipping - ledger.RaidLoss - ledger.Fuel - ledger.Crew - ledger.Jettison));

            // 전투 밖에서 입은 손상은 따로 셈해 둔다. 폭풍이 여기로 들어온다.
            helm.RestoreHull();
            summary.ResetContract();
            helm.TakeHullDamage(8f);
            summary.Advance(0.1f);

            Verdict.Say(Tag,
                $"전투 밖 손상 — 누적 {summary.TotalHullDamage:F0} / " +
                $"그중 전투 밖 {summary.StormHullDamage:F0} (기대 8)",
                Mathf.Abs(summary.StormHullDamage - 8f) < 0.01f);
        }

        /// <summary>선체가 0이 되면 이미 있는 파손 경로를 탄다.</summary>
        private static void CheckBreach(
            ContractFlow flow, CombatShipController helm, SeaStage stage)
        {
            helm.RestoreHull();
            flow.summary.ResetContract();
            stage.BeginCombat();
            helm.ResetToCruise();

            var resolution = Object.FindFirstObjectByType<CombatResolution>(FindObjectsInactive.Include);
            resolution.ResetResolution();

            helm.TakeHullDamage(helm.maxHullIntegrity);
            resolution.Advance(0.1f);

            Verdict.Say(Tag,
                $"선체 0 — 내구도 {helm.HullIntegrity:F0} / " +
                $"파손 판정 {resolution.HullBreached} / 결말 \"{resolution.Outcome}\"",
                resolution.HullBreached && resolution.IsFinished);

            stage.EndCombat();
            flow.BeginNextContract();

            Verdict.Say(Tag,
                $"수리하지 않고 계약 재시작 — 선체 {helm.HullIntegrity:F0} / 이번 계약 손상 {flow.summary.TotalHullDamage:F0}",
                helm.HullIntegrity == 0f && flow.summary.TotalHullDamage == 0f);
        }
    }
}
