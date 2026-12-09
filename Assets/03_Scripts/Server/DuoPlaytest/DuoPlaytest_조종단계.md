# DuoPlaytest 조종 단계 (한 에디터 2인 테스트)

에디터 전용, 오프라인 전용. 씬에는 아무것도 저장하지 않는다. 로그는 `[Duo]`로 시작한다.

## 시작
1. `PlayScene_Stage2`를 열고 Play한다.
2. MCP `execute_code`(codedom)로 다음을 실행한다.

```csharp
VaroGO.Client.DuoPlaytest.Begin(false, @"<CSV 경로 또는 null>");
VaroGO.Client.DuoPlaytest.Run("red",  "명령; 명령; ...");
VaroGO.Client.DuoPlaytest.Run("blue", "명령; 명령; ...");
```

- `Begin`:
  - 씬 플레이어를 복제해 레드·블루 두 몸을 만든다. 둘 다 로컬로 판정받는다(`PlayerController.DebugRoleOverride`).
  - 온라인 규칙에 맞춘다. 2단 박스는 2명이 필요하고, 체크포인트는 둘 다 밟아야 저장된다.
- `DuoPlaytest.Stop()`: 명령 줄을 비운다.
- 결과 확인: `%LOCALAPPDATA%/Unity/Editor/Editor.log`에서 `[Duo]`를 grep한다. Bash로 읽으면 에디터가 멈추지 않는다. 반대로 `execute_code`는 한 번 부를 때마다 에디터를 약 2초 멈춘다.

