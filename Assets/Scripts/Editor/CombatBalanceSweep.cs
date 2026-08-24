using System.Text;
using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 균형 수치 후보를 실제로 돌려 결과를 표로 낸다.
    ///
    /// 이론으로 잡기 어려운 이유는 표적 선택이 "가장 가까운 적"이라서다.
    /// 먼저 붙은 보트가 계속 최근접이 되어 사격을 끌어가고, 그동안 뒤 파는 무사히 접근한다.
    /// 이런 되먹임은 식으로 풀리지 않아 돌려 보는 쪽이 정확하다.
    /// </summary>
    [NotACheck("판정을 내지 않는다. 균형 수치 후보를 돌려 표로 내는 도구다")]
    public static class CombatBalanceSweep
    {
        private const float FixedStep = 1f / 60f;
        private const float GuardSeconds = 400f;

        // 시드마다 결과가 흔들리므로 여러 번 돌려 평균을 본다.
        private const int Trials = 8;

        // C안에서 고정하는 값들.
        private const int Durability = 10;
        private const float FullAccuracyRange = 50f;
        private const float FarAccuracy = 0.05f;

        [MenuItem("Tools/Voyage/Run Combat Balance Sweep")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Single);

            var helm = Object.FindFirstObjectByType<CombatShipController>();
            var squad = Object.FindFirstObjectByType<PirateSquad>();
            var team = Object.FindFirstObjectByType<SecurityTeam>();
            if (helm == null || squad == null || team == null)
            {
                Debug.LogError("[균형탐색] 필요한 컴포넌트를 찾지 못했다.");
                return;
            }

            Debug.Log("[균형탐색] C안 — 내구 10발 / 50 m 100% / 400 m 5% / 보안관 4명 고정, 척수와 파 구성을 탐색");
            Debug.Log("[균형탐색] 목표 — 접근중격파와 밀착이 대략 반반 / 총 80~100초 / 척수 12 이하");

            // (총 척수, 파당 척수, 파 간격)
            (int boats, int perWave, float interval)[] candidates =
            {
                (12, 6, 45f),
                (12, 6, 50f),
                (12, 5, 30f),
                (12, 5, 35f),
                (12, 5, 40f),
                (10, 5, 45f),
                (11, 5, 40f),
            };

            var table = new StringBuilder();
            table.AppendLine("[균형탐색] 내구 / 100%거리 / 400m명중률 → 격파 · 밀착 · 시간 · 명중률");

            foreach ((int boatCount, int perWave, float interval) in candidates)
            {
                float killSum = 0f;
                float attachSum = 0f;
                float durationSum = 0f;
                float durationMin = float.PositiveInfinity;
                float durationMax = 0f;
                float attachMin = float.PositiveInfinity;
                float attachMax = 0f;

                for (int trial = 0; trial < Trials; trial++)
                {
                    (float kills, float attached, float duration, float _) =
                        RunOnce(helm, squad, team, boatCount, perWave, interval, trial);

                    killSum += kills;
                    attachSum += attached;
                    durationSum += duration;
                    durationMin = Mathf.Min(durationMin, duration);
                    durationMax = Mathf.Max(durationMax, duration);
                    attachMin = Mathf.Min(attachMin, attached);
                    attachMax = Mathf.Max(attachMax, attached);
                }

                float kill = killSum / Trials;
                float attach = attachSum / Trials;
                float duration2 = durationSum / Trials;

                // "대략 반반"은 어느 쪽도 전체의 40% 밑으로 떨어지지 않는 것으로 본다.
                float half = boatCount * 0.4f;
                bool onTarget = kill >= half && attach >= half
                                && duration2 >= 80f && duration2 <= 100f;

                int waves = Mathf.CeilToInt(boatCount / (float)perWave);
                table.AppendLine(
                    $"  {boatCount,2}척 = {perWave}척×{waves}파 / 간격 {interval,2:F0}초 → " +
                    $"접근중격파 {kill,4:F1} · 밀착 {attach,4:F1} (편차 {attachMin:F0}~{attachMax:F0}) · " +
                    $"{duration2,5:F1}초 ({durationMin:F0}~{durationMax:F0})" +
                    $"{(onTarget ? "   ← 목표 충족" : "")}");
            }

            Debug.Log(table.ToString());
        }

        private static (float kills, float attached, float duration, float accuracy) RunOnce(
            CombatShipController helm, PirateSquad squad, SecurityTeam team,
            int boatCount, int perWave, float interval, int seed)
        {
            helm.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            helm.RestoreHull();
            helm.ResetToCruise();

            squad.boatCount = boatCount;
            squad.boatsPerWave = perWave;
            squad.waveInterval = interval;
            squad.sectorSeed = seed;
            squad.Spawn();

            foreach (PirateBoat boat in squad.boats)
            {
                boat.disableDamage = Durability;
            }

            foreach (SecurityGuard guard in team.guards)
            {
                guard.fullAccuracyRange = FullAccuracyRange;
                guard.accuracyAtMaxRange = FarAccuracy;
                guard.gameObject.SetActive(true);
            }

            team.randomSeed = seed + 100;
            team.ResetTeam();

            var everAlongside = new bool[squad.ActiveCount];
            float elapsed = 0f;
            int destroyed = 0;

            // 전투는 전멸하거나, 살아남은 보트가 전부 붙어 더 변할 게 없을 때 끝난다.
            while (elapsed < GuardSeconds)
            {
                helm.Advance(FixedStep);
                squad.Advance(FixedStep);
                team.Advance(FixedStep);
                elapsed += FixedStep;

                destroyed = 0;
                int settled = 0;
                for (int i = 0; i < squad.ActiveCount; i++)
                {
                    PirateBoat boat = squad.boats[i];
                    if (boat.IsAlongside) { everAlongside[i] = true; }
                    if (boat.IsDestroyed) { destroyed++; settled++; }
                    else if (boat.IsAlongside) { settled++; }
                }

                bool allWavesOut = squad.WavesSpawned >= squad.WaveCount;
                if (allWavesOut && settled >= squad.ActiveCount)
                {
                    break;
                }
            }

            // 밀착 뒤 격파된 보트를 양쪽에 세면 합이 6을 넘어 목표와 대조할 수 없다.
            // "붙기 전에 죽었는가"로 갈라야 둘의 합이 정확히 6이 된다.
            int attached = 0;
            int killedBeforeAttach = 0;
            for (int i = 0; i < squad.ActiveCount; i++)
            {
                if (everAlongside[i]) { attached++; }
                else { killedBeforeAttach++; }
            }

            float accuracy = team.TotalShots > 0 ? team.TotalHits / (float)team.TotalShots : 0f;
            return (killedBeforeAttach, attached, elapsed, accuracy);
        }
    }
}
