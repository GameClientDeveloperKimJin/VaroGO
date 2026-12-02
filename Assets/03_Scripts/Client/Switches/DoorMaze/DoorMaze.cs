using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z5 거꾸로 문 미로 (기획자 시제품 Assets/Stage2_Z5/Z5Maze.cs를 실제 플레이어·온라인용으로 다시 만든 것).
    // - 각 PC는 자기 캐릭터가 어느 방 안쪽에 들어갔는지만 보고한다. 판정은 공유 상태(IDoorMazeState)의 주인이 한다.
    // - 열린 문으로 이어지지 않은 방에 들어가면(벽 타기 등) 원래 방 가운데로 돌려보낸다 (시제품과 같음).
    // - 자기 시작 방(레드 0, 블루 3)에 들어가면 그 입구가 닫힌다.
    // - E: 가까운 자기 색 닫힌 문 열기 (공동 기회 1회).
    // - 함정방 → 모든 PC가 천장·벽 붕괴 연출 → 각자 자기 캐릭터가 죽고 자기 시작 방에서 부활 (PlayerRespawn.KillAndRespawnAt).
    // - 두 사람이 출구 방에 모이면 화면이 어두워지고 각자 Z6 입구로 옮겨진다.
    // - 단서: 레드는 시간대, 블루는 유물 글자를 가까이 가야 본다 (시제품 글자 그대로, 사용자 결정 2026-12-02).
    public class DoorMaze : MonoBehaviour
    {
        [Header("배치 (기획자 Z5Maze 값. 미로 루트 기준)")]
        [Tooltip("방 0의 바깥 모서리 바닥 (미로 루트 기준)")]
        [SerializeField] Vector3 originLocal = new Vector3(60f, 6f, 136f);
        [SerializeField] float cell = 24f;
        [SerializeField] float roomWidth = 24f;

        [Header("첫 배치")]
        [Tooltip("처음 배치를 정하는 시드 (기획자 시제품 51201)")]
        [SerializeField] int firstSeed = DoorMazeAuthority.DesignerFirstSeed;
        [Tooltip("켜면 매 게임 첫 배치를 무작위로 정한다")]
        [SerializeField] bool randomFirstSeed;

        [Header("오브젝트 (Setup 도구가 채움)")]
        [Tooltip("Door_00~23. 순서 = 문 번호")]
        [SerializeField] Transform[] doors = new Transform[DoorMazeModel.Edges];
        [Tooltip("함정 때 떨어지는 천장 (편집 중엔 꺼 두고 Play에서 켠다)")]
        [SerializeField] Transform[] ceilings = new Transform[0];
        [Tooltip("함정 때 내려앉는 벽")]
        [SerializeField] Transform[] fallingWalls = new Transform[0];
        [Tooltip("레드(방 0)·블루(방 3) 시작 방 입구 봉인")]
        [SerializeField] GameObject[] startSeals = new GameObject[2];
        [Tooltip("출구 방 바닥 표시")]
        [SerializeField] Transform exitMarker;
        [Tooltip("역할 단서 글자를 만들 부모")]
        [SerializeField] Transform clueRoot;
        [SerializeField] Material redDoor;
        [SerializeField] Material blueDoor;
        [Tooltip("통과 후 옮겨 갈 곳 (Z6 입구 체크포인트의 Spawn)")]
        [SerializeField] Transform nextZoneSpawn;

        [Header("조절값")]
        [Tooltip("문 열기 거리 (캐릭터 가슴 높이에서 문 가운데까지, m)")]
        [SerializeField] float doorRange = 3.4f;
        [Tooltip("닫히는 문에 이 거리 안이면 자기 방 가운데로 밀어낸다 (m)")]
        [SerializeField] float doorPushRange = 1.8f;
        [Tooltip("방 경계에서 이만큼 안쪽에 들어가야 그 방에 들어간 것으로 본다 (m)")]
        [SerializeField] float roomInset = 0.65f;
        [Tooltip("단서 글자가 보이는 거리 (m)")]
        [SerializeField] float clueRange = 2.8f;
        [Tooltip("붕괴 연출 시간 (초)")]
        [SerializeField] float collapseSeconds = 2.2f;
        [Tooltip("통과 후 화면이 어두워지는 시간 (초)")]
        [SerializeField] float clearFadeSeconds = 0.6f;
        [Tooltip("방 이동 보고 뒤 이 시간 안에 반영되지 않으면 원래 방으로 돌려보낸다 (초)")]
        [SerializeField] float reportTimeout = 1.2f;

        static readonly string[] Skies = { "DAWN", "NOON", "DUSK", "NIGHT" };
        static readonly string[] Relics = { "SEED", "CUP", "CROWN", "FLAME" };

        // ---- 공유 상태 ----
        LocalDoorMazeState local;
        IDoorMazeState net;
        bool netResolved;
        IDoorMazeState Net
        {
            get
            {
                if (!GameServices.IsOnline) return null;
                if (!netResolved)
                {
                    netResolved = true;
                    net = GetComponent<IDoorMazeState>();
                    if (net != null) { net.Changed += OnChanged; net.Failed += OnFailed; }
                }
                return net != null && net.Ready ? net : null;
            }
        }
        public IDoorMazeState State
        {
            get
            {
                if (GameServices.IsOnline) return Net;
                if (local == null)
                {
                    local = new LocalDoorMazeState(FirstSeed());
                    local.Changed += OnChanged;
                    local.Failed += OnFailed;
                }
                return local;
            }
        }
        public bool Ready => State != null;

        public int FirstSeed() => randomFirstSeed ? UnityEngine.Random.Range(1, int.MaxValue) : firstSeed;

        // 화면용 배치 (시드가 바뀔 때만 다시 만든다)
        DoorMazeModel view;
        public DoorMazeModel View => view;

        // ---- 화면 안내 (DoorMazeHud가 읽는다) ----
        public enum DoorHint { None, Open, AlreadyOpen, PartnerColor, NoCredit }
        public DoorHint Hint { get; private set; }
        public bool ViewerInMaze { get; private set; }
        public int ViewerActor { get; private set; } = -1;
        public bool Collapsing => collapsing;
        public event Action<string> Notice;

        bool collapsing, lockInput, clearing, clearHandled, pendingApply;
        int appliedSeed = int.MinValue, appliedOpen = -1;
        Vector3[] ceilingHome, wallHome;
        Quaternion[] wallHomeRot;
        readonly List<(Renderer r, int actor, Transform t)> clues = new List<(Renderer, int, Transform)>();

        class Track { public int room = -1; public int round; public float since; }
        readonly Dictionary<PlayerController, Track> tracks = new Dictionary<PlayerController, Track>();

        public static int Actor(PlayerRole role) => role == PlayerRole.A_Red ? 0 : role == PlayerRole.B_Blue ? 1 : -1;
        // 방 격자는 미로 루트의 위치만 따른다 (루트는 돌리거나 키우지 않는다)
        Vector3 origin => transform.TransformPoint(originLocal);
        public Vector3 Center(int room) => origin +new Vector3((room % 4 + 0.5f) * roomWidth, 0.06f, (room / 4 + 0.5f) * cell);
        int RoomOf(int actor) => actor == 0 ? State.RoomRed : State.RoomBlue;

        void Awake()
        {
            ceilingHome = new Vector3[ceilings.Length];
            for (int i = 0; i < ceilings.Length; i++) if (ceilings[i]) { ceilingHome[i] = ceilings[i].position; ceilings[i].gameObject.SetActive(true); }
            wallHome = new Vector3[fallingWalls.Length];
            wallHomeRot = new Quaternion[fallingWalls.Length];
            for (int i = 0; i < fallingWalls.Length; i++) if (fallingWalls[i]) { wallHome[i] = fallingWalls[i].position; wallHomeRot[i] = fallingWalls[i].rotation; }
            foreach (var s in startSeals) if (s) s.SetActive(false);
        }

        void Start() => Apply();

        void OnDestroy()
        {
            if (net != null) { net.Changed -= OnChanged; net.Failed -= OnFailed; }
            if (local != null) { local.Changed -= OnChanged; local.Failed -= OnFailed; }
            UnsubscribeAll();
        }

        // ---- 반영 ----
        void OnChanged()
        {
            if (collapsing) { pendingApply = true; return; }
            Apply();
        }

        void Apply()
        {
            var s = State;
            if (s == null || !s.Ready) return;
            if (view == null || view.Seed != s.Seed) view = new DoorMazeModel(s.Seed);
            view.Restore(s.OpenMask, s.Credit, s.MovedMask, s.RoomRed, s.RoomBlue);

            bool newLayout = appliedSeed != s.Seed;
            int previousOpen = appliedOpen;
            for (int e = 0; e < DoorMazeModel.Edges && e < doors.Length; e++)
            {
                var d = doors[e];
                if (d == null) continue;
                var mat = view.Color[e] == 0 ? redDoor : blueDoor;
                var r = d.GetComponent<Renderer>();
                if (r != null) { r.sharedMaterial = mat; r.enabled = !view.Open[e]; }
                var c = d.GetComponent<Collider>();
                if (c != null) c.enabled = !view.Open[e];
                // 문 위 색 룬은 열려 있어도 보인다
                for (int i = 0; i < d.childCount; i++) { var cr = d.GetChild(i).GetComponent<Renderer>(); if (cr != null) cr.sharedMaterial = mat; }
            }
            for (int a = 0; a < 2 && a < startSeals.Length; a++)
                if (startSeals[a]) startSeals[a].SetActive((s.EnteredMask & (1 << a)) != 0 && !s.Cleared);
            if (exitMarker) exitMarker.position = Center(view.Exit) + Vector3.up * 0.1f;
            if (newLayout) BuildClues();

            // 방금 닫힌 문에 끼어 있는 내 캐릭터는 자기 방 가운데로 (시제품과 같음)
            int open = view.OpenMask;
            if (previousOpen >= 0 && open != previousOpen && !newLayout) PushOutOfClosedDoors(previousOpen & ~open);
            appliedSeed = s.Seed; appliedOpen = open;
        }

        void PushOutOfClosedDoors(int closedMask)
        {
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal || p.IsDead) continue;
                int actor = Actor(p.Role);
                if (actor < 0) continue;
                for (int e = 0; e < DoorMazeModel.Edges; e++)
                {
                    if ((closedMask & (1 << e)) == 0 || doors[e] == null) continue;
                    if (Vector3.Distance(p.transform.position + Vector3.up * 1.5f, doors[e].position) < doorPushRange)
                    {
                        p.Teleport(Center(RoomOf(actor)), p.transform.rotation);
                        break;
                    }
                }
            }
        }

        // ---- 단서 (시제품 BuildClues와 같은 내용·위치) ----
        void BuildClues()
        {
            clues.Clear();
            if (clueRoot == null || view == null) return;
            for (int i = clueRoot.childCount - 1; i >= 0; i--) Destroy(clueRoot.GetChild(i).gameObject);
            var targets = new List<int>();
            for (int r = 0; r < DoorMazeModel.Rooms; r++) if (view.Trap[r]) targets.Add(r);
            targets.Add(view.Exit);
            // 자기 시작 방 벽: 깨진 봉인 3개(함정) + 집으로 가는 길(출구). 레드는 줄(시간대), 블루는 칸(유물)
            for (int a = 0; a < 2; a++)
                for (int n = 0; n < 4; n++)
                {
                    int room = DoorMazeModel.StartRoom[a];
                    string label = n == 3 ? "THE WAY HOME" : "BROKEN SEAL " + new string('|', n + 1);
                    string half = a == 0 ? Skies[targets[n] / 4] : Relics[targets[n] % 4];
                    var pos = Center(room) + new Vector3((n % 2 == 0 ? -1 : 1) * (roomWidth * 0.5f - 1.5f), 1.45f, (n < 2 ? 1 : -1) * (cell * 0.5f - 1.1f));
                    AddClue("Role" + a + "_Clue_" + n, a, pos, n >= 2 ? Quaternion.Euler(0, 180, 0) : Quaternion.identity, label + "\n" + half, 0.035f,
                        n == 3 ? new Color(1f, 0.8f, 0.3f) : new Color(0.75f, 0.68f, 0.9f));
                }
            // 다시 찾아볼 수 있게 미로 가운데 방에도 출구 단서를 하나씩 둔다
            for (int a = 0; a < 2; a++)
            {
                var pos = Center(a == 0 ? 5 : 10) + new Vector3(roomWidth * 0.5f - 1.5f, 1.4f, cell * 0.5f - 1.1f);
                AddClue("Role" + a + "_Relic_Clue", a, pos, Quaternion.identity, "HOME REMEMBERS\n" + (a == 0 ? Skies[view.Exit / 4] : Relics[view.Exit % 4]), 0.045f, Color.yellow);
            }
        }

        void AddClue(string name, int actor, Vector3 pos, Quaternion rot, string text, float size, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(clueRoot, false);
            go.transform.SetPositionAndRotation(pos, rot);
            var tm = go.AddComponent<TextMesh>();
            tm.text = text; tm.fontSize = 36; tm.characterSize = size; tm.anchor = TextAnchor.MiddleCenter; tm.color = color;
            var r = go.GetComponent<Renderer>();
            r.enabled = false;
            clues.Add((r, actor, go.transform));
        }

        // ---- 매 프레임 ----
        readonly Dictionary<PlayerController, Action> handlers = new Dictionary<PlayerController, Action>();
        readonly List<PlayerController> stale = new List<PlayerController>();

        void SubscribeLocals()
        {
            stale.Clear();
            foreach (var kv in handlers) if (kv.Key == null || !kv.Key.IsLocal || !kv.Key.isActiveAndEnabled) stale.Add(kv.Key);
            foreach (var p in stale) { if (p != null) p.Interacted -= handlers[p]; handlers.Remove(p); tracks.Remove(p); }
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal || handlers.ContainsKey(p)) continue;
                var who = p;
                Action h = () => OnInteract(who);
                handlers[p] = h;
                p.Interacted += h;
            }
        }

        void UnsubscribeAll()
        {
            foreach (var kv in handlers) if (kv.Key != null) kv.Key.Interacted -= kv.Value;
            handlers.Clear();
        }

        bool InMaze(Vector3 world, out int room, out bool interior)
        {
            var p = world - origin;
            int x = Mathf.FloorToInt(p.x / roomWidth), z = Mathf.FloorToInt(p.z / cell);
            room = z * 4 + x;
            bool inside = x >= 0 && x < 4 && z >= 0 && z < 4 && p.y > -2f && p.y < 8f;
            interior = inside && Mathf.Abs(p.x - (x + 0.5f) * roomWidth) < roomWidth * 0.5f - roomInset && Mathf.Abs(p.z - (z + 0.5f) * cell) < cell * 0.5f - roomInset;
            return inside;
        }

        void Update()
        {
            var s = State;
            if (s == null || !s.Ready) return;
            if (appliedSeed != s.Seed && !collapsing) Apply();
            SubscribeLocals();

            if (collapsing)
            {
                // 무너지는 연출 동안만 조작을 막는다 (죽은 뒤에는 PlayerRespawn이 처리)
                if (lockInput) foreach (var p in PlayerController.All) if (p != null && p.IsLocal) p.InputLocked = true;
            }
            else if (s.Cleared && !clearHandled && !clearing)
            {
                StartCoroutine(ClearMove());
            }
            else if (!clearing)
            {
                foreach (var p in PlayerController.All)
                    if (p != null && p.IsLocal && !p.IsDead) TrackPlayer(p, s);
            }
            UpdateViewer(s);
        }

        void TrackPlayer(PlayerController p, IDoorMazeState s)
        {
            int actor = Actor(p.Role);
            if (actor < 0) return;
            if (!tracks.TryGetValue(p, out var t)) tracks[p] = t = new Track();
            if (s.Cleared) { if (InMaze(p.transform.position, out _, out _)) MoveToNextZone(p, actor); return; }

            bool entered = (s.EnteredMask & (1 << actor)) != 0;
            if (!InMaze(p.transform.position, out int room, out bool interior))
            {
                // 이미 들어간 사람이 앞마당으로 돌아와 있으면(봉인 뒤에서 부활 등) 자기 시작 방으로 들여보낸다
                var rel = p.transform.position - origin;
                if (entered && rel.z < 0f && rel.z > -8f && rel.x > 0f && rel.x < roomWidth * 4f && Mathf.Abs(rel.y) < 3f)
                    p.Teleport(Center(DoorMazeModel.StartRoom[actor]), Quaternion.identity);
                t.room = -1;
                return;
            }
            if (!interior) return;

            int start = DoorMazeModel.StartRoom[actor];
            if (!entered)
            {
                if (room != start) p.Teleport(Center(start), Quaternion.identity); // 다른 사람 시작 방으로 들어감 → 자기 방으로
                if (t.room != start || t.round != s.Round || Time.time - t.since > reportTimeout)
                {
                    s.ReportEnter(actor, s.Round);
                    t.room = start; t.round = s.Round; t.since = Time.time;
                }
                return;
            }

            int stateRoom = RoomOf(actor);
            if (room == stateRoom) { t.room = -1; return; }
            int e = view != null ? view.Edge(stateRoom, room) : -1;
            bool legal = e >= 0 && view.Open[e];
            if (!legal)
            {
                p.Teleport(Center(stateRoom), p.transform.rotation);
                t.room = -1;
                return;
            }
            if (t.room != room || t.round != s.Round)
            {
                s.ReportRoom(actor, room, s.Round);
                t.room = room; t.round = s.Round; t.since = Time.time;
            }
            else if (Time.time - t.since > reportTimeout)
            {
                // 주인이 받아들이지 않았다 (그 사이 문이 닫힘 등) → 원래 방으로
                p.Teleport(Center(stateRoom), p.transform.rotation);
                t.room = -1;
            }
        }

        PlayerController Viewer()
        {
            var role = SwitchStates.LocalRole;
            PlayerController first = null;
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal) continue;
                if (first == null) first = p;
                if (p.Role == role) return p;
            }
            return first;
        }

        void UpdateViewer(IDoorMazeState s)
        {
            var v = Viewer();
            Hint = DoorHint.None;
            ViewerInMaze = false;
            ViewerActor = v != null ? Actor(v.Role) : -1;
            if (v != null && !collapsing && !clearing && !s.Cleared && InMaze(v.transform.position, out _, out _) && ViewerActor >= 0
                && (s.EnteredMask & (1 << ViewerActor)) != 0)
            {
                ViewerInMaze = true;
                int e = NearbyDoor(v, ViewerActor);
                if (e >= 0)
                {
                    if (view.Open[e]) Hint = DoorHint.AlreadyOpen;
                    else if (view.Color[e] != ViewerActor) Hint = DoorHint.PartnerColor;
                    else if (!s.Credit) Hint = DoorHint.NoCredit;
                    else Hint = DoorHint.Open;
                }
            }
            // 단서: 보는 사람 역할의 글자만, 가까이 갔을 때
            for (int i = 0; i < clues.Count; i++)
            {
                var c = clues[i];
                if (c.r == null) continue;
                bool show = v != null && c.actor == ViewerActor && Vector3.Distance(v.transform.position, c.t.position) < clueRange;
                if (c.r.enabled != show) c.r.enabled = show;
            }
        }

        int NearbyDoor(PlayerController p, int actor)
        {
            int room = RoomOf(actor), best = -1;
            float bestD = float.MaxValue;
            for (int e = 0; e < DoorMazeModel.Edges && e < doors.Length; e++)
            {
                if (doors[e] == null || view == null || (view.From[e] != room && view.To[e] != room)) continue;
                float d = Vector3.Distance(p.transform.position + Vector3.up * 1.5f, doors[e].position);
                if (d <= doorRange && d < bestD) { bestD = d; best = e; }
            }
            return best;
        }

        void OnInteract(PlayerController p)
        {
            var s = State;
            if (s == null || !s.Ready || collapsing || clearing || s.Cleared || p == null || p.IsDead) return;
            int actor = Actor(p.Role);
            if (actor < 0 || (s.EnteredMask & (1 << actor)) == 0) return;
            int e = NearbyDoor(p, actor);
            if (e < 0 || view.Open[e] || view.Color[e] != actor || !s.Credit) return;
            s.RequestOpen(actor, e, s.Round);
            Debug.Log($"[Z5] 문 열기 요청 {p.Role} 문 {e} 라운드 {s.Round}");
        }

        // ---- 함정 붕괴 ----
        void OnFailed() => StartCoroutine(Collapse());

        IEnumerator Collapse()
        {
            if (collapsing) yield break;
            collapsing = true;
            lockInput = true;
            Notice?.Invoke("봉인이 깨졌어요! 미로가 무너집니다");
            Debug.Log("[Z5] 함정 → 붕괴 연출");
            for (float t = 0; t < collapseSeconds; t += Time.deltaTime)
            {
                float fall = Mathf.Max(0f, t - 0.55f);
                for (int i = 0; i < ceilings.Length; i++) if (ceilings[i]) ceilings[i].position = ceilingHome[i] + Vector3.down * (fall * fall * 2.2f) + Vector3.right * (Mathf.Sin(t * 42f + i) * 0.08f);
                for (int i = 0; i < fallingWalls.Length; i++) if (fallingWalls[i]) { fallingWalls[i].position = wallHome[i] + Vector3.down * (fall * fall); fallingWalls[i].rotation = wallHomeRot[i] * Quaternion.Euler(fall * 20f * ((i % 2) * 2 - 1), 0, 0); }
                yield return null;
            }
            // 각자 자기 캐릭터만: 죽고 → 자기 시작 방에서 부활 (가루 연출·페이드는 PlayerRespawn이 한다)
            lockInput = false;
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal) continue;
                p.InputLocked = false;
                int actor = Actor(p.Role);
                var respawn = p.GetComponent<PlayerRespawn>();
                if (actor < 0 || respawn == null) continue;
                respawn.KillAndRespawnAt(Center(DoorMazeModel.StartRoom[actor]), Quaternion.identity);
            }
            yield return new WaitForSeconds(1.7f); // 부활 직전 페이드 때 무너진 천장·벽을 되돌린다
            for (int i = 0; i < ceilings.Length; i++) if (ceilings[i]) ceilings[i].position = ceilingHome[i];
            for (int i = 0; i < fallingWalls.Length; i++) if (fallingWalls[i]) { fallingWalls[i].position = wallHome[i]; fallingWalls[i].rotation = wallHomeRot[i]; }
            foreach (var t in tracks.Values) t.room = -1;
            foreach (var p in PlayerController.All) if (p != null && p.IsLocal) p.InputLocked = false;
            collapsing = false;
            pendingApply = false;
            Apply();
            Notice?.Invoke("문과 함정이 새로 배열됐어요");
        }

        // ---- 통과 ----
        IEnumerator ClearMove()
        {
            clearing = true;
            Notice?.Invoke("출구에 모였어요! 다음 구역으로 이동합니다");
            Debug.Log("[Z5] 통과 → 다음 구역으로 이동");
            ScreenFade.FadeOut(clearFadeSeconds, false);
            yield return new WaitForSeconds(clearFadeSeconds + 0.1f);
            foreach (var p in PlayerController.All)
                if (p != null && p.IsLocal && !p.IsDead) MoveToNextZone(p, Actor(p.Role));
            Apply();
            ScreenFade.FadeIn(clearFadeSeconds);
            clearHandled = true;
            clearing = false;
        }

        void MoveToNextZone(PlayerController p, int actor)
        {
            if (nextZoneSpawn == null) return;
            var pos = nextZoneSpawn.position + nextZoneSpawn.right * (actor == 0 ? -1f : 1f);
            p.Teleport(pos, nextZoneSpawn.rotation);
        }

#if UNITY_EDITOR
        // 한 에디터 2인 봇·평가용
        public string DebugDescribe()
        {
            var s = State;
            if (s == null || view == null) return "준비 안 됨";
            var traps = new List<int>();
            for (int r = 0; r < DoorMazeModel.Rooms; r++) if (view.Trap[r]) traps.Add(r);
            return $"라운드={s.Round} 시드={s.Seed} 출구={view.Exit} 함정={string.Join(",", traps)} 기회={s.Credit} 이동={s.MovedMask} 방=레드{s.RoomRed}/블루{s.RoomBlue} 입장={s.EnteredMask} 열림={s.OpenMask:X} 통과={s.Cleared}";
        }

        public Vector3 DebugDoorPosition(int edge) => doors[edge] != null ? doors[edge].position : Vector3.zero;
#endif
    }
}
