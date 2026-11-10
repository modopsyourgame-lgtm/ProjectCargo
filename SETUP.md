# 다른 컴퓨터에서 이어받기

2026-09-27 기준. 이 파일은 그 시점에 맞춰 쓴 것이므로, 오래됐으면 git log와 아래 "지금 어디까지" 절을 실제 값으로 다시 맞출 것.

## 1. 브랜치 구조부터 — 함정 하나

- `master`는 훨씬 뒤처져 있다 (`e5b387f` 근처). 실제 작업은 전부 `claude/projectcargo-map-structure-c8974b` 브랜치에 있다.
- 그냥 `git clone`만 하면 `master` 위에 있게 된다. **반드시 아래 브랜치로 옮겨서 작업할 것.**
- master로는 절대 merge하지 않는다 (이 저장소의 기존 규칙).

```bash
git clone <원격 URL> ProjectCargo
cd ProjectCargo
git fetch origin
git worktree add .claude/worktrees/projectcargo-map-structure-c8974b claude/projectcargo-map-structure-c8974b
```

Claude Code를 그 워크트리 경로(`.claude/worktrees/projectcargo-map-structure-c8974b`)에서 열 것 — master 체크아웃이 아니라.
워크트리 없이 그냥 브랜치만 체크아웃해서 써도 되지만(`git checkout claude/projectcargo-map-structure-c8974b`), 그러면 나중에 이 컴퓨터와 워크트리 경로가 어긋난다.

## 2. Unity

- 버전: **6000.3.14f1** — Unity Hub에서 정확히 이 버전을 설치할 것. 다른 버전으로 열면 안 된다(`ProjectSettings/ProjectVersion.txt` 참고).
- 프로젝트를 처음 열면 전체 에셋을 다시 임포트한다 — 수 분 걸린다. 정상이다.

### 처음 열면 무엇이 "실패"로 보이는가

`Tools/Voyage/Run All Checks`를 처음 돌리면 아래는 원래 실패거나 판정이 없다 — 버그가 아니다.

| 검사 | 왜 그런가 |
|---|---|
| `PlayCheckStampCheck` | 재생 도장 — 에디터에서 사람이 실제로 재생(▶) 버튼을 한 번 눌러야 찍힌다 |
| `SeaSurfaceCheck` | `-nographics` 배치 환경 탓 — 렌더링이 없는 배치에서는 원래 어긋난다 |
| `BalanceStamp` (균형 도장) | `Tools/Voyage/Run Balance Checks (느림)`을 돌려야 찍힌다 — **90분~2시간** 걸린다 |

`Assets/Editor/*.txt` 자료 파일(KnownRoutes·ZeroFloor·SeedShapes·FailedValues·WarningCounts·VerdictCounts)은 전부 커밋돼 있어 다시 만들 필요 없다. `Tools/landprobe/world.json`도 커밋돼 있다 — 씬을 건드리지 않았다면 다시 안 내려도 된다. 씬을 건드렸다면 `Tools/Voyage/Export World Snapshot`으로 다시 내야 landprobe가 낡은 스냅숏 오류 없이 돈다.

`Logs/`는 `.gitignore`로 빠진다 — 기계마다 다시 찍는 도장이라 안 가져와도 된다.

## 3. landprobe (Unity 없이 항로 기하를 재는 도구)

```bash
dotnet --version   # 10.0.300 확인 (SDK: https://dotnet.microsoft.com/download/dotnet/10.0)
cd Tools/landprobe
dotnet run -c Release --regress
```

`--regress`가 기본 모드다. 아는 값을 되찾는지 보는 회귀 검사이고, 하나라도 어긋나면 0이 아닌 종료 코드를 낸다 — **먼저 이것부터 통과하는지 볼 것.** 저장소의 `Assets/Scripts/*.cs`를 직접 링크해서 컴파일하므로(복사본 아님) Unity 프로젝트와 나란히 있어야 한다.

다른 모드는 `Program.cs` 머리 주석에 있다 (`--tiers`·`--worst`·`--known`·`--floors` 등).

## 4. 5-4 최종 검증 (2026-11-11)

브랜치 `claude/projectcargo-map-structure-c8974b`, 검증한 코드 `9fd0dae`.

1. **표 1** (폭풍 통과 vs 사전 우회)은 실력 50% 안팎에서 갈린다. `Logs/step4-balance-all-1111.log:24952`.
2. **표 2** (계속 통과 vs 중도 탈출)는 실력 50%에서 누적 손상과 새 잔여 손상의 합으로 계산한다. 투기 비율을 1.00%에서 0.85%로 낮췄다. 적용값에서 갈림은 moment 50.1%이며, 갈림을 moment 40~60%에 두는 투기 비율의 폭은 0.819%p다. `Logs/step2-storm-a.log:22167`, `Logs/step4-balance-all-1111.log:26046`.
3. **투기 정산**은 `StormRun.Finish`에서 판정하고 폭풍을 마칠 때 한 번 집계한다. `ContractLedger`의 장부와 순수익에는 비용을 반영하며, 결과 패널은 투기 줄을 숨긴다. `Logs/step4-balance-all-1111.log:90871`, `Logs/step4-balance-all-1111.log:90935`.
4. **조우 상한과 칸 폭** 판정이 통과했다. 병합 후 칸 폭은 0.544회, 최소는 0.272회였다. `Logs/step4-balance-all-1111.log:26949`, `Logs/step4-balance-all-1111.log:64339`.

전체 균형 검사는 165.7분에 실패 0줄로 끝났고, 로컬 `Logs/balance-stamp.txt`를 갱신했다. 이어서 전체 검사 41개를 실행했다. 남은 실패는 단계 1 전부터 있던 `ContractCheck` 1줄, `SeaSurfaceCheck` 50줄(엔진 49줄), `PlayCheckStampCheck` 6줄, `DataFileCheck` 2줄이다. 이전의 균형 도장 불일치는 통과했다. `Logs/step4-balance-all-1111.log:64394`, `Logs/step4-balance-all-1111.log:64406`, `Logs/step4-balance-all-1111.log:433814`, `Logs/step4-balance-all-1111.log:434462`, `Logs/baseline-pre-step1.log:337232`.

5-6 선체와 5-8 무대·지도 속도는 별도 백로그다.
