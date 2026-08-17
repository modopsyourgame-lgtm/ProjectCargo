using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 보안관 넷의 상태를 화면 좌표의 작은 점으로 보여준다.
    ///
    /// 월드에 두면 1.2 m 표시가 3 px이라 보이지 않는다. 화면 좌표로 옮기되
    /// 다른 표시를 가리지 않게 8 px 점 하나로만 둔다. 색이 곧 상태다.
    /// </summary>
    public class GuardStatusIndicator : MonoBehaviour
    {
        public Camera targetCamera;
        public SecurityTeam team;
        public RectTransform area;

        public List<Image> dots = new List<Image>();

        [Tooltip("보안관 머리 위로 띄울 높이 (px)")]
        public float verticalOffset = 14f;

        [Header("상태 색")]
        public Color shootingColor = new Color(0.949f, 0.949f, 0.949f);   // #F2F2F2
        public Color movingColor = new Color(0.478f, 0.522f, 0.565f);     // #7A8590
        public Color defendingColor = new Color(1f, 0.635f, 0.227f);      // #FFA23A

        private void LateUpdate()
        {
            Refresh();
        }

        /// <summary>재생 없이 화면을 뽑을 때도 쓴다.</summary>
        public void Refresh()
        {
            if (targetCamera == null || team == null || area == null)
            {
                return;
            }

            Vector2 size = area.rect.size;

            for (int i = 0; i < dots.Count; i++)
            {
                Image dot = dots[i];
                SecurityGuard guard = i < team.guards.Count ? team.guards[i] : null;

                if (dot == null)
                {
                    continue;
                }

                if (guard == null || !guard.gameObject.activeSelf)
                {
                    dot.gameObject.SetActive(false);
                    continue;
                }

                Vector3 viewport = targetCamera.WorldToViewportPoint(guard.transform.position);
                if (viewport.z <= 0f || viewport.x < 0f || viewport.x > 1f || viewport.y < 0f || viewport.y > 1f)
                {
                    dot.gameObject.SetActive(false);
                    continue;
                }

                dot.gameObject.SetActive(true);
                dot.rectTransform.anchoredPosition = new Vector2(
                    (viewport.x - 0.5f) * size.x,
                    (viewport.y - 0.5f) * size.y + verticalOffset);

                dot.color = guard.IsMoving ? movingColor
                    : guard.AssignedHook != null ? defendingColor
                    : shootingColor;
            }
        }
    }
}
