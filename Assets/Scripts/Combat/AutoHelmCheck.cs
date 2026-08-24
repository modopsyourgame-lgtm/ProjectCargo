#if UNITY_EDITOR
using System;
using System.Collections;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 자동 항해가 조타를 거치는지 확인한다.
    ///
    /// 전에는 항로에서 되짚은 좌표에 배를 놓고 뱃머리만 갈아 끼웠다 — 경유점에서 순간회전했다.
    /// 그러면 물리적으로 불가능한 각도의 V자 탈출이 공짜가 되어, 폭풍에서 그리는 항로의
    /// "이 각도로 꺾이나?"라는 판단이 통째로 사라진다.
    ///
    /// 그래서 세 가지를 값으로 확인한다.
    ///   1. 한 프레임에 도는 각이 최대 선회 각속도를 넘지 않는가 (순간회전이 없는가)
    ///   2. 타가 실제로 잡히는가 (타각 막대가 움직일 값이 있는가)
    ///   3. 크게 돈 만큼 실제 항행 거리가 늘고, 그게 연료비에 반영되는가
    ///
    /// 환경변수 VOYAGE_AUTOHELM_CHECK=1 일 때만 동작한다.
    /// </summary>
    [PlayModeCheck("VOYAGE_AUTOHELM_CHECK")]
    public static class AutoHelmCheck
    {
        /// <summary>이 검사를 켜는 환경변수 이름. 진입점이 같은 이름을 켜야 짝이 맞는다.</summary>
        public const string Flag = "VOYAGE_AUTOHELM_CHECK";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Environment.GetEnvironmentVariable(Flag) != "1")
            {
                return;
            }

            var host = new GameObject("AutoHelmCheck");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Runner>();
        }

        private class Runner : MonoBehaviour
        {
            private int failures;

            private ShipController ship;
            private VoyageRoute route;
            private ContractLedger ledger;
            private SeaStage stage;
            private TimeAccelerator accelerator;

            private IEnumerator Start()
            {
                float waited = 0f;
                SeaStageLoader loader = null;
                while (waited < 20f)
                {
                    loader = FindFirstObjectByType<SeaStageLoader>();
                    if (loader != null && loader.IsReady)
                    {
                        break;
                    }

                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                ship = FindFirstObjectByType<ShipController>();
                route = FindFirstObjectByType<VoyageRoute>();
                ledger = FindFirstObjectByType<ContractLedger>();
                accelerator = FindFirstObjectByType<TimeAccelerator>();
                stage = loader != null ? loader.Stage : null;

                if (ship == null || route == null || ledger == null || stage == null)
                {
                    Debug.LogError($"[자동조타] 컴포넌트 누락 — 배 {ship != null} / 항로 {route != null} / " +
                                   $"수지 {ledger != null} / 무대 {stage != null}");
                    failures++;
                    Finish();
                    yield break;
                }

                Debug.Log($"[자동조타] 조타 연결 {(ship.helm != null ? "있음" : "없음")} / " +
                          $"최대 선회 {(ship.helm != null ? ship.helm.maxTurnRate : 0f):0.#}°/s / " +
                          $"타각 이동 {(ship.helm != null ? ship.helm.rudderTravelSeconds : 0f):0.#}초 / " +
                          $"선회 반경 {ship.TurningRadius:F1} unit / 겨눔 거리 {ship.LookaheadDistance:F1} unit");

                if (ship.helm == null)
                {
                    Debug.LogError("[자동조타] 조타가 연결되지 않아 확인할 수 없다.");
                    failures++;
                    Finish();
                    yield break;
                }

                yield return StraightLeg();
                yield return SharpCorner();
                yield return WholeVoyage();

                Finish();
            }

            /// <summary>직선 구간에서는 타가 중앙에 머물고 진척이 그대로여야 한다.</summary>
            private IEnumerator StraightLeg()
            {
                float sailedBefore = ship.TotalSailedDistance;
                float traveledBefore = ship.TraveledDistance;
                float maxRudder = 0f;

                float waited = 0f;
                while (waited < 1.5f)
                {
                    waited += Time.unscaledDeltaTime;
                    maxRudder = Mathf.Max(maxRudder, Mathf.Abs(ship.helm.CurrentRudder));
                    yield return null;
                }

                float sailed = ship.TotalSailedDistance - sailedBefore;
                float traveled = ship.TraveledDistance - traveledBefore;

                Report($"직선 구간 — 타각 최대 {maxRudder:F3} / 지나온 {sailed:F1} vs 진척 {traveled:F1} unit " +
                       $"(차이 {sailed - traveled:F3})",
                       maxRudder < 0.02f && Mathf.Abs(sailed - traveled) < sailed * 0.01f + 0.01f);
            }

            /// <summary>급하게 꺾은 항로에서 배가 실제로 크게 도는지.</summary>
            private IEnumerator SharpCorner()
            {
                // 배 앞 40 unit, 옆으로 250 unit. 81도를 꺾어야 하는 급한 코너다.
                Vector3 forward = ship.transform.forward;
                Vector3 side = new Vector3(-forward.z, 0f, forward.x);
                Vector3 corner = ship.transform.position + forward * 40f + side * 250f;

                route.SetWaypoints(new[] { new Vector3(corner.x, 0f, corner.z) });
                ship.RebaseRouteToShip();

                float plannedDistance = route.Distance;
                float sailedBefore = ship.TotalSailedDistance;
                float traveledBefore = ship.TraveledDistance;
                float startHeading = ship.transform.eulerAngles.y;

                float maxRudder = 0f;
                float worstOvershoot = 0f;
                float previousHeading = startHeading;
                int turningFrames = 0;

                float scale = Time.timeScale;
                Time.timeScale = 10f;

                float waited = 0f;
                while (waited < 12f && !ship.IsDocked)
                {
                    float before = previousHeading;
                    yield return null;
                    waited += Time.unscaledDeltaTime;

                    float now = ship.transform.eulerAngles.y;
                    float turned = Mathf.Abs(Mathf.DeltaAngle(before, now));
                    previousHeading = now;

                    // 이 프레임에 허용된 최대 회전. 배속이 붙으면 시계도 같이 빨라진다.
                    float multiplier = accelerator != null ? accelerator.Multiplier : 1f;
                    float allowed = ship.helm.maxTurnRate * Time.deltaTime * multiplier;
                    worstOvershoot = Mathf.Max(worstOvershoot, turned - allowed);

                    if (turned > 0.001f)
                    {
                        turningFrames++;
                    }

                    maxRudder = Mathf.Max(maxRudder, Mathf.Abs(ship.helm.CurrentRudder));

                    // 코너를 돌아 방향이 충분히 바뀌었으면 끝낸다.
                    if (Mathf.Abs(Mathf.DeltaAngle(startHeading, now)) > 40f && maxRudder > 0.5f
                        && ship.TraveledDistance - traveledBefore > 150f)
                    {
                        break;
                    }
                }

                Time.timeScale = scale;

                float turnedTotal = Mathf.Abs(Mathf.DeltaAngle(startHeading, ship.transform.eulerAngles.y));
                float sailed = ship.TotalSailedDistance - sailedBefore;
                float traveled = ship.TraveledDistance - traveledBefore;

                Debug.Log($"[자동조타] 코너 — 계획 항로 {plannedDistance:F0} unit / " +
                          $"{waited:F1}초(10배속) 동안 뱃머리 {turnedTotal:F1}도 / " +
                          $"타각 최대 {maxRudder:F2} / 회전 프레임 {turningFrames}");

                Report($"순간회전이 없다 — 한 프레임 최대 초과분 {worstOvershoot:F4}도", worstOvershoot < 0.01f);
                Report($"타가 실제로 잡힌다 — 최대 {maxRudder:F2}", maxRudder > 0.5f);
                Report($"돌면서 여러 프레임에 걸쳐 돌았다 — {turningFrames}프레임", turningFrames > 30);

                float wasted = sailed - traveled;
                float perKm = ledger.fuelPerKm + ledger.crewPerKm;
                Debug.Log($"[자동조타] 거리 — 지나온 {sailed:F1} unit / 항로 진척 {traveled:F1} unit / " +
                          $"더 든 거리 {wasted:F1} unit = {ContractLedger.FormatAmount(-wasted * perKm)}");

                Report($"크게 돈 만큼 거리가 더 든다 — {wasted:F1} unit", wasted > 1f);

                float fuelBefore = ledger.Fuel;
                Report($"그 거리가 연료비에 들어간다 — 지나온 거리 기준 {ledger.SailedKm:F0} km / " +
                       $"연료 {ContractLedger.FormatAmount(-fuelBefore)}",
                       Mathf.Abs(ledger.SailedKm - ship.TotalSailedDistance) < 1f);

                route.ClearWaypoints();
            }

            /// <summary>
            /// 꺾인 항로를 끝까지 항해해, 실제 항행 거리가 계획보다 얼마나 긴지 잰다.
            ///
            /// 정박까지 가는 것 자체가 확인 항목이다 — 조타를 거치면 코너에서 크게 돌므로,
            /// 지나쳐서 빙빙 도는 항로가 생기면 배가 영영 도착하지 않을 수 있다.
            /// 조우는 꺼 둔다. 여기서 보려는 것은 조타이지 전투가 아니다.
            /// </summary>
            private IEnumerator WholeVoyage()
            {
                var scheduler = FindFirstObjectByType<PirateEventScheduler>();
                var trigger = FindFirstObjectByType<StormTrigger>();
                if (scheduler != null) { scheduler.enabled = false; }
                if (trigger != null) { trigger.enabled = false; }

                ship.ResetToStart();
                yield return null;

                // 항로 중간을 옆으로 크게 당긴 지그재그. 코너가 둘 생긴다.
                Vector3 start = route.StartPoint;
                Vector3 end = route.EndPoint;
                Vector3 axis = (end - start).normalized;
                Vector3 side = new Vector3(-axis.z, 0f, axis.x);
                float length = Vector3.Distance(start, end);

                route.SetWaypoints(new[]
                {
                    start + axis * (length * 0.33f) + side * 500f,
                    start + axis * (length * 0.66f) - side * 500f,
                });

                float planned = route.Distance;
                float sailedBefore = ship.TotalSailedDistance;

                if (accelerator != null)
                {
                    accelerator.SelectStep(3);
                }

                float scale = Time.timeScale;
                Time.timeScale = 10f;

                float waited = 0f;
                while (!ship.IsDocked && waited < 90f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                Time.timeScale = scale;

                float sailed = ship.TotalSailedDistance - sailedBefore;
                float extra = sailed - planned;
                float perKm = ledger.fuelPerKm + ledger.crewPerKm;

                Debug.Log($"[자동조타] 지그재그 항해 — 계획 {planned:F0} km / 실제 {sailed:F0} km / " +
                          $"차이 +{extra:F0} km = {ContractLedger.FormatAmount(-extra * perKm)} / " +
                          $"{waited:F0}초(8배속·10배속 재생) / 정박 {ship.IsDocked}");

                Report($"꺾인 항로에서도 정박한다 — {ship.IsDocked} / " +
                       $"목적지까지 {ship.DistanceToDestination:F0} unit", ship.IsDocked);
                Report($"실제 항행 거리가 계획보다 길다 — +{extra:F0} km ({extra / planned * 100f:F1}%)",
                       extra > 1f);

                if (scheduler != null) { scheduler.enabled = true; }
                if (trigger != null) { trigger.enabled = true; }
                route.ClearWaypoints();
            }

            private void Report(string message, bool passed)
            {
                if (!passed)
                {
                    failures++;
                }

                Debug.Log($"[자동조타] {message} / {(passed ? "통과" : "실패")}");
            }

            private void Finish()
            {
                Debug.Log($"[자동조타] 끝 — 실패 {failures}건");
                PlayCheckExit.Finish("자동조타", Flag, failures);
            }
        }
    }
}
#endif
