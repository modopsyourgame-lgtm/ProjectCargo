using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 보안관 넷을 묶어 구동한다.
    /// 난수를 팀이 하나만 들고 있어야 명중 판정이 재현 가능해진다 —
    /// 검증에서 같은 시드를 주면 같은 전투 결과가 나온다.
    /// </summary>
    public class SecurityTeam : MonoBehaviour
    {
        public PirateSquad pirates;
        public List<SecurityGuard> guards = new List<SecurityGuard>();

        [Tooltip("0 이상이면 명중 판정을 고정한다. 음수면 전투마다 무작위")]
        public int randomSeed = -1;

        private System.Random random;

        public int TotalShots
        {
            get
            {
                int total = 0;
                foreach (SecurityGuard guard in guards)
                {
                    if (guard != null) { total += guard.ShotsFired; }
                }
                return total;
            }
        }

        public int TotalHits
        {
            get
            {
                int total = 0;
                foreach (SecurityGuard guard in guards)
                {
                    if (guard != null) { total += guard.ShotsHit; }
                }
                return total;
            }
        }

        private void Start()
        {
            ResetTeam();
        }

        private void Update()
        {
            Advance(Time.deltaTime);
        }

        public void ResetTeam()
        {
            random = randomSeed >= 0 ? new System.Random(randomSeed) : new System.Random();

            foreach (SecurityGuard guard in guards)
            {
                if (guard == null)
                {
                    continue;
                }

                guard.ResetGuard();
                guard.tracer?.Hide();
            }
        }

        /// <summary>한 스텝 진행한다. 재생 없이 전투를 끝까지 돌리려고 Update와 분리했다.</summary>
        public void Advance(float deltaTime)
        {
            random ??= randomSeed >= 0 ? new System.Random(randomSeed) : new System.Random();

            foreach (SecurityGuard guard in guards)
            {
                if (guard == null || !guard.gameObject.activeSelf)
                {
                    continue;
                }

                guard.Advance(deltaTime, pirates, random);
                guard.tracer?.Advance(deltaTime);
            }
        }
    }
}
