using System.Collections.Generic;
using System.Diagnostics;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 계약을 <b>배치에서</b> 셋 이어 돈다 — 정박 → 정산 → 결과 화면 → 닫기 → 항구 화면 → 고르기 → 다음 계약 → 출항 → 정박.
    ///
    /// ── 왜 이 검사가 따로 있는가 ─────────────────────────────────────
    ///
    /// 첫 계약은 늘 Singapore 출발이고, 배치 검사는 전부 첫 계약만 밟았다(SilentShapes ⑧ — 시험이 늘 같은 경우만 밟는다).
    /// 그래서 두 번째 계약에서만 드러나는 것 — 반대 방향 바닥 항로가 지그재그로 얹히던 것 — 을 2026-09-14 까지 아무 검사도
    /// 못 봤다. 두 번째 계약을 밟는 검사는 <see cref="ContractChainCheck"/> 하나였는데 창 전용이라(가상 키로 결과 화면을
    /// 닫는다) 배치에서는 건너뛰었고, 창에서도 아무도 안 돌리면 그대로 잠든다.
    ///
    /// 여기서는 키를 안 누른다. 흐름의 부품들은 전부 Update 와 갈라진 <c>Advance</c> 를 갖고 있다 — 배(ShipController),
    /// 집계(ContractSummary), 결과 화면(ContractResultPanel), 항구 화면(ContractSelectPanel), 흐름(ContractFlow), 조우
    /// (PirateEventScheduler). 그 여섯을 사람이 재생할 때와 같은 순서로 한 걸음씩 부른다. 결과 화면은 "아무 키"를 누른 것으로,
    /// 항구 화면은 줄을 클릭하고 "예"를 클릭한 것으로 민다 — 창 검사가 가상 키로 지나는 자리와 같은 판단 코드다.
    ///
    /// 조우는 열리는 즉시 접는다(전투 자체는 CombatSimulationCheck·ContractRuntimeCheck 몫이다). 폭풍은 안 건드린다.
    ///
    /// 두 계약째부터는 사람이 고른 줄이 어디로 가는지에 따라 쌍이 정해진다 — 그래서 무엇을 밟았는지를 값으로 남긴다.
    /// </summary>
    public static class ContractChainSimulationCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "연결시뮬";

        private const string ScenePath = "Assets/Scenes/Voyage.unity";
        private const float FixedStep = 1f / 60f;

        /// <summary>계약 하나에 허용하는 시뮬 시간. 8x 로 가장 긴 바닥 항로도 600초 안이다.</summary>
        private const float GuardSecondsPerContract = 4000f;

        /// <summary>이어 돌 계약 수. 셋이면 전환이 둘 — "두 번째"뿐 아니라 "그다음"도 밟는다.</summary>
        private const int Contracts = 3;

        /// <summary>
        /// 항구 화면에서 고를 줄. 첫 줄이면 "그냥 맨 위"와 구별되지 않아 둘째부터 고른다.
        /// 전환마다 다른 줄을 고른다 — 같은 줄만 고르면 이 검사도 늘 같은 경우만 밟는다.
        /// </summary>
        private static int RowFor(int contractNumber) => 1 + (contractNumber % (ContractBoard.SlotCount - 1));

        [MenuItem("Tools/Voyage/Run Contract Chain Simulation Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            var ship = Object.FindFirstObjectByType<ShipController>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();
            var flow = Object.FindFirstObjectByType<ContractFlow>();
            var summary = Object.FindFirstObjectByType<ContractSummary>();
            var panel = Object.FindFirstObjectByType<ContractResultPanel>();
            var port = Object.FindFirstObjectByType<ContractSelectPanel>();
            var funds = Object.FindFirstObjectByType<PlayerFunds>();
            var contract = Object.FindFirstObjectByType<ActiveContract>();
            var scheduler = Object.FindFirstObjectByType<PirateEventScheduler>();
            var session = Object.FindFirstObjectByType<CombatSession>();
            var accelerator = Object.FindFirstObjectByType<TimeAccelerator>();
            var land = Object.FindFirstObjectByType<LandMass>();
            var baseline = Object.FindFirstObjectByType<ContractBaseline>();

            Verdict.Say(Tag,
                "흐름의 부품이 전부 씬에 있다 — " +
                $"배 {ship != null} / 항로 {route != null} / 흐름 {flow != null} / 집계 {summary != null} / " +
                $"결과 화면 {panel != null} / 항구 화면 {port != null} / 소지금 {funds != null} / 계약 {contract != null} / " +
                $"조우 {scheduler != null} / 세션 {session != null} / 배속 {accelerator != null} / 육지 {land != null} / " +
                $"바닥 항로 {baseline != null}",
                ship != null && route != null && flow != null && summary != null && panel != null && port != null
                && funds != null && contract != null && scheduler != null && session != null && accelerator != null
                && land != null && baseline != null);

            if (ship == null || route == null || flow == null || summary == null || panel == null || port == null
                || funds == null || contract == null || scheduler == null || session == null || accelerator == null
                || land == null || baseline == null)
            {
                return;
            }

            // 흐름이 항구 화면을 모르면 결과를 닫자마자 항로를 뒤집는 옛길로 간다 — 그 길은 사람이 안 지난다.
            Verdict.Say(Tag,
                $"흐름에 항구 화면·바닥 항로·계약이 연결돼 있다 — 항구 {flow.selectPanel != null} / " +
                $"바닥 {flow.baseline != null} / 계약 {flow.contract != null}",
                flow.selectPanel != null && flow.baseline != null && flow.contract != null);

            bool originalInstant = session.instantTransitions;
            session.instantTransitions = true;

            var wall = Stopwatch.StartNew();
            var chain = new Chain(ship, route, flow, summary, panel, port, funds, contract, scheduler, session,
                                  accelerator, land, baseline);
            chain.Start();

            for (int number = 1; number <= Contracts; number++)
            {
                if (!chain.SailToDock(number))
                {
                    break;
                }

                chain.SettleAndDismiss(number);

                if (number == Contracts)
                {
                    break;
                }

                if (!chain.PickNext(number))
                {
                    break;
                }
            }

            chain.Finish(Contracts, wall.Elapsed.TotalSeconds);

            session.instantTransitions = originalInstant;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        /// <summary>계약 사슬 하나. 상태를 들고 한 단계씩 민다.</summary>
        private sealed class Chain
        {
            private readonly ShipController ship;
            private readonly VoyageRoute route;
            private readonly ContractFlow flow;
            private readonly ContractSummary summary;
            private readonly ContractResultPanel panel;
            private readonly ContractSelectPanel port;
            private readonly PlayerFunds funds;
            private readonly ActiveContract contract;
            private readonly PirateEventScheduler scheduler;
            private readonly CombatSession session;
            private readonly TimeAccelerator accelerator;
            private readonly LandMass land;
            private readonly ContractBaseline baseline;

            private float simSeconds;
            private int combatsClosed;
            private float netSum;

            // 정박 걸음에 집계·정산·결과 화면이 한꺼번에 일어난다(같은 Step 안에서 배 → 집계 → 화면 순서로 돈다).
            // 그래서 "정산 전" 값은 정박 전에 적어 둬야 한다.
            private float balanceBeforeDock;
            private int settledBeforeDock;
            private readonly List<string> legs = new List<string>();

            public Chain(ShipController ship, VoyageRoute route, ContractFlow flow, ContractSummary summary,
                         ContractResultPanel panel, ContractSelectPanel port, PlayerFunds funds,
                         ActiveContract contract, PirateEventScheduler scheduler, CombatSession session,
                         TimeAccelerator accelerator, LandMass land, ContractBaseline baseline)
            {
                this.ship = ship;
                this.route = route;
                this.flow = flow;
                this.summary = summary;
                this.panel = panel;
                this.port = port;
                this.funds = funds;
                this.contract = contract;
                this.scheduler = scheduler;
                this.session = session;
                this.accelerator = accelerator;
                this.land = land;
                this.baseline = baseline;
            }

            /// <summary>첫 계약을 사람이 재생을 눌렀을 때와 같은 자리에 세운다.</summary>
            public void Start()
            {
                funds.ResetFunds();
                contract.ApplyToRoute(route);
                flow.ApplyFloorRoute();
                ship.ResetToStart();
                summary.ResetContract();
                scheduler.ResetTriggers();
                panel.ResetPanel();
                port.ResetPanel();
                accelerator.SelectStep(0);

                Debug.Log($"[{Tag}] 시작 — 계약 #{flow.ContractNumber} {contract.Label} / " +
                          $"경유점 {route.waypoints.Count}개 / 항로 {route.Distance:F1} unit / " +
                          $"소지금 {ContractLedger.FormatBalance(funds.Balance)}");
            }

            /// <summary>한 걸음. 사람이 재생할 때 Update 들이 도는 것과 같은 부품을 같은 걸음으로 민다.</summary>
            private void Step(bool dismiss, int pickRow)
            {
                scheduler.Evaluate();
                if (session.Phase == VoyagePhase.Combat)
                {
                    combatsClosed++;
                    session.EndCombat("연결 검사 — 열리자마자 접는다");
                }

                ship.Advance(FixedStep);
                summary.Advance(FixedStep);
                panel.Advance(FixedStep, dismiss);

                if (port.IsShowing && pickRow >= 0)
                {
                    // 줄을 클릭하면 확인이 열리고, 확인에서 "예"를 클릭한다 — 창 검사가 가상 키로 지나는 자리와 같다.
                    if (!port.Confirming)
                    {
                        port.Advance(FixedStep, pickRow, ContractSelectPanel.NoButton, true, ContractSelectPanel.Nav.None);
                    }
                    else
                    {
                        port.Advance(FixedStep, ContractSelectPanel.NoRow, ContractSelectPanel.ButtonYes, true,
                                     ContractSelectPanel.Nav.None);
                    }
                }

                flow.Advance();
                simSeconds += FixedStep;
            }

            /// <summary>정박까지 민다. 결과 화면은 아직 안 닫고, 항구 화면도 안 건드린다.</summary>
            public bool SailToDock(int number)
            {
                string origin = route.origin.portName;
                string destination = route.destination.portName;
                float startedAt = simSeconds;
                float guard = 0f;
                int firedBefore = scheduler.FiredCount;
                balanceBeforeDock = funds.Balance;
                settledBeforeDock = funds.SettledContracts;

                // 첫 계약은 1x 로 출발한다(씬 기본이 그렇다). 이어지는 계약은 흐름이 1x 로 돌려놓는 것을 PickNext 가
                // 확인한 뒤 8x 로 올린다 — 사람이 배속을 올리는 것과 같다.
                while (!ship.IsDocked && guard < GuardSecondsPerContract)
                {
                    Step(dismiss: false, pickRow: -1);
                    guard += FixedStep;
                }

                Vector3 here = Flat(ship.transform.position);
                Vector3 there = Flat(route.destination.Position);
                float positionError = Vector3.Distance(here, there);
                float took = simSeconds - startedAt;
                legs.Add($"#{number} {origin}→{destination} {route.Distance:F0} unit / {took:F0}초 / 조우 {scheduler.FiredCount - firedBefore}회");

                Verdict.Say(Tag,
                    $"#{number} {origin}→{destination} 정박 — 정박 {ship.IsDocked} / 도착항까지 {positionError:F2} unit / " +
                    $"시뮬 {took:F0}초 / 조우 {scheduler.FiredCount - firedBefore}회 / " +
                    $"정박 뒤 세션 {session.Phase} · 배속 {accelerator.Multiplier:0.#}x (정박 사건이 1x 로 되돌린다)",
                    ship.IsDocked && positionError < ship.dockRadius,
                    "정박은 항로 위 진척으로 판단하므로 되밀림만큼 도착항에서 떨어질 수 있다 — 정박 반경 안이면 된다");

                return ship.IsDocked;
            }

            /// <summary>정산과 결과 화면. 사람이 "아무 키"를 누른 것으로 닫는다.</summary>
            public void SettleAndDismiss(int number)
            {
                // 보통은 정박 걸음에 이미 떠 있다. 아니면 몇 걸음 더 민다.
                float waited = 0f;
                while (!panel.IsShowing && waited < 5f)
                {
                    Step(dismiss: false, pickRow: -1);
                    waited += FixedStep;
                }

                float net = funds.LastNet;
                netSum += net;

                // 화면이 뜬 순간 정산이 끝나 있어야 한다 — Show 가 EnsureSettled 를 먼저 부른다. 여기서 보는 것은
                // "떠 있는 지금 정산 건수가 하나 늘어 있고 잔액이 이전 + 순수익인가"다.
                Verdict.Say(Tag,
                    $"#{number} 결과 화면이 뜨기 전에 정산이 끝난다 — 떴음 {panel.IsShowing} / 정산 {flow.IsSettled} / " +
                    $"정산 건수 {settledBeforeDock} → {funds.SettledContracts} / 이전 {ContractLedger.FormatBalance(funds.PreviousBalance)} / " +
                    $"순수익 {ContractLedger.FormatAmount(net)} → {ContractLedger.FormatBalance(funds.Balance)}",
                    panel.IsShowing && flow.IsSettled && funds.SettledContracts == settledBeforeDock + 1
                    && Mathf.Approximately(funds.PreviousBalance, balanceBeforeDock)
                    && Mathf.Abs(funds.Balance - (balanceBeforeDock + net)) < 1f);

                // 아무 키. 입력 지연(inputDelay) 뒤에 닫힌다.
                waited = 0f;
                while (panel.IsShowing && waited < 5f)
                {
                    Step(dismiss: true, pickRow: -1);
                    waited += FixedStep;
                }

                Verdict.Say(Tag,
                    $"#{number} 아무 키로 결과 화면이 닫힌다 — 떠 있음 {panel.IsShowing} / 닫힘 {panel.WasDismissed} / " +
                    $"{waited:F2}초 (입력 지연 {panel.inputDelay:F1}초)",
                    !panel.IsShowing && panel.WasDismissed && waited >= panel.inputDelay - FixedStep);
            }

            /// <summary>항구 화면에서 줄을 골라 다음 계약으로. 열린 뒤의 상태를 판정한다.</summary>
            public bool PickNext(int number)
            {
                string previousDestination = route.destination.portName;
                int numberBefore = flow.ContractNumber;
                int row = RowFor(number);

                // 결과를 닫으면 흐름이 항구 화면을 연다. 여기서는 아직 안 고른다 — 뜬 것을 먼저 본다.
                float waited = 0f;
                while (!port.IsShowing && waited < 5f)
                {
                    Step(dismiss: false, pickRow: -1);
                    waited += FixedStep;
                }

                int offerCount = port.Offers.Count;
                bool allFromHere = offerCount > 0;
                var destinations = new List<string>();
                foreach (ContractOffer offer in port.Offers)
                {
                    allFromHere &= offer.Contract.origin != null && offer.Contract.origin.portName == previousDestination;
                    destinations.Add($"{offer.Contract.destination.portName} 조우 {offer.ExpectedEvents}회");
                }

                Verdict.Say(Tag,
                    $"#{number + 1} 항구 화면이 정박한 항구에서 뜬다 — 떴음 {port.IsShowing} / 항구 {previousDestination} / " +
                    $"계약 {offerCount}개 [{string.Join(" · ", destinations)}] / 다음 계약은 아직 #{flow.ContractNumber}",
                    port.IsShowing && offerCount == ContractBoard.SlotCount && allFromHere
                    && flow.ContractNumber == numberBefore);

                if (!port.IsShowing || offerCount <= row)
                {
                    Verdict.Say(Tag, $"#{number + 1} 고를 줄이 있다 — {offerCount}개 중 {row}번째", false);
                    return false;
                }

                Contract wanted = port.Offers[row].Contract;
                int wantedEvents = port.Offers[row].ExpectedEvents;
                string wantedDestination = wanted.destination.portName;
                string wantedCargo = wanted.cargoName;

                // 줄 클릭 → 확인 → "예" 클릭 → 흐름이 다음 계약을 연다.
                waited = 0f;
                while (flow.ContractNumber == numberBefore && waited < 5f)
                {
                    Step(dismiss: false, pickRow: row);
                    waited += FixedStep;
                }

                Verdict.Say(Tag,
                    $"#{number + 1} 고른 계약이 다음 계약이 된다 — 계약 #{flow.ContractNumber} {contract.Label} / " +
                    $"고른 것 {row}번째 줄 {wantedDestination} · {wantedCargo} / 항로 {route.origin.portName}→{route.destination.portName}",
                    flow.ContractNumber == numberBefore + 1
                    && contract.current.destination.portName == wantedDestination
                    && contract.current.cargoName == wantedCargo
                    && route.origin.portName == previousDestination
                    && route.destination.portName == wantedDestination);

                // 바닥 항로가 <b>방향 맞게</b> 얹혔는가 — 첫 계약만 밟던 검사들이 못 본 자리다.
                ContractBaseline.Entry floor = baseline.Find(route.origin.portName, route.destination.portName);
                List<Vector3> expected = floor != null ? floor.WaypointsFrom(route.origin.portName) : null;
                bool sameShape = expected != null && expected.Count == route.waypoints.Count;
                for (int i = 0; sameShape && i < expected.Count; i++)
                {
                    sameShape &= Vector3.Distance(expected[i], route.waypoints[i]) < 0.01f;
                }

                float crossing = land.MeasureInside(route.Points);
                bool stored = floor != null && floor.origin == route.origin.portName;
                Verdict.Say(Tag,
                    $"#{number + 1} 바닥 항로가 방향 맞게 얹혔다 — 경유점 {route.waypoints.Count}개 " +
                    $"(캐시 {(floor != null ? floor.waypoints.Count : -1)}개, 담긴 방향 {(stored ? "그대로" : "반대")}) / " +
                    $"항행 {route.Distance:F1} unit (캐시 {(floor != null ? floor.routeKm : -1f):F1} km) / 육지 {crossing:F3} km / " +
                    $"불평 {(flow.FloorRouteComplaint ?? "없음")}",
                    floor != null && sameShape && crossing < 0.001f && flow.FloorRouteComplaint == null,
                    "담긴 순서 그대로 얹으면 반대 방향 계약이 지그재그가 된다 — 이 판정이 처음으로 실제 고른 계약에서 그것을 본다");

                Vector3 here = Flat(ship.transform.position);
                float fromStart = Vector3.Distance(here, Flat(route.StartPoint));
                Verdict.Say(Tag,
                    $"#{number + 1} 새 계약이 항해 상태로 시작한다 — 출발점까지 {fromStart:F2} unit / 진척 {ship.TraveledDistance:F2} / " +
                    $"정박 {ship.IsDocked} / 멈춤 {ship.IsPaused} / 세션 {session.Phase} / 집계 끝 {summary.IsFinished} " +
                    $"{summary.TotalSeconds:F0}초 / 결과 화면 {panel.IsShowing}·닫힘 {panel.WasDismissed} / 항구 화면 {port.IsShowing} / " +
                    $"배속 {accelerator.Multiplier:0.#}x / 조우 발동 {scheduler.FiredCount}",
                    fromStart < 1f && ship.TraveledDistance < 0.01f && !ship.IsDocked && !ship.IsPaused
                    && session.Phase == VoyagePhase.Sailing && !summary.IsFinished && summary.TotalSeconds < 0.01f
                    && !panel.IsShowing && !panel.WasDismissed && !port.IsShowing
                    && Mathf.Approximately(accelerator.Multiplier, 1f) && scheduler.FiredCount == 0);

                // 같은 계약을 두 화면이 다르게 말하지 않는가 — 계약 목록의 "예상 조우"와 출항한 항로의 계획.
                Verdict.Say(Tag,
                    $"#{number + 1} 계약 목록과 출항 항로의 예상 조우가 같다 — 목록 {wantedEvents}회 / 항로 {scheduler.PlannedEvents}회 / " +
                    $"캐시 {(floor != null ? floor.events : -1)}회",
                    wantedEvents == scheduler.PlannedEvents && (floor == null || floor.events == wantedEvents));

                Verdict.Say(Tag,
                    $"#{number + 1} 소지금이 이어진다 — {ContractLedger.FormatBalance(funds.Balance)} " +
                    $"(시작 {ContractLedger.FormatBalance(funds.startingFunds)} + 순수익 합 {ContractLedger.FormatAmount(netSum)})",
                    Mathf.Abs(funds.Balance - (funds.startingFunds + netSum)) < 1f);

                // 이제 사람이 배속을 올린 것처럼 8x 로. 이어지는 정박까지의 시간은 이 배속으로 잰다.
                accelerator.SelectStep(3);
                return flow.ContractNumber == numberBefore + 1;
            }

            public void Finish(int wanted, double wallSeconds)
            {
                Verdict.Say(Tag,
                    $"계약 {wanted}개를 이어 돌았다 — 정산 {funds.SettledContracts}회 / 계약 번호 #{flow.ContractNumber} / " +
                    $"접은 조우 {combatsClosed}회 / 시뮬 {simSeconds:F0}초 / 벽시계 {wallSeconds:F1}초 / " +
                    $"[{string.Join(" | ", legs)}]",
                    funds.SettledContracts == wanted && flow.ContractNumber == wanted);
            }

            private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
        }
    }
}
