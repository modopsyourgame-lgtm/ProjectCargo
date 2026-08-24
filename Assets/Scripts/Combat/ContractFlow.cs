using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 계약과 계약 사이를 잇는다. 정산하고, 결과를 닫으면 다음 계약을 연다.
    ///
    /// 지금까지는 한 판이 끝나면 거기서 멈췄다. 소지금은 판을 이어야 뜻이 생기므로
    /// 이 매듭이 없으면 5-1이 성립하지 않는다.
    ///
    /// 다음 계약은 같은 항로를 되돌아가는 것으로 둔다. 목적지가 둘뿐이라 그게 유일한 다음 일감이고,
    /// 계약을 고르는 일은 5-2의 몫이다. 항구를 맞바꾸면 위험 구역과 폭풍 구역은 그대로 둔 채
    /// 만나는 순서만 뒤집힌다 — 같은 바다를 반대로 지나는 것이라 그게 맞다.
    /// </summary>
    public class ContractFlow : MonoBehaviour
    {
        public ContractSummary summary;
        public ContractLedger ledger;
        public ContractResultPanel panel;
        public PlayerFunds funds;
        public ShipController ship;
        public VoyageRoute route;
        public PirateEventScheduler scheduler;
        public StormTrigger stormTrigger;
        public TimeAccelerator timeAccelerator;

        [Tooltip("진행 중이던 조우를 접을 곳. 계약이 전투 도중에 끝나는 길이 있다")]
        public CombatSession session;

        [Tooltip("지금 계약. 다음 계약은 여기서 정하고 항로가 그걸 받는다")]
        public ActiveContract contract;

        [Tooltip("항구 화면. 결과를 닫으면 여기서 다음 계약을 고른다")]
        public ContractSelectPanel selectPanel;

        [Tooltip("계약 뽑기 난수의 씨앗. 검증이 고정해 같은 목록을 재현한다")]
        public int drawSeed = 20260824;

        /// <summary>지금 몇 번째 계약인지. 1부터 센다.</summary>
        public int ContractNumber { get; private set; } = 1;

        /// <summary>이번 계약을 이미 정산했는지.</summary>
        public bool IsSettled { get; private set; }

        private void Update()
        {
            Advance();
        }

        /// <summary>한 스텝 진행한다. 재생 없이도 돌릴 수 있게 Update와 분리했다.</summary>
        public void Advance()
        {
            if (summary == null || funds == null)
            {
                return;
            }

            if (summary.IsFinished)
            {
                EnsureSettled();
            }

            if (!IsSettled || panel == null || !panel.WasDismissed)
            {
                return;
            }

            // 결과를 닫으면 항구 화면이 이어서 뜬다. 화면이 없으면 예전처럼 항로를 뒤집는다 —
            // 검증 하네스가 화면 없이 계약을 잇는 길이 아직 여럿 있다.
            if (selectPanel == null)
            {
                BeginNextContract();
                return;
            }

            if (!selectPanel.IsShowing && selectPanel.Chosen == null)
            {
                OpenPort();
                return;
            }

            if (selectPanel.Chosen != null)
            {
                BeginNextContract();
            }
        }

        /// <summary>
        /// 항구 화면을 연다. 지금 정박한 항구가 다음 계약의 출발항이다.
        ///
        /// 씨앗을 계약 번호로 흔든다. 고정 씨앗 하나만 쓰면 항구가 같을 때 늘 같은 넷이 나와,
        /// 두 번째 방문이 첫 번째와 똑같아진다.
        /// </summary>
        public void OpenPort()
        {
            if (selectPanel == null || contract == null)
            {
                return;
            }

            PortMarker here = contract.current.destination;
            selectPanel.Show(here, contract.current, new System.Random(drawSeed + ContractNumber));
        }

        /// <summary>
        /// 아직 정산하지 않았으면 정산한다. 여러 번 불러도 한 번만 반영된다.
        ///
        /// 결과 패널이 뜨기 직전에도 불린다. 둘 다 Update에서 도는데 순서가 정해져 있지 않아,
        /// 패널이 먼저 돌면 정산 전 잔액을 그려 버린다 — 화면이 값보다 앞서면 안 된다.
        /// </summary>
        public void EnsureSettled()
        {
            if (IsSettled)
            {
                return;
            }

            IsSettled = true;
            funds.Settle(ledger != null ? ledger.Net : 0f);
        }

        /// <summary>다음 계약을 연다. 항로를 뒤집고 이번 판의 기록을 전부 지운다.</summary>
        public void BeginNextContract()
        {
            IsSettled = false;
            ContractNumber++;

            // 새 계약은 항해 상태에서 시작해야 한다. 마지막 조우가 정박과 같은 프레임에 열리면
            // 계약이 전투 도중에 끝나고, 그대로 두면 배가 멈춘 채로 다음 판이 열린다.
            session?.AbortToSailing();

            // 계약이 주인이다. 고른 계약을 여기서 받고 항로가 그걸 받는다 —
            // 항로만 바꾸면 "계약은 Colombo행인데 배는 Singapore로 간다"가 생긴다.
            //
            // 화면에서 고른 것이 있으면 그것을 쓴다. 없으면 방향을 뒤집는다 —
            // 화면 없이 계약을 잇는 검증 하네스가 그 길로 돈다.
            Contract picked = selectPanel != null ? selectPanel.Chosen : null;
            if (picked != null && contract != null)
            {
                contract.Set(picked.origin, picked.destination, picked.cargoName,
                             picked.shippingMultiplier, picked.raidLossPerEvent);
                selectPanel.ResetPanel();
            }
            else
            {
                contract?.Reverse();
            }

            contract?.ApplyToRoute(route);

            if (route != null)
            {
                route.ClearWaypoints();
                route.ClearStartOverride();
                route.Invalidate();
            }

            // 항로를 뒤집은 뒤에 배를 놓아야 한다. 출발 방향을 항로에서 읽기 때문이다.
            ship?.ResetToStart();
            summary?.ResetContract();
            scheduler?.ResetTriggers();
            stormTrigger?.ResetTrigger();
            panel?.ResetPanel();
            timeAccelerator?.SelectStep(0);

            Debug.Log($"[계약] #{ContractNumber} 시작 — " +
                      $"{(contract != null ? contract.Label : "?")} / " +
                      $"소지금 {ContractLedger.FormatBalance(funds.Balance)}" +
                      $"{(funds.InDebt ? " (빚 상태)" : string.Empty)}");
        }
    }
}
