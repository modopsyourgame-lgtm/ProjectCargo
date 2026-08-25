using System;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 재생 모드에서만 돌 수 있는 검사라는 표시. 배치 목록에 넣을 수 없는 것들이다.
    ///
    /// 표시가 있다고 "돌고 있다"는 뜻은 아니다 — 그걸 켜 줄 진입점이 따로 있어야 한다.
    /// 실제로 재생 전용 검사 일곱 중 여섯이 진입점 없이 잠들어 있었고, 그중 하나는
    /// 깨진 채로 아무도 모르고 있었다. 그래서 표시와 진입점을 짝지어 확인한다.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class PlayModeCheckAttribute : Attribute
    {
        /// <summary>이 검사를 켜는 환경변수 이름. 진입점이 같은 이름을 선언해야 짝이 맞는다.</summary>
        public string Flag { get; }

        /// <summary>
        /// 창 있는 에디터에서만 돌 수 있는가.
        ///
        /// 가상 키·클릭을 쓰는 검사가 그렇다. 배치에서는 Input System이 재생용 이벤트를
        /// 처리하지 않아 입력이 게임 코드에 닿지 않는다 — 돌리면 거짓 실패만 쌓인다.
        /// 이런 검사는 배치에서 건너뛰는 대신 도장으로 "언제 재 봤는지"를 남긴다.
        /// </summary>
        public bool WindowOnly { get; }

        public PlayModeCheckAttribute(string flag, bool windowOnly = false)
        {
            Flag = flag;
            WindowOnly = windowOnly;
        }
    }

    /// <summary>
    /// 재생 전용 검사를 켜고 재생으로 들어가는 진입점이라는 표시.
    ///
    /// 검사 쪽이 아니라 진입점 쪽에 다는 이유는 어셈블리 방향 때문이다 —
    /// 런타임 검사가 에디터 타입을 가리킬 수 없으므로, 환경변수 이름으로 짝을 맞춘다.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class LaunchesPlayModeCheckAttribute : Attribute
    {
        public string Flag { get; }

        public LaunchesPlayModeCheckAttribute(string flag)
        {
            Flag = flag;
        }
    }

    /// <summary>
    /// 검사처럼 생겼지만 검사가 아니라는 표시. 재는 도구, 표를 내는 도구, 목록 자체가 여기 든다.
    ///
    /// 이유를 반드시 적게 한다. "검사가 아니다"라는 말만 남으면 나중에 그게 맞는지 되짚을 수 없고,
    /// 판정을 내지 않는 도구와 판정을 잃어버린 검사가 구별되지 않는다.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class NotACheckAttribute : Attribute
    {
        public string Why { get; }

        public NotACheckAttribute(string why)
        {
            Why = why;
        }
    }
}
