using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 항구 한 곳. 위치는 이 오브젝트의 Transform, 링/점/이름표는 자식 오브젝트로 붙는다.
    /// 치수 값은 씬을 다시 만들 때 VoyageSceneBuilder가 그대로 읽어 쓴다.
    /// </summary>
    public class PortMarker : MonoBehaviour
    {
        [Tooltip("HUD와 이름표에 표시할 항구명")]
        public string portName = "Port";

        [Header("치수 (unit)")]
        public float outerDiameter = 5f;
        public float ringThickness = 0.4f;
        public float centerDotDiameter = 1.2f;

        [Tooltip("링 가장자리에서 화면 위쪽(+Z)으로 이 거리만큼 떨어진 지점에 이름표 아랫변을 둔다")]
        public float labelOffset = 3f;

        /// <summary>이름표 아랫변의 마커 중심 기준 거리. 링 반지름만큼 바깥에서 시작한다.</summary>
        public float LabelDistanceFromCenter => outerDiameter * 0.5f + labelOffset;

        /// <summary>항로 계산에 쓰는 항구 좌표. 높이는 무시하고 XZ만 쓴다.</summary>
        public Vector3 Position => transform.position;
    }
}
