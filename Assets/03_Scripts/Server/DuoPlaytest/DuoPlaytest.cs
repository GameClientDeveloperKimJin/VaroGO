#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HiddenPath.Stage2Z2;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // 한 에디터 2인 테스트 (에디터 전용, 오프라인 전용).
    // Play 중 DuoPlaytest.Begin()을 부르면 씬의 플레이어를 복제해 레드·블루 두 몸을 만들고, 둘 다 이 PC의 로컬로 판정받게 한다
    // (PlayerController.DebugRoleOverride). 두 몸 모두 봇이 입력을 넣는다 (PlayerInputReader.DebugDriven).
    // 명령은 DuoPlaytest.Run("red", "goto 0 20; jump; wait 1") 처럼 넣는다. 로그는 [Duo]로 시작한다.
    // 씬에는 아무것도 저장하지 않는다. Play를 멈추면 사라진다.
    public class DuoPlaytest : MonoBehaviour
    {
        public static DuoPlaytest Instance { get; private set; }

        public Bot Red { get; private set; }
        public Bot Blue { get; private set; }
        float startedAt;
        readonly List<string> events = new List<string>();
        string csvPath;

        // ---- 시작 ----
        public static string Begin(bool keyboardRed = false, string csv = null)
        {
            if (!Application.isPlaying) return "Play 중이 아님";
            if (GameServices.IsOnline) return "온라인에서는 쓰지 않음";
            if (Instance != null) return "이미 시작됨";
            PlayerController src = null;
            foreach (var p in PlayerController.All) if (p != null && p.IsLocal) { src = p; break; }
            if (src == null) return "로컬 플레이어 없음";

            Application.runInBackground = true; // 에디터 창이 포커스를 잃어도 봇이 멈추지 않게 (안 켜면 MCP 호출 때만 몇 프레임씩 돈다)
            var go = new GameObject("DuoPlaytest (runtime)");
            Instance = go.AddComponent<DuoPlaytest>();
            Instance.csvPath = csv;
            Instance.Setup(src, keyboardRed);
            return "OK";
        }

        static readonly BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        void Setup(PlayerController red, bool keyboardRed)
        {
            startedAt = Time.time;
            var pos = red.transform.position + red.transform.right * 1.5f;
            var copy = Instantiate(red.gameObject, pos, red.transform.rotation);
            copy.name = "Player_Stage2_Blue (Duo)";
            var blue = copy.GetComponent<PlayerController>();

            red.DebugRoleOverride = PlayerRole.A_Red;
            blue.DebugRoleOverride = PlayerRole.B_Blue;
            Red = new Bot(this, red, "red", !keyboardRed);
            Blue = new Bot(this, blue, "blue", true);

            // 온라인 규칙: 2단 박스는 두 명, 체크포인트는 두 명 모두 밟아야 저장
            var solo = typeof(Pushable).GetField("offlineSoloCounts", Any);
            foreach (var p in FindObjectsByType<Pushable>(FindObjectsSortMode.None)) solo?.SetValue(p, false);
            var cp = GameServices.Checkpoints;
            var both = cp != null ? cp.GetType().GetField("requireBoth", Any) : null;
            if (both != null) both.SetValue(cp, true);
            Log($"시작: 레드={Fmt(red.transform.position)} 블루={Fmt(pos)} 체크포인트 둘다필요={(both != null)}");
        }

        void LateUpdate()
        {
            // 복제본의 Start(SetLocal(true))가 카메라를 켠다 → 블루 카메라·오디오는 끈다
            if (Blue != null && !Blue.cameraOff)
            {
                var rigField = typeof(PlayerController).GetField("cameraRig", Any);
                var rig = rigField != null ? rigField.GetValue(Blue.player) as GameObject : null;
                if (rig != null && Blue.player.IsLocal) { rig.SetActive(false); Blue.cameraOff = true; }
                foreach (var l in Blue.player.GetComponentsInChildren<AudioListener>(true)) l.enabled = false;
            }
        }

        void Update()
        {
            Red?.Tick(Time.deltaTime);
            Blue?.Tick(Time.deltaTime);
            Watch();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (!string.IsNullOrEmpty(csvPath))
            {
                try { System.IO.File.WriteAllLines(csvPath, events); } catch (Exception e) { Debug.LogWarning("[Duo] CSV 저장 실패 " + e.Message); }
            }
        }

        // ---- 명령 ----
        public static string Run(string who, string script)
        {
            if (Instance == null) return "시작 안 됨";
            var b = who == "blue" ? Instance.Blue : Instance.Red;
            b.Enqueue(script);
            return $"{who} 대기 명령 {b.QueueCount}";
        }

        public static void Stop(string who = null)
        {
            if (Instance == null) return;
            if (who != "blue") Instance.Red.Clear();
            if (who != "red") Instance.Blue.Clear();
        }

        public static bool Idle => Instance == null || (Instance.Red.IsIdle && Instance.Blue.IsIdle);

        public float Elapsed => Time.time - startedAt;

        public void Log(string msg)
        {
            string line = $"{Elapsed:F2},{msg}";
            events.Add(line);
            Debug.Log($"[Duo] t={Elapsed:F2} {msg}");
        }

        public static string Fmt(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "({0:F2},{1:F2},{2:F2})", v.x, v.y, v.z);

        // ---- 상태 감시 (기록기) ----
        int lastCp = -2, lastGlassRound = -1, lastZ2Rev = -1, lastZ2R = -1, lastZ2B = -1, lastRope = -1;
        GlassBridge glass;
        Z2Sequence z2;
        RopeRescue rope;
        public int GlassFails { get; private set; }
        public int Z2Resets { get; private set; }

        void Watch()
        {
            // 큰 프레임 끊김 기록 (셰이더 준비 등). 움직이는 발판에서 떨어지는 원인을 찾을 때 쓴다
            if (Time.unscaledDeltaTime > 0.15f && Time.frameCount > 10) Log($"프레임 끊김 dt={Time.unscaledDeltaTime:F2}s 레드={Fmt(Red.player.transform.position)} 블루={Fmt(Blue.player.transform.position)}");
            var cp = GameServices.Checkpoints;
            if (cp != null && cp.ActiveOrder != lastCp) { lastCp = cp.ActiveOrder; Log($"체크포인트 활성 order={lastCp}"); }

            if (glass == null) glass = FindAnyObjectByType<GlassBridge>();
            if (glass != null)
            {
                int round = GlassRound(glass);
                if (round != lastGlassRound) { if (lastGlassRound > 0) GlassFails++; lastGlassRound = round; Log($"Z1 라운드={round}"); }
            }
            if (z2 == null) z2 = FindAnyObjectByType<Z2Sequence>();
            if (z2 != null)
            {
                if (z2.Revision != lastZ2Rev)
                {
                    bool reset = z2.RedIndex == 0 && z2.BlueIndex == 0 && z2.RedUsed == 0 && z2.BlueUsed == 0 && lastZ2Rev >= 0 && (lastZ2R > 0 || lastZ2B > 0);
                    if (reset) Z2Resets++;
                    lastZ2Rev = z2.Revision; lastZ2R = z2.RedIndex; lastZ2B = z2.BlueIndex;
                    Log($"Z2 {(reset ? "리셋" : "단계")} 빨강={z2.RedIndex} 파랑={z2.BlueIndex} 사용R={Convert.ToString(z2.RedUsed, 2)} 사용B={Convert.ToString(z2.BlueUsed, 2)}");
                }
            }
            if (rope == null) rope = FindAnyObjectByType<RopeRescue>();
            if (rope != null)
            {
                int s = RopeStage(rope);
                if (s != lastRope) { lastRope = s; Log($"Z3 밧줄 단계={s}"); }
            }
            // Z5~Z8 (2026-12-02)
            if (maze == null) maze = FindAnyObjectByType<DoorMaze>();
            var ms = maze != null ? maze.State : null;
            if (ms != null && ms.Ready)
            {
                string key = $"{ms.Round}/{ms.Credit}/{ms.MovedMask}/{ms.RoomRed}/{ms.RoomBlue}/{ms.EnteredMask}/{ms.Cleared}/{ms.OpenMask}";
                if (key != lastMaze)
                {
                    if (lastMazeRound > 0 && ms.Round != lastMazeRound) MazeFails++;
                    lastMaze = key; lastMazeRound = ms.Round;
                    Log($"Z5 라운드={ms.Round} 기회={(ms.Credit ? 1 : 0)} 이동={ms.MovedMask} 방=레드{ms.RoomRed}/블루{ms.RoomBlue} 입장={ms.EnteredMask} 열림={ms.OpenMask:X} 통과={ms.Cleared}");
                }
            }
            if (finale == null) finale = FindAnyObjectByType<MagicStoneFinale>();
            if (finale != null && !z8Cleared)
            {
                var goal = SwitchStates.ResolveGoal(finale.GoalObjectForDebug, null, finale);
                if (goal != null && goal.IsCleared) { z8Cleared = true; Log("Z8 두 사람 도착 → CLEAR"); }
            }
        }

        DoorMaze maze;
        MagicStoneFinale finale;
        string lastMaze;
        int lastMazeRound;
        bool z8Cleared;
        public int MazeFails { get; private set; }
        public DoorMaze Maze => maze != null ? maze : (maze = FindAnyObjectByType<DoorMaze>());

        public static int GlassRound(GlassBridge g) => (int)typeof(GlassBridge).GetField("localRound", Any).GetValue(g);
        public static long GlassLayout(GlassBridge g) => (long)typeof(GlassBridge).GetField("localLayout", Any).GetValue(g);
        public static int GlassBroken(GlassBridge g) => (int)typeof(GlassBridge).GetField("localBroken", Any).GetValue(g);
        public static int RopeStage(RopeRescue r) => (int)typeof(RopeRescue).GetField("localStage", Any).GetValue(r);

        public string Summary()
        {
            var sb = new StringBuilder();
            sb.Append($"경과={Elapsed:F1}s 체크포인트={lastCp} Z1실패={GlassFails} Z2리셋={Z2Resets} 밧줄={lastRope} Z5실패={MazeFails} Z8={(z8Cleared ? "CLEAR" : "-")} ");
            sb.Append($"레드 죽음={Red.Deaths} 블루 죽음={Blue.Deaths} 레드={Fmt(Red.player.transform.position)} 블루={Fmt(Blue.player.transform.position)}");
            return sb.ToString();
        }

        // ================= 봇 =================
        public class Bot
        {
            public readonly PlayerController player;
            public readonly string name;
            readonly DuoPlaytest owner;
            readonly PlayerInputReader reader;
            readonly bool driven;
            public bool cameraOff;
            readonly Queue<string> queue = new Queue<string>();
            string[] cmd;
            float cmdTime;
            float cmdTimeout;
            bool wasDead;
            bool jumpedThisCmd;
            bool proneOn;
            float dtLast;
            public int Deaths { get; private set; }

            public int QueueCount => queue.Count + (cmd != null ? 1 : 0);
            public bool IsIdle => cmd == null && queue.Count == 0;

            public Bot(DuoPlaytest owner, PlayerController p, string name, bool driven)
            {
                this.owner = owner;
                player = p;
                this.name = name;
                this.driven = driven;
                reader = p.GetComponent<PlayerInputReader>();
                if (reader != null) reader.DebugDriven = driven;
            }

            public void Enqueue(string script)
            {
                foreach (var part in script.Split(';'))
                {
                    var s = part.Trim();
                    if (s.Length > 0) queue.Enqueue(s);
                }
            }

            public void Clear()
            {
                queue.Clear();
                cmd = null;
                Send(Vector2.zero);
            }

            void Send(Vector2 move, bool jump = false, bool interact = false, bool held = false)
            {
                if (!driven || reader == null) return;
                reader.SetDebugInput(move, jump, interact, held, false, false);
                reader.SetDebugProne(proneOn);
            }

            static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

            Vector2 InputToward(Vector3 worldDir)
            {
                var field = typeof(PlayerController).GetField("cameraTransform", Any);
                var cam = field != null ? field.GetValue(player) as Transform : null;
                if (cam == null && Camera.main != null) cam = Camera.main.transform;
                Vector3 fwd = cam != null ? Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized : Vector3.forward;
                if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.ProjectOnPlane(cam.up, Vector3.up).normalized;
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                worldDir.y = 0f;
                if (worldDir.sqrMagnitude < 0.0001f) return Vector2.zero;
                worldDir.Normalize();
                return new Vector2(Vector3.Dot(worldDir, right), Vector3.Dot(worldDir, fwd));
            }

            float FlatDist(float x, float z)
            {
                var p = player.transform.position;
                return new Vector2(p.x - x, p.z - z).magnitude;
            }

            public void Tick(float dt)
            {
                if (player == null) return;
                bool dead = player.IsDead;
                if (dead && !wasDead) { Deaths++; owner.Log($"{name} 사망 위치={Fmt(player.transform.position)}"); }
                wasDead = dead;

                if (cmd == null)
                {
                    if (queue.Count == 0) { Send(Vector2.zero); return; }
                    var line = queue.Dequeue();
                    cmd = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    cmdTime = 0f;
                    cmdTimeout = 25f;
                    jumpedThisCmd = false;
                    owner.Log($"{name} ▶ {line}");
                }
                cmdTime += dt;
                dtLast = dt;
                bool done;
                try { done = Step(); }
                catch (Exception e) { owner.Log($"{name} 명령 오류 {string.Join(" ", cmd)}: {e.Message}"); done = true; }
                if (!done && cmdTime > cmdTimeout)
                {
                    owner.Log($"{name} ✖ 시간 초과 {string.Join(" ", cmd)} 위치={Fmt(player.transform.position)}");
                    done = true;
                }
                if (done) { cmd = null; Send(Vector2.zero); }
            }

            // true = 이 명령 끝
            bool Step()
            {
                var p = player.transform.position;
                switch (cmd[0])
                {
                    case "goto": // goto x z [허용거리]
                    {
                        float x = F(cmd[1]), z = F(cmd[2]);
                        float tol = cmd.Length > 3 ? F(cmd[3]) : 0.35f;
                        if (FlatDist(x, z) <= tol) { owner.Log($"{name} ✔ 도착 {Fmt(p)} {cmdTime:F2}s"); return true; }
                        Send(InputToward(new Vector3(x - p.x, 0f, z - p.z)));
                        return false;
                    }
                    case "jumpto": // jumpto x z [허용거리] : 달리며 바로 점프, 착지 후 도착까지 걷기
                    {
                        float x = F(cmd[1]), z = F(cmd[2]);
                        float tol = cmd.Length > 3 ? F(cmd[3]) : 0.4f;
                        bool jump = !jumpedThisCmd && player.IsGrounded;
                        if (jump) jumpedThisCmd = true;
                        if (jumpedThisCmd && cmdTime > 0.3f && player.IsGrounded && FlatDist(x, z) <= tol)
                        { owner.Log($"{name} ✔ 착지 {Fmt(p)} {cmdTime:F2}s"); return true; }
                        Send(InputToward(new Vector3(x - p.x, 0f, z - p.z)), jump);
                        return false;
                    }
                    case "run": // run dx dz 초 [점프시각] : 방향으로 계속 입력 (점프시각이 있으면 그때 점프)
                    {
                        var dir = new Vector3(F(cmd[1]), 0f, F(cmd[2]));
                        float secs = F(cmd[3]);
                        bool jump = cmd.Length > 4 && !jumpedThisCmd && cmdTime >= F(cmd[4]);
                        if (jump) jumpedThisCmd = true;
                        Send(InputToward(dir), jump);
                        return cmdTime >= secs;
                    }
                    case "jump":
                        Send(Vector2.zero, true);
                        return true;
                    case "prone": // prone on|off : 엎드리기 키를 누르고 있음/뗌
                        proneOn = cmd[1] == "on";
                        Send(Vector2.zero);
                        return true;
                    case "e": // 상호작용: 처음 한 프레임만 '눌림', 0.12초 동안 '누르고 있음' (탑뷰처럼 누르고 있는 값을 직접 읽는 장치가 놓치지 않게)
                        Send(Vector2.zero, false, cmdTime <= dtLast, true);
                        return cmdTime >= 0.12f;
                    case "face": // face x z : 그 지점을 바로 보게 돌린다 (밀기 잡기 전)
                    {
                        var d = new Vector3(F(cmd[1]) - p.x, 0f, F(cmd[2]) - p.z);
                        if (d.sqrMagnitude > 0.0001f) player.transform.rotation = Quaternion.LookRotation(d.normalized);
                        return true;
                    }
                    case "tp": // tp x y z (준비용 순간이동, 측정에는 쓰지 않음)
                        player.Teleport(new Vector3(F(cmd[1]), F(cmd[2]), F(cmd[3])), player.transform.rotation);
                        return true;
                    case "wait":
                        Send(Vector2.zero);
                        return cmdTime >= F(cmd[1]);
                    case "grounded":
                        Send(Vector2.zero);
                        return player.IsGrounded && cmdTime > 0.1f;
                    case "waitfor": // waitfor 조건... [시간 제한 60]
                        Send(Vector2.zero);
                        cmdTimeout = 600f;
                        return Condition(1);
                    case "mark": // mark 이름 : 상대 봇이 waitfor partnerLog 이름 으로 기다린다
                        Mark(cmd[1]);
                        return true;
                    case "log":
                        owner.Log($"{name} 메모: {string.Join(" ", cmd, 1, cmd.Length - 1)} 위치={Fmt(p)}");
                        return true;
                    case "cam": // cam red|blue : 게임 카메라가 따라갈 몸 (그 몸의 카메라 리그만 켠다). Cinemachine 전환이 끝날 때까지 2.5초 기다림
                        Send(Vector2.zero);
                        if (cmdTime <= dtLast) owner.UseCamera(cmd[1]);
                        return cmdTime >= 2.5f;
                    case "look": // look x z [세로각] : 지금 켜진 카메라가 그 지점을 바라보게 돌린다 (봇은 카메라를 안 돌리므로 평가 캡처용)
                    {
                        Send(Vector2.zero);
                        if (cmdTime <= dtLast) owner.LookAt(F(cmd[1]), F(cmd[2]), cmd.Length > 3 ? F(cmd[3]) : float.NaN);
                        return cmdTime >= 1.0f;
                    }
                    case "shot": // shot 이름 : 지금 게임 카메라 화면을 PNG로 (Logs/DuoPlaytest/<ShotFolder>/)
                        Send(Vector2.zero);
                        if (cmdTime < 0.4f) return false; // 카메라가 따라와 자리 잡을 때까지 잠깐
                        owner.Shot(cmd[1]);
                        return true;
                    case "perf": // perf 이름 초 : 그동안 FPS·배치·삼각형 평균
                    {
                        Send(Vector2.zero);
                        float secs = cmd.Length > 2 ? F(cmd[2]) : 5f;
                        if (cmdTime <= dtLast) owner.PerfBegin();
                        owner.PerfSample();
                        if (cmdTime < secs) return false;
                        owner.PerfEnd(cmd[1]);
                        return true;
                    }
                    case "z6cross": // Z6 그네 6개를 건너 출구 발판까지 (죽으면 입구부터 다시)
                        cmdTimeout = 240f;
                        return Z6Cross();
                    case "z7climb": // Z7 오르막을 대피 홈을 따라 꼭대기까지 (밀리면 가까운 홈부터 다시)
                        cmdTimeout = 240f;
                        return Z7Climb();
                    default:
                        owner.Log($"{name} 모르는 명령 {cmd[0]}");
                        return true;
                }
            }

            // ---- Z6 그네 건너기 ----
            IronSwing[] swings;
            int z6Next = -1;
            bool z6Air;
            float z6AirAt;

            IronSwing[] Swings()
            {
                if (swings == null)
                {
                    swings = FindObjectsByType<IronSwing>(FindObjectsSortMode.None);
                    Array.Sort(swings, (a, b) => a.transform.position.z.CompareTo(b.transform.position.z));
                }
                return swings;
            }

            bool OnDeck(IronSwing s)
            {
                var p = player.transform.position; var q = s.transform.position;
                return player.IsGrounded && Mathf.Abs(p.x - q.x) < 1.5f && Mathf.Abs(p.z - q.z) < 1.4f && p.y > q.y;
            }

            bool Z6Cross()
            {
                var p = player.transform.position;
                var sw = Swings();
                if (player.IsDead) { z6Next = -1; z6Air = false; Send(Vector2.zero); return false; }
                // 지금 어디에 있나 → 다음 목표
                if (z6Next < 0 || (player.IsGrounded && !z6Air))
                {
                    int on = -1;
                    for (int k = 0; k < sw.Length; k++) if (OnDeck(sw[k])) on = k;
                    if (on >= 0) z6Next = on + 1;
                    else if (player.IsGrounded && p.z < sw[0].transform.position.z - 2f) z6Next = 0;
                    else if (player.IsGrounded && p.z > sw[sw.Length - 1].transform.position.z + 3f && p.y > 8.5f) { owner.Log($"{name} ✔ Z6 건넘 {Fmt(p)} {cmdTime:F1}s"); return true; }
                }
                if (z6Next < 0) { Send(Vector2.zero); return false; } // 부활 직후 등 아직 어디인지 모름
                bool last = z6Next >= sw.Length;
                // 다음 발판의 뒤쪽 절반을 노린다. 마지막은 출구 발판 앞 가장자리 너머 (그네 6 앞 4.5m)
                Vector3 target = last ? new Vector3(0f, 9f, sw[sw.Length - 1].transform.position.z + 4.5f) : sw[z6Next].transform.position + new Vector3(0f, 0f, -0.5f);
                if (z6Air)
                {
                    Send(InputToward(target - p));
                    if (player.IsGrounded && cmdTime - z6AirAt > 0.25f) { z6Air = false; owner.Log($"{name} 착지 {Fmt(p)} 목표={(last ? "출구" : "그네" + (z6Next + 1))}"); }
                    return false;
                }
                if (!player.IsGrounded) { Send(Vector2.zero); return false; }
                // 지금 발판 앞쪽 가장자리로 다가가 기다린다
                float frontZ = z6Next == 0 ? sw[0].transform.position.z - 3.6f : sw[z6Next - 1].transform.position.z + 0.5f;
                float standX = z6Next == 0 ? sw[0].transform.position.x : sw[z6Next - 1].transform.position.x;
                var stand = new Vector3(standX, p.y, frontZ);
                var flat = new Vector2(target.x - p.x, target.z - p.z);
                bool reachable = flat.magnitude <= 4.2f && Mathf.Abs(target.x - p.x) < (last ? 3f : 1.2f) && target.y < p.y + 1.2f;
                if (reachable && (p - stand).sqrMagnitude < 1.5f)
                {
                    z6Air = true; z6AirAt = cmdTime;
                    Send(InputToward(target - p), true);
                    return false;
                }
                Send((new Vector2(stand.x - p.x, stand.z - p.z)).magnitude > 0.25f ? InputToward(stand - p) : Vector2.zero);
                return false;
            }

            // ---- Z7 오르막 ----
            static float TrapHalf(float z) => 12f - (z - 64f - 234f) * (12f - 4.25f) / 60f;
            int z7Next = -1;

            // 내 앞(위) 가까운 구간에 굴러오는 물건이 없는가 (물건은 계속 나오므로 '전부 없음'은 오지 않는다)
            bool DebrisClear(float fromZ, float range = 20f)
            {
                foreach (var d in FindObjectsByType<RollingDebris>(FindObjectsSortMode.None))
                    if (d.Active && d.transform.position.z > fromZ && d.transform.position.z < fromZ + range) return false;
                return true;
            }

            bool Z7Climb()
            {
                var p = player.transform.position;
                float side = name == "red" ? -1f : 1f;
                if (player.IsDead) { z7Next = -1; Send(Vector2.zero); return false; }
                if (p.z > 360f && p.y > 20f && player.IsGrounded) { owner.Log($"{name} ✔ Z7 꼭대기 {Fmt(p)} {cmdTime:F1}s"); return true; }
                // 목표: 지금 위치보다 앞의 첫 대피 홈 (k=0..5: z 303..353), 마지막은 꼭대기
                if (z7Next < 0 || (z7Next < 6 && p.z > 303f + 10f * z7Next + 1.5f) || (z7Next > 0 && p.z < 303f + 10f * (z7Next - 1) - 3f))
                {
                    z7Next = 6;
                    for (int k = 0; k < 6; k++) if (p.z < 303f + 10f * k - 1.5f) { z7Next = k; break; }
                }
                Vector3 goal;
                bool inRefuge = Mathf.Abs(p.x) > TrapHalf(p.z) + 0.2f;
                // 홈 발판은 서로 떨어져 있다 → 홈에서 나설 때는 먼저 같은 높이의 오르막 가장자리로 들어온다
                var inward = new Vector3(side * (TrapHalf(p.z) - 0.8f), p.y, p.z);
                if (z7Next < 6)
                {
                    float zk = 303f + 10f * z7Next;
                    var refuge = new Vector3(side * (TrapHalf(zk) + 1.2f), p.y, zk);
                    var edge = new Vector3(side * (TrapHalf(zk) - 0.8f), p.y, zk);
                    // 가장자리를 따라 오른 뒤 홈으로 들어간다. 홈에서는 위가 비어야 나선다
                    if (inRefuge && Mathf.Abs(p.z - zk) < 1.8f)
                    {
                        if (!DebrisClear(p.z - 2f)) { Send(Vector2.zero); return false; }
                        z7Next++;
                        return false;
                    }
                    if (inRefuge) goal = inward;
                    else goal = Mathf.Abs(p.z - zk) < 1.2f ? refuge : edge;
                }
                else
                {
                    if (inRefuge) { if (!DebrisClear(p.z - 2f)) { Send(Vector2.zero); return false; } goal = inward; }
                    else goal = (p.z < 356f) ? new Vector3(side * 1.5f, p.y, 357f) : new Vector3(side * 1.5f, p.y, 362f);
                }
                Send(InputToward(goal - p));
                return false;
            }

            bool Condition(int i)
            {
                switch (cmd[i])
                {
                    case "z2red": return owner.z2 != null && owner.z2.RedIndex >= (int)F(cmd[i + 1]);
                    case "z2blue": return owner.z2 != null && owner.z2.BlueIndex >= (int)F(cmd[i + 1]);
                    case "rope": return owner.rope != null && RopeStage(owner.rope) >= (int)F(cmd[i + 1]);
                    case "cp": return GameServices.Checkpoints != null && GameServices.Checkpoints.ActiveOrder >= (int)F(cmd[i + 1]);
                    case "partnerNear": // partnerNear x z r
                    {
                        var other = this == owner.Red ? owner.Blue : owner.Red;
                        var q = other.player.transform.position;
                        return new Vector2(q.x - F(cmd[i + 1]), q.z - F(cmd[i + 2])).magnitude <= F(cmd[i + 3]);
                    }
                    case "partnerIdle":
                    {
                        var other = this == owner.Red ? owner.Blue : owner.Red;
                        return other.IsIdle;
                    }
                    case "partnerLog": return owner.HasMark(cmd[i + 1]);
                    case "maze": // maze round n | maze room red|blue n | maze credit | maze cleared | maze entered n(비트)
                    {
                        var m = owner.Maze != null ? owner.Maze.State : null;
                        if (m == null || !m.Ready) return false;
                        switch (cmd[i + 1])
                        {
                            case "round": return m.Round >= (int)F(cmd[i + 2]);
                            case "room": return (cmd[i + 2] == "blue" ? m.RoomBlue : m.RoomRed) == (int)F(cmd[i + 3]);
                            case "credit": return m.Credit;
                            case "cleared": return m.Cleared;
                            case "entered": return (m.EnteredMask & (int)F(cmd[i + 2])) == (int)F(cmd[i + 2]);
                        }
                        throw new Exception("모르는 maze 조건 " + cmd[i + 1]);
                    }
                    case "debrisClear": return DebrisClear(player.transform.position.z - 2f);
                    case "y": return player.transform.position.y >= F(cmd[i + 1]) && player.IsGrounded; // 내 발 높이 이상에 서 있음
                    case "plat": // plat 이름 x z r : 켜진 Z2 발판이 그 지점 근처
                    case "platY": // platY 이름 y : 켜진 Z2 발판 높이 이상
                    case "platLow": // platLow 이름 y : 켜진 Z2 발판 높이 이하
                    {
                        foreach (var zp in FindObjectsByType<Z2Platform>(FindObjectsSortMode.None))
                        {
                            if (zp.name != cmd[i + 1] || !zp.IsActive) continue;
                            if (zp.role != PlayerRole.None && zp.role != player.Role) continue;
                            var q = zp.transform.position;
                            if (cmd[i] == "platY") { if (q.y >= F(cmd[i + 2])) return true; }
                            else if (cmd[i] == "platLow") { if (q.y <= F(cmd[i + 2])) return true; }
                            else if (new Vector2(q.x - F(cmd[i + 2]), q.z - F(cmd[i + 3])).magnitude <= F(cmd[i + 4])) return true;
                        }
                        return false;
                    }
                    default: throw new Exception("모르는 조건 " + cmd[i]);
                }
            }
        }

        // ---- 평가용: 카메라 바꾸기 · 화면 캡처 · 성능 ----
        public static string ShotFolder = "Stage2_eval/r1";
        string camOwner = "red";

        GameObject Rig(PlayerController p)
        {
            var f = typeof(PlayerController).GetField("cameraRig", Any);
            return f != null ? f.GetValue(p) as GameObject : null;
        }

        public void UseCamera(string who)
        {
            var redRig = Rig(Red.player); var blueRig = Rig(Blue.player);
            Blue.cameraOff = true; // LateUpdate가 다시 끄지 않게
            if (redRig) redRig.SetActive(who != "blue");
            if (blueRig) blueRig.SetActive(who == "blue");
            camOwner = who == "blue" ? "blue" : "red";
            Log($"카메라 → {camOwner}");
        }

        public void LookAt(float x, float z, float pitch)
        {
            var owner = camOwner == "blue" ? Blue.player : Red.player;
            var rig = Rig(owner);
            if (rig == null) return;
            var orbType = Type.GetType("Unity.Cinemachine.CinemachineOrbitalFollow, Unity.Cinemachine");
            var orb = orbType != null ? rig.GetComponent(orbType) : null;
            if (orb == null) { Log("look: OrbitalFollow 없음"); return; }
            var p = owner.transform.position;
            float yaw = Mathf.Atan2(x - p.x, z - p.z) * Mathf.Rad2Deg;
            SetAxis(orbType, orb, "HorizontalAxis", yaw);
            if (!float.IsNaN(pitch)) SetAxis(orbType, orb, "VerticalAxis", pitch);
            Log($"카메라 방향 yaw={yaw:F0}" + (float.IsNaN(pitch) ? "" : $" pitch={pitch:F0}"));
        }

        static void SetAxis(Type t, Component orb, string field, float value)
        {
            var f = t.GetField(field);
            object axis = f.GetValue(orb);
            var vf = axis.GetType().GetField("Value");
            vf.SetValue(axis, value);
            f.SetValue(orb, axis);
        }

        public void Shot(string name)
        {
            var cam = Camera.main;
            if (cam == null) { Log("캡처 실패: Main Camera 없음"); return; }
            int w = 1600, h = 900;
            var lods = FindObjectsByType<LODGroup>(FindObjectsSortMode.None);
            foreach (var l in lods) l.ForceLOD(0);
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            var prevTarget = cam.targetTexture;
            cam.targetTexture = rt; cam.Render(); cam.targetTexture = prevTarget;
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            foreach (var l in lods) l.ForceLOD(-1);
            string dir = System.IO.Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName, "Logs", "DuoPlaytest", ShotFolder);
            System.IO.Directory.CreateDirectory(dir);
            string file = System.IO.Path.Combine(dir, $"{name}_{camOwner}.png");
            System.IO.File.WriteAllBytes(file, tex.EncodeToPNG());
            Destroy(tex);
            Log($"캡처 {name}_{camOwner}.png");
        }

        int perfFrames; float perfTime; double perfBatches, perfTris, perfSetPass;
        public void PerfBegin() { perfFrames = 0; perfTime = 0; perfBatches = perfTris = perfSetPass = 0; }
        public void PerfSample()
        {
            perfFrames++; perfTime += Time.unscaledDeltaTime;
            perfBatches += UnityEditor.UnityStats.batches; perfTris += UnityEditor.UnityStats.triangles; perfSetPass += UnityEditor.UnityStats.setPassCalls;
        }
        public void PerfEnd(string name)
        {
            if (perfFrames == 0) return;
            Log($"PERF {name} fps={perfFrames / Mathf.Max(perfTime, 0.001f):F1} 배치={perfBatches / perfFrames:F0} 삼각형={perfTris / perfFrames:F0} setpass={perfSetPass / perfFrames:F0} 카메라={camOwner}");
        }

        // 봇끼리 맞추는 표시: "mark 이름" 명령 대신 Run 스크립트에서 Mark를 쓴다
        readonly HashSet<string> marks = new HashSet<string>();
        public bool HasMark(string m) => marks.Contains(m);
        public static void Mark(string m) { if (Instance != null) { Instance.marks.Add(m); Instance.Log("표시 " + m); } }
    }
}
#endif
