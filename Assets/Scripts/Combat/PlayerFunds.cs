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
        public float Balance { get; private set; }

        /// <summary>직전 정산 전의 소지금. 결과 화면이 "이전 → 새"를 보여줄 때 쓴다.</summary>
        public float PreviousBalance { get; private set; }

        /// <summary>직전 정산에서 반영한 순수익.</summary>
        public float LastNet { get; private set; }

        /// <summary>지금까지 정산한 계약 수.</summary>
        public int SettledContracts { get; private set; }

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
        }

        /// <summary>시작 자금으로 되돌린다.</summary>
        public void ResetFunds()
        {
            Balance = startingFunds;
            PreviousBalance = startingFunds;
            LastNet = 0f;
            SettledContracts = 0;
        }

        /// <summary>계약 하나를 정산한다. 적자면 그만큼 깎인다.</summary>
        public void Settle(float net)
        {
            PreviousBalance = Balance;
            LastNet = net;
            Balance += net;
            SettledContracts++;

            Debug.Log($"[소지금] 계약 #{SettledContracts} 정산 — " +
                      $"이전 {ContractLedger.FormatBalance(PreviousBalance)} / " +
                      $"순수익 {ContractLedger.FormatAmount(net)} → " +
                      $"{ContractLedger.FormatBalance(Balance)}" +
                      $"{(InDebt ? $" / 빚 {ContractLedger.FormatBalance(Debt)}" : string.Empty)}");
        }
    }
}
