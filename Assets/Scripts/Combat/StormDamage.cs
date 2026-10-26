namespace ProjectCargo.Combat
{
    /// <summary>
    /// 폭풍 손상의 식. 폭풍 손상을 셈하는 곳은 이 파일 하나다.
    ///
    /// 식이 둘이었다. 게임은 "이미 입은 몫 + 새로 잰 남은 몫"으로 세었고(StormTrigger가 남은 몫을 잰 값을
    /// StormRun.Replan이 갈아 끼우되 Damage는 그대로 둔다), 균형 모델(StormBalanceCheck)은 두 값 중 큰 쪽
    /// (max)으로 세었다. 서로 다른 식 위에서 맞춘 균형은 게임의 균형이 아니다 — 모델이 "탈출이 이만큼 싸다"고
    /// 말해도 게임은 그만큼 싸게 해 주지 않는다. 같은 값을 맞춰 적는 것이 아니라 식이 한 곳에만 있어야
    /// 한쪽을 고쳤을 때 다른 쪽이 옛 식으로 통과하는 일이 없다.
    ///
    /// <b>왜 런타임 쪽에 두었나.</b> 에디터 어셈블리는 런타임을 볼 수 있지만 반대는 안 된다. 식은 게임이
    /// 쓰는 것이어야 하니 게임 쪽에 있어야 균형 모델이 부를 수 있다. StormTrigger·StormRun 과 같은 폴더에 둔 것도
    /// 같은 이유다 — 손상을 정하는 코드 옆에 있어야 한쪽만 고치는 실수가 눈에 띈다. 어셈블리 정의도, Unity 형식도
    /// 안 쓰므로 landprobe(Unity 밖 측정 하네스)가 이 파일을 그대로 링크해 같은 식으로 잰다.
    ///
    /// 부르는 곳: StormTrigger(진입·재계획), StormRun(예상 총량), StormBalanceCheck(균형 모델),
    /// BalanceLeverSweep·RepairCostCheck·StormRouteEditCheck(점검), landprobe(Program·Slots).
    /// StormDamageCheck 가 실제 StormRun 을 돌려 이 식과 같은 값이 나오는지 매번 대조한다.
    /// </summary>
    public static class StormDamage
    {
        /// <summary>
        /// 폭풍 구역 안을 지나는 거리에서 나오는 손상. 거리에 비례한다.
        ///
        /// 단가(<c>damagePerInsideKm</c>)는 씬의 StormTrigger 가 들고 있다. 여기서는 곱하기만 한다 —
        /// 값을 베껴 두지 않는다.
        /// </summary>
        public static float ForInsideKm(float insideKm, float damagePerInsideKm)
        {
            return insideKm * damagePerInsideKm;
        }

        /// <summary>
        /// 폭풍 하나가 끝났을 때 입게 되는 손상 총량 — 이미 입은 몫 + 앞으로 겪을 몫.
        ///
        /// 항로를 다시 그려도 이미 입은 손상은 되돌아오지 않는다. 다시 그리면 바뀌는 것은 앞으로 겪을 몫뿐이고,
        /// 그 몫은 지금 배가 선 지도 위의 자리에서 새 항로가 구역을 지나는 거리로 새로 잰다
        /// (StormTrigger.UpdateRunningStorm → StormRun.Replan). 그러니 총량은 두 몫의 <b>합</b>이다.
        /// 한때 모델이 쓴 max(이미 입은 몫, 새 몫)은 근사였다 — 두 몫 중 작은 쪽만큼 탈출이 실제보다 싸 보인다.
        /// </summary>
        public static float Total(float damageTaken, float remainingDamage)
        {
            return damageTaken + remainingDamage;
        }

        /// <summary>
        /// 탈출로 읽는 문턱 (손상 단위, 선체 100 중). 끝난 폭풍의 손상이 들어설 때의 각오보다
        /// 이만큼 이상 줄어야 탈출이다.
        ///
        /// 정하는 근거가 둘이고, 양쪽에서 조인다.
        ///
        /// ① <b>부동소수 오차는 걸러야 한다.</b> 그대로 지나갔는데 탈출로 읽히면 아무것도 안 한 플레이어가 화물을
        /// 잃는다. StormRun 은 걸음마다 남은 손상을 비례로 덜어 Damage 에 쌓으므로 걸음이 많을수록 반올림이
        /// 쌓인다. StormDamageCheck 가 프레임 간격(15~240 fps, ±30% 흔들림)·속도(폭풍 안에서 S로 25%까지 내린 배
        /// 포함)·건널 거리·손상 총량을 바꿔 가며 그대로 지나간 폭풍을 수백 번 돌려 잰 "들어설 때 각오와 끝난 손상의
        /// 차이" 최대값이 로그에 남는다 — 문턱은 그 값의 열 배 이상이어야 판정이 통과한다.
        /// 2026-10-27 측정: 240판·580만 걸음에서 최대 0.000284 (240 fps · 속도 1.5 · 764 m · 손상 25 · 122,318걸음).
        /// 걸음이 3.6만에서 12.2만으로 3배 넘게 늘어도 최대가 0.000273 → 0.000284로 거의 안 움직인다. 문턱 0.005는 그 17.6배다.
        /// 0.001은 3.5배뿐이라 판정이 실패했다 (그 값으로 먼저 정했다가 이 검사가 잡았다).
        ///
        /// ② <b>작은 탈출을 공짜로 만들면 안 된다.</b> 문턱 아래로 줄인 탈출은 투기 없이 지나간다. 그 영역이
        /// 투기 비용에 견줘 얼마나 작은지가 상한이다. 0.005 손상은 폭풍 구역 333 m(단가 0.015/km)이고 수리비로
        /// $1.3 이다 — 투기 비용(이송비의 0.85%, 씬의 기본 계약에서 약 $1,000)의 0.13% 라 이 아래를 줄여서는 손에 쥘 것이
        /// 없다. StormDamageCheck 가 이 비율이 1%를 넘지 않는지 매번 잰다.
        ///
        /// StormRun.Replan 이 "항로가 바뀌었다"로 보는 문턱(손상 0.001)보다 크다 — 저쪽은 프레임마다 흔들리는
        /// 남은 거리를 거르고, 이쪽은 걸음 누적 오차를 거른다. 한 상수로 묶으면 한쪽을 조정할 때 다른 쪽이 따라
        /// 움직인다.
        /// </summary>
        public const float Epsilon = 0.005f;

        /// <summary>
        /// 끝난 폭풍이 탈출이었는가 — 입은 손상이 들어설 때의 각오(진입 시점의 totalDamage)보다 문턱 이상 줄었는가.
        ///
        /// 폭풍이 <b>끝난 뒤</b> 한 번 묻는다(StormRun.Finish). 도중에 항로를 몇 번 고쳐 그렸든 마지막에 남은
        /// 결과 하나만 본다 — 줄였다 늘렸다 해서 원래대로 돌아오면 탈출이 아니고, 여러 번 줄여도 탈출은 한 번이다.
        /// "남은 노출이 줄 때마다" 같은 도중 판정은 경계를 드나들며 여러 번 뜯어낼 길을 연다 (이 프로젝트에서
        /// 그 모양이 이미 네 번 나왔다 — StormTrigger.ConsumeStormBudget 의 조우 정원 구멍이 그중 하나).
        ///
        /// 균형 모델(StormBalanceCheck)도 같은 함수로 묻는다 — 후보가 탈출인지를 모델이 따로 정하면
        /// 모델이 투기를 무는 때와 게임이 무는 때가 달라진다.
        /// </summary>
        public static bool IsEscape(float finalDamage, float entryDamage)
        {
            return finalDamage < entryDamage - Epsilon;
        }
    }
}
