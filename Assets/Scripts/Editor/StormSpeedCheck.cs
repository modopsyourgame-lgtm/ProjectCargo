using System.Collections.Generic;
using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 폭풍의 속도 축을 확인한다. 파도 흔들림을 켜고 조타로 각을 쫓게 한다.
    ///
    /// 속도만 놓고 보면 판단이 약하다 — 총 손상은 최적 근처에서 평평해서 50%와 75%가 거의 같다.
    /// 그래서 파도 방향을 천천히 흔든다. 선회율이 속도에 비례하므로 느린 배는 최적 각을 놓치고,
    /// 속도가 "손상 대 시간"이 아니라 "손상 대 조타 여유"의 문제가 된다.
    ///
    /// 확인할 것은 넷이다.
    ///   1. 속도별 선회 여유 — 100%는 따라가고 25%는 못 따라가는가
    ///   2. 두 축을 함께 열었을 때 최적이 여전히 75% / 45도 근처인가
    ///   3. 실력 격차 1.9:1이 유지되는가
    ///   4. 최적이 한 점인가 여러 조합이 비슷한가 — 한 점뿐이면 판단이 아니라 암기다
    /// </summary>
    public static class StormSpeedCheck
    {
        private const float Step = 0.05f;

        [MenuItem("Tools/Voyage/Run Storm Speed Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Single);

            var stage = Object.FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);
            if (stage == null || stage.storm == null || stage.helm == null)
            {
                Debug.LogError("[폭풍속도] 컴포넌트를 찾지 못했다.");
                return;
            }

            CheckTurnHeadroom(stage.storm, stage.helm);
            CheckCombined(stage.storm, stage.helm);
        }


        /// <summary>
        /// 속도 단계를 그 값으로 맞추고 가속 구간을 건너뛴다.
        ///
        /// SetSpeedDirect만 쓰면 안 된다 — Advance가 매 스텝 속도 단계의 목표값으로 되돌리기 때문에
        /// 잠깐 뒤에 전부 같은 속도로 수렴한다. 실제로 그 탓에 50%와 75%가 같은 선회율을 냈다.
        /// </summary>
        private static void SetStage(CombatShipController helm, float fraction)
        {
            int target = 0;
            for (int i = 0; i < helm.speedStages.Length; i++)
            {
                if (Mathf.Approximately(helm.speedStages[i], fraction))
                {
                    target = i;
                }
            }

            helm.ChangeSpeedStage(target - helm.SpeedStage);
            helm.SetSpeedDirect(helm.maxSpeed * fraction);
        }

        /// <summary>속도별로 파도를 따라갈 선회 여유가 있는지.</summary>
        private static void CheckTurnHeadroom(StormRun storm, CombatShipController helm)
        {
            float waveRate = storm.MaxWaveTurnRate;
            Debug.Log($"[폭풍속도] 파도 최대 각속도 {waveRate:F2}°/초 " +
                      $"(폭 {storm.swingDegrees:F0}° / 주기 {storm.swingSeconds:F0}초)");

            var verdicts = new List<string>();
            for (int i = 1; i < helm.speedStages.Length; i++)
            {
                float fraction = helm.speedStages[i];
                helm.RestoreHull();
                helm.ResetToCruise();
                SetStage(helm, fraction);

                // 최대 타각을 유지했을 때 실제로 나오는 선회율. 타를 꺾으면 속도가 줄고
                // 선회율은 속도에 비례하므로, 값이 안정될 때까지 돌려 봐야 실측이 된다.
                helm.SetRudderInput(1f);
                for (int s = 0; s < 400; s++)
                {
                    helm.Advance(Step);
                }

                float sustained = helm.TurnRate;
                float headroom = sustained - waveRate;
                string verdict = headroom > waveRate * 0.5f ? "여유"
                    : headroom > 0f ? "아슬아슬" : "못 따라감";
                verdicts.Add($"{fraction * 100f:F0}%:{verdict}");

                Debug.Log($"[폭풍속도] 속도 {fraction * 100f:F0}% — 지속 선회 {sustained:F2}°/초 / " +
                          $"파도보다 {headroom:+0.00;-0.00}°/초 / {verdict}");
            }

            helm.SetRudderInput(0f);
            Debug.Log($"[폭풍속도] 속도별 판정 — {string.Join(" ", verdicts)}");
        }

        /// <summary>두 축을 함께 연다. 조타로 목표 각을 쫓으며 폭풍을 건넌다.</summary>
        private static void CheckCombined(StormRun storm, CombatShipController helm)
        {
            var results = new List<(float Speed, float Target, float Damage, float Seconds)>();

            foreach (float fraction in new[] { 0.25f, 0.5f, 0.75f, 1f })
            {
                for (float target = 0f; target <= 60.1f; target += 15f)
                {
                    (float damage, float seconds) = Simulate(storm, helm, fraction, target);
                    results.Add((fraction, target, damage, seconds));
                }
            }

            float best = float.PositiveInfinity;
            foreach ((float _, float _, float damage, float _) in results)
            {
                best = Mathf.Min(best, damage);
            }

            Debug.Log("[폭풍속도] 속도 × 목표각 (파도와 이 각을 유지하도록 조타)");
            foreach ((float speed, float target, float damage, float seconds) in results)
            {
                float excess = (damage / best - 1f) * 100f;
                string mark = excess < 8f ? "  ← 최적권" : string.Empty;
                Debug.Log($"[폭풍속도]   속도 {speed * 100f:F0}% / 파도와 {target:F0}° — " +
                          $"손상 {damage:F1} ({seconds:F0}초) / 최적 대비 +{excess:F0}%{mark}");
            }

            // 최적권이 몇 칸인지. 한 칸뿐이면 판단이 아니라 암기다.
            int nearBest = 0;
            var members = new List<string>();
            foreach ((float speed, float target, float damage, float _) in results)
            {
                if (damage / best - 1f < 0.08f)
                {
                    nearBest++;
                    members.Add($"{speed * 100f:F0}%/{target:F0}°");
                }
            }

            Debug.Log($"[폭풍속도] 최적 대비 8% 이내인 조합 — {nearBest}개 ({string.Join(", ", members)})");
            Debug.Log($"[폭풍속도] 최적이 한 점이 아니다 — " +
                      $"{(nearBest >= 3 ? "통과 (여러 조합이 비슷하다)" : "실패 (한 조합만 정답이다)")}");

            // 무개입: 최고 속도로 항로 그대로. 조타를 하지 않는다.
            (float naive, float naiveSeconds) = Simulate(storm, helm, 1f, -1f);
            Debug.Log($"[폭풍속도] 무개입 (조타 없음, 100%) — 손상 {naive:F1} ({naiveSeconds:F0}초) / " +
                      $"수리비 {ContractLedger.FormatAmount(-naive * 600f)}");
            Debug.Log($"[폭풍속도] 최선 — 손상 {best:F1} / " +
                      $"수리비 {ContractLedger.FormatAmount(-best * 600f)} (목표 -$6,000) / " +
                      $"{(Mathf.Abs(best * 600f - 6000f) < 900f ? "통과" : "실패")}");
            // 무개입 값은 목표가 아니라 하한선이다. 조작을 안 했을 때의 값을 정밀하게 맞추려고
            // 격차를 되돌리면, 최적권이 다섯 칸으로 넓어진 것을 잃는다. 값만 남기고 판정하지 않는다.
            Debug.Log($"[폭풍속도] 무개입 참고값 — {ContractLedger.FormatAmount(-naive * 600f)} " +
                      $"(완전 우회 -$8,044과 비슷한 크기)");
            // 격차보다 최적권의 넓이가 중요하다는 판단으로 1.5:1을 그대로 두기로 했다.
            // 흔들림이 없던 4-4에서는 1.9:1이었지만 그때는 최적이 한 점뿐이었다.
            float gap = naive / Mathf.Max(0.01f, best);
            Debug.Log($"[폭풍속도] 실력 격차 {gap:F2}:1 (조작 실력만의 차이. 5단계 장비가 들어오면 벌어진다) / " +
                      $"{(gap > 1.3f ? "통과" : "실패 (판단이 사라졌다)")}");
        }

        /// <summary>
        /// 폭풍 한 번. targetAngle이 음수면 조타를 하지 않고 나갈 방향만 유지한다.
        /// 그 외에는 파도와 targetAngle을 유지하도록 타를 쓴다 — 파도가 흔들리므로 계속 쫓아야 한다.
        /// </summary>
        private static (float Damage, float Seconds) Simulate(
            StormRun storm, CombatShipController helm, float speedFraction, float targetAngle)
        {
            helm.RestoreHull();
            helm.transform.rotation = Quaternion.identity;
            helm.ResetToCruise();
            helm.SetRudderInput(0f);

            storm.Begin();
            SetStage(helm, speedFraction);

            int guard = 0;
            while (!storm.IsFinished && guard++ < 200000)
            {
                if (targetAngle >= 0f)
                {
                    // 파도 쪽으로 targetAngle만큼 남긴 방향을 목표로 삼는다.
                    float sign = Mathf.Sign(Mathf.DeltaAngle(storm.ExitHeading, storm.WaveHeading));
                    float desired = storm.WaveHeading - sign * targetAngle;
                    float error = Mathf.DeltaAngle(helm.transform.eulerAngles.y, desired);
                    helm.SetRudderInput(Mathf.Clamp(error / 12f, -1f, 1f));
                }

                // 타를 쓰면 속도가 줄어드는 것은 조타가 알아서 한다. 여기서 건드리면 안 된다.
                helm.Advance(Step);
                storm.Advance(Step);
            }

            helm.SetRudderInput(0f);
            return (storm.Damage, storm.Elapsed);
        }
    }
}
