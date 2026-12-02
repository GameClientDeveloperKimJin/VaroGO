using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // 2인 협동 순차 낙석 버티기 + 옆에서 밀어 떨어뜨리기. 돌은 한 번에 1개만.
    //   예고(산에서 자갈·먼지, 윗 지점 그림자·경로 표시, 구르는 소리) → 산에서 윗 지점으로 쿵 → 길을 따라 굴러 내려옴
    //   → 길 끝을 넘어 출발 섬 앞 틈으로 굴러떨어져 물로 (또는 옆으로 밀려 물로 / 가드 브레이크로 부서짐) → Next Spawn Delay 뒤 다음 돌.
    // 버티기: 돌이 다가올 때 E를 누르고 있으면(이동 불가) 돌이 닿는 순간 붙잡는다. 완전히 멈추지 않고 점점 사람을 밀고 내려간다. 최대 4초 게이지.
    //   E를 떼거나 Space = 옆으로 비키며 놓기 → 돌은 흘러 지나감. 게이지가 다 닳으면 가드 브레이크(돌 판정 우선: 돌은 그대로 다시 굴러가고 버티던 사람은 돌에 밀려 내려감).
    // 핵심 협동: 한 사람이 버티는 동안 파트너가 회피 지점으로 가서, 돌이 옆을 지날 때 E = 돌 옆을 밀어 반대쪽 물로 떨어뜨림.
    // 막지 않고 맞으면 돌 앞에 붙어 조작과 상관없이 밀려 내려가다 넘어짐. 길 밖으로 떨어지면 마지막 회피 지점에서 다시.
    // 동기화: 돌 번호·단계·단계 시작 시각·시작 위치·버티는 사람 (IRockfallState). 위치는 각 PC가 계산.
    // 애니메이션 (없으면 건너뜀): Bool RockBlock(버티기 자세), Trigger RockBlockHit(붙잡는 순간), Bool RockPushed(밀림)
    public class RockfallZone : MonoBehaviour
    {
        [SerializeField] RockfallConfig config;

        [Header("경로")]
        [Tooltip("윗 지점: 돌이 처음 떨어지는 경사로 윗면 끝")]
        [SerializeField] Transform top;
        [Tooltip("아랫 지점: 경사로 윗면 아래 끝")]
        [SerializeField] Transform bottom;
        [Tooltip("산: 돌이 떨어져 나오는 자리 (윗 지점 뒤 동굴·산비탈)")]
        [SerializeField] Transform source;
        [Tooltip("경사로 폭 (m)")]
        [SerializeField, Min(1f)] float pathWidth = 5.4f;

        [Header("회피 지점")]
        [Tooltip("경사로 옆 피할 자리들 (안에 서 있으면 안 맞음, 들르면 다시 시작 자리로 기억). 순서 상관없음")]
        [SerializeField] Transform[] alcoves;
        [SerializeField, Min(0.3f)] float alcoveRadius = 1.3f;

        [Header("모양 · 연출 (비우면 임시)")]
        [SerializeField] GameObject rockPrefab;
        [SerializeField] Material rockMaterial;
        [SerializeField] Material shadowMaterial;
        [Tooltip("예고 자갈·먼지 / 돌 떨어짐·부서짐 / 붙잡을 때 흙먼지 / 물보라 (선택)")]
        [SerializeField] GameObject dustVfx, debrisVfx, deflectVfx, splashVfx;
        [Tooltip("구르는 소리 / 쿵 / 붙잡는 충돌음 / 물에 빠짐 (선택, 비우면 임시음)")]
        [SerializeField] AudioClip rumbleClip, impactClip, deflectClip, splashClip;
        [Tooltip("붙잡는 순간 카메라 흔들림 (선택). 카메라에 CinemachineImpulseListener가 있어야 보인다")]
        [SerializeField] Unity.Cinemachine.CinemachineImpulseSource catchImpulse;

        [Header("상호작용 표시")]
        [Tooltip("돌이 다가올 때 안내 문구")]
        [SerializeField] string braceLabel = "버티기 (E 홀드)";
        [Tooltip("회피 지점에서 돌이 옆에 왔을 때 안내 문구")]
        [SerializeField] string shoveLabel = "밀어 떨어뜨리기 (E)";

        // =====================================================================
        // UI용
        // =====================================================================
        static readonly List<RockfallZone> all = new List<RockfallZone>();
        public static IReadOnlyList<RockfallZone> All => all;
        public static bool HasUi { get; set; }
        public bool Active => S != null && S.Phase != RockPhase.Idle;
        public RockPhase CurrentPhase => S != null ? S.Phase : RockPhase.Idle;
        public int AlcoveCount => order.Length;
        public Vector3 AlcovePosition(int i) => i >= 0 && i < order.Length ? alcoves[order[i]].position : transform.position;
        public int LocalAlcove { get { foreach (var p in PlayerController.All) if (p != null && p.IsLocal) return AlcoveOf(p); return -1; } }
        /// <summary>내가 버티기 자세(대기·붙잡는 중)인지</summary>
        public bool LocalBlocking { get { foreach (var kv in guards) if (kv.Key != null && kv.Key.IsLocal) return true; return false; } }
        /// <summary>내가 돌을 붙잡고 버티는 중인지 (게이지 소모 중)</summary>
        public bool LocalHolding { get { foreach (var p in PlayerController.All) if (p != null && p.IsLocal && S != null && S.Phase == RockPhase.Held && S.Holder == RoleOf(p)) return true; return false; } }
        /// <summary>남은 버티기 게이지 (1→0). 버티는 사람이 없으면 1</summary>
        public float HoldGauge01 => S != null && S.Phase == RockPhase.Held ? Mathf.Clamp01(1f - (float)(Now - S.PhaseStart) / Mathf.Max(0.1f, Cfg.maxHoldDuration)) : 1f;
        public float LocalBlockRemaining01 => LocalHolding ? HoldGauge01 : (LocalBlocking ? 1f : 0f);
        /// <summary>게이지가 경고 비율 아래 (돌이 크게 떨리는 중)</summary>
        public bool HoldWarning => S != null && S.Phase == RockPhase.Held && HoldGauge01 <= Cfg.holdWarnRatio;
        /// <summary>그 역할이 지금 돌을 버티는 중</summary>
        public bool IsBracing(PlayerRole role) => S != null && S.Phase == RockPhase.Held && S.Holder == role;
        /// <summary>돌이 내 앞으로 다가와 '버티기' 안내가 떠 있음</summary>
        public bool LocalBraceAvailable { get { foreach (var kv in approaching) if (kv.Key != null && kv.Key.IsLocal && kv.Value) return true; return false; } }
        /// <summary>돌이 내 옆에 와서 '밀어 떨어뜨리기 (E)' 안내가 떠 있음</summary>
        public bool LocalShoveAvailable { get { foreach (var kv in shoveReady) if (kv.Key != null && kv.Key.IsLocal && kv.Value) return true; return false; } }
        /// <summary>돌이 옆으로 밀려 물로 떨어지는 중</summary>
        public bool PushedOff => S != null && (S.Phase == RockPhase.PushedRight || S.Phase == RockPhase.PushedLeft);
        public bool NextTelegraph(out Vector3 at, out float timeToImpact)
        {
            at = Vector3.zero; timeToImpact = 0f;
            if (S == null || S.Phase != RockPhase.Telegraph) return false;
            at = TopImpact;
            timeToImpact = Mathf.Max(0f, Cfg.telegraphDuration - (float)(Now - S.PhaseStart)) + FallDuration;
            return true;
        }
        public event Action<PlayerController> PlayerHit;
        public event Action<PlayerController> GuardBroken;
        /// <summary>돌이 옆으로 밀려 떨어지기 시작 (모든 PC). 인자 = 민 사람 역할</summary>
        public event Action<PlayerRole> RockShoved;

        // =====================================================================
        // 상태
        // =====================================================================
        static RockfallConfig defaultConfig;
        RockfallConfig Cfg
        {
            get
            {
                if (config != null) return config;
                if (defaultConfig == null) defaultConfig = ScriptableObject.CreateInstance<RockfallConfig>();
                return defaultConfig;
            }
        }

        IRockfallState net;
        bool netResolved;
        readonly LocalRockfallState local = new LocalRockfallState();
        IRockfallState S
        {
            get
            {
                if (!GameServices.IsOnline) return local;
                if (!netResolved) { netResolved = true; net = GetComponent<IRockfallState>(); }
                return net != null && net.Ready ? net : null;
            }
        }

        static double Now => SwitchStates.Now;

        // 경로 (윗 지점 s=0 → 아랫 지점 s=L)
        Vector3 TopPos => top != null ? top.position : transform.position;
        Vector3 BottomPos => bottom != null ? bottom.position : transform.position + transform.forward * 30f;
        float L => Vector3.Distance(TopPos, BottomPos);
        Vector3 Down => (BottomPos - TopPos).normalized;
        Vector3 Side { get { var r = Vector3.Cross(Vector3.up, Down); return r.sqrMagnitude > 1e-6f ? r.normalized : Vector3.right; } }
        Vector3 DownFlat { get { var d = Down; d.y = 0f; return d.sqrMagnitude > 1e-6f ? d.normalized : transform.forward; } }
        Vector3 LanePoint(float s) => TopPos + Down * s + Vector3.up * Cfg.rockRadius;
        float SOf(Vector3 world) => Vector3.Dot(world - TopPos, Down);
        float LatOf(Vector3 world) => Vector3.Dot(world - TopPos, Side);
        float SurfaceY(float s) => Mathf.Lerp(TopPos.y, BottomPos.y, Mathf.Clamp01(s / Mathf.Max(0.01f, L)));
        const float LandS = 1.5f;
        Vector3 TopImpact => LanePoint(LandS);
        Vector3 SourcePos => source != null ? source.position : TopPos + Vector3.up * 20f - Side * 15f;
        float FallDuration => Vector3.Distance(SourcePos, TopImpact) / Mathf.Max(1f, Cfg.fallSpeed);
        float DropS => L; // 길 끝까지 굴러간 뒤 앞의 틈으로 떨어짐
        // 버티는 동안 점점 밀고 내려감. 버티는 사람이 길 끝 밖으로 밀려나지 않게 한도
        float HeldCap => L - Cfg.rockRadius - 1.2f;
        float HeldS(float s0, float t)
        {
            t = Mathf.Max(0f, t);
            return Mathf.Min(Mathf.Max(s0, HeldCap), s0 + Cfg.holdCreepSpeed * t + 0.5f * Cfg.holdCreepAccel * t * t);
        }

        int[] order = new int[0];

        // 내 캐릭터 상태
        sealed class Guard { public float since, lat; public bool holding; public Transform carrier; }
        readonly Dictionary<PlayerController, Guard> guards = new Dictionary<PlayerController, Guard>();
        readonly Dictionary<PlayerController, bool> approaching = new Dictionary<PlayerController, bool>();
        readonly Dictionary<PlayerController, bool> shoveReady = new Dictionary<PlayerController, bool>();
        readonly Dictionary<PlayerController, bool> prevInteract = new Dictionary<PlayerController, bool>();
        float shoveSentUntil = -1f;
        readonly Dictionary<PlayerController, float> hitUntil = new Dictionary<PlayerController, float>();
        readonly Dictionary<PlayerController, float> stunUntil = new Dictionary<PlayerController, float>();
        readonly Dictionary<PlayerController, Animator> animators = new Dictionary<PlayerController, Animator>();
        readonly Dictionary<PlayerController, bool> animBlock = new Dictionary<PlayerController, bool>();
        sealed class Push { public int seq; public float until, lat; public Transform carrier; }
        readonly Dictionary<PlayerController, Push> pushes = new Dictionary<PlayerController, Push>();
        float lastSeenPlayers;
        float hitStopUntil = -1f;
        GUIStyle style;

        static readonly int RockBlockHash = Animator.StringToHash("RockBlock");
        static readonly int RockBlockHitHash = Animator.StringToHash("RockBlockHit");
        static readonly int RockPushedHash = Animator.StringToHash("RockPushed");
        static readonly int RockShoveHash = Animator.StringToHash("RockShove");

        // 그리기
        Transform rockView, shadowView;
        int seenSeq = -1;
        RockPhase seenPhase = RockPhase.Idle;
        Vector3 lastRockPos;

        void Awake() => SortAlcoves();
        void OnEnable() => all.Add(this);

        void OnDisable()
        {
            all.Remove(this);
            var list = new List<PlayerController>(guards.Keys);
            foreach (var p in list) EndGuard(p, false, false);
            list = new List<PlayerController>(pushes.Keys);
            foreach (var p in list) EndPush(p, false);
            foreach (var kv in stunUntil) if (kv.Key != null) kv.Key.InputLocked = false;
            stunUntil.Clear();
        }

        void SortAlcoves()
        {
            int n = alcoves != null ? alcoves.Length : 0;
            var idx = new List<int>();
            for (int i = 0; i < n; i++) if (alcoves[i] != null) idx.Add(i);
            idx.Sort((a, b) => SOf(alcoves[b].position).CompareTo(SOf(alcoves[a].position))); // 아래 먼저
            order = idx.ToArray();
        }

        // =====================================================================
        // 돌 위치 (모든 PC 같은 계산)
        // =====================================================================
        bool RockNow(double now, out Vector3 pos, out float s, out RockPhase ph)
        {
            pos = Vector3.zero; s = 0f;
            var st = S;
            ph = st != null ? st.Phase : RockPhase.Idle;
            if (st == null) return false;
            float t = (float)(now - st.PhaseStart);
            switch (ph)
            {
                case RockPhase.Falling:
                {
                    float u = Mathf.Clamp01(t / Mathf.Max(0.01f, FallDuration));
                    pos = Vector3.Lerp(SourcePos, TopImpact, u) + Vector3.up * (Cfg.fallArc * 4f * u * (1f - u));
                    s = LandS;
                    return true;
                }
                case RockPhase.Moving:
                    s = Mathf.Min(DropS, st.PhaseS + Cfg.rockMoveSpeed * Mathf.Max(0f, t));
                    pos = LanePoint(s);
                    return true;
                case RockPhase.Held:
                {
                    s = HeldS(st.PhaseS, t);
                    pos = LanePoint(s);
                    // 버티는 중 미세하게 떨림, 게이지가 경고 아래면 크게
                    float amp = HoldWarning ? 0.12f : 0.03f;
                    pos += Side * (Mathf.Sin(Time.time * 37f) * amp) + Vector3.up * (Mathf.Sin(Time.time * 29f) * amp * 0.5f);
                    return true;
                }
                case RockPhase.Dropping:
                {
                    // 길 끝을 넘어 같은 방향으로 굴러 나가며 틈으로 떨어짐. 앞으로는 틈 폭 안에서 서서히 멈추고(섬에 안 걸림) 아래로는 중력
                    t = Mathf.Max(0f, t);
                    var edge = LanePoint(st.PhaseS);
                    float reach = Mathf.Max(0.1f, Cfg.endDropForward);
                    float fwd = reach * (1f - Mathf.Exp(-Cfg.rockMoveSpeed * t / reach));
                    pos = edge + DownFlat * fwd + Vector3.down * (4.9f * t * t);
                    s = st.PhaseS + fwd;
                    return pos.y > Cfg.waterY;
                }
                case RockPhase.PushedRight:
                case RockPhase.PushedLeft:
                {
                    // 옆으로 밀려 길 가장자리를 넘으면 물로 떨어짐. 내려가던 방향으로도 조금 계속 나감
                    t = Mathf.Max(0f, t);
                    float sign = ph == RockPhase.PushedRight ? 1f : -1f;
                    float v = Mathf.Max(0.5f, Cfg.pushOffSpeed);
                    float tf = Mathf.Max(0f, t - pathWidth * 0.5f / v);
                    pos = LanePoint(st.PhaseS) + Side * (sign * v * t) + Down * (Cfg.pushOffForward * t) + Vector3.down * (4.9f * tf * tf);
                    s = st.PhaseS + Cfg.pushOffForward * t;
                    return pos.y > Cfg.waterY;
                }
                default:
                    return false;
            }
        }

        // =====================================================================
        // 매 프레임
        // =====================================================================
        void Update()
        {
            var s = S;
            if (s == null) return;
            double now = Now;
            if (order.Length != (alcoves != null ? alcoves.Length : 0)) SortAlcoves();
            if (s.HasAuthority) UpdateAuthority(s, now);
            UpdateLocalPlayers(s, now);
            UpdateAnimators(s);
            UpdateRockView(s, now);
        }

        // ---------- 권한 PC: 돌 1개의 흐름 ----------
        void UpdateAuthority(IRockfallState s, double now)
        {
            var c = Cfg;
            bool anyone = false;
            foreach (var p in PlayerController.All)
            {
                if (p == null || (GameServices.IsOnline && p.Role == PlayerRole.None)) continue;
                if (NearPath(p.transform.position, c.activateMargin)) { anyone = true; break; }
            }
            if (anyone) lastSeenPlayers = Time.time;

            // 요청 처리 (붙잡기 / 놓기 / 가드 브레이크 / 옆에서 밀기). 동시에 오면 먼저 도착한 사람만
            while (s.TakeRequest(out var role, out int seq, out int kind))
            {
                if (seq != s.Seq) continue;
                RockNow(now, out _, out float rs, out _);
                if (kind == 1 && s.Phase == RockPhase.Moving && s.Holder == PlayerRole.None)
                    s.SetRock(s.Seq, RockPhase.Held, now, rs, role);                 // 붙잡음 (점점 밀고 내려감)
                else if (kind == 2 && s.Phase == RockPhase.Held && s.Holder == role)
                    s.SetRock(s.Seq, RockPhase.Moving, now, rs, PlayerRole.None);    // 흘려보냄
                else if (kind == 3 && s.Phase == RockPhase.Held && s.Holder == role)
                    s.SetRock(s.Seq, RockPhase.Moving, now, rs, PlayerRole.None);    // 가드 브레이크: 돌이 이긴다 — 그대로 다시 굴러가며 사람을 밀어냄
                else if ((kind == 4 || kind == 5) && s.Phase == RockPhase.Held && s.Holder != PlayerRole.None && s.Holder != role)
                    s.SetRock(s.Seq, kind == 4 ? RockPhase.PushedRight : RockPhase.PushedLeft, now, rs, role); // 옆으로 밀려 물로
            }

            float t = (float)(now - s.PhaseStart);
            switch (s.Phase)
            {
                case RockPhase.Idle:
                    if (anyone) s.SetRock(s.Seq + 1, RockPhase.Telegraph, now + 0.5, 0f, PlayerRole.None);
                    return;
                case RockPhase.Wait:
                    if (t >= c.nextSpawnDelay) s.SetRock(s.Seq + 1, RockPhase.Telegraph, now, 0f, PlayerRole.None);
                    break;
                case RockPhase.Telegraph:
                    if (t >= c.telegraphDuration) s.SetRock(s.Seq, RockPhase.Falling, now, LandS, PlayerRole.None);
                    break;
                case RockPhase.Falling:
                    if (t >= FallDuration) s.SetRock(s.Seq, RockPhase.Moving, now, LandS, PlayerRole.None);
                    break;
                case RockPhase.Moving:
                    if (s.PhaseS + c.rockMoveSpeed * t >= DropS) s.SetRock(s.Seq, RockPhase.Dropping, now, DropS, PlayerRole.None);
                    break;
                case RockPhase.Held:
                    // 버티던 PC가 끊겨 놓기를 못 보내도 한계 시간이 지나면 다시 굴러간다
                    if (t > c.maxHoldDuration + 0.5f) { RockNow(now, out _, out float hs, out _); s.SetRock(s.Seq, RockPhase.Moving, now, hs, PlayerRole.None); }
                    break;
                case RockPhase.Dropping:
                case RockPhase.PushedRight:
                case RockPhase.PushedLeft:
                    if (t > 6f || !RockNow(now, out _, out _, out _)) s.SetRock(s.Seq, RockPhase.Wait, now, 0f, PlayerRole.None);
                    break;
                case RockPhase.Shattered:
                    if (t > 0.3f) s.SetRock(s.Seq, RockPhase.Wait, now, 0f, PlayerRole.None);
                    break;
            }
            // 아무도 없으면 멈춤 (돌 처리가 끝난 대기·예고 중에만)
            if (!anyone && Time.time - lastSeenPlayers > c.idleTimeout && (s.Phase == RockPhase.Wait || s.Phase == RockPhase.Telegraph))
                s.SetRock(s.Seq, RockPhase.Idle, now, 0f, PlayerRole.None);
        }

        bool NearPath(Vector3 world, float margin)
        {
            float s = SOf(world);
            if (s < -margin || s > L + margin) return false;
            if (Mathf.Abs(LatOf(world)) > pathWidth * 0.5f + margin) return false;
            return Mathf.Abs(world.y - SurfaceY(s)) < margin + 4f;
        }

        // ---------- 플레이어 ----------
        static PlayerRole RoleOf(PlayerController p)
        {
            var r = p.Role;
            if (r == PlayerRole.None && !GameServices.IsOnline) r = PlayerRole.A_Red;
            return r;
        }

        int AlcoveOf(PlayerController p)
        {
            var pos = p.transform.position;
            for (int i = 0; i < order.Length; i++)
            {
                var d = pos - alcoves[order[i]].position;
                if (Mathf.Abs(d.y) > 1.8f) continue;
                d.y = 0f;
                if (d.magnitude <= alcoveRadius) return i;
            }
            return -1;
        }

        // 굴러오는 돌 겉면과 내 몸 사이 거리 (같은 줄일 때). 아니면 큰 값
        float GapToRock(PlayerController p, float rockS)
        {
            var pos = p.transform.position;
            float ps = SOf(pos);
            if (Mathf.Abs(LatOf(pos)) > Cfg.rockRadius + Cfg.impactRadius) return float.MaxValue;
            if (Mathf.Abs(pos.y - SurfaceY(ps)) > 3f) return float.MaxValue;
            return ps - rockS - Cfg.rockRadius;
        }

        // 막지 않은 사람이 돌에 맞았는가.
        // 굴러가는 중에는 돌이 길 폭 전체 + 길 밖 edgeHitMargin까지 막는다고 본다:
        // 길 밖 허공으로 점프해 돌을 흘려보낸 뒤 길로 돌아오는 회피를 막기 위해 (돌 판정 우선)
        bool RockHits(PlayerController p, Vector3 pos, Vector3 rockPos, float rockS, RockPhase ph)
        {
            var c = Cfg;
            if (ph != RockPhase.Moving)
                return Vector3.Distance(rockPos, pos + Vector3.up * 0.9f) <= c.rockRadius + c.impactRadius;
            float ps = SOf(pos);
            if (Mathf.Abs(ps - rockS) > c.rockRadius + c.impactRadius) return false;
            if (Mathf.Abs(LatOf(pos)) > pathWidth * 0.5f + Mathf.Max(0f, c.edgeHitMargin)) return false;
            float h = pos.y - SurfaceY(ps);
            return h > -2.5f && h < c.rockRadius * 2f + 0.5f;
        }

        // 돌 옆에 나란히 서 있어 밀 수 있는지 (앞·뒤가 아니라 옆). sign = 미는 방향 (+1 = +Side 쪽)
        bool CanShove(PlayerController p, Vector3 rockPos, float rockS, out int sign)
        {
            var c = Cfg;
            var pos = p.transform.position;
            float dlat = LatOf(pos) - LatOf(rockPos);
            sign = dlat >= 0f ? -1 : 1;
            if (Mathf.Abs(SOf(pos) - rockS) > c.rockRadius + c.shoveWindow) return false;
            if (Mathf.Abs(dlat) < c.rockRadius * 0.7f || Mathf.Abs(dlat) > c.rockRadius + c.shoveReach) return false;
            return Mathf.Abs(pos.y - (rockPos.y - c.rockRadius)) < 3f;
        }

        void UpdateLocalPlayers(IRockfallState s, double now)
        {
            var c = Cfg;
            bool hasRock = RockNow(now, out var rockPos, out float rockS, out var ph);

            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal) continue;
                int k = AlcoveOf(p);
                var rdr = p.GetComponent<PlayerInputReader>();
                bool eNow = rdr != null && rdr.InteractHeld && !PlayerInputReader.Blocked;
                prevInteract.TryGetValue(p, out bool ePrev);
                prevInteract[p] = eNow;

                // 가드 브레이크 경직 풀기
                if (stunUntil.TryGetValue(p, out float su) && Time.time >= su) stunUntil.Remove(p);

                if (pushes.ContainsKey(p)) { UpdatePush(p, now); continue; }
                if (guards.ContainsKey(p)) { UpdateGuard(p, s, now, hasRock, rockS, ph); continue; }

                var pos = p.transform.position;

                // 파트너가 버티고 있는 돌 옆(회피 지점)에서만 '밀어 떨어뜨리기 (E)'. 누르는 순간 반대쪽 물로 밀어냄
                bool canShove = hasRock && ph == RockPhase.Held && s.Holder != PlayerRole.None && s.Holder != RoleOf(p)
                                && !p.IsDead && !p.IsSeated && !p.IsHanging && !stunUntil.ContainsKey(p) && CanShove(p, rockPos, rockS, out int shoveSign);
                shoveReady[p] = canShove;
                if (canShove)
                {
                    InteractPrompt.Show(p, p.transform.position + Vector3.up * 2.3f, shoveLabel);
                    if (eNow && !ePrev && Time.time >= shoveSentUntil)
                    {
                        CanShove(p, rockPos, rockS, out shoveSign);
                        shoveSentUntil = Time.time + 0.5f;
                        s.RequestPushOff(RoleOf(p), s.Seq, shoveSign);
                        var face = rockPos - pos; face.y = 0f;
                        if (face.sqrMagnitude > 0.01f) p.Teleport(pos, Quaternion.LookRotation(face.normalized, Vector3.up));
                        FireTrigger(p, RockShoveHash);
                    }
                    approaching[p] = false;
                    continue;
                }

                // 돌이 다가오면 '버티기 (E 홀드)' 안내. E를 누르고 있으면 버티기 자세
                bool near = false;
                if (hasRock && ph == RockPhase.Moving && k < 0 && !p.IsDead && !p.IsSeated && !p.IsHanging && !stunUntil.ContainsKey(p))
                {
                    float gap = GapToRock(p, rockS);
                    near = gap > -0.5f && gap <= c.promptDistance;
                }
                approaching[p] = near;
                if (near)
                {
                    InteractPrompt.Show(p, p.transform.position + Vector3.up * 2.3f, braceLabel);
                    var reader = p.GetComponent<PlayerInputReader>();
                    if (reader != null && reader.InteractHeld && !PlayerInputReader.Blocked) { StartGuard(p); continue; }
                }

                // 맞음 (막지 않음). 회피 지점 안·잠깐 무적이면 안 맞는다
                if (!hasRock || (ph != RockPhase.Moving && ph != RockPhase.Falling) || k >= 0 || p.IsDead || p.IsSeated || p.IsHanging) continue; // 길 가장자리에 매달린 사람은 돌이 위로 지나감 (매달림 유지)
                if (hitUntil.TryGetValue(p, out float hu) && Time.time < hu) continue;
                if (!RockHits(p, pos, rockPos, rockS, ph)) continue;
                hitUntil[p] = Time.time + c.hitCooldown;
                StartPush(p, s.Seq);
                AudioSource.PlayClipAtPoint(impactClip != null ? impactClip : TempSfx.Thud, rockPos, 0.9f);
                PlayerHit?.Invoke(p);
            }
        }

        // ---------- 버티기 ----------
        void StartGuard(PlayerController p)
        {
            guards[p] = new Guard { since = Time.time };
            p.InputLocked = true;
            p.Teleport(p.transform.position, Quaternion.LookRotation(-DownFlat, Vector3.up)); // 돌 오는 쪽(위)을 보고 버팀
            SetAnimBool(p, RockBlockHash, true);
        }

        void UpdateGuard(PlayerController p, IRockfallState s, double now, bool hasRock, float rockS, RockPhase ph)
        {
            var g = guards[p];
            var c = Cfg;
            var role = RoleOf(p);
            var reader = p.GetComponent<PlayerInputReader>();
            bool held = reader != null && reader.InteractHeld;
            bool dodge = (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame) || (Gamepad.current != null && Gamepad.current.buttonSouth.wasPressedThisFrame);
            bool iHold = s.Phase == RockPhase.Held && s.Holder == role;

            if (!g.holding)
            {
                // 대기 자세: 돌이 닿을 거리에 오면 붙잡기 요청
                if (!held || p.IsDead) { EndGuard(p, false, false); return; }
                if (hasRock && ph == RockPhase.Moving && GapToRock(p, rockS) <= c.blockCatchRadius)
                {
                    s.RequestHold(role, s.Seq);
                    g.holding = true;
                    g.since = Time.time;
                }
                else if (!hasRock || ph != RockPhase.Moving) { if (Time.time - g.since > 1.5f) EndGuard(p, false, false); }
                return;
            }

            // 붙잡음: 권한 PC가 받아들이면 돌 앞에 붙어 버팀
            if (iHold)
            {
                if (g.carrier == null)
                {
                    g.carrier = new GameObject("RockHold_" + p.name).transform;
                    g.carrier.SetParent(transform, true);
                    g.carrier.rotation = Quaternion.LookRotation(-DownFlat, Vector3.up);
                    g.lat = Mathf.Clamp(LatOf(p.transform.position), -pathWidth * 0.5f + 0.4f, pathWidth * 0.5f - 0.4f);
                    g.carrier.position = TopPos + Down * (rockS + c.rockRadius + 0.3f) + Side * g.lat;
                    p.SetSeat(g.carrier, false);
                    FireTrigger(p, RockBlockHitHash);
                    hitStopUntil = Time.time + c.catchHitStop;
                    Spawn(deflectVfx, LanePoint(s.PhaseS) + DownFlat * c.rockRadius, new Color(0.6f, 0.5f, 0.4f), 2f);
                    AudioSource.PlayClipAtPoint(deflectClip != null ? deflectClip : TempSfx.Thud, p.transform.position, 1f);
                    if (catchImpulse != null) catchImpulse.GenerateImpulse();
                }
                // 돌이 점점 밀고 내려감 → 버티는 사람도 같이 밀려남
                if (Time.time >= hitStopUntil) g.carrier.position = TopPos + Down * (rockS + c.rockRadius + 0.3f) + Side * g.lat;
                float left = c.maxHoldDuration - (float)(now - s.PhaseStart);
                if (left <= 0f) { int seq = s.Seq; s.RequestRelease(role, seq, true); EndGuard(p, false, true); StartPush(p, seq); return; } // 가드 브레이크 → 돌에 밀려남
                if (!held || dodge || p.IsDead) { s.RequestRelease(role, s.Seq, false); EndGuard(p, true, false); return; } // 놓기 → 비킴
                return;
            }
            // 버티던 돌이 파트너에게 밀려 떨어짐(또는 다른 이유로 끝남) → 바로 자세 풀기
            if (g.carrier != null) { EndGuard(p, false, false); return; }
            // 아직 응답 전이거나 거절됨(다른 사람이 먼저 붙잡음)
            if (Time.time - g.since > 0.5f && (s.Phase != RockPhase.Moving || s.Holder != PlayerRole.None)) { EndGuard(p, false, false); return; }
            if (!held) EndGuard(p, false, false);
        }

        // dodge = 옆으로 비키며 놓기, guardBreak = 한계 초과 → 돌에 밀려남
        void EndGuard(PlayerController p, bool dodge, bool guardBreak)
        {
            if (!guards.TryGetValue(p, out var g)) return;
            guards.Remove(p);
            if (p == null) return;
            SetAnimBool(p, RockBlockHash, false);
            if (g.carrier != null && p.Seat == g.carrier) p.SetSeat(null);
            if (g.carrier != null) Destroy(g.carrier.gameObject);
            p.InputLocked = false;
            var c = Cfg;
            if (dodge)
            {
                // 가까운 가장자리 쪽으로 짧게 비킴 + 잠깐 안 맞음 → 돌이 흘러 지나감
                float dir = LatOf(p.transform.position) >= 0f ? 1f : -1f;
                p.Teleport(p.transform.position + Side * (dir * c.releaseDodge), Quaternion.LookRotation(-DownFlat, Vector3.up));
                hitUntil[p] = Time.time + c.releaseImmunity;
            }
            else if (guardBreak)
            {
                // 돌 판정이 우선: 돌은 부서지지 않고 다시 굴러가며, 버티던 사람은 돌 앞에 붙어 조작과 상관없이 밀려 내려간다
                // (밀림은 호출한 쪽에서 StartPush. 밀림이 끝나면 넘어지며 튕겨 나감)
                hitUntil[p] = Time.time + c.pushTime + c.hitCooldown;
                stunUntil[p] = Time.time + c.pushTime + c.guardBreakStun; // 이 동안 버티기 안내·자세 안 됨
                GuardBroken?.Invoke(p);
            }
        }

        // ---------- 밀림 (막지 않고 맞음) ----------
        void StartPush(PlayerController p, int seq)
        {
            var carrier = new GameObject("RockPush_" + p.name).transform;
            carrier.SetParent(transform, true);
            carrier.position = p.transform.position;
            carrier.rotation = Quaternion.LookRotation(-DownFlat, Vector3.up);
            pushes[p] = new Push { seq = seq, until = Time.time + Cfg.pushTime, lat = Mathf.Clamp(LatOf(p.transform.position), -pathWidth * 0.5f + 0.4f, pathWidth * 0.5f - 0.4f), carrier = carrier };
            p.SetSeat(carrier, false);
            SetAnimBool(p, RockPushedHash, true);
        }

        void UpdatePush(PlayerController p, double now)
        {
            var push = pushes[p];
            bool has = RockNow(now, out _, out float rs, out var ph);
            bool end = Time.time >= push.until || p.IsDead || p.Seat != push.carrier || S.Seq != push.seq || !has || ph == RockPhase.Dropping || ph == RockPhase.Shattered || ph == RockPhase.PushedRight || ph == RockPhase.PushedLeft;
            if (has && (ph == RockPhase.Moving || ph == RockPhase.Held || ph == RockPhase.Falling))
            {
                float ps = Mathf.Min(L, rs + Cfg.rockRadius + 0.25f);
                push.carrier.position = TopPos + Down * ps + Side * push.lat;
                if (ps >= L) end = true;
            }
            if (end) EndPush(p, true);
        }

        void EndPush(PlayerController p, bool tumble)
        {
            if (!pushes.TryGetValue(p, out var push)) return;
            pushes.Remove(p);
            if (p != null)
            {
                SetAnimBool(p, RockPushedHash, false);
                if (p.Seat == push.carrier)
                {
                    p.SetSeat(null);
                    p.Teleport(p.transform.position, push.carrier.rotation);
                    // 돌 판정 우선: 돌이 그대로 지나가므로 가까운 가장자리 쪽 옆으로 튕겨 나간다 (길 밖 = 물 → 마지막 회피 지점에서 다시)
                    if (tumble)
                    {
                        float dir = push.lat >= 0f ? 1f : -1f;
                        p.Launch(Side * (dir * Cfg.knockbackForce) + DownFlat * (Cfg.knockbackForce * 0.4f) + Vector3.up * Cfg.knockbackUp);
                    }
                }
            }
            if (push.carrier != null) Destroy(push.carrier.gameObject);
        }

        // ---------- 애니메이션 ----------
        Animator AnimOf(PlayerController p)
        {
            if (!animators.TryGetValue(p, out var anim) || anim == null || !anim.isActiveAndEnabled) animators[p] = anim = p.GetComponentInChildren<Animator>();
            return anim != null && anim.runtimeAnimatorController != null ? anim : null;
        }

        static bool HasParam(Animator a, int hash, AnimatorControllerParameterType type)
        {
            foreach (var prm in a.parameters) if (prm.nameHash == hash && prm.type == type) return true;
            return false;
        }

        void SetAnimBool(PlayerController p, int hash, bool v)
        {
            var a = AnimOf(p);
            if (a != null && HasParam(a, hash, AnimatorControllerParameterType.Bool)) a.SetBool(hash, v);
        }

        void FireTrigger(PlayerController p, int hash)
        {
            var a = AnimOf(p);
            if (a != null && HasParam(a, hash, AnimatorControllerParameterType.Trigger)) a.SetTrigger(hash);
        }

        // 상대 캐릭터: 버티는 사람이면 버티기 자세 (내 캐릭터는 직접 정함)
        void UpdateAnimators(IRockfallState s)
        {
            foreach (var p in PlayerController.All)
            {
                if (p == null || p.IsLocal) continue;
                bool blocking = s.Phase == RockPhase.Held && s.Holder == p.Role;
                animBlock.TryGetValue(p, out bool prev);
                if (prev == blocking) continue;
                animBlock[p] = blocking;
                SetAnimBool(p, RockBlockHash, blocking);
                if (blocking) FireTrigger(p, RockBlockHitHash);
            }
        }

        // =====================================================================
        // 돌 그리기 · 연출
        // =====================================================================
        void UpdateRockView(IRockfallState s, double now)
        {
            EnsureViews();
            // 단계가 바뀐 순간 연출 (모든 PC)
            if (s.Seq != seenSeq || s.Phase != seenPhase)
            {
                switch (s.Phase)
                {
                    case RockPhase.Telegraph:
                        Spawn(dustVfx, SourcePos, new Color(0.55f, 0.5f, 0.45f), 2.5f);
                        AudioSource.PlayClipAtPoint(rumbleClip != null ? rumbleClip : TempSfx.Thud, TopPos, 0.6f);
                        break;
                    case RockPhase.Moving:
                        if (seenPhase == RockPhase.Falling)
                        {
                            Spawn(debrisVfx, TopImpact, new Color(0.5f, 0.45f, 0.4f), 2.5f);
                            AudioSource.PlayClipAtPoint(impactClip != null ? impactClip : TempSfx.Thud, TopImpact, 0.9f);
                        }
                        break;
                    case RockPhase.Shattered:
                        Spawn(debrisVfx, lastRockPos, new Color(0.5f, 0.45f, 0.4f), Cfg.rockRadius * 2f);
                        AudioSource.PlayClipAtPoint(impactClip != null ? impactClip : TempSfx.Thud, lastRockPos, 1f);
                        break;
                    case RockPhase.PushedRight:
                    case RockPhase.PushedLeft:
                    {
                        // 옆에서 밀어냄: 민 쪽에 흙먼지 + 충돌음, 상대 캐릭터면 미는 동작
                        float sign = s.Phase == RockPhase.PushedRight ? 1f : -1f;
                        Spawn(deflectVfx, lastRockPos - Side * (sign * Cfg.rockRadius), new Color(0.6f, 0.5f, 0.4f), 2f);
                        AudioSource.PlayClipAtPoint(deflectClip != null ? deflectClip : TempSfx.Thud, lastRockPos, 1f);
                        foreach (var p in PlayerController.All)
                            if (p != null && !p.IsLocal && p.Role == s.Holder) FireTrigger(p, RockShoveHash);
                        RockShoved?.Invoke(s.Holder);
                        break;
                    }
                    case RockPhase.Wait:
                        if (seenPhase == RockPhase.Dropping || seenPhase == RockPhase.PushedRight || seenPhase == RockPhase.PushedLeft)
                        {
                            var splash = new Vector3(lastRockPos.x, Cfg.waterY + 0.2f, lastRockPos.z);
                            Spawn(splashVfx, splash, new Color(0.75f, 0.9f, 1f), Cfg.rockRadius * 2.5f);
                            AudioSource.PlayClipAtPoint(splashClip != null ? splashClip : TempSfx.Thud, splash, 0.8f);
                        }
                        break;
                }
                if (s.Seq != seenSeq) PickVariant(s.Seq);
                seenSeq = s.Seq;
                seenPhase = s.Phase;
            }

            // 예고: 윗 지점 그림자가 커지고 길 위에 경로 표시
            bool tele = s.Phase == RockPhase.Telegraph || s.Phase == RockPhase.Falling;
            shadowView.gameObject.SetActive(tele);
            if (tele)
            {
                float total = Cfg.telegraphDuration + FallDuration;
                float k = s.Phase == RockPhase.Telegraph ? (float)(now - s.PhaseStart) / total : (Cfg.telegraphDuration + (float)(now - s.PhaseStart)) / total;
                float d = Mathf.Lerp(0.4f, Cfg.rockRadius * 2.2f, Mathf.Clamp01(k));
                var ip = TopImpact;
                shadowView.position = new Vector3(ip.x, SurfaceY(LandS) + 0.05f, ip.z);
                shadowView.localScale = new Vector3(d, 0.01f, d);
            }

            if (Time.time < hitStopUntil) return; // 붙잡는 순간 멈칫
            bool show = RockNow(now, out var pos, out _, out var ph);
            rockView.gameObject.SetActive(show);
            if (!show) return;
            var prev = rockView.position;
            rockView.position = pos;
            lastRockPos = pos;
            if (ph == RockPhase.Moving || ph == RockPhase.Dropping || ph == RockPhase.PushedRight || ph == RockPhase.PushedLeft)
            {
                // 움직인 방향으로 구름 (옆으로 밀리면 옆으로 구름)
                var d = pos - prev; d.y = 0f;
                float moved = d.magnitude;
                if (moved > 1e-4f && moved < 5f) rockView.Rotate(Vector3.Cross(Vector3.up, d / moved), moved / Mathf.Max(0.1f, Cfg.rockRadius) * Mathf.Rad2Deg, Space.World);
            }
            else if (ph == RockPhase.Falling) rockView.Rotate(Vector3.right, 360f * Time.deltaTime, Space.Self);
        }

        void EnsureViews()
        {
            if (rockView != null) return;
            GameObject go;
            if (rockPrefab != null) go = Instantiate(rockPrefab, transform);
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.transform.SetParent(transform, false);
                go.transform.localScale = Vector3.one * Cfg.rockRadius * 2f;
                if (rockMaterial != null) go.GetComponent<Renderer>().sharedMaterial = rockMaterial;
            }
            foreach (var col in go.GetComponentsInChildren<Collider>()) Destroy(col);
            go.name = "Rock";
            go.SetActive(false);
            rockView = go.transform;

            var sh = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(sh.GetComponent<Collider>());
            sh.name = "RockShadow";
            sh.transform.SetParent(transform, false);
            var r = sh.GetComponent<Renderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (shadowMaterial != null) r.sharedMaterial = shadowMaterial;
            else
            {
                var s2 = Shader.Find("Universal Render Pipeline/Unlit");
                if (s2 != null) { r.material = new Material(s2); r.material.SetColor("_BaseColor", new Color(0.25f, 0.05f, 0.05f)); }
            }
            sh.SetActive(false);
            shadowView = sh.transform;
        }

        // 돌 모델에 자식 모양이 여러 개(Rock_A·B·C 등) 있으면 돌 번호마다 하나만 켠다 (모든 PC 같은 모양)
        void PickVariant(int seq)
        {
            if (rockView == null || rockView.childCount < 2) return;
            int pick = ((seq % rockView.childCount) + rockView.childCount) % rockView.childCount;
            for (int i = 0; i < rockView.childCount; i++) rockView.GetChild(i).gameObject.SetActive(i == pick);
            rockView.rotation = Quaternion.Euler(seq * 47f, seq * 113f, 0f);
        }

        static void Spawn(GameObject prefab, Vector3 at, Color fallback, float size)
        {
            if (prefab != null) Destroy(Instantiate(prefab, at, Quaternion.identity), 4f);
            else FlightFx.Burst(at, fallback, size, 0.6f);
        }

        // =====================================================================
        // 임시 글자 · 기즈모
        // =====================================================================
        void OnGUI()
        {
            if (HasUi || !Active) return;
            string text = null;
            if (LocalHolding) text = $"돌을 버티는 중… E 계속 누르기 · E 떼기/Space = 비키기 ({Mathf.CeilToInt(HoldGauge01 * Cfg.maxHoldDuration)}초){(HoldWarning ? "  ⚠ 곧 밀려남!" : "")}";
            else if (LocalBlocking) text = "버티기 자세 — 돌이 닿으면 붙잡음";
            else if (LocalShoveAvailable) text = "지금! E = 돌 옆을 밀어 물로 떨어뜨리기";
            else if (LocalBraceAvailable) text = "돌이 온다! E를 누르고 있으면 버티기";
            else
            {
                foreach (var p in PlayerController.All)
                {
                    if (p == null || !p.IsLocal) continue;
                    var partner = p.Partner;
                    if (partner != null && IsBracing(partner.Role)) { text = HoldWarning ? "파트너가 버티는 중 — 빨리 회피 지점으로!" : "파트너가 버티는 중 — 회피 지점에서 돌 옆을 E로 밀기!"; break; }
                }
            }
            if (text == null) return;
            style ??= new GUIStyle(GUI.skin.box) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
            var size = style.CalcSize(new GUIContent(text));
            GUI.Box(new Rect((Screen.width - size.x - 24f) * 0.5f, Screen.height * 0.78f, size.x + 24f, size.y + 12f), text, style);
        }

        void OnDrawGizmos()
        {
            var a = TopPos; var b = BottomPos;
            var side = Side;
            Gizmos.color = new Color(1f, 0.5f, 0.2f, 0.9f);
            Gizmos.DrawLine(a + side * pathWidth * 0.5f, b + side * pathWidth * 0.5f);
            Gizmos.DrawLine(a - side * pathWidth * 0.5f, b - side * pathWidth * 0.5f);
            Gizmos.DrawLine(a, b);
            Gizmos.color = new Color(0.6f, 0.4f, 0.3f);
            Gizmos.DrawWireSphere(SourcePos, 1.5f);
            Gizmos.DrawLine(SourcePos, a + Down * LandS);
            // 길 끝을 넘어 돌이 떨어지는 틈 (중심이 여기까지 나감)
            var dp = b + DownFlat * Cfg.endDropForward + Vector3.up * Cfg.rockRadius;
            Gizmos.color = new Color(0.3f, 0.6f, 1f);
            Gizmos.DrawWireSphere(dp, Cfg.rockRadius);
            if (alcoves == null) return;
            Gizmos.color = new Color(0.3f, 1f, 0.5f);
            foreach (var t in alcoves) if (t != null) Gizmos.DrawWireSphere(t.position, alcoveRadius);
        }
    }
}
