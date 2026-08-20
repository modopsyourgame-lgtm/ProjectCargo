using System;

namespace ProjectCargo
{
    /// <summary>
    /// 빌드 시점에는 비워 두는 게 맞는 참조. 재생 중에 연결된다.
    ///
    /// 씬을 훑어 빈 참조를 찾는 검사(SceneReferenceCheck)가 이걸 보고 걸러 낸다.
    /// 표시를 강제하는 이유는 "빈 게 정상인 것"과 "연결을 빠뜨린 것"을 눈으로 구분할 수 없기 때문이다 —
    /// 실제로 SeaStage.combatHud가 빠진 채 오래 남아 있었고, 콘솔에는 아무것도 찍히지 않았다.
    ///
    /// 이유를 반드시 적게 해서, 나중에 "이건 왜 비어 있지"를 다시 조사하지 않게 한다.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class RuntimeBoundAttribute : Attribute
    {
        public string Reason { get; }

        public RuntimeBoundAttribute(string reason)
        {
            Reason = reason;
        }
    }
}
