using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>바다 무대가 지금 무엇을 하고 있는지.</summary>
    public enum SeaMode
    {
        /// <summary>항해 중. 배와 바다만 돌아간다.</summary>
        Sailing,

        /// <summary>해적과 교전 중.</summary>
        Combat,

        /// <summary>폭풍을 가로지르는 중. 전투 계통은 꺼져 있고 조타만 산다.</summary>
        Storm,
    }

    /// <summary>
    /// m 축척 바다 무대. 항해 내내 떠 있고, 전투는 여기에 보트를 스폰하는 것으로 시작한다.
    ///
    /// 2단계까지는 전투 때만 씬을 올렸다 내렸다. 3인칭이 기본이 되면서 이 무대가 항상 필요해졌고,
    /// 바다·하늘·배를 두 번 만들지 않으려면 하나로 합치는 게 맞다.
    /// 대신 전투 계통이 항해 중에도 돌아가면 안 되므로, 여기서 켜고 끈다.
    ///
    /// 끄는 방식은 컴포넌트 비활성화다. 각 클래스에 "전투 중이 아니면 return"을 흩어 두면
    /// 빠뜨린 하나가 조용히 계속 돌아간다 — 실제로 PirateSquad는 Start에서 스폰까지 했다.
    /// </summary>
    public class SeaStage : MonoBehaviour
    {
        public CombatShipController helm;
        public PirateSquad squad;
        public SecurityTeam team;
        public BoardingSystem boarding;
        public CombatResolution resolution;
        public ManualAiming aiming;

        [Tooltip("전투 전용 표시. 표적 링·게이지·배너 묶음이라 항해 중에는 통째로 끈다")]
        public GameObject combatHud;

        [Tooltip("타각 막대·속도·내구도. 3인칭에서만 보이고 지도를 펴면 숨는다")]
        public GameObject shipHud;

        [Tooltip("폭풍 진행. 전투와 같은 자리에서 켜고 끈다")]
        public StormRun storm;

        [Tooltip("폭풍 전용 표시. 폭풍 안이라는 것과 남은 구간만 알린다")]
        public GameObject stormHud;

        [Tooltip("폭풍이 거는 시야·전투 불이익")]
        public StormWeather weather;

        /// <summary>
        /// 폭풍 날씨를 켜고 끈다.
        ///
        /// 폭풍을 지나는 동안에도, 폭풍 구역 안에서 벌어진 전투에도 같은 것이 걸린다.
        /// 구역 안에서 만난 해적이 더 위험한 것은 시야가 막혀서지 다른 이유가 아니다.
        /// </summary>
        public void SetStormWeather(bool stormy)
        {
            if (weather == null)
            {
                return;
            }

            if (stormy)
            {
                weather.Apply();
            }
            else
            {
                weather.Clear();
            }
        }

        /// <summary>타각·속도 표시를 켜고 끈다. 지도를 펴면 하단 항로 문구와 겹친다.</summary>
        public void SetShipHudVisible(bool visible)
        {
            if (shipHud != null && shipHud.activeSelf != visible)
            {
                shipHud.SetActive(visible);
            }
        }

        public SeaMode Mode { get; private set; } = SeaMode.Sailing;

        /// <summary>이번 무대에서 치른 전투 횟수.</summary>
        public int CombatCount { get; private set; }

        /// <summary>이번 무대에서 지나온 폭풍 횟수.</summary>
        public int StormCount { get; private set; }

        private void Awake()
        {
            // 씬을 열자마자 항해 상태로 맞춘다. 빌더가 꺼 둔 것을 다시 확인하는 의미도 있다.
            ApplyMode(SeaMode.Sailing);
        }

        /// <summary>폭풍으로 들어간다. 보트는 나오지 않고 조타만 산다.</summary>
        public void BeginStorm()
        {
            if (Mode != SeaMode.Sailing)
            {
                Debug.LogWarning($"[바다] {Mode} 상태라 폭풍 진입을 무시한다");
                return;
            }

            StormCount++;
            ApplyMode(SeaMode.Storm);
            SetStormWeather(true);
            storm?.Begin();

            Debug.Log($"[바다] 폭풍 시작 #{StormCount}");
        }

        /// <summary>폭풍에서 빠져나온다.</summary>
        public void EndStorm()
        {
            if (Mode != SeaMode.Storm)
            {
                return;
            }

            storm?.Stop();
            SetStormWeather(false);
            ApplyMode(SeaMode.Sailing);
            helm?.SetRudderInput(0f);

            Debug.Log($"[바다] 폭풍 종료 #{StormCount} — 항해 재개");
        }

        /// <summary>보트를 스폰하고 전투 계통을 켠다.</summary>
        public void BeginCombat()
        {
            if (Mode == SeaMode.Combat)
            {
                Debug.LogWarning("[바다] 이미 전투 중이라 진입을 무시한다");
                return;
            }

            CombatCount++;
            ApplyMode(SeaMode.Combat);

            // 켜는 순서가 있다 — 편대를 먼저 새로 뽑아야 보안관이 빈 목록을 보지 않는다.
            squad?.Spawn();
            team?.ResetTeam();
            boarding?.ResetSystem();
            resolution?.ResetResolution();

            Debug.Log($"[바다] 전투 시작 #{CombatCount} — 보트 {(squad != null ? squad.ActiveCount : 0)}척 스폰");
        }

        /// <summary>전투 계통을 끄고 항해로 돌아간다. 무대는 그대로 남는다.</summary>
        public void EndCombat()
        {
            if (Mode == SeaMode.Sailing)
            {
                return;
            }

            ApplyMode(SeaMode.Sailing);

            // 남은 보트를 치운다. 무대가 안 내려가므로 스스로 정리해야 한다.
            if (squad != null)
            {
                foreach (PirateBoat boat in squad.boats)
                {
                    if (boat != null)
                    {
                        boat.gameObject.SetActive(false);
                    }
                }
            }

            // 조타를 항해 상태로 되돌린다. 수동 조준도 풀어 둔다.
            aiming?.SetManual(false);
            helm?.SetRudderInput(0f);
            SetStormWeather(false);

            Debug.Log($"[바다] 전투 종료 #{CombatCount} — 항해 재개");
        }

        private void ApplyMode(SeaMode mode)
        {
            Mode = mode;
            bool inCombat = mode == SeaMode.Combat;

            if (squad != null) { squad.enabled = inCombat; }
            if (team != null) { team.enabled = inCombat; }
            if (boarding != null) { boarding.enabled = inCombat; }
            if (resolution != null) { resolution.enabled = inCombat; }
            if (aiming != null) { aiming.enabled = inCombat; }

            if (combatHud != null && combatHud.activeSelf != inCombat)
            {
                combatHud.SetActive(inCombat);
            }

            // 폭풍 계통도 같은 방식으로 켜고 끈다. 컴포넌트를 꺼 두면 Update가 돌지 않아
            // 항해 중에 파도가 조용히 흐르는 일이 없다.
            bool inStorm = mode == SeaMode.Storm;

            if (storm != null)
            {
                storm.enabled = inStorm;
            }

            if (stormHud != null && stormHud.activeSelf != inStorm)
            {
                stormHud.SetActive(inStorm);
            }
        }
    }
}
