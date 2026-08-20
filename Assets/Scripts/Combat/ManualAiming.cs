using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// Tab으로 켜는 수동 조준. 화면 중앙 십자선 아래의 보트를 좌클릭으로 쏜다.
    ///
    /// 수동 중에는 배 조종이 잠긴다. 조타로 갈고리를 끊는 것과 직접 쏘는 것 중 하나를 골라야 하고,
    /// 그 선택이 이 단계의 핵심이다. 명중 판정은 자동 사격과 같은 곡선을 쓴다.
    /// </summary>
    public class ManualAiming : MonoBehaviour
    {
        public Camera targetCamera;
        public PirateSquad squad;
        public CombatShipController helm;

        [Tooltip("명중률 곡선과 사거리를 가져올 기준. 자동 사격과 같은 조건으로 맞춘다")]
        public SecurityGuard reference;

        public Tracer tracer;

        [Tooltip("명중·격파 표시를 맡는 곳")]
        public CombatFeedback feedback;

        [Header("조준")]
        [Tooltip("십자선에서 이 반경(뷰포트 비율) 안에 있는 보트만 표적이 된다")]
        public float aimRadius = 0.08f;

        [Tooltip("연속 사격 간격 (초). 자동보다 짧다 — 화력 차이가 아니라 클릭 조작감 때문이다")]
        public float fireInterval = 0.6f;

        /// <summary>
        /// 십자선 위치 (뷰포트 0~1). 마우스를 따라간다.
        /// 화면 중앙은 기본 위치일 뿐이고, 고정하면 선체 옆 31 m의 보트를 겨눌 수 없다.
        /// </summary>
        public Vector2 AimViewport { get; set; } = new Vector2(0.5f, 0.5f);

        [Tooltip("총구 높이. 갑판에서 쏘는 것으로 본다")]
        public float muzzleHeight = 14f;

        [Header("표시")]
        public GameObject crosshair;
        public RectTransform targetRing;
        public RectTransform area;

        [Tooltip("표적 원의 화면 지름 (px)")]
        public float targetRingDiameter = 44f;

        /// <summary>수동 조준 중인지.</summary>
        public bool IsManual { get; private set; }

        /// <summary>십자선이 잡고 있는 표적. 없으면 null.</summary>
        public PirateBoat AimTarget { get; private set; }

        public int ShotsFired { get; private set; }
        public int ShotsHit { get; private set; }

        private float cooldown;
        private System.Random random;

        public Vector3 MuzzlePosition =>
            helm != null ? helm.transform.position + Vector3.up * muzzleHeight : transform.position;

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.tabKey.wasPressedThisFrame)
            {
                SetManual(!IsManual);
            }

            Mouse mouse = Mouse.current;
            if (mouse != null && Screen.width > 0 && Screen.height > 0)
            {
                Vector2 pixels = mouse.position.ReadValue();
                AimViewport = new Vector2(pixels.x / Screen.width, pixels.y / Screen.height);
            }

            Advance(Time.deltaTime, mouse != null && mouse.leftButton.wasPressedThisFrame);
        }

        public void SetManual(bool manual)
        {
            IsManual = manual;

            if (helm != null)
            {
                helm.ControlsLocked = manual;
            }

            if (crosshair != null)
            {
                crosshair.SetActive(manual);
            }

            if (!manual)
            {
                AimTarget = null;
                if (targetRing != null)
                {
                    targetRing.gameObject.SetActive(false);
                }
            }

            Debug.Log($"[수동조준] {(manual ? "켜짐 — 조종 잠금" : "꺼짐 — 조종 복귀")}");
        }

        public void ResetAiming()
        {
            ShotsFired = 0;
            ShotsHit = 0;
            cooldown = 0f;
            random = new System.Random(1);
            SetManual(false);
        }

        /// <summary>한 스텝 진행한다. 재생 없이 검증할 수 있게 발사 입력을 인자로 받는다.</summary>
        public void Advance(float deltaTime, bool firePressed)
        {
            cooldown -= deltaTime;

            if (!IsManual)
            {
                AimTarget = null;
                return;
            }

            AimTarget = FindTargetUnderCrosshair();
            UpdateCrosshair();
            UpdateTargetRing();

            if (!firePressed || AimTarget == null || cooldown > 0f)
            {
                return;
            }

            cooldown = fireInterval;
            ShotsFired++;

            // 플레이어가 직접 겨눴으므로 거리 곡선을 적용하지 않는다.
            // 400 m에서 자동은 4%, 수동은 100%가 되어 원거리 견제라는 고유 역할이 생긴다.
            // 손상량은 자동과 같다 — 수동은 화력 수단이 아니라 표적 선택 수단이다.
            ShotsHit++;

            Vector3 hitPosition = AimTarget.transform.position;
            AimTarget.TakeDamage();
            AimTarget.GetComponent<HitFlash>()?.Flash();

            feedback?.ShowHit(AimViewport);
            if (AimTarget.IsDestroyed)
            {
                feedback?.ShowKill(hitPosition);
            }

            tracer?.Show(MuzzlePosition, hitPosition);
        }

        /// <summary>십자선에 가장 가까운 보트. 자동 사격과 달리 거리가 아니라 화면 위치로 고른다.</summary>
        public PirateBoat FindTargetUnderCrosshair()
        {
            if (targetCamera == null || squad == null || reference == null)
            {
                return null;
            }

            PirateBoat best = null;
            float bestOffset = aimRadius;

            foreach (PirateBoat boat in squad.AliveBoats)
            {
                Vector3 viewport = targetCamera.WorldToViewportPoint(boat.transform.position);
                if (viewport.z <= 0f)
                {
                    continue;
                }

                if (Vector3.Distance(MuzzlePosition, boat.transform.position) > reference.range)
                {
                    continue;
                }

                float offset = Vector2.Distance(new Vector2(viewport.x, viewport.y), AimViewport);
                if (offset < bestOffset)
                {
                    bestOffset = offset;
                    best = boat;
                }
            }

            return best;
        }

        private void UpdateCrosshair()
        {
            if (crosshair == null || area == null)
            {
                return;
            }

            var rect = crosshair.transform as RectTransform;
            if (rect == null)
            {
                return;
            }

            Vector2 size = area.rect.size;
            rect.anchoredPosition = new Vector2(
                (AimViewport.x - 0.5f) * size.x, (AimViewport.y - 0.5f) * size.y);
        }

        private void UpdateTargetRing()
        {
            if (targetRing == null || area == null)
            {
                return;
            }

            if (AimTarget == null)
            {
                targetRing.gameObject.SetActive(false);
                return;
            }

            Vector3 viewport = targetCamera.WorldToViewportPoint(AimTarget.transform.position);
            Vector2 size = area.rect.size;

            targetRing.gameObject.SetActive(true);
            targetRing.anchoredPosition = new Vector2(
                (viewport.x - 0.5f) * size.x, (viewport.y - 0.5f) * size.y);
            targetRing.sizeDelta = Vector2.one * targetRingDiameter;
        }
    }
}
