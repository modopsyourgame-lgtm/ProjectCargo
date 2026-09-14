using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// <b>판정을 내는 유일한 자리.</b> 검사가 "통과/실패"를 직접 찍지 않는다.
    ///
    /// ── 왜 필요한가 ────────────────────────────────────────────────
    ///
    /// 2026-09-02까지 판정은 <b>낱말로</b> 세어졌다 — 로그 줄에 "통과"나 "실패"가 들어 있으면
    /// 판정 한 줄로 쳤다. 그 방식에서 두 가지가 한꺼번에 드러났다.
    ///
    ///   ContractCheck — "총 10분 안팎 <b>통과</b> / 전투 벗어남"이 판정으로 세어졌다.
    ///        측정 문구인데 낱말이 우연히 들어간 것이다. 셋 다 벗어나자 그 낱말이 사라져
    ///        <b>판정 0개</b>가 됐다 — 검사는 그대로 돌고 있었는데도.
    ///
    ///   SceneReferenceCheck — 빈 참조 2건을 <b>제대로 찾고도</b> "확인 필요"라고 적어
    ///        판정으로 안 세어졌다. 잡은 것이 안 잡은 것처럼 보였다.
    ///
    /// 그리고 이 저장소에서 <b>통과는 도메인 낱말이기도 하다</b> —
    /// "구역 통과 1,971 km"의 통과는 판정이 아니라 지나간 거리다.
    /// DangerZoneCheck를 옮기고 재 보니 <b>판정 45줄 중 16줄</b>이 그런 줄이었다 —
    /// 항구 쌍 덮개 15줄과 계약 바꿈 1줄. 셋 중 하나가 판정이 아니었다.
    /// <b>애초에 셀 수 없는 구조였다.</b>
    ///
    /// ── 그래서 자리를 하나로 모은다 ────────────────────────────────
    ///
    /// 판정은 여기를 지난다. 그러면 "우연히 통과가 들어감"도 "확인 필요라 안 세어짐"도
    /// 일어날 수 없다 — 낱말을 검사가 고르지 않기 때문이다.
    ///
    /// ── 옮기는 동안은 두 수를 나란히 낸다 ──────────────────────────
    ///
    /// <see cref="RunAllChecks"/>는 아직 로그 문자열을 훑어 센다. 검사 33개 중 하나만
    /// 옮긴 상태에서 세는 자를 바꾸면 나머지 32개의 판정이 통째로 사라져,
    /// "판정 0개" 장치가 옮기는 일 자체를 막는다.
    ///
    /// 그래서 <see cref="Count"/>를 따로 센다. 두 수의 <b>차이가 곧 남은 일</b>이다 —
    /// 낱말로 세어진 수가 구조로 센 수보다 크면, 그 차이만큼 아직 낱말에 기대고 있다.
    /// 차이가 0이 되는 날 세는 자를 이쪽으로 바꾼다.
    ///
    /// 그 차이는 <b>양쪽으로</b> 벌어질 수 있고, 둘 다 실제로 일어난다.
    ///   - 낱말 &gt; 구조: 아직 안 옮긴 검사. 그리고 <b>도메인 낱말</b> —
    ///     "항로 2,948 km / 통과 1,971 km"의 통과는 판정이 아닌데 " / 통과"라 세어진다.
    ///     DangerZoneCheck는 다 옮겼는데도 낱말 45 / 구조 29로 16이 벌어진다.
    ///     그 16이 전부 이런 줄이다 (측정 문구 2자리가 고리 안에서 16번 찍힌다).
    ///   - 구조 &gt; 낱말: Say가 찍은 줄을 로그 구독이 놓친 경우. 지금은 없어야 한다.
    /// </summary>
    internal static class Verdict
    {
        /// <summary>
        /// <see cref="Say"/>가 불린 횟수. <b>이것이 진짜 판정 수다</b> —
        /// 낱말이 아니라 호출이라 우연히 늘거나 줄지 않는다.
        ///
        /// 옮기는 동안의 진척을 재는 자이기도 하다. 위 주석을 보라.
        /// </summary>
        public static int Count { get; private set; }

        /// <summary>
        /// 그중 어긋난 판정 수. <b>이것이 그 검사가 실제로 잡아낸 문제의 수다.</b>
        ///
        /// <see cref="RunAllChecks"/>가 세는 "실패 줄"과 다르다 — 그쪽은 아직 낱말로 세고,
        /// 엔진이 내는 오류까지 함께 담는다. 실제로 -nographics 에서 SeaSurfaceCheck 은
        /// 실패 50줄로 잡히는데 그중 49줄이 <b>Unity 자신이 낸</b> RenderTexture 오류다.
        /// 검사가 잡은 것은 1줄이다.
        /// </summary>
        public static int Failed { get; private set; }

        /// <summary>
        /// 실패한 판정이 담아 넘긴 수. <b>실패 줄 안의 수를 읽는 자리다</b> (SilentShapes ⑦).
        ///
        /// 판정이 한 번 실패로 자리 잡으면 그 줄은 배경이 되고, 안의 수가 다섯 배 뒤집혀도
        /// 아무 장치도 안 운다 — 계약 길이가 11분 20초에서 60분 00초가 되는 동안 로그 12개가
        /// 그냥 지나갔다. 그래서 오래 갈 실패는 <see cref="Say"/>에 <c>value</c>를 넘기고,
        /// <see cref="RunAllChecks"/>가 검사마다 여기 것을 거둬 기준선과 견준다.
        ///
        /// 열쇠는 <b>메시지 앞머리</b>(" — " 앞)다. 이 저장소의 판정 문구는
        /// "물음 — 값들" 꼴이라 앞머리에는 수가 안 들어간다. 낱말 정규식으로 수를 뽑는 길(㉡)을
        /// 안 택한 이유가 그것이다 — 계약 길이 줄에는 수가 아홉 개라 어느 것이 뜻 있는 수인지
        /// 글자로는 모른다. 부르는 자리가 <b>어느 수</b>인지 말해야 값마다 문턱을 둘 수 있다.
        /// </summary>
        public static List<(string Head, float Value, float Tolerance)> FailedValues { get; } =
            new List<(string, float, float)>();

        /// <summary>
        /// 값을 넘긴 판정 중 <b>통과한</b> 줄의 앞머리. 기준선에서 줄을 지우는 근거는 이것뿐이다 —
        /// "이번 실행에 안 나왔다"는 통과가 아니다. 검사가 그 줄에 닿기 전에 되돌아갔을 수 있고
        /// (배가 안 움직여 도착 판정에 못 닿는 것이 ⑦의 회귀 그 모양이다), 그때 조용히 지우면
        /// 회귀를 지나는 동안 값이 바뀐 것을 다음 실행이 못 본다. <see cref="RunAllChecks"/>가 읽는다.
        /// </summary>
        public static List<string> PassedValueHeads { get; } = new List<string>();

        /// <summary>
        /// <b>실패 줄을 낱말로 세는 규칙 — 한 자리.</b> <see cref="RunAllChecks"/>와
        /// <see cref="FailureCounter"/>(균형 쪽)가 둘 다 이걸 부르고, <see cref="Say"/>의 막음도 이걸로 잰다.
        /// 세 곳이 같은 자를 써야 "통과한 줄이 실패로 세어지는가"를 낸 자리에서 물을 수 있다.
        /// 규칙 자체는 옛것 그대로다: "실패"가 있으면 한 줄, 단 "실패 0건"은 끝맺음 줄이라 뺀다.
        /// </summary>
        public static bool CountsAsFailureLine(string line) =>
            line != null && line.Contains("실패") && !line.Contains("실패 0건");

        /// <summary>검사 하나를 돌리기 전에 <see cref="RunAllChecks"/>가 부른다.</summary>
        public static void Reset()
        {
            Count = 0;
            Failed = 0;
            FailedValues.Clear();
            PassedValueHeads.Clear();
        }

        /// <summary>
        /// 메시지에서 열쇠가 될 앞머리. " — " 앞까지다. 없으면 메시지 전부.
        /// 같은 검사 안에서 앞머리가 겹치면 <see cref="Say"/>가 뒤에 " #2" 를 붙인다.
        /// </summary>
        public static string Head(string message)
        {
            int cut = message.IndexOf(" — ", StringComparison.Ordinal);
            // '|' 는 기준선 파일의 칸 나눔표다. 앞머리에 들어오면 그 줄이 파싱에서 조용히 버려진다.
            return (cut > 0 ? message.Substring(0, cut) : message).Trim().Replace('|', '/');
        }

        /// <summary>
        /// 판정 한 줄. <paramref name="tag"/>는 검사 이름표(예: "위험구역").
        ///
        /// <paramref name="why"/>는 판정 뒤에 괄호로 붙는 설명이다 — 왜 이 판정이 있는지,
        /// 깨지면 무엇이 잘못된 것인지. 값이 아니라 <b>뜻</b>을 적는 자리다.
        ///
        /// <b>거기에 "통과"나 "실패"를 쓰면 안 된다.</b> 판정 수는 구조로 세지만
        /// <b>실패 줄은 아직 낱말로 센다</b> — <see cref="RunAllChecks"/>는 로그에 "실패"가
        /// 있으면 실패 한 줄로 친다. 실제로 옮기는 도중에 밟았다:
        /// "여기서 실패면 자동으로 돌아가 버린다"라고 적었더니 <b>통과한 판정이</b>
        /// 실패 1줄로 세어져 전체 실패가 57 → 58이 됐다.
        /// 아래에서 막는다. 실패 세기까지 구조로 옮기면 이 막음도 지운다.
        ///
        /// <b>메시지도 같다.</b> 처음엔 <paramref name="why"/>만 막았는데, 괄호 설명을 메시지 안에 적는
        /// 검사(RouteOptimizerCheck.Report)가 그 옆을 지나갔다 — "…실패로 둔다)"·"…실패로 간다)"가
        /// 통과한 판정 안에 있어 균형 실패 수가 부풀었다(09-03 부터 실행마다 2줄, 09-15 에 1줄).
        /// 그래서 막음은 낱말 자리가 아니라 <b>찍힐 줄 전체</b>를 세는 자(<see cref="CountsAsFailureLine"/>)로
        /// 잰다 — 통과한 줄이 그 자에 실패로 잡히면 여기서 운다.
        ///
        /// <paramref name="value"/>는 <b>오래 갈 실패</b>에만 넘긴다 — 그 줄이 실패인 동안
        /// 지켜볼 수 하나다. 통과한 줄에서는 앞머리만 남긴다(<see cref="PassedValueHeads"/> — 기준선에서
        /// 그 줄을 빼도 된다는 증거). 208곳 전부에 넘기지 않는다;
        /// 새 실패가 오래 갈 것으로 보일 때 그 자리에 더한다.
        ///
        /// <paramref name="tolerance"/>는 그 수의 <b>실측 흔들림</b> 위에서 정한 문턱이다.
        /// 20% 같은 비율은 감이다 — 값마다 흔들림이 다르다. 넘기는 자리에 재 본 값을 적을 것.
        /// 이 문턱보다 크게 움직이면 <see cref="RunAllChecks"/>가 요약에 실패로 낸다.
        /// </summary>
        public static void Say(string tag, string message, bool passed, string why = null,
                               float? value = null, float tolerance = 0f)
        {
            Count++;
            if (!passed)
            {
                Failed++;
            }

            if (value.HasValue)
            {
                // 같은 검사 안에서 앞머리가 겹치면 " #2" 를 붙인다. 번호는 <b>그 앞머리가 이 실행에서 몇 번째로
                // 값을 넘겼나</b>(통과·어긋남 모두)이지 어긋난 순번이 아니다 — 어긋난 순번이면 앞 줄 하나가
                // 통과로 돌아서는 순간 뒷줄들이 한 칸씩 밀려 엉뚱한 기준선과 비교된다.
                // 그래도 고리 순서가 바뀌면 밀린다. 값을 넘기는 자리는 앞머리를 겹치지 않게 적는 것이 먼저다.
                string head = Head(message);
                int same = 0;
                foreach ((string seen, float _, float _) in FailedValues)
                {
                    if (seen == head || seen.StartsWith(head + " #", StringComparison.Ordinal))
                    {
                        same++;
                    }
                }

                foreach (string seen in PassedValueHeads)
                {
                    if (seen == head || seen.StartsWith(head + " #", StringComparison.Ordinal))
                    {
                        same++;
                    }
                }

                if (same > 0)
                {
                    head = $"{head} #{same + 1}";
                }

                if (passed)
                {
                    PassedValueHeads.Add(head);
                }
                else
                {
                    FailedValues.Add((head, value.Value, tolerance));
                }
            }

            if (!string.IsNullOrEmpty(why) && (why.Contains("통과") || why.Contains("실패")))
            {
                // 이 줄 자체가 실패로 세어진다. 그게 맞다 — 세는 자가 오염됐다는 뜻이니까.
                Debug.LogError($"[{tag}] 판정 설명에 판정 낱말이 들어갔다 — \"{why}\". " +
                               "설명은 뜻만 적는다. 실패 줄이 낱말로 세어져 수가 어긋난다");
                why = why.Replace("통과", "맞음").Replace("실패", "어긋남");
            }

            string reason = string.IsNullOrEmpty(why) ? string.Empty : $" ({why})";
            string line = $"[{tag}] {message} / {(passed ? "통과" : "실패")}{reason}";

            // 통과한 줄인데 세는 자에 실패로 잡히면 메시지에 낱말이 들어간 것이다. 실패한 줄은 어차피 한 줄로
            // 세어지니 여기서는 안 본다. "통과"는 메시지에서 안 막는다 — 통과 거리·폭풍 통과처럼 뜻이 다른 낱말이다.
            if (passed && CountsAsFailureLine(line))
            {
                Debug.LogError($"[{tag}] 판정 문구에 판정 낱말이 들어갔다 — \"{message}\". " +
                               "통과한 줄이 실패로 세어져 수가 어긋난다. 문구는 뜻만 적는다");
                line = $"[{tag}] {message.Replace("실패", "어긋남")} / 통과{reason}";
            }

            Debug.Log(line);
        }
    }
}
