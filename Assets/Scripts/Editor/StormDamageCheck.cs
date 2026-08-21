using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 폭풍의 각도 축을 확인한다.
    ///
    /// 걱정했던 것은 "파도를 정면으로 받는 게 언제나 답"이 되어 판단이 사라지는 경우다.
    /// 그렇게 되지 않는 이유는 뱃머리를 파도로 돌리면 나가는 속도가 줄어 더 오래 갇히기 때문이다.
    /// 그래서 완전 정면이 부분 회두보다 나빠야 하고, 중간 어딘가에 최적이 있어야 한다.
    ///
    /// 각도 축만 보기 위해 파도 흔들림은 꺼 둔다. 흔들림이 속도 축에 걸리는 문제는 4-5에서 본다.
    /// </summary>
    public static class StormDamageCheck
    {
        [MenuItem("Tools/Voyage/Run Storm Damage Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Single);

            var stage = Object.FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);
            if (stage == null || stage.storm == null || stage.helm == null)
            {
                Debug.LogError("[폭풍손상] 컴포넌트를 찾지 못했다.");
                return;
            }

            StormRun storm = stage.storm;
            CombatShipController helm = stage.helm;

            Debug.Log($"[폭풍손상] 계수 — 상수 {storm.baseDamageRate:F4} / " +
                      $"속도계수 {storm.speedDamageFactor:F6} / 옆구리 배수 {storm.sideMultiplier:F1} / " +
                      $"통과 거리 {storm.crossingDistance:F0} m / 파도 어긋남 {storm.waveOffsetDegrees:F0}°");

            CheckAngleFactor(storm, helm);
            CheckAngleSweep(storm, helm, stage);
            CheckTargets(storm, helm, stage);
        }

        /// <summary>각도 배수 자체가 맞는지. 정면 1배, 옆구리 sideMultiplier배.</summary>
        private static void CheckAngleFactor(StormRun storm, CombatShipController helm)
        {
            storm.swingDegrees = 0f;
            storm.Begin();

            foreach (float angle in new[] { 0f, 30f, 45f, 60f, 90f })
            {
                helm.transform.rotation = Quaternion.Euler(0f, storm.WaveHeading + angle, 0f);
                Debug.Log($"[폭풍손상] 파도와 {angle:F0}° — 배수 {storm.AngleFactor:F2}");
            }

            helm.transform.rotation = Quaternion.Euler(0f, storm.WaveHeading, 0f);
            bool head = Mathf.Abs(storm.AngleFactor - 1f) < 0.01f;

            helm.transform.rotation = Quaternion.Euler(0f, storm.WaveHeading + 90f, 0f);
            bool side = Mathf.Abs(storm.AngleFactor - storm.sideMultiplier) < 0.01f;

            Debug.Log($"[폭풍손상] 정면 1배 · 옆구리 {storm.sideMultiplier:F1}배 — " +
                      $"{(head && side ? "통과" : "실패")}");
        }

        /// <summary>
        /// 뱃머리를 얼마나 틀지 훑는다. 속도는 고정하고 각도만 본다.
        /// 완전 정면(파도 어긋남만큼 틀기)이 부분 회두보다 나빠야 한다.
        /// </summary>
        private static void CheckAngleSweep(StormRun storm, CombatShipController helm, SeaStage stage)
        {
            storm.swingDegrees = 0f;

            float bestDamage = float.PositiveInfinity;
            float bestTurn = 0f;
            float headOn = 0f;
            float straight = 0f;

            for (float turn = 0f; turn <= storm.waveOffsetDegrees + 0.1f; turn += 10f)
            {
                (float damage, float seconds) = Simulate(storm, helm, stage, 0.75f, turn);

                Debug.Log($"[폭풍손상] {turn:F0}° 틀기 (파도와 {storm.waveOffsetDegrees - turn:F0}°) — " +
                          $"손상 {damage:F1} / {seconds:F0}초");

                if (damage < bestDamage)
                {
                    bestDamage = damage;
                    bestTurn = turn;
                }

                if (Mathf.Approximately(turn, 0f)) { straight = damage; }
                if (turn >= storm.waveOffsetDegrees - 0.1f) { headOn = damage; }
            }

            Debug.Log($"[폭풍손상] 최적 회두 {bestTurn:F0}° (손상 {bestDamage:F1}) / " +
                      $"항로 그대로 {straight:F1} / 완전 정면 {headOn:F1}");

            bool interior = bestTurn > 0.1f && bestTurn < storm.waveOffsetDegrees - 0.1f;
            Debug.Log($"[폭풍손상] 완전 정면이 답이 아니다 — 정면 {headOn:F1} > 최적 {bestDamage:F1} / " +
                      $"{(headOn > bestDamage && interior ? "통과 (중간에 최적이 있다)" : "실패")}");
        }

        /// <summary>설계 목표에 닿는지. 최선 10 / 무개입 19.</summary>
        private static void CheckTargets(StormRun storm, CombatShipController helm, SeaStage stage)
        {
            storm.swingDegrees = 0f;

            float best = float.PositiveInfinity;
            float bestSpeed = 0f;
            float bestTurn = 0f;

            foreach (float stage01 in new[] { 0.25f, 0.5f, 0.75f, 1f })
            {
                for (float turn = 0f; turn <= storm.waveOffsetDegrees + 0.1f; turn += 5f)
                {
                    (float damage, _) = Simulate(storm, helm, stage, stage01, turn);
                    if (damage < best)
                    {
                        best = damage;
                        bestSpeed = stage01;
                        bestTurn = turn;
                    }
                }
            }

            (float naive, float naiveSeconds) = Simulate(storm, helm, stage, 1f, 0f);

            // 여기 값은 파도를 고정한 것이라 실제 플레이보다 낮게 나온다.
            // 절대값이 수지 목표($6,000 / $11,397)에 맞는지는 흔들림을 켜고 재는
            // StormSpeedCheck가 판단한다. 이 검증이 볼 것은 각도 축의 모양이다.
            Debug.Log($"[폭풍손상] 최선 (흔들림 없음) — 손상 {best:F1} (속도 {bestSpeed * 100f:F0}%, " +
                      $"{bestTurn:F0}° 틀기) / {ContractLedger.FormatAmount(-best * 600f)}");
            Debug.Log($"[폭풍손상] 무개입 (흔들림 없음) — 손상 {naive:F1} ({naiveSeconds:F0}초) / " +
                      $"{ContractLedger.FormatAmount(-naive * 600f)}");
            Debug.Log($"[폭풍손상] 실력 격차 {naive / Mathf.Max(0.01f, best):F2}:1 / " +
                      $"{(naive > best * 1.5f ? "통과" : "실패")}");
        }

        /// <summary>
        /// 폭풍 한 번을 돌린다. 조타 동역학을 빼고 뱃머리를 직접 고정해 각도 축만 남긴다.
        /// 타를 써서 각을 잡게 하면 선회 지연이 섞여 각도의 효과만 볼 수 없다.
        /// </summary>
        private static (float Damage, float Seconds) Simulate(
            StormRun storm, CombatShipController helm, SeaStage stage, float speedFraction, float turn)
        {
            helm.RestoreHull();
            helm.transform.rotation = Quaternion.identity;
            helm.ResetToCruise();

            storm.Begin();

            // 나갈 방향에서 파도 쪽으로 turn만큼 튼다.
            float sign = Mathf.Sign(Mathf.DeltaAngle(storm.ExitHeading, storm.WaveHeading));
            helm.transform.rotation = Quaternion.Euler(0f, storm.ExitHeading + sign * turn, 0f);

            // 속도는 단계가 아니라 값으로 고정한다. 가감속이 섞이면 각도 비교가 흐려진다.
            helm.SetSpeedDirect(helm.maxSpeed * speedFraction);

            int guard = 0;
            while (!storm.IsFinished && guard++ < 200000)
            {
                storm.Advance(0.05f);
            }

            return (storm.Damage, storm.Elapsed);
        }
    }
}
