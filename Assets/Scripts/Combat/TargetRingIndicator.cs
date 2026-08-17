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

        [Tooltip("접촉 중인 보트에 씌울 굵은 링. 없으면 링 굵기가 그대로다")]
        public Sprite touchingRingSprite;

        [Tooltip("평상시 링")]
        public Sprite normalRingSprite;

        [Tooltip("거리를 읽을 대상. 선체 표면까지의 거리를 여기서 가져온다")]
        public BoardingSystem boarding;

        [Header("색 (명세에 없어 임시로 잡음)")]
        [Tooltip("접근 중인 보트의 링 색")]
        public Color approachingColor = new Color(1f, 1f, 1f, 0.6f);

        [Tooltip("밀착한 보트의 링 색. 접근 중과 구분되어야 한다")]
        public Color alongsideColor = new Color(1f, 0.635f, 0.227f, 1f);   // #FFA23A

        [Tooltip("지금 타각을 유지하면 선체에 닿을 보트")]
        public Color closingColor = new Color(0.761f, 0.227f, 0.227f, 1f); // #C23A3A

        [Tooltip("반대쪽으로 벌어지는 보트. 흐리게 둔다")]
        public Color separatingColor = new Color(1f, 0.635f, 0.227f, 0.25f);

        [Tooltip("접촉 예측. 없으면 밀착 여부만으로 색을 정한다")]
        public RamPrediction prediction;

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
        /// 밀착 보트가 선체에서 얼마나 떨어져 있는지를 양방향으로 보여 주는 바.
        ///
        /// 왼쪽 끝이 접촉(0 m), 오른쪽 끝이 끊김(한계 거리)이다. 마커가 왼쪽으로 가면 들이받는 중,
        /// 오른쪽으로 가면 갈고리를 끊는 중이다. 조타를 걸었을 때 마커가 어느 쪽으로 움직이는지가
        /// 곧 "지금 무엇을 하고 있는가"의 답이 된다 — 붉은 링은 결과만 알려 줄 뿐 진행을 못 보여줬다.
        /// </summary>
        [System.Serializable]
        public class DistanceBar
        {
            public RectTransform root;

            [Tooltip("현재 거리를 가리키는 눈금")]
            public RectTransform marker;

            public UnityEngine.UI.Image markerImage;

            [Tooltip("왼쪽 절반 (접촉 쪽)")]
            public UnityEngine.UI.Image contactSideImage;

            [Tooltip("오른쪽 절반 (끊김 쪽)")]
            public UnityEngine.UI.Image tearSideImage;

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

        [Tooltip("이 거리 안이면 마커가 붉게 점멸한다 (m)")]
        public float imminentDistance = 3f;

        [Tooltip("마커 점멸 주기 (초)")]
        public float imminentBlinkSeconds = 0.3f;

        [Tooltip("평상시 마커 색")]
        public Color markerColor = new Color(0.949f, 0.949f, 0.949f, 1f);   // #F2F2F2

        [Tooltip("접촉 직전 마커 색")]
        public Color imminentColor = new Color(0.761f, 0.227f, 0.227f, 1f); // #C23A3A

        [Tooltip("어느 쪽으로 틀어도 못 미는 보트의 바 색. 조타로 할 게 없다는 뜻이다")]
        public Color unreachableColor = new Color(0.478f, 0.522f, 0.565f, 1f); // #7A8590

        [Tooltip("접촉 쪽 절반의 평상시 색")]
        public Color contactSideColor = new Color(0.761f, 0.227f, 0.227f, 1f); // #C23A3A

        [Tooltip("끊김 쪽 절반의 평상시 색")]
        public Color tearSideColor = new Color(0.639f, 0.855f, 1f, 1f);        // #A3DAFF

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
                    image.color = ResolveColor(boat);

                    // 닿아 있는 동안은 굵게. 손상이 들어가고 있다는 걸 링 자체가 말한다.
                    Sprite wanted = boat.IsTouchingHull ? touchingRingSprite : normalRingSprite;
                    if (wanted != null && image.sprite != wanted)
                    {
                        image.sprite = wanted;
                    }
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
        /// 마커를 현재 거리에 놓는다. 밀착한 보트만 대상이다 —
        /// 접근 중인 보트는 아직 들이받을 수도 갈고리를 끊을 수도 없다.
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

            if (bar.marker != null)
            {
                // 왼쪽 끝이 0 m, 오른쪽 끝이 한계 거리다.
                bar.marker.anchoredPosition = new Vector2((ratio - 0.5f) * bar.width, 0f);
            }

            // 좌우 어느 쪽으로 틀어도 못 미는 자리면 바 전체를 죽인다.
            bool unreachable = prediction != null && !prediction.CanReachWithAnyRudder(boat);

            if (bar.contactSideImage != null)
            {
                bar.contactSideImage.color = unreachable ? unreachableColor : contactSideColor;
            }

            if (bar.tearSideImage != null)
            {
                bar.tearSideImage.color = unreachable ? unreachableColor : tearSideColor;
            }

            if (bar.markerImage != null)
            {
                bar.markerImage.color = unreachable ? unreachableColor : ResolveMarkerColor(distance);
            }
        }

        /// <summary>닿기 직전이면 마커가 붉게 점멸한다.</summary>
        private Color ResolveMarkerColor(float distance)
        {
            if (distance > imminentDistance)
            {
                return markerColor;
            }

            float phase = imminentBlinkSeconds <= 0f
                ? 1f
                : Mathf.PingPong(Time.unscaledTime * (2f / imminentBlinkSeconds), 1f);

            return Color.Lerp(markerColor, imminentColor, phase);
        }

        /// <summary>
        /// 링 색으로 "지금 틀면 어떻게 되는지"를 알린다.
        /// 접근 중 → 흰색 / 밀착 → 주황 / 이대로 두면 닿음 → 붉은색 / 벌어짐 → 흐린 주황.
        /// </summary>
        private Color ResolveColor(PirateBoat boat)
        {
            if (!boat.IsAlongside)
            {
                return approachingColor;
            }

            if (prediction == null)
            {
                return alongsideColor;
            }

            return prediction.Evaluate(boat) switch
            {
                RamPrediction.Outlook.Closing => closingColor,
                RamPrediction.Outlook.Separating => separatingColor,
                _ => alongsideColor,
            };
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
