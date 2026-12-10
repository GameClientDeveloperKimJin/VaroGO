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
            if (Instance != null) return "이미 시작됨";
            if (GameServices.IsOnline) return BeginOnline();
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

        // ================= 온라인 2인 (MPPM, 2026-12-03) =================
        // 에디터마다 자기 로컬 캐릭터 하나만 봇이 움직인다. 상대 캐릭터는 읽기만 한다.
        // 상대 역할에 보낸 명령(Run)과 표시(Mark)는 같은 PC의 %TEMP%/varogo_duo/ 파일로 주고받는다.
        // 메인에서 경로 함수(RunFull·RunLate 등)를 부르면 내 몫은 바로, 상대 몫은 script_<역할>.txt로 간다.
        public static bool Online { get; private set; }
        public string LocalName => localName;
        string localName = "red";
        public static string DuoDir => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "varogo_duo");
        static string MarksFile => System.IO.Path.Combine(DuoDir, "marks.txt");
        static string ScriptFile(string who) => System.IO.Path.Combine(DuoDir, "script_" + who + ".txt");
        long scriptVersion;
        float nextPoll, nextProbe;
        readonly HashSet<string> fileMarks = new HashSet<string>();

        // 메인 에디터가 테스트 시작 전에 부른다 (지난 표시·명령 지우기)
        public static void ResetOnlineFiles()
        {
            System.IO.Directory.CreateDirectory(DuoDir);
            foreach (var f in new[] { MarksFile, ScriptFile("red"), ScriptFile("blue") }) if (System.IO.File.Exists(f)) System.IO.File.Delete(f);
        }

        static string BeginOnline()
        {
            PlayerController local = null, remote = null;
            foreach (var p in PlayerController.All) { if (p == null) continue; if (p.IsLocal) local = p; else remote = p; }
            if (local == null || remote == null) return "온라인: 두 캐릭터가 아직 없음";
            Application.runInBackground = true;
            System.IO.Directory.CreateDirectory(DuoDir);
            Online = true;
            var go = new GameObject("DuoPlaytest (online)");
            Instance = go.AddComponent<DuoPlaytest>();
            var me = Instance;
            me.startedAt = Time.time;
            bool iAmRed = local.Role == PlayerRole.A_Red;
            me.localName = iAmRed ? "red" : "blue";
            me.camOwner = me.localName;
            me.Red = new Bot(me, iAmRed ? local : remote, "red", iAmRed);
            me.Blue = new Bot(me, iAmRed ? remote : local, "blue", !iAmRed);
            // 지금 파일에 있는 명령은 이전 것 → 버전만 기억하고 실행하지 않는다
            string old;
            me.scriptVersion = ReadScriptVersion(ScriptFile(me.localName), out old);
            me.Log("온라인 시작: 나=" + me.localName + " 레드=" + Fmt(me.Red.player.transform.position) + " 블루=" + Fmt(me.Blue.player.transform.position));
            return "OK";
        }

        static long ReadScriptVersion(string file, out string script)
        {
            script = null;
            try
            {
                if (!System.IO.File.Exists(file)) return 0;
                var text = System.IO.File.ReadAllText(file);
                int nl = text.IndexOf('\n'); if (nl < 0) return 0;
                long v; if (!long.TryParse(text.Substring(0, nl).Trim(), out v)) return 0;
                script = text.Substring(nl + 1);
                return v;
            }
            catch (System.IO.IOException) { return -1; } // 쓰는 중 → 다음에 다시
        }

        void PollOnline()
        {
            if (Time.unscaledTime < nextPoll) return;
            nextPoll = Time.unscaledTime + 0.25f;
            string script;
            long v = ReadScriptVersion(ScriptFile(localName), out script);
            if (v > 0 && v != scriptVersion && script != null)
            {
                scriptVersion = v;
                var me = localName == "red" ? Red : Blue;
                me.Enqueue(script);
                Log(localName + " 명령 받음 (파일, " + script.Length + "자)");
            }
            try
            {
                if (System.IO.File.Exists(MarksFile))
                {
                    var lines = System.IO.File.ReadAllLines(MarksFile);
                    // "!reset" 줄: 메인이 구역 시험을 새로 시작함 → 그 전 표시는 버린다 (2026-12-06, 이전 회차 표시로 바로 통과 처리되던 문제)
                    int resets = 0, from = 0;
                    for (int i = 0; i < lines.Length; i++) if (lines[i].Trim() == ResetLine) { resets++; from = i + 1; }
                    if (resets != seenResets) { seenResets = resets; fileMarks.Clear(); marks.Clear(); Log("표시 초기화 받음"); }
                    for (int i = from; i < lines.Length; i++) { var m = lines[i].Trim(); if (m.Length > 0 && fileMarks.Add(m)) Log("표시 받음 " + m); }
                }
            }
            catch (System.IO.IOException) { }
        }

        // Z2 디졸브 대조용 (2026-12-10): 켜졌거나 녹는 중인 발판만 "R2:켜짐시각/디졸브값"
        static readonly FieldInfo Z2DissolveField = typeof(Z2Platform).GetField("lastDissolve", BindingFlags.Instance | BindingFlags.NonPublic);
        static void ProbeZ2Fade(StringBuilder sb, string tag, Z2Platform[] list)
        {
            if (list == null) return;
            for (int i = 0; i < list.Length; i++)
            {
                var pl = list[i]; if (pl == null) continue;
                float d = Z2DissolveField != null ? (float)Z2DissolveField.GetValue(pl) : -1f;
                if (!pl.IsActive && (d >= 0.999f || d < 0f)) continue;
                sb.Append(string.Format(CultureInfo.InvariantCulture, " {0}{1}:{2:F2}/{3:F2}", tag, i, pl.ActivatedAt, d));
            }
        }

        // 2초마다 상태 한 줄: 두 에디터 로그를 게임 시계(clock)로 맞대어 비교한다
        void Probe()
        {
            if (Time.unscaledTime < nextProbe) return;
            nextProbe = Time.unscaledTime + 2f;
            var sb = new StringBuilder();
            double clock = GameServices.Clock != null ? GameServices.Clock.Now : -1;
            sb.Append(string.Format(CultureInfo.InvariantCulture, "[Probe] {0} clock={1:F2} 레드={2} 블루={3}", localName, clock, Fmt(Red.player.transform.position), Fmt(Blue.player.transform.position)));
            var cp = GameServices.Checkpoints; sb.Append(" cp=" + (cp != null ? cp.ActiveOrder : -9));
            if (glass != null) sb.Append(" z1=" + GlassRound(glass) + "/" + GlassLayout(glass) + "/" + GlassBroken(glass));
            if (z2 != null)
            {
                sb.Append(" z2=" + z2.RedIndex + "/" + z2.BlueIndex + "/" + z2.Revision);
                ProbeZ2Fade(sb, "R", z2.redPlatforms); ProbeZ2Fade(sb, "B", z2.bluePlatforms);
            }
            if (Z7RefugeLayout.Instance != null) sb.Append(" z7홈=" + Z7RefugeLayout.Instance.Applied);
            if (rope != null) sb.Append(" z3=" + RopeStage(rope));
            var ms = Maze != null ? Maze.State : null;
            if (ms != null && ms.Ready) sb.Append(" z5=" + ms.Round + "/" + ms.Seed + "/" + ms.Snap.PackRooms.ToString("X") + "/" + ms.Snap.PackFlags.ToString("X") + "/" + ms.Snap.Keys + "/" + ms.Snap.Spent + "/" + ms.Snap.Clues.ToString("X"));
            var dc = FindAnyObjectByType<DebrisCourse>();
            if (dc != null && dc.State != null)
            {
                sb.Append(" z7=" + dc.State.ActiveMask.ToString("X"));
                foreach (var d in FindObjectsByType<RollingDebris>(FindObjectsSortMode.None))
                    if (d.Active) sb.Append(" " + d.name.Replace("_Pool_", "#") + Fmt(d.transform.position));
            }
            if (z8Cleared) sb.Append(" z8=CLEAR");
            ProbeZ3(sb);
            Debug.Log(sb.ToString());
        }

        // Z3 (2026-12-09 온라인 시험): 든 물건·윗몸 자세·손까지 거리·엎드림, 칸·꽂힘·문 높이
        Z3Armory z3a; Transform z3door; bool z3looked;
        void ProbeZ3(StringBuilder sb)
        {
            if (!z3looked) { z3looked = true; z3a = FindAnyObjectByType<Z3Armory>(); var d = GameObject.Find("Rope_Door"); if (d != null) z3door = d.transform.Find("VisualPivot") ?? d.transform; }
            if (z3a == null) return;
            foreach (var r in new[] { Red, Blue })
            {
                var pl = r.player; if (pl == null) continue;
                CarryItem held = null;
                foreach (var it in CarryItem.All) if (it != null && it.Holder == pl.Role) held = it;
                var an = pl.GetComponentInChildren<Animator>();
                string st = "-";
                if (an != null && an.layerCount > 1)
                {
                    var info = an.GetCurrentAnimatorStateInfo(1);
                    st = info.IsName("CarryShield") ? "Shield" : info.IsName("CarryBox") ? "Box" : info.IsName("CarryHold") ? "Hold" : "-";
                }
                float gap = -1f;
                if (held != null && pl.LeftHandBone != null)
                {
                    Vector3 hand = held is CarryCrate && pl.RightHandBone != null ? (pl.LeftHandBone.position + pl.RightHandBone.position) * 0.5f : pl.LeftHandBone.position;
                    gap = Vector3.Distance(held.transform.position, hand);
                }
                // 3-B 온라인 시험: 애니 Speed(원격 캐릭터 걷는 모습, 20번)·발밑 물체·든 방패 겉모습 크기(17번)
                float spd = an != null && an.runtimeAnimatorController != null ? an.GetFloat("Speed") : -1f;
                string under = Physics.Raycast(pl.transform.position + Vector3.up * 0.3f, Vector3.down, out var uh, 1.0f, ~0, QueryTriggerInteraction.Ignore) && uh.collider.transform.root != pl.transform.root ? uh.collider.name : "-";
                string shieldSize = "";
                if (held is CarryShield)
                {
                    Bounds b = default; bool has = false;
                    foreach (var rd in held.GetComponentsInChildren<Renderer>()) { if (!rd.enabled) continue; if (!has) { b = rd.bounds; has = true; } else b.Encapsulate(rd.bounds); }
                    var firstRd = held.GetComponentInChildren<Renderer>();
                    if (has) shieldSize = " 방패크기=" + Fmt(b.size) + " 배율=" + (firstRd != null ? Fmt(firstRd.transform.lossyScale) : "-");
                }
                sb.Append(string.Format(CultureInfo.InvariantCulture, " {0}[{1} {2} 엎드림={3} 손={4:F2} 속도={5:F2} 발밑={6}{7}]", r == Red ? "R" : "B", held != null ? held.name : "-", st, pl.IsProne ? 1 : 0, gap, spd, under, shieldSize));
            }
            sb.Append(" 놓임=");
            foreach (var c in FindObjectsByType<CarryCrate>(FindObjectsSortMode.None))
                if (z3a.PlacedPose(c, out var cp, out var cr)) sb.Append(string.Format(CultureInfo.InvariantCulture, "{0}@({1:F2},{2:F2},{3:F2}/{4:F0}),", c.name.Replace("Crate_", ""), cp.x, cp.y, cp.z, cr.eulerAngles.y));
            sb.Append(" 꽂힘=" + (z3a.IsOn ? 1 : 0));
            if (z3door != null) sb.Append(" 문y=" + z3door.position.y.ToString("F2", CultureInfo.InvariantCulture));
        }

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
            if (!Online && Blue != null && !Blue.cameraOff)
            {
                var rigField = typeof(PlayerController).GetField("cameraRig", Any);
                var rig = rigField != null ? rigField.GetValue(Blue.player) as GameObject : null;
                if (rig != null && Blue.player.IsLocal) { rig.SetActive(false); Blue.cameraOff = true; }
                foreach (var l in Blue.player.GetComponentsInChildren<AudioListener>(true)) l.enabled = false;
            }
        }

        void Update()
        {
            // 접속이 끊겨 캐릭터가 사라지면 봇을 끝낸다 (2026-12-03: 끊긴 뒤 MissingReferenceException 반복)
            if ((Red != null && Red.player == null) || (Blue != null && Blue.player == null)) { Debug.Log("[Duo] 캐릭터가 사라져 봇 종료"); Destroy(gameObject); return; }
            if (Online) PollOnline();
            Red?.Tick(Time.deltaTime);
            Blue?.Tick(Time.deltaTime);
            Watch();
            if (Online) Probe();
            ProbeArrows();
        }

        // 21번 원인 확인(2026-12-10): 상대 캐릭터 줍기·놓기를 이 화면에서 프레임마다 본다. 글자 상태가 바뀌거나 상자 겉모습이 움직이면 한 줄
        string cwLast; float cwLastY = float.NaN;
        void CarryWatch(PlayerController p)
        {
            var held = p.HeldItem;
            var an = p.GetComponentInChildren<Animator>();
            string clip = "-";
            if (an != null && an.runtimeAnimatorController != null)
            {
                var ci = an.GetCurrentAnimatorClipInfo(0);
                if (ci.Length > 0) clip = ci[0].clip.name;
                if (an.IsInTransition(0)) { var ni = an.GetNextAnimatorClipInfo(0); if (ni.Length > 0) clip += ">" + ni[0].clip.name; }
            }
            CarryCrate crate = held as CarryCrate; float best = 9f;
            if (crate == null)
                foreach (var it in CarryItem.All)
                    if (it is CarryCrate c) { float d = Vector3.Distance(c.transform.position, p.transform.position); if (d < best) { best = d; crate = c; } }
            float vy = float.NaN; string holder = "-";
            if (crate != null)
            {
                var vis = crate.transform.Find("Visual");
                vy = (vis != null ? vis : crate.transform).position.y - p.transform.position.y;
                holder = crate.Holder.ToString();
            }
            string s = $"든것={(held != null ? held.name : "null")} 듦={p.IsCarrying} 손닿음={p.HandReachedItem} 애니={clip} 상자={(crate != null ? crate.name : "-")} Holder={holder}";
            bool moved = !float.IsNaN(vy) && (float.IsNaN(cwLastY) || Mathf.Abs(vy - cwLastY) > 0.04f);
            if (s == cwLast && !moved) return;
            cwLast = s; cwLastY = vy;
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "[CarryWatch] t={0:F3} {1} 겉모습높이={2:F2}", Time.time, s, vy));
        }

        // 3-B 온라인 시험(2026-12-10): Z3 발사대마다 새 발사(시작 시각이 바뀜)를 받으면 한 줄. 방장 [Z3] 화살 지휘 로그와 시각으로 짝을 맞춘다
        Z3ArrowDirector arrowDir; float arrowLookAt; readonly float[] arrowKeys = new float[16];
        void ProbeArrows()
        {
            if (arrowDir == null)
            {
                if (Time.unscaledTime < arrowLookAt) return;
                arrowLookAt = Time.unscaledTime + 2f;
                arrowDir = FindAnyObjectByType<Z3ArrowDirector>();
                if (arrowDir == null) return;
            }
            int n = Mathf.Min(arrowDir.Count, arrowKeys.Length);
            for (int i = 0; i < n; i++)
            {
                if (!arrowDir.Shot(i, out var s) || s.w == 0f || s.w == arrowKeys[i]) continue;
                arrowKeys[i] = s.w;
                var l = arrowDir.Launcher(i);
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "[Probe] 화살 {0} {1}({2}) 좌우={3:F1} 위아래={4:F1} 날림={5:F1} 시각={6:F2} 지금={7:F2}",
                    localName, l != null ? l.name : "?", i, s.x, s.y, s.z, s.w, GameServices.Clock != null ? GameServices.Clock.Now : -1));
            }
        }

        void OnDestroy()
        {
            if (Instance == this) { Instance = null; Online = false; }
            if (!string.IsNullOrEmpty(csvPath))
            {
                try { System.IO.File.WriteAllLines(csvPath, events); } catch (Exception e) { Debug.LogWarning("[Duo] CSV 저장 실패 " + e.Message); }
            }
        }

        // ---- 명령 ----
        public static string Run(string who, string script)
        {
            if (Instance == null) return "시작 안 됨";
            if (Online && who != Instance.localName)
            {
                // 상대 에디터의 봇에게: 버전(시각) + 명령을 파일로
                System.IO.Directory.CreateDirectory(DuoDir);
                var tmp = ScriptFile(who) + ".tmp";
                System.IO.File.WriteAllText(tmp, DateTime.Now.Ticks + "\n" + script);
                if (System.IO.File.Exists(ScriptFile(who))) System.IO.File.Delete(ScriptFile(who));
                System.IO.File.Move(tmp, ScriptFile(who));
                Instance.Log(who + " 명령 보냄 (파일, " + script.Length + "자)");
                return who + " -> 파일";
            }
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
        float nextZ2Watch;
        RopeRescue rope;
        public int GlassFails { get; private set; }
        bool lastHints;
        readonly Dictionary<PlayerController, bool> hangState = new Dictionary<PlayerController, bool>();

        static string GlassTints(GlassBridge g)
        {
            var red = new List<string>(); var blue = new List<string>();
            foreach (var r in g.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.name.StartsWith("Glass_R") || r.name.EndsWith("_Hint") || r.sharedMaterial == null) continue;
                string m = r.sharedMaterial.name;
                if (m.Contains("Red")) red.Add(r.name.Substring(6));
                else if (m.Contains("Blue")) blue.Add(r.name.Substring(6));
            }
            red.Sort(); blue.Sort();
            return $"빨강칸=[{string.Join(",", red)}] 파랑칸=[{string.Join(",", blue)}] 배치={GlassLayout(g)}";
        }
        public int Z2Resets { get; private set; }

        void Watch()
        {
            // 큰 프레임 끊김 기록 (셰이더 준비 등). 움직이는 발판에서 떨어지는 원인을 찾을 때 쓴다
            if (Time.unscaledDeltaTime > 0.15f && Time.frameCount > 10 && Red?.player != null && Blue?.player != null) Log($"프레임 끊김 dt={Time.unscaledDeltaTime:F2}s 레드={Fmt(Red.player.transform.position)} 블루={Fmt(Blue.player.transform.position)}");
            var cp = GameServices.Checkpoints;
            if (cp != null && cp.ActiveOrder != lastCp) { lastCp = cp.ActiveOrder; Log($"체크포인트 활성 order={lastCp}"); }

            if (glass == null) glass = FindAnyObjectByType<GlassBridge>();
            if (glass != null)
            {
                int round = GlassRound(glass);
                if (round != lastGlassRound) { if (lastGlassRound > 0) GlassFails++; lastGlassRound = round; Log($"Z1 라운드={round}"); }
                // 2026-12-04: 탑뷰를 켜고 끌 때 이 PC에서 빨강/파랑 유리로 물든 칸 (역할별로 자기 색만 물들어야 함)
                if (glass.HintsVisible != lastHints)
                {
                    lastHints = glass.HintsVisible;
                    Log($"[Glass] 탑뷰 {(lastHints ? "켬" : "끔")} 내역할={SwitchStates.LocalRole} " + GlassTints(glass));
                }
            }
            // 2026-12-04: 로컬 몸 매달림 시작·끝 (Z1 가짜 칸 낙하는 매달리면 안 됨)
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal) continue;
                bool h = p.IsHanging;
                if (!hangState.TryGetValue(p, out bool was) || was != h)
                {
                    if (hangState.ContainsKey(p) || h) Log($"매달림 {(h ? "시작" : "끝")} {p.Role} {Fmt(p.transform.position)}");
                    hangState[p] = h;
                }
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
                var sn = ms.Snap; // 기획 v1.0 (2026-12-06)
                string key = $"{ms.Round}/{sn.PackRooms}/{sn.PackFlags}/{sn.PackWarps}/{sn.Keys}/{sn.Spent}/{sn.Clues}";
                if (key != lastMaze)
                {
                    if (lastMazeRound > 0 && ms.Round != lastMazeRound) MazeFails++; // 막힘 → 새 배치
                    lastMaze = key; lastMazeRound = ms.Round;
                    Log($"Z5 라운드={ms.Round} 열린색={sn.Open} 열쇠={sn.Inventory}(주움 {sn.Keys:X}/씀 {sn.Spent}) 방=레드{sn.RoomA}/블루{sn.RoomB} 입장={sn.Entered} 순간이동={sn.WarpA}/{sn.WarpB} 단서={sn.Clues:X} 봉인={sn.Unlocked} 포털={sn.Portal} 통과={sn.Cleared} 막힘={sn.Stuck}");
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
        public int TotalDeaths => (Red != null ? Red.Deaths : 0) + (Blue != null ? Blue.Deaths : 0);
        public DoorMaze Maze => maze != null ? maze : (maze = FindAnyObjectByType<DoorMaze>());

        // 온라인이면 공유 상태(Net) 값을 쓰는 속성으로 읽는다 (local* 필드는 오프라인 전용 — 2026-12-03 방장에서 0으로 찍히던 문제)
        public static int GlassRound(GlassBridge g) => (int)typeof(GlassBridge).GetProperty("Round", Any).GetValue(g);
        public static long GlassLayout(GlassBridge g) => (long)typeof(GlassBridge).GetProperty("Layout", Any).GetValue(g);
        public static int GlassBroken(GlassBridge g) => (int)typeof(GlassBridge).GetProperty("Broken", Any).GetValue(g);
        // 온라인이면 공유 상태 값을 쓰는 Stage 속성으로 읽는다 (localStage는 오프라인 전용 — 2026-12-03 온라인에서 0으로 보여 봇이 멈춤)
        public static int RopeStage(RopeRescue r) => (int)typeof(RopeRescue).GetProperty("Stage", Any).GetValue(r);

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
            float cmdTimeoutOverride = -1f; // 명령 끝 "~초" (2026-12-09): 시간 제한을 직접 준다. waitfor는 넘으면 이 봇을 멈춘다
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

            // "@clear" = 지금까지 쌓인 명령과 하던 명령을 버림 (다시 보낼 때 맨 앞에)
            public void Enqueue(string script)
            {
                foreach (var part in script.Split(';'))
                {
                    var s = part.Trim();
                    if (s == "@clear") { Clear(); owner.Log($"{name} 명령 비움"); continue; }
                    if (s.Length > 0) queue.Enqueue(s);
                }
            }

            // 표시 이름 꼬리: 같은 구간을 다시 보낼 때 예전 표시와 섞이지 않게 (marksuffix #1)
            public string suffix = "";

            public void Clear()
            {
                queue.Clear();
                cmd = null;
                Send(Vector2.zero);
            }

            void Send(Vector2 move, bool jump = false, bool interact = false, bool held = false)
            {
                if (!driven || reader == null) return;
                // 22번 (2026-12-10): 손에 방패를 들었으면 나를 노린 불화살이 곧 올 때 그쪽을 보고 멈춰 받는다 (모든 명령 공통)
                if (player != null && !player.IsProne && player.CarriedItem is CarryShield && !jump)
                {
                    float selfEta = ArrowEta(player.transform.position, 0.9f, out var selfThreat, out var selfDir, true);
                    if (selfThreat != null && selfEta < 1.0f && selfEta > -0.1f)
                    {
                        player.transform.rotation = Quaternion.LookRotation(-selfDir);
                        move = Vector2.zero;
                    }
                }
                reader.SetDebugInput(move, jump, interact, held, false, false);
                if (proneOn && !reader.ProneHeld) pronePressAt = Time.time; // 이번에 누름이 들어감 → 바로 또 누르지 않게
                reader.SetDebugProne(proneOn);
                // 엎드리기는 토글 키다: 원하는 상태와 실제(IsProne)가 다르면 한 번 누른다 (2026-12-09: 누름/뗌으로만 보내 상태가 뒤집혀
                // Z7에서 엎드리려 할 때 일어서고, 걸을 때 엎드린 채 기어 롤러에 맞았다 — 기절 38번 중 26번)
                if (player != null && proneOn != player.IsProne && Time.time - pronePressAt > 0.35f)
                {
                    pronePressAt = Time.time;
                    reader.SetDebugProne(false); reader.SetDebugProne(true);
                    if (!proneOn) reader.SetDebugProne(false);
                }
            }
            float pronePressAt = -10f;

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
                if (dead && !wasDead)
                {
                    Deaths++; owner.Log($"{name} 사망 위치={Fmt(player.transform.position)}");
                    // 죽으면 하던 이동은 끝낸다 (부활한 자리에서 예전 목표로 다시 걸어가지 않게. 복합 명령 z6cross·z7climb는 스스로 처리)
                    if (cmd != null && (cmd[0] == "goto" || cmd[0] == "jumpto" || cmd[0] == "run")) { owner.Log($"{name} 사망으로 이동 취소 {string.Join(" ", cmd)}"); cmd = null; Send(Vector2.zero); }
                }
                wasDead = dead;

                if (cmd == null)
                {
                    if (queue.Count == 0) { Send(Vector2.zero); return; }
                    var line = queue.Dequeue();
                    cmd = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    cmdTime = 0f;
                    cmdTimeout = 25f;
                    cmdTimeoutOverride = -1f;
                    if (cmd.Length > 1 && cmd[cmd.Length - 1].StartsWith("~"))
                    {
                        cmdTimeoutOverride = F(cmd[cmd.Length - 1].Substring(1));
                        Array.Resize(ref cmd, cmd.Length - 1);
                    }
                    jumpedThisCmd = false;
                    burstDone = 0;
                    owner.Log($"{name} ▶ {line}");
                }
                cmdTime += dt;
                dtLast = dt;
                bool done;
                try { done = Step(); }
                catch (Exception e) { owner.Log($"{name} 명령 오류 {string.Join(" ", cmd)}: {e.Message}"); done = true; }
                if (!done && cmdTime > (cmdTimeoutOverride >= 0f ? cmdTimeoutOverride : cmdTimeout))
                {
                    bool stop = cmdTimeoutOverride >= 0f && cmd[0] == "waitfor";
                    owner.Log($"{name} ✖ 시간 초과 {string.Join(" ", cmd)} 위치={Fmt(player.transform.position)}" + (stop ? " — 이 봇 중단" : ""));
                    if (stop) queue.Clear();
                    done = true;
                }
                if (done) { cmd = null; Send(Vector2.zero); }
            }

            int burstDone; float awMax, awSum; int awN; // burst·animwatch 진행 값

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
                    case "z3arrows": // z3arrows on|off — Z3 불화살 발사대를 내 화면에서 켜고 끔 (봇은 방패로 호위를 못 해서 경로 시험 때만 끔. 막기·맞기는 따로 시험)
                        foreach (var l in UnityEngine.Object.FindObjectsByType<ArrowLauncher>(FindObjectsInactive.Include, FindObjectsSortMode.None)) l.enabled = cmd[1] == "on";
                        Send(Vector2.zero);
                        return true;
                    case "g": // 놓기 키(G): 든 물건 내려놓기 (Z3 상자·방패). 내려놓는 동작이 끝날 때까지 1.2초
                        if (cmdTime <= dtLast && reader != null) reader.DebugDrop();
                        Send(Vector2.zero);
                        return cmdTime >= 1.2f;
                    case "face": // face x z : 그 지점을 바로 보게 돌린다 (밀기 잡기 전)
                    {
                        var d = new Vector3(F(cmd[1]) - p.x, 0f, F(cmd[2]) - p.z);
                        if (d.sqrMagnitude > 0.0001f) player.transform.rotation = Quaternion.LookRotation(d.normalized);
                        return true;
                    }
                    case "stunhit": // 롤러에 맞은 것처럼 (Z7 둘 다 기절 시험): 0 무시 / 1 기절 / 2 체크포인트
                        owner.Log($"{name} 롤러 맞음 처리 결과={player.RollerHit()} 위치={Fmt(p)}");
                        return true;
                    case "refugeswap": // Z7 대피 홈 배치 바꾸기를 이 PC에서 요청 (비방장 → 방장 RPC 시험, 2026-12-10)
                    {
                        var dcs = FindAnyObjectByType<DebrisCourse>();
                        if (dcs != null && dcs.State != null) { owner.Log($"{name} 홈 배치 바꾸기 요청 (지금 {dcs.State.RefugeLayout})"); dcs.State.RequestRefugeSwap(); }
                        else owner.Log($"{name} 홈 배치 바꾸기: DebrisCourse 상태 없음");
                        return true;
                    }
                    case "z2watch": // z2watch 초 : 0.05초마다 Z2 디졸브 값 한 줄 ([Z2W] clock …) — 두 에디터 대조용 (2026-12-10)
                    {
                        Send(Vector2.zero);
                        if (Time.unscaledTime >= owner.nextZ2Watch && owner.z2 != null)
                        {
                            owner.nextZ2Watch = Time.unscaledTime + 0.05f;
                            var wsb = new StringBuilder();
                            wsb.Append(string.Format(CultureInfo.InvariantCulture, "[Z2W] {0} clock={1:F3}", owner.localName, GameServices.Clock != null ? GameServices.Clock.Now : -1));
                            ProbeZ2Fade(wsb, "R", owner.z2.redPlatforms); ProbeZ2Fade(wsb, "B", owner.z2.bluePlatforms);
                            Debug.Log(wsb.ToString());
                        }
                        return cmdTime >= F(cmd[1]);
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
                        Mark(cmd[1] + suffix);
                        return true;
                    case "marksuffix": // marksuffix [꼬리] : 이후 mark·partnerLog 이름 뒤에 붙인다 (비우면 없음)
                        suffix = cmd.Length > 1 ? cmd[1] : "";
                        return true;
                    case "log":
                        owner.Log($"{name} 메모: {string.Join(" ", cmd, 1, cmd.Length - 1)} 위치={Fmt(p)}");
                        return true;
                    case "cam": // cam red|blue : 게임 카메라가 따라갈 몸 (그 몸의 카메라 리그만 켠다). Cinemachine 전환이 끝날 때까지 2.5초 기다림
                        if (Online) return true; // 온라인: 에디터마다 자기 카메라
                        Send(Vector2.zero);
                        if (cmdTime <= dtLast) owner.UseCamera(cmd[1]);
                        return cmdTime >= 2.5f;
                    case "role": // role red|blue : 마법 오브젝트를 그 역할 시점으로 보이게 한다 (한 에디터 평가 캡처용, 오프라인만)
                    {
                        if (Online) return true;
                        Send(Vector2.zero);
                        if (GameServices.Role is OfflineRoleProvider rp) rp.SetRole(cmd[1] == "blue" ? PlayerRole.B_Blue : PlayerRole.A_Red);
                        return true;
                    }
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
                    case "burst": // burst 이름 장수 간격 : 간격(초)마다 바로 캡처 (움직임 연속 확인, 3-B 온라인 시험)
                    {
                        Send(Vector2.zero);
                        int n = (int)F(cmd[2]); float gap = Mathf.Max(0.01f, F(cmd[3]));
                        int want = Mathf.Min(n, Mathf.FloorToInt(cmdTime / gap) + 1);
                        if (burstDone < want) { owner.Shot($"{cmd[1]}_{burstDone:D2}"); burstDone++; } // 한 프레임에 한 장
                        return burstDone >= n;
                    }
                    case "waitclock": // waitclock T : 공유 시계가 T가 될 때까지 (두 에디터가 같은 게임 시각에 찍게)
                        Send(Vector2.zero);
                        cmdTimeout = 600f;
                        return GameServices.Clock != null && GameServices.Clock.Now >= F(cmd[1]);
                    case "animwatch": // animwatch 초 : 이 화면에서 본 상대 캐릭터 애니 Speed 최대·평균 (원격 걷는 모습, 20번)
                    {
                        Send(Vector2.zero);
                        if (cmdTime <= dtLast) { awMax = 0f; awSum = 0f; awN = 0; }
                        var other = this == owner.Red ? owner.Blue : owner.Red;
                        var an = other != null && other.player != null ? other.player.GetComponentInChildren<Animator>() : null;
                        if (an != null && an.runtimeAnimatorController != null) { float v = an.GetFloat("Speed"); awMax = Mathf.Max(awMax, v); awSum += v; awN++; }
                        if (cmdTime < F(cmd[1])) return false;
                        owner.Log($"{name} 상대 애니 Speed 최대={awMax:F2} 평균={(awN > 0 ? awSum / awN : 0f):F2} ({awN}프레임) 상대 위치={(other != null && other.player != null ? Fmt(other.player.transform.position) : "-")}");
                        return true;
                    }
                    case "carrywatch": // carrywatch 초 : 이 화면에서 본 상대의 줍기·놓기 (상대 HeldItem·애니 클립·가까운 상자 Holder·겉모습 높이), 바뀔 때마다 한 줄 (21번 원인 확인)
                    {
                        Send(Vector2.zero);
                        cmdTimeout = F(cmd[1]) + 5f;
                        var other = this == owner.Red ? owner.Blue : owner.Red;
                        if (other != null && other.player != null) owner.CarryWatch(other.player);
                        return cmdTime >= F(cmd[1]);
                    }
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
                    case "z7gap": // Z7 오르막 아래 낭떠러지를 뛰어넘는다 (오르막 쪽에 착지하면 끝)
                        if (player.IsDead) { Send(Vector2.zero); return false; }
                        return !Z7Gap(player.transform.position);
                    case "z7climb": // Z7 오르막을 대피 홈을 따라 꼭대기까지 (밀리면 가까운 홈부터 다시)
                        cmdTimeout = 240f;
                        return Z7Climb();
                    case "z3escort": // z3escort 끝표시 : 방패를 든 내가 파트너를 따라다니며, 파트너 자리로 오는 불화살 줄을 막아 선다 (상대 로그에 끝표시가 뜨면 끝)
                        cmdTimeout = 400f;
                        return Z3Escort(cmd[1]);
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
                return player.IsGrounded && Mathf.Abs(p.x - q.x) < 1.6f && Mathf.Abs(p.z - q.z) < 1.5f && p.y > q.y;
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
                    else if (player.IsGrounded && p.z > sw[sw.Length - 1].transform.position.z + 3f && p.y > 9.85f) { owner.Log($"{name} ✔ Z6 건넘 {Fmt(p)} {cmdTime:F1}s"); return true; }
                }
                if (z6Next < 0) { Send(Vector2.zero); return false; } // 부활 직후 등 아직 어디인지 모름
                bool last = z6Next >= sw.Length;
                // 다음 발판의 뒤쪽 절반을 노린다. 마지막은 출구 발판 앞 가장자리 너머 (그네 6 앞 4.5m)
                // 2026-12-09: 발판이 사람을 싣지 않는다 → 뛸 때는 착지할 때(약 0.75초 뒤)의 발판 자리를 노리고, 서 있을 때는 발판을 계속 따라 걷는다
                const float AirTime = 0.75f;
                float lead = z6Air ? Mathf.Max(0f, AirTime - (cmdTime - z6AirAt)) : AirTime;
                Vector3 target = last ? new Vector3(0f, 10.35f, sw[sw.Length - 1].transform.position.z + 4.5f) : sw[z6Next].PositionAt(sw[z6Next].LocalTime + lead) + new Vector3(0f, 0f, -0.5f);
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
                bool reachable = flat.magnitude <= 4.2f && Mathf.Abs(target.x - p.x) < (last ? 3f : 1.0f) && target.y < p.y + 1.2f;
                if (reachable && Mathf.Abs(p.z - stand.z) < 0.6f && Mathf.Abs(p.x - stand.x) < 1.2f)
                {
                    z6Air = true; z6AirAt = cmdTime;
                    Send(InputToward(target - p), true);
                    return false;
                }
                Send((new Vector2(stand.x - p.x, stand.z - p.z)).magnitude > 0.1f ? InputToward(stand - p) : Vector2.zero);
                return false;
            }

            // ---- Z7 오르막 ----
            static float TrapHalf(float z) => 12f - (z - 78.4f - 234f) * (12f - 4.25f) / 60f; // 2026-12-09 Z6 확장: Z7 전체 z +14.4, y +1.35
            int z7Next = -1;

            // 내 앞(위) 가까운 구간에 굴러오는 물건이 없는가 (물건은 계속 나오므로 '전부 없음'은 오지 않는다)
            bool DebrisClear(float fromZ, float range = 20f)
            {
                foreach (var d in FindObjectsByType<RollingDebris>(FindObjectsSortMode.None))
                    if (d.Active && d.transform.position.z > fromZ && d.transform.position.z < fromZ + range) return false;
                return true;
            }

            float refugeSince = -1f; bool dodging;
            public int z7Dodges, z7Prones, z7Refuges, z7Stuns, z7Wakes;
            float wakePressAt = -10f; bool wasStunned;

            // 2026-12-04 기절(롤러): 구출 QTE 중이면 링이 성공 구간에 올 때 E. 내가 기절이면 기다린다. 파트너가 기절이면 옆으로 가서 E로 깨운다.
            // 처리했으면 true (이번 프레임 다른 행동 안 함)
            // 파트너도 꼭대기에 왔거나(또는 죽어서 처음으로) 이 구역에 없으면 true
            bool PartnerDoneZ7()
            {
                var other = this == owner.Red ? owner.Blue : owner.Red;
                if (other == null || other.player == null) return true;
                var q = other.player.transform.position;
                return q.z > 369.4f || q.z < 294.4f;
            }

            bool Z7Stun(Vector3 p)
            {
                if (player.IsStunned && !wasStunned) z7Stuns++;
                wasStunned = player.IsStunned;
                if (player.TryGetRescueQteView(out var v))
                {
                    bool press = v.Outcome == 0 && v.MyResult == 0 && v.Progress >= v.Target;
                    Send(Vector2.zero, false, press, press);
                    return true;
                }
                if (player.IsStunned) { proneOn = false; Send(Vector2.zero); return true; }
                var other = this == owner.Red ? owner.Blue : owner.Red;
                if (other == null || other.player == null || !other.player.IsStunned) return false;
                proneOn = false;
                var q = other.player.transform.position;
                var to = new Vector3(q.x - p.x, 0f, q.z - p.z);
                if (to.magnitude > 1.5f) { Send(InputToward(to)); return true; }
                if (cmdTime - wakePressAt > 1f) { wakePressAt = cmdTime; z7Wakes++; Send(Vector2.zero, false, true, true); }
                else Send(Vector2.zero);
                return true;
            }
            // 2026-12-09 오르막 아래 낭떠러지(z 309.4~312.4): 체크포인트 쪽에서 달려 뛰어넘는다. 건너는 중이면 true (떨어지면 부활 뒤 다시)
            float hangJumpAt = -10f;
            bool Z7Gap(Vector3 p)
            {
                // 낭떠러지 모서리에 매달리면(뛰기가 짧았을 때) Space로 손을 놓고 떨어져 체크포인트에서 다시 (2026-12-09: 매달린 채 수백 초 멈춰 있었다)
                if (player.IsHanging && p.z > 308f && p.z < 314f)
                {
                    bool j = cmdTime - hangJumpAt > 0.6f; if (j) { hangJumpAt = cmdTime; owner.Log($"{name} Z7 낭떠러지에 매달림 → 놓기 {Fmt(p)}"); }
                    proneOn = false; Send(Vector2.zero, j); return true;
                }
                if (p.z >= 313.9f || (p.z >= 312.7f && player.IsGrounded)) return false;
                proneOn = false;
                float tx = Mathf.Clamp(p.x, -4f, 4f);
                bool jump = player.IsGrounded && p.z > 308.9f && p.z < 309.7f;
                Send(InputToward(new Vector3(tx - p.x, 0f, 1.5f)), jump);
                return true;
            }

            bool Z7Climb()
            {
                // 2026-12-02 재설계: 폭 ±5m 통로, 대피 홈 k=0..5 (z 317.4+10k), 짝수 왼쪽·홀수 오른쪽 (홈 안 x ±5~7.5).
                // 굴러오는 물건이 가까우면 옆으로 비킨다(봇은 엎드리지 않음, 2026-12-09). 홈에서는 위가 비면 나선다.
                var p = player.transform.position;
                float lane = name == "red" ? -0.8f : 0.8f;
                if (player.IsDead) { z7Next = -1; proneOn = false; Send(Vector2.zero); return false; }
                if (Z7Stun(p)) return false;
                if (Z7Gap(p)) return false;
                if (p.z > 374.4f && p.y > 21.35f && player.IsGrounded && !PartnerDoneZ7()) { Send(Vector2.zero); return false; } // 먼저 올라왔으면 파트너를 기다린다 (기절하면 내려가 깨움)
                if (p.z > 374.4f && p.y > 21.35f && player.IsGrounded) { proneOn = false; owner.Log($"{name} ✔ Z7 꼭대기 {Fmt(p)} {cmdTime:F1}s 비키기={z7Dodges} 엎드림={z7Prones} 홈={z7Refuges} 기절={z7Stuns} 깨우기E={z7Wakes}"); z7Dodges = z7Prones = z7Refuges = z7Stuns = z7Wakes = 0; return true; }
                // 2026-12-10: 홈은 배치(A/B)에 따라 3곳만 열린다 → 지금 열린 홈 목록(z 순)을 읽는다
                var refuges = Z7Refuges();
                int nRef = refuges.Count;
                if (z7Next > nRef) z7Next = -1; // 배치가 바뀌어 수가 달라짐
                if (z7Next < 0 || (z7Next < nRef && p.z > refuges[z7Next].x + 2.5f) || (z7Next > 0 && z7Next <= nRef && p.z < refuges[z7Next - 1].x - 3f))
                {
                    z7Next = nRef;
                    for (int k = 0; k < nRef; k++) if (p.z < refuges[k].x + 1.5f) { z7Next = k; break; }
                }
                bool inRefuge = Mathf.Abs(p.x) > 5.1f;
                // 피하기 세 가지 (기획 2026-12-03): 움직여 비키기 · 엎드리기 · 홈으로 숨기.
                // 통로에서 앞(위) 8m 안에 내 줄로 오는 물건이 있으면: 3m 넘게 떨어져 있고 옆이 비면 옆으로 비키고, 아니면 엎드린다
                bool danger = false; float dodgeX = 0f;
                if (!inRefuge)
                    foreach (var d in FindObjectsByType<RollingDebris>(FindObjectsSortMode.None))
                    {
                        if (!d.Active) continue; var dp = d.transform.position;
                        float half = d.transform.localScale.x * 0.5f + 1.6f;
                        if (dp.z > p.z - 1f && dp.z < p.z + 8f && Mathf.Abs(dp.x - p.x) < half)
                        {
                            danger = true;
                            float side = dp.x > p.x ? -1f : 1f, tx = dp.x + side * (half + 0.4f);
                            if (dp.z > p.z + 3f && Mathf.Abs(tx) < 4.4f) dodgeX = tx;
                            break;
                        }
                    }
                if (danger && dodgeX != 0f) { proneOn = false; if (!dodging) z7Dodges++; dodging = true; Send(InputToward(new Vector3(dodgeX - p.x, 0f, 0f))); return false; }
                dodging = false;
                // 2026-12-09 사용자 결정: Z7 봇은 엎드리지 않는다(필요 없을 때도 자꾸 엎드려 느려짐) — 못 비키면 그냥 계속 오른다
                proneOn = false;
                Vector3 goal;
                if (z7Next < nRef)
                {
                    float zk = refuges[z7Next].x, side = refuges[z7Next].y;
                    // 홈(앞뒤 4m)에 둘이 나란히: 레드는 아래쪽, 블루는 위쪽을 노린다 (2026-12-09: 둘 다 가운데를 노려 입구에서 밀치며 오래 멈췄다)
                    float zt = zk + (name == "red" ? -0.9f : 0.9f);
                    if (inRefuge && Mathf.Abs(p.z - zk) < 2f && Mathf.Sign(p.x) == side)
                    {
                        // 홈에서는 최대 5초만 기다린다 (물건이 계속 오면 나가서 비키거나 엎드림)
                        if (refugeSince < 0f) { refugeSince = cmdTime; z7Refuges++; }
                        if (!DebrisClear(p.z - 2f, 14f) && cmdTime - refugeSince < 5f) { Send(Vector2.zero); return false; }
                        // 블루는 레드보다 홈 하나 뒤에서 간다: 같이 나가 같은 롤러에 둘 다 기절 → 둘 다 체크포인트가 가장 큰 손해 (2026-12-09 시험).
                        // 레드가 8m 넘게 앞서거나 쓰러졌으면 나간다 (최대 12초)
                        if (name == "blue" && cmdTime - refugeSince < 12f)
                        {
                            var lead = owner.Red != null ? owner.Red.player : null;
                            if (lead != null && !lead.IsDead && !lead.IsStunned && lead.transform.position.z < p.z + 8f && lead.transform.position.z > p.z - 3f) { Send(Vector2.zero); return false; }
                        }
                        refugeSince = -1f;
                        z7Next++;
                        return false;
                    }
                    if (inRefuge) goal = new Vector3(Mathf.Sign(p.x) * 4.2f, p.y, p.z);           // 홈에서 통로로 나선다
                    else if (Mathf.Abs(p.z - zt) < 0.8f && Mathf.Abs(p.x - side * 4.2f) < 1.5f) goal = new Vector3(side * 6.4f, p.y, zt); // 홈 안으로
                    else goal = new Vector3(side * 4.2f, p.y, zt);                                       // 다음 홈 입구로 (비스듬히 가로지름)
                }
                else
                {
                    if (inRefuge) goal = new Vector3(Mathf.Sign(p.x) * 4.2f, p.y, p.z);
                    else goal = (p.z < 370.4f) ? new Vector3(lane, p.y, 371.4f) : new Vector3(lane, p.y, 376.4f);
                }
                Send(InputToward(goal - p));
                return false;
            }

            // 지금 열린 Z7 대피 홈 (x = 홈 가운데 z, y = 쪽 -1 왼쪽 / 1 오른쪽), z 순. 배치 컴포넌트가 없으면 옛 6곳
            static List<Vector2> Z7Refuges()
            {
                var list = new List<Vector2>();
                var layout = Z7RefugeLayout.Instance;
                if (layout != null) foreach (var t in layout.OpenRefuges()) list.Add(new Vector2(t.position.z, Mathf.Sign(t.position.x)));
                else for (int k = 0; k < 6; k++) list.Add(new Vector2(317.4f + 10f * k, k % 2 == 0 ? -1f : 1f));
                return list;
            }

            // ---- Z3 불화살 (2026-12-09) ----
            // 발사 시각은 공유 시계 + 어긋남으로 정해져 미리 계산할 수 있다 (ArrowLauncher.Update와 같은 식)
            static ArrowLauncher[] z3Launchers; static float z3LaunchersAt = -10f;
            static ArrowLauncher[] Launchers()
            {
                if (z3Launchers == null || Time.time - z3LaunchersAt > 2f) { z3Launchers = FindObjectsByType<ArrowLauncher>(FindObjectsSortMode.None); z3LaunchersAt = Time.time; }
                return z3Launchers;
            }

            // 발 위치 pt에 다음 화살이 닿기까지 남은 시간(초). 화살 길에서 lateral 넘게 떨어진 곳, (checkHeight면) 화살 높이에서 벗어난 몸은 빼고 가장 이른 것. 없으면 무한대
            // 22번(2026-12-10): 조준 방식 발사대는 이미 정해진 발사(예고·비행 중)만 안다. dir = 그 화살의 수평 방향
            static float ArrowEta(Vector3 pt, float lateral, out ArrowLauncher who, bool checkHeight = false, ArrowLauncher except = null) => ArrowEta(pt, lateral, out who, out _, checkHeight, except);
            static float ArrowEta(Vector3 pt, float lateral, out ArrowLauncher who, out Vector3 dir, bool checkHeight = false, ArrowLauncher except = null)
            {
                who = null; dir = Vector3.forward; float best = float.PositiveInfinity;
                if (GameServices.Clock == null) return best;
                foreach (var l in Launchers())
                {
                    if (l == null || l == except || !l.isActiveAndEnabled) continue;
                    if (!l.NextShot(out var d3, out float range, out float fireIn)) continue;
                    Vector3 o = l.Muzzle;
                    var dh = new Vector3(d3.x, 0f, d3.z);
                    float hl = dh.magnitude;
                    if (hl < 0.05f) continue;
                    var d = dh / hl;
                    var rel = new Vector3(pt.x - o.x, 0f, pt.z - o.z);
                    float s = Vector3.Dot(rel, d);   // 수평 거리
                    float u = s / hl;                 // 화살 길 위 거리
                    if (s < 0f || u > range) continue;
                    if ((rel - d * s).magnitude > lateral) continue;
                    float ay = o.y + d3.y * u;        // 그 자리 화살 높이
                    if (checkHeight && (pt.y + 0.3f - l.HitRadius > ay || pt.y + 1.5f + l.HitRadius < ay)) continue;
                    float eta = fireIn + u / l.Speed;
                    if (eta < -0.15f) { if (l.IsAimed) continue; eta += l.Period; }
                    if (eta < best) { best = eta; who = l; dir = d; }
                }
                return best;
            }

            int escortGuards; ArrowLauncher escortLast; float escortPickAt = -10f;
            // 방패를 든 내가 파트너를 지킨다: 파트너 자리로 3초 안에 화살이 오면 그 줄 위, 파트너보다 발사대 쪽 1.2m에 서서 발사대를 본다.
            // 위협이 없으면 파트너 2m 뒤를 따라간다. 내가 기절하면 기다리고 파트너가 기절하면 깨운다(Z7Stun). 방패를 놓치면 다시 줍는다.
            bool Z3Escort(string endMark)
            {
                var p = player.transform.position;
                if (owner.HasMark(endMark + suffix)) { owner.Log($"{name} ✔ 호위 끝 {cmdTime:F1}s 막아 선 횟수={escortGuards}"); escortGuards = 0; escortLast = null; return true; }
                if (player.IsDead) { Send(Vector2.zero); return false; }
                if (Z7Stun(p)) return false;
                var other = this == owner.Red ? owner.Blue : owner.Red;
                if (other == null || other.player == null) { Send(Vector2.zero); return false; }

                if (!(player.CarriedItem is CarryShield))
                {
                    CarryShield near = null; float nd = float.MaxValue;
                    foreach (var it in CarryItem.All)
                        if (it is CarryShield s && s.Pickable) { float dd = (s.transform.position - p).sqrMagnitude; if (dd < nd) { nd = dd; near = s; } }
                    if (near == null) { Send(Vector2.zero); return false; }
                    var to = near.transform.position - p; to.y = 0f;
                    if (to.magnitude > 1.1f) { Send(InputToward(to)); return false; }
                    player.transform.rotation = Quaternion.LookRotation(to.sqrMagnitude > 0.0001f ? to.normalized : player.transform.forward);
                    bool press = cmdTime - escortPickAt > 1.5f;
                    if (press) { escortPickAt = cmdTime; owner.Log($"{name} 호위: 방패 다시 줍기 {Fmt(p)}"); }
                    Send(Vector2.zero, false, press, press);
                    return false;
                }

                var r = other.player.transform.position;
                // 22번: 나를 노린 화살이 곧 오면 그 자리에서 발사대 쪽을 보고 방패로 받는다
                float selfEta = ArrowEta(p, 0.9f, out var selfThreat, out var selfDir, true);
                if (selfThreat != null && selfEta < 1.2f)
                {
                    if (selfThreat != escortLast) { escortLast = selfThreat; escortGuards++; owner.Log($"{name} 호위: 나를 노린 {selfThreat.name} 막음 남은 {selfEta:F2}s"); }
                    player.transform.rotation = Quaternion.LookRotation(-selfDir);
                    Send(Vector2.zero);
                    return false;
                }
                float eta = ArrowEta(r, 1.5f, out var threat, out var d, true);
                if (threat != null && eta < 3f)
                {
                    Vector3 o = threat.Muzzle;
                    float sR = Vector3.Dot(new Vector3(r.x - o.x, 0f, r.z - o.z), d);
                    var g = new Vector3(o.x, p.y, o.z) + d * Mathf.Max(0.8f, sR - 1.2f);
                    var to = g - p; to.y = 0f;
                    // 제때 못 가는 위협은 쫓지 않는다 (줄 위로 걸어 들어가다 옆에서 맞음, 2026-12-09 시험). 걷는 빠르기 약 4.5m/s
                    if (to.magnitude > 0.35f && to.magnitude / 4.5f + 0.2f > eta) { EscortStep(p, r, threat); return false; }
                    if (threat != escortLast) { escortLast = threat; escortGuards++; owner.Log($"{name} 호위: {threat.name} 막으러 감 남은 {eta:F2}s 파트너={Fmt(r)} 설 곳=({g.x:F1}, {g.z:F1})"); }
                    if (to.magnitude > 0.35f) { MoveSafe(p, to, threat); return false; }
                    player.transform.rotation = Quaternion.LookRotation(-d);
                    Send(Vector2.zero);
                    return false;
                }
                if (eta > 3.5f) escortLast = null;
                EscortStep(p, r, null);
                return false;
            }

            // 위협이 없을 때: 파트너 2m 뒤를 따라간다
            void EscortStep(Vector3 p, Vector3 r, ArrowLauncher facing)
            {
                var follow = r - p; follow.y = 0f;
                if (follow.magnitude > 2.5f) MoveSafe(p, follow * ((follow.magnitude - 2f) / follow.magnitude), facing);
                else Send(Vector2.zero);
            }

            // 0.8m 앞이 다른 화살 줄이고 1초 안에 화살이 오면 멈춰 기다린다 (막으러 가는 발사대는 빼고 — 그쪽은 방패로 막는다)
            void MoveSafe(Vector3 p, Vector3 dir, ArrowLauncher facing)
            {
                var ahead = p + dir.normalized * 0.8f;
                if (ArrowEta(ahead, 0.9f, out _, true, facing) < 1.0f && ArrowEta(p, 0.9f, out _, true, facing) > 1.0f) { Send(Vector2.zero); return; }
                Send(InputToward(dir));
            }

            bool Condition(int i)
            {
                switch (cmd[i])
                {
                    case "z2red": return owner.z2 != null && owner.z2.RedIndex >= (int)F(cmd[i + 1]);
                    case "z2blue": return owner.z2 != null && owner.z2.BlueIndex >= (int)F(cmd[i + 1]);
                    case "rope": return owner.rope != null && RopeStage(owner.rope) >= (int)F(cmd[i + 1]);
                    case "z3slots": // z3slots n : Z3 받침대 앞 구역에 놓인 상자가 n개 이상
                    {
                        var a = UnityEngine.Object.FindFirstObjectByType<Z3Armory>();
                        int n = 0;
                        if (a != null) foreach (var c in UnityEngine.Object.FindObjectsByType<CarryCrate>(FindObjectsSortMode.None)) if (a.IsPlaced(c)) n++;
                        return n >= (int)F(cmd[i + 1]);
                    }
                    case "z3open": { var a = UnityEngine.Object.FindFirstObjectByType<Z3Armory>(); return a != null && a.IsOn; } // Z3 방패가 꽂힘
                    case "arrowfree": // arrowfree x z 초 : 점 (x,z)를 지나는 불화살이 앞으로 그 시간 안에 오지 않음 (방패 없이 화살 줄을 건널 때)
                    {
                        var pt = new Vector3(F(cmd[i + 1]), 0f, F(cmd[i + 2]));
                        return ArrowEta(pt, 1.2f, out _) > F(cmd[i + 3]);
                    }
                    case "holding": return player.CarriedItem != null && player.CarriedItem.Holder == player.Role; // 내가 물건을 들고 있음
                    case "arroweta": // arroweta 초 [옆거리 3] : 내 자리 옆거리 안을 지나는 화살이 그 시간 안에 옴 (빗나감 화살이 지나가는 순간 찍기)
                    {
                        float lat = cmd.Length > i + 2 ? F(cmd[i + 2]) : 3f;
                        float eta = ArrowEta(player.transform.position, lat, out _);
                        return eta >= -0.1f && eta <= F(cmd[i + 1]);
                    }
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
                    case "partnerLog": return owner.HasMark(cmd[i + 1] + suffix);
                    case "maze": // maze round n | maze room red|blue n | maze keys n | maze spent n | maze open 0|1 | maze clues 비트 | maze unlocked | maze stuck | maze cleared | maze entered 비트 | maze warp red|blue n
                    {
                        var m = owner.Maze != null ? owner.Maze.State : null;
                        if (m == null || !m.Ready) return false;
                        var sn = m.Snap;
                        switch (cmd[i + 1])
                        {
                            case "round": return m.Round >= (int)F(cmd[i + 2]);
                            case "room": return (cmd[i + 2] == "blue" ? sn.RoomB : sn.RoomA) == (int)F(cmd[i + 3]);
                            case "keys": return DoorMazeModel.Count(sn.Keys) >= (int)F(cmd[i + 2]);
                            case "spent": return sn.Spent >= (int)F(cmd[i + 2]);
                            case "open": return sn.Open == (int)F(cmd[i + 2]);
                            case "clues": return (sn.Clues & (int)F(cmd[i + 2])) == (int)F(cmd[i + 2]);
                            case "unlocked": return sn.Unlocked;
                            case "stuck": return sn.Stuck;
                            case "cleared": return sn.Cleared;
                            case "entered": return (sn.Entered & (int)F(cmd[i + 2])) == (int)F(cmd[i + 2]);
                            case "warp": return sn.Warp(cmd[i + 2] == "blue" ? 1 : 0) >= (int)F(cmd[i + 3]);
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
                            else if (cmd[i] == "platLow") { if (q.y <= F(cmd[i + 2]) && zp.PositionAt(Z2Sequence.Now + 0.8).y <= F(cmd[i + 2]) + 0.15f) return true; } // 0.8초 뒤에도 낮아야 (막 올라가기 시작한 발판에 걸어가다 빠지지 않게)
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

        // 캡처는 그 프레임 끝(모든 Update 뒤)에 찍고 그때 시계를 적는다. 봇 명령 처리 중에 바로 찍으면 발판 등이 아직 지난 프레임 상태라
        // 프레임이 느린 클론에서 그림과 시각이 한 프레임(0.1~0.25초) 어긋났다 (2026-12-10 온라인 T3)
        readonly System.Collections.Generic.List<string> pendingShots = new System.Collections.Generic.List<string>();
        bool shotRoutine;

        public void Shot(string name)
        {
            pendingShots.Add(name);
            if (!shotRoutine) { shotRoutine = true; StartCoroutine(ShotAtFrameEnd()); }
        }

        System.Collections.IEnumerator ShotAtFrameEnd()
        {
            yield return new WaitForEndOfFrame();
            shotRoutine = false;
            var names = pendingShots.ToArray(); pendingShots.Clear();
            foreach (var n in names) ShotNow(n);
        }

        void ShotNow(string name)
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
            Log($"캡처 {name}_{camOwner}.png clock={(GameServices.Clock != null ? GameServices.Clock.Now : -1):F2}");
        }

        int perfFrames; float perfTime; double perfBatches, perfTris, perfSetPass;
        // 병목 구분용: 메인 스레드·렌더 스레드·GPU 시간(ms). 에디터에서 값이 없으면 0으로 나온다
        Unity.Profiling.ProfilerRecorder recMain, recRender, recGpu;
        double perfMain, perfRender, perfGpu;
        public void PerfBegin()
        {
            perfFrames = 0; perfTime = 0; perfBatches = perfTris = perfSetPass = 0; perfMain = perfRender = perfGpu = 0;
            UnityEngine.FrameTimingManager.CaptureFrameTimings();
            if (!recMain.Valid) recMain = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "CPU Main Thread Frame Time");
            if (!recRender.Valid) recRender = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "CPU Render Thread Frame Time");
            if (!recGpu.Valid) recGpu = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "GPU Frame Time");
        }
        public void PerfSample()
        {
            perfFrames++; perfTime += Time.unscaledDeltaTime;
            perfBatches += UnityEditor.UnityStats.batches; perfTris += UnityEditor.UnityStats.triangles; perfSetPass += UnityEditor.UnityStats.setPassCalls;
            UnityEngine.FrameTimingManager.CaptureFrameTimings();
            perfMain += recMain.Valid ? recMain.LastValue * 1e-6 : 0;
            perfRender += recRender.Valid ? recRender.LastValue * 1e-6 : 0;
            perfGpu += recGpu.Valid ? recGpu.LastValue * 1e-6 : 0;
        }
        public void PerfEnd(string name)
        {
            if (perfFrames == 0) return;
            Log($"PERF {name} fps={perfFrames / Mathf.Max(perfTime, 0.001f):F1} 배치={perfBatches / perfFrames:F0} 삼각형={perfTris / perfFrames:F0} setpass={perfSetPass / perfFrames:F0} 메인ms={perfMain / perfFrames:F1} 렌더ms={perfRender / perfFrames:F1} GPUms={perfGpu / perfFrames:F1} 카메라={camOwner}");
        }

        // 봇끼리 맞추는 표시: "mark 이름" 명령 대신 Run 스크립트에서 Mark를 쓴다
        readonly HashSet<string> marks = new HashSet<string>();
        public bool HasMark(string m) => marks.Contains(m) || fileMarks.Contains(m);
        const string ResetLine = "!reset";
        int seenResets;
        // 구역 시험을 다시 보낼 때 지난 표시를 양쪽에서 지운다 (온라인은 표시 파일에 초기화 줄을 남겨 상대도 지우게 함)
        public static void ClearMarks()
        {
            if (Instance == null) return;
            Instance.marks.Clear(); Instance.fileMarks.Clear();
            if (Online)
            {
                try { System.IO.Directory.CreateDirectory(DuoDir); System.IO.File.AppendAllText(MarksFile, ResetLine + "\n"); Instance.seenResets++; }
                catch (System.IO.IOException e) { Instance.Log("표시 초기화 쓰기 실패 " + e.Message); }
            }
            Instance.Log("표시 초기화");
        }
        public static void Mark(string m)
        {
            if (Instance == null) return;
            Instance.marks.Add(m); Instance.Log("표시 " + m);
            if (Online)
            {
                try { System.IO.Directory.CreateDirectory(DuoDir); System.IO.File.AppendAllText(MarksFile, m + "\n"); }
                catch (System.IO.IOException e) { Instance.Log("표시 파일 쓰기 실패 " + e.Message); }
            }
        }
    }
}
#endif
