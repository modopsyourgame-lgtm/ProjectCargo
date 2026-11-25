using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 소지금이 계약을 넘어 이어지는지, 빚 상태가 값으로 잡히는지 확인한다.
    ///
    /// 여기서 보는 것은 셈과 서식이다 — 결과 패널이 실제로 뜨고 닫히고 다음 계약이 열리는지는
    /// 조작이 필요한 일이라 재생 모드(ContractChainCheck)에서 본다.
    /// </summary>
    public static class FundsCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "소지금검증";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        private static int failures;

        [MenuItem("Tools/Voyage/Run Funds Check")]
        public static void Run()
        {
            failures = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var funds = Object.FindFirstObjectByType<PlayerFunds>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var panel = Object.FindFirstObjectByType<ContractResultPanel>();
            var flow = Object.FindFirstObjectByType<ContractFlow>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var ship = Object.FindFirstObjectByType<ShipController>();

            if (funds == null || ledger == null || panel == null || flow == null
                || route == null || ship == null)
            {
                Debug.LogError($"[소지금검증] 컴포넌트 누락 — 소지금 {funds != null} / " +
                               $"수지 {ledger != null} / 패널 {panel != null} / 흐름 {flow != null} / " +
                               $"항로 {route != null} / 배 {ship != null}");
                return;
            }

            CheckStart(funds);
            CheckSettle(funds);
            CheckDebt(funds);
            CheckMonthlyInterest(funds, flow, ship);
            CheckFormat();
            CheckLedgerLines(funds, ledger, panel);
            CheckHudLine(funds);
            CheckNextContract(funds, flow, route, ship);

            Debug.Log($"[소지금검증] 끝 — 실패 {failures}건");
        }

        private static void CheckStart(PlayerFunds funds)
        {
            funds.ResetFunds();
            Report($"시작 자금 — {ContractLedger.FormatBalance(funds.Balance)} " +
                   $"(설정 {ContractLedger.FormatBalance(funds.startingFunds)}) / 빚 {funds.InDebt}",
                   Mathf.Approximately(funds.Balance, funds.startingFunds) && !funds.InDebt);
        }

        private static void CheckSettle(PlayerFunds funds)
        {
            funds.ResetFunds();
            float before = funds.Balance;
            funds.Settle(6053f);

            Report($"흑자 정산 — 이전 {ContractLedger.FormatBalance(funds.PreviousBalance)} / " +
                   $"순수익 {ContractLedger.FormatAmount(funds.LastNet)} → " +
                   $"{ContractLedger.FormatBalance(funds.Balance)}",
                   Mathf.Approximately(funds.PreviousBalance, before)
                   && Mathf.Approximately(funds.Balance, before + 6053f)
                   && funds.SettledContracts == 1);

            // 두 번 이어서 정산해도 이전 잔액이 직전 값을 가리켜야 한다.
            float second = funds.Balance;
            funds.Settle(-25000f);
            Report($"적자 정산 — 이전 {ContractLedger.FormatBalance(funds.PreviousBalance)} → " +
                   $"{ContractLedger.FormatBalance(funds.Balance)} / 누적 {funds.SettledContracts}건",
                   Mathf.Approximately(funds.PreviousBalance, second)
                   && Mathf.Approximately(funds.Balance, second - 25000f)
                   && funds.SettledContracts == 2);
        }

        /// <summary>
        /// 두 번 연속 크게 망치면 빚으로 넘어간다 — 그게 시작 자금을 $50,000으로 잡은 이유다.
        ///
        /// 적자 $28,000으로 잰다. 딱 $25,000씩 두 번이면 잔액이 정확히 $0이 되는데,
        /// $0은 빚이 아니다(InDebt는 0 미만). 경계값으로 규칙을 확인하면 규칙이 아니라 경계를 재게 된다.
        /// </summary>
        private static void CheckDebt(PlayerFunds funds)
        {
            funds.ResetFunds();
            funds.Settle(-28000f);
            Report($"한 번 망침 — {ContractLedger.FormatBalance(funds.Balance)} / 빚 {funds.InDebt}",
                   !funds.InDebt);

            funds.Settle(-28000f);
            Report($"두 번 연속 망침 — {ContractLedger.FormatBalance(funds.Balance)} / " +
                   $"빚 {funds.InDebt} / 크기 {ContractLedger.FormatBalance(funds.Debt)}",
                   funds.InDebt && funds.Debt > 0f);

            float debt = funds.Debt;
            funds.Settle(60000f);
            Report("흑자를 소지금에 쌓아도 빚은 자동으로 줄지 않는다",
                   funds.Balance == 60000f && funds.Debt == debt);
            int settled = funds.SettledContracts;
            bool repaid = funds.TryRepayDebt(funds.MaxRepayment);
            Report("상환을 선택하면 소지금과 빚이 함께 줄고 정산 횟수는 유지된다",
                   repaid && !funds.InDebt && funds.Balance == 60000f - debt
                   && funds.SettledContracts == settled);

            funds.ResetFunds();
        }

        private static void CheckMonthlyInterest(PlayerFunds funds, ContractFlow flow, ShipController ship)
        {
            float oldRate = funds.monthlyInterestRate;
            float oldSeconds = funds.voyageSecondsPerGameDay;
            bool oldPause = ship.IsPaused;
            try
            {
                funds.monthlyInterestRate = 0.1f;
                funds.voyageSecondsPerGameDay = 1f;
                funds.Settle(-funds.Balance - 1000f);
                funds.Settle(400f);
                bool repaid = funds.TryRepayDebt(400f);

                ship.IsPaused = true;
                flow.AdvanceVoyageClock(31f);
                Report("항해가 일시정지되면 날짜와 빚을 유지한다",
                       repaid && funds.GameDate == System.DateTime.MinValue && funds.Debt == 600f);
                ship.IsPaused = false;

                float multiplier = flow.timeAccelerator != null ? flow.timeAccelerator.Multiplier : 1f;
                flow.AdvanceVoyageClock(30f / multiplier);
                Report("월말에는 상환 후 남은 빚을 유지한다",
                       funds.GameDate.Month == 1 && funds.GameDate.Day == 31 && funds.Debt == 600f);
                flow.AdvanceVoyageClock(1f / multiplier);
                flow.AdvanceVoyageClock(0.5f / multiplier);
                Report("월초에만 상환 후 남은 빚에 한 번 이자를 합산한다",
                       funds.GameDate.Month == 2 && funds.GameDate.Day == 1 && Mathf.Approximately(funds.Debt, 660f));
            }
            finally
            {
                ship.IsPaused = oldPause;
                funds.monthlyInterestRate = oldRate;
                funds.voyageSecondsPerGameDay = oldSeconds;
                funds.ResetFunds();
            }
        }

        /// <summary>잔액에는 +를 붙이지 않는다. "+$50,000"은 5만을 벌었다는 뜻으로 읽힌다.</summary>
        private static void CheckFormat()
        {
            string positive = ContractLedger.FormatBalance(50000f);
            string negative = ContractLedger.FormatBalance(-23947f);
            string amount = ContractLedger.FormatAmount(6053f);

            Report($"잔액 서식 — {positive} / {negative} / 수지 서식 {amount}",
                   positive == "$50,000" && negative == "-$23,947" && amount.StartsWith("+"));
        }

        private static void CheckLedgerLines(
            PlayerFunds funds, ContractLedger ledger, ContractResultPanel panel)
        {
            funds.ResetFunds();
            funds.Settle(6053f);

            var lines = ledger.BuildLines();
            int balanceLines = 0;
            bool hasPrevious = false;
            bool hasNew = false;

            foreach (ContractLedger.Line line in lines)
            {
                if (!line.IsBalance)
                {
                    continue;
                }

                balanceLines++;
                if (line.Label == "이전 잔액") { hasPrevious = true; }
                if (line.Label == "새 잔액") { hasNew = true; }
            }

            Report($"수지에 잔액 줄 — {balanceLines}개 / 이전 {hasPrevious} / 새 {hasNew}",
                   balanceLines == 2 && hasPrevious && hasNew);

            string column = panel.BuildLedgerColumn(amounts: true);
            Debug.Log($"[소지금검증] 금액 컬럼\n{column}");

            Report($"잔액 줄에 + 부호가 없다 — {column.Contains("+$50,000") == false}",
                   !column.Contains("+$50,000") && column.Contains("$50,000"));

            // 지출 가능한 돈은 잔액 칸에, 빚은 별도의 손실 색 표시로 나온다.
            funds.ResetFunds();
            funds.Settle(-70000f);
            string debtColumn = panel.BuildLedgerColumn(amounts: true);
            string expenseHex = ColorUtility.ToHtmlStringRGB(panel.expenseColor);

            string balanceHex = ColorUtility.ToHtmlStringRGB(panel.balanceColor);
            Report($"지출 가능한 잔액은 기본 색, 빚은 별도 손실 색(#{expenseHex})",
                   debtColumn.EndsWith($"<color=#{balanceHex}>$0</color>")
                   && panel.BuildBody().Contains($"<color=#{expenseHex}>빚 $20,000</color>"));

            funds.ResetFunds();
        }

        /// <summary>좌상단 HUD의 소지금 줄. 지도에서 우회 비용을 볼 때 같은 화면에 있어야 한다.</summary>
        private static void CheckHudLine(PlayerFunds funds)
        {
            var hud = Object.FindFirstObjectByType<VoyageHud>();
            if (hud == null || hud.fundsText == null)
            {
                Report($"HUD 소지금 줄 — 연결 없음 (hud {hud != null})", false);
                return;
            }

            funds.ResetFunds();
            hud.RefreshFunds();
            string normal = hud.fundsText.text;
            Color normalColor = hud.fundsText.color;

            Report($"HUD 소지금 — \"{normal}\" / 색 #{ColorUtility.ToHtmlStringRGB(normalColor)}",
                   normal == "소지금   $50,000" && normalColor == hud.fundsColor);

            funds.Settle(-70000f);
            hud.RefreshFunds();
            string debt = hud.fundsText.text;
            Color debtColor = hud.fundsText.color;

            Report($"HUD 빚 — \"{debt}\" / 색 #{ColorUtility.ToHtmlStringRGB(debtColor)}",
                   debt == "소지금   $0 / 빚 $20,000" && debtColor == hud.debtColor);

            funds.ResetFunds();
            hud.RefreshFunds();
        }

        /// <summary>다음 계약이 열리면 항로가 뒤집히고 이번 판의 기록이 지워져야 한다.</summary>
        private static void CheckNextContract(
            PlayerFunds funds, ContractFlow flow, VoyageRoute route, ShipController ship)
        {
            funds.ResetFunds();

            string originBefore = route.origin.portName;
            string destinationBefore = route.destination.portName;
            float contractBefore = route.ContractDistance;

            // 배를 조금 보내 두고, 다음 계약에서 되돌아오는지 본다.
            ship.ResetToStart();
            for (int i = 0; i < 200; i++)
            {
                ship.Advance(1f);
            }

            float traveled = ship.TraveledDistance;
            int numberBefore = flow.ContractNumber;

            flow.BeginNextContract();

            bool swapped = route.origin.portName == destinationBefore
                           && route.destination.portName == originBefore;
            bool atStart = Vector3.Distance(
                new Vector3(ship.transform.position.x, 0f, ship.transform.position.z),
                new Vector3(route.StartPoint.x, 0f, route.StartPoint.z)) < 1f;

            Debug.Log($"[소지금검증] 다음 계약 — {originBefore} → {destinationBefore} 가 " +
                      $"{route.origin.portName} → {route.destination.portName} 로 / " +
                      $"진행도 {traveled:F0} → {ship.TraveledDistance:F0} unit / " +
                      $"계약 번호 {numberBefore} → {flow.ContractNumber}");

            Report($"항로가 뒤집혔다 — {swapped}", swapped);
            Report($"배가 새 출발지에 있다 — {atStart}", atStart);
            Report($"진행도가 지워졌다 — {ship.TraveledDistance:F2} unit / 정박 {ship.IsDocked}",
                   ship.TraveledDistance < 0.01f && !ship.IsDocked);
            Report($"계약 거리는 그대로 — {contractBefore:F1} → {route.ContractDistance:F1} unit " +
                   "(같은 두 항구 사이라 방향과 무관하다)",
                   Mathf.Abs(contractBefore - route.ContractDistance) < 0.01f);
            Report($"계약 번호가 늘었다 — {numberBefore} → {flow.ContractNumber}",
                   flow.ContractNumber == numberBefore + 1);

            // 원래대로 돌려놓는다. 검증이 씬을 바꿔 두면 다음 검사가 다른 것을 잰다.
            flow.BeginNextContract();
            ship.ResetToStart();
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
