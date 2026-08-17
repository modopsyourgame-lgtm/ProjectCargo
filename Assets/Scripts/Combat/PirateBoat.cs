using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 해적 보트 한 척. 물리를 쓰지 않고 좌표를 직접 옮긴다.
    ///
    /// 배가 계속 움직이므로 현재 위치를 쫓으면 항상 뒤를 따라가게 된다.
    /// 그래서 매 프레임 도착 예정 지점을 다시 풀어 그쪽으로 향한다.
    /// 배보다 빠르므로(15 vs 8 m/s) 해는 항상 존재하고, 배가 선회해도 다음 프레임에 다시 잡힌다.
    /// </summary>
    public class PirateBoat : MonoBehaviour
    {
        public CombatShipController targetShip;

        [Tooltip("선체 기준 붙을 자리. 선체 옆 15 m 지점이다")]
        public Vector3 slotLocal;

        public float speed = 15f;

        [Tooltip("이 거리 안으로 들어오면 붙은 것으로 보고 슬롯에 고정한다")]
        public float arriveThreshold = 2f;

        [Tooltip("접근 중 다른 보트와 유지할 최소 간격 (m)")]
        public float minSeparation = 12f;

        [Header("밀착 상태")]
        [Tooltip("붙은 뒤 위치 오차를 되돌리는 속도 (m/s). 갈고리를 걸고 승선을 준비하느라 " +
                 "자유 기동을 포기한 상태라 아주 느리게만 보정한다")]
        public float alongsideCorrectionSpeed = 1f;

        [Tooltip("슬롯에서 이만큼 벌어지면 밀착이 풀려 처음부터 다시 접근한다")]
        public float detachDistance = 25f;

        /// <summary>선체에 받혀 무력화됐는지.</summary>
        public bool WasRammed { get; private set; }

        /// <summary>지금 선체에 닿아 있는지. 양쪽이 함께 깎이는 중이라는 뜻이다.</summary>
        public bool IsTouchingHull { get; set; }

        [Header("이탈")]
        [Tooltip("전장을 벗어났다고 볼 거리 (m)")]
        public float leaveDistance = 700f;

        /// <summary>전장을 떠나는 중인지. 약탈에 성공했거나 사기가 꺾인 상태다.</summary>
        public bool IsLeaving { get; private set; }

        /// <summary>이탈이 끝나 무대에서 빠졌는지.</summary>
        public bool HasLeft { get; private set; }

        /// <summary>이탈 사유. "약탈" 또는 "도주".</summary>
        public string LeaveReason { get; private set; }

        /// <summary>전장을 떠나기 시작한다. 목적을 이뤘거나 더 싸울 뜻이 없는 상태다.</summary>
        public void Leave(string reason)
        {
            if (IsLeaving || IsDestroyed)
            {
                return;
            }

            IsLeaving = true;
            IsAlongside = false;
            LeaveReason = reason;
            Debug.Log($"[이탈] {name} — {reason}");
        }

        [Tooltip("무력화까지 견디는 누적 손상. 소총탄이 선체·엔진·승조원에 흩어져 박히는 양이며, " +
                 "'격파에 필요한 명중 수'가 아니라 손상이 쌓여 배가 못 움직이게 되는 지점이다")]
        public int disableDamage = 22;

        /// <summary>지금까지 누적된 손상.</summary>
        public int Damage { get; private set; }

        /// <summary>손상이 한계를 넘어 무력화됐는지.</summary>
        public bool IsDestroyed => Damage >= disableDamage;

        /// <summary>슬롯에 붙어 나란히 항행 중인지.</summary>
        public bool IsAlongside { get; private set; }

        /// <summary>지금 붙어야 할 자리의 월드 좌표.</summary>
        public Vector3 SlotWorld => targetShip.transform.TransformPoint(slotLocal);

        /// <summary>슬롯까지 남은 거리.</summary>
        public float DistanceToSlot => Vector3.Distance(transform.position, SlotWorld);

        public void ResetState()
        {
            Damage = 0;
            IsAlongside = false;
            WasRammed = false;
            IsLeaving = false;
            HasLeft = false;
            LeaveReason = null;
            contactBuffer = 0f;
            IsTouchingHull = false;
        }

        /// <summary>선체에 받혔다. 260 m 선박이 8 m 스키프를 치는 것이라 예외 없이 무력화된다.</summary>
        public void Ram()
        {
            if (IsDestroyed)
            {
                return;
            }

            WasRammed = true;
            TakeDamage(disableDamage - Damage);
        }

        /// <summary>
        /// 선체에 닿아 있는 동안 계속 깎인다.
        /// 즉시 격파로 두면 스치기만 해도 사라져 손맛이 없다. 눌러 붙이는 시간이 곧 판단이 된다.
        /// </summary>
        public void ApplyContactDamage(float amount)
        {
            if (IsDestroyed)
            {
                return;
            }

            WasRammed = true;
            contactBuffer += amount;

            // 손상은 정수 단위로 쌓인다. 소수점은 다음 프레임으로 넘긴다.
            int whole = Mathf.FloorToInt(contactBuffer);
            if (whole <= 0)
            {
                return;
            }

            contactBuffer -= whole;
            TakeDamage(whole);
        }

        private float contactBuffer;

        /// <summary>손상을 누적한다. 한계를 넘으면 무력화되어 무대에서 빠진다.</summary>
        public void TakeDamage(int amount = 1)
        {
            if (IsDestroyed)
            {
                return;
            }

            Damage += amount;
            if (IsDestroyed)
            {
                gameObject.SetActive(false);
            }
        }

        /// <summary>한 스텝 움직인다. 재생 없이 추적 거동을 검증하려고 분리했다.</summary>
        public void Advance(float deltaTime, IReadOnlyList<PirateBoat> others)
        {
            if (targetShip == null)
            {
                return;
            }

            float step = speed * deltaTime;

            if (IsLeaving)
            {
                // 배에서 멀어지는 방향으로 전속. 충분히 벌어지면 무대에서 빠진다.
                Vector3 away = transform.position - targetShip.transform.position;
                away.y = 0f;
                Vector3 heading = away.sqrMagnitude < 1e-4f ? -targetShip.transform.forward : away.normalized;

                transform.position += heading * step;
                transform.rotation = Quaternion.LookRotation(heading, Vector3.up);

                if (away.magnitude >= leaveDistance)
                {
                    HasLeft = true;
                    gameObject.SetActive(false);
                }

                return;
            }

            Vector3 slot = SlotWorld;
            float distance = Vector3.Distance(transform.position, slot);

            if (IsAlongside || distance <= arriveThreshold)
            {
                IsAlongside = true;

                // 너무 벌어지면 승선을 포기하고 처음부터 다시 접근한다.
                if (distance > detachDistance)
                {
                    IsAlongside = false;
                }
                else
                {
                    // 붙은 뒤에는 배와 나란히 달리기만 한다. 슬롯을 쫓아가지 않는 게 핵심이다.
                    // 배가 선회하면 슬롯은 호를 그리는데 보트는 직진하므로, 안쪽 현측은 선체가
                    // 덮쳐 오고 바깥쪽은 원심으로 벌어진다. 이게 들이받기가 성립하는 이유다.
                    Vector3 parallelRun = targetShip.transform.forward * targetShip.CurrentSpeed;
                    Vector3 error = slot - transform.position;

                    transform.position += parallelRun * deltaTime
                                          + Vector3.ClampMagnitude(error, alongsideCorrectionSpeed * deltaTime);
                    transform.rotation = Quaternion.Euler(0f, targetShip.transform.eulerAngles.y, 0f);
                    return;
                }
            }

            Vector3 shipVelocity = targetShip.transform.forward * targetShip.CurrentSpeed;
            Vector3 aim = PredictIntercept(transform.position, slot, shipVelocity, speed);

            Vector3 toAim = aim - transform.position;
            Vector3 direction = toAim.sqrMagnitude > 1e-6f ? toAim.normalized : transform.forward;

            // 접근 중에만 서로 밀어낸다. 슬롯끼리는 60 m 이상 떨어져 있어 붙은 뒤에는 겹칠 일이 없다.
            direction = (direction + ComputeSeparation(others)).normalized;

            transform.position += direction * step;
            transform.rotation = Quaternion.LookRotation(new Vector3(direction.x, 0f, direction.z), Vector3.up);
        }

        private Vector3 ComputeSeparation(IReadOnlyList<PirateBoat> others)
        {
            if (others == null)
            {
                return Vector3.zero;
            }

            Vector3 push = Vector3.zero;
            for (int i = 0; i < others.Count; i++)
            {
                PirateBoat other = others[i];
                if (other == null || other == this || other.IsDestroyed)
                {
                    continue;
                }

                Vector3 offset = transform.position - other.transform.position;
                float distance = offset.magnitude;
                if (distance >= minSeparation || distance < 1e-4f)
                {
                    continue;
                }

                // 가까울수록 강하게 민다.
                push += offset / distance * ((minSeparation - distance) / minSeparation);
            }

            return push;
        }

        /// <summary>
        /// 일정 속도로 움직이는 목표를 향해 최단 시간에 도달하는 지점.
        /// |r + v·t| = speed·t 를 t에 대해 푼 것이다.
        /// </summary>
        public static Vector3 PredictIntercept(Vector3 from, Vector3 targetPosition, Vector3 targetVelocity, float speed)
        {
            Vector3 r = targetPosition - from;
            float a = Vector3.Dot(targetVelocity, targetVelocity) - speed * speed;
            float b = 2f * Vector3.Dot(r, targetVelocity);
            float c = Vector3.Dot(r, r);

            float t;
            if (Mathf.Abs(a) < 1e-4f)
            {
                // 속도가 같으면 1차식이 된다.
                if (Mathf.Abs(b) < 1e-6f)
                {
                    return targetPosition;
                }
                t = -c / b;
            }
            else
            {
                float discriminant = b * b - 4f * a * c;
                if (discriminant < 0f)
                {
                    return targetPosition;
                }

                float root = Mathf.Sqrt(discriminant);
                float first = (-b + root) / (2f * a);
                float second = (-b - root) / (2f * a);

                t = Mathf.Min(first, second);
                if (t < 0f)
                {
                    t = Mathf.Max(first, second);
                }
            }

            return t < 0f ? targetPosition : targetPosition + targetVelocity * t;
        }
    }
}
