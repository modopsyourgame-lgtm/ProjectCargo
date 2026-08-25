#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 재생 전용 검사가 끝나는 방식. 어디서 도는지에 따라 달라야 한다.
    ///
    /// 배치에서는 프로세스를 끝내야 종료 코드가 결과가 된다. 하지만 사람이 에디터에서
    /// 메뉴로 돌렸을 때 같은 짓을 하면 <b>에디터가 통째로 닫힌다</b> — 로그를 읽으려던 사람이
    /// 로그와 함께 사라진다. 그때는 재생만 끄고 에디터는 남긴다.
    ///
    /// 이 판단이 검사마다 흩어져 있으면 새 검사를 만들 때마다 다시 틀린다.
    /// 실제로 재생 전용 검사 일곱 중 여섯이 조건 없이 EditorApplication.Exit(0)을 불렀다 —
    /// 진입점이 없어서 아무도 그 상태를 못 만났을 뿐이다. 그래서 한 군데로 모은다.
    /// </summary>
    public static class PlayCheckExit
    {
        /// <summary>
        /// 검사를 끝낸다.
        /// </summary>
        /// <param name="tag">로그 앞머리. 검사가 쓰던 그것.</param>
        /// <param name="flag">이 검사를 켜는 환경변수 이름.</param>
        /// <param name="failures">
        /// 실패 줄 수. 배치 종료 코드가 된다.
        ///
        /// 전에는 실패가 몇 건이든 0으로 끝냈다. 로그에는 "실패 3건"이 찍히는데 프로세스는
        /// 성공이라고 답하는 상태다 — 종료 코드만 보는 쪽에서는 통과와 구별되지 않는다.
        /// </param>
        public static void Finish(string tag, string flag, int failures)
        {
            // 이른 실패로 빠져나올 때 배율이 10배로 남으면 다음에 재생을 켠 사람이
            // 영문 모를 속도를 보게 된다.
            Time.timeScale = 1f;

            int code = failures > 0 ? 1 : 0;

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(code);
                return;
            }

            Clear(flag);
            Debug.Log($"[{tag}] 에디터에서 돌았으므로 재생만 끄고 표식을 내린다 (종료 코드 {code} 상당)");
            EditorApplication.isPlaying = false;
        }

        /// <summary>
        /// 여기서는 못 도는 검사를 건너뛴다.
        ///
        /// 거짓 실패를 남기지 않는다. 돌지도 않은 검사가 실패로 쌓이면, 진짜 실패가 그 속에
        /// 묻혀서 아무도 안 본다. 대신 왜 건너뛰는지를 반드시 적는다 — 이유 없는 건너뜀은
        /// 통과와 구별되지 않는다.
        /// </summary>
        public static void Skip(string tag, string flag, string why)
        {
            Debug.Log($"[{tag}] 건너뜀 — {why}");
            Finish(tag, flag, 0);
        }

        /// <summary>
        /// 표식을 내린다. <b>둘 다</b> 내려야 한다.
        ///
        /// 진입점이 환경변수와 SessionState를 함께 켜는데 한쪽만 내리면, 메뉴로 한 번 돌린 뒤에는
        /// 그냥 재생만 눌러도 검사가 계속 끼어든다. 배가 제멋대로 달리고 재생이 저절로 꺼지는데,
        /// 그 상태를 스스로 알아채기 어렵다.
        /// </summary>
        public static void Clear(string flag)
        {
            SessionState.SetBool(flag, false);
            Environment.SetEnvironmentVariable(flag, null);
        }
    }
}
#endif
