using ProjectCargo.Combat;
using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 지도를 펴면 바다 무대의 조타 표시를 숨긴다.
    ///
    /// 타각 막대는 화면 하단 중앙 y 40~52 px, 항로 문구는 y 32~72 px에 있어 그대로 겹친다.
    /// 게다가 지도를 보는 동안 타각과 속도는 읽을 이유가 없다 — 배는 항로를 따라 알아서 간다.
    ///
    /// 판단은 MinimapView.IsFullScreen 하나로 한다. 그 값이 이미
    /// "직접 확대했거나(IsExpanded) 배속이 올라가 지도로 넘어갔거나(Mode == Map)"를 둘 다 덮는다.
    /// 두 경우를 따로 보면 한쪽만 고치는 실수가 난다.
    ///
    /// 전투 중에는 배속이 1x로 강제되고 확대도 막혀 있어 IsFullScreen이 false다 —
    /// 따로 예외를 두지 않아도 전투 화면은 예전 그대로 남는다.
    /// </summary>
    public class ShipHudGate : MonoBehaviour
    {
        public MinimapView minimap;
        public SeaStageLoader loader;

        /// <summary>지금 조타 표시가 보여야 하는 상태인지.</summary>
        public bool ShouldShow => minimap == null || !minimap.IsFullScreen;

        private void LateUpdate()
        {
            Apply();
        }

        /// <summary>지금 상태를 표시에 반영한다. 재생 없이도 돌릴 수 있게 분리했다.</summary>
        public void Apply()
        {
            SeaStage stage = loader != null ? loader.Stage : null;
            stage?.SetShipHudVisible(ShouldShow);
        }
    }
}
