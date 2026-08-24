using System;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 계약 하나. 어디서 어디로 무엇을 옮기고, 그 대가와 위험이 얼마인가.
    ///
    /// 계약이 정하는 것과 세상이 정하는 것을 섞지 않는다.
    ///   계약 — 출발항 · 도착항 · 화물 종류 · 이송비 배수 · 약탈 1회 손실 (이 다섯 개가 전부다)
    ///   전역 — km당 이송·연료·인건 단가, 손상 1당 수리비 (ContractLedger가 든다)
    /// 섞으면 계약마다 달라질 값과 아닌 값이 뒤엉켜, 하나를 고칠 때 어디를 봐야 할지 알 수 없게 된다.
    ///
    /// 배수와 손실을 이름으로만 두고 매번 CargoCatalog에서 찾게 하지 않는다. 계약은 맺는 순간
    /// 조건이 확정되는 것이라 값을 그때 베껴 든다 — 나중에 화물표를 손봐도 이미 맺은 계약의
    /// 조건이 뒤에서 바뀌지 않는다. 화물표는 계약을 만들 때 값을 대는 곳이다.
    /// </summary>
    [Serializable]
    public class Contract
    {
        public PortMarker origin;
        public PortMarker destination;

        [Tooltip("화물 종류. 이름은 표시용이고, 돈은 아래 두 값이 정한다")]
        public string cargoName = "곡물";

        [Tooltip("이송비 배수. 전역 km당 단가에 곱한다")]
        public float shippingMultiplier = 1f;

        [Tooltip("약탈 1회당 손실")]
        public float raidLossPerEvent = 18000f;
    }
}
