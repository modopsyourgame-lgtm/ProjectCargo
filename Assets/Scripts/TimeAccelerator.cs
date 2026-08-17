using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectCargo.Voyage
{
    /// <summary>
    /// 시간 가속 배속(1x / 2x / 4x / 8x)을 관리한다. 키보드 1·2·3·4로 전환.
    ///
    /// Time.timeScale을 건드리지 않고 자체 배율만 노출한다.
    /// timeScale을 쓰면 HUD 갱신·입력·연출까지 전부 같이 빨라져서,
    /// 나중에 "가속 중에도 UI는 실시간" 같은 요구가 생기면 되돌리기 어렵기 때문이다.
    /// </summary>
    public class TimeAccelerator : MonoBehaviour
    {
        [Tooltip("키 1·2·3·4에 순서대로 대응하는 배속")]
        public float[] steps = { 1f, 2f, 4f, 8f };

        [Tooltip("시작 시 선택할 단계 인덱스. 이동은 넘기는 게 기본이라 최대 배속에서 시작한다")]
        public int startIndex = 3;

        /// <summary>현재 선택된 단계 인덱스.</summary>
        public int CurrentIndex { get; private set; }

        /// <summary>현재 배속. 배의 이동량에 곱해진다.</summary>
        public float Multiplier => steps[Mathf.Clamp(CurrentIndex, 0, steps.Length - 1)];

        private void Awake()
        {
            CurrentIndex = Mathf.Clamp(startIndex, 0, steps.Length - 1);
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.digit1Key.wasPressedThisFrame) { SelectStep(0); }
            else if (keyboard.digit2Key.wasPressedThisFrame) { SelectStep(1); }
            else if (keyboard.digit3Key.wasPressedThisFrame) { SelectStep(2); }
            else if (keyboard.digit4Key.wasPressedThisFrame) { SelectStep(3); }
        }

        /// <summary>
        /// 이벤트 발생 시 실시간으로 되돌린다.
        /// 플레이어가 배속을 올리는 게 아니라 필요할 때 내리는 구조라, 되돌리는 쪽이 자동이어야 한다.
        /// </summary>
        public void ReturnToRealtime(string reason)
        {
            if (CurrentIndex == 0)
            {
                Debug.Log($"[시간 가속] 이미 1x — {reason}");
                return;
            }

            // 복원할 배속은 여기서 기억한다. 전투 진입 시점에 읽으면 이미 1x로 내려간 뒤라 늦다.
            IndexBeforeRealtime = CurrentIndex;
            Debug.Log($"[시간 가속] 이벤트로 1x 복귀 ({Multiplier:0.#}x → 1x): {reason}");
            SelectStep(0);
        }

        /// <summary>1x로 내려오기 직전의 단계. 복원할 것이 없으면 -1.</summary>
        public int IndexBeforeRealtime { get; private set; } = -1;

        /// <summary>이벤트 전 배속으로 되돌린다. 이동을 넘기는 게 기본이라 매번 다시 올리게 두지 않는다.</summary>
        public void RestorePreviousStep(string reason)
        {
            if (IndexBeforeRealtime < 0)
            {
                Debug.Log($"[시간 가속] 복원할 배속이 없다. 1x 유지 — {reason}");
                return;
            }

            int target = IndexBeforeRealtime;
            IndexBeforeRealtime = -1;
            SelectStep(target);
            Debug.Log($"[시간 가속] 전투 전 배속으로 복원: {steps[target]:0.#}x — {reason}");
        }

        /// <summary>배속 단계를 고른다. 키 입력 외에 검증 코드에서도 호출한다.</summary>
        public void SelectStep(int index)
        {
            if (index < 0 || index >= steps.Length || index == CurrentIndex)
            {
                return;
            }

            CurrentIndex = index;
            Debug.Log($"[시간 가속] {Multiplier:0.#}x");
        }
    }
}
