using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 계약이 단가의 주인이 됐는지, 그리고 계약과 전역이 섞이지 않았는지 확인한다.
    ///
    /// 값을 옮기는 작업에서 조용히 깨지는 것은 연결이다. 수지가 계약을 놓치면
    /// 약탈 손실이 0이 되는데, 그건 "잘 막았다"와 화면에서 구별되지 않는다 —
    /// 수지는 멀쩡해 보이고 균형만 무너진다. 그래서 연결을 값보다 먼저 본다.
    ///
    /// 분리도 함께 본다. 계약을 바꿨을 때 이송비와 약탈만 움직이고 연료·인건·수리는
    /// 그대로여야 한다. 그 셋이 따라 움직이면 계약 속성이 전역 단가에 새어 든 것이다.
    /// </summary>
    public static class ContractDataCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "계약자료";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>분리 확인에 쓸 가상의 계약. 실제 화물 값과 겹치지 않는 값을 골랐다.</summary>
        private const float ProbeMultiplier = 2.5f;
        private const float ProbeRaidLoss = 55000f;

        /// <summary>순수익 비교에 쓸 가상의 약탈 횟수. 편집 모드에서는 실제 집계가 0이다.</summary>
        private const float SampleRaids = 3.6f;

        private static int failures;

        [MenuItem("Tools/Voyage/Run Contract Data Check")]
        public static void Run()
        {
            failures = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var contract = Object.FindFirstObjectByType<ActiveContract>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var flow = Object.FindFirstObjectByType<ContractFlow>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();

            if (contract == null || ledger == null || flow == null || route == null)
            {
                Debug.LogError($"[계약자료] 컴포넌트 누락 — 계약 {contract != null} / " +
                               $"수지 {ledger != null} / 흐름 {flow != null} / 항로 {route != null}");
                return;
            }

            route.ClearWaypoints();

            CheckWiring(contract, ledger, flow, route);
            CheckSeparation(contract, ledger);
            CheckReverse(contract, route);
            ReportBaseline(contract, ledger, route);

            Debug.Log($"[계약자료] 끝 — 실패 {failures}건");
        }

        /// <summary>계약이 붙어 있고, 항로가 계약과 같은 두 항구를 가리키는지.</summary>
        private static void CheckWiring(
            ActiveContract contract, ContractLedger ledger, ContractFlow flow, VoyageRoute route)
        {
            Debug.Log($"[계약자료] 계약 — {contract.Label} / 배수 {contract.ShippingMultiplier:0.00} / " +
                      $"약탈 1회 {ContractLedger.FormatAmount(-contract.RaidLossPerEvent)}");

            Report("수지가 계약을 들고 있다", ledger.contract == contract);
            Report("흐름이 계약을 들고 있다", flow.contract == contract);

            bool sameRoute = route.origin == contract.current.origin
                             && route.destination == contract.current.destination;
            Report($"항로가 계약을 따른다 — 항로 {PortName(route.origin)}→{PortName(route.destination)} / " +
                   $"계약 {PortName(contract.current.origin)}→{PortName(contract.current.destination)}",
                   sameRoute);

            // 수지가 읽는 값이 계약이 든 값과 같은지. 중간에 한 벌이 더 있으면 여기서 갈린다.
            Report($"수지가 읽는 배수가 계약과 같다 — " +
                   $"{ledger.ShippingMultiplier:0.####} / {contract.ShippingMultiplier:0.####}",
                   Mathf.Approximately(ledger.ShippingMultiplier, contract.ShippingMultiplier));
            Report($"수지가 읽는 약탈 손실이 계약과 같다 — " +
                   $"{ledger.RaidLossPerEvent:0.##} / {contract.RaidLossPerEvent:0.##}",
                   Mathf.Approximately(ledger.RaidLossPerEvent, contract.RaidLossPerEvent));
        }

        /// <summary>
        /// 계약을 바꾸면 이송비와 약탈만 움직여야 한다.
        /// 연료·인건·수리가 함께 움직이면 계약 속성과 전역 단가가 섞인 것이다.
        /// </summary>
        private static void CheckSeparation(ActiveContract contract, ContractLedger ledger)
        {
            float savedMultiplier = contract.current.shippingMultiplier;
            float savedLoss = contract.current.raidLossPerEvent;

            float shippingBefore = ledger.Shipping;
            float fuelBefore = ledger.Fuel;
            float crewBefore = ledger.Crew;
            float repairBefore = ledger.repairPerHullDamage;

            contract.current.shippingMultiplier = ProbeMultiplier;
            contract.current.raidLossPerEvent = ProbeRaidLoss;

            float shippingAfter = ledger.Shipping;
            float lossAfter = ledger.RaidLossPerEvent;
            float fuelAfter = ledger.Fuel;
            float crewAfter = ledger.Crew;
            float repairAfter = ledger.repairPerHullDamage;

            contract.current.shippingMultiplier = savedMultiplier;
            contract.current.raidLossPerEvent = savedLoss;

            Debug.Log($"[계약자료] 계약 교체 (배수 {savedMultiplier:0.00}→{ProbeMultiplier:0.00}) — " +
                      $"이송 {ContractLedger.FormatAmount(shippingBefore)} → " +
                      $"{ContractLedger.FormatAmount(shippingAfter)} / " +
                      $"약탈 1회 {ContractLedger.FormatAmount(-lossAfter)} / " +
                      $"연료·인건·수리 단가 {ContractLedger.FormatAmount(-fuelAfter)}·" +
                      $"{ContractLedger.FormatAmount(-crewAfter)}·" +
                      $"{ContractLedger.FormatAmount(-repairAfter)}");

            // 배수가 곱해지는지를 값으로 확인한다. 커졌다는 것만으로는 식이 맞는지 알 수 없다.
            float expected = shippingBefore / savedMultiplier * ProbeMultiplier;
            Report($"배수가 이송비에 곱해진다 — 기대 {ContractLedger.FormatAmount(expected)} / " +
                   $"실제 {ContractLedger.FormatAmount(shippingAfter)}",
                   Mathf.Abs(expected - shippingAfter) < 1f);
            Report($"계약이 약탈 손실을 정한다 — {ContractLedger.FormatAmount(-lossAfter)}",
                   Mathf.Approximately(lossAfter, ProbeRaidLoss));
            Report("계약이 연료·인건·수리를 건드리지 않는다 (전역 단가다)",
                   Mathf.Abs(fuelAfter - fuelBefore) < 0.01f
                   && Mathf.Abs(crewAfter - crewBefore) < 0.01f
                   && Mathf.Abs(repairAfter - repairBefore) < 0.01f);
        }

        /// <summary>방향을 뒤집으면 항로가 따라와야 한다. 계약이 주인이다.</summary>
        private static void CheckReverse(ActiveContract contract, VoyageRoute route)
        {
            string originBefore = PortName(contract.current.origin);
            string destinationBefore = PortName(contract.current.destination);
            float contractKmBefore = route.ContractDistance;

            contract.Reverse();
            contract.ApplyToRoute(route);

            bool swapped = PortName(contract.current.origin) == destinationBefore
                           && PortName(contract.current.destination) == originBefore;
            bool routeFollowed = route.origin == contract.current.origin
                                 && route.destination == contract.current.destination;
            bool sameDistance = Mathf.Abs(route.ContractDistance - contractKmBefore) < 0.01f;

            Debug.Log($"[계약자료] 뒤집기 — {originBefore}→{destinationBefore} 가 " +
                      $"{PortName(contract.current.origin)}→{PortName(contract.current.destination)} 로 / " +
                      $"계약 거리 {contractKmBefore:F1} → {route.ContractDistance:F1} km");

            Report("계약이 뒤집힌다", swapped);
            Report("항로가 뒤집힌 계약을 따라온다", routeFollowed);
            Report("계약 거리는 그대로 — 같은 두 항구 사이라 방향과 무관하다", sameDistance);

            // 원래대로 돌려놓는다. 검증이 씬을 바꿔 두면 다음 검사가 다른 것을 잰다.
            contract.Reverse();
            contract.ApplyToRoute(route);
        }

        /// <summary>지금 계약의 기준 수지. 값이 바뀔 때마다 여기에 기록이 남는다.</summary>
        private static void ReportBaseline(
            ActiveContract contract, ContractLedger ledger, VoyageRoute route)
        {
            float raidTotal = SampleRaids * ledger.RaidLossPerEvent;
            float net = ledger.Shipping - raidTotal - ledger.Fuel - ledger.Crew
                        - ledger.Jettison;

            Debug.Log($"[계약자료] 기준 — {contract.Label} / 계약 {route.ContractDistance:F0} km / " +
                      $"배수 {contract.ShippingMultiplier:0.00} / " +
                      $"약탈 1회 {ContractLedger.FormatAmount(-contract.RaidLossPerEvent)}");
            Debug.Log($"[계약자료] 기준 수지 — 이송 {ContractLedger.FormatAmount(ledger.Shipping)} / " +
                      $"연료 {ContractLedger.FormatAmount(-ledger.Fuel)} / " +
                      $"인건 {ContractLedger.FormatAmount(-ledger.Crew)} / " +
                      $"약탈 {SampleRaids:0.#}회 {ContractLedger.FormatAmount(-raidTotal)} → " +
                      $"순수익 {ContractLedger.FormatAmount(net)}");
        }

        private static string PortName(PortMarker port) => port != null ? port.portName : "?";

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
