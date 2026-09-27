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

## 4. 지금 어디까지 왔는지 (2026-09-27, 커밋 `a6621ff`)

브랜치 `claude/projectcargo-map-structure-c8974b`, 작업본 깨끗.

"5-4"(폭풍 균형 단계) — 세 항목 전부 실측으로 닫혔다:

1. **표 1** (폭풍 통과 vs 사전 우회) — `repairPerHullDamage` $600→$260. 실력 50%에서 갈린다.
2. **표 2** (계속 통과 vs 중도 탈출) — 판정 축을 실력에서 **moment**(탈출 결심 시점)로 뒤집었다(실력은 50%로 고정). 화물 투기(`JettisonFraction`) 3%→1%. moment 48%에서 갈린다. 근거는 `StormBalanceCheck.cs`의 `JettisonFraction`·`ReferenceSkill` 주석에 값과 함께 있다.
3. **조우 상한** — `VoyageSceneBuilder.DangerWorstInsideKm` 2097→2223, `maxEvents` 5→6. 검증 허용치를 "거리 차 274km"에서 "같은 칸(rung)인지"로 바꿨다(`SilentShapes` ⓔ). `DangerZone.cs` 자체에도 별도 하드코딩된 `maxEvents=5` 기본값이 있던 것을 SceneDefaultsCheck가 잡아 6으로 맞췄다(`SilentShapes` ⑨, "같은 값이 두 곳" 여덟 번째).

**남은 것**
- 마지막 전체 균형 실행(`Run Balance Checks`, 90분~2시간)과 도장 — **아직 안 돌렸다.** 위 세 값을 반영한 최종 도장이 필요하다.
- 5-6 백로그: "선체가 아무 일도 안 한다"(`CombatShipController.cs`에 적어 둠) — 이번 단계 범위 밖.
- 화물 투기의 실제 게임 내 트리거(항로를 몇 % 줄이면 "탈출로 친다")는 균형 계산만 있고 플레이어 화면 로직은 아직 없다.

이어서 할 일은 위 "마지막 전체 균형 실행"부터다. 돌리기 전에 `request_keep_awake` 걸 것 — 긴 배치 중 대기 모드로 멈춘 전례가 있다(`memory/standby-freezes-long-batch.md`).
