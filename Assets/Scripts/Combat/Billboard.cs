using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 항상 카메라를 향하게 돌린다.
    /// 게이지를 수면과 나란히 두면 50도 위에서 내려다보는 카메라에서 납작하게 눌려 읽히지 않는다.
    /// </summary>
    public class Billboard : MonoBehaviour
    {
        public Camera targetCamera;

        private void LateUpdate()
        {
            Apply();
        }

        /// <summary>재생 없이 화면을 뽑을 때도 쓴다.</summary>
        public void Apply()
        {
            if (targetCamera == null)
            {
                return;
            }

            transform.rotation = targetCamera.transform.rotation;
        }
    }
}
