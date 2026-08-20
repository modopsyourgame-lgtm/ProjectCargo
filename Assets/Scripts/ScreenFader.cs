using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 화면 전체를 덮는 검정 페이드.
    ///
    /// 전투 진입과 시점 전환이 둘 다 이걸 쓴다. 각자 하나씩 들고 있으면
    /// 두 전환이 겹칠 때 서로의 알파를 덮어써서 화면이 깜빡인다.
    /// </summary>
    public class ScreenFader : MonoBehaviour
    {
        [Tooltip("화면 전체를 덮는 검정 이미지. 알파를 0↔1로 움직인다")]
        public Image image;

        [Tooltip("한 방향 전환에 걸리는 시간 (초). 어두워지는 데 이만큼, 밝아지는 데 이만큼")]
        public float halfDuration = 0.25f;

        /// <summary>지금 페이드가 도는 중인지. 겹쳐 부르는 쪽이 기다릴 수 있게 노출한다.</summary>
        public bool IsFading { get; private set; }

        /// <summary>현재 알파. 재생 없이 상태를 확인할 때 쓴다.</summary>
        public float Alpha => image != null ? image.color.a : 0f;

        /// <summary>목표 알파까지 옮긴다. 배속과 무관해야 하므로 unscaledDeltaTime을 쓴다.</summary>
        public IEnumerator FadeTo(float targetAlpha)
        {
            if (image == null)
            {
                yield break;
            }

            IsFading = true;

            float duration = Mathf.Max(0.01f, halfDuration);
            Color color = image.color;
            float startAlpha = color.a;
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                color.a = Mathf.Lerp(startAlpha, targetAlpha, Mathf.Clamp01(elapsed / duration));
                image.color = color;
                yield return null;
            }

            color.a = targetAlpha;
            image.color = color;
            IsFading = false;
        }

        /// <summary>즉시 맞춘다. 검증에서 코루틴을 기다리지 않고 상태만 볼 때 쓴다.</summary>
        public void SetAlpha(float alpha)
        {
            if (image == null)
            {
                return;
            }

            Color color = image.color;
            color.a = alpha;
            image.color = color;
        }
    }
}
