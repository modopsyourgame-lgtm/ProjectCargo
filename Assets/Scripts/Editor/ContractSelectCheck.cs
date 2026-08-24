using System.Collections.Generic;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 항구 화면이 계약을 제대로 내밀고 제대로 넘기는지 확인한다.
    ///
    /// 화면 검증의 핵심은 "화면이 제 셈을 하지 않는가"다. 목록에 적힌 값이 ContractBoard가
    /// 뽑은 값과 한 자리라도 다르면, 화면은 플레이어에게 못 지킬 약속을 하는 것이다.
    ///
    /// 고르는 절차도 값으로 본다. 되돌릴 수 없는 선택이라, 두 번째 누름이 엉뚱한 계약을
    /// 확정하는 일이 있으면 안 된다 — 줄을 바꿔 누르는 경로를 따로 잰다.
    /// </summary>
    public static class ContractSelectCheck
    {
        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>입력 유예를 넘기려고 넣는 시간. 뜬 직후의 클릭은 무시되어야 한다.</summary>
        private const float PastDelay = 1f;

        private static int failures;

        [MenuItem("Tools/Voyage/Run Contract Select Check")]
        public static void Run()
        {
            failures = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var panel = Object.FindFirstObjectByType<ContractSelectPanel>();
            var flow = Object.FindFirstObjectByType<ContractFlow>();
            var contract = Object.FindFirstObjectByType<ActiveContract>();
            var registry = Object.FindFirstObjectByType<PortRegistry>();
            var funds = Object.FindFirstObjectByType<PlayerFunds>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();

            if (panel == null || flow == null || contract == null
                || registry == null || funds == null || route == null)
            {
                Debug.LogError($"[계약선택] 구성 누락 — 화면 {panel != null} / 흐름 {flow != null} / " +
                               $"계약 {contract != null} / 항구 {registry != null} / " +
                               $"소지금 {funds != null} / 항로 {route != null}");
                return;
            }

            Report("흐름이 항구 화면을 들고 있다", flow.selectPanel == panel);

            funds.ResetFunds();
            CheckValuesMatchBoard(panel, registry);
            CheckAlwaysFour(panel, registry);
            CheckConfirmMovesWithSelection(panel, registry);
            CheckChosenReachesVoyage(panel, flow, contract, route, registry);
            CheckDebtNotice(panel, funds, registry);

            funds.ResetFunds();
            Debug.Log($"[계약선택] 끝 — 실패 {failures}건");
        }

        /// <summary>
        /// 화면에 뜬 여섯 값이 ContractBoard가 뽑은 값과 전부 같은지.
        /// 화면이 어딘가에서 제 셈을 하면 여기서 갈린다.
        /// </summary>
        private static void CheckValuesMatchBoard(ContractSelectPanel panel, PortRegistry registry)
        {
            PortMarker origin = registry.Find("Singapore") ?? registry.ports[0];
            panel.Show(origin, null, new System.Random(1));

            var columns = new string[ContractSelectPanel.ColumnCount];
            for (int c = 0; c < ContractSelectPanel.ColumnCount; c++)
            {
                columns[c] = panel.BuildColumn(c);
            }

            int mismatched = 0;
            for (int row = 0; row < panel.Offers.Count; row++)
            {
                ContractOffer offer = panel.Offers[row];

                // 화면에 적혀야 할 값을 offer에서 직접 만든다. 화면이 쓴 것과 문자열로 견준다.
                var expected = new (int Column, string Text)[]
                {
                    (ContractSelectPanel.ColumnDestination, offer.Contract.destination.portName),
                    (ContractSelectPanel.ColumnCargo, offer.Contract.cargoName),
                    (ContractSelectPanel.ColumnDistance, $"{offer.DistanceKm:N0} km"),
                    (ContractSelectPanel.ColumnShipping, ContractLedger.FormatAmount(offer.Shipping)),
                    (ContractSelectPanel.ColumnDanger, $"{offer.InsideKm:N0} km · {offer.ExpectedEvents}회"),
                    (ContractSelectPanel.ColumnStorm,
                        offer.HasStorm ? $"{offer.StormKm:N0} km" : string.Empty),
                };

                foreach ((int column, string text) in expected)
                {
                    // 머리글이 첫 줄이므로 계약 줄은 row + 1이다.
                    string[] lines = columns[column].Split('\n');
                    string shown = row + 1 < lines.Length ? lines[row + 1] : "(줄 없음)";

                    if (shown != text)
                    {
                        mismatched++;
                        Debug.Log($"[계약선택] 값 어긋남 — {row + 1}번째 줄 {column}열 / " +
                                  $"화면 \"{shown}\" / 목록 \"{text}\"");
                    }
                }

                Debug.Log($"[계약선택] {row + 1}번째 줄 — {offer.Label}");
            }

            Report($"화면 값이 목록과 같다 — 어긋남 {mismatched}건 " +
                   $"(계약 {panel.Offers.Count}개 x 6값)", mismatched == 0);

            // 머리글이 있는지도 값으로 본다. 없으면 숫자만 늘어서서 어느 열인지 알 수 없다.
            bool headers =
                panel.BuildColumn(ContractSelectPanel.ColumnDestination).StartsWith("도착항")
                && panel.BuildColumn(ContractSelectPanel.ColumnShipping).StartsWith("이송비")
                && panel.BuildColumn(ContractSelectPanel.ColumnStorm).StartsWith("폭풍");
            Report("머리글 줄이 있다", headers);

            // 보여주면 안 되는 것이 새어 나오지 않았는지. 배수·약탈 손실·순수익·칸 이름.
            var body = new System.Text.StringBuilder();
            foreach (string column in columns)
            {
                body.Append(column).Append('\n');
            }

            body.Append(panel.BuildHint()).Append('\n').Append(panel.BuildDebtLine());
            string all = body.ToString();

            bool leaked = all.Contains("배수") || all.Contains("약탈") || all.Contains("순수익")
                          || all.Contains(ContractBoard.SlotNear)
                          || all.Contains(ContractBoard.SlotMiddle)
                          || all.Contains(ContractBoard.SlotFarRisky)
                          || all.Contains(ContractBoard.SlotRandom);
            Report("내부 수치와 칸 이름이 화면에 없다 (배수·약탈 손실·순수익·칸 이름)", !leaked);
        }

        /// <summary>항상 네 줄인지. 후보가 모자라 세 줄이 되면 실패다.</summary>
        private static void CheckAlwaysFour(ContractSelectPanel panel, PortRegistry registry)
        {
            int wrong = 0;
            foreach (PortMarker origin in registry.ports)
            {
                for (int draw = 0; draw < 50; draw++)
                {
                    panel.Show(origin, null, new System.Random(draw));
                    if (panel.Offers.Count != ContractBoard.SlotCount)
                    {
                        wrong++;
                        Debug.Log($"[계약선택] 줄 수 어긋남 — {origin.portName} / {panel.Offers.Count}줄");
                    }
                }
            }

            Report($"어느 항구에서든 네 줄이다 — 어긋남 {wrong}건 " +
                   $"(항구 {registry.ports.Count}개 x 50회)", wrong == 0);
        }

        /// <summary>
        /// 줄 A를 누른 뒤 줄 B를 누르고 다시 누르면 B가 시작되는지.
        /// 확인 대기 중에 선택을 옮기면 확인이 초기화되어야 한다 — 되돌릴 수 없는 선택이라 그렇다.
        /// </summary>
        private static void CheckConfirmMovesWithSelection(
            ContractSelectPanel panel, PortRegistry registry)
        {
            PortMarker origin = registry.Find("Singapore") ?? registry.ports[0];
            panel.Show(origin, null, new System.Random(7));

            const int rowA = 0;
            const int rowB = 2;
            Contract wantB = panel.Offers[rowB].Contract;

            // 뜬 직후의 클릭은 무시되어야 한다 — 결과 패널을 닫던 클릭이 그대로 고르면 안 된다.
            panel.Advance(0f, rowA, clicked: true);
            Report($"뜬 직후 클릭은 무시된다 — 선택 {panel.SelectedRow} / 확인대기 {panel.AwaitingConfirm}",
                   panel.SelectedRow == ContractSelectPanel.NoRow && !panel.AwaitingConfirm);

            panel.Advance(PastDelay, rowA, clicked: true);
            bool pickedA = panel.SelectedRow == rowA && panel.AwaitingConfirm && panel.Chosen == null;
            Report($"A를 누르면 A가 선택되고 확인을 기다린다 — 선택 {panel.SelectedRow}", pickedA);

            panel.Advance(PastDelay, rowB, clicked: true);
            bool movedToB = panel.SelectedRow == rowB && panel.AwaitingConfirm && panel.Chosen == null;
            Report($"확인 대기 중 B를 누르면 선택이 B로 옮겨가고 확정되지 않는다 — " +
                   $"선택 {panel.SelectedRow} / 확정 {(panel.Chosen == null ? "없음" : "있음")}",
                   movedToB);

            panel.Advance(PastDelay, rowB, clicked: true);
            bool startedB = panel.Chosen == wantB;
            Debug.Log($"[계약선택] 확정 — {(panel.Chosen != null ? $"{panel.Chosen.destination.portName} · {panel.Chosen.cargoName}" : "없음")} / " +
                      $"기대 {wantB.destination.portName} · {wantB.cargoName}");
            Report("다시 누르면 B가 시작된다 (A가 아니다)", startedB);
            Report("확정하면 화면이 닫힌다", !panel.IsShowing);
        }

        /// <summary>고른 계약이 그대로 항해에 들어가는지. 네 값을 대조한다.</summary>
        private static void CheckChosenReachesVoyage(
            ContractSelectPanel panel, ContractFlow flow, ActiveContract contract,
            VoyageRoute route, PortRegistry registry)
        {
            PortMarker origin = registry.Find("Singapore") ?? registry.ports[0];
            panel.Show(origin, null, new System.Random(11));

            const int row = 1;
            Contract want = panel.Offers[row].Contract;
            string wantDestination = want.destination.portName;
            string wantCargo = want.cargoName;
            float wantMultiplier = want.shippingMultiplier;
            float wantLoss = want.raidLossPerEvent;

            panel.Advance(PastDelay, row, clicked: true);
            panel.Advance(PastDelay, row, clicked: true);

            flow.BeginNextContract();

            bool same = contract.current.destination.portName == wantDestination
                        && contract.current.cargoName == wantCargo
                        && Mathf.Approximately(contract.current.shippingMultiplier, wantMultiplier)
                        && Mathf.Approximately(contract.current.raidLossPerEvent, wantLoss);

            Debug.Log($"[계약선택] 항해로 넘어간 계약 — {contract.Label} / " +
                      $"배수 {contract.current.shippingMultiplier:0.00} / " +
                      $"약탈 {ContractLedger.FormatAmount(-contract.current.raidLossPerEvent)} / " +
                      $"기대 {wantDestination} · {wantCargo} · {wantMultiplier:0.00} · " +
                      $"{ContractLedger.FormatAmount(-wantLoss)}");

            Report("고른 계약이 그대로 항해에 들어간다 (도착항·화물·배수·손실)", same);

            bool routeFollows = route.origin == contract.current.origin
                                && route.destination == contract.current.destination;
            Report($"항로가 고른 계약을 따른다 — {route.origin.portName}→{route.destination.portName}",
                   routeFollows);
        }

        /// <summary>빚 상태에서 문구가 뜨고 목록이 실제로 저위험만인지.</summary>
        private static void CheckDebtNotice(
            ContractSelectPanel panel, PlayerFunds funds, PortRegistry registry)
        {
            funds.ResetFunds();
            Report("빚이 아니면 빚 줄이 비어 있다", string.IsNullOrEmpty(panel.BuildDebtLine()));

            funds.Settle(-(funds.Balance + 10000f));
            PortMarker origin = registry.Find("Singapore") ?? registry.ports[0];
            panel.Show(origin, null, new System.Random(3));

            string notice = panel.BuildDebtLine();
            Debug.Log($"[계약선택] 빚 줄 — \"{notice}\"");
            Report($"빚 상태에서 빚 줄이 뜬다 (잔액 {ContractLedger.FormatBalance(funds.Balance)})",
                   !string.IsNullOrEmpty(notice) && notice.Contains("빚"));

            // 문구가 약속한 대로 실제 목록이 저위험인지. 화면이 못 지킬 약속을 하면 안 된다.
            var board = Object.FindFirstObjectByType<ContractBoard>();
            var safe = new HashSet<string>();
            foreach (CargoType cargo in board.SafeCargoes)
            {
                safe.Add(cargo.name);
            }

            List<PortMarker> candidates = board.CandidatesByDistance(origin);
            var near = new HashSet<PortMarker>();
            for (int i = 0; i < ContractBoard.DebtDestinations && i < candidates.Count; i++)
            {
                near.Add(candidates[i]);
            }

            int broken = 0;
            foreach (ContractOffer offer in panel.Offers)
            {
                if (!safe.Contains(offer.Contract.cargoName) || !near.Contains(offer.Contract.destination))
                {
                    broken++;
                }
            }

            Report($"빚 목록이 문구대로 저위험뿐이다 — 어긋남 {broken}건 " +
                   $"(화물 [{string.Join(", ", safe)}] / 가까운 항구 {near.Count}개)", broken == 0);

            funds.ResetFunds();
        }

        private static void Report(string message, bool passed)
        {
            if (!passed)
            {
                failures++;
            }

            Debug.Log($"[계약선택] {message} / {(passed ? "통과" : "실패")}");
        }
    }
}
