using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z5 거꾸로 문 미로 (기획 v1.0, 2026-12-04 — 기획자 시제품 Assets/Z5Standalone/Z5Session.cs를 실제 플레이어·온라인용으로 다시 만든 것).
    // - 앞마당 레드·블루 입구 포털에서 E → 무작위 시작 방으로 순간이동.
    // - 닫힌 문 가까이에서 E: 팀 공용 열쇠 1개로 문 전체 전환 (빨강 열림 ↔ 파랑 열림). 자기 색 문만 열 수 있다 (레드 = 빨강, 블루 = 파랑 — 사용자 결정 2026-12-12). 지나가는 것은 색 제한 없음. 문 통로에 누가 있으면 거절.
    // - 열쇠(받침대 위)·단서판(북쪽 벽)·시작 방 유골(지도·일기/벽화)·방 가운데 봉인에 E.
    // - 함정 방에 누가 들어가면 미로 전체 천장이 무너지고 미로 안의 모두가 죽어 자기 시작 방에서 부활 (사용자 결정 2026-12-12). 출구 방에 둘이 모여 봉인 E → 출구 포털 → 둘 다 들어가면 Z6 입구로.
    // - 남은 열쇠로 둘이 출구에 모일 수 없으면(막힘) 잠시 뒤 새 배치로 입구부터 다시 (사용자 결정 2026-12-06, 기획서 F8 대신).
    // 각 PC는 자기 캐릭터 위치를 보고 요청만 보낸다. 판정은 공유 상태(IDoorMazeState)의 주인이 한다.
    // 방 번호는 기획서 기준 (0번 줄 = 북쪽). 게임 씬 Room_NN_* 이름의 예전 번호 = (3 - 줄) × 4 + 칸.
    public class DoorMaze : MonoBehaviour
    {
        [Header("배치 (미로 루트 기준)")]
        [Tooltip("남서쪽 방 바깥 모서리 바닥 (미로 루트 기준)")]
        [SerializeField] Vector3 originLocal = new Vector3(60f, 6f, 136f);
        [SerializeField] float cell = 24f;
        [SerializeField] float roomWidth = 24f;

        [Header("규칙 (기획 v1.0 Z5Config)")]
        [Tooltip("시험용 고정 시드 (기획 51204)")]
        [SerializeField] int firstSeed = DoorMazeAuthority.DesignerFirstSeed;
        [Tooltip("켜면 매 게임 배치를 무작위로 정한다 (기획 randomSeedOnPlay)")]
        [SerializeField] bool randomFirstSeed = true;
        [Tooltip("팀 공용 열쇠 수")]
        [SerializeField, Range(1, DoorMazeModel.MaxKeys)] int keyCount = DoorMazeModel.DefaultKeys;
        [Tooltip("함정 방 수 (단서 수 = 2 × (함정 + 1))")]
        [SerializeField, Range(0, 4)] int trapCount = DoorMazeModel.DefaultTraps;
        [Tooltip("처음에 빨강 문이 열려 있다")]
        [SerializeField] bool redOpenFirst = true;
        [Tooltip("문 전환 뒤 다음 전환까지 기다리는 시간 (초)")]
        [SerializeField] float switchCooldown = 0.65f;
        [Tooltip("막힘이 감지된 뒤 새 배치로 바뀌기까지 (초)")]
        [SerializeField] float stuckWait = 5f;

        [Header("오브젝트 (Setup 도구가 채움)")]
        [Tooltip("문 번호(기획서 순서) = 배열 순서. 고정 벽 4곳도 포함")]
        [SerializeField] Transform[] doors = new Transform[DoorMazeModel.Edges];
        [Tooltip("방 천장 (편집 중엔 꺼 두고 Play에서 켠다)")]
        [SerializeField] Transform[] ceilings = new Transform[0];
        [Tooltip("예전 시작 방 입구 막음 (늘 닫힘)")]
        [SerializeField] GameObject[] startSeals = new GameObject[2];
        [Tooltip("방마다 같은 봉인 (방 번호 순서)")]
        [SerializeField] Transform[] seals = new Transform[DoorMazeModel.Rooms];
        [Tooltip("열쇠 (최대 8)")]
        [SerializeField] Transform[] keys = new Transform[DoorMazeModel.MaxKeys];
        [Tooltip("단서판 (최대 10)")]
        [SerializeField] Transform[] clues = new Transform[10];
        [Tooltip("시작 방 유골·지도 (0 = 레드 일기, 1 = 블루 해독 벽화)")]
        [SerializeField] Transform[] startRemains = new Transform[2];
        [Tooltip("앞마당 입구 포털 (0 = 레드, 1 = 블루)")]
        [SerializeField] Transform[] entryPortals = new Transform[2];
        [Tooltip("출구 포털 (봉인이 풀리면 출구 방에 나타남)")]
        [SerializeField] Transform exitPortal;
        [SerializeField] Material redDoor;
        [SerializeField] Material blueDoor;
        [Tooltip("빛 문(반투명) 재질: 빨강·파랑")]
        [SerializeField] Material redDoorGlow;
        [SerializeField] Material blueDoorGlow;
        [Tooltip("빛 문 속판(불투명, 옆방이 비치지 않게): 빨강·파랑. 문짝 안의 Core 아래 렌더러에 입힌다")]
        [SerializeField] Material redDoorCore;
        [SerializeField] Material blueDoorCore;
        [Tooltip("단서판 그림 재질: 태양·달·인물")]
        [SerializeField] Material sunMat;
        [SerializeField] Material moonMat;
        [SerializeField] Material personMat;
        [SerializeField] Material scratchMat;
        [Tooltip("통과 후 옮겨 갈 곳 (Z6 입구 체크포인트의 Spawn)")]
        [SerializeField] Transform nextZoneSpawn;

        [Header("놓는 자리 (방 가운데 기준, m)")]
        [SerializeField] Vector3 keyOffset = new Vector3(6.75f, 1.5f, 6.45f);
        [SerializeField] Vector3 remainsOffset = new Vector3(3.5f, 0f, -4.5f);
        [SerializeField] Vector3 exitPortalOffset = new Vector3(0f, 0f, 4.5f);
        [Tooltip("단서판: 북쪽 벽에서 안쪽으로 (m), 높이 (m), 좌우 간격 (m)")]
        [SerializeField] float clueWallInset = 0.5f;
        [SerializeField] float clueHeight = 2.2f;
        [SerializeField] float clueSpacing = 4f;
        [Tooltip("순간이동할 때 방 가운데에서 남쪽으로 (m)")]
        [SerializeField] float safeBack = 4f;

        [Header("조절값")]
        [Tooltip("E 상호작용 거리 (기획 3.2m)")]
        [SerializeField] float interactRange = 3.2f;
        [Tooltip("출구 포털에 들어간 것으로 보는 거리 (m)")]
        [SerializeField] float portalRange = 1.8f;
        [Tooltip("닫히는 문에 이 거리 안이면 자기 방으로 밀어낸다 (m)")]
        [SerializeField] float doorPushRange = 1.8f;
        [Tooltip("문 통로 끼임 판정: 문 두께 방향 반폭, 문 폭 방향 반폭 (m)")]
        [SerializeField] Vector2 doorwayBox = new Vector2(0.7f, 1.4f);
        [Tooltip("방 경계에서 이만큼 안쪽에 들어가야 그 방에 들어간 것으로 본다 (m)")]
        [SerializeField] float roomInset = 0.65f;
        [Tooltip("통과 후 화면이 어두워지는 시간 (초)")]
        [SerializeField] float clearFadeSeconds = 0.6f;
        [Tooltip("요청 뒤 이 시간 안에 반영되지 않으면 다시 보내거나 원래 방으로 돌려보낸다 (초)")]
        [SerializeField] float reportTimeout = 1.2f;
        [Tooltip("빛 문이 열릴 때 경첩을 축으로 도는 각도 (도)")]
        [SerializeField] float doorSwing = 100f;
        [Tooltip("빛 문이 열리는 데 걸리는 시간 (초)")]
        [SerializeField] float doorOpenTime = 0.7f;
        [Tooltip("빛 문이 닫히는 데 걸리는 시간 (초). 충돌은 판정 즉시 바뀌고 이건 겉모습만")]
        [SerializeField] float doorCloseTime = 0.45f;

        [Header("함정 붕괴")]
        [Tooltip("천장이 떨어지기 전에 흔들리는 시간 (초)")]
        [SerializeField] float collapseRumble = 0.8f;
        [Tooltip("천장이 떨어지는 빠르기 (m/s²). 클수록 빨리 떨어진다")]
        [SerializeField] float collapseGravity = 9f;
        [Tooltip("천장이 떨어지는 거리 (m)")]
        [SerializeField] float collapseDrop = 4.2f;
        [Tooltip("천장 조각이 기우는 최대 각도 (도)")]
        [SerializeField] float collapseTilt = 14f;

        public int KeyCount => keyCount;
        public int TrapCount => trapCount;
        public bool RedOpenFirst => redOpenFirst;
        public float SwitchCooldown => switchCooldown;
        public float StuckWait => stuckWait;
        public float InteractRange => interactRange;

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
                    if (net != null) { net.Changed += OnChanged; net.SetDoorwayCheck(BodyInOpenDoorway); }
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
                    local = new LocalDoorMazeState(FirstSeed(), keyCount, trapCount, redOpenFirst, switchCooldown, stuckWait);
                    local.SetDoorwayCheck(BodyInOpenDoorway);
                    local.Changed += OnChanged;
                }
                return local;
            }
        }
        public bool Ready => State != null && State.Ready;
        public int FirstSeed() => randomFirstSeed ? UnityEngine.Random.Range(1, int.MaxValue) : firstSeed;

        // 화면용 배치 (시드가 바뀔 때만 다시 만든다)
        DoorMazeModel view;
        public DoorMazeModel View => view;

        // ---- 화면 안내 (DoorMazeHud가 읽는다) ----
        public enum Target { None, EntryPortal, Key, Clue, Remains, Seal, Door, Owl }
        public enum Block { None, NoKeys, Pinch, Cooldown, WrongSeal, NeedPartner, OtherPortal, OtherDoor }
        public Target FocusKind { get; private set; }
        public int FocusIndex { get; private set; } = -1;
        public Block FocusBlock { get; private set; }
        public bool ViewerInZone { get; private set; }   // 앞마당 또는 미로 안 (안내 화면 켜기)
        public bool ViewerInMaze { get; private set; }
        public int ViewerActor { get; private set; } = -1;
        public Target ReadingKind { get; private set; }  // 읽는 중인 단서판·유골·부엉이 석상 (Clue / Remains / Owl)
        public int ReadingIndex { get; private set; } = -1;
        public event Action<string> Notice;

        // 연출용: 흔들리기 시작 / 천장이 사람을 덮치는 순간 (각 PC에서 한 번씩)
        public event Action CollapseStarted;
        public event Action CollapseImpact;
        bool collapsing;
        public bool Collapsing => collapsing;

        bool clearing, clearHandled;
        int appliedSeed = int.MinValue, appliedOpen = -1;
        float nextSwitchLocal;

        // 처음 본 값은 기준으로만 저장하고, 바뀐 것을 볼 때만 내 캐릭터를 옮긴다 (Z0에 있는 사람·늦게 들어온 사람이 끌려오지 않게)
        bool seenInit;
        int seenRound;
        readonly int[] seenWarp = new int[2];
        readonly DoorMazeSnap seen = new DoorMazeSnap();

        class Track { public int room = -1; public int round; public float since; }
        readonly Dictionary<PlayerController, Track> tracks = new Dictionary<PlayerController, Track>();
        float portalSentAt = -10f;

        public static int Actor(PlayerRole role) => role == PlayerRole.A_Red ? 0 : role == PlayerRole.B_Blue ? 1 : -1;
        // 방 격자는 미로 루트의 위치만 따른다 (루트는 돌리거나 키우지 않는다)
        Vector3 origin => transform.TransformPoint(originLocal);
        public Vector3 Center(int room) => origin + new Vector3((room % 4 + 0.5f) * roomWidth, 0.06f, (3 - room / 4 + 0.5f) * cell);
        public Vector3 SafePoint(int room, int actor) => Center(room) + new Vector3(actor == 0 ? -1f : 1f, 0f, -safeBack);
        public Vector3 EntryFront(int actor) => entryPortals.Length > actor && entryPortals[actor] != null
            ? entryPortals[actor].position + entryPortals[actor].forward * 2f : Center(12 + actor * 3);

        // 빛 문 겉모습 (2026-12-06 사용자 결정: 일반 문 모양의 빨강·파랑 반투명 빛 문, 여닫이로 열림)
        // Door_##/_Look/Gate(경첩 위치, 이 아래 문짝이 빛 재질) + _Look/Rune*(문 위 색 문양, 고정). 겉모습만 움직이고 충돌은 문 상자가 맡는다.
        Transform[] gates; Quaternion[] gateBase; float[] gateNow, gateTarget;

        void InitGates()
        {
            if (gates != null) return;
            int n = doors.Length;
            gates = new Transform[n]; gateBase = new Quaternion[n]; gateNow = new float[n]; gateTarget = new float[n];
            for (int e = 0; e < n; e++)
            {
                var look = doors[e] ? doors[e].Find("_Look") : null;
                var g = look ? look.Find("Gate") : null;
                if (g == null) continue;
                gates[e] = g; gateBase[e] = g.localRotation; gateNow[e] = gateTarget[e] = float.NaN; // 아직 반영 전 (처음엔 애니메이션 없이 놓는다)
            }
        }

        void PlaceGate(int e) => gates[e].localRotation = gateBase[e] * Quaternion.Euler(0f, gateNow[e], 0f);

        static bool UnderName(Transform t, Transform top, string prefix)
        {
            for (; t != null && t != top; t = t.parent) if (t.name.StartsWith(prefix)) return true;
            return false;
        }

        static bool UnderRune(Transform t, Transform look)
        {
            for (; t != null && t != look; t = t.parent) if (t.name.StartsWith("Rune")) return true;
            return false;
        }

        void AnimateGates()
        {
            if (gates == null) return;
            for (int e = 0; e < gates.Length; e++)
            {
                var g = gates[e];
                if (g == null || float.IsNaN(gateTarget[e]) || Mathf.Approximately(gateNow[e], gateTarget[e])) continue;
                float time = gateTarget[e] > gateNow[e] ? doorOpenTime : doorCloseTime;
                gateNow[e] = Mathf.MoveTowards(gateNow[e], gateTarget[e], doorSwing / Mathf.Max(0.05f, time) * Time.deltaTime);
                PlaceGate(e);
            }
        }

        void Awake()
        {
            InitGates();
            for (int i = 0; i < ceilings.Length; i++) if (ceilings[i]) ceilings[i].gameObject.SetActive(true);
            foreach (var s in startSeals) if (s) s.SetActive(true);
            if (exitPortal) exitPortal.gameObject.SetActive(false);
        }

        void Start() => Apply();

        void OnDestroy()
        {
            if (net != null) net.Changed -= OnChanged;
            if (local != null) local.Changed -= OnChanged;
            UnsubscribeAll();
        }

        // ---- 반영 ----
        void OnChanged() => Apply();

        void Apply()
        {
            var st = State;
            if (st == null || !st.Ready) return;
            var s = st.Snap;
            // 함정: 새 배치는 이미 정해졌지만, 천장이 덮치는 순간까지는 이전 배치를 보여 준다 (Collapse가 이어서 부른다)
            if (seenInit && !collapsing && s.Collapse != seen.Collapse)
            {
                layoutHeld = true;
                Notice?.Invoke("검은 달의 함정에 걸렸습니다!");
                GameAudio.Play2D("sfx_s2_maze_collapse", 0.9f);
                StartCoroutine(Collapse());
            }
            if (layoutHeld) return;
            bool newLayout = view == null || view.Seed != st.Seed;
            if (newLayout) view = new DoorMazeModel(st.Seed, keyCount, trapCount, redOpenFirst);

            int previousOpen = appliedOpen;
            for (int e = 0; e < DoorMazeModel.Edges && e < doors.Length; e++)
            {
                var d = doors[e];
                if (d == null) continue;
                int color = view.Color[e];
                bool shut = !view.Passable(e, s.Open); // 색 -1 = 문 없는 통로 (늘 열림)
                var mat = color == 0 ? redDoor : blueDoor;
                var look = gates != null && e < gates.Length && gates[e] != null ? gates[e].parent : null;
                var r = d.GetComponent<Renderer>();
                if (r != null) { if (color >= 0 && mat != null) r.sharedMaterial = mat; r.enabled = shut && look == null; }
                if (look != null)
                {
                    look.gameObject.SetActive(color >= 0);
                    var glow = color == 0 ? redDoorGlow : blueDoorGlow;
                    var core = color == 0 ? redDoorCore : blueDoorCore;
                    foreach (var lr in look.GetComponentsInChildren<Renderer>(true))
                    {
                        if (lr.transform.IsChildOf(gates[e]))
                        {
                            bool isCore = UnderName(lr.transform, gates[e], "Core");
                            var m = isCore ? core : glow;
                            if (m != null) lr.sharedMaterial = m;
                        }
                        else if (mat != null && UnderRune(lr.transform, look)) lr.sharedMaterial = mat;
                    }
                    gateTarget[e] = shut ? 0f : doorSwing;
                    if (newLayout || float.IsNaN(gateNow[e])) { gateNow[e] = gateTarget[e]; PlaceGate(e); }
                }
                var c = d.GetComponent<Collider>();
                if (c != null) c.enabled = shut;
                // 문 위 색 룬은 열려 있어도 보인다 (문 없는 통로는 끔)
                for (int i = 0; i < d.childCount; i++)
                {
                    var child = d.GetChild(i);
                    if (child.name.StartsWith("_")) continue; // _Dress·_Look 겉모습은 건드리지 않음
                    var cr = child.GetComponent<Renderer>();
                    if (cr == null) continue;
                    if (look != null) { cr.enabled = false; continue; } // 빛 문 겉모습이 있으면 예전 색 띠는 숨김 (문 위 Rune이 대신함)
                    cr.enabled = color >= 0;
                    if (color >= 0 && mat != null) cr.sharedMaterial = mat;
                }
            }

            // 열쇠: 그 회차 방의 받침대 위. 주운 것은 숨김
            for (int k = 0; k < keys.Length; k++)
            {
                if (keys[k] == null) continue;
                bool exists = k < view.Keys.Length;
                if (exists) keys[k].position = Center(view.Keys[k]) + keyOffset;
                keys[k].gameObject.SetActive(exists && (s.Keys & (1 << k)) == 0);
            }
            // 단서판: 열쇠 방의 북쪽 벽 (같은 방 두 번째 단서는 옆자리)
            for (int n = 0; n < clues.Length; n++)
            {
                if (clues[n] == null) continue;
                bool exists = n < view.ClueRooms.Length;
                clues[n].gameObject.SetActive(exists);
                if (!exists) continue;
                int slot = n / Mathf.Max(1, view.Keys.Length);
                float x = (slot % 2 == 0 ? -1f : 1f) * clueSpacing * (1 + slot / 2);
                clues[n].SetPositionAndRotation(Center(view.ClueRooms[n]) + new Vector3(x, clueHeight, cell * 0.5f - clueWallInset), Quaternion.identity); // 앞면(문양, 로컬 -z) = 방 쪽(남쪽)
            }
            if (newLayout) BuildClueGlyphs();
            for (int a = 0; a < 2 && a < startRemains.Length; a++)
                if (startRemains[a]) startRemains[a].position = Center(view.Starts[a]) + new Vector3(a == 0 ? remainsOffset.x : -remainsOffset.x, remainsOffset.y, remainsOffset.z);
            if (exitPortal)
            {
                exitPortal.position = Center(view.Exit) + exitPortalOffset;
                exitPortal.gameObject.SetActive(s.Unlocked && !s.Cleared);
            }

            int open = s.Open;
            if (previousOpen >= 0 && open != previousOpen && !newLayout) PushOutOfClosedDoors(open);
            appliedSeed = st.Seed; appliedOpen = open;

            AnnounceChanges(st);
            MoveOnStateChange(st);
        }

        // 팀 안내: 값 변화를 보고 만든다 (늦게 들어온 사람도 순서 문제 없이 같은 결과)
        void AnnounceChanges(IDoorMazeState st)
        {
            var s = st.Snap;
            if (!seenInit) { seen.CopyFrom(s); seenRound = st.Round; return; }
            if (s.Collapse != seen.Collapse) return; // 함정: 안내는 Apply(시작)와 Collapse(부활 뒤)가 한다
            if (st.Round != seenRound) { Notice?.Invoke("새로운 미로를 만들었습니다."); GameAudio.Play2D("sfx_s2_maze_rearrange", 0.8f); }
            else
            {
                if (DoorMazeModel.Count(s.Keys) > DoorMazeModel.Count(seen.Keys)) { Notice?.Invoke("열쇠를 얻었습니다."); GameAudio.Play2D("ui_s2_maze_action_restored", 0.7f); }
                if (s.Spent > seen.Spent)
                {
                    Notice?.Invoke(s.Open == 0 ? "빨강 문이 모두 열렸지만, 파랑 문이 모두 닫혔습니다." : "파랑 문이 모두 열렸지만, 빨강 문이 모두 닫혔습니다.");
                    GameAudio.Play2D("ui_s2_maze_action_spent", 0.7f);
                    PlayDoorSounds(s.Open);
                }
                if (s.Stuck && !seen.Stuck) Notice?.Invoke("미로 실패! 남은 열쇠로 미로를 탈출할 수 없습니다.");
                if (s.Unlocked && !seen.Unlocked) Notice?.Invoke("봉인이 풀렸습니다!");
            }
        }

        // 문 색이 바뀔 때: 듣는 사람에게 가장 가까운 열리는 문 / 닫히는 문에서 한 번씩 (문마다 내면 시끄럽다)
        void PlayDoorSounds(int open)
        {
            PlayerController me = null;
            foreach (var x in PlayerController.All) if (x != null && x.IsLocal) { me = x; break; }
            if (me == null || view == null) return;
            Vector3 at = me.transform.position;
            Transform nearOpen = null, nearShut = null; float dOpen = float.MaxValue, dShut = float.MaxValue;
            for (int e = 0; e < DoorMazeModel.Edges && e < doors.Length; e++)
            {
                if (doors[e] == null || view.Color[e] < 0) continue;
                float d = (doors[e].position - at).sqrMagnitude;
                if (view.Color[e] == open) { if (d < dOpen) { dOpen = d; nearOpen = doors[e]; } }
                else if (d < dShut) { dShut = d; nearShut = doors[e]; }
            }
            if (nearOpen != null) GameAudio.PlayAt("sfx_s2_maze_door_open", nearOpen.position, 0.9f, 1f, null, 5f, 40f);
            if (nearShut != null) GameAudio.PlayAt("sfx_s2_maze_door_close", nearShut.position, 0.9f, 1f, null, 5f, 40f);
        }

        // 내 캐릭터 순간이동: 라운드가 바뀌면(막힘 뒤 새 배치) 미로 안에 있던 사람은 앞마당으로 (함정은 CrushLocals가 죽이고 앞마당에서 부활), 순간이동 횟수가 바뀌면 판정 방으로
        void MoveOnStateChange(IDoorMazeState st)
        {
            var s = st.Snap;
            if (!seenInit)
            {
                seenInit = true; seenRound = st.Round; seenWarp[0] = s.WarpA; seenWarp[1] = s.WarpB;
                return;
            }
            bool trapped = s.Collapse != seen.Collapse, newRound = st.Round != seenRound && !trapped;
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal || p.IsDead) continue;
                int actor = Actor(p.Role);
                if (actor < 0) continue;
                if (newRound)
                {
                    if (InMaze(p.transform.position, out _, out _)) p.Teleport(EntryFront(actor), FaceNorth);
                }
                else if (s.Warp(actor) != seenWarp[actor] && s.HasEntered(actor))
                    p.Teleport(SafePoint(s.Room(actor), actor), FaceNorth);
                if (tracks.TryGetValue(p, out var t)) t.room = -1;
            }
            seenRound = st.Round; seenWarp[0] = s.WarpA; seenWarp[1] = s.WarpB;
            seen.CopyFrom(s);
        }

        static Quaternion FaceNorth => Quaternion.identity;

        // ---- 함정 붕괴 ----
        // 천장 조각(6×6m)마다 조금씩 다르게 떨어진다. 겉모습만 움직이고 충돌은 그대로.
        // 조각은 정적 묶음(Static Batching)에서 빠져 있어야 움직인다 → Editor/DoorMazeCeilingUnbatch가 Play·빌드 때 처리.
        Transform[] pieces; Vector3[] pieceHome; Quaternion[] pieceHomeRot;

        void InitPieces()
        {
            if (pieces != null) return;
            var list = new List<Transform>();
            foreach (var c in ceilings)
            {
                var dress = c ? c.Find("_Dress") : null;
                if (dress != null) foreach (Transform t in dress) list.Add(t);
                else if (c) list.Add(c);
            }
            pieces = list.ToArray();
            pieceHome = new Vector3[pieces.Length]; pieceHomeRot = new Quaternion[pieces.Length];
            for (int i = 0; i < pieces.Length; i++) { pieceHome[i] = pieces[i].position; pieceHomeRot[i] = pieces[i].rotation; }
        }

        void RestorePieces()
        {
            for (int i = 0; i < pieces.Length; i++) if (pieces[i]) pieces[i].SetPositionAndRotation(pieceHome[i], pieceHomeRot[i]);
        }

        bool layoutHeld; // 함정에 걸린 뒤 천장이 덮칠 때까지 새 배치 반영을 미룬다

        IEnumerator Collapse()
        {
            collapsing = true;
            ReadingKind = Target.None; ReadingIndex = -1;
            InitPieces();
            CollapseStarted?.Invoke();
            Debug.Log("[Z5] 함정 → 천장 붕괴");
            const float maxDelay = 0.35f;
            float gravity = Mathf.Max(1f, collapseGravity);
            float crushAt = collapseRumble + Mathf.Sqrt(2f * 2.4f / gravity) + maxDelay * 0.5f; // 조각 아랫면이 머리 높이쯤 온 때
            float end = collapseRumble + maxDelay + Mathf.Sqrt(2f * collapseDrop / gravity);
            bool crushed = false;
            for (float t = 0f; t < end || !crushed; t += Time.deltaTime)
            {
                for (int i = 0; i < pieces.Length; i++)
                {
                    if (pieces[i] == null) continue;
                    float r = Mathf.Repeat(i * 0.618f, 1f), q = Mathf.Repeat(i * 0.377f + 0.2f, 1f);
                    float fall = Mathf.Max(0f, t - collapseRumble - r * maxDelay);
                    float drop = Mathf.Min(collapseDrop, 0.5f * gravity * fall * fall), k = drop / Mathf.Max(0.01f, collapseDrop);
                    var shake = drop < collapseDrop ? new Vector3(Mathf.Sin(t * 42f + i), Mathf.Sin(t * 37f + i * 2f) * 0.5f, Mathf.Sin(t * 47f + i * 3f)) * (0.06f * Mathf.Clamp01(t / 0.3f)) : Vector3.zero;
                    pieces[i].SetPositionAndRotation(pieceHome[i] + Vector3.down * drop + shake,
                        Quaternion.Euler((r - 0.5f) * 2f * collapseTilt * k, 0f, (q - 0.5f) * 2f * collapseTilt * k) * pieceHomeRot[i]);
                }
                if (!crushed && t >= crushAt) { crushed = true; CollapseImpact?.Invoke(); layoutHeld = false; Apply(); CrushLocals(); }
                yield return null;
            }
            // 부활(화면이 어두운 때)하면 천장을 되돌린다. 구경하던 PC도 비슷한 때에 되돌린다
            for (float t = 0f; t < 6f; t += Time.deltaTime)
            {
                bool dead = false;
                foreach (var p in PlayerController.All) if (p != null && p.IsLocal && p.IsDead) dead = true;
                if (!dead && (crushedAny || t > 1.2f)) break;
                yield return null;
            }
            RestorePieces();
            foreach (var t in tracks.Values) t.room = -1;
            collapsing = false;
            Notice?.Invoke("새로운 미로를 만들었습니다.");
            GameAudio.Play2D("sfx_s2_maze_rearrange", 0.8f);
        }

        bool crushedAny;

        // 각 PC는 자기 캐릭터만: 미로 안에 있으면 죽고 앞마당의 자기 입구 포털 앞에서 부활. 가루 연출·페이드는 PlayerRespawn이 한다
        void CrushLocals()
        {
            crushedAny = false;
            var st = State;
            if (st == null || !st.Ready) return;
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal || p.IsDead || !InMaze(p.transform.position, out _, out _)) continue;
                int actor = Actor(p.Role);
                if (actor < 0) continue;
                var at = EntryFront(actor);
                var respawn = p.GetComponent<PlayerRespawn>();
                if (respawn != null) respawn.KillAndRespawnAt(at, FaceNorth);
                if (p.IsDead) crushedAny = true;
                else p.Teleport(at, FaceNorth); // 부활 직후 무적 등으로 죽지 않았으면 자리만 옮긴다
            }
        }

        // 방금 닫힌 문에 서 있는 내 캐릭터는 자기 방으로 (원격 위치가 늦게 와 끼임 판정이 놓친 경우)
        void PushOutOfClosedDoors(int openColor)
        {
            var s = State.Snap;
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal || p.IsDead) continue;
                int actor = Actor(p.Role);
                if (actor < 0 || !s.HasEntered(actor)) continue;
                for (int e = 0; e < DoorMazeModel.Edges; e++)
                {
                    if (doors[e] == null || view.Color[e] < 0 || view.Color[e] == openColor) continue;
                    if (Vector3.Distance(p.transform.position + Vector3.up * 1.5f, doors[e].position) < doorPushRange)
                    {
                        p.Teleport(SafePoint(s.Room(actor), actor), p.transform.rotation);
                        break;
                    }
                }
            }
        }

        // 열린 색(openColor) 문 통로에 누가 서 있는가 (판정 주인이 문 전환 전에 부른다. 원격 캐릭터 포함)
        public bool BodyInOpenDoorway(int openColor)
        {
            if (view == null) return false;
            foreach (var p in PlayerController.All)
            {
                if (p == null || p.IsDead || !p.isActiveAndEnabled) continue;
                var pos = p.transform.position;
                for (int e = 0; e < DoorMazeModel.Edges && e < doors.Length; e++)
                {
                    if (doors[e] == null || view.Color[e] != openColor) continue;
                    var d = pos - doors[e].position;
                    bool thinAlongX = doors[e].lossyScale.x < doors[e].lossyScale.z;
                    float across = thinAlongX ? Mathf.Abs(d.x) : Mathf.Abs(d.z);
                    float along = thinAlongX ? Mathf.Abs(d.z) : Mathf.Abs(d.x);
                    if (across < doorwayBox.x && along < doorwayBox.y && d.y > -3f && d.y < 1f) return true;
                }
            }
            return false;
        }

        // ---- 단서판 그림 (시제품 BuildClueArt: 태양·달 문장 + 태양·달 순서 또는 인물 수) ----
        void BuildClueGlyphs()
        {
            for (int n = 0; n < clues.Length && n < view.ClueRooms.Length; n++)
            {
                var panel = clues[n];
                if (panel == null) continue;
                var old = panel.Find("Glyphs");
                if (old) Destroy(old.gameObject);
                var g = new GameObject("Glyphs").transform;
                g.SetParent(panel, false);
                // 판 앞면 = 판의 -z 쪽 (판은 남쪽을 보도록 180도 돌아 있다 → 로컬 -z가 방 안쪽)
                bool sun = view.ClueIsSun(n);
                // 문양은 그림을 붙인 얇은 판(Quad, 앞면 = 로컬 -z) (2026-12-06, 기본 도형 → VARCO 문양 그림)
                var emblem = Glyph(g, new Vector3(0f, 0.42f, -0.12f), new Vector3(0.62f, 0.62f, 1f), Quaternion.identity, sun ? sunMat : moonMat);
                emblem.name = sun ? "Emblem_GoldSun" : "Emblem_ScratchedMoon";
                for (int i = 0; i < view.ClueScratches(n); i++)
                    Glyph(g, new Vector3(-0.15f + i * 0.13f, 0.42f, -0.125f), new Vector3(0.07f, 0.46f, 1f), Quaternion.Euler(0f, 0f, 20f), scratchMat).name = "Scratch"; // 초승달 몸통(왼쪽) 안에

                int amount = view.ClueAmount(n);
                bool row = view.ClueIsRow(n);
                for (int i = 0; i < amount; i++)
                {
                    float x = (i - (amount - 1) * 0.5f) * 0.22f; // 4개가 판 테두리 안에 들도록 (Fable 점검 2026-12-06)
                    var mark = row
                        ? Glyph(g, new Vector3(x, -0.25f, -0.12f), new Vector3(0.21f, 0.21f, 1f), Quaternion.identity, sun ? sunMat : moonMat) // 함정 단서는 순서도 달로
                        : Glyph(g, new Vector3(x, -0.26f, -0.12f), new Vector3(0.28f, 0.28f, 1f), Quaternion.identity, personMat);
                    mark.name = row ? (sun ? "SunOrder" : "MoonOrder") : "Person";
                }
            }
        }

        static Transform Glyph(Transform parent, Vector3 pos, Vector3 scale, Quaternion rot, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var col = go.GetComponent<Collider>();
            if (col) Destroy(col);
            var t = go.transform;
            t.SetParent(parent, false);
            t.localPosition = pos; t.localRotation = rot; t.localScale = scale;
            var r = go.GetComponent<Renderer>();
            if (mat != null) r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return t;
        }

        // ---- 글 (HUD가 쓴다. 기획서 문장. 함정 단서의 순서는 태양 대신 검은 달, KJ 2026-12-12) ----
        public string ClueText(int n)
        {
            if (view == null || n < 0 || n >= view.ClueRooms.Length) return "";
            int amount = view.ClueAmount(n);
            string what = view.ClueIsSun(n) ? "봉인의 방을 찾으리라" : "그 방에 발을 들이지 말라";
            return view.ClueIsRow(n)
                ? $"{amount}번째 {(view.ClueIsSun(n) ? "태양이" : "검은 달이")} 떠오른 날, {what}."
                : $"벽화 속 인물 {amount}명 — {what}.";
        }

        public const string DiaryText = "서쪽에서 창조된 문명이\n비로소 빛을 발하리.\n첫 번째 태양은 북쪽의 끝에서 떠올랐고,\n그 빛은 동쪽으로 퍼져나갔다.";
        public const string MuralText = "태양의 순서 = 줄 (북 → 남)\n인물의 수 = 칸 (서 → 동)";

        // 시작 방 유골 a의 지도가 가리키는 방 (그 시작 방)
        public int RemainsRoom(int a) => view != null && a >= 0 && a < 2 ? view.Starts[a] : -1;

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

        public bool InMaze(Vector3 world, out int room, out bool interior)
        {
            var p = world - origin;
            int x = Mathf.FloorToInt(p.x / roomWidth), zRow = Mathf.FloorToInt(p.z / cell);
            room = (3 - zRow) * 4 + x;
            bool inside = x >= 0 && x < 4 && zRow >= 0 && zRow < 4 && p.y > -2f && p.y < 8f;
            interior = inside && Mathf.Abs(p.x - (x + 0.5f) * roomWidth) < roomWidth * 0.5f - roomInset && Mathf.Abs(p.z - (zRow + 0.5f) * cell) < cell * 0.5f - roomInset;
            return inside;
        }

        bool InForecourt(Vector3 world)
        {
            var rel = world - origin;
            return rel.z < 0f && rel.z > -8f && rel.x > -2f && rel.x < roomWidth * 4f + 2f && Mathf.Abs(rel.y) < 3f;
        }

        void Update()
        {
            var st = State;
            if (st == null || !st.Ready) return;
            if (appliedSeed != st.Seed) Apply();
            AnimateGates();
            st.Tick();
            SubscribeLocals();

            var s = st.Snap;
            if (s.Cleared && !clearHandled && !clearing) StartCoroutine(ClearMove());
            else if (!clearing && !collapsing)
                foreach (var p in PlayerController.All)
                    if (p != null && p.IsLocal && !p.IsDead) TrackPlayer(p, st);
            UpdateViewer(st);
        }

        void TrackPlayer(PlayerController p, IDoorMazeState st)
        {
            int actor = Actor(p.Role);
            if (actor < 0) return;
            var s = st.Snap;
            if (!tracks.TryGetValue(p, out var t)) tracks[p] = t = new Track();
            if (s.Cleared) { if (InMaze(p.transform.position, out _, out _)) MoveToNextZone(p, actor); return; }

            bool entered = s.HasEntered(actor);
            if (!InMaze(p.transform.position, out int room, out bool interior))
            {
                // 이미 들어간 사람이 앞마당으로 돌아와 있으면(체크포인트 부활 등) 판정 방으로 들여보낸다
                if (entered && InForecourt(p.transform.position)) p.Teleport(SafePoint(s.Room(actor), actor), FaceNorth);
                t.room = -1;
                return;
            }
            if (!interior) return;
            if (!entered) { p.Teleport(EntryFront(actor), FaceNorth); t.room = -1; return; } // 포털 없이 들어옴 (벽 타기 등)

            int stateRoom = s.Room(actor);
            if (room == stateRoom) { t.room = -1; TryPortal(p, actor, st); return; }
            int e = view != null ? view.Edge(stateRoom, room) : -1;
            bool legal = e >= 0 && view.Passable(e, s.Open);
            if (!legal) { p.Teleport(SafePoint(stateRoom, actor), p.transform.rotation); t.room = -1; return; }
            if (t.room != room || t.round != st.Round)
            {
                st.Request(DoorMazeCommand.Move, actor, room, st.Round);
                t.room = room; t.round = st.Round; t.since = Time.time;
            }
            else if (Time.time - t.since > reportTimeout)
            {
                // 주인이 받아들이지 않았다 (그 사이 문이 닫힘 등) → 원래 방으로
                p.Teleport(SafePoint(stateRoom, actor), p.transform.rotation);
                t.room = -1;
            }
        }

        void TryPortal(PlayerController p, int actor, IDoorMazeState st)
        {
            var s = st.Snap;
            if (!s.Unlocked || exitPortal == null || (s.Portal & (1 << actor)) != 0 || s.Room(actor) != view.Exit) return;
            var d = p.transform.position - exitPortal.position; d.y = 0f;
            if (d.magnitude > portalRange || Time.time - portalSentAt < reportTimeout) return;
            portalSentAt = Time.time;
            st.Request(DoorMazeCommand.Portal, actor, 0, st.Round);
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

        void UpdateViewer(IDoorMazeState st)
        {
            var v = Viewer();
            ViewerActor = v != null ? Actor(v.Role) : -1;
            var look = LookFor(v);
            ViewerInMaze = look.inMaze;
            ViewerInZone = look.inZone;
            FocusKind = look.kind; FocusIndex = look.index; FocusBlock = look.block;
            // 읽는 중인 판에서 멀어지면 닫는다
            if (ReadingKind != Target.None)
            {
                var at = ReadingKind == Target.Remains && ReadingIndex == 1 && v != null && MuralGap(v.transform.position) < Flat(v.transform.position, startRemains[1].position) ? Mural
                    : ReadingKind == Target.Clue ? clues[ReadingIndex] : ReadingKind == Target.Owl ? Owls.statues[ReadingIndex] : startRemains[ReadingIndex];
                if (v == null || at == null || !at.gameObject.activeInHierarchy || Flat(v.transform.position, at.position) > interactRange + 1.5f)
                { ReadingKind = Target.None; ReadingIndex = -1; }
            }
            if (v != null) v.MazeReading = ReadingKind == Target.None ? 0 : ((int)ReadingKind << 8) | (ReadingIndex + 1);
        }

        /// <summary>한 플레이어 시점의 안내 상태 (안내 화면이 쓴다. 관전 화면은 보고 있는 플레이어로 부른다)</summary>
        public struct ViewerLook
        {
            public bool inZone, inMaze;
            public Target kind;
            public int index;
            public Block block;
        }

        public ViewerLook LookFor(PlayerController v)
        {
            var look = new ViewerLook { kind = Target.None, index = -1, block = Block.None };
            var st = State;
            if (v == null || st == null || !st.Ready || view == null) return look;
            var s = st.Snap;
            look.inMaze = !clearing && !s.Cleared && InMaze(v.transform.position, out _, out _);
            look.inZone = !clearing && !s.Cleared && (look.inMaze || InForecourt(v.transform.position));
            int actor = Actor(v.Role);
            if (look.inZone && actor >= 0 && !v.IsDead && !collapsing)
                FindTarget(v, actor, st, out look.kind, out look.index, out look.block);
            return look;
        }

        // 부엉이 석상 (씬에만 있을 수 있다 — 없으면 null)
        DoorMazeNorthLandmarks owls; bool owlsLooked;
        DoorMazeNorthLandmarks Owls
        {
            get { if (!owlsLooked) { owlsLooked = true; owls = GetComponent<DoorMazeNorthLandmarks>(); } return owls; }
        }

        // 블루 시작 방 벽화 (2026-12-12): 유골에서 6.7m 떨어진 남쪽 벽에 있어 유골 자리(startRemains)로는 닿지 않는다.
        // 겉모습 오브젝트라 이름으로 찾는다 (startRemains[1]/_Look/Mural, Stage2PropDresser가 만든 것). 없으면 null
        const float MuralHalfWidth = 1.4f;
        Transform mural; bool muralLooked;
        Transform Mural
        {
            get
            {
                if (!muralLooked)
                {
                    muralLooked = true;
                    if (startRemains.Length > 1 && startRemains[1] != null) mural = startRemains[1].Find("_Look/Mural");
                }
                return mural;
            }
        }

        // 벽화 판까지 남은 수평 거리 (판 너비를 뺀 값)
        float MuralGap(Vector3 pos)
        {
            if (Mural == null) return float.MaxValue;
            var d = pos - Mural.position;
            return new Vector2(Mathf.Max(0f, Mathf.Abs(d.x) - MuralHalfWidth), d.z).magnitude;
        }

        static float Flat(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }

        // E로 할 수 있는 가장 가까운 대상 (시제품 Interact 우선순위: 포털 → 열쇠 → 단서 → 지도 → 봉인 → 문)
        void FindTarget(PlayerController p, int actor, IDoorMazeState st, out Target kind, out int index, out Block block)
        {
            kind = Target.None; index = -1; block = Block.None;
            var s = st.Snap;
            var pos = p.transform.position;
            if (!s.HasEntered(actor))
            {
                for (int a = 0; a < 2; a++)
                {
                    if (entryPortals[a] == null || Flat(pos, entryPortals[a].position) > interactRange) continue;
                    kind = Target.EntryPortal; index = a;
                    if (a != actor) block = Block.OtherPortal;
                    else if (s.Stuck) block = Block.Cooldown;
                    if (a == actor) return;
                }
                return;
            }
            if (!InMaze(pos, out _, out _)) return;
            int room = s.Room(actor);
            for (int k = 0; k < view.Keys.Length && k < keys.Length; k++)
                if (keys[k] != null && view.Keys[k] == room && (s.Keys & (1 << k)) == 0 && Flat(pos, keys[k].position) < interactRange)
                { kind = Target.Key; index = k; return; }
            for (int c = 0; c < view.ClueRooms.Length && c < clues.Length; c++)
                if (clues[c] != null && view.ClueRooms[c] == room && Flat(pos, clues[c].position) < interactRange)
                { kind = Target.Clue; index = c; return; }
            for (int a = 0; a < 2; a++)
                if (startRemains[a] != null && view.Starts[a] == room && Flat(pos, startRemains[a].position) < interactRange)
                { kind = Target.Remains; index = a; return; }
            // 블루 벽화: 바로 옆(3.5m)에 남쪽 문이 있어 둘 중 가까운 쪽을 고른다
            if (Mural != null && view.Starts[1] == room)
            {
                float gap = MuralGap(pos), doorD = float.MaxValue;
                for (int e = 0; e < DoorMazeModel.Edges && e < doors.Length; e++)
                    if (doors[e] != null && view.Color[e] >= 0 && view.Color[e] != s.Open && (view.From[e] == room || view.To[e] == room))
                        doorD = Mathf.Min(doorD, Flat(pos, doors[e].position));
                if (gap < interactRange && gap < doorD) { kind = Target.Remains; index = 1; return; }
            }
            // 북쪽을 보는 부엉이 석상 (봉인과 겹치는 자리에서는 가까운 쪽)
            if (Owls != null)
            {
                float sealD = room < seals.Length && seals[room] != null ? Flat(pos, seals[room].position) : float.MaxValue;
                for (int o = 0; o < Owls.statues.Length && o < Owls.placedRooms.Length; o++)
                {
                    if (Owls.statues[o] == null || Owls.placedRooms[o] != room) continue;
                    float d = Flat(pos, Owls.statues[o].position);
                    if (d < interactRange && d < sealD) { kind = Target.Owl; index = o; return; }
                }
            }
            if (room < seals.Length && seals[room] != null && Flat(pos, seals[room].position) < interactRange)
            {
                kind = Target.Seal; index = room;
                if (s.Unlocked) { kind = Target.None; index = -1; }
                else if (room != view.Exit) block = Block.WrongSeal;
                else if (s.Entered != 3 || s.RoomA != room || s.RoomB != room) block = Block.NeedPartner;
                if (kind != Target.None) return;
            }
            int best = -1; float bestD = interactRange;
            for (int e = 0; e < DoorMazeModel.Edges && e < doors.Length; e++)
            {
                if (doors[e] == null || view.Color[e] < 0 || view.Color[e] == s.Open || (view.From[e] != room && view.To[e] != room)) continue;
                float d = Vector3.Distance(pos + Vector3.up * 1.5f, doors[e].position);
                if (d < bestD) { bestD = d; best = e; }
            }
            if (best < 0) return;
            kind = Target.Door; index = best;
            if (s.Unlocked) { kind = Target.None; index = -1; }
            else if (!view.CanUnlock(best, actor)) block = Block.OtherDoor;
            else if (s.Inventory <= 0) block = Block.NoKeys;
            else if (s.Stuck || Time.time < nextSwitchLocal) block = Block.Cooldown;
            else if (BodyInOpenDoorway(s.Open)) block = Block.Pinch;
        }

        void OnInteract(PlayerController p)
        {
            var st = State;
            if (st == null || !st.Ready || clearing || collapsing || p == null || p.IsDead) return;
            var s = st.Snap;
            if (s.Cleared) return;
            int actor = Actor(p.Role);
            if (actor < 0) return;
            FindTarget(p, actor, st, out var kind, out int index, out var block);
            switch (kind)
            {
                case Target.EntryPortal:
                    if (block == Block.OtherPortal) return; // 화면 아래 안내가 이미 떠 있다
                    if (block != Block.None) return;
                    st.Request(DoorMazeCommand.Enter, actor, 0, st.Round);
                    break;
                case Target.Key:
                    st.Request(DoorMazeCommand.PickKey, actor, index, st.Round);
                    break;
                case Target.Clue:
                    st.Request(DoorMazeCommand.ReadClue, actor, index, st.Round);
                    ToggleReading(Target.Clue, index);
                    break;
                case Target.Remains:
                    ToggleReading(Target.Remains, index);
                    break;
                case Target.Owl:
                    ToggleReading(Target.Owl, index);
                    break;
                case Target.Seal:
                    if (block == Block.WrongSeal) { Notice?.Invoke("단서를 해독하세요."); return; }
                    if (block == Block.NeedPartner) { Notice?.Invoke("두 플레이어가 함께 모여야 합니다."); return; }
                    st.Request(DoorMazeCommand.Seal, actor, index, st.Round);
                    break;
                case Target.Door:
                    if (block == Block.OtherDoor) { Notice?.Invoke(view.Color[index] == 0 ? "빨강 문은 레드만 열 수 있어요" : "파랑 문은 블루만 열 수 있어요"); return; }
                    if (block == Block.NoKeys) { Notice?.Invoke("열쇠가 부족합니다."); return; }
                    if (block == Block.Pinch) { Notice?.Invoke("문 사이에서 한 걸음 물러난 뒤 다시 열어 주세요"); return; }
                    if (block != Block.None) return;
                    nextSwitchLocal = Time.time + switchCooldown;
                    st.Request(DoorMazeCommand.Switch, actor, index, st.Round);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    Debug.Log($"[Z5] 문 전환 요청 {p.Role} 문 {index} 라운드 {st.Round}");
#endif
                    break;
            }
        }

        void ToggleReading(Target kind, int index)
        {
            if (ReadingKind == kind && ReadingIndex == index) { ReadingKind = Target.None; ReadingIndex = -1; }
            else { ReadingKind = kind; ReadingIndex = index; }
        }

        // ---- 통과 ----
        IEnumerator ClearMove()
        {
            clearing = true;
            Notice?.Invoke("둘 다 출구 포털에 들어갔어요! 다음 구역으로 이동합니다");
            GameAudio.Play2D("sfx_s2_maze_exit", 0.9f);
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
        // ---- 한 에디터 2인 봇·시험용 ----
        public string DebugDescribe()
        {
            var st = State;
            if (st == null || view == null) return "준비 안 됨";
            var s = st.Snap;
            return $"라운드={st.Round} 시드={st.Seed} 시작=레드R{view.Starts[0] + 1}/블루R{view.Starts[1] + 1} 출구=R{view.Exit + 1} 함정={string.Join(",", Array.ConvertAll(view.Traps, r => "R" + (r + 1)))} "
                + $"열쇠방={string.Join(",", Array.ConvertAll(view.Keys, r => "R" + (r + 1)))} 열린색={(s.Open == 0 ? "빨강" : "파랑")} 열쇠={s.Inventory}(주움 {DoorMazeModel.Count(s.Keys)}/씀 {s.Spent}) "
                + $"방=레드R{s.RoomA + 1}/블루R{s.RoomB + 1} 입장={s.Entered} 단서={s.Clues:X} 봉인={s.Unlocked} 포털={s.Portal} 통과={s.Cleared} 막힘={s.Stuck}";
        }
        public Vector3 DebugDoorPosition(int edge) => doors[edge] != null ? doors[edge].position : Vector3.zero;
        public Vector3 DebugKeyPosition(int k) => keys[k] != null ? keys[k].position : Vector3.zero;
        public Vector3 DebugCluePosition(int n) => clues[n] != null ? clues[n].position : Vector3.zero;
        public Vector3 DebugRemainsPosition(int a) => startRemains[a] != null ? startRemains[a].position : Vector3.zero;
        public Vector3 DebugSealPosition(int room) => seals[room] != null ? seals[room].position : Center(room);
        public Vector3 DebugExitPortalPosition() => exitPortal != null && view != null ? Center(view.Exit) + exitPortalOffset : Vector3.zero;
        public Vector3 DebugEntryPortalPosition(int a) => entryPortals[a] != null ? entryPortals[a].position : Vector3.zero;

        // 시험용 치트 (기획서 F3 열쇠 충전 / F8 새 퍼즐 / F7 출구 방 이동). 개발자 키 대신 봇 명령에서 부른다 (사용자 결정 2026-12-06).
        // fillkeys · reroll · toexit · wastekeys · stuck. 온라인은 방장 PC에서만 된다.
        public bool DebugCommand(string what) => State != null && State.DebugCommand(what);
#endif
    }
}