## 명령
| 명령 | 뜻 |
|---|---|
| `goto x z [허용거리]` | 그 지점까지 걷기 (닫힌 고리, 25초 제한) |
| `jumpto x z [허용거리]` | 달리면서 바로 점프하고, 착지한 뒤 도착까지 걷기 |
| `run dx dz 초 [점프시각]` | 방향으로 계속 입력. 열린 고리라서 카메라 기준이 틀어질 수 있으니 밀기 외에는 `goto`를 쓴다 |
| `jump` / `e` | 점프 / 상호작용(E) 한 번 |
| `prone on` / `prone off` | 엎드리기 키 누름 / 뗌 (토글 방식이라 일어날 때는 `jump`) |
| `face x z` | 그 지점을 바로 보게 돌리기 (박스 잡기 전) |
| `tp x y z` | 준비용 순간이동 (시간 측정에는 넣지 않는다) |
| `wait 초` / `grounded` | 대기 / 땅에 닿을 때까지 |
| `mark 이름` / `waitfor partnerLog 이름` | 봇끼리 신호 맞추기 |
| `waitfor y 높이` | 그 높이 이상에 서 있을 때까지 |
| `waitfor plat 이름 x z r` | 켜진 Z2 발판이 그 지점 근처에 올 때까지 |
| `waitfor platY 이름 y` / `platLow 이름 y` | Z2 발판 높이가 y 이상 / 이하일 때까지 |
| `waitfor z2red n` / `z2blue n` / `rope n` / `cp n` | Z2 단계, 밧줄 단계, 체크포인트 order |
| `waitfor partnerNear x z r` / `partnerIdle` | 상대 위치 / 상대 명령이 끝났을 때 |
| `log 메모` | 로그에 메모 남기기 |
| `cam red` / `cam blue` | 게임 카메라가 따라갈 몸 바꾸기 (전환이 끝날 때까지 2.5초 기다림) |
| `look x z [세로각]` | 지금 켜진 카메라가 그 지점을 바라보게 돌리기 (봇은 카메라를 안 돌림) |
| `shot 이름` | 게임 카메라 화면 저장 → 프로젝트 루트 `Logs/DuoPlaytest/<ShotFolder>/이름_red|blue.png` |
| `perf 이름 초` | 그동안 FPS·배치·삼각형·SetPass 평균을 `[Duo] PERF`로 기록 |
| `waitfor maze round n` / `maze room red\|blue n` / `maze credit` / `maze cleared` / `maze entered 비트` | Z5 미로 라운드 / 그 역할의 방 / 문 열기 기회 남음 / 통과 / 입장(1 = 레드, 2 = 블루, 3 = 둘 다) |
| `waitfor debrisClear` | Z7: 내 위쪽 20m 안에 굴러오는 물건이 없을 때 |
| `z6cross` | Z6 그네 6개를 건너 출구 발판까지. 다음 그네가 다가오면 뛰고, 죽으면 입구부터 다시 (제한 240초) |
| `z7climb` | Z7 오르막을 대피 홈을 따라 꼭대기까지. 롤러가 오면 옆으로 비키기만 하고 엎드리지 않는다(2026-12-09 사용자 결정). 홈에서는 위쪽이 비면 나선다. 밀리면 가까운 홈부터 다시 (제한 240초). 2026-12-09: 한 홈에 레드는 아래쪽·블루는 위쪽(±0.9m)에 서고, 블루는 레드가 8m 넘게 앞설 때까지 홈에서 기다린다(최대 12초). 낭떠러지 모서리에 매달리면 Space로 놓고 체크포인트부터 다시 |
| `z7gap` | Z7 오르막 아래 낭떠러지(z 309.4~312.4)를 뛰어넘는다. 매달리면 놓는다 |
| `g` | 놓기 키(G): 든 물건 내려놓기 (Z3 상자·방패) |
| `waitfor holding` / `z3slots n` / `z3open` | 내가 물건을 듦 / Z3 쌓는 칸에 상자 n개 이상 / Z3 방패가 꽂힘 |
| `z3escort 끝표시` | Z3: 방패를 든 내가 파트너를 지킨다. 파트너 자리로 3초 안에 불화살이 오면 그 줄 위, 파트너보다 발사대 쪽 1.2m에 서서 발사대를 본다. 제때 못 가는 화살은 쫓지 않고, 가는 길 앞 다른 줄에 곧 화살이 오면 멈춘다. 위협이 없으면 파트너 2m 뒤를 따라간다. 기절한 파트너는 깨우고, 방패를 놓치면 다시 줍는다. 상대 로그에 끝표시가 뜨면 끝 (제한 400초) |
| `waitfor arrowfree x z 초` | Z3: 점 (x,z)를 지나는 불화살 줄에 그 시간 안에 화살이 오지 않을 때 (방패 없이 줄을 건널 때). 발사 시각은 공유 시계로 계산 |
| `z3arrows on\|off` | Z3 불화살 발사대를 내 화면에서 켜고 끔 (경로만 볼 때. 기본 경로는 이제 켠 채로 간다) |

- Z5~Z8 이어서: `DuoPlaytestStage2Route.RunLate("Stage2_Z5Z8/r1", shots, waitPhaseE)`. Z5 경로는 지금 미로 배치로 자동 계산한다(블루가 열린 빨강 문으로 레드에게 합류 → 둘이 출구까지, 닫힌 문은 그 색 담당이 연다). 끝나는 신호는 `표시 phaseZ8`.
- Z0~Z8 한 번에: `DuoPlaytestStage2Route.RunAll("Stage2_eval/z0z8_r1")`.
- 한 번에 끝까지: `DuoPlaytestStage2Route.RunFull("Stage2_eval/r4")`. Z1 경로는 이웃한 안전 칸만 따라가도록 자동으로 계산한다. 끝나는 신호는 `표시 phaseE`.
- `Begin`이 `Application.runInBackground`를 켠다. 끄면 에디터 창이 포커스를 잃었을 때 봇이 거의 멈춘다.
- 큰 프레임 끊김(0.15초 이상)은 `프레임 끊김 dt=`로 기록된다.
- 관측대(탑뷰)는 범위에 마지막으로 들어온 한 명만 쓸 수 있다. 블루가 나중에 들어가 E를 누르게 한다.

