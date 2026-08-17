using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 명중·격파를 화면에 알린다.
    ///
    /// 빗나가면 아무것도 뜨지 않는다. 그 차이가 곧 명중률의 체감이 되도록 한 것이라,
    /// "빗나감" 표시를 넣으면 의도가 무너진다.
    /// </summary>
    public class CombatFeedback : MonoBehaviour
    {
        public Camera targetCamera;
        public RectTransform area;

        [Tooltip("명중 시 십자선 주변에 뜨는 X")]
        public RectTransform hitMarker;
        public float hitDuration = 0.15f;

        [Tooltip("격파 시 뜨는 더 큰 X")]
        public RectTransform killMarker;
        public float killDuration = 0.3f;

        private float hitRemaining;
        private float killRemaining;

        private void LateUpdate()
        {
            Advance(Time.deltaTime);
        }

        public void ResetFeedback()
        {
            hitRemaining = 0f;
            killRemaining = 0f;
            if (hitMarker != null) { hitMarker.gameObject.SetActive(false); }
            if (killMarker != null) { killMarker.gameObject.SetActive(false); }
        }

        /// <summary>명중했다. 조준한 화면 위치에 잠깐 X를 띄운다.</summary>
        public void ShowHit(Vector2 viewport)
        {
            if (hitMarker == null || area == null)
            {
                return;
            }

            hitMarker.gameObject.SetActive(true);
            hitMarker.anchoredPosition = ToAnchored(viewport);
            hitRemaining = hitDuration;
        }

        /// <summary>격파했다. 더 크고 오래 남는 표시를 띄운다.</summary>
        public void ShowKill(Vector3 worldPosition)
        {
            if (killMarker == null || area == null || targetCamera == null)
            {
                return;
            }

            Vector3 viewport = targetCamera.WorldToViewportPoint(worldPosition);
            killMarker.gameObject.SetActive(true);
            killMarker.anchoredPosition = ToAnchored(new Vector2(viewport.x, viewport.y));
            killRemaining = killDuration;
        }

        public void Advance(float deltaTime)
        {
            if (hitRemaining > 0f)
            {
                hitRemaining -= deltaTime;
                if (hitRemaining <= 0f && hitMarker != null)
                {
                    hitMarker.gameObject.SetActive(false);
                }
            }

            if (killRemaining > 0f)
            {
                killRemaining -= deltaTime;
                if (killRemaining <= 0f && killMarker != null)
                {
                    killMarker.gameObject.SetActive(false);
                }
            }
        }

        private Vector2 ToAnchored(Vector2 viewport)
        {
            Vector2 size = area.rect.size;
            return new Vector2((viewport.x - 0.5f) * size.x, (viewport.y - 0.5f) * size.y);
        }
    }
}
