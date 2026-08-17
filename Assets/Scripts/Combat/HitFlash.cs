using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 맞은 순간 본체를 잠깐 흰색으로 바꾼다.
    /// 머티리얼을 갈아끼우면 같은 머티리얼을 쓰는 다른 보트까지 번쩍이므로,
    /// 렌더러별로 따로 먹는 MaterialPropertyBlock을 쓴다.
    /// </summary>
    public class HitFlash : MonoBehaviour
    {
        public Renderer target;

        [Tooltip("번쩍이는 시간 (초)")]
        public float duration = 0.1f;

        public Color flashColor = Color.white;

        [Tooltip("평소 색. 번쩍임이 끝나면 이 색으로 돌아온다")]
        public Color baseColor = Color.gray;

        private float remaining;
        private MaterialPropertyBlock block;

        private void LateUpdate()
        {
            Advance(Time.deltaTime);
        }

        public void Flash()
        {
            remaining = duration;
            Apply(flashColor);
        }

        public void Advance(float deltaTime)
        {
            if (remaining <= 0f)
            {
                return;
            }

            remaining -= deltaTime;
            if (remaining <= 0f)
            {
                Apply(baseColor);
            }
        }

        private void Apply(Color color)
        {
            if (target == null)
            {
                return;
            }

            block ??= new MaterialPropertyBlock();
            target.GetPropertyBlock(block);
            block.SetColor("_BaseColor", color);
            target.SetPropertyBlock(block);
        }
    }
}
