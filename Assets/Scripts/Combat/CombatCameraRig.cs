using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 화물선 뒤를 따라오는 3인칭 카메라.
    ///
    /// 명세의 "배 뒤 60 m"는 선미 기준으로 해석했다. 선체가 260 m이고 원점이 배 중앙이라
    /// 원점에서 60 m 뒤는 선체 안쪽(-130~+130)에 들어가 버린다.
    /// 해석을 바꾸려면 sternOffset을 0으로 두면 원점 기준이 된다.
    /// </summary>
    public class CombatCameraRig : MonoBehaviour
    {
        public Transform target;

        [Header("배치 (m)")]
        [Tooltip("배 중앙에서 선미까지의 거리. 여기서부터 distanceBehind만큼 더 물러난다")]
        public float sternOffset = 130f;

        public float distanceBehind = 60f;
        public float height = 35f;

        [Tooltip("내려보는 각도(도)")]
        public float pitch = 25f;

        private void LateUpdate()
        {
            Apply();
        }

        /// <summary>카메라를 제자리에 놓는다. 재생 없이 위치를 검증할 수 있게 분리해 뒀다.</summary>
        public void Apply()
        {
            if (target == null)
            {
                return;
            }

            Vector3 position = target.position
                               - target.forward * (sternOffset + distanceBehind)
                               + Vector3.up * height;

            // 배가 선회해도 카메라는 배 뒤를 유지한다. 좌우 기울기는 주지 않는다.
            transform.SetPositionAndRotation(
                position, Quaternion.Euler(pitch, target.eulerAngles.y, 0f));
        }

        /// <summary>이 각도와 높이로 내려다볼 때 시선이 수면(y=0)과 만나는 지점까지의 수평 거리.</summary>
        public float AimDistanceOnWater => pitch <= 0f ? float.PositiveInfinity
            : height / Mathf.Tan(pitch * Mathf.Deg2Rad);
    }
}
