using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 정박하면 계약 결과를 화면 가운데에 띄운다.
    ///
    /// 콘솔 로그만으로는 플레이 중에 볼 수 없다 — 실제로 "결과가 안 나온다"로 읽혔다.
    /// 계약이 끝났다는 신호는 화면에 있어야 하고, 그게 다음 계약으로 넘어가는 매듭이 된다.
    /// </summary>
    public class ContractResultPanel : MonoBehaviour
    {
        public ContractSummary summary;

        [Tooltip("패널 전체. 켜고 끄는 대상이다")]
        public GameObject panelRoot;

        [Tooltip("제목 줄")]
        public TMP_Text titleText;

        [Tooltip("수지 계산")]
        public ContractLedger ledger;

        [Tooltip("소지금. 빚 상태 표시를 여기서 읽는다")]
        public PlayerFunds funds;

        [Tooltip("계약을 잇는 쪽. 패널이 뜨기 전에 정산이 끝나 있어야 한다")]
        public ContractFlow flow;

        [Tooltip("수지 항목 이름. 왼쪽 정렬")]
        public TMP_Text ledgerLabelText;

        [Tooltip("수지 금액. 오른쪽 정렬 — 자릿수가 맞아야 읽힌다")]
        public TMP_Text ledgerAmountText;

        [Tooltip("본문. 시간·비율·전투별 요약이 들어간다")]
        public TMP_Text bodyText;

        [Header("색")]
        [Tooltip("수입")]
        public Color incomeColor = new Color(1f, 1f, 1f, 1f);

        [Tooltip("지출")]
        public Color expenseColor = new Color(0.761f, 0.227f, 0.227f, 1f); // #C23A3A

        [Tooltip("순수익이 양수일 때")]
        public Color profitColor = new Color(0.639f, 0.855f, 1f, 1f);      // #A3DAFF

        [Tooltip("잔액. 빚이 아니면 이 색이다")]
        public Color balanceColor = new Color(1f, 1f, 1f, 1f);

        [Tooltip("순수익 글자 배율 (%). 계약의 결론이라 가장 크다")]
        public float totalScale = 170f;

        [Tooltip("구분선 길이 (이름 쪽 글자 수)")]
        public int dividerLabelChars = 12;

        [Tooltip("구분선 길이 (금액 쪽 글자 수)")]
        public int dividerAmountChars = 15;

        [Tooltip("닫는 방법을 알리는 줄")]
        public TMP_Text hintText;

        [Tooltip("뜬 직후에는 입력을 받지 않는다. 전투에서 누르던 키가 그대로 닫아 버리기 때문이다")]
        public float inputDelay = 0.4f;

        /// <summary>지금 화면에 떠 있는지.</summary>
        public bool IsShowing { get; private set; }

        /// <summary>플레이어가 닫았는지. 다음 계약으로 넘어가는 신호가 될 값이다.</summary>
        public bool WasDismissed { get; private set; }

        private float shownFor;
        private HullRepair repair;
        private float repairAmount;
        private bool repairOnCredit;
        private PlayerFunds repaymentFunds;
        private int repaymentSteps;
        private const int FullRepaymentSteps = 10;

        public bool IsRepairShowing => repair != null;
        public bool IsRepaymentShowing => repaymentFunds != null;

        private void Start()
        {
            Hide();
        }

        private void Update()
        {
            if (IsRepairShowing || IsRepaymentShowing)
            {
                Keyboard keyboard = Keyboard.current;
                int change = (keyboard?.rightArrowKey.wasPressedThisFrame == true ? 1 : 0)
                             - (keyboard?.leftArrowKey.wasPressedThisFrame == true ? 1 : 0);
                bool maximum = keyboard?.endKey.wasPressedThisFrame == true;
                bool confirm = keyboard?.enterKey.wasPressedThisFrame == true;
                bool skip = keyboard?.escapeKey.wasPressedThisFrame == true;
                if (IsRepaymentShowing)
                {
                    AdvanceRepayment(Time.unscaledDeltaTime, change, maximum, confirm, skip);
                }
                else
                {
                    AdvanceRepair(Time.unscaledDeltaTime, change, maximum, confirm, skip,
                                  keyboard?.tabKey.wasPressedThisFrame == true);
                }

                return;
            }

            Advance(Time.unscaledDeltaTime, AnyKeyPressed());
        }

        /// <summary>한 스텝 진행한다. 재생 없이도 상태를 확인할 수 있게 Update와 분리했다.</summary>
        public void Advance(float deltaTime, bool dismissPressed)
        {
            if (summary == null || IsRepairShowing || IsRepaymentShowing)
            {
                return;
            }

            if (!IsShowing)
            {
                // 계약이 끝나면 한 번만 띄운다. 닫은 뒤에는 다시 뜨지 않는다.
                if (summary.IsFinished && !WasDismissed)
                {
                    Show();
                }

                return;
            }

            shownFor += deltaTime;

            if (dismissPressed && shownFor >= inputDelay)
            {
                WasDismissed = true;
                Hide();
            }
        }

        /// <summary>결과를 채워 넣고 띄운다.</summary>
        public void Show()
        {
            // 값이 화면보다 먼저다. 둘 다 Update에서 도는데 순서가 정해져 있지 않아,
            // 여기서 확인하지 않으면 정산 전 잔액을 그릴 수 있다.
            flow?.EnsureSettled();

            IsShowing = true;
            shownFor = 0f;

            if (titleText != null)
            {
                titleText.text = "계약 완료";
            }

            if (ledgerLabelText != null)
            {
                ledgerLabelText.text = BuildLedgerColumn(amounts: false);
            }

            if (ledgerAmountText != null)
            {
                ledgerAmountText.text = BuildLedgerColumn(amounts: true);
            }

            if (bodyText != null)
            {
                bodyText.text = BuildBody();
            }

            if (hintText != null)
            {
                hintText.text = "아무 키나 누르면 닫힙니다";
            }

            if (panelRoot != null)
            {
                panelRoot.SetActive(true);
            }
        }

        internal void ShowForcedReturn(string portName, bool repaired, float charge)
        {
            ResetPanel();
            IsShowing = true;
            shownFor = 0f;
            if (titleText != null)
            {
                titleText.text = "계약 실패";
            }

            if (ledgerLabelText != null)
            {
                ledgerLabelText.text = repaired ? "강제 수리비" : string.Empty;
            }

            if (ledgerAmountText != null)
            {
                ledgerAmountText.text = repaired ? ContractLedger.FormatAmount(-charge) : string.Empty;
            }

            if (bodyText != null)
            {
                bodyText.text = $"선체 파손으로 {portName}에 강제 귀항";
                if (!repaired)
                {
                    bodyText.text += "\n수리 전에는 출항할 수 없습니다.";
                }
            }

            if (hintText != null)
            {
                hintText.text = "아무 키나 누르면 닫힙니다";
            }

            if (panelRoot != null)
            {
                panelRoot.SetActive(true);
            }
        }

        public void ShowRepair(HullRepair service)
        {
            repair = service;
            repairAmount = 0f;
            repairOnCredit = false;
            shownFor = 0f;
            titleText.text = "선체 수리";
            bodyText.text = string.Empty;
            RefreshRepair();
            panelRoot.SetActive(true);
        }

        public void AdvanceRepair(float deltaTime, int change, bool maximum, bool confirm, bool skip,
                                  bool toggleCredit = false)
        {
            if (!IsRepairShowing)
            {
                return;
            }

            shownFor += deltaTime;
            if (shownFor < inputDelay)
            {
                return;
            }

            if (skip)
            {
                Hide();
                return;
            }

            if (toggleCredit && repair.CanOfferCreditRepair)
            {
                repairOnCredit = !repairOnCredit;
            }

            float requested = maximum ? float.MaxValue : Mathf.Max(0f, repairAmount + change);
            repairAmount = repair.QuotePort(requested, repairOnCredit).Amount;
            if (confirm && repair.TryPortRepair(repairAmount, repairOnCredit))
            {
                Hide();
                return;
            }

            RefreshRepair();
        }

        private void RefreshRepair()
        {
            HullRepair.Quote quote = repair.QuotePort(repairAmount, repairOnCredit);
            var helm = repair.Helm;
            ledgerLabelText.text = repairOnCredit ? "선체\n소지금\n수리량\n외상 수리비" : "선체\n소지금\n수리량\n수리비";
            hintText.text = "← → 수리량   End 최대   Enter 수리   Esc 건너뛰기"
                            + (repair.CanOfferCreditRepair ? "   Tab 현금/외상" : string.Empty);
            ledgerAmountText.text = $"{helm.HullIntegrity:0.##} / {helm.maxHullIntegrity:0.##}\n" +
                                    $"{ContractLedger.FormatBalance(repair.Balance)}\n" +
                                    $"{quote.Amount:0.##}\n{ContractLedger.FormatBalance(quote.Cost)}";
        }

        public void ShowRepayment(PlayerFunds service)
        {
            repaymentFunds = service;
            repaymentSteps = 0;
            shownFor = 0f;
            titleText.text = "빚 상환";
            ledgerLabelText.text = "소지금\n빚\n상환액\n남는 빚";
            bodyText.text = string.Empty;
            hintText.text = "← → 상환액   End 최대   Enter 상환   Esc 건너뛰기";
            RefreshRepayment(0f);
            panelRoot.SetActive(true);
        }

        public void AdvanceRepayment(float deltaTime, int change, bool maximum, bool confirm, bool skip)
        {
            if (!IsRepaymentShowing)
            {
                return;
            }

            shownFor += deltaTime;
            if (shownFor < inputDelay)
            {
                return;
            }

            repaymentSteps = maximum ? FullRepaymentSteps : Mathf.Clamp(repaymentSteps + change, 0, FullRepaymentSteps);
            float amount = repaymentFunds.MaxRepayment * ((float)repaymentSteps / FullRepaymentSteps);
            if (skip || (confirm && repaymentFunds.TryRepayDebt(amount)))
            {
                Hide();
                return;
            }

            RefreshRepayment(amount);
        }

        private void RefreshRepayment(float amount)
        {
            ledgerAmountText.text = $"{ContractLedger.FormatBalance(repaymentFunds.Balance)}\n" +
                                    $"{ContractLedger.FormatBalance(repaymentFunds.Debt)}\n" +
                                    $"{ContractLedger.FormatBalance(amount)}\n" +
                                    $"{ContractLedger.FormatBalance(repaymentFunds.Debt - amount)}";
        }

        public void Hide()
        {
            IsShowing = false;
            repair = null;
            repaymentFunds = null;

            if (panelRoot != null)
            {
                panelRoot.SetActive(false);
            }
        }

        /// <summary>다음 계약을 위해 되돌린다. 닫았던 기록을 지워야 다시 뜰 수 있다.</summary>
        public void ResetPanel()
        {
            WasDismissed = false;
            Hide();
        }

        /// <summary>
        /// 수지 한 컬럼. 이름과 금액을 따로 그려야 자릿수가 맞는다 —
        /// 한 덩어리 문자열로는 비례폭 글꼴에서 숫자가 들쭉날쭉해진다.
        /// </summary>
        public string BuildLedgerColumn(bool amounts)
        {
            if (ledger == null)
            {
                return string.Empty;
            }

            var text = new System.Text.StringBuilder();

            foreach (ContractLedger.Line line in ledger.BuildLines())
            {
                if (line.IsDivider)
                {
                    // 구분선을 한쪽에만 그리면 패널 절반에서 끊긴다. 양쪽에 나눠 그려
                    // 왼쪽은 왼쪽 정렬, 오른쪽은 오른쪽 정렬로 이어 붙인다.
                    text.AppendLine(new string('─', amounts ? dividerAmountChars : dividerLabelChars));
                    continue;
                }

                string color = ColorUtility.ToHtmlStringRGB(ResolveLineColor(line));
                string content = amounts
                    ? (line.IsBalance
                        ? ContractLedger.FormatBalance(line.Amount)
                        : ContractLedger.FormatAmount(line.Amount))
                    : line.Label;

                text.AppendLine(line.IsTotal
                    ? $"<size={totalScale}%><color=#{color}>{content}</color></size>"
                    : $"<color=#{color}>{content}</color>");
            }

            return text.ToString().TrimEnd();
        }

        /// <summary>수입은 흰색, 지출은 붉은색, 순수익은 남으면 하늘색 잃으면 붉은색.</summary>
        private Color ResolveLineColor(ContractLedger.Line line)
        {
            // 지출 가능한 잔액은 본문의 빚과 별도로 표시한다.
            if (line.IsBalance)
            {
                return balanceColor;
            }

            if (line.IsTotal)
            {
                return line.Amount >= 0f ? profitColor : expenseColor;
            }

            return line.Amount >= 0f ? incomeColor : expenseColor;
        }

        /// <summary>패널 본문. 콘솔 요약과 같은 값을 화면용 서식으로 다시 짠다.</summary>
        public string BuildBody()
        {
            var text = new System.Text.StringBuilder();

            if (ledger != null)
            {
                // 우회하면 수입은 그대로인데 비용만 는다 — 그게 화면에서 읽혀야 한다.
                string detour = ledger.DetourKm >= 1f
                    ? $"   (우회 +{ledger.DetourKm:N0} km)"
                    : string.Empty;

                text.AppendLine($"계약 거리 {ledger.ContractKm:N0} km   /   " +
                                $"항행 거리 {ledger.SailedKm:N0} km{detour}");
                text.AppendLine();
            }

            text.AppendLine($"총 소요   {Format(summary.TotalSeconds)}    " +
                            $"이동 {Format(summary.SailingSeconds)} ({Ratio(summary.SailingSeconds):F0}%)    " +
                            $"전투 {Format(summary.CombatSeconds)} ({Ratio(summary.CombatSeconds):F0}%)");
            text.AppendLine();

            foreach (ContractSummary.CombatRecord record in summary.Combats)
            {
                text.AppendLine($"전투 {record.Index}   {record.Seconds:F0}초   {record.Outcome}   " +
                                $"약탈 {record.Raided} · 격파 {record.Destroyed} · 저지 {record.Suppressed}");
            }

            // 빚은 소지금과 구분해 맨 아래에 둔다.
            if (funds != null && funds.InDebt)
            {
                string color = ColorUtility.ToHtmlStringRGB(expenseColor);
                text.AppendLine();
                text.AppendLine($"<color=#{color}>빚 {ContractLedger.FormatBalance(funds.Debt)}</color>");
            }

            return text.ToString().TrimEnd();
        }

        private float Ratio(float seconds) =>
            summary.TotalSeconds <= 0f ? 0f : seconds / summary.TotalSeconds * 100f;

        private static string Format(float seconds)
        {
            int total = Mathf.RoundToInt(seconds);
            return $"{total / 60}분 {total % 60:00}초";
        }

        /// <summary>아무 키나. 마우스 클릭도 받는다 — "아무 키"에 마우스가 빠지면 헷갈린다.</summary>
        private static bool AnyKeyPressed()
        {
            if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
            {
                return true;
            }

            return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
        }
    }
}
