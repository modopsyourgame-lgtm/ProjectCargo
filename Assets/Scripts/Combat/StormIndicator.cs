using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 폭풍 중 화면 표시. 두 가지만 알린다 — 지금 폭풍 안이라는 것과 얼마나 남았는지.
    ///
    /// 한 번은 방위판·각도·손상률까지 띄웠다가 걷어냈다. 조작으로 바꿀 수 없는 값을
    /// 보여줄 이유가 없기 때문이었다.
    ///
    /// 그 전제 중 손상 쪽은 이후에 뒤집혔다 — 폭풍 중에도 지도를 열어 항로를 다시 그릴 수 있고,
    /// 그린 것이 손상을 바꾼다. 그래서 손상은 지도 하단 문구가 맡는다(RouteEditor.BuildStormDamage).
    /// 여기에 다시 넣지 않는 이유는 값이 두 곳에 생기기 때문이고, 무엇보다 손상을 바꾸는 조작이
    /// 지도에서만 일어나므로 대가는 그 조작이 보이는 자리에 있어야 하기 때문이다.
    ///
    /// 방위판과 각도는 여전히 뺀 채로 둔다. 조타로는 여전히 아무것도 바뀌지 않는다.
    /// 손상은 지도에서 항로를 그릴 때 정해졌고,
    /// 화면에 숫자를 띄운다고 플레이어가 할 수 있는 일이 생기지는 않는다.
    ///
    /// 남은 구간만 남긴 것은 "언제 끝나는가"가 유일하게 쓸모 있는 정보이기 때문이다.
    /// </summary>
    public class StormIndicator : MonoBehaviour
    {
        public StormRun storm;

        public TMP_Text label;
        public RectTransform progressFill;
        public float barWidth = 220f;

        [Tooltip("날씨 계열")]
        public Color stormColor = new Color(0.478f, 0.561f, 0.651f, 1f);   // #7A8FA6

        [Tooltip("플레이어가 나아간 몫. 정보 계열")]
        public Color progressColor = new Color(0.639f, 0.855f, 1f, 1f);    // #A3DAFF

        private void LateUpdate()
        {
            Refresh();
        }

        /// <summary>지금 상태를 표시에 옮긴다. 재생 없이 화면을 뽑을 때도 쓴다.</summary>
        public void Refresh()
        {
            if (storm == null)
            {
                return;
            }

            if (label != null)
            {
                label.color = stormColor;
                label.text = $"폭풍   {storm.Progress * 100f:F0}%";
            }

            if (progressFill != null)
            {
                progressFill.sizeDelta =
                    new Vector2(barWidth * storm.Progress, progressFill.sizeDelta.y);

                Image image = progressFill.GetComponent<Image>();
                if (image != null)
                {
                    image.color = progressColor;
                }
            }
        }
    }
}
