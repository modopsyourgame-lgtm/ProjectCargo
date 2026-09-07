using UnityEditor;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// <b>컴파일이 끝나기 전에 누른 메뉴를 막는다.</b>
    ///
    /// ── 왜 있는가 (2026-09-07) ──────────────────────────────────
    ///
    /// <c>VoyagePalette.LandHex</c> 를 고치고 <c>Apply Map Palette</c> 를 눌렀는데
    /// 화면 색이 안 바뀌었다. 재질도 씬도 멀쩡했다 — <b>옛 상수가 쓰인 것</b>이었다.
    /// 편집기 로그에 순서가 그대로 남아 있다:
    /// <code>
    ///  491행  [팔레트] 색을 바꿔 끼웠다 — 육지 #3E5165   ← 메뉴가 쓴 값 = 옛 상수
    ///  545행  [ScriptCompilation] Requested script compilation  ← 편집이 이제야 잡힘
    ///  611행  Tundra build success (3.32초)              ← 새 상수로 컴파일
    /// </code>
    /// 파일 저장 14:07:13 → 에디터 DLL 14:07:21. 그 <b>8초</b> 사이의 클릭은 옛 어셈블리로 돈다.
    ///
    /// 이건 검사로 못 잡는다. 배치 검사는 <b>다른 프로세스에서 새로 컴파일해</b> 돌기 때문에
    /// 언제나 새 상수를 본다 — 사람의 편집기에만 있는 함정이다.
    /// 그래서 판정이 아니라 <b>메뉴가 스스로 멈추는 것</b>으로 막는다.
    ///
    /// ── 어디에 붙였나 ───────────────────────────────────────────
    ///
    /// <b>무언가를 쓰는 메뉴</b>에만 붙인다 — 재질·씬·자료 파일을 남기는 것들.
    /// 읽고 보고만 하는 검사는 안 붙였다. 잘못된 값을 남기지 않고, 한 번 더 돌리면 되며,
    /// 검사에 문턱을 세우면 <see cref="RunAllChecks"/> 가 배치에서 조용히 건너뛸 위험이 생긴다.
    ///
    /// 배치(<c>-batchmode -executeMethod</c>)에서는 컴파일이 끝난 뒤에 진입점이 불리므로
    /// <see cref="EditorApplication.isCompiling"/> 이 늘 거짓이다 — 여기 걸리지 않는다.
    /// </summary>
    public static class CompileGuard
    {
        /// <summary>
        /// 지금 스크립트를 컴파일 중이거나 애셋을 읽어들이는 중인가.
        /// 그렇다면 이유를 찍고 <c>true</c> 를 돌려준다 — 부른 쪽은 그대로 돌아가면 된다.
        /// </summary>
        public static bool Busy(string menuName)
        {
            if (EditorApplication.isCompiling)
            {
                Debug.LogWarning(
                    $"[{menuName}] 컴파일 중 — 끝난 뒤 다시 누를 것. " +
                    "지금 누르면 방금 고친 값이 아니라 옛 값이 쓰인다");
                return true;
            }

            if (EditorApplication.isUpdating)
            {
                Debug.LogWarning(
                    $"[{menuName}] 애셋을 읽어들이는 중 — 끝난 뒤 다시 누를 것. " +
                    "지금 누르면 아직 안 올라온 애셋을 못 찾는다");
                return true;
            }

            return false;
        }
    }
}
