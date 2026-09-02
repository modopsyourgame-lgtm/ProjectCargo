using System;
using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 뽑힌 계약 하나와, 그 계약을 설명하는 값들.
    ///
    /// 설명값을 Contract에 넣지 않는다. 계약이 정하는 것은 다섯 개뿐이고, 거리와 조우 횟수는
    /// 그 다섯 개와 지금 세상에서 **계산되는** 값이다. 계약에 베껴 두면 구역이 바뀌었을 때
    /// 계약이 든 숫자와 실제가 어긋난다.
    /// </summary>
    public readonly struct ContractOffer
    {
        public readonly Contract Contract;

        /// <summary>어느 칸으로 뽑혔는지. 가까움 · 중간 · 먼 고위험 · 무작위 · 저위험.</summary>
        public readonly string Slot;

        public readonly float DistanceKm;

        /// <summary>이 항로가 위험 구역 안을 지나는 거리 (km). 0이면 구역에 닿지 않는다.</summary>
        public readonly float InsideKm;

        public readonly int ExpectedEvents;

        /// <summary>이 항로가 폭풍 구역 안을 지나는 거리 (km). 0이면 날씨가 없다.</summary>
        public readonly float StormKm;

        /// <summary>
        /// 이송비 총액. 화물 배수가 곱해진, 실제로 받는 돈이다.
        ///
        /// 화면이 이걸 다시 계산하지 않게 여기서 든다. 화면이 제 셈을 하면 단가가 바뀌었을 때
        /// 목록에 적힌 금액과 정산 금액이 어긋나고, 그건 화면이 못 지킬 약속을 하는 것이다.
        /// </summary>
        public readonly float Shipping;

        public ContractOffer(Contract contract, string slot, float distanceKm,
                             float insideKm, int expectedEvents, float stormKm, float shipping)
        {
            Contract = contract;
            Slot = slot;
            DistanceKm = distanceKm;
            InsideKm = insideKm;
            ExpectedEvents = expectedEvents;
            StormKm = stormKm;
            Shipping = shipping;
        }

        /// <summary>이 항로에 날씨가 있는지.</summary>
        public bool HasStorm => StormKm > 0f;

        /// <summary>
        /// 위험 구역이 이 항로에 깔려 있는지.
        ///
        /// 조우 횟수로는 이걸 알 수 없다. EventsFor가 baseEvents(1회)를 바닥으로 깔기 때문에
        /// 구역을 한 번도 안 지나도 1회가 나온다. 통과 거리가 0인지로만 갈린다.
        /// </summary>
        public bool ZonePlaced => InsideKm > 0f;

        public string Label =>
            $"{Slot} — {Contract.origin.portName} → {Contract.destination.portName} · " +
            $"{Contract.cargoName} / {DistanceKm:N0} km / " +
            $"이송 {ContractLedger.FormatAmount(Shipping)} / 통과 {InsideKm:N0} km / " +
            $"조우 {ExpectedEvents}회" +
            $"{(HasStorm ? $" / 폭풍 {StormKm:N0} km" : string.Empty)}" +
            $"{(ZonePlaced ? string.Empty : " · 구역 미배치")}";
    }

    /// <summary>
    /// 계약 목록을 만들어 네 개를 뽑는다.
    ///
    /// 뽑기가 노리는 것은 "네 칸이 서로 다른 질문을 던지는 것"이다. 가까운 계약은 안전하지만
    /// 이송비가 적고, 먼 계약은 그 반대다. 넷이 다 비슷한 거리면 고를 이유가 사라진다.
    /// 그래서 거리로 먼저 칸을 나누고, 화물은 칸 위에 얹는다.
    ///
    /// 빚 상태에서는 규칙이 통째로 바뀐다. 빚진 사람에게 먼 고위험 계약만 내밀면 그건 선택이
    /// 아니라 함정이다 — 가까운 항구와 싼 화물만 내서 빠져나올 사다리를 준다.
    ///
    /// 화면은 5-2d의 몫이다. 여기서는 계약을 만들어 로그로 낼 뿐, 아무것도 그리지 않는다.
    /// </summary>
    public class ContractBoard : MonoBehaviour
    {
        public PortRegistry ports;
        public CargoCatalog catalog;

        [Tooltip("예상 조우 횟수를 재는 곳. 없으면 횟수를 0으로 둔다")]
        public DangerZone dangerZone;

        [Tooltip("계약마다 갈 수 있는 가장 짧은 항로. 없으면 직선으로 되돌아간다")]
        public ContractBaseline baseline;

        [Tooltip("빚 상태를 읽을 곳. 없으면 평소 규칙으로 뽑는다")]
        public PlayerFunds funds;

        [Tooltip("폭풍 통과 거리를 잴 곳. 없으면 0으로 둔다")]
        public StormZone stormZone;

        [Tooltip("이송비 단가를 읽을 곳. 화면이 제 셈을 하지 않게 여기서 낸다")]
        public ContractLedger ledger;

        /// <summary>한 번에 내미는 계약 수.</summary>
        public const int SlotCount = 4;

        public const string SlotNear = "가까움";
        public const string SlotMiddle = "중간";
        public const string SlotFarRisky = "먼 고위험";
        public const string SlotRandom = "무작위";
        public const string SlotLowRisk = "저위험";

        /// <summary>평소 규칙에 필요한 도착항 후보 수. 하위 2 · 중위 1 · 상위 2로 나뉜다.</summary>
        public const int NormalCandidates = 5;

        /// <summary>빚 상태에서 쓸 도착항 수 — 거리 하위 이만큼.</summary>
        public const int DebtDestinations = 3;

        /// <summary>
        /// 고위험 칸에 올 수 있는 화물 (비싼 쪽 둘) 과 빚 상태에서 쓸 화물 (싼 쪽 둘).
        ///
        /// 이름을 적어 두지 않고 화물표 순서에서 낸다. CargoCatalog는 싼 것부터 비싼 것 순서라고
        /// 못 박혀 있고 CargoCheck가 그 순서를 지킨다 — 이름을 베껴 두면 화물 이름이나 값을
        /// 손볼 때 여기만 옛것으로 남는다.
        /// </summary>
        public const int RiskyCargoCount = 2;
        public const int SafeCargoCount = 2;

        /// <summary>비싼 쪽 둘. 먼 고위험 칸이 여기서 나온다.</summary>
        public List<CargoType> RiskyCargoes => TopCargoes(RiskyCargoCount);

        /// <summary>싼 쪽 둘. 빚 상태에서 이것만 쓴다.</summary>
        public List<CargoType> SafeCargoes => BottomCargoes(SafeCargoCount);

        /// <summary>
        /// 계약 넷을 뽑는다.
        /// </summary>
        /// <param name="origin">지금 정박 중인 항구. 출발항은 여기로 고정된다.</param>
        /// <param name="previous">직전 계약. 도착항과 화물이 둘 다 같은 조합은 빼려고 본다.</param>
        /// <param name="random">뽑기용 난수. 검증이 씨앗을 고정해 같은 결과를 재현한다.</param>
        /// <returns>네 개. 규칙을 지킬 수 없으면 빈 목록 — 부르는 쪽이 실패로 다뤄야 한다.</returns>
        public List<ContractOffer> Draw(PortMarker origin, Contract previous, System.Random random)
        {
            var offers = new List<ContractOffer>();

            if (ports == null || catalog == null || origin == null || random == null)
            {
                Debug.LogError($"[계약목록] 구성 누락 — 항구 {ports != null} / 화물표 {catalog != null} / " +
                               $"출발항 {origin != null} / 난수 {random != null}");
                return offers;
            }

            List<PortMarker> candidates = CandidatesByDistance(origin);
            bool inDebt = funds != null && funds.InDebt;

            // 후보가 모자라면 조용히 적게 내밀지 않는다. 그건 "선택이 줄었다"가 아니라
            // "규칙이 깨졌다"이고, 화면에서는 둘이 구별되지 않는다.
            int needed = inDebt ? DebtDestinations : NormalCandidates;
            if (candidates.Count < needed)
            {
                Debug.LogError($"[계약목록] {origin.portName} — 도착항 후보가 {candidates.Count}개뿐이라 " +
                               $"{(inDebt ? "빚" : "평소")} 규칙({needed}개 필요)을 지킬 수 없다");
                return offers;
            }

            if (catalog.Count < SlotCount)
            {
                Debug.LogError($"[계약목록] 화물이 {catalog.Count}종뿐이라 네 칸을 채울 수 없다");
                return offers;
            }

            List<(PortMarker Destination, string Cargo, string Slot)> picks = inDebt
                ? DrawForDebt(candidates, previous, random)
                : DrawNormal(candidates, previous, random);

            foreach ((PortMarker destination, string cargo, string slot) in picks)
            {
                offers.Add(BuildOffer(origin, destination, cargo, slot));
            }

            return offers;
        }

        /// <summary>
        /// 평소 규칙. 거리로 칸을 나누고 화물을 겹치지 않게 얹는다.
        ///
        /// 후보를 거리순으로 세워 하위 2 · 중위 1 · 상위 2로 나눈다. 가까움은 하위 둘 중에서,
        /// 먼 고위험은 상위 둘 중에서, 중간은 정확히 가운데. 무작위 칸은 그러고 남은 둘 중에서
        /// 하나다 — 그래서 네 도착항이 서로 겹칠 수 없다.
        /// </summary>
        private List<(PortMarker, string, string)> DrawNormal(
            List<PortMarker> candidates, Contract previous, System.Random random)
        {
            int nearIndex = random.Next(0, 2);              // 0 또는 1
            int farIndex = 3 + random.Next(0, 2);           // 3 또는 4

            // 뽑히지 않은 하위 하나와 상위 하나가 무작위 칸의 후보로 남는다.
            var leftovers = new List<PortMarker>
            {
                candidates[1 - nearIndex],
                candidates[3 + (4 - farIndex)],
            };

            PortMarker near = candidates[nearIndex];
            PortMarker middle = candidates[2];
            PortMarker far = candidates[farIndex];
            PortMarker extra = leftovers[random.Next(0, leftovers.Count)];

            // 화물은 네 종을 한 번씩 쓴다. 고위험 칸만 비싼 쪽 둘 중에서 먼저 고르고,
            // 나머지 세 칸이 남은 세 종을 나눠 갖는다.
            List<CargoType> risky = RiskyCargoes;
            CargoType riskyPick = risky[random.Next(0, risky.Count)];

            var rest = new List<string>();
            foreach (CargoType cargo in catalog.cargoes)
            {
                if (cargo != null && cargo.name != riskyPick.name)
                {
                    rest.Add(cargo.name);
                }
            }

            Shuffle(rest, random);

            var picks = new List<(PortMarker, string, string)>
            {
                (near, rest[0], SlotNear),
                (middle, rest[1], SlotMiddle),
                (far, riskyPick.name, SlotFarRisky),
                (extra, rest[2], SlotRandom),
            };

            return RepairAgainstPrevious(picks, previous, riskyPick.name, risky);
        }

        /// <summary>
        /// 직전 계약과 도착항·화물이 둘 다 같은 칸이 있으면 화물을 맞바꿔 푼다.
        ///
        /// 도착항이 서로 다르므로 걸리는 칸은 많아야 하나다. 그 하나의 화물만 다른 칸과 바꾸면
        /// 되고, 바꾼 쪽은 도착항이 달라 새로 걸리지 않는다.
        /// 고위험 칸이 걸린 경우에는 비싼 쪽 둘끼리 바꾼다 — 그래야 그 칸의 규칙이 유지된다.
        /// </summary>
        private static List<(PortMarker, string, string)> RepairAgainstPrevious(
            List<(PortMarker Destination, string Cargo, string Slot)> picks,
            Contract previous, string riskyCargoName, List<CargoType> risky)
        {
            if (previous == null || previous.destination == null)
            {
                return picks;
            }

            int hit = -1;
            for (int i = 0; i < picks.Count; i++)
            {
                if (picks[i].Destination == previous.destination
                    && picks[i].Cargo == previous.cargoName)
                {
                    hit = i;
                    break;
                }
            }

            if (hit < 0)
            {
                return picks;
            }

            int swapWith = -1;
            if (picks[hit].Slot == SlotFarRisky)
            {
                // 비싼 쪽 둘 중 다른 하나를 든 칸을 찾는다.
                string other = risky[0].name == riskyCargoName ? risky[1].name : risky[0].name;
                for (int i = 0; i < picks.Count; i++)
                {
                    if (i != hit && picks[i].Cargo == other)
                    {
                        swapWith = i;
                        break;
                    }
                }
            }
            else
            {
                // 고위험 칸만 아니면 아무 칸이나 된다.
                for (int i = 0; i < picks.Count; i++)
                {
                    if (i != hit && picks[i].Slot != SlotFarRisky)
                    {
                        swapWith = i;
                        break;
                    }
                }
            }

            if (swapWith < 0)
            {
                Debug.LogError("[계약목록] 직전 계약과 겹치는 칸을 풀 자리를 찾지 못했다");
                return picks;
            }

            (PortMarker d0, string c0, string s0) = picks[hit];
            (PortMarker d1, string c1, string s1) = picks[swapWith];
            picks[hit] = (d0, c1, s0);
            picks[swapWith] = (d1, c0, s1);

            return picks;
        }

        /// <summary>
        /// 빚 규칙. 가까운 항구 셋과 싼 화물 둘로만 채운다.
        ///
        /// 도착항 셋에 칸이 넷이라 도착항은 반드시 겹친다. 대신 (도착항 · 화물) 조합이
        /// 겹치지 않게 골라 같은 계약이 두 번 나오지 않게 한다.
        /// 고위험 칸은 만들지 않는다 — 빚을 갚으라고 내미는 목록이다.
        /// </summary>
        private List<(PortMarker, string, string)> DrawForDebt(
            List<PortMarker> candidates, Contract previous, System.Random random)
        {
            List<CargoType> safe = SafeCargoes;

            var combos = new List<(PortMarker, string, string)>();
            for (int i = 0; i < DebtDestinations && i < candidates.Count; i++)
            {
                foreach (CargoType cargo in safe)
                {
                    bool sameAsPrevious = previous != null
                                          && candidates[i] == previous.destination
                                          && cargo.name == previous.cargoName;
                    if (sameAsPrevious)
                    {
                        continue;
                    }

                    combos.Add((candidates[i], cargo.name, SlotLowRisk));
                }
            }

            Shuffle(combos, random);

            if (combos.Count < SlotCount)
            {
                Debug.LogError($"[계약목록] 빚 규칙으로 만들 수 있는 조합이 {combos.Count}개뿐이다 " +
                               $"(항구 {DebtDestinations} x 화물 {safe.Count})");
                return new List<(PortMarker, string, string)>();
            }

            return combos.GetRange(0, SlotCount);
        }

        /// <summary>
        /// 두 항구 사이 실제 항해 거리. 캐시가 없으면 직선으로 되돌아간다.
        /// </summary>
        private float SailingKm(PortMarker from, PortMarker to)
        {
            ContractBaseline.Entry floorRoute =
                baseline != null ? baseline.Find(from.portName, to.portName) : null;

            return floorRoute != null ? floorRoute.routeKm : ports.DistanceBetween(from, to);
        }

        private ContractOffer BuildOffer(
            PortMarker origin, PortMarker destination, string cargoName, string slot)
        {
            CargoType cargo = catalog.Find(cargoName);
            var contract = new Contract
            {
                origin = origin,
                destination = destination,
                cargoName = cargoName,
                shippingMultiplier = cargo != null ? cargo.shippingMultiplier : 1f,
                raidLossPerEvent = cargo != null ? cargo.raidLossPerEvent : 0f,
            };

            float distance = ports.DistanceBetween(origin, destination);

            // 이송비는 계약 거리 x 전역 단가 x 화물 배수다. 수지가 쓰는 식과 같아야 한다 —
            // 여기서 따로 세면 목록에 적힌 금액과 정산 금액이 어긋난다.
            float shipping = ledger != null
                ? distance * ledger.shippingPerKm * contract.shippingMultiplier
                : 0f;

            // 살아 있는 항로는 건드리지 않는다 — 항로를 바꿔 재면 지금 항해 중인 계약의
            // 조우 배치가 흔들린다. 그래서 굽는 자리에서 미리 구해 둔 바닥 항로를 읽는다.
            //
            // 예전에는 두 항구를 잇는 <b>직선</b>으로 쟀다. 육지가 들어온 뒤로 그 직선은 15쌍 중
            // 4쌍에서 아무도 갈 수 없는 길이다. Singapore–Colombo가 화면에 조우 3회로 적혔는데
            // 실제로 갈 수 있는 항로는 4회였다 — 화면이 위험을 낮춰 적고 있었다.
            // 구역 통과 거리는 4쌍에서, 폭풍 통과 거리는 3쌍에서 틀렸다.
            float inside = 0f;
            int events = 0;
            float stormKm = 0f;

            ContractBaseline.Entry floorRoute =
                baseline != null ? baseline.Find(origin.portName, destination.portName) : null;

            if (floorRoute != null)
            {
                inside = floorRoute.insideKm;
                events = floorRoute.events;
                stormKm = floorRoute.stormKm;
            }
            else
            {
                // 캐시가 없으면 직선으로 되돌아간다. 틀린 값이지만 화면이 비는 것보다는 낫고,
                // 캐시가 없다는 것 자체는 SceneDefaultsCheck가 판정으로 잡는다.
                var straight = new[] { origin.Position, destination.Position };
                if (dangerZone != null)
                {
                    inside = dangerZone.MeasureInside(straight);
                    events = dangerZone.EventsFor(inside);
                }

                if (stormZone != null)
                {
                    stormKm = stormZone.MeasureInside(straight);
                }
            }

            return new ContractOffer(contract, slot, distance, inside, events, stormKm, shipping);
        }

        /// <summary>출발항을 뺀 나머지 항구를 가까운 순으로.</summary>
        public List<PortMarker> CandidatesByDistance(PortMarker origin)
        {
            var list = new List<PortMarker>();
            foreach (PortMarker port in ports.ports)
            {
                if (port != null && port != origin)
                {
                    list.Add(port);
                }
            }

            // "가까운 순"은 <b>실제로 항해할 거리</b> 순이어야 한다. 직선으로 정렬하면
            // 육지를 가로지르는 직선의 길이로 줄을 세우는 셈이다.
            //
            // 지금은 순서가 안 바뀐다 — 쌍 사이 거리 차가 수백 km인데 직선과 최단의 차이는
            // 최대 44 km다. 그래도 고치는 이유는 경유점 한도와 같다: 6-4에서 목이 늘면
            // 최단이 벌어져 순서가 실제로 달라지고, 그때 어긋난 채면 찾기 어렵다.
            list.Sort((a, b) => SailingKm(origin, a).CompareTo(SailingKm(origin, b)));
            return list;
        }

        private List<CargoType> TopCargoes(int count)
        {
            var list = new List<CargoType>();
            for (int i = Mathf.Max(0, catalog.Count - count); i < catalog.Count; i++)
            {
                list.Add(catalog.cargoes[i]);
            }

            return list;
        }

        private List<CargoType> BottomCargoes(int count)
        {
            var list = new List<CargoType>();
            for (int i = 0; i < Mathf.Min(count, catalog.Count); i++)
            {
                list.Add(catalog.cargoes[i]);
            }

            return list;
        }

        /// <summary>피셔-예이츠. Unity의 Random을 쓰지 않는 이유는 씨앗을 검증이 잡아야 해서다.</summary>
        private static void Shuffle<T>(List<T> list, System.Random random)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = random.Next(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}
