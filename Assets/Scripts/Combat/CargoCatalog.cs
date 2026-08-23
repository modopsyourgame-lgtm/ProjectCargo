using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 화물 한 종류. 계약이 이걸 하나 골라 들고, 이송비와 약탈 손실이 여기서 나온다.
    /// </summary>
    [Serializable]
    public class CargoType
    {
        public string name = "곡물";

        [Tooltip("약탈 1회당 손실")]
        public float raidLossPerEvent = 8000f;

        [Tooltip("이송비 배수. 거리 단가에 곱한다")]
        public float shippingMultiplier = 1f;
    }

    /// <summary>
    /// 실을 수 있는 화물들.
    ///
    /// 비싼 화물은 이송비가 높고 털렸을 때 손실도 크다. 그래서 "잘 막으면 비싼 화물이 이득,
    /// 못 막으면 싼 화물이 이득"이 되고, 답이 실력에 따라 갈린다 —
    /// 위험 구역 세 칸, 폭풍 두 표와 같은 눈금 위에 놓인다.
    ///
    /// 배수를 손실에 비례시키면 안 된다. 그러면 네 화물이 한 점에서 동시에 갈려
    /// 가운데 둘이 죽은 선택지가 된다. 비싼 쪽으로 갈수록 배수 증가폭을 줄여
    /// 갈림점을 어긋나게 놓아야 네 칸이 각각 자기 구간을 갖는다.
    ///
    /// 배수를 너무 키워도 안 된다. 손실 차이가 이송비 기준액에 비해 크기 때문에,
    /// 전자제품이 곡물의 1.88배를 넘으면 아무것도 안 막는 사람에게도 전자제품이 이득이 되어
    /// 싼 화물을 고를 이유가 통째로 사라진다.
    /// </summary>
    public class CargoCatalog : MonoBehaviour
    {
        [Tooltip("싼 것부터 비싼 것 순서. 빌더가 채운다")]
        public List<CargoType> cargoes = new List<CargoType>();

        public int Count => cargoes.Count;

        public CargoType Find(string cargoName)
        {
            foreach (CargoType cargo in cargoes)
            {
                if (cargo != null && cargo.name == cargoName)
                {
                    return cargo;
                }
            }

            return null;
        }

        /// <summary>가장 싼 화물. 빚일 때 제시할 저위험 계약이 여기서 시작한다.</summary>
        public CargoType Cheapest => cargoes.Count > 0 ? cargoes[0] : null;
    }
}
