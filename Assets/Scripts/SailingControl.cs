using ProjectCargo.Combat;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// A/D를 잡아 자동 항행과 수동 조종을 가른다.
    ///
    /// 손을 대는 순간 찍어 둔 항로가 사라진다. 되돌릴 수 없는 일이라 화면 가운데에 알린다 —
    /// 조용히 지우면 지도를 다시 폈을 때에야 알게 되고, 그때는 이미 늦다.
    ///
    /// 손을 떼도 자동으로 돌아오지 않는다. 다시 자동이 되려면 경유점을 새로 찍어야 하고,
    /// 그때 항로는 항구가 아니라 배가 있는 자리에서 시작한다.
    /// </summary>
    public class SailingControl : MonoBehaviour
    {
        public ShipController ship;
        public VoyageRoute route;
        public TimeAccelerator timeAccelerator;
        public CombatSession session;

        [Tooltip("자동/수동 상태를 적을 곳. 좌상단 HUD 안에 둔다")]
        public TMP_Text stateText;

        [Tooltip("항로가 취소됐음을 알리는 화면 가운데 문구. 1.6초만 뜬다")]
        public TMP_Text noticeText;

        [Tooltip("항로에서 멀어지고 있음을 알리는 문구. 그 상태가 이어지는 동안 계속 떠 있다")]
        public TMP_Text driftText;

        [Header("표시")]
        public Color autoColor = new Color(0.639f, 0.855f, 1f, 1f);    // #A3DAFF
        public Color manualColor = new Color(1f, 0.635f, 0.227f, 1f);  // #FFA23A
        public Color noticeColor = new Color(0.761f, 0.227f, 0.227f, 1f); // #C23A3A

        [Tooltip("정보 알림 색. 손해가 아니라 정리라는 뜻이라 경고색과 구분한다")]
        public Color infoColor = new Color(0.639f, 0.855f, 1f, 1f); // #A3DAFF

        [Tooltip("알림 문구가 떠 있는 시간 (초)")]
        public float noticeSeconds = 1.6f;

        [Header("항로 이탈 경고")]
        [Tooltip("목적지에서 멀어진 채로 이만큼 지나면 경고한다 (초)")]
        public float driftSecondsToWarn = 90f;

        [Tooltip("가장 가까웠던 지점에서 이만큼 멀어져야 경고한다 (unit). 선회와 역주행을 가른다")]
        public float driftDistanceToWarn = 100f;

        public Color driftColor = new Color(0.761f, 0.227f, 0.227f, 1f); // #C23A3A

        /// <summary>지금 항로에서 멀어지는 중인지. 경고가 떠 있는 조건이다.</summary>
        public bool IsDrifting { get; private set; }

        /// <summary>멀어진 채로 흐른 시간 (초).</summary>
        public float DriftSeconds { get; private set; }

        /// <summary>이번 수동 구간에서 목적지에 가장 가까웠던 거리 (unit).</summary>
        public float BestDistance { get; private set; } = float.PositiveInfinity;

        /// <summary>이번 계약에서 수동으로 전환한 횟수.</summary>
        public int ManualCount { get; private set; }

        private float noticeTimer;
        private string noticeMessage;
        private Color noticeTint;
        private bool noticeIsWarning;

        private void Update()
        {
            Advance(Time.deltaTime, ReadSteerInput());
        }

        /// <summary>
        /// 한 스텝 진행한다. 재생 없이 이탈 판정을 돌릴 수 있게 Update와 분리했다.
        /// 90초를 실제로 기다릴 수는 없으므로 검증은 여기에 시간을 직접 넣는다.
        /// </summary>
        public void Advance(float deltaTime, bool steerPressed)
        {
            noticeTimer = Mathf.Max(0f, noticeTimer - deltaTime);

            // 전투 중의 A/D는 전투 조타다. 항로를 지울 일이 아니다.
            if (session == null || session.Phase == VoyagePhase.Sailing)
            {
                if (!ship.IsDocked && steerPressed)
                {
                    GoManual();
                }
            }

            UpdateDrift(deltaTime);
            RefreshState();
            RefreshNotice();
            RefreshDrift();
        }

        /// <summary>
        /// 목적지에서 멀어지고 있는지 본다.
        ///
        /// 자동 항행 중에는 보지 않는다 — 경유점 우회는 플레이어가 추가 비용을 보고 고른 것이고,
        /// 그때마다 경고가 뜨면 정상적인 선택을 나무라는 꼴이 된다.
        ///
        /// 시간만으로 판단하면 180도 선회(60초)에도 뜬다. 가장 가까웠던 지점에서
        /// 얼마나 물러났는지를 함께 봐야 "돌리는 중"과 "반대로 가는 중"이 갈린다.
        /// </summary>
        private void UpdateDrift(float deltaTime)
        {
            if (!ship.IsManual || ship.IsDocked || ship.IsPaused)
            {
                DriftSeconds = 0f;
                IsDrifting = false;
                BestDistance = float.PositiveInfinity;
                return;
            }

            float distance = ship.DistanceToDestination;

            // 목적지에 더 가까워졌다면 그 순간 경고는 사라진다.
            if (distance < BestDistance)
            {
                BestDistance = distance;
                DriftSeconds = 0f;
                IsDrifting = false;
                return;
            }

            DriftSeconds += deltaTime;

            bool wasDrifting = IsDrifting;
            IsDrifting = DriftSeconds >= driftSecondsToWarn
                         && distance - BestDistance >= driftDistanceToWarn;

            if (IsDrifting && !wasDrifting)
            {
                Debug.Log($"[항해] 항로 이탈 경고 — 목적지까지 {distance:F0} unit / " +
                          $"가장 가까웠던 {BestDistance:F0}에서 {distance - BestDistance:F0} 멀어짐 / " +
                          $"{DriftSeconds:F0}초 지속");
            }
        }

        private void RefreshDrift()
        {
            if (driftText == null)
            {
                return;
            }

            if (driftText.gameObject.activeSelf != IsDrifting)
            {
                driftText.gameObject.SetActive(IsDrifting);
            }

            if (IsDrifting)
            {
                driftText.color = driftColor;
                driftText.text = "항로에서 멀어지고 있다";
            }
        }

        private static bool ReadSteerInput()
        {
            Keyboard keyboard = Keyboard.current;
            return keyboard != null && (keyboard.aKey.isPressed || keyboard.dKey.isPressed);
        }

        /// <summary>수동으로 넘어간다. 항로를 지우고 배속을 실시간으로 되돌린다.</summary>
        public void GoManual()
        {
            if (ship.IsManual)
            {
                return;
            }

            ManualCount++;
            int dropped = route.waypoints.Count;

            route.ClearWaypoints();
            route.ClearStartOverride();
            ship.SetManual(true);
            timeAccelerator?.SelectStep(0);

            ShowNotice("수동 조종 — 항로 취소됨", noticeColor, warning: true);

            // 수동으로 들어선 자리가 이탈 판정의 기준점이다.
            BestDistance = ship.DistanceToDestination;
            DriftSeconds = 0f;
            IsDrifting = false;

            Debug.Log($"[항해] 수동 조종 — 항로 취소 (경유점 {dropped}개 버림) / " +
                      $"배속 {(timeAccelerator != null ? timeAccelerator.Multiplier : 1f):0.#}x / " +
                      $"누적 {ManualCount}회");
        }

        /// <summary>
        /// 자동 항행으로 돌아간다. 배가 있는 자리가 새 항로의 출발점이다.
        /// 경유점을 다시 찍는 쪽(RouteEditor)에서 부른다.
        /// </summary>
        public void ResumeAuto()
        {
            if (!ship.IsManual)
            {
                return;
            }

            route.SetStartOverride(ship.transform.position);
            ship.SetManual(false);

            Debug.Log($"[항해] 자동 항행 재개 — 출발점 " +
                      $"({ship.transform.position.x:F0}, {ship.transform.position.z:F0}) / " +
                      $"남은 항로 {route.Distance:F0} unit");
        }

        private void RefreshState()
        {
            if (stateText == null)
            {
                return;
            }

            bool manual = ship.IsManual;
            stateText.color = manual ? manualColor : autoColor;
            stateText.text = manual ? "수동 조종" : "자동 항행";
        }

        /// <summary>
        /// 화면 가운데 위에 짧게 알린다.
        ///
        /// 규칙이 맞아도 보이지 않으면 버그로 읽힌다. 특히 경유점은 플레이어가 직접 찍은 것이라
        /// 말없이 사라지면 자기 조작이 씹힌 것으로 받아들인다.
        ///
        /// 경고(항로 취소)가 떠 있는 동안에는 정보 알림이 덮어쓰지 않는다 —
        /// 손실을 알리는 문구가 정리 문구에 밀려 사라지면 안 된다.
        /// </summary>
        public void ShowNotice(string message, Color tint, bool warning)
        {
            if (!warning && noticeTimer > 0f && noticeIsWarning)
            {
                return;
            }

            noticeMessage = message;
            noticeTint = tint;
            noticeIsWarning = warning;
            noticeTimer = noticeSeconds;
        }

        /// <summary>정보 알림. 손해가 아니라 정리라는 뜻이라 경고와 색이 다르다.</summary>
        public void ShowInfo(string message)
        {
            ShowNotice(message, infoColor, warning: false);
        }

        /// <summary>지금 떠 있는 알림 문구. 없으면 빈 문자열. 검증이 읽는다.</summary>
        public string ActiveNotice => noticeTimer > 0f ? noticeMessage : string.Empty;

        /// <summary>지금 떠 있는 알림 색.</summary>
        public Color ActiveNoticeColor => noticeTint;

        private void RefreshNotice()
        {
            if (noticeText == null)
            {
                return;
            }

            bool show = noticeTimer > 0f && !string.IsNullOrEmpty(noticeMessage);
            if (noticeText.gameObject.activeSelf != show)
            {
                noticeText.gameObject.SetActive(show);
            }

            if (show)
            {
                noticeText.color = noticeTint;
                noticeText.text = noticeMessage;
            }
        }
    }
}
