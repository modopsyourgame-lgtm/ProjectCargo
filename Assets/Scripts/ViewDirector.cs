using System.Collections;
using UnityEngine;

namespace ProjectCargo.Voyage
{
    /// <summary>보고 있는 시점.</summary>
    public enum ViewMode
    {
        /// <summary>바다 위 3인칭. 배와 바다를 본다.</summary>
        Sea,

        /// <summary>탑다운 지도. 이동을 넘긴다.</summary>
        Map,
    }

    /// <summary>
    /// 배속이 곧 시점이다.
    ///
    /// 1x·2x는 보는 모드라 3인칭, 4x·8x는 넘기는 모드라 지도다.
    /// 8x에서 배는 초당 8 km를 가는데, m 축척 3인칭에서 그건 초당 8,000 m다 —
    /// 파도든 섬이든 지나가는 배든 화면에 뜨자마자 사라져 아무 의미가 없다.
    /// 그래서 넘길 때는 애초에 3인칭을 보여주지 않는다.
    ///
    /// 덕분에 시점 전환 조작이 따로 필요 없다. 속도를 늦추는 것이 곧 "보겠다"는 선택이다.
    /// </summary>
    public class ViewDirector : MonoBehaviour
    {
        public TimeAccelerator timeAccelerator;

        // 지도 카메라는 여기서 끄지 않는다. 3인칭일 때도 미니맵으로 계속 그려져야 하기 때문이다.
        // 그 카메라의 영역·표시·입력은 MinimapView가 전부 맡는다.

        [Tooltip("바다 무대의 3인칭 카메라. 바다 씬에 있으므로 실행 중에 찾는다")]
        [RuntimeBound("바다 씬은 additive로 나중에 올라온다. Apply가 처음 한 번 찾아 채운다")]
        public GameObject seaCameraObject;

        [Tooltip("이 배속을 넘으면 지도로 넘어간다. 2x까지는 3인칭")]
        public float mapThreshold = 2f;

        public ScreenFader fader;

        /// <summary>지금 보고 있는 시점.</summary>
        public ViewMode Mode { get; private set; } = ViewMode.Sea;

        /// <summary>전환이 도는 중인지.</summary>
        public bool IsSwitching { get; private set; }

        /// <summary>다른 전환(전투 진입 등)이 도는 동안에는 페이드를 겹치지 않는다.</summary>
        public bool SuppressFade { get; set; }

        private bool applied;

        private void Update()
        {
            ViewMode desired = DesiredMode();

            if (applied && desired == Mode)
            {
                return;
            }

            if (IsSwitching)
            {
                return;
            }

            if (!applied || SuppressFade || fader == null)
            {
                ApplyImmediate();
                return;
            }

            StartCoroutine(SwitchWithFade(desired));
        }

        /// <summary>
        /// 지금 요구되는 시점. 배속이 정하되, 미니맵을 눌러 편 경우도 지도로 친다.
        ///
        /// 둘을 같은 값으로 합치면 되돌아가는 방식이 섞인다 —
        /// 가속으로 넘어온 지도는 배속을 내려야 돌아가고, 눌러서 편 지도는 다시 눌러야 돌아간다.
        /// 그래서 수동 여부를 따로 들고 있는다.
        /// </summary>
        public ViewMode DesiredMode()
        {
            if (manualExpanded)
            {
                return ViewMode.Map;
            }

            float multiplier = timeAccelerator != null ? timeAccelerator.Multiplier : 1f;
            return multiplier > mapThreshold ? ViewMode.Map : ViewMode.Sea;
        }

        /// <summary>배속과 무관하게 지도를 펴 둘지. 미니맵 클릭이 이걸 바꾼다.</summary>
        public bool ManualExpanded => manualExpanded;

        /// <summary>배속이 이미 지도를 요구하고 있는지. 접었을 때 3인칭으로 갈지 가른다.</summary>
        public bool MapBySpeed
        {
            get
            {
                float multiplier = timeAccelerator != null ? timeAccelerator.Multiplier : 1f;
                return multiplier > mapThreshold;
            }
        }

        public void SetManualExpanded(bool expanded)
        {
            manualExpanded = expanded;
        }

        private bool manualExpanded;

        /// <summary>페이드 없이 지금 배속에 맞는 시점으로 맞춘다.</summary>
        public void ApplyImmediate()
        {
            SetMode(DesiredMode());
        }

        private IEnumerator SwitchWithFade(ViewMode desired)
        {
            IsSwitching = true;

            yield return fader.FadeTo(1f);
            SetMode(desired);
            yield return fader.FadeTo(0f);

            IsSwitching = false;
        }

        private void SetMode(ViewMode mode)
        {
            Mode = mode;
            applied = true;

            bool map = mode == ViewMode.Map;

            if (seaCameraObject == null)
            {
                // 바다 씬은 Additive라 시작 직후에는 아직 없을 수 있다. 찾아 두면 다음부터는 바로 쓴다.
                seaCameraObject = FindSeaCamera();
            }

            if (seaCameraObject != null && seaCameraObject.activeSelf == map)
            {
                seaCameraObject.SetActive(!map);
            }
        }

        /// <summary>바다 무대의 카메라를 찾는다. 무대가 아직 안 올라왔으면 null.</summary>
        private static GameObject FindSeaCamera()
        {
            var rig = FindFirstObjectByType<ProjectCargo.Combat.CombatCameraRig>(FindObjectsInactive.Include);
            return rig != null ? rig.gameObject : null;
        }
    }
}
