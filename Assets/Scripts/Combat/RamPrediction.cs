using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 지금 타각을 유지하면 어느 보트가 선체에 닿을지 앞당겨 계산한다.
    ///
    /// 왼쪽 보트를 떼려면 왼쪽으로 틀어야 한다는 게 직관에 어긋나서,
    /// 결과를 미리 보여 주는 쪽으로 푼다. 부호만 보고 판단하지 않고
    /// 배와 보트를 실제 규칙 그대로 굴려 접촉 시각을 낸다.
    ///
    /// 원호를 닫힌 형태로 적분하는 쪽이 싸지만 그러면 세 가지를 놓친다 —
    /// 타각 항력에 따른 감속, 각속도가 속도에 비례한다는 점, 밀착 보트의 느린 위치 보정.
    /// 셋 다 선체 중앙 근처 보트의 결과를 뒤집을 만큼 크다.
    /// </summary>
    public class RamPrediction : MonoBehaviour
    {
        public CombatShipController ship;
        public PirateSquad squad;

        [Tooltip("이 시간 안에 닿을 보트만 표시한다 (초)")]
        public float horizon = 12f;

        [Tooltip("예측 계산 간격 (초). 촘촘할수록 정확하지만 무겁다")]
        public float step = 0.2f;

        public enum Outlook
        {
            /// <summary>타가 중앙이거나 판단할 게 없다.</summary>
            Neutral,

            /// <summary>이대로 두면 선체에 닿는다.</summary>
            Closing,

            /// <summary>반대쪽으로 벌어진다.</summary>
            Separating,
        }

        /// <summary>이 보트가 지금 타각에서 어떻게 될지.</summary>
        public Outlook Evaluate(PirateBoat boat)
        {
            if (ship == null || squad == null || boat == null || !boat.IsAlongside)
            {
                return Outlook.Neutral;
            }

            if (Mathf.Abs(ship.CurrentRudder) < 0.01f)
            {
                return Outlook.Neutral;
            }

            return PredictContactSeconds(boat, ship.CurrentRudder) >= 0f
                ? Outlook.Closing
                : Outlook.Separating;
        }

        /// <summary>
        /// 좌우 어느 쪽으로 최대 타각을 걸어도 닿지 않는 보트인지.
        ///
        /// 배는 선체 중심을 축으로 돌아서, 축 근처에 붙은 보트는 옆으로 거의 밀리지 않는다.
        /// 그런 자리는 조타로 할 수 있는 게 없으므로 "안 움직인다"가 아니라 "못 민다"로 알려야 한다.
        /// 정보가 없는 것과 못 한다는 정보가 있는 것은 다르다.
        /// </summary>
        public bool CanReachWithAnyRudder(PirateBoat boat)
        {
            if (ship == null || squad == null || boat == null || !boat.IsAlongside)
            {
                return false;
            }

            return PredictContactSeconds(boat, 1f) >= 0f || PredictContactSeconds(boat, -1f) >= 0f;
        }

        /// <summary>
        /// 주어진 타각을 유지할 때 닿기까지 걸리는 시간. 지평선 안에 닿지 않으면 -1.
        /// 타각을 인자로 받는 이유는 "지금"뿐 아니라 "반대로 틀면"도 물어보기 때문이다.
        /// </summary>
        public float PredictContactSeconds(PirateBoat boat, float rudder)
        {
            Vector3 shipPosition = ship.transform.position;
            float heading = ship.transform.eulerAngles.y;
            float speed = ship.CurrentSpeed;

            // 타각을 유지하는 동안 속도는 이 값으로 수렴한다.
            float settledSpeed = ship.TargetSpeed
                                 * Mathf.Lerp(1f, ship.fullRudderSpeedFactor, Mathf.Abs(rudder));
            float acceleration = ship.secondsToMaxSpeed <= 0f
                ? float.MaxValue
                : ship.maxSpeed / ship.secondsToMaxSpeed;

            Vector3 boatPosition = boat.transform.position;
            float contactHalfWidth = squad.hullHalfWidth + squad.boatContactRadius;
            float contactHalfLength = squad.hullHalfLength + squad.boatContactRadius;

            for (float t = step; t <= horizon; t += step)
            {
                speed = Mathf.MoveTowards(speed, settledSpeed, acceleration * step);

                float turnRate = rudder * Mathf.Max(
                    ship.maxTurnRate * (ship.maxSpeed <= 0f ? 0f : speed / ship.maxSpeed),
                    ship.minTurnRate);

                heading += turnRate * step;
                Vector3 forward = new Vector3(
                    Mathf.Sin(heading * Mathf.Deg2Rad), 0f, Mathf.Cos(heading * Mathf.Deg2Rad));
                shipPosition += forward * (speed * step);

                // 밀착 보트는 배와 나란히 달리면서 슬롯 쪽으로 아주 느리게만 보정한다.
                // 이 보정이 초당 1 m라 선체 중앙 부근에서는 선체가 덮치는 속도와 맞먹는다.
                // 요만 도는 강체라 TransformPoint와 같다.
                Vector3 slot = shipPosition + Quaternion.Euler(0f, heading, 0f) * boat.slotLocal;
                Vector3 error = slot - boatPosition;
                boatPosition += forward * (speed * step)
                                + Vector3.ClampMagnitude(error, boat.alongsideCorrectionSpeed * step);

                Vector3 local = Quaternion.Euler(0f, -heading, 0f) * (boatPosition - shipPosition);
                if (Mathf.Abs(local.x) <= contactHalfWidth && Mathf.Abs(local.z) <= contactHalfLength)
                {
                    return t;
                }

                // 너무 벌어지면 밀착이 풀려 처음부터 다시 접근한다. 들이받힐 대상이 아니다.
                if (error.magnitude > boat.detachDistance)
                {
                    return -1f;
                }
            }

            return -1f;
        }
    }
}
