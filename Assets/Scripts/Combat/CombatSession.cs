using System;
using System.Collections;
using ProjectCargo.Voyage;
using UnityEngine;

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
    ///
    /// 3단계 전까지는 전투 무대를 Additive로 올렸다 내렸다. 이제 바다 무대가 상시 떠 있으므로
    /// 전투 진입은 "씬을 올리는 것"이 아니라 "보트를 스폰하는 것"이다 — SeaStage가 그걸 맡고
    /// 여기서는 항해를 멈추고 페이드를 걸고 결과를 집계로 넘기는 일만 한다.
    /// </summary>
    public class CombatSession : MonoBehaviour
    {
        public ShipController ship;
        public TimeAccelerator timeAccelerator;

        [Tooltip("계약 한 판의 집계. 전투 결과를 넘긴다")]
        public ContractSummary summary;

        [Tooltip("바다 무대. 전투 계통을 켜고 끄는 쪽이다")]
        [ProjectCargo.RuntimeBound("바다 씬이 다른 씬이라 빌드 때 연결할 수 없다. SeaStageLoader.Bind가 채운다")]
        public SeaStage stage;

        [Tooltip("전투 중 숨길 항해 HUD. Screen Space Overlay라 카메라를 꺼도 계속 그려진다")]
        public GameObject sailingHudObject;

        [Tooltip("시점 전환. 전투 전환 중에는 페이드를 겹치지 않게 즉시 적용을 요청한다")]
        public ViewDirector viewDirector;

        [Tooltip("폭풍 구역 판정. 구역 안에서 벌어진 전투에는 날씨 불이익이 걸린다")]
        public StormTrigger stormTrigger;

        [Header("전환 연출")]
        public ScreenFader fader;

        [Tooltip("켜면 페이드 없이 즉시 전이한다. 코루틴이 돌지 않는 배치 검증에서 쓴다")]
        public bool instantTransitions;

        public VoyagePhase Phase { get; private set; } = VoyagePhase.Sailing;
        public int CombatsStarted { get; private set; }
        public int CombatsFinished { get; private set; }

        /// <summary>전투에 들어간 시점의 항해 진행도. 복귀 후 이 값이 유지돼야 한다.</summary>
        public float ProgressAtCombatStart { get; private set; }

        public event Action CombatStarted;
        public event Action<string> CombatFinished;

        private CombatResolution resolution;

        // 전투에 들어간 시점의 항로 재설정 횟수. 진행도를 견줄 수 있는지 가른다.
        private int rebaseAtCombatStart;

        /// <summary>전투를 시작한다. 항해는 멈추고, 끝날 때까지 항로가 흐르지 않는다.</summary>
        /// <summary>이번 사건이 폭풍인지. 진입할 때 정해지고 끝날 때까지 유지된다.</summary>
        public bool IsStorm { get; private set; }

        /// <summary>
        /// 폭풍으로 들어간다. 멈춤·페이드·HUD 전환은 전투와 똑같이 쓴다 —
        /// 플레이어에게는 "항해가 멈추고 화면이 바뀌는 사건"이라는 점이 같기 때문이다.
        /// </summary>
        public void BeginStorm(string reason)
        {
            IsStorm = true;
            BeginCombat(reason);
        }

        public void BeginCombat(string reason)
        {
            if (Phase != VoyagePhase.Sailing)
            {
                Debug.LogWarning($"[전투] 이미 {Phase} 상태라 진입을 무시한다: {reason}");
                return;
            }

            Phase = VoyagePhase.EnteringCombat;
            CombatsStarted++;
            ProgressAtCombatStart = ship.TraveledDistance;
            rebaseAtCombatStart = ship.RebaseCount;
            ship.IsPaused = true;
            summary?.BeginCombatRecord();

            Debug.Log($"[전투] 진입 #{CombatsStarted} — {reason} / 진행도 {ship.TraveledDistance:F1} unit 에서 정지");

            if (instantTransitions || fader == null)
            {
                EnterCombatPhase();
            }
            else
            {
                StartCoroutine(EnterWithFade());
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

            // 판정과 편대는 보트가 치워지기 전에 읽어야 한다.
            resolution ??= FindFirstObjectByType<CombatResolution>();

            // 폭풍은 끝난 이 자리에서 탈출 여부를 한 번 정산한다. 탈출인지는 StormRun.Finish 가 이미 가려
            // 놓았다 — 여기서는 읽기만 한다. Phase 가 Combat 일 때만 들어오는 자리라 폭풍 하나에 한 번이고,
            // 폭풍이 끝나기 전에 접힌 경우(AbortToSailing)는 여기를 지나지 않으니 정산되지 않는다.
            if (IsStorm)
            {
                StormRun storm = stage != null ? stage.storm : null;
                if (storm != null && storm.Escaped)
                {
                    summary?.RecordJettison();
                    Debug.Log("[폭풍] 탈출로 지났다 — 화물 투기를 정산한다");
                }
            }

            summary?.EndCombatRecord(resolution, FindFirstObjectByType<PirateSquad>());
            resolution = null;

            if (instantTransitions || fader == null)
            {
                ExitCombatPhase(outcome);
            }
            else
            {
                StartCoroutine(ExitWithFade(outcome));
            }
        }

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

        private IEnumerator EnterWithFade()
        {
            yield return fader.FadeTo(1f);
            EnterCombatPhase();
            yield return fader.FadeTo(0f);
        }

        private IEnumerator ExitWithFade(string outcome)
        {
            yield return fader.FadeTo(1f);
            ExitCombatPhase(outcome);
            yield return fader.FadeTo(0f);
        }

        /// <summary>결판이 나면 항해로 돌아간다. 판정은 전투 중에만 찾는다.</summary>
        private void Update()
        {
            if (Phase != VoyagePhase.Combat)
            {
                return;
            }

            // 폭풍은 결말이 아니라 통과로 끝난다. 끝을 묻는 상대가 다르다.
            if (IsStorm)
            {
                StormRun storm = stage != null ? stage.storm : null;
                if (storm != null && storm.IsFinished)
                {
                    EndCombat("폭풍 통과");
                }

                return;
            }

            resolution ??= FindFirstObjectByType<CombatResolution>();

            if (resolution != null && resolution.IsFinished)
            {
                EndCombat(resolution.Outcome);
            }
        }

        private void EnterCombatPhase()
        {
            SetSailingHudActive(false);

            if (IsStorm)
            {
                stage?.BeginStorm();
            }
            else
            {
                stage?.BeginCombat();

                // 폭풍 구역 안에서 붙은 싸움은 시야가 막힌 채로 치른다.
                // 폭풍 구역이 위험 구역에 잠겨 있어 이 상황이 실제로 생긴다.
                bool stormy = stormTrigger != null && stormTrigger.InsideZone;
                if (stormy)
                {
                    stage?.SetStormWeather(true);
                    Debug.Log("[전투] 폭풍 구역 안에서 시작 — 보안관 사거리와 명중률이 깎인다");
                }
            }

            // 전투는 1x라 시점이 이미 3인칭이지만, 전환이 겹치지 않게 즉시 맞춰 둔다.
            viewDirector?.ApplyImmediate();

            Phase = VoyagePhase.Combat;
            CombatStarted?.Invoke();
        }

        private void ExitCombatPhase(string outcome)
        {
            if (IsStorm)
            {
                stage?.EndStorm();
            }
            else
            {
                stage?.EndCombat();
            }

            SetSailingHudActive(true);

            ship.IsPaused = false;
            Phase = VoyagePhase.Sailing;
            CombatsFinished++;

            if (timeAccelerator != null)
            {
                timeAccelerator.RestorePreviousStep($"전투 종료 #{CombatsFinished}");
            }

            viewDirector?.ApplyImmediate();
            IsStorm = false;

            // 전투 중 항해가 정말 멈춰 있었는지는 눈으로 볼 수 없어 여기서 값으로 남긴다.
            //
            // 폭풍 중에 항로를 다시 그리면 누적 거리가 0으로 돌아가므로 그 비교는 성립하지 않는다.
            // 그때 큰 수를 찍어 두면 "전투 중에 배가 움직였다"로 잘못 읽힌다.
            if (ship.RebaseCount != rebaseAtCombatStart)
            {
                Debug.Log($"[전투] 종료 #{CombatsFinished} ({outcome}) / 항해 재개 {ship.TraveledDistance:F1} unit / " +
                          "폭풍 중 항로를 다시 그려 진행도 기준이 바뀜 (비교 생략)");
            }
            else
            {
                float drift = Mathf.Abs(ship.TraveledDistance - ProgressAtCombatStart);
                Debug.Log($"[전투] 종료 #{CombatsFinished} ({outcome}) / 항해 재개 {ship.TraveledDistance:F1} unit / " +
                          $"전투 중 진행도 변화 {drift:F4} unit");
            }

            CombatFinished?.Invoke(outcome);
        }

        /// <summary>
        /// 진행 중이던 조우를 결과 없이 접고 항해 상태로 되돌린다. 계약이 바뀔 때만 쓴다.
        ///
        /// 계약이 전투 도중에 끝나는 길이 있다 — 마지막 조우가 정박과 같은 프레임에 열리면 그렇다.
        /// 그대로 두면 다음 계약이 멈춘 배와 꺼진 HUD로 시작한다. 실제로 그렇게 났고,
        /// "지도를 펴도 소지금이 남는가"를 보던 검사가 그걸 잡았다.
        ///
        /// 집계에는 넣지 않는다. 끝나지 않은 싸움이라 전과도 손실도 확정된 것이 없다.
        /// </summary>
        public void AbortToSailing()
        {
            if (Phase == VoyagePhase.Sailing)
            {
                return;
            }

            // 페이드 코루틴이 돌고 있을 수 있다. 그대로 두면 검은 화면이 남는다.
            StopAllCoroutines();

            if (IsStorm)
            {
                stage?.EndStorm();
            }
            else
            {
                stage?.EndCombat();
            }

            IsStorm = false;
            Phase = VoyagePhase.Sailing;
            resolution = null;

            SetSailingHudActive(true);
            ship.IsPaused = false;
            fader?.SetAlpha(0f);
            viewDirector?.ApplyImmediate();

            Debug.Log("[전투] 계약이 바뀌어 진행 중이던 조우를 접는다 (집계에는 넣지 않는다)");
        }

        private void SetSailingHudActive(bool active)
        {
            if (sailingHudObject != null && sailingHudObject.activeSelf != active)
            {
                sailingHudObject.SetActive(active);
            }
        }
    }
}
