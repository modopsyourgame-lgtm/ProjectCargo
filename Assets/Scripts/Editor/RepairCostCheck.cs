using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 계약 하나에 수리비가 얼마나 드는지 잰다.
    ///
    /// 5-4를 시작하면서 "계약당 평균 수리비가 15배로 튀었다"는 값을 근거로 쓰려다 보니,
    /// 그 값을 재는 검사가 어디에도 없었다. 이전 세션의 측정값이고 그 뒤로 구역 배치와
    /// 계약 뽑기가 통째로 바뀌었다. 고치기 전에 지금 얼마인지부터 알아야 한다.
    ///
    /// 재면서 알게 된 것이 하나 있다. 게임 코드에서 TakeHullDamage를 부르는 자리는
    /// StormRun 하나뿐이다 — <b>전투는 선체를 깎지 않는다.</b> 해적은 화물을 약탈할 뿐이다.
    /// 그래서 수리비는 통째로 폭풍에서 온다. 폭풍을 안 지나는 계약의 수리비는 0이다.
    ///
    /// 여기서는 균형을 판단하지 않는다. 목표 범위를 정하는 것은 값을 본 다음 일이다.
    /// 이 검사가 하는 일은 "지금 얼마인가"를 값으로 남기고, 그 값이 실제로 재어졌는지
    /// 확인하는 것뿐이다.
    ///
    /// 재고 나서 5-4로 넘긴 것 둘 (여기서 고치지 않는다):
    ///   - 분포가 $0 아니면 -$6,000 이상으로 갈리고 그 사이가 없다. 폭풍 원이 크고 개수가
    ///     적어서 생기는 모양이라 배치 문제다.
    ///   - "중간" 칸이 "먼 고위험"보다 폭풍을 더 자주 만난다(67% 대 58%). 평균 수리비 순서는
    ///     지켜지므로 아래 판정은 통과하지만, 배치가 만든 우연이지 설계가 아니다.
    /// </summary>
    public static class RepairCostCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "수리비";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>뽑기 표본. 칸별 평균을 보려면 한 항구당 이 정도는 돌려야 값이 안 흔들린다.</summary>
        private const int DrawsPerPort = 250;

        private static int failures;

        [MenuItem("Tools/Voyage/Run Repair Cost Check")]
        public static void Run()
        {
            failures = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var storm = Object.FindFirstObjectByType<StormZone>();
            var trigger = Object.FindFirstObjectByType<StormTrigger>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            var board = Object.FindFirstObjectByType<ContractBoard>();

            if (route == null || storm == null || trigger == null
                || ledger == null || registry == null || board == null)
            {
                Debug.LogError($"[수리비] 구성 누락 — 항로 {route != null} / 폭풍 {storm != null} / " +
                               $"방아쇠 {trigger != null} / 수지 {ledger != null} / " +
                               $"항구 {registry != null} / 계약판 {board != null}");
                failures++;
                return;
            }

            Debug.Log($"[수리비] 단가 — 손상 1당 {ContractLedger.FormatAmount(-ledger.repairPerHullDamage)} / " +
                      $"폭풍 구역 1 km당 손상 {trigger.damagePerInsideKm:F3} → " +
                      $"폭풍 1 km당 {ContractLedger.FormatAmount(-trigger.damagePerInsideKm * ledger.repairPerHullDamage)}");

            int pairs = CheckEveryPair(route, storm, trigger, ledger, registry);
            int draws = CheckDrawnContracts(route, storm, trigger, ledger, registry, board);

            Report($"이 검사가 실제로 쟀다 — 항구 쌍 {pairs}개 / 뽑은 계약 {draws}개",
                   pairs > 0 && draws > 0);

            Debug.Log($"[수리비] 끝 — 실패 {failures}건");
        }

        /// <summary>항구 쌍 전수. 곧게 갔을 때 폭풍을 얼마나 지나고 수리비가 얼마인지.</summary>
        private static int CheckEveryPair(
            VoyageRoute route, StormZone storm, StormTrigger trigger,
            ContractLedger ledger, PortRegistry registry)
        {
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;

            var rows = new List<(float Cost, string Pair, float Km, float StormKm, float Damage)>();
            int withStorm = 0;

            for (int a = 0; a < registry.ports.Count; a++)
            {
                for (int b = a + 1; b < registry.ports.Count; b++)
                {
                    route.origin = registry.ports[a];
                    route.destination = registry.ports[b];
                    route.ClearWaypoints();

                    float stormKm = storm.MeasureInside(route.Points);
                    float damage = stormKm * trigger.damagePerInsideKm;
                    float cost = damage * ledger.repairPerHullDamage;

                    if (stormKm > 0f)
                    {
                        withStorm++;
                    }

                    rows.Add((cost, $"{route.origin.portName}–{route.destination.portName}",
                              route.ContractDistance, stormKm, damage));
                }
            }

            rows.Sort((x, y) => y.Cost.CompareTo(x.Cost));

            float total = 0f;
            foreach ((float cost, string pair, float km, float stormKm, float damage) in rows)
            {
                total += cost;
                Debug.Log($"[수리비]   {pair,-22} {km,6:F0} km / 폭풍 {stormKm,5:F0} km " +
                          $"({(km > 0f ? stormKm / km * 100f : 0f),4:F0}%) / 손상 {damage,5:F1} / " +
                          $"수리 {ContractLedger.FormatAmount(-cost)}");
            }

            Debug.Log($"[수리비] 쌍 전수 — {rows.Count}쌍 / 폭풍이 걸리는 쌍 {withStorm}개 / " +
                      $"쌍 평균 {ContractLedger.FormatAmount(-total / Mathf.Max(1, rows.Count))} / " +
                      $"최대 {ContractLedger.FormatAmount(-rows[0].Cost)} ({rows[0].Pair})");

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();

            // 폭풍이 어느 쌍에도 안 걸리면 폭풍 배치가 깨진 것이다. 그때 수리비 0은
            // "균형이 맞다"가 아니라 "폭풍이 사라졌다"는 뜻인데, 화면에서는 구별되지 않는다.
            Report($"폭풍을 지나는 항구 쌍이 있다 — {rows.Count}쌍 중 {withStorm}개", withStorm > 0);

            return rows.Count;
        }

        /// <summary>
        /// 실제로 뽑히는 계약 기준의 평균. 쌍 전수 평균과 다르다 —
        /// 뽑기가 칸마다 다른 거리대에서 고르므로 어떤 쌍은 자주, 어떤 쌍은 드물게 나온다.
        /// 플레이어가 겪는 값은 이쪽이다.
        /// </summary>
        private static int CheckDrawnContracts(
            VoyageRoute route, StormZone storm, StormTrigger trigger,
            ContractLedger ledger, PortRegistry registry, ContractBoard board)
        {
            PortMarker savedOrigin = route.origin;
            PortMarker savedDestination = route.destination;

            // 칸 이름은 뽑기가 붙여 준다. 여기서 순서를 짐작해 이름을 짓지 않는다 —
            // 뽑기 규칙이 바뀌면 조용히 엉뚱한 이름이 붙는다.
            var perSlot = new Dictionary<string, float>();
            var stormPerSlot = new Dictionary<string, int>();
            var counts = new Dictionary<string, int>();

            int drawn = 0;
            float total = 0f;
            int withStorm = 0;
            float worst = 0f;
            string worstPair = string.Empty;

            var random = new System.Random(4242);

            foreach (PortMarker origin in registry.ports)
            {
                for (int i = 0; i < DrawsPerPort; i++)
                {
                    IReadOnlyList<ContractOffer> offers = board.Draw(origin, null, random);
                    for (int slot = 0; slot < offers.Count && slot < ContractBoard.SlotCount; slot++)
                    {
                        ContractOffer offer = offers[slot];

                        route.origin = offer.Contract.origin;
                        route.destination = offer.Contract.destination;
                        route.ClearWaypoints();

                        float cost = storm.MeasureInside(route.Points)
                                     * trigger.damagePerInsideKm * ledger.repairPerHullDamage;

                        drawn++;
                        total += cost;

                        string name = offer.Slot;
                        perSlot.TryGetValue(name, out float sum);
                        perSlot[name] = sum + cost;
                        counts.TryGetValue(name, out int seen);
                        counts[name] = seen + 1;

                        if (cost > 0f)
                        {
                            withStorm++;
                            stormPerSlot.TryGetValue(name, out int hit);
                            stormPerSlot[name] = hit + 1;
                        }

                        if (cost > worst)
                        {
                            worst = cost;
                            worstPair = $"{route.origin.portName}–{route.destination.portName}";
                        }
                    }
                }
            }

            foreach (KeyValuePair<string, int> pair in counts)
            {
                stormPerSlot.TryGetValue(pair.Key, out int stormy);
                Debug.Log($"[수리비]   {pair.Key,-10} 평균 " +
                          $"{ContractLedger.FormatAmount(-perSlot[pair.Key] / pair.Value)} / " +
                          $"폭풍 걸린 비율 {stormy * 100f / pair.Value:F0}%");
            }

            // 칸 이름이 실제 위험과 어긋나면 항구 화면이 거짓말을 하는 셈이다.
            // 지금은 칸 이름을 화면에 안 띄우므로 당장 거짓말은 아니지만, 값으로 감시해 둔다.
            perSlot.TryGetValue(ContractBoard.SlotNear, out float near);
            perSlot.TryGetValue(ContractBoard.SlotMiddle, out float middle);
            perSlot.TryGetValue(ContractBoard.SlotFarRisky, out float far);
            counts.TryGetValue(ContractBoard.SlotNear, out int nearN);
            counts.TryGetValue(ContractBoard.SlotMiddle, out int middleN);
            counts.TryGetValue(ContractBoard.SlotFarRisky, out int farN);

            float nearAvg = nearN > 0 ? near / nearN : 0f;
            float middleAvg = middleN > 0 ? middle / middleN : 0f;
            float farAvg = farN > 0 ? far / farN : 0f;

            Report($"칸 이름이 위험 순서를 지킨다 — 가까움 {ContractLedger.FormatAmount(-nearAvg)} " +
                   $"< 중간 {ContractLedger.FormatAmount(-middleAvg)} " +
                   $"<= 먼 고위험 {ContractLedger.FormatAmount(-farAvg)}",
                   nearN > 0 && middleN > 0 && farN > 0
                   && nearAvg < middleAvg && middleAvg <= farAvg);

            Debug.Log($"[수리비] 뽑힌 계약 {drawn}개 — 평균 수리비 " +
                      $"{ContractLedger.FormatAmount(-total / Mathf.Max(1, drawn))} / " +
                      $"폭풍 걸린 비율 {withStorm * 100f / Mathf.Max(1, drawn):F0}% / " +
                      $"최대 {ContractLedger.FormatAmount(-worst)} ({worstPair})");

            route.origin = savedOrigin;
            route.destination = savedDestination;
            route.ClearWaypoints();

            return drawn;
        }

        private static void Report(string message, bool passed)
        {
            if (!passed)
            {
                failures++;
            }

            Verdict.Say(Tag, message, passed);
        }
    }
}
