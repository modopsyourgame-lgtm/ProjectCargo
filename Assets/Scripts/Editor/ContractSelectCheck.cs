using System.Collections.Generic;
using ProjectCargo.Combat;
using TMPro;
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
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "계약선택";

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
            CheckSelectAndConfirm(panel, registry);
            CheckKeyboardMatchesMouse(panel, registry);
            CheckDrawnRowsMatchHitTest(panel, registry);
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
                    // 머리글과 그 아래 빈 줄을 지나야 첫 계약이다. 수를 여기 적지 않고
                    // 패널이 든 것을 쓴다 — 두 군데 적으면 한쪽만 바뀌어도 조용히 어긋난다.
                    string[] lines = columns[column].Split('\n');
                    int at = row + ContractSelectPanel.HeaderLines;
                    string shown = at < lines.Length ? lines[at] : "(줄 없음)";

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

        private const int NoRow = ContractSelectPanel.NoRow;
        private const int NoButton = ContractSelectPanel.NoButton;

        /// <summary>
        /// 화면에 그려진 줄과 마우스가 잡는 줄이 같은 자리인지.
        ///
        /// 이 검사의 다른 판정은 전부 줄 번호를 직접 넘겨 부른다. 그래서 그려진 줄과
        /// 판정 사각형이 어긋나 있어도 전부 통과한다 — 실제로 글꼴이 정한 줄 높이 21px과
        /// 판정 34px이 어긋난 채로 통과하고 있었고, 사람이 넷째 줄을 누르면 둘째 줄이 잡혔다.
        /// 검사만 통과하고 사람이 누르면 안 되는 상태였다.
        ///
        /// TMP가 실제로 그린 줄의 세로 자리를 읽어, 그 한가운데를 눌렀을 때 몇 번째 줄로
        /// 세는지 본다. 그림과 판정 중 하나만 고쳐도 여기서 갈린다.
        /// </summary>
        private static void CheckDrawnRowsMatchHitTest(
            ContractSelectPanel panel, PortRegistry registry)
        {
            PortMarker origin = registry.Find("Singapore") ?? registry.ports[0];
            panel.Show(origin, null, new System.Random(3));

            TMP_Text column = panel.columnTexts[ContractSelectPanel.ColumnDestination];
            if (column == null)
            {
                Report("그려진 줄과 눌리는 줄이 같다 — 도착항 열이 없어 확인할 수 없다", false);
                return;
            }

            column.ForceMeshUpdate();
            TMP_TextInfo info = column.textInfo;

            var rect = panel.panelRoot.transform as RectTransform;
            var columnRect = column.rectTransform;

            int mismatched = 0;
            for (int row = 0; row < panel.Offers.Count; row++)
            {
                int line = row + ContractSelectPanel.HeaderLines;
                if (line >= info.lineCount)
                {
                    mismatched++;
                    Debug.Log($"[계약선택] 줄 어긋남 — {row}번째 계약이 그려지지 않았다");
                    continue;
                }

                TMP_LineInfo drawn = info.lineInfo[line];

                // 그려진 줄의 한가운데를 누른다고 보고, 패널 위쪽 끝 기준 깊이로 바꾼다.
                //
                // 좌표를 손으로 더하지 않는다. 열은 테두리 안쪽 배경의 자식이라 부모를 한 단계
                // 건너뛰면 2px씩 어긋나고, 그 어긋남은 판정이 아니라 검사 쪽 실수가 된다.
                Vector3 world = columnRect.TransformPoint(
                    new Vector3(0f, (drawn.ascender + drawn.descender) / 2f, 0f));
                float middle = rect.rect.yMax - rect.InverseTransformPoint(world).y;
                int hit = panel.RowAtDepth(middle);

                Debug.Log($"[계약선택] 줄 {row} — 그려진 한가운데 {middle:F1}px / 눌리면 {hit}번");

                if (hit != row)
                {
                    mismatched++;
                }
            }

            Report($"그려진 줄과 눌리는 줄이 같다 — 어긋남 {mismatched}건 " +
                   $"(계약 {panel.Offers.Count}개)", mismatched == 0);

            panel.ResetPanel();
        }

        /// <summary>지금 짚고 있는 계약을 값으로 적은 것.</summary>
        private static string Label(ContractSelectPanel panel)
        {
            if (panel.SelectedRow < 0 || panel.SelectedRow >= panel.Offers.Count)
            {
                return "(없음)";
            }

            Contract contract = panel.Offers[panel.SelectedRow].Contract;
            return $"{contract.destination.portName} · {contract.cargoName}";
        }

        /// <summary>줄을 클릭한다.</summary>
        private static void Click(ContractSelectPanel panel, int row) =>
            panel.Advance(PastDelay, row, NoButton, true, ContractSelectPanel.Nav.None);

        /// <summary>단추를 클릭한다.</summary>
        private static void ClickButton(ContractSelectPanel panel, int button) =>
            panel.Advance(PastDelay, NoRow, button, true, ContractSelectPanel.Nav.None);

        /// <summary>키를 누른다. 마우스는 아무 데도 안 올라가 있다.</summary>
        private static void Key(ContractSelectPanel panel, ContractSelectPanel.Nav nav) =>
            panel.Advance(PastDelay, NoRow, NoButton, false, nav);

        /// <summary>
        /// 목록에서 줄을 고르고 확인에서 예/아니오를 고르는 두 칸이 제대로 도는지.
        ///
        /// 전에는 같은 줄을 두 번 누르는 방식이었다. 두 번째 누름이 무엇을 뜻하는지가 화면에
        /// 안 보였고, 되돌릴 수 없는 선택에서 그건 위험하다.
        /// </summary>
        private static void CheckSelectAndConfirm(
            ContractSelectPanel panel, PortRegistry registry)
        {
            PortMarker origin = registry.Find("Singapore") ?? registry.ports[0];
            panel.Show(origin, null, new System.Random(7));

            const int rowA = 0;
            const int rowB = 2;
            Contract wantB = panel.Offers[rowB].Contract;

            Report($"뜨면 첫 줄을 짚고 있다 — 선택 {panel.SelectedRow} / 확인 {panel.Confirming}",
                   panel.SelectedRow == 0 && !panel.Confirming);

            // 뜬 직후의 클릭은 무시되어야 한다 — 결과 패널을 닫던 클릭이 그대로 고르면 안 된다.
            panel.Advance(0f, rowB, NoButton, true, ContractSelectPanel.Nav.None);
            Report($"뜬 직후 클릭은 무시된다 — 선택 {panel.SelectedRow} / 확인 {panel.Confirming}",
                   panel.SelectedRow == 0 && !panel.Confirming);

            Click(panel, rowB);
            Report($"줄을 누르면 그 줄이 선택되고 확인이 열린다 — 선택 {panel.SelectedRow} / " +
                   $"확인 {panel.Confirming}",
                   panel.SelectedRow == rowB && panel.Confirming && panel.Chosen == null);

            Report($"확인의 기본은 아니오다 — 지금 {(panel.ConfirmChoice == ContractSelectPanel.ButtonNo ? "아니오" : "예")}",
                   panel.ConfirmChoice == ContractSelectPanel.ButtonNo);

            // 확인 중에 뒤의 목록이 눌리면 고르던 계약이 소리 없이 바뀐다.
            Click(panel, rowA);
            Report($"확인 중에는 목록 클릭이 무시된다 — 선택 {panel.SelectedRow} (눌린 줄 {rowA})",
                   panel.SelectedRow == rowB && panel.Confirming);

            ClickButton(panel, ContractSelectPanel.ButtonNo);
            Report($"아니오는 아무것도 시작하지 않는다 — 확정 {(panel.Chosen == null ? "없음" : "있음")} / " +
                   $"화면 {panel.IsShowing}",
                   panel.Chosen == null && panel.IsShowing && !panel.Confirming);

            Report($"아니오로 돌아와도 고르던 줄은 그대로다 — 선택 {panel.SelectedRow}",
                   panel.SelectedRow == rowB);

            Click(panel, rowB);
            ClickButton(panel, ContractSelectPanel.ButtonYes);
            Debug.Log($"[계약선택] 확정 — {(panel.Chosen != null ? $"{panel.Chosen.destination.portName} · {panel.Chosen.cargoName}" : "없음")} / " +
                      $"기대 {wantB.destination.portName} · {wantB.cargoName}");
            Report("예를 누르면 그 계약이 시작된다", panel.Chosen == wantB);
            Report("확정하면 화면이 닫힌다", !panel.IsShowing);
        }

        /// <summary>
        /// 화살표로 몬 것과 마우스로 몬 것이 같은 자리에 닿는지.
        ///
        /// 두 길이 다른 상태로 끝나면 하나는 아무도 확인하지 않는 길이 된다.
        /// "검사만 통과하고 사람이 누르면 안 되는" 상태가 그렇게 만들어진다.
        /// </summary>
        private static void CheckKeyboardMatchesMouse(
            ContractSelectPanel panel, PortRegistry registry)
        {
            PortMarker origin = registry.Find("Singapore") ?? registry.ports[0];

            // ── 마우스로 2번 줄을 골라 확인까지 ──
            panel.Show(origin, null, new System.Random(7));
            Click(panel, 2);
            int mouseRow = panel.SelectedRow;
            bool mouseConfirming = panel.Confirming;
            int mouseChoice = panel.ConfirmChoice;
            // 값으로 견준다. Show를 다시 부르면 같은 씨앗이어도 Contract 객체는 새로 만들어져,
            // 참조로 견주면 두 길이 같은 계약을 짚어도 늘 다르다고 나온다.
            string mouseLabel = Label(panel);

            // ── 화살표로 같은 줄까지 내려가 Enter ──
            panel.Show(origin, null, new System.Random(7));
            Key(panel, ContractSelectPanel.Nav.Down);
            Key(panel, ContractSelectPanel.Nav.Down);
            Key(panel, ContractSelectPanel.Nav.Submit);

            Debug.Log($"[계약선택] 두 길 — 마우스 선택 {mouseRow}/확인 {mouseConfirming}/" +
                      $"기본 {mouseChoice}/계약 {mouseLabel} / " +
                      $"화살표 선택 {panel.SelectedRow}/확인 {panel.Confirming}/" +
                      $"기본 {panel.ConfirmChoice}/계약 {Label(panel)}");

            Report($"화살표로 몬 것과 클릭으로 몬 것이 같은 상태다 — " +
                   $"선택 {panel.SelectedRow} / 확인 {panel.Confirming} / 기본 아니오 " +
                   $"{panel.ConfirmChoice == ContractSelectPanel.ButtonNo}",
                   panel.SelectedRow == mouseRow
                   && panel.Confirming == mouseConfirming
                   && panel.ConfirmChoice == mouseChoice
                   && Label(panel) == mouseLabel);

            // 확인 안에서도 방향키가 두 단추를 오간다.
            Key(panel, ContractSelectPanel.Nav.Left);
            bool toYes = panel.ConfirmChoice == ContractSelectPanel.ButtonYes;
            Key(panel, ContractSelectPanel.Nav.Right);
            bool backToNo = panel.ConfirmChoice == ContractSelectPanel.ButtonNo;
            Report($"확인에서 방향키가 예와 아니오를 오간다 — 예로 {toYes} / 아니오로 {backToNo}",
                   toYes && backToNo);

            // 위아래로 감긴다. 첫 줄에서 위로 가면 마지막 줄이다.
            Key(panel, ContractSelectPanel.Nav.Submit);
            panel.Show(origin, null, new System.Random(7));
            Key(panel, ContractSelectPanel.Nav.Up);
            int wrapped = panel.SelectedRow;
            Report($"첫 줄에서 위로 가면 마지막 줄로 감긴다 — 선택 {wrapped} / 계약 {panel.Offers.Count}개",
                   wrapped == panel.Offers.Count - 1);

            panel.ResetPanel();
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

            Click(panel, row);
            ClickButton(panel, ContractSelectPanel.ButtonYes);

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

            Verdict.Say(Tag, message, passed);
        }
    }
}
