using System;
using System.IO;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>지출 가능한 소지금, 빚, 계약을 넘어 유지되는 항해 날짜를 관리한다.</summary>
    public class PlayerFunds : MonoBehaviour
    {
        [Tooltip("시작 자금. 계약 하나 순수익이 무개입 $12,306 / 완벽 방어 $60,052이라 그 중간쯤이다")]
        public float startingFunds = 50000f;

        [Header("파산과 월별 이자")]
        [Min(0f)] public float monthlyInterestRate = 0.10f;
        [Min(0f)] public float voyageSecondsPerGameDay = 120f;
        [Min(0)] public int debtRepairWindowContracts = 2;
        [Min(0)] public int debtRepairsPerWindow = 1;

        internal static readonly int LastCalendarDay = (int)(DateTime.MaxValue.Ticks / TimeSpan.TicksPerDay);

        /// <summary>지출 가능한 소지금.</summary>
        public float Balance => progress.balance;

        /// <summary>직전 정산 전의 소지금. 결과 화면이 "이전 → 새"를 보여줄 때 쓴다.</summary>
        public float PreviousBalance { get; private set; }

        /// <summary>직전 정산에서 반영한 순수익.</summary>
        public float LastNet { get; private set; }

        /// <summary>지금까지 정산한 계약 수.</summary>
        public int SettledContracts => progress.settledContracts;

        public int DebtRepairUses => progress.debtRepairUses;
        public int EmergencyRepairUses => progress.emergencyRepairUses;

        internal string LastDockedPort => progress.lastDockedPort;
        internal bool HasZeroHull => progress.hullIntegrity == 0f;
        internal bool HasPendingForcedRepair => progress.forcedRepair != ForcedRepairState.None;

        private PlayerProgress progress = new PlayerProgress();
        private string savePath;
        private bool startNewGame;

        public bool InDebt => Debt > 0f;
        public float Debt => progress.debt;
        public float MaxRepayment => Mathf.Min(Balance, Debt);
        public DateTime GameDate => DateTime.MinValue.AddDays(Math.Floor(progress.calendarDays));

        internal bool CanRepairOnCredit => InDebt && debtRepairWindowContracts > 0
                                             && progress.debtRepairUses < debtRepairsPerWindow;

        private void Awake()
        {
            ResetFunds();

            // 에디터 재생 검증과 배치 검사는 실제 게임의 저장을 읽거나 바꾸지 않는다.
            if (Application.isEditor)
            {
                return;
            }

            savePath = PlayerSave.PathFor(Application.persistentDataPath);
            startNewGame = Array.IndexOf(Environment.GetCommandLineArgs(), PlayerSave.NewGameArgument) >= 0;
            if (startNewGame)
            {
                return;
            }

            try
            {
                progress = PlayerSave.Load(savePath);
                PreviousBalance = Balance;
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                                               || exception is InvalidDataException || exception is ArgumentException)
            {
                // 읽지 못한 파일은 명시적인 새 게임 전까지 보존한다.
                Debug.LogWarning($"[저장] 플레이어 저장을 읽을 수 없다: {exception.Message}");
                savePath = null;
            }
        }

        internal void BindHull(CombatShipController helm, Action onHullDepleted)
        {
            helm.BindProgress(progress, onHullDepleted);
            if (startNewGame)
            {
                startNewGame = false;
                SaveProgress();
            }
        }

        internal void RecordForcedReturn(string portName)
        {
            progress.forcedRepair = ForcedRepairState.Due;
            RecordDockedPort(portName);
            SaveProgress();
        }

        internal bool TryCompleteForcedRepair(CombatShipController helm, float hull, float fee, out float charge)
        {
            charge = 0f;
            if (!HasPendingForcedRepair || !HasZeroHull || !helm.UsesProgress(progress)
                || !float.IsFinite(hull) || hull <= 0f || hull >= helm.maxHullIntegrity
                || !float.IsFinite(fee) || fee <= 0f)
            {
                return false;
            }

            float amount = progress.forcedRepair == ForcedRepairState.Due ? fee : 0f;
            float debt = Debt + amount;
            if (!float.IsFinite(debt) || (amount > 0f && debt <= Debt))
            {
                return false;
            }

            progress.debt = debt;
            progress.hullIntegrity = hull;
            progress.forcedRepair = ForcedRepairState.None;
            charge = amount;
            SaveProgress();
            return true;
        }

        internal void RecordDockedPort(string portName)
        {
            if (!string.IsNullOrEmpty(portName))
            {
                progress.lastDockedPort = portName;
                progress.emergencyRepairUses = 0;
            }
        }

        internal void SaveProgress()
        {
            if (savePath == null || progress.hullIntegrity < 0f)
            {
                return;
            }

            try
            {
                PlayerSave.Write(savePath, progress);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogWarning($"[저장] 플레이어 저장을 쓸 수 없다: {exception.Message}");
            }
        }

        private void OnApplicationQuit() => SaveProgress();

        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                SaveProgress();
            }
        }

        /// <summary>검증과 새 게임 초기화에서 소지금 기록을 시작값으로 되돌린다.</summary>
        public void ResetFunds()
        {
            progress.balance = Mathf.Max(0f, startingFunds);
            progress.debt = 0f;
            progress.calendarDays = 0d;
            progress.forcedRepair = ForcedRepairState.None;
            PreviousBalance = Balance;
            LastNet = 0f;
            progress.settledContracts = 0;
            progress.debtRepairUses = 0;
            progress.emergencyRepairUses = 0;
            progress.lastDockedPort = null;
        }

        internal bool TryRepairHull(CombatShipController helm, float amount, float cost, bool emergency, bool onCredit)
        {
            if (HasPendingForcedRepair || !helm.UsesProgress(progress) || !float.IsFinite(cost) || cost <= 0f
                || !float.IsFinite(amount) || amount <= 0f)
            {
                return false;
            }

            float repairedHull = Mathf.Min(helm.maxHullIntegrity, progress.hullIntegrity + amount);
            if (repairedHull <= progress.hullIntegrity)
            {
                return false;
            }

            if (onCredit)
            {
                float newDebt = Debt + cost;
                if (emergency || !CanRepairOnCredit || !float.IsFinite(newDebt) || newDebt <= Debt)
                {
                    return false;
                }

                progress.debt = newDebt;
                progress.debtRepairUses++;
            }
            else
            {
                if (cost > Balance)
                {
                    return false;
                }

                progress.balance -= cost;
                if (emergency)
                {
                    progress.emergencyRepairUses++;
                }
            }

            progress.hullIntegrity = repairedHull;
            SaveProgress();
            return true;
        }

        public bool TryRepayDebt(float amount)
        {
            if (!float.IsFinite(amount) || amount <= 0f || amount > MaxRepayment
                || Debt - amount >= Debt)
            {
                return false;
            }

            progress.balance -= amount;
            progress.debt -= amount;
            SaveProgress();
            return true;
        }

        public void AdvanceCalendar(float voyageSeconds)
        {
            if (!float.IsFinite(voyageSeconds) || voyageSeconds <= 0f
                || !float.IsFinite(voyageSecondsPerGameDay) || voyageSecondsPerGameDay <= 0f)
            {
                return;
            }

            DateTime previous = GameDate;
            progress.calendarDays = Math.Min(LastCalendarDay,
                progress.calendarDays + (double)voyageSeconds / voyageSecondsPerGameDay);
            DateTime current = GameDate;
            int elapsedMonths = (current.Year - previous.Year) * 12 + current.Month - previous.Month;
            if (elapsedMonths == 0)
            {
                return;
            }

            if (InDebt && float.IsFinite(monthlyInterestRate) && monthlyInterestRate > 0f)
            {
                double compounded = Debt * Math.Pow(1d + monthlyInterestRate, elapsedMonths);
                progress.debt = (float)Math.Min(float.MaxValue, compounded);
            }

            SaveProgress();
        }

        /// <summary>계약 하나를 정산한다. 적자가 소지금을 넘으면 부족분을 빚에 더한다.</summary>
        public void Settle(float net)
        {
            PreviousBalance = Balance;
            LastNet = net;
            float resultingBalance = Balance + net;
            progress.balance = Mathf.Max(0f, resultingBalance);
            if (resultingBalance < 0f)
            {
                progress.debt += -resultingBalance;
            }

            progress.settledContracts++;
            if (debtRepairWindowContracts > 0 && SettledContracts % debtRepairWindowContracts == 0)
            {
                progress.debtRepairUses = 0;
            }

            Debug.Log($"[소지금] 계약 #{SettledContracts} 정산 — " +
                      $"이전 {ContractLedger.FormatBalance(PreviousBalance)} / " +
                      $"순수익 {ContractLedger.FormatAmount(net)} → " +
                      $"{ContractLedger.FormatBalance(Balance)}" +
                      $"{(InDebt ? $" / 빚 {ContractLedger.FormatBalance(Debt)}" : string.Empty)}");
        }
    }
}
