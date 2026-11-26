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

        [Tooltip("씬에 구워 둔 바닥 항로. 계약이 시작될 때 항로가 여기서 선다")]
        public ContractBaseline baseline;

        [Tooltip("계약 뽑기 난수의 씨앗. 검증이 고정해 같은 목록을 재현한다")]
        public int drawSeed = 20260824;

        [Header("응급 수리")]
        public float emergencyRepairPriceMultiplier = 2f;
        public float emergencyRepairAmount = 10f;
        public int emergencyRepairLimit = 1;

        [Header("강제 귀항 수리")]
        [Min(0f)] public float forcedRepairHull = 35f;
        [Min(1f)] public float forcedRepairPriceMultiplier = 1.5f;

        private HullRepair repair;
        public HullRepair Repair => repair ??= new HullRepair(this);

        private PortMarker resumedPort;
        private PortMarker forcedReturnPort;
        private bool offeredPortRepair;
        private bool offeredRepayment;

        private PortRegistry Ports => selectPanel?.board?.ports;
        private bool CanDepart => funds?.HasZeroHull != true && !(Repair.Helm != null && Repair.Helm.IsHullDepleted);

        /// <summary>지금 몇 번째 계약인지. 1부터 센다.</summary>
        public int ContractNumber { get; private set; } = 1;

        /// <summary>이번 계약을 이미 정산했는지.</summary>
        public bool IsSettled { get; private set; }

        private void Start()
        {
            string lastPort = funds != null ? funds.LastDockedPort : null;
            if (ship == null || funds == null)
            {
                return;
            }

            PortMarker port = string.IsNullOrEmpty(lastPort) ? null : Ports?.Find(lastPort);
            if (port == null && funds.HasZeroHull)
            {
                port = route?.origin;
                if (port != null)
                {
                    funds.RecordDockedPort(port.portName);
                }
            }

            if (port == null)
            {
                return;
            }

            ContractNumber = funds.SettledContracts;
            resumedPort = port;
            ship.WaitForContractAt(port);
        }

        private void Update()
        {
            AdvanceVoyageClock(Time.deltaTime);
            Advance();
        }

        // 폭풍의 손상 프레임이 끝난 뒤 무대를 닫는다.
        private void LateUpdate() => FinishForcedReturn();

        internal void RequestForcedReturn()
        {
            if (ship == null || ship.IsDocked || funds == null || forcedReturnPort != null)
            {
                return;
            }

            ship.IsPaused = true;
            var port = Ports?.FindNearest(ship.transform.position) ?? route?.origin;
            if (port == null)
            {
                Debug.LogError("[강제 귀항] 귀항할 부두를 찾을 수 없다");
                return;
            }

            forcedReturnPort = port;
            funds.RecordForcedReturn(port.portName);
        }

        private void FinishForcedReturn()
        {
            if (forcedReturnPort == null)
            {
                return;
            }

            resumedPort = forcedReturnPort;
            forcedReturnPort = null;
            session?.AbortToSailing();
            ship.WaitForContractAt(resumedPort);
            IsSettled = false;
            summary?.ResetContract();
            selectPanel?.ResetPanel();
            offeredPortRepair = false;
            offeredRepayment = false;
            bool repaired = Repair.TryForcedRepair(out float charge);
            panel?.ShowForcedReturn(resumedPort.portName, repaired, charge);
        }

        public void AdvanceVoyageClock(float deltaTime)
        {
            if (funds == null || ship == null || ship.IsDocked || forcedReturnPort != null
                || (ship.IsPaused && (session == null || session.Phase != VoyagePhase.Combat)))
            {
                return;
            }

            funds.AdvanceCalendar(deltaTime * (timeAccelerator != null ? timeAccelerator.Multiplier : 1f));
        }

        /// <summary>
        /// 바닥 항로를 못 세운 이유. 세웠으면 null.
        ///
        /// <b>조용히 지나가면 안 되는 자리라 상태로 남긴다.</b> 직선으로 되돌아가는 것 자체가
        /// 이번에 고치려는 문제이므로, 되돌아갔다는 사실이 로그 한 줄로 흘러가면 안 된다.
        /// 검사가 이 값을 판정한다.
        /// </summary>
        public string FloorRouteComplaint { get; private set; }

        /// <summary>
        /// 계약이 시작될 때 항로를 <b>바닥 항로</b>로 세운다.
        ///
        /// 예전에는 여기가 <c>route.ClearWaypoints()</c> 한 줄이었고, 그래서 모든 계약이
        /// 두 항구를 잇는 <b>직선</b>에서 시작했다. 그 직선은 15쌍 중 4쌍에서 육지를 가로지른다.
        /// 배는 육지를 막지 않으므로(런타임 코드 어디에도 LandMass를 보는 자리가 없다)
        /// 플레이어는 아무것도 안 해도 이미 관통 항로 위에 서 있었다.
        ///
        /// 그 값이 얼마인지도 재 뒀다 — Singapore–Colombo에서 관통은 바닥보다 45 km 짧고,
        /// 조우가 4회가 아니라 3회이며, 무개입 시간당 순수익이 5.9 천$ 높다.
        /// <b>짧고 싸고 덜 위험했다.</b> 균형은 전부 "육지를 못 지난다"를 깔고 잰 값인데
        /// 플레이어가 사는 세계에는 그 규칙이 없었다.
        ///
        /// 그리고 화면 둘이 서로 다른 항로를 말하고 있었다 — 계약 목록은 바닥 항로를 읽어
        /// "예상 조우 4회"라고 적는데, 출항하면 직선이라 "3회"가 떴다. 같은 계약이다.
        ///
        /// <b>캐시가 없거나 낡으면 직선으로 되돌아간다.</b> 되돌아갈 수밖에 없다 —
        /// 런타임에 최저 우회를 탐색할 수는 없다. 대신 그 사실을
        /// <see cref="FloorRouteComplaint"/>에 남기고 오류로 알린다. 조용히 지나가면
        /// 지금 고치는 문제가 그대로 돌아온다.
        /// </summary>
        public void ApplyFloorRoute()
        {
            FloorRouteComplaint = null;

            if (route == null)
            {
                return;
            }

            route.ClearWaypoints();
            route.ClearStartOverride();
            route.Invalidate();

            if (baseline == null)
            {
                FloorRouteComplaint = "바닥 항로 캐시가 씬에 없다";
            }
            else if (route.origin == null || route.destination == null)
            {
                FloorRouteComplaint = "계약의 출발·도착이 비어 있다";
            }
            else
            {
                ContractBaseline.Entry floor =
                    baseline.Find(route.origin.portName, route.destination.portName);

                if (floor == null)
                {
                    FloorRouteComplaint =
                        $"{route.origin.portName}–{route.destination.portName} 가 캐시에 없다";
                }
                else if (!floor.IsStraight)
                {
                    // 반대 방향 계약이면 뒤집어 얹는다 — 담긴 순서 그대로면 지그재그가 된다 (Entry.WaypointsFrom).
                    route.SetWaypoints(floor.WaypointsFrom(route.origin.portName));
                }
            }

            if (FloorRouteComplaint != null)
            {
                Debug.LogError(
                    $"[계약] 바닥 항로를 못 세웠다 — {FloorRouteComplaint}. 직선으로 출항한다 / 실패 " +
                    "(직선은 네 쌍에서 육지를 가로지르고, 배는 육지를 막지 않는다. " +
                    "씬을 다시 구워야 한다)");
            }
        }

        /// <summary>한 스텝 진행한다. 재생 없이도 돌릴 수 있게 Update와 분리했다.</summary>
        public void Advance()
        {
            if (forcedReturnPort != null)
            {
                FinishForcedReturn();
                return;
            }

            if (summary == null || funds == null)
            {
                return;
            }

            if (ship != null && ship.IsAwaitingDeparture)
            {
                AdvancePort(resumedPort, null);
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

            AdvancePort(contract?.current?.destination, contract?.current);
        }

        private void AdvancePort(PortMarker port, Contract previous)
        {
            if (port == null || (panel != null && (panel.IsShowing || panel.IsRepairShowing || panel.IsRepaymentShowing))
                || (Application.isPlaying && ship.IsAwaitingDeparture && Repair.Helm == null))
            {
                return;
            }

            if (funds.HasPendingForcedRepair)
            {
                if (Repair.TryForcedRepair(out float charge))
                {
                    panel?.ShowForcedReturn(port.portName, true, charge);
                }

                return;
            }

            if (selectPanel == null)
            {
                return;
            }

            if (CanDepart && selectPanel.Chosen != null)
            {
                BeginNextContract();
                return;
            }

            if (CanDepart && !offeredRepayment && panel != null && funds.MaxRepayment > 0f)
            {
                offeredRepayment = true;
                selectPanel.Hide();
                panel.ShowRepayment(funds);
                return;
            }

            bool repairRequested = selectPanel.TakeRepairRequest();
            if ((!offeredPortRepair || repairRequested) && panel != null && Repair.CanOfferPortRepair)
            {
                offeredPortRepair = true;
                selectPanel.Hide();
                panel.ShowRepair(Repair);
                return;
            }

            offeredPortRepair = true;
            if (CanDepart && !selectPanel.IsShowing)
            {
                OpenPort(port, previous);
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
            if (selectPanel == null || contract == null || !CanDepart)
            {
                return;
            }

            if (ship != null && ship.IsAwaitingDeparture)
            {
                AdvancePort(resumedPort, null);
                return;
            }

            OpenPort(contract.current.destination, contract.current);
        }

        private void OpenPort(PortMarker port, Contract previous)
        {
            selectPanel.Repair = Repair;
            selectPanel.Show(port, previous, new System.Random(drawSeed + ContractNumber));
        }

        /// <summary>
        /// 아직 정산하지 않았으면 정산한다. 여러 번 불러도 한 번만 반영된다.
        ///
        /// 결과 패널이 뜨기 직전에도 불린다. 둘 다 Update에서 도는데 순서가 정해져 있지 않아,
        /// 패널이 먼저 돌면 정산 전 잔액을 그려 버린다 — 화면이 값보다 앞서면 안 된다.
        /// </summary>
        public void EnsureSettled()
        {
            if (IsSettled || forcedReturnPort != null || (ship != null && ship.IsAwaitingDeparture))
            {
                return;
            }

            IsSettled = true;
            funds.Settle(ledger != null ? ledger.Net : 0f);
            if (ship != null && ship.IsDocked)
            {
                funds.RecordDockedPort(route?.destination?.portName);
            }

            funds.SaveProgress();
        }

        /// <summary>다음 계약을 연다. 항로를 뒤집고 이번 판의 기록을 전부 지운다.</summary>
        public void BeginNextContract()
        {
            Contract picked = selectPanel != null ? selectPanel.Chosen : null;
            if (!CanDepart || forcedReturnPort != null || (ship != null && ship.IsAwaitingDeparture && picked == null))
            {
                return;
            }

            IsSettled = false;
            offeredPortRepair = false;
            offeredRepayment = false;
            resumedPort = null;
            ContractNumber++;

            // 새 계약은 항해 상태에서 시작해야 한다. 마지막 조우가 정박과 같은 프레임에 열리면
            // 계약이 전투 도중에 끝나고, 그대로 두면 배가 멈춘 채로 다음 판이 열린다.
            session?.AbortToSailing();

            // 계약이 주인이다. 고른 계약을 여기서 받고 항로가 그걸 받는다 —
            // 항로만 바꾸면 "계약은 Colombo행인데 배는 Singapore로 간다"가 생긴다.
            //
            // 화면에서 고른 것이 있으면 그것을 쓴다. 없으면 방향을 뒤집는다 —
            // 화면 없이 계약을 잇는 검증 하네스가 그 길로 돈다.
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
            ApplyFloorRoute();

            // 항로를 뒤집은 뒤에 배를 놓아야 한다. 출발 방향을 항로에서 읽기 때문이다.
            ship?.ResetToStart();
            summary?.ResetContract();
            scheduler?.ResetTriggers();
            stormTrigger?.ResetTrigger();
            panel?.ResetPanel();
            timeAccelerator?.SelectStep(0);
            funds?.SaveProgress();

            Debug.Log($"[계약] #{ContractNumber} 시작 — " +
                      $"{(contract != null ? contract.Label : "?")} / " +
                      $"소지금 {ContractLedger.FormatBalance(funds.Balance)}" +
                      $"{(funds.InDebt ? " (빚 상태)" : string.Empty)}");
        }
    }
}
