using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 바다 무대의 화면 표시가 상황에 맞게 켜지고 꺼지는지 확인한다.
    ///
    /// 두 가지를 본다.
    ///   1. 항해 중에 전투 UI가 실제로 사라지는가 (그동안 연결이 빠져 계속 떠 있었다)
    ///   2. 지도를 펴면 조타 막대가 사라지고 3인칭으로 돌아오면 다시 나오는가
    /// </summary>
    public static class SeaHudCheck
    {
        [MenuItem("Tools/Voyage/Run Sea Hud Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Single);

            var stage = Object.FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);
            if (stage == null)
            {
                Debug.LogError("[화면검증] SeaStage를 찾지 못했다.");
                return;
            }

            CheckWiring(stage);
            CheckCombatToggle(stage);
            CheckShipHudToggle(stage);
        }

        private static void CheckWiring(SeaStage stage)
        {
            bool combatOk = stage.combatHud != null;
            bool shipOk = stage.shipHud != null;

            Debug.Log($"[화면검증] 연결 — combatHud {(combatOk ? stage.combatHud.name : "비어 있음")} / " +
                      $"shipHud {(shipOk ? stage.shipHud.name : "비어 있음")} / " +
                      $"{(combatOk && shipOk ? "통과" : "실패")}");

            if (combatOk)
            {
                Debug.Log($"[화면검증] 전투 전용 묶음 자식 — {string.Join(", ", Children(stage.combatHud))}");
            }

            if (shipOk)
            {
                Debug.Log($"[화면검증] 배 상태 묶음 자식 — {string.Join(", ", Children(stage.shipHud))}");
            }
        }

        /// <summary>항해 중에는 전투 UI가 하나도 살아 있으면 안 된다.</summary>
        private static void CheckCombatToggle(SeaStage stage)
        {
            // 씬을 연 직후 상태 그대로를 먼저 본다. 재생하면 Awake의 ApplyMode가 꺼 주지만,
            // 저장된 상태 자체가 꺼져 있어야 씬을 열어 본 화면과 실제가 어긋나지 않는다.
            bool savedHidden = !stage.combatHud.activeSelf;
            Debug.Log($"[화면검증] 저장된 상태 — 전투 UI 꺼짐 {savedHidden} / " +
                      $"{(savedHidden ? "통과" : "실패")}");

            // EndCombat은 이미 항해 중이면 즉시 반환한다. 실제 경로를 타려면 전투부터 들어가야 한다.
            stage.BeginCombat();
            stage.EndCombat();

            int sailingAlive = CountActive(stage.combatHud);
            bool sailingHidden = !stage.combatHud.activeSelf && sailingAlive == 0;

            Debug.Log($"[화면검증] 전투 뒤 항해 복귀 — 묶음 활성 {stage.combatHud.activeSelf} / " +
                      $"화면에 살아 있는 자식 {sailingAlive}개 / {(sailingHidden ? "통과" : "실패")}");

            stage.BeginCombat();
            int combatAlive = CountActive(stage.combatHud);
            bool combatShown = stage.combatHud.activeSelf && combatAlive > 0;

            Debug.Log($"[화면검증] 전투 중 전투 UI — 묶음 활성 {stage.combatHud.activeSelf} / " +
                      $"살아 있는 자식 {combatAlive}개 / {(combatShown ? "통과" : "실패")}");

            stage.EndCombat();
        }

        /// <summary>지도에서는 숨고 3인칭에서는 보인다. 전투 중에는 건드리지 않는다.</summary>
        private static void CheckShipHudToggle(SeaStage stage)
        {
            stage.SetShipHudVisible(false);
            bool hidden = !stage.shipHud.activeSelf;

            stage.SetShipHudVisible(true);
            bool shown = stage.shipHud.activeSelf;

            Debug.Log($"[화면검증] 조타 표시 — 지도에서 숨김 {hidden} / 3인칭에서 표시 {shown} / " +
                      $"{(hidden && shown ? "통과" : "실패")}");

            // 전투에 들어가도 조타 표시는 남아야 한다. 타각은 전투 조작 그 자체다.
            stage.BeginCombat();
            bool survivesCombat = stage.shipHud.activeSelf;
            Debug.Log($"[화면검증] 전투 중 조타 표시 유지 — {survivesCombat} / " +
                      $"{(survivesCombat ? "통과" : "실패")}");
            stage.EndCombat();
        }

        private static int CountActive(GameObject holder)
        {
            int count = 0;
            foreach (Transform child in holder.transform)
            {
                if (child.gameObject.activeInHierarchy)
                {
                    count++;
                }
            }

            return count;
        }

        private static List<string> Children(GameObject holder)
        {
            var names = new List<string>();
            foreach (Transform child in holder.transform)
            {
                names.Add(child.name);
            }

            return names;
        }
    }
}