`waitfor`의 제한 시간은 600초다. 다른 명령은 25초다.

## 구역별 명령 (2026-11-28 실측에 쓴 것)

### Z1 유리 다리
배치는 `GlassBridge.DebugLayout()`으로 읽는다. 칸 위치·줄 간격·틈은 씬에서 읽는다(`DuoPlaytestStage2Route.TileXZ`·`DeckLaunchZ`·`ArrivalLandZ`). 2026-12-09 기준: 5줄, 줄 사이·출발 바닥~첫 줄·마지막 줄~도착 바닥이 모두 2.45m 틈이라 **첫 칸도 뛰어 오르고**, 도착 바닥(z 46.4~)에는 z 47.4로 뛰어 내린다. 아래 예시는 옛 배치(6줄·걸어서 건넘) 기록이다.
- 시작할 때 주의: Play 직후 바로 봇을 시작하지 말고 플레이어가 생기고 2초쯤 지난 뒤 시작한다. 또 스크립트를 고친 뒤에는 컴파일이 끝난 것을 확인하고 Play에 들어간다. Play 중 재컴파일이 일어나면 공유 시계가 비어 그네·톱·용암탄·불화살이 멈추고 봇이 꼬인다(2026-12-09).

```
red : goto -7.2 20; goto <줄1 안전칸>; ... ; goto <줄6 안전칸>; goto -7.2 47 0.6
blue: goto -5.7 19; wait 1.2; (같은 경로)
```

### Z2 교대 발판
내가 내 발판을 밟으면 상대의 다음 발판이 켜지고, 상대의 지금 발판은 꺼진다. 그래서 상대가 대기석에 도착했다는 신호(`mark`)를 받은 뒤에 밟는다.

```
red : tp -8 2.2 63; goto -8 65.3 0.3; waitfor platLow R1_Vertical 2.35; goto -8 68 0.5; mark redOnR0; waitfor y 6.1; jumpto -12.4 70.4 0.5; mark redWS1;
      waitfor partnerLog blueWS2; waitfor plat R2_Horizontal -12 73 0.8; jumpto -12 73 0.6; waitfor plat R2_Horizontal -3 73 0.5; jumpto -2.1 75.4 0.5; mark redWS2;
      waitfor partnerLog blueWS3; jumpto -6 78 0.8; jumpto -9.3 80.4 0.5; mark redWS3;
      waitfor partnerLog blueWS4; waitfor platLow R4_Vertical 7.1; jumpto -10 83 0.6; waitfor y 10.8; jumpto -13.4 85.4 0.5; mark redWS4;
      waitfor partnerLog blueWS5; waitfor plat R5_Horizontal -12 88 0.8; jumpto -12 88 0.6; waitfor plat R5_Horizontal -3 88 0.5; jumpto -2.1 90.4 0.5; mark redWS5;
      waitfor partnerLog blueB6; jumpto -6 93 0.8; goto -6 98 0.6; mark redDeck
blue: tp 14 2.2 63; waitfor partnerLog redOnR0; goto 14 65.3 0.3; waitfor platLow Neutral_Entry_Lift 2.25; goto 14 68 0.5; waitfor y 6.2; jumpto 12.4 70.4 0.5; mark blueWS1;
      waitfor partnerLog redWS1; waitfor plat B2_Horizontal 12 73 0.8; jumpto 12 73 0.6; waitfor plat B2_Horizontal 3 73 0.5; jumpto 2.1 75.4 0.5; mark blueWS2;
      waitfor partnerLog redWS2; jumpto 6 78 0.8; jumpto 9.3 80.4 0.5; mark blueWS3;
      waitfor partnerLog redWS3; waitfor platLow B4_Vertical 7.1; jumpto 10 83 0.6; waitfor y 10.8; jumpto 13.4 85.4 0.5; mark blueWS4;
      waitfor partnerLog redWS4; waitfor plat B5_Horizontal 12 88 0.8; jumpto 12 88 0.6; waitfor plat B5_Horizontal 3 88 0.5; jumpto 2.1 90.4 0.5; mark blueWS5;
      waitfor partnerLog redWS5; jumpto 6 93 0.8; mark blueB6; goto 6 98 0.6; mark blueDeck
```

