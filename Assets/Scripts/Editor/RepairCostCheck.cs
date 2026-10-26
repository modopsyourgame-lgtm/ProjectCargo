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
    ///
    /// ── ㉯ 칸 순서 판정을 접었다 (2026-09-14) ─────────────────────────
    ///
    /// ㉪ 뒤에 "칸 이름이 위험 순서를 지킨다"가 실패했다 — 가까움 -$1,630 &lt; 중간 -$6,318 &gt; 먼 고위험 -$4,543.
    /// 값으로 가르니(Tools/landprobe --slots, 같은 씨앗 4242 × 250회 × 6항구로 이 검사의 수를 글자까지 되찾는다):
    ///
    ///   폭풍 값은 15쌍 전수 그대로다. 바뀐 것은 Penang 출발 한 곳 — Penang–Colombo 바닥이 스리랑카를 돌아
    ///   2,280 → 2,338 km 가 되며 거리 순위에서 Penang–Kolkata(2,314, 폭풍 1,344 km)와 24 km 차로 자리를 바꿨다.
    ///   중간 칸은 후보 [2] 고정이라 Penang 250회 전부가 Colombo(폭풍 0)에서 Kolkata 로 갔다:
    ///   +1,344 × 250 / 1,500 = +224 km/계약 × $9 = +$2,016 → 중간 -$4,302 → -$6,318. 합이 정확히 맞는다.
    ///
    ///   그리고 <b>판정이 통과하던 때도 같은 우연 위에 있었다</b> — ㉪ 전 씬으로 돌리면 -$4,302 / -$5,478 인데,
    ///   그건 "Penang 에서 Colombo 직선이 Kolkata 보다 34 km 짧다"는 반대 방향의 우연이다.
    ///
    /// 뽑기가 "고위험"으로 뜻하는 것은 <b>화물</b>이다(ContractBoard: 약탈 손실 $24k/$40k 짜리 후보를 고른다).
    /// 폭풍은 뽑기의 입력에 없다. 이 판정은 뽑기가 한 적 없는 약속을 재고 있었다.
    ///
    /// 세 길을 값으로 견줬다:
    ///   (a) 고위험 칸을 폭풍 최대로 고르기 — 수리비 순서는 통과(-$1,630 &lt; -$2,996 &lt; -$9,339)하지만
    ///       <b>조우 순서가 깨진다</b>(중간 3.24 &gt; 고위험 2.33). ContractDrawCheck 의 칸 성격 판정이 실패로 간다.
    ///       이 지도에서 먼 쌍들은 폭풍과 조우가 반대로 가서, 거리 칸 하나에 두 위험 축의 순서를 같이 못 건다.
    ///   (b) 이름은 두고 값 바꾸기 — 먼 고위험 후보에 폭풍 걸린 쪽 우선(b1)은 -$5,588 로 중간 -$6,318 에 못 닿고,
    ///       정렬 열쇠를 직선 km 로 되돌리기(b2)는 일부러 바닥 km 로 바꾼 설계를 되돌려 반대 우연에 다시 얹는 것이다.
    ///   (c) <b>판정을 접는다 — 이것으로 했다.</b> 칸별 평균은 값으로 계속 남긴다(로그). 칸 이름은 화면에 안 오르고
    ///       그 사실을 ContractSelectCheck 가 판정으로 지키므로 플레이어가 잃는 것은 없다.
    ///
    /// 함께 고친 것(b3): 뽑힌 계약의 수리비를 <b>직선</b> 폭풍이 아니라 화면이 적는 바닥 항로의 폭풍
    /// (<see cref="ContractOffer.StormKm"/>)으로 잰다. 직선은 플레이어가 서 본 적 없는 항로다 —
    /// Singapore–Colombo 는 직선 폭풍 669 km / 바닥 0 km 다. 쌍 전수(<see cref="CheckEveryPair"/>)는 이름대로 직선 그대로 둔다.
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
                      $"폭풍 1 km당 {ContractLedger.FormatAmount(-StormDamage.ForInsideKm(1f, trigger.damagePerInsideKm) * ledger.repairPerHullDamage)}");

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
                    float damage = StormDamage.ForInsideKm(stormKm, trigger.damagePerInsideKm);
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

                        // 바닥 항로의 폭풍이다 — 화면이 적고 플레이어가 실제로 출항하는 항로.
                        // 직선(storm.MeasureInside(route.Points))으로 재던 것을 (b3)에서 바꿨다.
                        float cost = StormDamage.ForInsideKm(offer.StormKm, trigger.damagePerInsideKm)
                                     * ledger.repairPerHullDamage;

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

            // 칸 이름은 거리(바닥 km)로 붙고 "고위험"은 화물이다. 폭풍은 뽑기의 입력에 없다 —
            // 그래서 칸별 폭풍 수리비의 순서는 <b>판정이 아니라 값</b>이다 (위 ㉯ 주석).
            // 2026-09-14 까지 여기 있던 "칸 이름이 위험 순서를 지킨다" 판정은 뽑기가 한 적 없는 약속을 재고 있었다.
            perSlot.TryGetValue(ContractBoard.SlotNear, out float near);
            perSlot.TryGetValue(ContractBoard.SlotMiddle, out float middle);
            perSlot.TryGetValue(ContractBoard.SlotFarRisky, out float far);
            counts.TryGetValue(ContractBoard.SlotNear, out int nearN);
            counts.TryGetValue(ContractBoard.SlotMiddle, out int middleN);
            counts.TryGetValue(ContractBoard.SlotFarRisky, out int farN);

            float nearAvg = nearN > 0 ? near / nearN : 0f;
            float middleAvg = middleN > 0 ? middle / middleN : 0f;
            float farAvg = farN > 0 ? far / farN : 0f;

            Debug.Log($"[수리비] 칸별 평균 (바닥 항로 폭풍, 판정 아님) — 가까움 {ContractLedger.FormatAmount(-nearAvg)} / " +
                      $"중간 {ContractLedger.FormatAmount(-middleAvg)} / " +
                      $"먼 고위험 {ContractLedger.FormatAmount(-farAvg)} " +
                      "(칸 이름은 거리와 화물로 붙는다. 폭풍 순서를 약속한 적이 없어 여기서 판정하지 않는다)");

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
