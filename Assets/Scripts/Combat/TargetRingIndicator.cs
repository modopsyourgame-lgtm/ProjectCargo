using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 보트 위에 표적 링을 씌운다.
    ///
    /// 보트가 8 × 2.5 m라 200 m 밖에서는 몇 픽셀밖에 안 된다. 링을 월드에 두면 같이 작아지므로
    /// 화면 좌표에 그리고 최소 지름을 보장한다. 이 링이 2-5의 자동 조준 표시로 이어진다.
    /// 화면 밖 보트는 가장자리 삼각형이 맡으므로 여기서는 숨긴다.
    /// </summary>
    public class TargetRingIndicator : MonoBehaviour
    {
        public Camera targetCamera;
        public PirateSquad squad;

        [Tooltip("링이 놓일 캔버스 영역")]
        public RectTransform area;

        public List<RectTransform> rings = new List<RectTransform>();

        [Tooltip("링과 짝을 이루는 체력바 묶음. 순서가 같아야 한다")]
        public List<HealthBar> healthBars = new List<HealthBar>();

        [Tooltip("링과 짝을 이루는 거리 바 묶음. 순서가 같아야 한다")]
        public List<DistanceBar> distanceBars = new List<DistanceBar>();

        [Tooltip("갈고리 한계 거리를 읽을 대상. 거리 바가 이 값을 기준으로 찬다")]
        public BoardingSystem boarding;

        [Header("색 (명세에 없어 임시로 잡음)")]
        [Tooltip("접근 중인 보트의 링 색")]
        public Color approachingColor = new Color(1f, 1f, 1f, 0.6f);

        [Tooltip("밀착한 보트의 링 색. 접근 중과 구분되어야 한다")]
        public Color alongsideColor = new Color(1f, 0.635f, 0.227f, 1f);   // #FFA23A

        /// <summary>링 하나에 딸린 체력바. 배경·소모분·남은 체력 세 겹이다.</summary>
        [System.Serializable]
        public class HealthBar
        {
            public RectTransform root;
            public RectTransform remaining;

            [Tooltip("체력바 높이 (px)")]
            public float height = 4f;

            public void Apply(float ratio, float width, Vector2 anchoredPosition)
            {
                if (root == null)
                {
                    return;
                }

                root.gameObject.SetActive(true);
                root.sizeDelta = new Vector2(width, height);
                root.anchoredPosition = anchoredPosition;

                if (remaining != null)
                {
                    // 왼쪽을 고정하고 남은 만큼만 흰색으로 덮는다. 아래 붉은 층이 소모분이 된다.
                    remaining.sizeDelta = new Vector2(width * ratio, height);
                    remaining.anchoredPosition = new Vector2(-width * 0.5f * (1f - ratio), 0f);
                }
            }

            public void Hide()
            {
                if (root != null)
                {
                    root.gameObject.SetActive(false);
                }
            }
        }

        /// <summary>
        /// 밀착 보트가 선체에서 얼마나 벌어졌는지를 갈고리 한계 거리 대비로 채우는 바.
        ///
        /// 끊기까지 9초 남짓이 걸리는데 그동안 아무 신호가 없으면 "되고 있는지"를 알 수 없다.
        /// 가득 차는 순간이 곧 갈고리가 끊기는 순간이므로, 이 바가 조타를 계속 걸 이유가 된다.
        /// </summary>
        [System.Serializable]
        public class DistanceBar
        {
            public RectTransform root;

            [Tooltip("채움. 왼쪽을 고정하고 오른쪽으로 자란다")]
            public RectTransform fill;

            public UnityEngine.UI.Image fillImage;

            [Tooltip("바 전체 폭 (px)")]
            public float width = 80f;

            [Tooltip("바 높이 (px)")]
            public float height = 4f;

            public void Hide()
            {
                if (root != null)
                {
                    root.gameObject.SetActive(false);
                }
            }
        }

        [Tooltip("화면상 최소 지름 (px). 멀어도 이보다 작아지지 않는다")]
        public float minDiameter = 24f;

        [Tooltip("링이 감쌀 보트의 길이 (m)")]
        public float targetSize = 8f;

        [Header("거리 바")]
        [Tooltip("링 아래로 띄울 거리 (px)")]
        public float distanceBarGap = 6f;

        [Tooltip("거리 바 색. 승선 게이지와 반대 방향의 소식이라 계열을 나눈다")]
        public Color distanceColor = new Color(0.639f, 0.855f, 1f, 1f);  // #A3DAFF

        private void LateUpdate()
        {
            Refresh();
        }

        /// <summary>링 위치와 크기를 지금 상태에 맞춘다. 재생 없이 화면을 뽑을 때도 쓴다.</summary>
        public void Refresh()
        {
            if (targetCamera == null || squad == null || area == null)
            {
                return;
            }

            Vector2 areaSize = area.rect.size;
            int index = 0;

            foreach (PirateBoat boat in squad.AliveBoats)
            {
                if (index >= rings.Count)
                {
                    break;
                }

                RectTransform ring = rings[index];
                if (ring == null)
                {
                    index++;
                    continue;
                }

                Vector3 viewport = targetCamera.WorldToViewportPoint(boat.transform.position);
                bool onScreen = viewport.z > 0f
                                && viewport.x >= 0f && viewport.x <= 1f
                                && viewport.y >= 0f && viewport.y <= 1f;

                if (!onScreen)
                {
                    ring.gameObject.SetActive(false);
                    if (index < healthBars.Count) { healthBars[index].Hide(); }
                    if (index < distanceBars.Count) { distanceBars[index].Hide(); }
                    index++;
                    continue;
                }

                var position = new Vector2(
                    (viewport.x - 0.5f) * areaSize.x,
                    (viewport.y - 0.5f) * areaSize.y);
                float diameter = ScreenDiameter(boat.transform.position, areaSize.y);

                ring.gameObject.SetActive(true);
                ring.anchoredPosition = position;
                ring.sizeDelta = Vector2.one * diameter;

                // 붙은 보트와 접근 중인 보트를 색으로 가른다. 대응 수단이 다르기 때문이다.
                var image = ring.GetComponent<UnityEngine.UI.Image>();
                if (image != null)
                {
                    image.color = boat.IsAlongside ? alongsideColor : approachingColor;
                }

                if (index < healthBars.Count)
                {
                    float ratio = boat.disableDamage <= 0
                        ? 1f
                        : Mathf.Clamp01(1f - boat.Damage / (float)boat.disableDamage);

                    healthBars[index].Apply(ratio, diameter,
                        position + new Vector2(0f, diameter * 0.5f + 5f));
                }

                if (index < distanceBars.Count)
                {
                    UpdateDistanceBar(distanceBars[index], boat,
                        position - new Vector2(0f, diameter * 0.5f + distanceBarGap));
                }

                index++;
            }

            for (; index < rings.Count; index++)
            {
                if (rings[index] != null)
                {
                    rings[index].gameObject.SetActive(false);
                }

                if (index < healthBars.Count)
                {
                    healthBars[index].Hide();
                }

                if (index < distanceBars.Count)
                {
                    distanceBars[index].Hide();
                }
            }
        }

        /// <summary>
        /// 바를 현재 거리에 맞춘다. 밀착한 보트만 대상이다 —
        /// 접근 중인 보트는 아직 끊을 갈고리가 없다.
        /// </summary>
        private void UpdateDistanceBar(DistanceBar bar, PirateBoat boat, Vector2 anchoredPosition)
        {
            if (bar.root == null)
            {
                return;
            }

            float limit = boarding != null ? boarding.hookMaxDistance : 0f;
            if (limit <= 0f || squad == null || !boat.IsAlongside || boat.IsDestroyed)
            {
                bar.Hide();
                return;
            }

            bar.root.gameObject.SetActive(true);
            bar.root.sizeDelta = new Vector2(bar.width, bar.height);
            bar.root.anchoredPosition = anchoredPosition;

            float distance = squad.DistanceToHull(boat.transform.position);
            float ratio = Mathf.Clamp01(distance / limit);

            if (bar.fill != null)
            {
                // 왼쪽을 고정하고 오른쪽으로 자란다. 가득 차면 갈고리가 끊긴다.
                bar.fill.sizeDelta = new Vector2(bar.width * ratio, bar.height);
                bar.fill.anchoredPosition = new Vector2(-bar.width * 0.5f * (1f - ratio), 0f);
            }

            if (bar.fillImage != null)
            {
                bar.fillImage.color = distanceColor;
            }
        }

        /// <summary>보트가 화면에서 차지하는 지름. 최소치보다 작아지지 않는다.</summary>
        public float ScreenDiameter(Vector3 worldPosition, float areaHeight)
        {
            float distance = Vector3.Distance(targetCamera.transform.position, worldPosition);
            float worldHeightAtDistance =
                2f * distance * Mathf.Tan(targetCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);

            if (worldHeightAtDistance <= 1e-4f)
            {
                return minDiameter;
            }

            float projected = targetSize / worldHeightAtDistance * areaHeight;
            return Mathf.Max(minDiameter, projected);
        }
    }
}
