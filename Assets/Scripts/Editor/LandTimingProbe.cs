using System.Diagnostics;
using ProjectCargo.Combat;
using ProjectCargo.Voyage;
using UnityEditor;
using Debug = UnityEngine.Debug;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 바운딩 원 선거르기가 균형 검사 시간을 얼마나 줄이는지. <b>측정용 임시 도구다.</b>
    ///
    /// 균형 검사를 두 번 돌린다 — 선거르기를 끄고 한 번, 켜고 한 번. 한 번의 Unity 실행
    /// 안에서 도는 이유는 부팅이 값이기 때문이기도 하지만, 같은 기계·같은 상태에서 재야
    /// 두 값을 나란히 놓을 수 있기 때문이다.
    ///
    /// 켠 쪽을 나중에 돌린다. 도장은 마지막 실행이 남기므로, 남는 도장이 실제로 쓰는
    /// 설정(선거르기 켬)에서 잰 것이어야 한다.
    /// </summary>
    [NotACheck("판정을 내지 않는다. 선거르기가 시간을 얼마나 줄이는지 재는 임시 도구다")]
    public static class LandTimingProbe
    {
        [MenuItem("Tools/Voyage/Probe Land Prefilter Timing (매우 느림)")]
        public static void Probe()
        {
            var elapsed = new double[2];

            for (int i = 0; i < 2; i++)
            {
                bool prefilter = i == 1;
                LandMass.BoundingCirclePrefilter = prefilter;

                Debug.Log($"[선거르기] ── 균형 검사 시작 — 선거르기 {(prefilter ? "켬" : "끔")} ──");
                var clock = Stopwatch.StartNew();
                BalanceChecks.Run();
                clock.Stop();

                elapsed[i] = clock.Elapsed.TotalMinutes;
                Debug.Log($"[선거르기] 균형 검사 총 시간 — 선거르기 {(prefilter ? "켬" : "끔")} " +
                          $"{elapsed[i]:F1}분");
            }

            LandMass.BoundingCirclePrefilter = true;

            double saved = elapsed[0] - elapsed[1];
            Debug.Log($"[선거르기] 끔 {elapsed[0]:F1}분 / 켬 {elapsed[1]:F1}분 — " +
                      $"{saved:F1}분 줄었다 ({(elapsed[0] > 0 ? saved / elapsed[0] * 100.0 : 0.0):F0}%)");

            // 켠 쪽이 마지막이므로 방금 찍힌 도장이 실제로 쓰는 설정의 것이다.
            // 이어서 빠른 쪽을 돌려 그 도장이 맞는지까지 한 실행에서 본다 —
            // 따로 돌리면 사이에 파일이 바뀔 수 있고, 이번에 실제로 그래서 한 번 되돌렸다.
            RunAllChecks.Run();
        }

        /// <summary>
        /// 균형을 다시 재 도장을 찍고, 이어서 빠른 쪽 전체를 돌린다. <b>커밋 직전용이다.</b>
        ///
        /// 둘을 한 실행에 묶는 이유는 부팅 값도 있지만 <b>순서</b> 때문이다 —
        /// 도장은 균형이 찍고 빠른 쪽이 그걸 대조하므로, 사이에 파일이 바뀌면 안 된다.
        /// 따로 돌리면 그 사이가 벌어지고, 실제로 이번에 균형에 닿는 파일의 주석 한 줄을
        /// 고쳤다가 도장이 통째로 낡았다.
        /// </summary>
        [MenuItem("Tools/Voyage/Run Balance Then All Checks (매우 느림)")]
        public static void BalanceThenAll()
        {
            LandMass.BoundingCirclePrefilter = true;

            var clock = Stopwatch.StartNew();
            BalanceChecks.Run();
            clock.Stop();
            Debug.Log($"[균형검증] 총 시간 — {clock.Elapsed.TotalMinutes:F1}분 (선거르기 켬)");

            RunAllChecks.Run();
        }
    }
}
