using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 승선 게이지를 화면 좌표에 그린다.
    ///
    /// 월드에 두면 카메라가 300 m 밖이라 4 m 게이지가 10 px밖에 안 돼 읽히지 않는다.
    /// 표적 링과 같은 방식 — 월드 위치를 화면에 투영하고 크기는 화면 기준으로 고정한다.
    /// 월드에는 갈고리 지점을 알리는 링만 남는다.
    /// </summary>
    public class HookGaugeIndicator : MonoBehaviour
    {
        public Camera targetCamera;
        public BoardingSystem boarding;
        public RectTransform area;

        public List<Gauge> gauges = new List<Gauge>();

        [Tooltip("갈고리 지점보다 이만큼 위에 띄운다 (px)")]
        public float verticalOffset = 26f;

        [Tooltip("이 비율을 넘으면 경고색으로 바뀐다")]
        public float dangerThreshold = 0.7f;

        public Color lowColor = new Color(1f, 0.635f, 0.227f);
        public Color dangerColor = new Color(0.761f, 0.227f, 0.227f);

        /// <summary>
        /// 게이지 하나. 배경·채움·방어 인원 숫자로 이뤄진다.
        /// 거리 바는 여기 있지 않다 — 갈고리를 안 건 보트도 들이받을 수 있어야 해서
        /// 밀착한 모든 보트에 붙도록 표적 링 쪽으로 옮겼다.
        /// </summary>
        [System.Serializable]
        public class Gauge
        {
            public RectTransform root;
            public RectTransform fill;
            public Image fillImage;
            public TMP_Text defenderLabel;
            public float width = 80f;
            public float height = 8f;
        }

        private void LateUpdate()
        {
            Refresh();
        }

        /// <summary>재생 없이 화면을 뽑을 때도 쓴다.</summary>
        public void Refresh()
        {
            if (targetCamera == null || boarding == null || area == null)
            {
                return;
            }

            Vector2 size = area.rect.size;

            for (int i = 0; i < gauges.Count; i++)
            {
                Gauge gauge = gauges[i];
                BoardingHook hook = i < boarding.hooks.Count ? boarding.hooks[i] : null;

                if (gauge?.root == null)
                {
                    continue;
                }

                if (hook == null || !hook.IsActive)
                {
                    gauge.root.gameObject.SetActive(false);
                    continue;
                }

                Vector3 viewport = targetCamera.WorldToViewportPoint(hook.transform.position);
                bool onScreen = viewport.z > 0f
                                && viewport.x >= 0f && viewport.x <= 1f
                                && viewport.y >= 0f && viewport.y <= 1f;

                if (!onScreen)
                {
                    // 화면 밖 갈고리는 가장자리 마커가 맡는다.
                    gauge.root.gameObject.SetActive(false);
                    continue;
                }

                gauge.root.gameObject.SetActive(true);
                gauge.root.anchoredPosition = new Vector2(
                    (viewport.x - 0.5f) * size.x,
                    (viewport.y - 0.5f) * size.y + verticalOffset);

                float ratio = hook.Progress / 100f;
                if (gauge.fill != null)
                {
                    gauge.fill.sizeDelta = new Vector2(gauge.width * ratio, gauge.height);
                    gauge.fill.anchoredPosition = new Vector2(-gauge.width * 0.5f * (1f - ratio), 0f);
                }

                if (gauge.fillImage != null)
                {
                    gauge.fillImage.color = ratio >= dangerThreshold ? dangerColor : lowColor;
                }

                if (gauge.defenderLabel != null)
                {
                    gauge.defenderLabel.text = hook.Defenders > 0 ? hook.Defenders.ToString() : "-";
                }
            }
        }
    }
}
