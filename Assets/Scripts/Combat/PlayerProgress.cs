using System;

namespace ProjectCargo.Combat
{
    internal enum ForcedRepairState
    {
        None,
        Due,
        PreviouslyCharged
    }

    /// <summary>계약을 넘어 유지하는 플레이어 상태. 저장 파일도 같은 필드를 사용한다.</summary>
    [Serializable]
    internal sealed class PlayerProgress
    {
        public int version;

        // 새 게임의 선체는 바다 무대를 연결할 때 씬의 최대 내구도로 채운다.
        public float hullIntegrity = -1f;
        public float balance;
        public float debt;
        public double calendarDays;
        public ForcedRepairState forcedRepair;
        public int settledContracts;
        public int debtRepairUses;
        public int emergencyRepairUses;
        public string lastDockedPort;
    }
}