### Z3 창고
```
red : tp -36 6.2 97; goto -55.8 84.5 0.4; goto -55.8 85.6 0.25; face -55.8 90; mark redAt2; waitfor partnerLog blueAt2; e; wait 0.3; run 0 1 9; e;
      goto -50 84 0.5; goto -41 84 0.5; goto -41 86 0.3; goto -41.9 86 0.2; face -50 86; e; wait 0.3; run -1 0 6.9; e;
      goto -52 83.4 0.4; goto -55 83.4 0.3; goto -55 84.2 0.2; face -55 90; e; wait 0.3; run 0 1 9.5; e;
      goto -55.3 96.6 0.3; jumpto -55.3 99.3 0.5; jumpto -55.2 102 0.5; jumpto -55 105 0.5; goto -55 107.5 0.3; face -55 112; mark redReady; waitfor partnerLog blueUp;
      goto -55 104.5 0.4; goto -49 104.5 0.5; goto -40 105 0.5; goto -36 107.6 0.4; mark redWaiting; waitfor rope 3; goto -34.5 118 0.6
blue: tp -36 6.2 99; goto -54.2 84.5 0.4; goto -54.2 85.6 0.25; face -54.2 90; mark blueAt2; waitfor partnerLog redAt2; e; wait 0.3; run 0 1 9; e;
      goto -52 97 0.5; waitfor partnerLog redReady; goto -55.3 96.6 0.3; jumpto -55.3 99.3 0.5; jumpto -55.2 102 0.5; jumpto -55 104.6 0.5; jumpto -55 107.5 0.5; wait 0.3; jumpto -55 109 0.45; wait 0.8;
      prone on; wait 0.5; goto -55 112.8 0.3; prone off; jump; wait 1; mark blueUp;
      goto -64 126.5 0.8; goto -76 126.5 1.2; e; goto -64 126.5 0.8; goto -59 126.5 0.8; goto -40 114 1; goto -36 114.2 0.8; e; waitfor partnerLog redWaiting; e; waitfor rope 3; goto -34.5 118 0.6
```

주의할 점:
- `e`를 연달아 넣지 않는다. 이미 놓은 박스를 다시 잡는다.
- 밧줄은 미로 안에 있다. `Search_Partition_A`(x -62, z 110~124)는 북쪽 끝으로 돌아간다.
- 매달린 동료를 구할 때는 도착하고 한 박자 쉰 뒤 `e`를 누른다. 도착한 순간 누르면 실패한 적이 있다.

### Z5 거꾸로 문 미로 (2026-12-02)
- 문 열기는 문 가운데에서 **1.6m 앞**에 서서 `e`. 3m 이상 떨어지면 범위(3.4m, 가슴 높이 기준) 밖이다.
- 문을 지날 때는 둘이 같은 문으로 동시에 들지 않게 레드가 먼저, 블루가 `waitfor partnerLog`로 뒤따른다.
- 배치 확인: `FindAnyObjectByType<DoorMaze>().DebugDescribe()` (라운드·시드·출구·함정·기회·방).

### Z6 철 그네 · Z7 오르막
- 봇은 사람보다 점프 거리 맞추기가 서툴러 그네 2·3 사이에서 자주 떨어진다 (사람 손맛은 따로 확인).
- Z7은 가운데 ±3.9m 띠로만 물건이 굴러온다. 아래쪽은 가장자리 난간 옆이 안전하고, 위쪽(좁은 곳)은 대피 홈을 쓴다.
