using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 갈고리가 걸렸음을 화면으로 알린다.
    ///
    /// 게이지는 선체 옆에 붙어 있어 시선이 다른 곳에 있으면 놓친다.
    /// 그래서 발생 순간에 문구를 띄우고, 화면 밖이면 가장자리에 마커를 남긴다.
    /// 보트 마커(삼각형)와 달리 마름모를 써서 "적"이 아니라 "승선 지점"임을 구분한다.
    /// </summary>
    public class BoardingAlert : MonoBehaviour
    {
        public Camera targetCamera;
        public BoardingSystem boarding;
        public RectTransform area;

        [Tooltip("갈고리마다 한 줄씩. 최대 4줄이 세로로 쌓인다")]
        public List<TMP_Text> bannerLines = new List<TMP_Text>();

        [Tooltip("줄 하나의 배경. 켜고 끄는 대상이다")]
        public List<GameObject> bannerRows = new List<GameObject>();

        [Tooltip("화면 밖 갈고리를 가리키는 마커. 갈고리 수만큼 필요하다")]
        public List<RectTransform> markers = new List<RectTransform>();

        public float edgeMargin = 60f;
        public float bottomReserve = 80f;

        [Tooltip("화면 위쪽에 비워 둘 높이 (px). 선체 표시 위로 마커가 올라오지 않게 한다")]
        public float topReserve = 96f;

        [Tooltip("승선 시도 문구 색")]
        public Color noticeColor = new Color(1f, 0.635f, 0.227f, 1f);    // #FFA23A

        [Header("갈고리 끊김 알림")]
        [Tooltip("끊긴 뒤 이 시간 동안 문구를 띄운다 (초)")]
        public float tornOffNoticeSeconds = 1.6f;

        [Tooltip("끊김 알림 색. 승선 시도와 반대되는 소식이라 구분한다")]
        public Color tornOffColor = new Color(0.639f, 0.855f, 1f, 1f);   // #A3DAFF



        private void LateUpdate()
        {
            Refresh(Time.deltaTime);
        }

        public void ResetAlert()
        {
            foreach (GameObject row in bannerRows)
            {
                if (row != null) { row.SetActive(false); }
            }

            foreach (RectTransform marker in markers)
            {
                if (marker != null) { marker.gameObject.SetActive(false); }
            }
        }

        /// <summary>재생 없이 화면을 뽑을 때도 쓴다.</summary>
        public void Refresh(float deltaTime)
        {
            if (boarding == null || targetCamera == null || area == null)
            {
                return;
            }

            UpdateBanner();
            UpdateMarkers();
        }

        /// <summary>
        /// 걸려 있는 갈고리를 한 줄씩 나열한다. 방향만 적는다 —
        /// 게이지는 갈고리 지점에 뜨므로 여기서 되풀이하지 않는다.
        /// </summary>
        private void UpdateBanner()
        {
            int line = 0;

            // 방금 끊어낸 갈고리를 맨 위에 잠깐 알린다. 조타가 통했다는 신호라
            // 승선 시도보다 먼저 읽혀야 한다.
            if (boarding.SecondsSinceTornOff < tornOffNoticeSeconds && bannerRows.Count > 0)
            {
                bannerRows[0].SetActive(true);
                if (bannerLines.Count > 0 && bannerLines[0] != null)
                {
                    bannerLines[0].text = boarding.LastTornOffLabel;
                    bannerLines[0].color = tornOffColor;
                }

                line++;
            }

            foreach (BoardingHook hook in boarding.hooks)
            {
                if (line >= bannerRows.Count)
                {
                    break;
                }

                if (hook == null || !hook.IsActive)
                {
                    continue;
                }

                bannerRows[line].SetActive(true);
                if (line < bannerLines.Count && bannerLines[line] != null)
                {
                    Vector3 local = boarding.ship.transform.InverseTransformPoint(hook.transform.position);
                    bannerLines[line].text = $"승선 시도  {BoardingSystem.SideLabel(local)}";
                    bannerLines[line].color = noticeColor;
                }

                line++;
            }

            for (; line < bannerRows.Count; line++)
            {
                if (bannerRows[line] != null) { bannerRows[line].SetActive(false); }
            }
        }

        private void UpdateMarkers()
        {
            Vector2 size = area.rect.size;
            float halfWidth = size.x * 0.5f - edgeMargin;
            float halfHeight = size.y * 0.5f - edgeMargin;
            int index = 0;

            foreach (BoardingHook hook in boarding.hooks)
            {
                if (index >= markers.Count)
                {
                    break;
                }

                RectTransform marker = markers[index];
                if (marker == null || hook == null || !hook.IsActive)
                {
                    if (marker != null) { marker.gameObject.SetActive(false); }
                    index++;
                    continue;
                }

                Vector3 viewport = targetCamera.WorldToViewportPoint(hook.transform.position);
                bool onScreen = viewport.z > 0f
                                && viewport.x >= 0f && viewport.x <= 1f
                                && viewport.y >= 0f && viewport.y <= 1f;

                if (onScreen)
                {
                    marker.gameObject.SetActive(false);
                    index++;
                    continue;
                }

                Vector2 direction = new Vector2(viewport.x, viewport.y) - new Vector2(0.5f, 0.5f);
                if (viewport.z < 0f) { direction = -direction; }
                if (direction.sqrMagnitude < 1e-8f) { direction = Vector2.up; }

                Vector2 pixels = new Vector2(direction.x * size.x, direction.y * size.y);
                float limitY = direction.y >= 0f
                    ? Mathf.Max(1f, halfHeight - topReserve)
                    : Mathf.Max(1f, halfHeight - bottomReserve);
                float scaleX = Mathf.Abs(pixels.x) < 1e-4f ? float.PositiveInfinity : halfWidth / Mathf.Abs(pixels.x);
                float scaleY = Mathf.Abs(pixels.y) < 1e-4f ? float.PositiveInfinity : limitY / Mathf.Abs(pixels.y);

                marker.gameObject.SetActive(true);
                marker.anchoredPosition = pixels * Mathf.Min(scaleX, scaleY);
                index++;
            }

            for (; index < markers.Count; index++)
            {
                if (markers[index] != null) { markers[index].gameObject.SetActive(false); }
            }
        }
    }
}
