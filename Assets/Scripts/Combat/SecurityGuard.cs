using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 갑판 위 보안관 한 명. 사거리 안의 가장 가까운 보트를 자동으로 조준해 쏜다.
    ///
    /// 발사체를 날리지 않고 즉시 명중 판정한다(히트스캔). 궤적선은 결과를 보여주는 표시일 뿐이라,
    /// 총알이 날아가는 동안 표적이 움직여 빗나가는 일은 생기지 않는다.
    /// </summary>
    public class SecurityGuard : MonoBehaviour
    {
        [Header("사격 (명세 지정)")]
        public float range = 400f;
        public float fireInterval = 1.2f;

        [Tooltip("이 거리 안에서는 명중률 100%")]
        public float fullAccuracyRange = 200f;

        [Tooltip("최대 사거리에서의 명중률")]
        public float accuracyAtMaxRange = 0.5f;

        [Tooltip("총구 위치를 캡슐 중심보다 얼마나 올릴지 (m)")]
        public float muzzleHeight = 0.6f;

        [Tooltip("켜면 밀착한 보트를 자동 사격 대상에서 뺀다. 접근 중 견제가 자동의 역할이다")]
        public bool skipAlongsideBoats = true;

        public Tracer tracer;

        [Header("사격 각도")]
        [Tooltip("배 기준 좌표를 계산할 기준. 보통 화물선 Transform")]
        public Transform ship;

        [Tooltip("켜면 자기가 선 현측만 쏜다. 반대편 표적은 조준하지 않는다")]
        public bool restrictToOwnSide = true;

        [Tooltip("-1이면 좌현, +1이면 우현")]
        public float sideSign = 1f;

        [Tooltip("이 z(배 기준)보다 뒤에 있는 표적은 선미로 보고 후미 보안관이 좌우 없이 맡는다")]
        public float sternCoverageZ = -130f;

        [Tooltip("이 보안관이 후미에 서 있는지")]
        public bool isAft;

        [Header("이동")]
        [Tooltip("갑판 위 이동 속도 (m/s)")]
        public float moveSpeed = 5f;

        [Tooltip("원래 서 있던 자리 (배 기준 좌표). 갈고리 대응이 끝나면 여기로 돌아온다")]
        public Vector3 postLocal;

        /// <summary>지금 막고 있는 갈고리. 없으면 null.</summary>
        public BoardingHook AssignedHook { get; set; }

        /// <summary>
        /// 갑판을 이동 중인지. 이동 중에는 쏘지 않는다 —
        /// 옮기면 화력을 잃는다는 대가가 있어야 "막을까, 계속 쏠까"가 판단이 된다.
        /// </summary>
        public bool IsMoving { get; private set; }

        /// <summary>배 기준 목표 지점으로 한 스텝 이동한다.</summary>
        public void MoveToward(Vector3 targetLocal, float deltaTime)
        {
            Vector3 current = transform.localPosition;
            float distance = Vector3.Distance(current, targetLocal);

            IsMoving = distance > 0.1f;
            if (!IsMoving)
            {
                return;
            }

            transform.localPosition = Vector3.MoveTowards(current, targetLocal, moveSpeed * deltaTime);
        }

        /// <summary>
        /// 이 표적을 조준할 수 있는지.
        /// 사거리 400 m가 선체 260 m보다 길어 각도 제한이 없으면 네 명 모두가 모든 표적을 쏜다.
        /// 그러면 어디에 세우든 결과가 같아져 배치가 판단이 되지 않는다.
        /// </summary>
        public bool CanEngage(Vector3 targetPosition)
        {
            if (!restrictToOwnSide || ship == null)
            {
                return true;
            }

            Vector3 local = ship.InverseTransformPoint(targetPosition);

            // 선미 뒤쪽은 좌우 구분이 의미 없어 후미 둘이 나눠 맡는다.
            if (local.z < sternCoverageZ)
            {
                return isAft;
            }

            return local.x * sideSign > 0f;
        }

        /// <summary>지금 조준 중인 표적. 사거리 안에 아무도 없으면 null.</summary>
        public PirateBoat CurrentTarget { get; private set; }

        public int ShotsFired { get; private set; }
        public int ShotsHit { get; private set; }

        /// <summary>다음 발사까지 남은 시간 (초).</summary>
        public float TimeUntilNextShot { get; private set; }

        public Vector3 MuzzlePosition => transform.position + Vector3.up * muzzleHeight;

        public void ResetGuard()
        {
            CurrentTarget = null;
            ShotsFired = 0;
            ShotsHit = 0;
            TimeUntilNextShot = 0f;
        }

        /// <summary>거리에 따른 명중률. 200 m까지 100%, 400 m에서 50%로 선형이다.</summary>
        public float HitChance(float distance)
        {
            if (distance <= fullAccuracyRange)
            {
                return 1f;
            }

            if (distance >= range)
            {
                return accuracyAtMaxRange;
            }

            float t = (distance - fullAccuracyRange) / (range - fullAccuracyRange);
            return Mathf.Lerp(1f, accuracyAtMaxRange, t);
        }

        /// <summary>사거리 안에서 가장 가까운 보트. 없으면 null.</summary>
        public PirateBoat FindNearest(PirateSquad squad)
        {
            if (squad == null)
            {
                return null;
            }

            PirateBoat nearest = null;
            float nearestDistance = float.PositiveInfinity;

            foreach (PirateBoat boat in squad.AliveBoats)
            {
                // 붙은 보트는 자동 사격 대상이 아니다. 그쪽은 갈고리와 게이지로 다루고,
                // 직접 쏘고 싶으면 플레이어가 수동 조준으로 골라야 한다.
                if (skipAlongsideBoats && boat.IsAlongside)
                {
                    continue;
                }

                float distance = Vector3.Distance(MuzzlePosition, boat.transform.position);
                if (distance > range || distance >= nearestDistance)
                {
                    continue;
                }

                if (!CanEngage(boat.transform.position))
                {
                    continue;
                }

                nearest = boat;
                nearestDistance = distance;
            }

            return nearest;
        }

        /// <summary>한 스텝 진행한다. 난수를 밖에서 받아 검증이 같은 결과를 내게 한다.</summary>
        public void Advance(float deltaTime, PirateSquad squad, System.Random random)
        {
            TimeUntilNextShot -= deltaTime;

            // 갑판을 옮기는 중에는 조준도 사격도 하지 않는다.
            if (IsMoving)
            {
                CurrentTarget = null;
                return;
            }

            CurrentTarget = FindNearest(squad);

            if (CurrentTarget == null || TimeUntilNextShot > 0f)
            {
                return;
            }

            TimeUntilNextShot = fireInterval;
            ShotsFired++;

            float distance = Vector3.Distance(MuzzlePosition, CurrentTarget.transform.position);
            bool hit = random.NextDouble() < HitChance(distance);

            if (hit)
            {
                ShotsHit++;
                CurrentTarget.TakeDamage();
                CurrentTarget.GetComponent<HitFlash>()?.Flash();
            }

            if (tracer != null)
            {
                tracer.Show(MuzzlePosition, CurrentTarget.transform.position);
            }
        }
    }
}
