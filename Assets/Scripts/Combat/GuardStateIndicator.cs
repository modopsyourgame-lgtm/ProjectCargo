using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 보안관 머리 위 상태 표시.
    /// 넷이 지금 무엇을 하는지 한눈에 보여야 "어디로 옮길까"를 판단할 수 있다.
    ///
    /// 색은 명세에 없어 임시로 잡았다 — 사격은 평상시, 이동은 화력을 잃는 중이라 가라앉은 색,
    /// 방어는 갈고리에 붙어 있음을 갈고리 링과 같은 주황으로 묶었다.
    /// </summary>
    public class GuardStateIndicator : MonoBehaviour
    {
        public SecurityGuard guard;
        public Renderer marker;

        public Color shootingColor = new Color(0.949f, 0.949f, 0.949f);   // #F2F2F2
        public Color movingColor = new Color(0.478f, 0.522f, 0.565f);     // #7A8590
        public Color defendingColor = new Color(1f, 0.635f, 0.227f);      // #FFA23A

        private MaterialPropertyBlock block;

        private void LateUpdate()
        {
            Refresh();
        }

        /// <summary>재생 없이 화면을 뽑을 때도 쓴다.</summary>
        public void Refresh()
        {
            if (guard == null || marker == null)
            {
                return;
            }

            Color color = guard.IsMoving ? movingColor
                : guard.AssignedHook != null ? defendingColor
                : shootingColor;

            block ??= new MaterialPropertyBlock();
            marker.GetPropertyBlock(block);
            block.SetColor("_BaseColor", color);
            marker.SetPropertyBlock(block);
        }
    }
}
