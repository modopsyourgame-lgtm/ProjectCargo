using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 화물 네 종류가 각각 자기 실력 구간을 갖는지 잰다.
    ///
    /// 같은 항로·같은 조우라면 화물이 바꾸는 것은 이송비와 약탈 손실뿐이다.
    /// 그래서 두 화물의 우열은 약탈 횟수 하나로 갈린다 —
    ///   갈림 횟수 = 이송 기준액 x (배수 차) / (손실 차)
    ///
    /// 이 값이 화물마다 어긋나 있어야 네 칸이 생긴다. 배수를 손실에 비례시키면
    /// 전부 같은 점에서 갈려 가운데 둘이 죽은 선택지가 된다.
    /// 반대로 배수가 너무 크면 갈림 횟수가 무개입 약탈보다 커져,
    /// 아무것도 안 막는 사람에게도 비싼 화물이 이득이 되고 선택 자체가 사라진다.
    ///
    /// 실력 환산의 기준선(무개입 계약당 약탈 3.3회)은 ContractCheck 실측값이다.
    /// 여기서 다시 재지 않고 축만 빌려 쓴다 — 재는 값은 갈림 구조이지 약탈 횟수가 아니다.
    /// </summary>
    public static class CargoCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "화물검증";

        private const string VoyageScenePath = "Assets/Scenes/Voyage.unity";

        /// <summary>무개입일 때 계약 한 판의 약탈 횟수. ContractCheck 3판 평균 실측.</summary>
        private const float BaselineRaids = 3.3f;

        private static int failures;

        [MenuItem("Tools/Voyage/Run Cargo Check")]
        public static void Run()
        {
            failures = 0;
            EditorSceneManager.OpenScene(VoyageScenePath, OpenSceneMode.Single);

            var catalog = Object.FindFirstObjectByType<CargoCatalog>();
            var ledger = Object.FindFirstObjectByType<ContractLedger>();
            var route = Object.FindFirstObjectByType<VoyageRoute>();

            if (catalog == null || ledger == null || route == null)
            {
                Debug.LogError($"[화물검증] 컴포넌트 누락 — 화물 {catalog != null} / " +
                               $"수지 {ledger != null} / 항로 {route != null}");
                return;
            }

            float baseShipping = route.ContractDistance * ledger.shippingPerKm;

            Debug.Log($"[화물검증] 기준 — 계약 {route.ContractDistance:F0} km / " +
                      $"이송 기준액 {ContractLedger.FormatAmount(baseShipping)} / " +
                      $"무개입 약탈 {BaselineRaids:0.#}회");

            foreach (CargoType cargo in catalog.cargoes)
            {
                Debug.Log($"[화물검증]   {cargo.name} — 배수 {cargo.shippingMultiplier:0.00} " +
                          $"(이송 {ContractLedger.FormatAmount(baseShipping * cargo.shippingMultiplier)}) / " +
                          $"약탈 1회당 {ContractLedger.FormatAmount(-cargo.raidLossPerEvent)}");
            }

            CheckOrder(catalog);
            CheckCrossovers(catalog, baseShipping);
            CheckBands(catalog, baseShipping);

            Debug.Log($"[화물검증] 끝 — 실패 {failures}건");
        }

        /// <summary>싼 것부터 비싼 것 순서로 늘어서 있어야 뒤의 계산이 뜻을 갖는다.</summary>
        private static void CheckOrder(CargoCatalog catalog)
        {
            bool ordered = true;
            for (int i = 1; i < catalog.Count; i++)
            {
                if (catalog.cargoes[i].raidLossPerEvent <= catalog.cargoes[i - 1].raidLossPerEvent
                    || catalog.cargoes[i].shippingMultiplier <= catalog.cargoes[i - 1].shippingMultiplier)
                {
                    ordered = false;
                }
            }

            Report($"손실과 배수가 같은 방향으로 늘어선다 — 화물 {catalog.Count}종", ordered);
        }

        /// <summary>
        /// 이웃한 두 화물이 갈리는 약탈 횟수. 비싼 쪽으로 갈수록 작아져야 한다.
        /// 같으면 한 점에서 전부 갈려 가운데가 죽고, 커지면 순서가 뒤집힌다.
        /// </summary>
        private static void CheckCrossovers(CargoCatalog catalog, float baseShipping)
        {
            bool descending = true;
            float previous = float.PositiveInfinity;

            for (int i = 1; i < catalog.Count; i++)
            {
                CargoType cheap = catalog.cargoes[i - 1];
                CargoType rich = catalog.cargoes[i];

                float crossover = Crossover(cheap, rich, baseShipping);
                float skill = 1f - crossover / BaselineRaids;

                Debug.Log($"[화물검증] 갈림 — {cheap.name} → {rich.name}: " +
                          $"약탈 {crossover:0.00}회 (실력 {skill * 100f:F0}%)");

                if (crossover >= previous)
                {
                    descending = false;
                }

                previous = crossover;
            }

            Report("갈림점이 비싼 쪽으로 갈수록 앞당겨진다 (같으면 가운데가 죽는다)", descending);

            // 가장 싼 쌍의 갈림이 무개입보다 뒤에 있어야 싼 화물에게도 구간이 생긴다.
            float first = Crossover(catalog.cargoes[0], catalog.cargoes[1], baseShipping);
            Report($"무개입에서는 싼 화물이 낫다 — 첫 갈림 {first:0.00}회 < 무개입 {BaselineRaids:0.#}회",
                   first < BaselineRaids);
        }

        private static float Crossover(CargoType cheap, CargoType rich, float baseShipping)
        {
            float lossGap = rich.raidLossPerEvent - cheap.raidLossPerEvent;
            if (lossGap <= 0f)
            {
                return float.PositiveInfinity;
            }

            return baseShipping * (rich.shippingMultiplier - cheap.shippingMultiplier) / lossGap;
        }

        /// <summary>실력 0~100%를 훑어 어느 화물이 최선인지. 넷 다 자기 칸을 가져야 한다.</summary>
        private static void CheckBands(CargoCatalog catalog, float baseShipping)
        {
            var owner = new string[11];

            for (int i = 0; i <= 10; i++)
            {
                float skill = i / 10f;
                float raids = BaselineRaids * (1f - skill);

                CargoType best = null;
                float bestNet = float.NegativeInfinity;

                foreach (CargoType cargo in catalog.cargoes)
                {
                    // 운항비는 화물과 무관하므로 뺀다. 남는 것이 순위를 정한다.
                    float net = baseShipping * cargo.shippingMultiplier - raids * cargo.raidLossPerEvent;
                    if (net > bestNet)
                    {
                        bestNet = net;
                        best = cargo;
                    }
                }

                owner[i] = best.name;

                Debug.Log($"[화물검증]   실력 {skill * 100f:F0}% (약탈 {raids:0.00}회) — " +
                          $"{string.Join(" / ", Nets(catalog, baseShipping, raids))} → {best.name}");
            }

            int kinds = 0;
            foreach (CargoType cargo in catalog.cargoes)
            {
                bool owns = false;
                for (int i = 0; i <= 10; i++)
                {
                    if (owner[i] == cargo.name) { owns = true; }
                }

                if (owns)
                {
                    kinds++;
                }
                else
                {
                    Debug.Log($"[화물검증] 구간 없음 — {cargo.name}은 어느 실력에서도 최선이 아니다");
                }
            }

            Debug.Log($"[화물검증] 구간 — {string.Join(" · ", owner)}");
            Report($"네 화물이 각각 자기 구간을 갖는다 — {kinds}/{catalog.Count}종",
                   kinds == catalog.Count);
        }

        private static string[] Nets(CargoCatalog catalog, float baseShipping, float raids)
        {
            var text = new string[catalog.Count];
            for (int i = 0; i < catalog.Count; i++)
            {
                CargoType cargo = catalog.cargoes[i];
                float net = baseShipping * cargo.shippingMultiplier - raids * cargo.raidLossPerEvent;
                text[i] = $"{cargo.name} {ContractLedger.FormatAmount(net)}";
            }

            return text;
        }

        private static void Report(string message, bool passed)
        {
            if (!passed)
            {
                failures++;
            }

            Verdict.Say(Tag, message, passed);
        }
    }
}
