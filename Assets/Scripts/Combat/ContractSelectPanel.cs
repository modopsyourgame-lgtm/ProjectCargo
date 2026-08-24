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
    /// </summary>
    public class ContractSelectPanel : MonoBehaviour
    {
        [Tooltip("패널 전체. 켜고 끄는 대상이다")]
        public GameObject panelRoot;

        [Tooltip("제목 줄")]
        public TMP_Text titleText;

        [Tooltip("빚 줄. 빚이 아니면 빈칸이다")]
        public TMP_Text debtText;

        [Tooltip("닫는 방법과 확인 문구가 들어가는 줄")]
        public TMP_Text hintText;

        [Tooltip("열 일곱 개. 표식·도착항·화물·거리·이송비·위험·폭풍 순서다")]
        public List<TMP_Text> columnTexts = new List<TMP_Text>();

        [Tooltip("계약을 뽑아 줄 곳")]
        public ContractBoard board;

        [Tooltip("빚 상태와 잔액을 읽을 곳")]
        public PlayerFunds funds;

        [Tooltip("뜬 직후에는 입력을 받지 않는다. 결과 패널을 닫던 클릭이 그대로 계약을 고르면 안 된다")]
        public float inputDelay = 0.4f;

        [Tooltip("목록 첫 줄의 위쪽 여백 (px). 머리글 줄이 여기서 시작한다")]
        public float rowsTop = 132f;

        [Tooltip("줄 높이 (px). 마우스가 어느 줄 위인지 이 값으로 가른다")]
        public float rowHeight = 34f;

        /// <summary>열 순서. 검사와 빌더가 같은 이름을 쓰게 한다.</summary>
        public const int ColumnMarker = 0;
        public const int ColumnDestination = 1;
        public const int ColumnCargo = 2;
        public const int ColumnDistance = 3;
        public const int ColumnShipping = 4;
        public const int ColumnDanger = 5;
        public const int ColumnStorm = 6;
        public const int ColumnCount = 7;

        /// <summary>줄 위가 아님.</summary>
        public const int NoRow = -1;

        /// <summary>지금 화면에 있는 계약들. 화면이 읽는 유일한 출처다.</summary>
        public IReadOnlyList<ContractOffer> Offers => offers;

        public bool IsShowing { get; private set; }

        /// <summary>고른 줄. 아직 안 골랐으면 NoRow.</summary>
        public int SelectedRow { get; private set; } = NoRow;

        /// <summary>확인을 기다리는 중인지. 한 번 더 누르면 확정된다.</summary>
        public bool AwaitingConfirm { get; private set; }

        /// <summary>확정된 계약. 아직 없으면 null.</summary>
        public Contract Chosen { get; private set; }

        private readonly List<ContractOffer> offers = new List<ContractOffer>();
        private float shownFor;

        private void Start()
        {
            Hide();
        }

        private void Update()
        {
            Advance(Time.unscaledDeltaTime, RowUnderPointer(), ClickPressed());
        }

        /// <summary>
        /// 한 스텝 진행한다. 재생 없이도 화면을 몰 수 있게 Update와 분리했다 —
        /// 검사가 실제 마우스 없이 줄을 누를 수 있어야 한다.
        /// </summary>
        /// <param name="hoveredRow">마우스가 올라간 줄. 줄 위가 아니면 NoRow.</param>
        public void Advance(float deltaTime, int hoveredRow, bool clicked)
        {
            if (!IsShowing)
            {
                return;
            }

            shownFor += deltaTime;

            if (!clicked || shownFor < inputDelay)
            {
                return;
            }

            if (hoveredRow < 0 || hoveredRow >= offers.Count)
            {
                return;
            }

            // 확인을 기다리는 중에 다른 줄을 누르면 선택이 그리로 옮겨가고 확인은 초기화된다.
            // 두 번째 누름이 엉뚱한 계약을 확정하면 안 된다 — 되돌릴 수 없는 선택이라 더 그렇다.
            if (AwaitingConfirm && hoveredRow == SelectedRow)
            {
                Chosen = offers[hoveredRow].Contract;
                Hide();
                return;
            }

            SelectedRow = hoveredRow;
            AwaitingConfirm = true;
            Draw();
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
            SelectedRow = NoRow;
            AwaitingConfirm = false;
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
            AwaitingConfirm = false;
            offers.Clear();
            Hide();
        }

        /// <summary>
        /// 열 하나의 글자. 머리글 한 줄 + 계약 네 줄이다.
        /// 검사가 "화면에 뜬 값"을 읽는 자리이기도 하다.
        /// </summary>
        public string BuildColumn(int column)
        {
            var lines = new List<string> { Header(column) };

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

        /// <summary>아래쪽 문구. 고르기 전과 확인 대기 중이 다르다.</summary>
        public string BuildHint()
        {
            if (!AwaitingConfirm || SelectedRow < 0 || SelectedRow >= offers.Count)
            {
                return "계약을 눌러 고르십시오. 이 화면은 계약을 골라야 닫힙니다";
            }

            Contract contract = offers[SelectedRow].Contract;
            return $"{contract.destination.portName} · {contract.cargoName}로 출항합니다. " +
                   "되돌릴 수 없습니다. 다시 누르면 시작";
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
                    return row == SelectedRow ? "▸" : string.Empty;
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
        /// </summary>
        private int RowUnderPointer()
        {
            if (!IsShowing || panelRoot == null || Mouse.current == null)
            {
                return NoRow;
            }

            var rect = panelRoot.transform as RectTransform;
            if (rect == null)
            {
                return NoRow;
            }

            Vector2 pointer = Mouse.current.position.ReadValue();
            if (!RectTransformUtility.RectangleContainsScreenPoint(rect, pointer, null))
            {
                return NoRow;
            }

            RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, pointer, null, out Vector2 local);

            // 패널 위쪽 끝에서 아래로 얼마나 내려왔는지. 머리글 한 줄을 지나야 첫 계약이다.
            float fromTop = rect.rect.yMax - local.y;
            float intoRows = fromTop - rowsTop - rowHeight;
            if (intoRows < 0f)
            {
                return NoRow;
            }

            int row = Mathf.FloorToInt(intoRows / Mathf.Max(1f, rowHeight));
            return row >= 0 && row < offers.Count ? row : NoRow;
        }

        private static bool ClickPressed() =>
            Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
    }
}
