using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// "다음 조우까지 건너뛰기"가 이벤트 종류와 무관하게 도는지 확인한다.
    ///
    /// 전에는 해적 발동 지점만 보고 있었다. 폭풍이 지역 상태가 되자 목록에서 조용히 빠졌고,
    /// F10을 눌러도 폭풍을 지나쳐 버렸다 — 종류마다 따로 만들면 반드시 하나를 빠뜨린다.
    /// 지금은 IEncounterSource를 구현한 것을 전부 모아 가장 가까운 것을 고른다.
    /// </summary>
    public static class EncounterSkipCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "건너뛰기";
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        [MenuItem("Tools/Voyage/Run Encounter Skip Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Additive);

            var ship = Object.FindFirstObjectByType<ShipController>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var scheduler = Object.FindFirstObjectByType<PirateEventScheduler>();
            var stormTrigger = Object.FindFirstObjectByType<StormTrigger>();
            var stormZone = Object.FindFirstObjectByType<StormZone>();
            var stage = Object.FindFirstObjectByType<SeaStage>(FindObjectsInactive.Include);

            if (ship == null || route == null || scheduler == null
                || stormTrigger == null || stormZone == null || stage == null)
            {
                Debug.LogError("[건너뛰기] 컴포넌트를 찾지 못했다.");
                return;
            }

            // 씬이 따로라 재생 때 붙는 연결을 여기서 대신 채운다.
            stormTrigger.storm = stage.storm;

            CheckSources();
            CheckStraight(ship, route, scheduler, stormTrigger, stormZone);
            CheckStormAvoided(ship, route, scheduler, stormTrigger, stormZone);

            route.ClearWaypoints();
        }

        /// <summary>씬에 조우 원천이 몇 개나 등록돼 있는지.</summary>
        private static void CheckSources()
        {
            var found = new List<string>();
            foreach (MonoBehaviour behaviour in Object.FindObjectsByType<MonoBehaviour>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (behaviour is IEncounterSource)
                {
                    found.Add(behaviour.GetType().Name);
                }
            }

            Verdict.Say(Tag,
                $"등록된 조우 원천 {found.Count}개 — {string.Join(", ", found)}",
                found.Count >= 2,
                found.Count >= 2 ? "해적과 폭풍이 모두 들어 있다" : null);
        }

        /// <summary>
        /// 직진: 해적 → 폭풍 → 해적 순서로 열려야 한다.
        ///
        /// 5-5 전에는 폭풍 → 해적 → 해적이었다. 조우 발동 눈금이 "목적지까지 얼마나 왔나"에서
        /// "지나온 위험의 몫"으로 바뀌면서 첫 해적이 앞으로 당겨졌기 때문이다 —
        /// 683 km(항로의 25%)에서 <b>445 km</b>(위험의 25%)로. 폭풍 진입은 620 km라
        /// 그 사이에 들어온다. 첫 해적이 위험이 실제로 시작되는 자리로 옮겨간 결과다.
        /// </summary>
        private static void CheckStraight(
            ShipController ship, VoyageRoute route, PirateEventScheduler scheduler,
            StormTrigger stormTrigger, StormZone stormZone)
        {
            route.ClearWaypoints();
            Reset(ship, scheduler, stormTrigger);

            Debug.Log($"[건너뛰기] === 직진 (폭풍 통과 {stormZone.InsideDistance:F0} km) ===");
            var order = Walk(ship, route, scheduler, stormTrigger, 8);

            bool ok = order.Count >= 3 && order[0].Contains("해적")
                      && order[1].Contains("폭풍") && order[2].Contains("해적");
            Verdict.Say(Tag, $"직진 순서 — {string.Join(" → ", order)}", ok, ok ? "폭풍이 먼저다" : null);
        }

        /// <summary>폭풍 우회: 해적 세 번이 열려야 한다.</summary>
        private static void CheckStormAvoided(
            ShipController ship, VoyageRoute route, PirateEventScheduler scheduler,
            StormTrigger stormTrigger, StormZone stormZone)
        {
            DangerZone.Circle circle = stormZone.circles[0];
            Vector3 start = route.StartPoint;
            Vector3 axis = (route.EndPoint - start).normalized;
            Vector3 side = new Vector3(-axis.z, 0f, axis.x);
            float offset = Vector3.Dot(circle.center - start, side);
            Vector3 outward = offset >= 0f ? -side : side;
            Vector3 dodge = circle.center + outward * (circle.radius * 1.12f);

            route.SetWaypoints(new List<Vector3> { new Vector3(dodge.x, 0f, dodge.z) });
            Reset(ship, scheduler, stormTrigger);

            // 폭풍을 피하면 항로가 위험 구역을 더 지나 조우가 늘 수 있다.
            // 개수를 가정하지 말고 남은 것을 전부 훑는다.
            Debug.Log($"[건너뛰기] === 폭풍 우회 (폭풍 통과 {stormZone.InsideDistance:F0} km) ===");
            var order = Walk(ship, route, scheduler, stormTrigger, 8);

            bool ok = order.Count > 0;
            foreach (string entry in order)
            {
                if (entry.Contains("폭풍"))
                {
                    ok = false;
                }
            }

            Verdict.Say(Tag,
                $"우회 순서 — {order.Count}회 / {string.Join(" → ", order)}",
                ok,
                ok ? "전부 해적" : null);

            // 조우를 다 쓴 뒤에는 목적지로 가야 한다.
            bool more = TryNext(out _, out string label);
            Verdict.Say(Tag, $"조우를 다 쓴 뒤 — 남은 조우 {(more ? label : "없음")}", !more, !more ? "F9와 같아진다" : null);
        }

        /// <summary>조우 지점을 차례로 열어 본다. 실제로 발동시키지 않고 목록만 만든다.</summary>
        private static List<string> Walk(
            ShipController ship, VoyageRoute route, PirateEventScheduler scheduler,
            StormTrigger stormTrigger, int count)
        {
            var order = new List<string>();
            float startedAt = ship.TraveledDistance;

            for (int i = 0; i < count; i++)
            {
                if (!TryNext(out float target, out string label))
                {
                    break;
                }

                order.Add(label);

                // 그 지점까지 실제로 항해한 뒤 사건을 하나 소비한다.
                float remaining = target - ship.TraveledDistance;
                if (remaining > 0f)
                {
                    ship.Advance(remaining / Mathf.Max(0.01f, ship.CurrentSpeed));
                }

                Debug.Log($"[건너뛰기]   {i + 1}번째 — {label} / 항로 {target:F0} unit / " +
                          $"진행도 {ship.Progress * 100f:F0}%");

                if (label.Contains("폭풍"))
                {
                    // 폭풍은 지역 상태라 한 번 겪으면 구역을 빠져나갈 때까지 다시 안 난다.
                    stormTrigger.MarkConsumedForTest();
                    scheduler.ConsumeOneTrigger();
                }
                else
                {
                    scheduler.ConsumeOneTrigger();
                }
            }

            // <b>이 걸음에서 배가 실제로 나아갔는가.</b> 이 검사는 순서만 봤고 순서는 항로 거리에서
            // 나오므로, 배가 한 걸음도 안 가도 통과였다 — 2026-09-07~09 에 실제로 그랬다
            // (조타가 안 물린 채 IsHelmStopped 가 참, 진행도 16%·16%·16% 다음 0%·0%·0%).
            // 값은 로그에 찍혔는데 판정이 없어 아무도 안 읽었다. 걸음 전체를 하나로 판정한다 —
            // 지점마다 재면 사건 소비 뒤 한 지점이 0 unit 인 경우가 있어(사건이 자리를 옮긴다)
            // 그건 얼어붙음이 아니다. 얼어붙음은 걸음 전체가 0 이다.
            float walked = ship.TraveledDistance - startedAt;
            Verdict.Say(Tag,
                $"걸음 동안 배가 실제로 나아갔다 — 사건 {order.Count}개 / 간 {walked:F0} unit",
                order.Count == 0 || walked > 0f,
                "0 unit 이면 순서는 맞아도 배가 얼어 있는 것이다 — CruiseSpeed 를 0으로 만든 조건을 볼 것");

            return order;
        }

        private static bool TryNext(out float distance, out string label)
        {
            var sources = new List<IEncounterSource>();
            foreach (MonoBehaviour behaviour in Object.FindObjectsByType<MonoBehaviour>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (behaviour is IEncounterSource source)
                {
                    sources.Add(source);
                }
            }

            return EncounterSchedule.TryGetNext(sources, out distance, out label);
        }

        private static void Reset(
            ShipController ship, PirateEventScheduler scheduler, StormTrigger stormTrigger)
        {
            ship.ResetToStart();
            scheduler.ResetTriggers();
            scheduler.Evaluate();
            stormTrigger.ResetTrigger();
        }
    }
}
