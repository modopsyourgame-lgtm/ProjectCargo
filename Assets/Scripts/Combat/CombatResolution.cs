using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 전투의 끝을 판정하고 결과를 집계한다.
    ///
    /// 격퇴는 두 가지로 성립한다 — 전멸, 또는 짧은 시간에 절반 이상을 잃어 사기가 꺾이는 것.
    /// 여기에 더해 약탈에 성공한 보트가 화물을 싣고 떠나므로, 플레이어가 아무것도 하지 않아도
    /// 전투는 끝난다. 다만 그 결말은 "다 털리고 끝남"이다.
    /// </summary>
    public class CombatResolution : MonoBehaviour
    {
        public PirateSquad squad;
        public BoardingSystem boarding;

        [Tooltip("선체 내구도를 읽는다. 0이 되면 그 자리에서 전투가 끝난다")]
        public CombatShipController ship;

        [Header("사기 저하 (명세 지정)")]
        [Tooltip("이 시간 안에")]
        public float routWindow = 20f;

        [Tooltip("전체의 이 비율 이상을 격파당하면 남은 보트가 도주한다")]
        public float routFraction = 0.5f;

        [Tooltip("마지막 보트가 결판난 뒤 결과를 내기까지의 여유 (초)")]
        public float endDelay = 2f;

        /// <summary>격파된 척수.</summary>
        public int DestroyedCount { get; private set; }

        /// <summary>약탈에 성공해 화물을 싣고 떠난 척수.</summary>
        public int RaidedCount { get; private set; }

        /// <summary>사기가 꺾여 도주한 척수.</summary>
        public int FledCount { get; private set; }

        /// <summary>승선을 저지당해 물러난 척수.</summary>
        public int SuppressedCount { get; private set; }

        /// <summary>갈고리가 거듭 끊겨 단념하고 물러난 척수. 조타가 만든 결과다.</summary>
        public int GaveUpCount { get; private set; }

        public bool IsFinished { get; private set; }
        public float ElapsedSeconds { get; private set; }

        /// <summary>격퇴 성공 / 부분 손실 / 전량 상실.</summary>
        public string Outcome { get; private set; } = "진행 중";

        /// <summary>전투가 끝난 이유.</summary>
        public string EndReason { get; private set; }

        /// <summary>사기 저하가 발동했는지. 도주 완료와 구분된다 — 발동 즉시 참이 된다.</summary>
        public bool IsRouted => routed;

        /// <summary>선체가 버티지 못해 끝났는지. 항구 시스템이 붙으면 회항 처리로 이어질 값이다.</summary>
        public bool HullBreached { get; private set; }

        private readonly List<float> killTimes = new List<float>();
        private readonly HashSet<PirateBoat> counted = new HashSet<PirateBoat>();
        private bool routed;
        private float settleTimer;

        private void Update()
        {
            Advance(Time.deltaTime);
        }

        public void ResetResolution()
        {
            DestroyedCount = 0;
            RaidedCount = 0;
            FledCount = 0;
            SuppressedCount = 0;
            GaveUpCount = 0;
            ElapsedSeconds = 0f;
            IsFinished = false;
            HullBreached = false;
            routed = false;
            settleTimer = 0f;
            Outcome = "진행 중";
            EndReason = null;
            killTimes.Clear();
            counted.Clear();
        }

        /// <summary>한 스텝 진행한다. 재생 없이 전투를 끝까지 돌릴 수 있게 Update와 분리했다.</summary>
        public void Advance(float deltaTime)
        {
            if (IsFinished)
            {
                return;
            }

            ElapsedSeconds += deltaTime;

            TallyBoats();

            if (CheckHullBreach())
            {
                return;
            }

            CheckRout();
            CheckFinish(deltaTime);
        }

        /// <summary>
        /// 선체가 버티지 못하면 그 자리에서 끝난다. 화물은 전부 잃지만 배는 잃지 않는다.
        /// 마지막 보트를 기다리는 여유(endDelay)를 두지 않는다 — 결판이 이미 난 상태다.
        /// </summary>
        private bool CheckHullBreach()
        {
            if (ship == null || ship.HullIntegrity > 0f)
            {
                return false;
            }

            IsFinished = true;
            HullBreached = true;
            EndReason = "선체 파손";
            Outcome = "전량 상실";

            // 남은 보트는 더 싸울 상대가 없다. 화물을 싣고 떠난 것으로 본다.
            for (int i = 0; i < squad.ActiveCount; i++)
            {
                PirateBoat boat = squad.boats[i];
                if (boat != null && !boat.IsDestroyed && !boat.IsLeaving && !boat.HasLeft)
                {
                    boat.Leave("약탈");
                }
            }

            Debug.Log("[선체 파손] 화물 전량 상실 — 가까운 항구로 회항");
            Debug.Log($"[전투 결과] {Outcome} — 격파 {DestroyedCount}척 / 소요 {ElapsedSeconds:F1}초 ({EndReason})");
            return true;
        }

        /// <summary>각 보트의 결말을 한 번씩만 센다.</summary>
        private void TallyBoats()
        {
            for (int i = 0; i < squad.ActiveCount; i++)
            {
                PirateBoat boat = squad.boats[i];
                if (boat == null || counted.Contains(boat))
                {
                    continue;
                }

                if (boat.IsDestroyed)
                {
                    counted.Add(boat);
                    DestroyedCount++;
                    killTimes.Add(ElapsedSeconds);
                }
                else if (boat.IsLeaving || boat.HasLeft)
                {
                    counted.Add(boat);
                    switch (boat.LeaveReason)
                    {
                        case "도주": FledCount++; break;
                        case "저지": SuppressedCount++; break;
                        case "단념": GaveUpCount++; break;
                        default: RaidedCount++; break;
                    }
                }
            }
        }

        /// <summary>짧은 시간에 절반 이상을 잃으면 남은 보트가 물러난다.</summary>
        private void CheckRout()
        {
            if (routed)
            {
                return;
            }

            int recentKills = 0;
            foreach (float time in killTimes)
            {
                if (ElapsedSeconds - time <= routWindow)
                {
                    recentKills++;
                }
            }

            int threshold = Mathf.CeilToInt(squad.ActiveCount * routFraction);
            if (recentKills < threshold)
            {
                return;
            }

            routed = true;
            int fleeing = 0;
            for (int i = 0; i < squad.ActiveCount; i++)
            {
                PirateBoat boat = squad.boats[i];
                if (boat != null && !boat.IsDestroyed && !boat.IsLeaving && !boat.HasLeft)
                {
                    boat.Leave("도주");
                    fleeing++;
                }
            }

            Debug.Log($"[전투] 사기 저하 — {routWindow:F0}초 안에 {recentKills}척 격파 " +
                      $"(기준 {threshold}척), 남은 {fleeing}척 도주 ({ElapsedSeconds:F0}초)");
        }

        private void CheckFinish(float deltaTime)
        {
            if (squad.WavesSpawned < squad.WaveCount || squad.EngagedCount > 0)
            {
                settleTimer = 0f;
                return;
            }

            // 마지막 보트가 결판난 즉시 암전되면 뚝 끊긴다. 잠깐 여운을 두고 끝낸다.
            settleTimer += deltaTime;
            if (settleTimer < endDelay)
            {
                return;
            }

            IsFinished = true;
            EndReason = routed ? "사기 저하로 도주" : RaidedCount > 0 ? "약탈 후 이탈" : "전멸";

            int total = squad.ActiveCount;
            Outcome = RaidedCount == 0 ? "격퇴 성공"
                : RaidedCount >= total ? "전량 상실"
                : "부분 손실";

            Debug.Log($"[전투 결과] {Outcome} — 격파 {DestroyedCount}척 / 약탈당함 {RaidedCount}척 / " +
                      $"저지 {SuppressedCount}척 / 단념 {GaveUpCount}척 / 사기 도주 {FledCount}척 / " +
                      $"소요 {ElapsedSeconds:F1}초 ({EndReason})");
        }
    }
}
