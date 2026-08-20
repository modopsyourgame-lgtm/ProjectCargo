using System;
using System.Collections;
using ProjectCargo.Voyage;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ProjectCargo.Combat
{
    public enum VoyagePhase
    {
        Sailing,
        EnteringCombat,
        Combat,
        ExitingCombat,
    }

    /// <summary>
    /// 항해와 전투 사이의 전환을 관리한다.
    /// 전투 무대는 1 unit = 1 m인 별도 씬이고 Additive로 올렸다가 끝나면 내린다.
    ///
    /// Additive 씬은 월드 좌표를 공유하므로 지도와 전투 무대가 같은 공간에 겹쳐 놓인다.
    /// 서로 보이지 않는 것은 좌표가 아니라 레이어와 카메라 culling mask가 보장한다.
    /// </summary>
    public class CombatSession : MonoBehaviour
    {
        public ShipController ship;
        public TimeAccelerator timeAccelerator;

        [Tooltip("계약 한 판의 집계. 전투 결과를 무대가 내려가기 전에 넘긴다")]
        public ContractSummary summary;

        [Tooltip("전투 중 끌 지도 카메라. 오브젝트째 끄면 줌·패닝 입력도 같이 멈춘다")]
        public GameObject mapCameraObject;

        [Tooltip("전투 중 숨길 항해 HUD. Screen Space Overlay라 카메라를 꺼도 계속 그려진다")]
        public GameObject sailingHudObject;

        [Tooltip("Additive로 올릴 전투 씬 이름. 빌드 세팅에 등록돼 있어야 한다")]
        public string combatSceneName = "Combat";

        [Tooltip("끄면 씬을 올리지 않고 상태 전이만 한다. 재생 없이 흐름을 검증할 때 쓴다")]
        public bool loadCombatScene = true;

        [Header("전환 연출")]
        [Tooltip("화면 전체를 덮는 검정 이미지. 알파를 0↔1로 움직여 페이드한다")]
        public Image fadeImage;

        [Tooltip("전환 전체 시간(초). 절반은 어두워지는 데, 절반은 밝아지는 데 쓴다")]
        public float fadeDuration = 0.5f;

        public VoyagePhase Phase { get; private set; } = VoyagePhase.Sailing;
        public int CombatsStarted { get; private set; }
        public int CombatsFinished { get; private set; }

        /// <summary>전투에 들어간 시점의 항해 진행도. 복귀 후 이 값이 유지돼야 한다.</summary>
        public float ProgressAtCombatStart { get; private set; }

        public event Action CombatStarted;
        public event Action<string> CombatFinished;

        /// <summary>전투를 시작한다. 항해는 멈추고, 끝날 때까지 항로가 흐르지 않는다.</summary>
        public void BeginCombat(string reason)
        {
            if (Phase != VoyagePhase.Sailing)
            {
                Debug.LogWarning($"[전투] 이미 {Phase} 상태라 진입을 무시한다: {reason}");
                return;
            }

            Phase = VoyagePhase.EnteringCombat;
            CombatsStarted++;
            summary?.BeginCombatRecord();
            ProgressAtCombatStart = ship.TraveledDistance;
            ship.IsPaused = true;

            Debug.Log($"[전투] 진입 #{CombatsStarted} — {reason} / 진행도 {ship.TraveledDistance:F1} unit 에서 정지");

            if (loadCombatScene)
            {
                StartCoroutine(LoadStage());
            }
            else
            {
                EnterCombatPhase();
            }
        }

        /// <summary>전투를 끝내고 항해로 돌아간다.</summary>
        public void EndCombat(string outcome)
        {
            if (Phase != VoyagePhase.Combat)
            {
                Debug.LogWarning($"[전투] {Phase} 상태라 종료를 무시한다: {outcome}");
                return;
            }

            Phase = VoyagePhase.ExitingCombat;

            // 무대가 내려가면 판정과 편대도 같이 사라진다. 지금 읽어 집계로 옮긴다.
            //
            // Update가 아직 판정을 못 잡았을 수 있다 — 컨텍스트 메뉴로 강제 종료하거나
            // 전투가 첫 프레임에 끝나는 경우다. 그때 빈 기록이 남지 않게 여기서 한 번 더 찾는다.
            resolution ??= FindFirstObjectByType<CombatResolution>();
            summary?.EndCombatRecord(resolution, FindFirstObjectByType<PirateSquad>());
            resolution = null;

            if (loadCombatScene)
            {
                StartCoroutine(UnloadStage(outcome));
            }
            else
            {
                ExitCombatPhase(outcome);
            }
        }

        /// <summary>전투 무대 씬이 지금 올라와 있는지.</summary>
        public bool IsStageLoaded => SceneManager.GetSceneByName(combatSceneName).isLoaded;

        // 승패 판정(2-8)이 들어오기 전까지 전투를 끝낼 방법이 게임 안에 없다.
        // 키를 임의로 배정하지 않고 인스펙터 컨텍스트 메뉴로만 열어 둔다.
        [ContextMenu("전투 강제 종료 (임시)")]
        private void ForceEndCombat()
        {
            EndCombat("인스펙터에서 강제 종료");
        }

        [ContextMenu("전투 강제 시작 (임시)")]
        private void ForceBeginCombat()
        {
            BeginCombat("인스펙터에서 강제 시작");
        }

        // 지도 카메라(직교, 1 unit = 1 km, 배 위 2095)와 전투 카메라(원근, 1 unit = 1 m, 배 뒤 260)는
        // 좌표계도 투영도 달라 위치를 이어붙일 수 없다. 그래서 끊고 다시 보여준다.
        private IEnumerator LoadStage()
        {
            yield return FadeTo(1f);

            AsyncOperation operation = SceneManager.LoadSceneAsync(combatSceneName, LoadSceneMode.Additive);
            if (operation == null)
            {
                Debug.LogError($"[전투] 씬을 올리지 못했다: {combatSceneName} (빌드 세팅 등록 확인)");
                ExitCombatPhase("로드 실패");
                yield return FadeTo(0f);
                yield break;
            }

            while (!operation.isDone)
            {
                yield return null;
            }

            Debug.Log($"[전투] 무대 로드 완료: {combatSceneName}");
            EnterCombatPhase();

            yield return FadeTo(0f);
        }

        private IEnumerator UnloadStage(string outcome)
        {
            yield return FadeTo(1f);

            Scene stage = SceneManager.GetSceneByName(combatSceneName);
            if (stage.isLoaded)
            {
                AsyncOperation operation = SceneManager.UnloadSceneAsync(stage);
                while (operation != null && !operation.isDone)
                {
                    yield return null;
                }
                Debug.Log($"[전투] 무대 언로드 완료: {combatSceneName}");
            }

            ExitCombatPhase(outcome);

            yield return FadeTo(0f);
        }

        /// <summary>
        /// 화면을 목표 알파까지 옮긴다. 전체 시간의 절반을 쓴다.
        /// 배속과 무관해야 하므로 unscaledDeltaTime을 쓴다.
        /// </summary>
        private IEnumerator FadeTo(float targetAlpha)
        {
            if (fadeImage == null)
            {
                yield break;
            }

            float half = Mathf.Max(0.01f, fadeDuration * 0.5f);
            Color color = fadeImage.color;
            float startAlpha = color.a;
            float elapsed = 0f;

            while (elapsed < half)
            {
                elapsed += Time.unscaledDeltaTime;
                color.a = Mathf.Lerp(startAlpha, targetAlpha, Mathf.Clamp01(elapsed / half));
                fadeImage.color = color;
                yield return null;
            }

            color.a = targetAlpha;
            fadeImage.color = color;
        }

        /// <summary>
        /// 전투 무대는 Additive로 올라오므로 판정 컴포넌트를 미리 연결해 둘 수 없다.
        /// 전투 중에만 찾아 보고, 결판이 나면 항해로 돌아간다.
        /// </summary>
        private void Update()
        {
            if (Phase != VoyagePhase.Combat)
            {
                return;
            }

            if (resolution == null)
            {
                resolution = FindFirstObjectByType<CombatResolution>();
            }

            if (resolution != null && resolution.IsFinished)
            {
                EndCombat(resolution.Outcome);
            }
        }

        private CombatResolution resolution;

        private void EnterCombatPhase()
        {
            SetMapCameraActive(false);
            Phase = VoyagePhase.Combat;
            CombatStarted?.Invoke();
        }

        private void ExitCombatPhase(string outcome)
        {
            SetMapCameraActive(true);
            ship.IsPaused = false;
            Phase = VoyagePhase.Sailing;
            CombatsFinished++;

            if (timeAccelerator != null)
            {
                timeAccelerator.RestorePreviousStep($"전투 종료 #{CombatsFinished}");
            }

            // 전투 중 항해가 정말 멈춰 있었는지는 눈으로 볼 수 없어 여기서 값으로 남긴다.
            float drift = Mathf.Abs(ship.TraveledDistance - ProgressAtCombatStart);
            Debug.Log($"[전투] 종료 #{CombatsFinished} ({outcome}) / 항해 재개 {ship.TraveledDistance:F1} unit / " +
                      $"전투 중 진행도 변화 {drift:F4} unit");

            CombatFinished?.Invoke(outcome);
        }

        /// <summary>
        /// 지도 카메라를 오브젝트째 켜고 끈다.
        /// Camera 컴포넌트만 끄면 TopDownCameraController가 계속 돌아 전투 중 휠·우클릭이 먹는다.
        /// </summary>
        private void SetMapCameraActive(bool active)
        {
            if (mapCameraObject != null && mapCameraObject.activeSelf != active)
            {
                mapCameraObject.SetActive(active);
            }

            // 항해 정보(남은 거리·시간)는 전투와 무관하다. 전투용 HUD는 따로 만든다.
            if (sailingHudObject != null && sailingHudObject.activeSelf != active)
            {
                sailingHudObject.SetActive(active);
            }
        }
    }
}
