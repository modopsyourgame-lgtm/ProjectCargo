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
    }
}
