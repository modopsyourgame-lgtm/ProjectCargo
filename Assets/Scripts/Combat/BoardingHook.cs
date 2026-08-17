using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 선체에 걸린 갈고리 하나와 그 위의 승선 게이지.
    /// 게이지가 차오르면 약탈이 성공하고, 0으로 내려가면 갈고리가 떨어진다.
    /// </summary>
    public class BoardingHook : MonoBehaviour
    {
        [Tooltip("이 갈고리를 건 보트")]
        public PirateBoat boat;

        [Tooltip("게이지 채움 막대. 로컬 스케일 X를 0~1로 움직여 표시한다")]
        public Transform fill;

        [Tooltip("채움 막대의 원래 크기 (m)")]
        public Vector3 fillFullScale = Vector3.one;

        [Tooltip("채움 막대의 렌더러. 진행도에 따라 색을 바꾼다")]
        public Renderer fillRenderer;

        [Tooltip("이 비율을 넘으면 경고색으로 바뀐다")]
        public float dangerThreshold = 0.7f;

        public Color lowColor = new Color(1f, 0.635f, 0.227f);      // #FFA23A
        public Color dangerColor = new Color(0.761f, 0.227f, 0.227f); // #C23A3A

        [Tooltip("붙은 보안관 수를 적을 곳")]
        public TMPro.TMP_Text defenderLabel;

        private MaterialPropertyBlock block;

        /// <summary>0~100. 100이 되면 약탈 성공.</summary>
        public float Progress { get; private set; }

        /// <summary>지금 이 갈고리를 막고 있는 보안관 수.</summary>
        public int Defenders { get; set; }

        /// <summary>갈고리가 걸린 뒤 흐른 시간 (초).</summary>
        public float SecondsSinceAttach { get; private set; }

        public bool IsActive => boat != null;

        /// <summary>
        /// 저지당해 게이지가 바닥났는지.
        /// 걸린 직후의 0과 구분하려고 경과 시간과 방어 인원을 함께 본다 —
        /// 막는 사람이 붙어 있는데 0이면 밀어낸 것이고, 아무도 없는데 0이면 이제 막 걸린 것이다.
        /// </summary>
        public bool IsSuppressed => IsActive && Progress <= 0f && Defenders > 0 && SecondsSinceAttach > 1f;

        public void Attach(PirateBoat owner, Vector3 localPosition)
        {
            boat = owner;
            Progress = 0f;
            Defenders = 0;
            SecondsSinceAttach = 0f;
            transform.localPosition = localPosition;
            gameObject.SetActive(true);
            Refresh();
        }

        public void Detach()
        {
            boat = null;
            Progress = 0f;
            Defenders = 0;
            gameObject.SetActive(false);
        }

        /// <summary>게이지를 진행시킨다. 반환값은 100에 도달했는지 여부.</summary>
        public bool Advance(float deltaTime, float fillPerSecond, float suppressPerGuard)
        {
            SecondsSinceAttach += deltaTime;
            float rate = fillPerSecond - suppressPerGuard * Defenders;
            Progress = Mathf.Clamp(Progress + rate * deltaTime, 0f, 100f);
            Refresh();
            return Progress >= 100f;
        }

        private void Refresh()
        {
            float ratio = Progress / 100f;

            if (fill != null)
            {
                // 왼쪽 끝을 고정하고 오른쪽으로 자라게 한다.
                fill.localScale = new Vector3(fillFullScale.x * ratio, fillFullScale.y, fillFullScale.z);
                fill.localPosition = new Vector3(-fillFullScale.x * 0.5f * (1f - ratio), 0f, 0f);
            }

            // 얼마나 급한지를 색으로 알린다. 숫자를 읽지 않아도 위험이 보여야 한다.
            if (fillRenderer != null)
            {
                block ??= new MaterialPropertyBlock();
                fillRenderer.GetPropertyBlock(block);
                block.SetColor("_BaseColor", ratio >= dangerThreshold ? dangerColor : lowColor);
                fillRenderer.SetPropertyBlock(block);
            }

            if (defenderLabel != null)
            {
                defenderLabel.text = Defenders > 0 ? $"{Defenders}" : "-";
            }
        }

        /// <summary>표시만 갱신한다. 재생 없이 화면을 뽑을 때 쓴다.</summary>
        public void RefreshVisuals()
        {
            Refresh();
        }
    }
}
