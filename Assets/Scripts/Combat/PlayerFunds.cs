using System;
using System.IO;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 소지금. 계약이 끝날 때마다 순수익이 여기 쌓인다.
    ///
    /// 계약 한 판의 순수익만으로는 잘했는지 못했는지가 그 판 안에서 끝난다.
    /// 판을 이어야 "지난 계약을 망쳐서 이번엔 무리할 수 없다"가 생기고,
    /// 그때부터 항로를 그리는 선택에 무게가 붙는다.
    ///
    /// 게임 오버는 없다. 끝이 없는 진행형이라 막다른 길도 없어야 한다 —
    /// 소지금이 0 아래로 내려가면 빚 상태가 되고, 그동안에는 안전한 일감만 남는다.
    /// 플레이어를 멈춰 세우는 게 아니라 스스로 회복할 길을 남기는 쪽이다.
    /// 실제 제한(저위험 계약만 제시)은 계약 목록이 생기는 5-2에서 붙는다.
    /// </summary>
    public class PlayerFunds : MonoBehaviour
    {
        [Tooltip("시작 자금. 계약 하나 순수익이 무개입 $12,306 / 완벽 방어 $60,052이라 그 중간쯤이다")]
        public float startingFunds = 50000f;

        /// <summary>지금 소지금.</summary>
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

        private PlayerProgress progress = new PlayerProgress();
        private string savePath;
        private bool startNewGame;

        /// <summary>
        /// 빚 상태인지. 소지금이 0 아래로 내려간 것.
        ///
        /// 여기서는 값과 표시만 든다. 이 값이 무엇을 막을지는 5-2의 몫이다 —
        /// 지금 계약이 하나뿐이라 "저위험 계약만 제시"를 만들 수가 없다.
        /// </summary>
        public bool InDebt => Balance < 0f;

        /// <summary>빚의 크기. 빚이 아니면 0.</summary>
        public float Debt => Mathf.Max(0f, -Balance);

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

        internal void BindHull(CombatShipController helm)
        {
            helm.BindProgress(progress);
            if (startNewGame)
            {
                startNewGame = false;
                SaveProgress();
            }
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
            progress.balance = startingFunds;
            PreviousBalance = startingFunds;
            LastNet = 0f;
            progress.settledContracts = 0;
            progress.debtRepairUses = 0;
            progress.emergencyRepairUses = 0;
            progress.lastDockedPort = null;
        }

        internal bool TryRepairHull(CombatShipController helm, float amount, float cost, bool emergency)
        {
            if (!helm.UsesProgress(progress) || !float.IsFinite(cost) || cost <= 0f || cost > Balance)
            {
                return false;
            }

            progress.balance -= cost;
            progress.hullIntegrity = Mathf.Min(helm.maxHullIntegrity, progress.hullIntegrity + amount);
            if (emergency)
            {
                progress.emergencyRepairUses++;
            }

            SaveProgress();
            return true;
        }

        /// <summary>계약 하나를 정산한다. 적자면 그만큼 깎인다.</summary>
        public void Settle(float net)
        {
            PreviousBalance = Balance;
            LastNet = net;
            progress.balance += net;
            progress.settledContracts++;

            Debug.Log($"[소지금] 계약 #{SettledContracts} 정산 — " +
                      $"이전 {ContractLedger.FormatBalance(PreviousBalance)} / " +
                      $"순수익 {ContractLedger.FormatAmount(net)} → " +
                      $"{ContractLedger.FormatBalance(Balance)}" +
                      $"{(InDebt ? $" / 빚 {ContractLedger.FormatBalance(Debt)}" : string.Empty)}");
        }
    }
}
