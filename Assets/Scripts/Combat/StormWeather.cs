using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 폭풍이 화면과 전투에 거는 불이익.
    ///
    /// 손상은 지도에서 이미 정해졌고 조작으로 바꿀 수 없다. 그러면 바다 무대에 남는 것은
    /// "폭풍 속을 지나는 게 어떤가"인데, 그게 그냥 기다리는 시간이면 지루하다.
    /// 그래서 되돌릴 수 없는 불편을 얹는다 — 앞이 안 보이고, 그 안에서 만난 해적이 더 위험하다.
    ///
    /// 시야는 이미 있는 거리 안개를 쓴다. 새 시스템을 만들지 않았고, 안개색은
    /// 하늘색을 따라가므로 시간대 곡선과도 자동으로 맞는다.
    /// </summary>
    public class StormWeather : MonoBehaviour
    {
        public TimeOfDay timeOfDay;
        public SecurityTeam team;

        [Header("시야")]
        [Tooltip("폭풍 중 안개 밀도. 평상시(0.00035)보다 훨씬 짙어 200 m 너머가 흐려진다")]
        public float stormFogDensity = 0.006f;

        [Header("전투 불이익")]
        [Tooltip("보안관 사거리 배수. 400 m가 240 m가 되어 스폰 거리(400~450)에서는 못 쏜다")]
        [Range(0.1f, 1f)]
        public float rangeFactor = 0.6f;

        [Tooltip("최대 거리 명중률 배수. 완전 명중 거리(50 m)는 건드리지 않는다")]
        [Range(0.1f, 1f)]
        public float accuracyFactor = 0.5f;

        /// <summary>지금 폭풍 날씨가 걸려 있는지.</summary>
        public bool IsActive { get; private set; }

        private float[] normalRanges;
        private float[] normalAccuracies;

        /// <summary>폭풍 날씨를 건다. 안개가 짙어지고 보안관이 멀리 못 본다.</summary>
        public void Apply()
        {
            if (IsActive)
            {
                return;
            }

            IsActive = true;

            // 시간대 곡선의 값을 덮어쓰지 않고 위에 얹기만 한다.
            // 덮어쓰면 "평상시 밀도"가 사라져 지도 카메라가 참고할 값이 없어진다.
            if (timeOfDay != null)
            {
                timeOfDay.stormFogDensity = stormFogDensity;
                timeOfDay.SetStormFog(true);
            }

            ApplyGuardPenalty();

            Debug.Log($"[폭풍] 날씨 적용 — 안개 {stormFogDensity:F5} / " +
                      $"보안관 사거리 ×{rangeFactor:0.##} / 최대거리 명중 ×{accuracyFactor:0.##}");
        }

        /// <summary>평상시로 되돌린다.</summary>
        public void Clear()
        {
            if (!IsActive)
            {
                return;
            }

            IsActive = false;

            if (timeOfDay != null)
            {
                timeOfDay.SetStormFog(false);
            }

            RestoreGuardPenalty();

            Debug.Log("[폭풍] 날씨 해제 — 시야와 보안관이 평상시로 돌아왔다");
        }

        /// <summary>
        /// 보안관에게만 건다. 보트 쪽은 건드리지 않는다 —
        /// 양쪽을 다 깎으면 서로 상쇄되어 아무 일도 일어나지 않는다.
        /// </summary>
        private void ApplyGuardPenalty()
        {
            if (team == null || team.guards == null)
            {
                return;
            }

            normalRanges = new float[team.guards.Count];
            normalAccuracies = new float[team.guards.Count];

            for (int i = 0; i < team.guards.Count; i++)
            {
                SecurityGuard guard = team.guards[i];
                if (guard == null)
                {
                    continue;
                }

                normalRanges[i] = guard.range;
                normalAccuracies[i] = guard.accuracyAtMaxRange;

                guard.range *= rangeFactor;
                guard.accuracyAtMaxRange *= accuracyFactor;
            }
        }

        private void RestoreGuardPenalty()
        {
            if (team == null || team.guards == null || normalRanges == null)
            {
                return;
            }

            for (int i = 0; i < team.guards.Count && i < normalRanges.Length; i++)
            {
                SecurityGuard guard = team.guards[i];
                if (guard == null)
                {
                    continue;
                }

                guard.range = normalRanges[i];
                guard.accuracyAtMaxRange = normalAccuracies[i];
            }

            normalRanges = null;
            normalAccuracies = null;
        }
    }
}
