using System;
using System.IO;
using UnityEngine;

namespace ProjectCargo.Combat
{
    internal static class PlayerSave
    {
        private const int Version = 5;
        private const int OldestSupportedVersion = 1;
        internal const string NewGameArgument = "-projectcargo-new-game";

        internal static string PathFor(string directory) => Path.Combine(directory, "player-save.json");

        internal static PlayerProgress Load(string path)
        {
            string json = File.ReadAllText(path);
            PlayerProgress progress = JsonUtility.FromJson<PlayerProgress>(json);
            if (progress == null || progress.version < OldestSupportedVersion || progress.version > Version
                || !IsFinite(progress.hullIntegrity) || progress.hullIntegrity < 0f
                || !IsFinite(progress.balance) || progress.settledContracts < 0 || progress.debtRepairUses < 0
                || progress.emergencyRepairUses < 0
                || (progress.version >= 4 &&
                    (progress.balance < 0f || !IsFinite(progress.debt) || progress.debt < 0f
                     || !double.IsFinite(progress.calendarDays) || progress.calendarDays < 0d
                     || progress.calendarDays > PlayerFunds.LastCalendarDay))
                || (progress.version == Version &&
                    (!Enum.IsDefined(typeof(ForcedRepairState), progress.forcedRepair)
                     || (progress.forcedRepair != ForcedRepairState.None && progress.hullIntegrity != 0f))))
            {
                throw new InvalidDataException("지원하지 않는 플레이어 저장 데이터");
            }

            if (progress.version < 4)
            {
                progress.debt = Mathf.Max(0f, -progress.balance);
                progress.balance = Mathf.Max(0f, progress.balance);
            }

            if (progress.version < Version && progress.hullIntegrity == 0f)
            {
                // v4에서는 미반영 기록이 없으면 이전 파산 처리를 이미 끝낸 상태다.
                var previous = progress.version == 4 ? JsonUtility.FromJson<PreviousBankruptcy>(json) : null;
                progress.forcedRepair = previous != null && previous.pendingBankruptcies == 0
                    ? ForcedRepairState.PreviouslyCharged : ForcedRepairState.Due;
            }

            return progress;
        }

        [Serializable]
        private sealed class PreviousBankruptcy
        {
            public int pendingBankruptcies = 0;
        }

        internal static void Write(string path, PlayerProgress progress)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            progress.version = Version;

            try
            {
                File.WriteAllText(temporary, JsonUtility.ToJson(progress));
                if (File.Exists(path))
                {
                    File.Replace(temporary, path, null);
                }
                else
                {
                    File.Move(temporary, path);
                }
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
