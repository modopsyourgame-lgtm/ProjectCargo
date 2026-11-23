using System.Collections.Generic;
using ProjectCargo.Voyage;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 계약 한 판(출항 → 이벤트 → 정박)의 시간과 결과를 모은다.
    ///
    /// 이 값들은 눈으로 잴 수 없다. 특히 "실시간 구간과 가속 구간의 비율"은
    /// 10분 예산이 실제로 나오는지를 가르는 숫자인데 화면 어디에도 나오지 않는다.
    /// 그래서 매 프레임 어느 구간에 있었는지를 실시간 기준으로 나눠 담는다.
    /// </summary>
    public class ContractSummary : MonoBehaviour
    {
        public ShipController ship;
        public TimeAccelerator timeAccelerator;
        public CombatSession combatSession;

        [Tooltip("선체를 들고 있는 조타. 손상을 여기서 읽는다")]
        [ProjectCargo.RuntimeBound("바다 무대가 다른 씬이라 SeaStageLoader.Bind가 채운다")]
        public CombatShipController helm;

        /// <summary>전투 한 번의 결말.</summary>
        public class CombatRecord
        {
            public int Index;
            public float Seconds;
            public int Raided;
            public int Destroyed;
            public int Suppressed;
            public int GaveUp;
            public int Fled;
            public string Outcome;
            public string SectorOrder;

            /// <summary>그 전투에서 깎인 선체 내구도. 수리비의 근거가 된다.</summary>
            public float HullDamage;
        }

        private readonly List<CombatRecord> combats = new List<CombatRecord>();

        /// <summary>이번 계약의 전투 기록.</summary>
        public IReadOnlyList<CombatRecord> Combats => combats;

        /// <summary>출항부터 정박까지의 실시간 (초). 전투 시간을 포함한다.</summary>
        public float TotalSeconds { get; private set; }

        /// <summary>전투에 쓴 실시간 (초). 전환 페이드도 여기 들어간다.</summary>
        public float CombatSeconds { get; private set; }

        /// <summary>항해에 쓴 실시간 (초).</summary>
        public float SailingSeconds { get; private set; }

        /// <summary>항해 중 1x로 흐른 실시간 (초).</summary>
        public float RealtimeSailingSeconds { get; private set; }

        /// <summary>항해 중 2x 이상으로 흐른 실시간 (초).</summary>
        public float AcceleratedSailingSeconds { get; private set; }

        /// <summary>이번 계약에서 약탈당한 총 횟수.</summary>
        public int TotalRaided { get; private set; }

        /// <summary>이번 계약의 누적 선체 손상. 전투와 폭풍이 함께 쌓인다.</summary>
        public float TotalHullDamage { get; private set; }

        /// <summary>전투 밖에서 입은 손상. 지금은 폭풍이 유일하다.</summary>
        public float StormHullDamage { get; private set; }

        /// <summary>
        /// 이번 계약에서 화물을 투기한 횟수 — 폭풍을 탈출로 지난 횟수다. 폭풍 하나가 끝날 때 한 번씩만 센다.
        /// 장부(ContractLedger.Jettison)가 이 횟수에 폭풍당 투기 비용을 곱한다.
        /// </summary>
        public int JettisonCount { get; private set; }

        /// <summary>
        /// 폭풍을 탈출로 지났다고 정산한다. CombatSession.EndCombat 이 폭풍 하나가 끝날 때 한 번 부른다 —
        /// 탈출인지는 StormRun.Finish 가 끝난 뒤 가려 놓았고, 여기서는 세기만 한다.
        /// </summary>
        public void RecordJettison()
        {
            JettisonCount++;
        }

        public bool IsFinished { get; private set; }

        private CombatRecord pending;
        private float combatClock;

        // 직전에 본 선체 값. 여기서 줄어든 만큼을 손상으로 센다.
        private float lastHullIntegrity = -1f;

        private void Start()
        {
            ResetContract();
        }

        private void Update()
        {
            Advance(Time.deltaTime);
        }

        public void ResetContract()
        {
            combats.Clear();
            TotalSeconds = 0f;
            CombatSeconds = 0f;
            SailingSeconds = 0f;
            RealtimeSailingSeconds = 0f;
            AcceleratedSailingSeconds = 0f;
            TotalRaided = 0;
            TotalHullDamage = 0f;
            StormHullDamage = 0f;
            JettisonCount = 0;
            IsFinished = false;
            pending = null;
            combatClock = 0f;

            lastHullIntegrity = helm != null ? helm.HullIntegrity : -1f;
        }

        internal void BindHelm(CombatShipController controller)
        {
            helm = controller;
            lastHullIntegrity = helm != null ? helm.HullIntegrity : -1f;
        }

        /// <summary>
        /// 선체가 줄어든 만큼을 센다.
        ///
        /// 전투가 끝날 때 "최대 − 현재"로 재던 방식은 선체가 전투마다 새것으로 돌아간다는
        /// 전제 위에 있었다. 계약 단위 자원이 되면 그 식은 이전 전투의 손상까지 다시 세어 버린다.
        /// 줄어든 순간을 그때그때 더하면 전투든 폭풍이든 같은 방식으로 잡힌다.
        /// </summary>
        private void TrackHullDamage()
        {
            if (helm == null)
            {
                return;
            }

            if (lastHullIntegrity < 0f)
            {
                lastHullIntegrity = helm.HullIntegrity;
                return;
            }

            float lost = lastHullIntegrity - helm.HullIntegrity;
            lastHullIntegrity = helm.HullIntegrity;

            if (lost <= 0f)
            {
                return;
            }

            TotalHullDamage += lost;

            if (pending != null)
            {
                pending.HullDamage += lost;
            }
            else
            {
                StormHullDamage += lost;
            }
        }

        /// <summary>한 스텝 진행한다. 재생 없이 계약 한 판을 돌릴 수 있게 Update와 분리했다.</summary>
        public void Advance(float deltaTime)
        {
            if (IsFinished || ship == null || ship.IsAwaitingDeparture)
            {
                return;
            }

            // 정박한 프레임은 이동도 전투도 아니다. 여기서 더하면 전투가 한 스텝만큼 부풀려진다.
            if (ship.IsDocked)
            {
                Finish();
                return;
            }

            TotalSeconds += deltaTime;
            TrackHullDamage();

            // 항해가 멈춰 있으면 전투 구간이다. 페이드 중에도 멈춰 있으므로 전환 시간이 함께 잡힌다.
            bool sailing = !ship.IsPaused;

            if (sailing)
            {
                SailingSeconds += deltaTime;

                float multiplier = timeAccelerator != null ? timeAccelerator.Multiplier : 1f;
                if (multiplier > 1f) { AcceleratedSailingSeconds += deltaTime; }
                else { RealtimeSailingSeconds += deltaTime; }
            }
            else
            {
                CombatSeconds += deltaTime;
                combatClock += deltaTime;
            }
        }

        /// <summary>전투가 시작됐다.</summary>
        public void BeginCombatRecord()
        {
            combatClock = 0f;
            pending = new CombatRecord { Index = combats.Count + 1 };
        }

        /// <summary>
        /// 전투가 끝났다. 판정과 편대는 전투 씬이 내려가면 사라지므로
        /// 언로드 전에 읽어 여기로 옮겨 담는다.
        /// </summary>
        public void EndCombatRecord(CombatResolution resolution, PirateSquad squad)
        {
            pending ??= new CombatRecord { Index = combats.Count + 1 };
            pending.Seconds = combatClock;

            if (resolution != null)
            {
                pending.Raided = resolution.RaidedCount;
                pending.Destroyed = resolution.DestroyedCount;
                pending.Suppressed = resolution.SuppressedCount;
                pending.GaveUp = resolution.GaveUpCount;
                pending.Fled = resolution.FledCount;
                pending.Outcome = resolution.Outcome;
            }

            if (squad != null && squad.SectorOrder.Count >= 3)
            {
                pending.SectorOrder = $"{squad.SectorName(squad.SectorOrder[0])}-" +
                                      $"{squad.SectorName(squad.SectorOrder[1])}-" +
                                      $"{squad.SectorName(squad.SectorOrder[2])}";
            }

            // 손상은 TrackHullDamage가 줄어든 순간마다 이미 더해 두었다.
            TotalRaided += pending.Raided;
            combats.Add(pending);
            pending = null;
        }

        private void Finish()
        {
            IsFinished = true;

            // 콘솔은 여러 줄 로그의 첫 줄만 목록에 보여 준다. 전투 로그 수백 줄 사이에서
            // "[계약 결과]" 한 단어만 스쳐 지나가면 안 나온 것처럼 읽힌다. 요점을 첫 줄에 싣는다.
            Debug.Log($"[계약 결과] 총 {Format(TotalSeconds)} / 이동 {Format(SailingSeconds)} / " +
                      $"전투 {Format(CombatSeconds)} / 약탈 {TotalRaided}회\n{BuildSummary()}");
        }

        /// <summary>정박 시 남길 결과 요약. 검증 코드도 같은 문자열을 읽는다.</summary>
        public string BuildSummary()
        {
            var text = new System.Text.StringBuilder();
            text.AppendLine("[계약 결과]");
            text.AppendLine($"  총 소요        {Format(TotalSeconds)}");
            text.AppendLine($"  이동           {Format(SailingSeconds)} ({Ratio(SailingSeconds):F0}%)");
            text.AppendLine($"  전투           {Format(CombatSeconds)} ({Ratio(CombatSeconds):F0}%)");
            text.AppendLine($"  이동 중 실시간 {Format(RealtimeSailingSeconds)} / " +
                            $"가속 {Format(AcceleratedSailingSeconds)}");
            text.AppendLine($"  약탈당함       총 {TotalRaided}회");

            foreach (CombatRecord record in combats)
            {
                text.AppendLine($"  전투 #{record.Index}  {record.Seconds:F0}초 / {record.Outcome} / " +
                                $"약탈 {record.Raided} · 격파 {record.Destroyed} · 저지 {record.Suppressed} · " +
                                $"단념 {record.GaveUp} · 도주 {record.Fled} / 방향 {record.SectorOrder}");
            }

            return text.ToString().TrimEnd();
        }

        private float Ratio(float seconds) => TotalSeconds <= 0f ? 0f : seconds / TotalSeconds * 100f;

        private static string Format(float seconds)
        {
            int total = Mathf.RoundToInt(seconds);
            return $"{total / 60}분 {total % 60:00}초";
        }
    }
}
