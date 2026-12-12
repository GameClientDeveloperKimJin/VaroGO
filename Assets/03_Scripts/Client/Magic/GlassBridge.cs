using System;
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z1 비대칭 유리 다리 (5열 × 6줄 = 30칸).
    // - 줄마다 안전 칸은 1칸(빨강 또는 파랑) 또는 2칸(빨강 + 파랑). 어느 색이든 두 사람 모두 밟을 수 있다.
    //   색은 "탑뷰에서 누가 그 칸을 볼 수 있느냐"만 뜻한다 (TopViewConsole을 켜면 자기 색 칸만 표시).
    // - 모든 칸은 서 있으면 흔들리다 깨진다. 가짜 칸은 짧게, 안전 칸은 오래.
    // - 한 명이라도 떨어지면 배치를 새로 뽑고, 깨진 칸을 되살리고, 다리 구역에 있는 두 사람 모두 시작점으로 돌아간다.
    // 온라인: 같은 오브젝트의 IGlassBridgeState(NetGlassBridgeState)가 배치·깨진 칸·라운드를 공유한다.
    //   깨짐 판정·추락 판정은 각자 자기 캐릭터만, 자기 PC에서 한다. 순간이동은 플레이어 동기화가 전달한다.
    public class GlassBridge : MonoBehaviour
    {
        public const int Rows = 5;
        public const int Cols = 5;
        public const int TileCount = Rows * Cols;

        [Tooltip("Glass_R{줄}_C{열} 칸들의 부모")]
        [SerializeField] Transform tilesRoot;
        [Tooltip("떨어졌을 때 돌아갈 시작 위치 (관측 발판 위). 빨강은 왼쪽, 파랑은 오른쪽으로 조금 벌려 세운다")]
        [SerializeField] Transform startPoint;
        [SerializeField, Min(0f)] float startSpread = 1.5f;
        [Header("탑뷰 표시")]
        [Tooltip("탑뷰를 켜면 내 색 칸의 유리를 이 재질로 바꾼다 (빨강 유리 / 파랑 유리). 비우면 유리 색은 그대로")]
        [SerializeField] Material redGlass;
        [SerializeField] Material blueGlass;
        [Tooltip("유리 색과 함께 칸 위에 색 원판도 띄운다 (예전 방식)")]
        [SerializeField] bool hintDisc;
        [Tooltip("칸 위 원판 재질: 빨강 / 파랑 (hintDisc를 켰을 때만)")]
        [SerializeField] Material redHint;
        [SerializeField] Material blueHint;

        [Header("깨짐 (초)")]
        // 가짜 칸은 밟는 순간 내 화면에서 바로 깨지고, 착지할 때까지 점프·조작 없이 떨어진다 (점프 연타로 건너기 방지)
        [Tooltip("안전 칸도 이 시간 이상 계속 서 있으면 깨진다 (시간 압박)")]
        [SerializeField, Min(0.05f)] float safeBreakDelay = 3f;
        [Tooltip("깨지기 직전 이 시간 동안 흔들린다")]
        [SerializeField, Min(0f)] float shakeTime = 0.6f;
        [Tooltip("흔들림 세기 (m)")]
        [SerializeField, Min(0f)] float shakeAmount = 0.05f;

        [Header("구역 (월드 좌표)")]
        [Tooltip("이 높이 아래로 떨어지면 실패 (다리 윗면 기준 약 0)")]
        [SerializeField] float fallHeight = -1.5f;
        [Tooltip("실패 때 시작점으로 돌려보낼 범위 (관측 발판 ~ 도착 발판)")]
        [SerializeField] Bounds zone = new Bounds(new Vector3(0f, -1f, 33f), new Vector3(26f, 16f, 44f));

        [Header("추락 연출 (초)")]
        [Tooltip("떨어진 뒤 카메라를 그 자리에 세워 두고 떨어지는 모습을 보여 주는 시간. 끝나면 시작점으로 돌아간다")]
        [SerializeField, Min(0f)] float fallWatchSeconds = 1.2f;
        [Tooltip("보여 주는 시간의 마지막 이만큼 동안 화면이 어두워진다")]
        [SerializeField, Min(0f)] float fallFadeSeconds = 0.3f;
        [Tooltip("가짜 칸을 밟았을 때 아래로 떨어뜨리는 속도 (m/s)")]
        [SerializeField, Min(0f)] float fakeDropSpeed = 3f;
        [Tooltip("가짜 칸을 밟았을 때 깨진 칸 가운데 쪽으로 미는 옆 속도 (m/s). 두 칸 사이 이음새에 서 있었으면 옆 칸 모서리에서 미끄러져 빠진다")]
        [SerializeField, Min(0f)] float fakeSlideSpeed = 2.5f;

        class Tile
        {
            public Transform transform;
            public Vector3 basePosition;
            public Collider[] colliders;
            public Renderer[] renderers;
            public Material baseMaterial; // 모두에게 똑같이 보이는 유리 (씬에 넣어 둔 재질)
            public Mesh mesh;             // 깨진 조각에도 같은 유리 모양을 쓴다
            public GameObject hint;
            public bool occupied;  // 이번 프레임에 누군가 서 있다
            public float stood;    // 누군가 계속 서 있는 시간 (흔들림 표시용)
            public float myStood;  // 내 캐릭터가 서 있는 시간 (로컬 몸 중 가장 긴 값)
            public readonly float[] stoodBy = new float[MaxLocals]; // 로컬 몸마다 서 있는 시간 (온라인은 0번만 씀)
            public bool requested; // 이번 라운드에 깨짐 요청을 보냈다
            public bool predicted; // 공유 상태가 오기 전에 내 화면에서 먼저 깼다 (이번 라운드 동안 유지)
            public bool shownBroken; // 화면에 깨진 상태로 보이는 중
            public bool cracked;     // 흔들림 시작 소리를 냈다
        }

        // 떨어진 로컬 몸 하나의 추락 보기 상태
        class FallWatch
        {
            public PlayerController player;
            public float endsAt;
            public int round;
            public bool fading;
            public CinemachineCamera cam;
            public Transform prevTarget;
            public GameObject hold;
            public CinemachineDeoccluder deoccluder;
            public CinemachineOrbitalFollow orbit;
            public float prevRadius;
        }
        readonly List<FallWatch> watches = new List<FallWatch>();

        class Shard
        {
            public Transform t;
            public Vector3 v;
            public Vector3 spin;
            public float life;
        }

        Tile[] tiles;
        // 로컬 몸 수. 온라인은 1, 한 에디터 2인 테스트(DuoPlaytest)는 2
        const int MaxLocals = 2;
        readonly PlayerController[] locals = new PlayerController[MaxLocals];
        // 로컬 몸마다 이번 프레임에 밟은 칸들. 발 둘레로 판정하므로 두 칸 사이 이음새에 서면 두 칸 모두 들어간다
        readonly List<int>[] localTiles = { new List<int>(), new List<int>() };
        readonly List<int> otherTiles = new List<int>();
        readonly List<int> dropTiles = new List<int>();

        // 가짜 칸에서 떨어지는 몸이 옆 칸 가장자리에 걸리지 않게 잠시 충돌을 끈 짝들 (시작점으로 돌아갈 때 되돌린다)
        struct IgnoredPair { public PlayerController player; public Collider body; public Collider tile; public float until; }
        readonly List<IgnoredPair> ignored = new List<IgnoredPair>();
        const float DefaultBodyRadius = 0.4f;
        // 발밑 칸이 깨져 떨어지는 몸은 잠시 칸 판정을 쉰다 (떨어지면서 옆 칸을 '밟은' 것으로 잡아 그 칸까지 깨지 않게)
        readonly Dictionary<PlayerController, float> skipDetectUntil = new Dictionary<PlayerController, float>();
        const float SkipDetectSeconds = 1f;
        readonly List<Shard> shards = new List<Shard>();
        float tileTop;

        long localLayout;
        int localBroken;
        int localRound;
        int appliedBroken = -1;
        long appliedLayout = -1;
        int appliedRound = -1;
        bool hintsOn;
        float graceUntil;

        IGlassBridgeState net;
        bool netResolved;
        IGlassBridgeState Net
        {
            get
            {
                if (!GameServices.IsOnline) return null;
                if (!netResolved)
                {
                    netResolved = true;
                    net = GetComponent<IGlassBridgeState>();
                    if (net != null) { net.Changed += OnNetChanged; net.Failed += OnNetFailed; }
                }
                return net != null && net.Ready ? net : null;
            }
        }

        bool Ready => !GameServices.IsOnline || Net != null;
        long Layout => Net != null ? Net.Layout : localLayout;
        int Broken => Net != null ? Net.BrokenMask : localBroken;
        int Round => Net != null ? Net.Round : localRound;

        public static int Kind(long layout, int index) => (int)((layout >> (index * 2)) & 3L);
        public int KindOf(int index) => Kind(Layout, index);
        public bool HintsVisible => hintsOn;

        void Awake()
        {
            if (tilesRoot == null) tilesRoot = transform;
            tiles = new Tile[TileCount];
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Cols; c++)
                {
                    var t = tilesRoot.Find($"Glass_R{r + 1}_C{c + 1}");
                    if (t == null) { Debug.LogWarning($"[GlassBridge] Glass_R{r + 1}_C{c + 1} 칸이 없습니다", this); continue; }
                    var tile = new Tile
                    {
                        transform = t,
                        basePosition = t.localPosition,
                        colliders = t.GetComponents<Collider>(),
                        renderers = t.GetComponents<Renderer>(),
                    };
                    tile.baseMaterial = tile.renderers.Length > 0 && tile.renderers[0] != null ? tile.renderers[0].sharedMaterial : null;
                    var mf = t.GetComponent<MeshFilter>();
                    tile.mesh = mf != null ? mf.sharedMesh : null;
                    tile.hint = MakeHint(t);
                    tiles[r * Cols + c] = tile;
                    var b = tile.colliders.Length > 0 ? tile.colliders[0].bounds : new Bounds(t.position, Vector3.zero);
                    tileTop = b.max.y;
                }
        }

        GameObject MakeHint(Transform tile)
        {
            var old = transform.Find(tile.name + "_Hint"); // 다시 모을 때는 있던 것을 쓴다
            if (old != null) return old.gameObject;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = tile.name + "_Hint";
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(transform, true);
            var top = tile.GetComponent<Collider>() != null ? tile.GetComponent<Collider>().bounds.max.y : tile.position.y;
            go.transform.position = new Vector3(tile.position.x, top + 0.05f, tile.position.z);
            go.transform.localScale = new Vector3(1.6f, 0.04f, 1.6f);
            go.SetActive(false);
            return go;
        }

        void Start()
        {
            if (!GameServices.IsOnline) NewLocalRound();
            Apply();
        }

        void OnDestroy()
        {
            if (net != null) { net.Changed -= OnNetChanged; net.Failed -= OnNetFailed; }
            RestoreCollisions(null);
            foreach (var w in watches) ReleaseCamera(w);
            watches.Clear();
        }

        // ---- 배치 생성 (오프라인·방장 공용) ----
        // 앞에서 뒤까지 끊기지 않는 길(이웃 줄과 열 차이 1 이하)을 하나 만들고, 길의 색은 3:2(어느 색이 3인지는 무작위)로 섞는다.
        // 절반 정도의 줄에는 다른 색 안전 칸을 하나 더 둔다.
        public static long Generate(long previous)
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                long layout = 0;
                int major = UnityEngine.Random.value < 0.5f ? 1 : 2;
                int[] colors = new int[Rows];
                for (int i = 0; i < Rows; i++) colors[i] = i < (Rows + 1) / 2 ? major : 3 - major;
                for (int i = colors.Length - 1; i > 0; i--)
                {
                    int j = UnityEngine.Random.Range(0, i + 1);
                    int tmp = colors[i]; colors[i] = colors[j]; colors[j] = tmp;
                }
                int col = UnityEngine.Random.Range(0, Cols);
                for (int r = 0; r < Rows; r++)
                {
                    if (r > 0) col = Mathf.Clamp(col + UnityEngine.Random.Range(-1, 2), 0, Cols - 1);
                    layout |= (long)colors[r] << ((r * Cols + col) * 2);
                    if (UnityEngine.Random.value < 0.5f)
                    {
                        int other = UnityEngine.Random.Range(0, Cols - 1);
                        if (other >= col) other++;
                        layout |= (long)(3 - colors[r]) << ((r * Cols + other) * 2);
                    }
                }
                if (layout != previous) return layout;
            }
            return previous;
        }

        void NewLocalRound()
        {
            localLayout = Generate(localLayout);
            localBroken = 0;
            localRound++;
        }

        // ---- 공유 상태 반영 ----
        void OnNetChanged() => Apply();

        void OnNetFailed()
        {
            Apply();
            SendLocalPlayerBack();
        }

        void Apply()
        {
            if (tiles == null) return;
            if (!Ready)
            {
                // 배치가 오기 전에는 칸만 보여 준다 (아무것도 깨지지 않음)
                return;
            }
            long layout = Layout;
            int broken = Broken;
            int round = Round;
            if (layout != appliedLayout || round != appliedRound)
            {
                appliedLayout = layout;
                appliedRound = round;
                if (appliedRound >= 0 && round != appliedRound) GameAudio.Play2D("sfx_s2_glass_reset", 0.8f);
                RestoreCollisions(null); // 새 라운드: 떨어지던 몸의 칸 충돌을 되돌린다 (이미 칸 아래에 있다)
                foreach (var t in tiles) if (t != null) { t.stood = t.myStood = 0f; Array.Clear(t.stoodBy, 0, MaxLocals); t.requested = false; t.predicted = false; }
            }
            for (int i = 0; i < TileCount; i++)
            {
                var t = tiles[i];
                if (t == null) continue;
                bool isBroken = (broken & (1 << i)) != 0 || t.predicted;
                SetBrokenVisual(t, isBroken, appliedBroken >= 0);
                if (!isBroken && !t.requested) t.transform.localPosition = t.basePosition;
            }
            appliedBroken = broken;
            RefreshHints();
        }

        // 칸의 깨짐 겉모습·충돌. withShards면 새로 깨질 때 파편을 띄운다 (처음 접속해 받은 상태는 파편 없이)
        void SetBrokenVisual(Tile t, bool isBroken, bool withShards)
        {
            foreach (var c in t.colliders) if (c != null) c.enabled = !isBroken;
            foreach (var r in t.renderers) if (r != null) r.enabled = !isBroken;
            if (isBroken && !t.shownBroken && withShards)
            {
                SpawnShards(t);
                GameAudio.PlayAt("sfx_s2_glass_break", t.transform.position, 0.9f);
            }
            t.shownBroken = isBroken;
        }

        // ---- 탑뷰 표시 (TopViewConsole이 켠다) ----
        // viewerRole: 탑뷰를 보는 사람의 역할 (None이면 이 PC의 로컬 역할). 온라인은 PC마다 로컬이 한 명이라 같고,
        // 한 에디터 2인 테스트에서 블루가 볼 때도 블루 칸이 보이게 한다.
        public void SetHintsVisible(bool on, PlayerRole viewerRole = PlayerRole.None, bool bothColors = false)
        {
            hintBoth = bothColors;
            hintsOn = on;
            hintRole = viewerRole;
            RefreshHints();
        }
        PlayerRole hintRole = PlayerRole.None;
        bool hintBoth; // 관전: 두 사람이 동시에 탑뷰를 볼 때

        void RefreshHints()
        {
            if (tiles == null) return;
            var role = hintRole != PlayerRole.None ? hintRole : SwitchStates.LocalRole;
            bool all = MagicVisibility.DebugShowAll || hintBoth;
            long layout = Layout;
            int broken = Broken;
            for (int i = 0; i < TileCount; i++)
            {
                var t = tiles[i];
                if (t == null) continue;
                int kind = Kind(layout, i);
                bool mine = (kind == 1 && (role == PlayerRole.A_Red || all)) || (kind == 2 && (role == PlayerRole.B_Blue || all));
                bool show = hintsOn && Ready && mine && (broken & (1 << i)) == 0;

                // 유리 색: 내 색 칸만 빨강/파랑 유리로, 나머지는 공용 유리 (이 PC 화면에서만 바뀐다)
                var tint = show ? (kind == 1 ? redGlass : blueGlass) : null;
                var glass = tint != null ? tint : t.baseMaterial;
                if (glass != null)
                    foreach (var r in t.renderers)
                        if (r != null && r.sharedMaterial != glass) r.sharedMaterial = glass;

                if (t.hint == null) continue;
                bool disc = show && (hintDisc || tint == null);
                if (disc)
                {
                    var mat = kind == 1 ? redHint : blueHint;
                    var r = t.hint.GetComponent<Renderer>();
                    if (mat != null && r != null && r.sharedMaterial != mat) r.sharedMaterial = mat;
                }
                if (t.hint.activeSelf != disc) t.hint.SetActive(disc);
            }
        }

        // ---- 매 프레임: 서 있는 시간·흔들림·깨짐·추락 ----
        void Update()
        {
            UpdateShards();
            UpdateWatches();
            // 에디터에서 플레이 중 스크립트가 다시 컴파일되면 저장 안 되는 칸 목록이 비므로 다시 모은다
            if (tiles == null) Awake();
            if (tiles == null || !Ready) return;

            ReleaseLeftBodies();
            foreach (var t in tiles) if (t != null) t.occupied = false;
            int localCount = 0;
            foreach (var p in PlayerController.All)
            {
                if (p == null || p.IsDead || p.IsSeated) continue;
                bool isLocal = p.IsLocal && localCount < MaxLocals;
                var list = isLocal ? localTiles[localCount] : otherTiles;
                // 밟은 칸 (이음새면 몸을 받치는 양쪽 칸: 몸 반지름보다 조금 작게)
                if (isLocal && skipDetectUntil.TryGetValue(p, out float skipUntil) && Time.time < skipUntil) list.Clear();
                else TilesUnder(p.transform.position, BodyRadius(p) - 0.05f, true, list);
                if (isLocal) { locals[localCount] = p; localCount++; }
                foreach (int i in list) tiles[i].occupied = true;
            }

            int broken = Broken;
            long layout = Layout;
            for (int i = 0; i < TileCount; i++)
            {
                var t = tiles[i];
                if (t == null) continue;
                bool isBroken = (broken & (1 << i)) != 0 || t.predicted;
                if (isBroken) { t.stood = t.myStood = 0f; Array.Clear(t.stoodBy, 0, MaxLocals); continue; }
                // 흔들림은 누가 서 있든 두 화면에 보이고, 깨짐 요청은 내 캐릭터 시간으로만 보낸다
                t.stood = t.occupied ? t.stood + Time.deltaTime : 0f;
                // 내 캐릭터마다 따로 센다 (온라인은 로컬 1명이라 기존과 같다)
                bool mineOn = false;
                t.myStood = 0f;
                for (int k = 0; k < MaxLocals; k++)
                {
                    bool on = k < localCount && localTiles[k].Contains(i);
                    t.stoodBy[k] = on ? t.stoodBy[k] + Time.deltaTime : 0f;
                    if (on) mineOn = true;
                    if (t.stoodBy[k] > t.myStood) t.myStood = t.stoodBy[k];
                }

                bool fake = Kind(layout, i) == 0;
                if (fake)
                {
                    // 가짜 칸은 내 캐릭터가 닿는 순간 내 화면에서 바로 깨지고, 공유 상태에는 뒤이어 알린다.
                    // 같은 프레임에 점프해 빠져나가지 못하게 아래로 떨어뜨린다 (착지 전까지 점프·조작 불가).
                    // 두 칸 사이 이음새에 서 있었어도 옆 칸에 걸리거나 매달리지 않고 반드시 떨어진다
                    if (mineOn && !t.requested)
                    {
                        BreakNow(i);
                        for (int k = 0; k < localCount; k++)
                            if (localTiles[k].Contains(i) && locals[k] != null) DropThrough(locals[k], i, true);
                        continue;
                    }
                    // 상대가 서 있는 가짜 칸은 공유 상태가 올 때까지 흔들린다
                    if (t.occupied)
                    {
                        var j = new Vector3(UnityEngine.Random.Range(-1f, 1f), 0f, UnityEngine.Random.Range(-1f, 1f)) * shakeAmount * 1.4f;
                        t.transform.localPosition = t.basePosition + t.transform.parent.InverseTransformVector(j);
                    }
                    else t.transform.localPosition = t.basePosition;
                    continue;
                }
                float delay = safeBreakDelay;
                float shakeStart = Mathf.Max(0f, delay - shakeTime);
                if (t.stood <= 0f) t.cracked = false;
                if (t.stood > shakeStart)
                {
                    if (!t.cracked) { t.cracked = true; GameAudio.PlayAt("sfx_s2_glass_crack", t.transform.position, 0.8f); }
                    float k = Mathf.Clamp01((t.stood - shakeStart) / Mathf.Max(0.01f, shakeTime));
                    var jitter = new Vector3(UnityEngine.Random.Range(-1f, 1f), 0f, UnityEngine.Random.Range(-1f, 1f)) * shakeAmount * (0.4f + k);
                    t.transform.localPosition = t.basePosition + t.transform.parent.InverseTransformVector(jitter);
                }
                else t.transform.localPosition = t.basePosition;

                // 깨짐 요청은 서 있는 본인 PC만 보낸다
                if (mineOn && !t.requested && t.myStood >= delay)
                {
                    Break(i);
                    // 서 있던 칸이 깨지면 구멍 쪽으로 빠진다 (옆 칸 가장자리에 걸려 서 있지 않게). 안전 칸이라 가장자리 붙잡기는 허용
                    for (int k = 0; k < localCount; k++)
                        if (localTiles[k].Contains(i) && locals[k] != null) DropThrough(locals[k], i, false);
                }
            }

            for (int k = 0; k < localCount; k++) CheckFall(locals[k]);
            for (int k = 0; k < MaxLocals; k++) locals[k] = null;
        }

        // 밟은 칸들을 result에 담는다.
        // - 발 중심이 어느 칸 안에 있으면 그 칸 하나만 (안전 칸 가장자리에 서도 옆 가짜 칸이 깨지지 않게)
        // - 발 중심이 칸 사이 틈 위에 있으면(이음새에 걸쳐 섬) 발 둘레(반지름 radius)가 닿는 칸 모두.
        //   틈(0.2m)이 몸 폭(0.8m)보다 좁아 이음새에 서면 양쪽 칸이 몸을 받친다. 중심 한 점으로만 보면
        //   아무 칸도 안 밟은 것이 되어 가짜 칸을 피해 건너졌다 (2026-12-04 버그)
        static GlassBridge[] bridges = new GlassBridge[0];
        readonly List<int> soundTiles = new List<int>();

        /// <summary>발밑이 유리 칸인가 (착지 소리를 유리용으로 바꿀 때)</summary>
        public static bool IsOnGlass(Vector3 feet)
        {
            if (bridges.Length == 0 || bridges[0] == null) bridges = FindObjectsByType<GlassBridge>(FindObjectsSortMode.None);
            foreach (var b in bridges)
            {
                if (b == null || b.tiles == null) continue;
                b.TilesUnder(feet, 0.3f, true, b.soundTiles);
                if (b.soundTiles.Count > 0) return true;
            }
            return false;
        }

        void TilesUnder(Vector3 feet, float radius, bool checkHeight, List<int> result)
        {
            result.Clear();
            if (checkHeight && Mathf.Abs(feet.y - tileTop) > 0.45f) return;
            for (int i = 0; i < TileCount; i++)
            {
                var t = tiles[i];
                if (t == null || t.colliders.Length == 0 || !t.colliders[0].enabled) continue;
                var b = t.colliders[0].bounds;
                if (feet.x >= b.min.x && feet.x <= b.max.x && feet.z >= b.min.z && feet.z <= b.max.z) { result.Add(i); return; }
            }
            TilesTouching(feet, radius, result);
        }

        // 발 둘레(반지름 radius의 원)가 윗면 범위와 겹치는 칸 모두 (높이는 보지 않음)
        void TilesTouching(Vector3 feet, float radius, List<int> result)
        {
            result.Clear();
            float r2 = radius * radius;
            for (int i = 0; i < TileCount; i++)
            {
                var t = tiles[i];
                if (t == null || t.colliders.Length == 0 || !t.colliders[0].enabled) continue;
                var b = t.colliders[0].bounds;
                float dx = feet.x - Mathf.Clamp(feet.x, b.min.x, b.max.x);
                float dz = feet.z - Mathf.Clamp(feet.z, b.min.z, b.max.z);
                if (dx * dx + dz * dz <= r2) result.Add(i);
            }
        }

        static float BodyRadius(PlayerController p)
        {
            var cc = p.GetComponent<CharacterController>();
            return cc != null ? cc.radius * Mathf.Max(p.transform.lossyScale.x, p.transform.lossyScale.z) : DefaultBodyRadius;
        }

        // 서 있던 칸이 깨진 내 몸을 확실히 떨어뜨린다.
        // 깨진 칸 가운데 쪽으로 옆으로 밀어 걸친 옆 칸 모서리에서 미끄러져 빠지게 하고,
        // 몸이 빠질 때까지만 그 옆 칸과의 충돌을 끈다 (모서리에 다시 걸리지 않게).
        // fake: 가짜 칸이면 가장자리 붙잡기도 막는다 (사용자 결정 2026-12-04: 가짜 칸 낙하는 못 잡음)
        void DropThrough(PlayerController p, int brokenIndex, bool fake)
        {
            if (fake) p.BlockLedgeGrab(fallWatchSeconds + 1f);
            skipDetectUntil[p] = Time.time + SkipDetectSeconds;
            var pos = p.transform.position;
            var center = tiles[brokenIndex].transform.position;
            var side = new Vector3(center.x - pos.x, 0f, center.z - pos.z);
            side = side.sqrMagnitude > 0.0025f ? side.normalized * fakeSlideSpeed : Vector3.zero;
            p.Launch(side + Vector3.down * fakeDropSpeed);
            var body = p.GetComponent<CharacterController>();
            if (body == null) return;
            // 몸이 실제로 닿은 옆 칸만 (깨진 칸은 이미 충돌이 꺼져 있다)
            TilesTouching(pos, BodyRadius(p) + 0.05f, dropTiles);
            float until = Time.time + 0.6f;
            foreach (int j in dropTiles)
                foreach (var c in tiles[j].colliders)
                {
                    if (c == null) continue;
                    Physics.IgnoreCollision(body, c, true);
                    ignored.Add(new IgnoredPair { player = p, body = body, tile = c, until = until });
                }
        }

        // player가 null이면 전부 되돌린다
        void RestoreCollisions(PlayerController player)
        {
            for (int i = ignored.Count - 1; i >= 0; i--)
            {
                var pair = ignored[i];
                if (player != null && pair.player != player) continue;
                if (pair.body != null && pair.tile != null) Physics.IgnoreCollision(pair.body, pair.tile, false);
                ignored.RemoveAt(i);
            }
        }

        // 끈 충돌을 되돌린다: 몸이 칸 아래로 빠졌거나(칸 바닥보다 아래), 잠깐(0.6초)이 지났거나, 몸이 사라졌거나 다리 구역 밖이면
        void ReleaseLeftBodies()
        {
            for (int i = ignored.Count - 1; i >= 0; i--)
            {
                var p = ignored[i].player;
                bool keep = p != null && InZoneXZ(p.transform.position)
                    && Time.time < ignored[i].until && p.transform.position.y > tileTop - 0.6f;
                if (keep) continue;
                if (ignored[i].body != null && ignored[i].tile != null) Physics.IgnoreCollision(ignored[i].body, ignored[i].tile, false);
                ignored.RemoveAt(i);
            }
        }

        void Break(int index)
        {
            var t = tiles[index];
            t.requested = true;
            var n = Net;
            if (n != null) { n.RequestBreak(index, n.Round); return; }
            if (GameServices.IsOnline) return;
            localBroken |= 1 << index;
            Apply();
        }

        // 가짜 칸: 내 화면에서 바로 깨고(충돌 끔·파편), 공유 상태에 알린다
        void BreakNow(int index)
        {
            var t = tiles[index];
            t.predicted = true;
            SetBrokenVisual(t, true, true);
            Break(index);
        }

        // 떨어지면 바로 돌려보내지 않고, 카메라를 그 자리에 세워 떨어지는 모습을 잠깐 보여 준 뒤 어둡게 하고 돌려보낸다
        void CheckFall(PlayerController local)
        {
            // 칸 가장자리에 매달린 동안은 추락이 아니다 (상대가 끌어올려 줄 수 있다. 끌어올려진 칸이 가짜면 그때 깨진다)
            if (Time.time < graceUntil || IsWatching(local) || local.IsHanging) return;
            var pos = local.transform.position;
            if (pos.y >= fallHeight || !InZoneXZ(pos)) return;
            if (fallWatchSeconds <= 0f) { FinishFall(local, Round); return; }
            var w = new FallWatch { player = local, endsAt = Time.time + fallWatchSeconds, round = Round };
            // 추락 보기 동안 일반 높이 사망(가루 연출)이 먼저 나지 않게 한다
            var respawn = local.GetComponent<PlayerRespawn>();
            if (respawn != null) respawn.SuppressHeightKill(fallWatchSeconds + 0.5f);
            HoldCamera(w);
            watches.Add(w);
        }

        bool IsWatching(PlayerController p)
        {
            foreach (var w in watches) if (w.player == p) return true;
            return false;
        }

        void UpdateWatches()
        {
            for (int i = watches.Count - 1; i >= 0; i--)
            {
                var w = watches[i];
                if (w.player == null) { ReleaseCamera(w); watches.RemoveAt(i); continue; }
                if (!w.fading && Time.time >= w.endsAt - fallFadeSeconds)
                {
                    w.fading = true;
                    ScreenFade.FadeOut(Mathf.Max(0.01f, fallFadeSeconds), false);
                }
                if (Time.time < w.endsAt) continue;
                watches.RemoveAt(i);
                ReleaseCamera(w);
                if (!w.player.IsDead) FinishFall(w.player, w.round);
                else ScreenFade.FadeIn(0.3f);
            }
        }

        // 카메라가 따라가는 지점을 그 자리에 세운 빈 오브젝트로 바꾸고, 바라보는 대상(캐릭터)은 그대로 둔다
        void HoldCamera(FallWatch w)
        {
            var cam = w.player.GetComponentInChildren<CinemachineCamera>(true);
            if (cam == null || cam.Target.TrackingTarget == null) return;
            var follow = cam.Target.TrackingTarget;
            w.cam = cam;
            w.prevTarget = follow;
            w.hold = new GameObject("Z1_FallCameraHold");
            // 이미 조금 떨어진 뒤라, 서 있을 때의 높이(유리 윗면 + 캐릭터 기준 높이)로 올려 세운다 → 유리 위에서 내려다본다
            var holdPos = follow.position;
            holdPos.y = Mathf.Max(holdPos.y, tileTop + (follow.position.y - w.player.transform.position.y));
            w.hold.transform.SetPositionAndRotation(holdPos, follow.rotation);
            if (!cam.Target.CustomLookAtTarget)
            {
                var target = cam.Target;
                target.CustomLookAtTarget = true;
                target.LookAtTarget = follow;
                cam.Target = target;
            }
            var t2 = cam.Target;
            t2.TrackingTarget = w.hold.transform;
            cam.Target = t2;
            // 장애물 회피가 켜져 있으면 유리 칸에 가려진 캐릭터를 보려고 카메라를 아래로 끌어내린다 → 보는 동안 끈다
            w.deoccluder = cam.GetComponent<CinemachineDeoccluder>();
            if (w.deoccluder != null && w.deoccluder.enabled) w.deoccluder.enabled = false;
            else w.deoccluder = null;
            // 회피를 끄면 카메라가 원래 거리로 물러나 벽에 박힐 수 있다 → 지금 실제 거리(회피가 당겨 둔 거리)로 궤도 반지름을 줄여 둔다
            w.orbit = cam.GetComponent<CinemachineOrbitalFollow>();
            var main = Camera.main;
            if (w.orbit != null && main != null)
            {
                w.prevRadius = w.orbit.Radius;
                w.orbit.Radius = Mathf.Clamp(Vector3.Distance(main.transform.position, holdPos), 1f, w.orbit.Radius);
            }
            else w.orbit = null;
        }

        void ReleaseCamera(FallWatch w)
        {
            if (w.cam != null && w.prevTarget != null)
            {
                var t = w.cam.Target;
                t.TrackingTarget = w.prevTarget;
                w.cam.Target = t;
                w.cam.PreviousStateIsValid = false; // 순간이동 뒤 카메라가 먼 길을 미끄러져 오지 않게
            }
            if (w.deoccluder != null) w.deoccluder.enabled = true;
            w.deoccluder = null;
            if (w.orbit != null) w.orbit.Radius = w.prevRadius;
            w.orbit = null;
            if (w.hold != null) Destroy(w.hold);
            w.cam = null;
            w.hold = null;
        }

        // fallRound: 떨어진 순간의 라운드. 그사이 상대가 떨어져 라운드가 이미 바뀌었으면 실패를 또 보내지 않고 나만 돌아간다
        void FinishFall(PlayerController local, int fallRound)
        {
            graceUntil = Time.time + 1f;
            var n = Net;
            if (Round == fallRound)
            {
                if (n != null) n.RequestFail(fallRound);
                else if (!GameServices.IsOnline) { NewLocalRound(); Apply(); }
            }
            // 떨어진 본인은 여기서 돌아간다 (상대는 Failed를 받고 돌아간다)
            Teleport(local);
            // 오프라인에서 로컬 몸이 둘이면(한 에디터 2인 테스트) 다른 몸도 Failed를 받은 것처럼 돌려보낸다
            if (!GameServices.IsOnline)
                foreach (var p in PlayerController.All)
                {
                    if (p == null || p == local || !p.IsLocal || p.IsDead || p.IsSeated || !zone.Contains(p.transform.position)) continue;
                    Teleport(p);
                }
        }

        bool InZoneXZ(Vector3 p) => p.x >= zone.min.x && p.x <= zone.max.x && p.z >= zone.min.z && p.z <= zone.max.z;

        void SendLocalPlayerBack()
        {
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal || p.IsDead || p.IsSeated) continue;
                if (Time.time < graceUntil) return; // 방금 내가 떨어져 이미 돌아갔다
                if (!zone.Contains(p.transform.position)) return; // 다리 구역 밖(이미 Z2로 감)은 그대로
                graceUntil = Time.time + 1f;
                Teleport(p);
            }
        }

        void Teleport(PlayerController p)
        {
            RestoreCollisions(p);
            skipDetectUntil.Remove(p);
            if (startPoint == null) return;
            float side = p.Role == PlayerRole.B_Blue ? 1f : -1f;
            var pos = startPoint.position + startPoint.right * side * startSpread;
            p.Teleport(pos, startPoint.rotation);
            ScreenFade.Set(1f);
            ScreenFade.FadeIn(0.6f);
        }

        // ---- 깨진 유리 파편 (표시만, 충돌 없음) ----
        void SpawnShards(Tile t)
        {
            // 조각은 공용 유리 재질·같은 유리 모양(판)으로: 깨진 칸 색이 상대에게 새지 않게, 원래 판이 쪼개진 것처럼
            var mat = t.baseMaterial != null ? t.baseMaterial
                : (t.renderers.Length > 0 && t.renderers[0] != null ? t.renderers[0].sharedMaterial : null);
            var center = t.transform.position;
            for (int i = 0; i < 6; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                var col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);
                if (t.mesh != null) go.GetComponent<MeshFilter>().sharedMesh = t.mesh;
                go.name = "GlassShard";
                go.transform.SetParent(transform, true);
                go.transform.position = center + new Vector3(UnityEngine.Random.Range(-1.2f, 1.2f), 0f, UnityEngine.Random.Range(-1.2f, 1.2f));
                go.transform.rotation = UnityEngine.Random.rotation;
                go.transform.localScale = new Vector3(UnityEngine.Random.Range(0.4f, 0.9f), 0.08f, UnityEngine.Random.Range(0.4f, 0.9f));
                if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
                shards.Add(new Shard
                {
                    t = go.transform,
                    v = new Vector3(UnityEngine.Random.Range(-1f, 1f), UnityEngine.Random.Range(0f, 1.5f), UnityEngine.Random.Range(-1f, 1f)),
                    spin = UnityEngine.Random.insideUnitSphere * 360f,
                    life = 2f,
                });
            }
        }

        void UpdateShards()
        {
            for (int i = shards.Count - 1; i >= 0; i--)
            {
                var s = shards[i];
                s.life -= Time.deltaTime;
                if (s.t == null || s.life <= 0f)
                {
                    if (s.t != null) Destroy(s.t.gameObject);
                    shards.RemoveAt(i);
                    continue;
                }
                s.v += Physics.gravity * Time.deltaTime;
                s.t.position += s.v * Time.deltaTime;
                s.t.Rotate(s.spin * Time.deltaTime, Space.Self);
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public string DebugLayout()
        {
            var s = $"round={Round} broken={Convert.ToString(Broken, 2)}\n";
            for (int r = Rows - 1; r >= 0; r--)
            {
                for (int c = 0; c < Cols; c++) s += "·RB?"[KindOf(r * Cols + c)];
                s += "\n";
            }
            return s;
        }
#endif
    }
}
