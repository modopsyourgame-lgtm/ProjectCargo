using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 바다 평면을 배 밑에 붙여 둔다.
    /// 단색이고 텍스처가 없어 따라와도 눈으로는 알 수 없지만, 이게 없으면
    /// 오래 항행하거나 크게 선회할 때 평면 가장자리 너머의 배경색이 드러난다.
    /// </summary>
    public class SeaFollow : MonoBehaviour
    {
        public Transform target;

        private void LateUpdate()
        {
            Apply();
        }

        /// <summary>배 밑으로 옮긴다. 재생 없이도 확인할 수 있게 분리했다.</summary>
        public void Apply()
        {
            if (target == null)
            {
                return;
            }

            Vector3 position = transform.position;
            transform.position = new Vector3(target.position.x, position.y, target.position.z);
        }
    }
}
