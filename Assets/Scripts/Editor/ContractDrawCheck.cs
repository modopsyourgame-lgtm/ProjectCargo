using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 계약 뽑기가 규칙을 지키는지 확인한다.
    ///
    /// 뽑기는 무작위라 한 번 돌려 보고는 아무것도 알 수 없다. "이번엔 안 겹쳤다"와
    /// "겹칠 수 없다"는 화면에서 구별되지 않는다 — 그래서 1,000회를 돌려 집계로 본다.
    ///
    /// 항구 여섯 개를 각각 출발항으로 두고 전부 돌린다. 후보 수가 항구마다 같아 보여도,
    /// 거리 분포가 달라 칸이 갈리는 방식이 달라진다. 규칙을 못 지키는 항구가 하나라도 있으면
    /// 조용히 넘기지 않고 실패로 찍는다.
    /// </summary>
    public static class ContractDrawCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "계약뽑기";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>집계 횟수. 무작위 칸이 두 후보를 오가므로 이 정도면 양쪽이 다 나온다.</summary>
        private const int Draws = 1000;

        private const int Seed = 20260824;

        private static int failures;

        [MenuItem("Tools/Voyage/Run Contract Draw Check")]
        public static void Run()
        {
            failures = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var board = Object.FindFirstObjectByType<ContractBoard>();
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            var catalog = Object.FindFirstObjectByType<CargoCatalog>();
            var funds = Object.FindFirstObjectByType<PlayerFunds>();

            if (board == null || registry == null || catalog == null || funds == null)
            {
                Debug.LogError($"[계약뽑기] 구성 누락 — 목록 {board != null} / 항구 {registry != null} / " +
                               $"화물 {catalog != null} / 소지금 {funds != null}");
                return;
            }

            Debug.Log($"[계약뽑기] 화물표 — 고위험 칸 후보 " +
                      $"[{string.Join(", ", board.RiskyCargoes.ConvertAll(c => c.name))}] / " +
                      $"빚 상태 화물 [{string.Join(", ", board.SafeCargoes.ConvertAll(c => c.name))}]");

            funds.ResetFunds();
            foreach (PortMarker origin in registry.ports)
            {
                Sweep(board, registry, catalog, origin, inDebt: false);
            }

            // 빚 상태로 만든다. 규칙이 통째로 바뀌는 자리라 항구마다 다시 본다.
            funds.ResetFunds();
            funds.Settle(-(funds.Balance + 10000f));
            Debug.Log($"[계약뽑기] 빚 상태로 전환 — 잔액 {ContractLedger.FormatBalance(funds.Balance)} / " +
                      $"InDebt {funds.InDebt}");
            Report("빚 상태가 실제로 켜졌다", funds.InDebt);

            foreach (PortMarker origin in registry.ports)
            {
                Sweep(board, registry, catalog, origin, inDebt: true);
            }

            funds.ResetFunds();
            CheckSlotCharacter(board, registry);
            ShowExample(board, registry);

            Debug.Log($"[계약뽑기] 끝 — 실패 {failures}건");
        }

        /// <summary>출발항 하나를 1,000회 돌려 집계한다.</summary>
        private static void Sweep(
            ContractBoard board, PortRegistry registry, CargoCatalog catalog,
            PortMarker origin, bool inDebt)
        {
            var random = new System.Random(Seed + origin.portName.GetHashCode());
            List<PortMarker> candidates = board.CandidatesByDistance(origin);

            // 거리순 후보의 인덱스. 칸이 어느 구간에서 나왔는지를 이걸로 센다.
            var rank = new Dictionary<PortMarker, int>();
            for (int i = 0; i < candidates.Count; i++)
            {
                rank[candidates[i]] = i;
            }

            int emptyDraws = 0;
            int destinationDuplicates = 0;
            int cargoDuplicates = 0;
            int comboDuplicates = 0;
            int previousReappeared = 0;
            int riskySlots = 0;
            int expensiveCargoes = 0;
            int outOfDebtPool = 0;
            int wrongSlotRank = 0;
            int riskyCargoWrong = 0;
            int zoneMissing = 0;

            var slotRanks = new Dictionary<string, List<int>>();

            // 직전 계약은 바로 앞 뽑기의 첫 칸으로 둔다. 실제 흐름과 같은 모양이다.
            Contract previous = null;

            var expensive = new HashSet<string>();
            foreach (CargoType cargo in board.RiskyCargoes)
            {
                expensive.Add(cargo.name);
            }

            var debtPool = new HashSet<PortMarker>();
            for (int i = 0; i < ContractBoard.DebtDestinations && i < candidates.Count; i++)
            {
                debtPool.Add(candidates[i]);
            }

            for (int draw = 0; draw < Draws; draw++)
            {
                List<ContractOffer> offers = board.Draw(origin, previous, random);

                if (offers.Count != ContractBoard.SlotCount)
                {
                    emptyDraws++;
                    continue;
                }

                var seenDestinations = new HashSet<PortMarker>();
                var seenCargoes = new HashSet<string>();
                var seenCombos = new HashSet<string>();

                foreach (ContractOffer offer in offers)
                {
                    Contract contract = offer.Contract;

                    if (!seenDestinations.Add(contract.destination))
                    {
                        destinationDuplicates++;
                    }

                    if (!seenCargoes.Add(contract.cargoName))
                    {
                        cargoDuplicates++;
                    }

                    if (!seenCombos.Add($"{contract.destination.portName}|{contract.cargoName}"))
                    {
                        comboDuplicates++;
                    }

                    if (previous != null
                        && contract.destination == previous.destination
                        && contract.cargoName == previous.cargoName)
                    {
                        previousReappeared++;
                    }

                    if (!offer.ZonePlaced)
                    {
                        zoneMissing++;
                    }

                    if (!slotRanks.TryGetValue(offer.Slot, out List<int> ranks))
                    {
                        ranks = new List<int>();
                        slotRanks[offer.Slot] = ranks;
                    }

                    ranks.Add(rank[contract.destination]);

                    if (offer.Slot == ContractBoard.SlotFarRisky)
                    {
                        riskySlots++;
                        if (!expensive.Contains(contract.cargoName))
                        {
                            riskyCargoWrong++;
                        }
                    }

                    if (inDebt)
                    {
                        if (expensive.Contains(contract.cargoName))
                        {
                            expensiveCargoes++;
                        }

                        if (!debtPool.Contains(contract.destination))
                        {
                            outOfDebtPool++;
                        }
                    }
                    else
                    {
                        int r = rank[contract.destination];
                        bool ok = offer.Slot switch
                        {
                            ContractBoard.SlotNear => r <= 1,
                            ContractBoard.SlotMiddle => r == 2,
                            ContractBoard.SlotFarRisky => r >= 3,
                            _ => true,
                        };

                        if (!ok)
                        {
                            wrongSlotRank++;
                        }
                    }
                }

                previous = offers[0].Contract;
            }

            string where = $"{origin.portName} ({(inDebt ? "빚" : "평소")})";

            var spread = new List<string>();
            foreach (KeyValuePair<string, List<int>> entry in slotRanks)
            {
                var counts = new int[candidates.Count];
                foreach (int r in entry.Value)
                {
                    counts[r]++;
                }

                spread.Add($"{entry.Key} [{string.Join("·", counts)}]");
            }

            Debug.Log($"[계약뽑기] {where} — {Draws}회 / 칸별 거리순위 분포 {string.Join(" / ", spread)} " +
                      $"(가까운 순 {string.Join("·", candidates.ConvertAll(p => p.portName))})");

            Report($"{where} 네 칸이 다 나온다 (빈 뽑기 {emptyDraws}회)", emptyDraws == 0);
            Report($"{where} 직전 계약이 다시 나오지 않는다 ({previousReappeared}건)",
                   previousReappeared == 0);
            Report($"{where} 같은 계약이 두 번 나오지 않는다 (조합 중복 {comboDuplicates}건)",
                   comboDuplicates == 0);

            if (inDebt)
            {
                Report($"{where} 고위험 칸이 없다 ({riskySlots}건)", riskySlots == 0);
                Report($"{where} 비싼 화물이 나오지 않는다 ({expensiveCargoes}건)", expensiveCargoes == 0);
                Report($"{where} 도착항이 거리 하위 {ContractBoard.DebtDestinations}개 안에 있다 " +
                       $"(벗어남 {outOfDebtPool}건)", outOfDebtPool == 0);
            }
            else
            {
                Report($"{where} 도착항이 겹치지 않는다 ({destinationDuplicates}건)",
                       destinationDuplicates == 0);
                Report($"{where} 화물이 겹치지 않는다 ({cargoDuplicates}건)", cargoDuplicates == 0);
                Report($"{where} 칸이 제 거리 구간에서 나온다 (어긋남 {wrongSlotRank}건)",
                       wrongSlotRank == 0);
                Report($"{where} 고위험 칸은 비싼 화물만 (어긋남 {riskyCargoWrong}건)",
                       riskyCargoWrong == 0);
            }

            Debug.Log($"[계약뽑기] {where} — 구역 미배치 계약 {zoneMissing}건 / " +
                      $"{Draws * ContractBoard.SlotCount}건 중 (5-3에서 항로별 구역을 깔면 줄어든다)");
        }

        /// <summary>
        /// 칸 이름대로 위험이 갈리는지. 가까움 < 중간 < 먼 고위험 순으로 조우가 많아야 한다.
        ///
        /// 이게 무너지면 칸을 나눈 뜻이 사라진다 — "가까움"이 "먼 고위험"만큼 위험하면
        /// 거리로 고를 이유가 없고, 네 칸이 이름만 다른 같은 계약이 된다.
        /// 구역 배치를 손볼 때마다 여기가 먼저 무너지므로 값으로 붙잡아 둔다.
        /// </summary>
        private static void CheckSlotCharacter(ContractBoard board, PortRegistry registry)
        {
            var totals = new Dictionary<string, float>();
            var counts = new Dictionary<string, int>();

            foreach (PortMarker origin in registry.ports)
            {
                var random = new System.Random(Seed + origin.portName.GetHashCode());
                Contract previous = null;

                for (int draw = 0; draw < Draws; draw++)
                {
                    List<ContractOffer> offers = board.Draw(origin, previous, random);
                    if (offers.Count == 0)
                    {
                        continue;
                    }

                    foreach (ContractOffer offer in offers)
                    {
                        totals.TryGetValue(offer.Slot, out float sum);
                        counts.TryGetValue(offer.Slot, out int n);
                        totals[offer.Slot] = sum + offer.ExpectedEvents;
                        counts[offer.Slot] = n + 1;
                    }

                    previous = offers[0].Contract;
                }
            }

            float Mean(string slot) =>
                counts.TryGetValue(slot, out int n) && n > 0 ? totals[slot] / n : 0f;

            float near = Mean(ContractBoard.SlotNear);
            float middle = Mean(ContractBoard.SlotMiddle);
            float far = Mean(ContractBoard.SlotFarRisky);
            float extra = Mean(ContractBoard.SlotRandom);

            Debug.Log($"[계약뽑기] 칸별 평균 조우 — 가까움 {near:F2} / 중간 {middle:F2} / " +
                      $"먼 고위험 {far:F2} / 무작위 {extra:F2}");

            Report($"칸 성격이 이름대로 갈린다 — 가까움 {near:F2} < 중간 {middle:F2} < 먼 고위험 {far:F2}",
                   near < middle && middle < far);
        }

        /// <summary>뽑힌 한 벌을 그대로 보여 준다. 규칙이 맞아도 결과가 밋밋하면 소용없다.</summary>
        private static void ShowExample(ContractBoard board, PortRegistry registry)
        {
            PortMarker origin = registry.Find("Singapore") ?? registry.ports[0];
            var random = new System.Random(Seed);

            Debug.Log($"[계약뽑기] ── 예시: {origin.portName} 정박 중 ──");
            foreach (ContractOffer offer in board.Draw(origin, null, random))
            {
                Debug.Log($"[계약뽑기]   {offer.Label}");
            }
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
