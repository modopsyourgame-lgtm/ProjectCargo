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
        public string cargoName = "(미지정)";

        // 아래 두 값의 기본값은 "아직 채우지 않았다"는 뜻이다. 여기에 그럴듯한 수를 적어 두면
        // 계약을 채우는 걸 빠뜨렸을 때 화면이 멀쩡해 보이고, 균형만 조용히 어긋난다.
        // 배수 1은 곱해도 아무것도 안 하는 값이고, 손실 0은 약탈이 공짜로 보여 바로 이상하다.
        // 실제 값은 CargoCatalog에서 와 Set으로 들어온다.

        [Tooltip("이송비 배수. 전역 km당 단가에 곱한다")]
        public float shippingMultiplier = 1f;

        [Tooltip("약탈 1회당 손실")]
        public float raidLossPerEvent;
    }
}
