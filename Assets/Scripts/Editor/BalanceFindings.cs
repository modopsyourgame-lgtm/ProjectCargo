using System.Collections.Generic;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 균형 검증이 낸 핵심 값. 도장에 적히고, 나중에 "무엇으로 쟀나"를 도장만 보고 알게 한다.
    ///
    /// 로그를 뒤져 숫자를 긁어오지 않는다. 값을 낸 자리에서 바로 적어 둬야 로그 서식이 바뀌어도
    /// 도장이 조용히 비어 버리지 않는다.
    /// </summary>
    public static class BalanceFindings
    {
        private static readonly List<(string Key, string Value)> Entries =
            new List<(string, string)>();

        public static void Clear() => Entries.Clear();

        public static void Record(string key, string value) => Entries.Add((key, value));

        public static IReadOnlyList<(string Key, string Value)> All => Entries;
    }
}
