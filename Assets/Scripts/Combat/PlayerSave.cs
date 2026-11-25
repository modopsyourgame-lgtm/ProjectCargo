using System;
using System.IO;
using UnityEngine;

namespace ProjectCargo.Combat
{
    internal static class PlayerSave
    {
        private const int Version = 4;
        private const int OldestSupportedVersion = 1;
        internal const string NewGameArgument = "-projectcargo-new-game";

        internal static string PathFor(string directory) => Path.Combine(directory, "player-save.json");

        internal static PlayerProgress Load(string path)
        {
            PlayerProgress progress = JsonUtility.FromJson<PlayerProgress>(File.ReadAllText(path));
            if (progress == null || progress.version < OldestSupportedVersion || progress.version > Version
                || !IsFinite(progress.hullIntegrity) || progress.hullIntegrity < 0f
                || !IsFinite(progress.balance) || progress.settledContracts < 0 || progress.debtRepairUses < 0
                || progress.emergencyRepairUses < 0
                || (progress.version == Version &&
                    (progress.balance < 0f || !IsFinite(progress.debt) || progress.debt < 0f
                     || !double.IsFinite(progress.calendarDays) || progress.calendarDays < 0d
                     || progress.calendarDays > PlayerFunds.LastCalendarDay || progress.pendingBankruptcies < 0)))
            {
                throw new InvalidDataException("지원하지 않는 플레이어 저장 데이터");
            }

            if (progress.version < Version)
            {
                progress.debt = Mathf.Max(0f, -progress.balance);
                progress.balance = Mathf.Max(0f, progress.balance);
                progress.pendingBankruptcies = progress.hullIntegrity == 0f ? 1 : 0;
            }

            return progress;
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
