using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 폭풍과 해적 중 어느 쪽을 고를지가 실력에 따라 갈리는지 잰다.
    ///
    /// 폭풍 구역을 지나면 조우 하나가 폭풍이 되고, 피하면 그 자리가 해적으로 돌아온다.
    /// 못하는 사람에게는 폭풍이 싸다 — 조작을 안 해도 손상에 상한이 있다.
    /// 잘하는 사람에게는 해적이 싸다 — 완벽히 막으면 0이다.
    /// 그래서 같은 지도 위에서 "어느 쪽 위험을 고를까"가 실력에 따라 달라져야 한다.
    ///
    /// 한쪽이 항상 답이면 판단이 사라진다. 폭풍이 늘 가벼우면 구역을 찾아다니게 되고,
    /// 늘 무거우면 무조건 피하게 된다. 그 경우를 잡아내는 것이 이 검증의 목적이다.
    ///
    /// 우회 비용은 RouteOptimizer로 잰다 — 내가 그린 항로가 아니라 낼 수 있는 최저 비용이다.
    /// </summary>
    public static class StormBalanceCheck
    {
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";
        private const float Step = 0.05f;

        // BoardingCheck 무개입 평균. 전투 한 번당 약탈당하는 척수.
        private const float NoInterventionRaids = 1.2f;

        [MenuItem("Tools/Voyage/Run Storm Balance Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Additive);

            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var zone = Object.FindFirstObjectByType<DangerZone>();
            var stormZone = Object.FindFirstObjectByType<StormZone>();
            var stage = Object.FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);

            if (route == null || ledger == null || zone == null
                || stormZone == null || stage == null || stage.storm == null)
            {
                Debug.LogError("[폭풍균형] 컴포넌트를 찾지 못했다.");
                return;
            }

            (float bestDamage, float naiveDamage) = MeasureStorm(stage.storm, stage.helm);
            Compare(route, ledger, zone, stormZone, bestDamage, naiveDamage);

            route.ClearWaypoints();
        }

        /// <summary>폭풍 손상을 실제로 돌려 잰다. 계수를 바꾸면 이 값도 따라온다.</summary>
        private static (float Best, float Naive) MeasureStorm(
            StormRun storm, CombatShipController helm)
        {
            float best = float.PositiveInfinity;
            float bestSpeed = 0f;
            float bestAngle = 0f;

            foreach (float fraction in new[] { 0.25f, 0.5f, 0.75f, 1f })
            {
                for (float target = 0f; target <= 60.1f; target += 15f)
                {
                    float damage = Simulate(storm, helm, fraction, target);
                    if (damage < best)
                    {
                        best = damage;
                        bestSpeed = fraction;
                        bestAngle = target;
                    }
                }
            }

            float naive = Simulate(storm, helm, 1f, -1f);

            Debug.Log($"[폭풍균형] 폭풍 손상 — 최선 {best:F1} " +
                      $"(속도 {bestSpeed * 100f:F0}%, 파도와 {bestAngle:F0}°) = " +
                      $"{ContractLedger.FormatAmount(-best * 600f)} / " +
                      $"무개입 {naive:F1} = {ContractLedger.FormatAmount(-naive * 600f)}");

            return (best, naive);
        }

        private static float Simulate(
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
                    float sign = Mathf.Sign(Mathf.DeltaAngle(storm.ExitHeading, storm.WaveHeading));
                    float desired = storm.WaveHeading - sign * targetAngle;
                    float error = Mathf.DeltaAngle(helm.transform.eulerAngles.y, desired);
                    helm.SetRudderInput(Mathf.Clamp(error / 12f, -1f, 1f));
                }

                helm.Advance(Step);
                storm.Advance(Step);
            }

            helm.SetRudderInput(0f);
            return storm.Damage;
        }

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

        /// <summary>폭풍을 지나는 쪽과 피하는 쪽을 실력별로 견준다.</summary>
        private static void Compare(
            VoyageRoute route, ContractLedger ledger, DangerZone zone, StormZone stormZone,
            float bestDamage, float naiveDamage)
        {
            float perKm = ledger.fuelPerKm + ledger.crewPerKm;
            float contractKm = route.ContractDistance;
            float shipping = contractKm * ledger.shippingPerKm;

            // 폭풍을 지나는 쪽 — 직진이 기준이다.
            route.ClearWaypoints();
            int throughEvents = zone.ExpectedEvents;
            int throughPirates = throughEvents - 1;   // 하나는 폭풍이 가져간다
            float throughKm = route.Distance;

            Debug.Log($"[폭풍균형] 폭풍 통과 — 항행 {throughKm:N0} km / 조우 {throughEvents}회 " +
                      $"(해적 {throughPirates} · 폭풍 1) / 추가 비용 $0");

            // 폭풍을 피하는 쪽 — 낼 수 있는 최저 비용으로 잰다.
            List<Vector3> avoid = RouteOptimizer.Minimise(
                route, () => stormZone.InsideDistance, 0.5f, maxWaypoints: 5, restarts: 40);

            if (avoid == null)
            {
                Debug.Log("[폭풍균형] 폭풍 우회 — 경유점 5개로 피할 수 없다 / 실패");
                return;
            }

            route.SetWaypoints(avoid);
            float avoidKm = route.Distance;
            float avoidCost = (avoidKm - contractKm) * perKm;
            int avoidPirates = zone.ExpectedEvents;

            Debug.Log($"[폭풍균형] 폭풍 우회 (최저) — 경유점 {avoid.Count}개 / " +
                      $"항행 {avoidKm:N0} km (+{avoidKm - contractKm:N0}) / " +
                      $"폭풍 통과 {stormZone.InsideDistance:F0} km / 조우 {avoidPirates}회 (전부 해적) / " +
                      $"추가 비용 {ContractLedger.FormatAmount(-avoidCost)}");

            route.ClearWaypoints();

            // 실력 0~1. 폭풍 손상과 약탈률이 함께 좋아진다.
            Debug.Log("[폭풍균형] 실력별 순수익 (실력 0 = 무개입, 1 = 최선)");

            float crossover = -1f;
            string previous = null;

            for (int i = 0; i <= 10; i++)
            {
                float skill = i / 10f;
                float stormCost = Mathf.Lerp(naiveDamage, bestDamage, skill) * ledger.repairPerHullDamage;
                float raids = NoInterventionRaids * (1f - skill);

                float through = shipping - throughKm * perKm - stormCost
                                - throughPirates * raids * ledger.raidLossPerEvent;
                float around = shipping - avoidKm * perKm
                               - avoidPirates * raids * ledger.raidLossPerEvent;

                string pick = through >= around ? "폭풍 통과" : "폭풍 우회";
                if (previous != null && pick != previous && crossover < 0f)
                {
                    crossover = skill;
                }

                previous = pick;

                Debug.Log($"[폭풍균형]   실력 {skill * 100f:F0}% (약탈 {raids:0.00}, 폭풍 " +
                          $"{ContractLedger.FormatAmount(-stormCost)}) — " +
                          $"통과 {ContractLedger.FormatAmount(through)} / " +
                          $"우회 {ContractLedger.FormatAmount(around)} → {pick}");
            }

            // 양 끝의 답이 달라야 판단이 산다.
            float lowStorm = naiveDamage * ledger.repairPerHullDamage;
            float lowThrough = shipping - throughKm * perKm - lowStorm
                               - throughPirates * NoInterventionRaids * ledger.raidLossPerEvent;
            float lowAround = shipping - avoidKm * perKm
                              - avoidPirates * NoInterventionRaids * ledger.raidLossPerEvent;

            float highThrough = shipping - throughKm * perKm - bestDamage * ledger.repairPerHullDamage;
            float highAround = shipping - avoidKm * perKm;

            bool weakPrefersStorm = lowThrough > lowAround;
            bool strongPrefersPirates = highAround > highThrough;

            Debug.Log($"[폭풍균형] 무개입은 폭풍 통과 {(weakPrefersStorm ? "○" : "×")} / " +
                      $"완벽 방어는 폭풍 우회 {(strongPrefersPirates ? "○" : "×")} / " +
                      $"{(weakPrefersStorm && strongPrefersPirates ? "통과 (실력에 따라 갈린다)" : "실패")}");

            if (crossover >= 0f)
            {
                Debug.Log($"[폭풍균형] 갈리는 지점 — 실력 {crossover * 100f:F0}% 안팎");
            }
            else
            {
                Debug.Log($"[폭풍균형] 갈리는 지점 없음 — 전 구간에서 \"{previous}\"가 답이다 / " +
                          $"판단이 사라졌다");
            }
        }
    }
}
