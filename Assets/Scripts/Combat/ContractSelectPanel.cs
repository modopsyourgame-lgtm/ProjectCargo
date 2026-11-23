using System.Collections.Generic;
using ProjectCargo.Voyage;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 항구 화면. 뽑힌 계약 넷을 늘어놓고 하나를 고르게 한다.
    ///
    /// 정박해서 결과를 닫으면 이어서 뜬다. 항해 중에는 뜨지 않는다.
    /// 닫는 길은 계약을 고르는 것 하나뿐이다 — 취소도 나가기도 없다.
    /// 배는 어딘가로 가야 하고, "아무것도 안 하기"는 이 게임에 없는 선택이다.
    ///
    /// 세로 목록인 이유는 계약끼리 값을 나란히 대는 것이 이 화면의 일이기 때문이다.
    /// 카드로 흩어 놓으면 열이 어긋나 두 계약의 거리를 눈으로 못 견준다.
    ///
    /// 값은 하나도 스스로 세지 않는다. 전부 ContractBoard가 뽑아 준 ContractOffer에서 읽는다 —
    /// 화면이 제 셈을 하면 목록에 적힌 금액과 정산 금액이 어긋나고, 그건 화면이 못 지킬
    /// 약속을 하는 것이다.
    ///
    /// 고르는 방식은 두 칸이다. 목록에서 줄을 고르고, 확인에서 예/아니오를 고른다.
    /// 전에는 같은 줄을 두 번 누르는 방식이었는데, 두 번째 누름이 무엇을 뜻하는지가
    /// 화면에 안 보였다 — 되돌릴 수 없는 선택에서 그건 위험하다.
    /// </summary>
    public class ContractSelectPanel : MonoBehaviour
    {
        /// <summary>방향 입력 한 번. 마우스 없이도 화면을 몰 수 있게 값으로 받는다.</summary>
        public enum Nav
        {
            None,
            Up,
            Down,
            Left,
            Right,
            Submit,
        }

        [Tooltip("패널 전체. 켜고 끄는 대상이다")]
        public GameObject panelRoot;

        [Tooltip("제목 줄")]
        public TMP_Text titleText;

        [Tooltip("빚 줄. 빚이 아니면 빈칸이다")]
        public TMP_Text debtText;

        [Tooltip("조작 안내와 확인 문구가 들어가는 줄")]
        public TMP_Text hintText;

        [Tooltip("확인의 예 단추")]
        public TMP_Text yesText;

        [Tooltip("확인의 아니오 단추")]
        public TMP_Text noText;

        [Tooltip("열 일곱 개. 표식·도착항·화물·거리·이송비·위험·폭풍 순서다")]
        public List<TMP_Text> columnTexts = new List<TMP_Text>();

        [Tooltip("계약을 뽑아 줄 곳")]
        public ContractBoard board;

        [Tooltip("빚 상태와 잔액을 읽을 곳")]
        public PlayerFunds funds;

        [Tooltip("뜬 직후에는 입력을 받지 않는다. 결과 패널을 닫던 클릭이 그대로 계약을 고르면 안 된다")]
        public float inputDelay = 0.4f;

        [Tooltip("목록 첫 줄의 위쪽 여백 (px). 머리글 줄이 여기서 시작한다")]
        public float rowsTop = 102f;

        [Tooltip("줄 높이 (px). 마우스가 어느 줄 위인지 이 값으로 가른다")]
        public float rowHeight = 34f;

        [Tooltip("예/아니오 단추 줄의 위쪽 여백 (px)")]
        public float buttonsTop = 350f;

        [Tooltip("단추 높이 (px)")]
        public float buttonHeight = 28f;

        [Tooltip("단추 줄의 왼쪽 끝 (px)")]
        public float buttonsLeft = 28f;

        [Tooltip("단추 하나의 폭 (px)")]
        public float buttonWidth = 96f;

        [Tooltip("두 단추 사이 간격 (px)")]
        public float buttonGap = 20f;

        /// <summary>열 순서. 검사와 빌더가 같은 이름을 쓰게 한다.</summary>
        public const int ColumnMarker = 0;
        public const int ColumnDestination = 1;
        public const int ColumnCargo = 2;
        public const int ColumnDistance = 3;
        public const int ColumnShipping = 4;
        public const int ColumnDanger = 5;
        public const int ColumnStorm = 6;
        public const int ColumnCount = 7;

        /// <summary>
        /// 머리글이 차지하는 줄 수. 머리글 한 줄과 그 아래 빈 줄이다.
        ///
        /// 빈 줄은 장식이 아니라 자리다. 머리글과 첫 계약이 붙어 있으면 둘이 같은 종류로 보이고,
        /// 구분선을 놓을 자리도 없다. 마우스가 어느 줄 위인지 셀 때도 이 수만큼 건너뛴다.
        /// </summary>
        public const int HeaderLines = 2;

        /// <summary>
        /// 고른 것을 가리키는 표식.
        ///
        /// 처음에는 U+25B8(▸)을 썼는데 NanumGothic에 없어서 화면에 네모 두부로 떴다.
        /// 코드도 로그도 조용해서 화면을 볼 때까지 아무도 모르는 종류의 어긋남이다.
        /// 같은 모양의 표준 폭 글자 U+25B6은 실제로 그려지는 것을 값으로 확인했다
        /// (Tools/Voyage/Probe Font Glyphs).
        /// </summary>
        public const string Marker = "▶";

        /// <summary>줄 위가 아님.</summary>
        public const int NoRow = -1;

        /// <summary>단추 위가 아님.</summary>
        public const int NoButton = -1;

        public const int ButtonYes = 0;
        public const int ButtonNo = 1;

        /// <summary>지금 화면에 있는 계약들. 화면이 읽는 유일한 출처다.</summary>
        public IReadOnlyList<ContractOffer> Offers => offers;

        public bool IsShowing { get; private set; }

        /// <summary>고른 줄. 화면이 뜨면 첫 줄이다 — 화살표가 옮길 것이 있어야 한다.</summary>
        public int SelectedRow { get; private set; } = NoRow;

        /// <summary>확인 문구가 떠 있는지. 이때는 목록 클릭을 받지 않는다.</summary>
        public bool Confirming { get; private set; }

        /// <summary>확인에서 지금 짚고 있는 단추. 기본은 아니오다.</summary>
        public int ConfirmChoice { get; private set; } = ButtonNo;

        /// <summary>확정된 계약. 아직 없으면 null.</summary>
        public Contract Chosen { get; private set; }

        private readonly List<ContractOffer> offers = new List<ContractOffer>();
        private float shownFor;
        private bool repairRequested;
        internal HullRepair Repair { get; set; }

        private void Start()
        {
            Hide();
        }

        private void Update()
        {
            if (IsShowing && !Confirming && shownFor >= inputDelay && Repair?.CanOfferPortRepair == true
                && Keyboard.current?.rKey.wasPressedThisFrame == true)
            {
                repairRequested = true;
                return;
            }

            Advance(Time.unscaledDeltaTime, RowUnderPointer(), ButtonUnderPointer(),
                ClickPressed(), ReadNav());
        }

        /// <summary>
        /// 한 스텝 진행한다. 재생 없이도 화면을 몰 수 있게 Update와 분리했다 —
        /// 검사가 실제 마우스·키보드 없이 같은 길을 지나야 한다.
        ///
        /// Update가 읽는 것은 입력뿐이고 판단은 전부 여기 있다. 그래서 사람이 누르는 길과
        /// 검사가 부르는 길이 갈라질 자리가 없다.
        /// </summary>
        /// <param name="hoveredRow">마우스가 올라간 줄. 줄 위가 아니면 NoRow.</param>
        /// <param name="hoveredButton">마우스가 올라간 단추. 단추 위가 아니면 NoButton.</param>
        public void Advance(float deltaTime, int hoveredRow, int hoveredButton, bool clicked, Nav nav)
        {
            if (!IsShowing)
            {
                return;
            }

            shownFor += deltaTime;
            if (shownFor < inputDelay)
            {
                return;
            }

            if (Confirming)
            {
                AdvanceConfirm(hoveredButton, clicked, nav);
                return;
            }

            AdvanceList(hoveredRow, clicked, nav);
        }

        /// <summary>목록에서 줄을 고른다. 화살표로 옮기고, 클릭이나 Enter로 확인을 연다.</summary>
        private void AdvanceList(int hoveredRow, bool clicked, Nav nav)
        {
            bool moved = false;

            if (nav == Nav.Up)
            {
                SelectedRow = WrapRow(SelectedRow - 1);
                moved = true;
            }
            else if (nav == Nav.Down)
            {
                SelectedRow = WrapRow(SelectedRow + 1);
                moved = true;
            }

            // 클릭은 그 줄로 선택을 옮기고 곧바로 확인을 연다. 화살표로 옮겨 Enter를 누른 것과
            // 같은 자리에 닿아야 한다 — 두 길이 다른 상태로 끝나면 하나는 검사되지 않는다.
            if (clicked && hoveredRow >= 0 && hoveredRow < offers.Count)
            {
                SelectedRow = hoveredRow;
                OpenConfirm();
                return;
            }

            if (nav == Nav.Submit && SelectedRow >= 0 && SelectedRow < offers.Count)
            {
                OpenConfirm();
                return;
            }

            if (moved)
            {
                Draw();
            }
        }

        /// <summary>확인에서 예/아니오를 고른다. 기본은 아니오이고, 아니오는 목록으로 돌아간다.</summary>
        private void AdvanceConfirm(int hoveredButton, bool clicked, Nav nav)
        {
            bool moved = false;

            // 좌우든 상하든 단추가 둘뿐이라 반대쪽으로 넘긴다. 방향을 외우게 하지 않는다.
            if (nav == Nav.Up || nav == Nav.Down || nav == Nav.Left || nav == Nav.Right)
            {
                ConfirmChoice = ConfirmChoice == ButtonYes ? ButtonNo : ButtonYes;
                moved = true;
            }

            if (hoveredButton != NoButton && hoveredButton != ConfirmChoice)
            {
                ConfirmChoice = hoveredButton;
                moved = true;
            }

            if (clicked && hoveredButton != NoButton)
            {
                ConfirmChoice = hoveredButton;
                Decide();
                return;
            }

            if (nav == Nav.Submit)
            {
                Decide();
                return;
            }

            if (moved)
            {
                Draw();
            }
        }

        private void OpenConfirm()
        {
            Confirming = true;

            // 기본은 아니오다. 되돌릴 수 없는 선택에서 Enter 한 번이 그냥 통과하면 안 된다.
            ConfirmChoice = ButtonNo;
            Draw();
        }

        private void Decide()
        {
            if (ConfirmChoice == ButtonYes)
            {
                Chosen = offers[SelectedRow].Contract;
                Hide();
                return;
            }

            // 아니오는 목록으로 돌아간다. 고르던 줄은 그대로 둔다 —
            // 되돌아왔더니 선택이 풀려 있으면 방금 무엇을 보고 있었는지 다시 찾아야 한다.
            Confirming = false;
            Draw();
        }

        private int WrapRow(int row)
        {
            if (offers.Count == 0)
            {
                return NoRow;
            }

            return (row % offers.Count + offers.Count) % offers.Count;
        }

        /// <summary>계약을 뽑아 화면에 올린다.</summary>
        public void Show(PortMarker origin, Contract previous, System.Random random)
        {
            if (board == null)
            {
                Debug.LogError("[계약선택] ContractBoard가 연결되지 않았다");
                return;
            }

            offers.Clear();
            offers.AddRange(board.Draw(origin, previous, random));

            // 넷이 아니면 조용히 적게 내밀지 않는다. 그건 "선택이 줄었다"가 아니라
            // "규칙이 깨졌다"이고, 화면에서는 둘이 구별되지 않는다.
            if (offers.Count != ContractBoard.SlotCount)
            {
                Debug.LogError($"[계약선택] 계약이 {offers.Count}개뿐이다 — " +
                               $"{ContractBoard.SlotCount}개여야 한다");
            }

            IsShowing = true;
            shownFor = 0f;

            // 첫 줄을 짚고 시작한다. 아무 줄도 안 짚은 채로 두면 첫 화살표가 아무 일도 안 한 것처럼
            // 보이고, 표식이 어디 있는지도 알 수 없다.
            SelectedRow = offers.Count > 0 ? 0 : NoRow;
            Confirming = false;
            ConfirmChoice = ButtonNo;
            Chosen = null;

            if (panelRoot != null)
            {
                panelRoot.SetActive(true);
            }

            if (titleText != null)
            {
                titleText.text = $"{(origin != null ? origin.portName : "?")} 항구";
            }

            Draw();
        }

        internal bool TakeRepairRequest()
        {
            bool requested = repairRequested;
            repairRequested = false;
            return requested;
        }

        public void Hide()
        {
            IsShowing = false;
            if (panelRoot != null)
            {
                panelRoot.SetActive(false);
            }
        }

        /// <summary>다음 계약을 위해 상태를 지운다. 고른 계약을 흐름이 가져간 뒤에 부른다.</summary>
        public void ResetPanel()
        {
            Chosen = null;
            SelectedRow = NoRow;
            Confirming = false;
            ConfirmChoice = ButtonNo;
            offers.Clear();
            Hide();
        }

        /// <summary>
        /// 열 하나의 글자. 머리글 한 줄 + 빈 줄 + 계약 네 줄이다.
        /// 검사가 "화면에 뜬 값"을 읽는 자리이기도 하다.
        /// </summary>
        public string BuildColumn(int column)
        {
            var lines = new List<string> { Header(column), string.Empty };

            for (int i = 0; i < offers.Count; i++)
            {
                lines.Add(Cell(column, i));
            }

            return string.Join("\n", lines);
        }

        /// <summary>빚 줄. 빚이 아니면 빈 문자열.</summary>
        public string BuildDebtLine()
        {
            if (funds == null || !funds.InDebt)
            {
                return string.Empty;
            }

            // 화면이 못 지킬 약속을 하지 않게, 목록이 왜 이렇게 생겼는지를 먼저 밝힌다.
            //
            // Debt는 이미 양수로 나온 빚의 크기다. FormatBalance에 음수를 넣으면
            // "빚 -$10,000"처럼 부호가 두 번 붙어 읽는 사람이 한 번 더 생각하게 된다.
            return $"빚 {ContractLedger.FormatBalance(funds.Debt)} — " +
                   "가까운 항구와 싼 화물만 나옵니다";
        }

        /// <summary>
        /// 아래쪽 문구. 목록을 보고 있을 때는 조작 안내, 확인 중에는 무엇을 고르는지다.
        /// </summary>
        public string BuildHint()
        {
            if (!Confirming || SelectedRow < 0 || SelectedRow >= offers.Count)
            {
                return "↑↓ 로 고르고 Enter, 또는 계약을 클릭하십시오. " +
                       "이 화면은 계약을 골라야 닫힙니다" +
                       (Repair?.CanOfferPortRepair == true ? "   R 수리" : string.Empty);
            }

            Contract contract = offers[SelectedRow].Contract;
            return $"{contract.destination.portName} · {contract.cargoName}로 출항합니다. " +
                   "되돌릴 수 없습니다.";
        }

        /// <summary>단추 글자. 확인 중이 아니면 빈칸이다 — 단추가 늘 떠 있으면 무엇을 묻는지 모른다.</summary>
        public string BuildButton(int button)
        {
            if (!Confirming)
            {
                return string.Empty;
            }

            string label = button == ButtonYes ? "예" : "아니오";
            return ConfirmChoice == button ? $"{Marker} {label}" : label;
        }

        private void Draw()
        {
            for (int column = 0; column < columnTexts.Count && column < ColumnCount; column++)
            {
                if (columnTexts[column] != null)
                {
                    columnTexts[column].text = BuildColumn(column);
                }
            }

            if (debtText != null)
            {
                debtText.text = BuildDebtLine();
            }

            if (hintText != null)
            {
                hintText.text = BuildHint();
            }

            if (yesText != null)
            {
                yesText.text = BuildButton(ButtonYes);
            }

            if (noText != null)
            {
                noText.text = BuildButton(ButtonNo);
            }
        }

        private static string Header(int column)
        {
            switch (column)
            {
                case ColumnMarker: return string.Empty;
                case ColumnDestination: return "도착항";
                case ColumnCargo: return "화물";
                case ColumnDistance: return "거리";
                case ColumnShipping: return "이송비";
                case ColumnDanger: return "위험 구역";
                case ColumnStorm: return "폭풍";
                default: return string.Empty;
            }
        }

        /// <summary>
        /// 칸 하나. 값은 전부 ContractOffer에서 읽는다 — 여기서 다시 세지 않는다.
        /// </summary>
        private string Cell(int column, int row)
        {
            ContractOffer offer = offers[row];

            switch (column)
            {
                case ColumnMarker:
                    return row == SelectedRow ? Marker : string.Empty;
                case ColumnDestination:
                    return offer.Contract.destination.portName;
                case ColumnCargo:
                    return offer.Contract.cargoName;
                case ColumnDistance:
                    return $"{offer.DistanceKm:N0} km";
                case ColumnShipping:
                    return ContractLedger.FormatAmount(offer.Shipping);
                case ColumnDanger:
                    return $"{offer.InsideKm:N0} km · {offer.ExpectedEvents}회";
                case ColumnStorm:
                    // 지나지 않으면 빈칸이다. "없음"이라고 적으면 없다는 사실이 값처럼 보인다.
                    return offer.HasStorm ? $"{offer.StormKm:N0} km" : string.Empty;
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// 마우스가 올라간 줄. 이 프로젝트에는 EventSystem이 없어 사각형을 손으로 맞춘다 —
        /// MinimapView와 RouteEditor가 쓰는 방식과 같다.
        ///
        /// 확인 중에는 줄 위가 아니라고 답한다. 확인 문구가 떠 있는데 뒤의 목록이 눌리면
        /// 고르던 계약이 소리 없이 바뀐다.
        /// </summary>
        private int RowUnderPointer()
        {
            if (Confirming || !TryLocalPoint(out Vector2 local, out Rect area))
            {
                return NoRow;
            }

            return RowAtDepth(area.yMax - local.y);
        }

        /// <summary>
        /// 패널 위쪽 끝에서 <paramref name="fromTop"/> px 내려온 자리가 몇 번째 계약 줄인지.
        ///
        /// 마우스 없이 부를 수 있게 낸다. 검사가 "그려진 줄"과 "눌리는 줄"이 같은지 보려면
        /// 이 셈에 직접 닿아야 한다 — 줄 번호를 넘겨 부르는 것만으로는 그 어긋남을 못 잡는다.
        /// 실제로 글꼴 줄 높이 21px과 판정 34px이 어긋난 채로 검사는 전부 통과하고 있었다.
        /// </summary>
        public int RowAtDepth(float fromTop)
        {
            // 머리글과 그 아래 빈 줄을 지나야 첫 계약이다.
            float intoRows = fromTop - rowsTop - rowHeight * HeaderLines;
            if (intoRows < 0f)
            {
                return NoRow;
            }

            int row = Mathf.FloorToInt(intoRows / Mathf.Max(1f, rowHeight));
            return row >= 0 && row < offers.Count ? row : NoRow;
        }

        /// <summary>마우스가 올라간 단추. 확인 중이 아니면 단추가 없다.</summary>
        private int ButtonUnderPointer()
        {
            if (!Confirming || !TryLocalPoint(out Vector2 local, out Rect area))
            {
                return NoButton;
            }

            float fromTop = area.yMax - local.y;
            if (fromTop < buttonsTop || fromTop > buttonsTop + buttonHeight)
            {
                return NoButton;
            }

            float fromLeft = local.x - area.xMin;
            for (int button = 0; button < 2; button++)
            {
                float left = buttonsLeft + (buttonWidth + buttonGap) * button;
                if (fromLeft >= left && fromLeft <= left + buttonWidth)
                {
                    return button;
                }
            }

            return NoButton;
        }

        private bool TryLocalPoint(out Vector2 local, out Rect area)
        {
            local = Vector2.zero;
            area = default;

            if (!IsShowing || panelRoot == null || Mouse.current == null)
            {
                return false;
            }

            var rect = panelRoot.transform as RectTransform;
            if (rect == null)
            {
                return false;
            }

            Vector2 pointer = Mouse.current.position.ReadValue();
            if (!RectTransformUtility.RectangleContainsScreenPoint(rect, pointer, null))
            {
                return false;
            }

            RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, pointer, null, out local);
            area = rect.rect;
            return true;
        }

        private static bool ClickPressed() =>
            Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;

        private static Nav ReadNav()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return Nav.None;
            }

            if (keyboard.upArrowKey.wasPressedThisFrame) { return Nav.Up; }
            if (keyboard.downArrowKey.wasPressedThisFrame) { return Nav.Down; }
            if (keyboard.leftArrowKey.wasPressedThisFrame) { return Nav.Left; }
            if (keyboard.rightArrowKey.wasPressedThisFrame) { return Nav.Right; }
            if (keyboard.enterKey.wasPressedThisFrame) { return Nav.Submit; }
            if (keyboard.numpadEnterKey.wasPressedThisFrame) { return Nav.Submit; }

            return Nav.None;
        }
    }
}
