using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // 2인 협동 낙석 버티기 + 옆에서 밀어 떨어뜨리기. 돌이 여러 개(최대 칸 수) 줄지어 굴러온다 → 혼자서는 못 깬다.
    //   아무도 안 버티면: streamInterval마다 새 돌 (예고 → 산에서 윗 지점으로 쿵 → 길을 따라 굴러 내려와 길 끝 틈으로 떨어짐).
    //     돌 사이 틈이 회피 지점 사이를 달리는 시간보다 짧아 혼자서는 다음 회피 지점까지 못 간다.
    //   버티기: 돌이 다가올 때 E를 누르고 있으면(이동 불가) 붙잡는다. 점점 밀고 내려감, 최대 maxHoldDuration.
    //     누가 버티는 동안 새 돌은 안 떨어지고, 뒤에서 오던 돌은 버티는 돌 바로 뒤에 줄 선다(Queued).
    //   옆에서 밀기(핵심 협동): 파트너가 회피 지점에서 버티는 돌 옆을 E로 밀어 물로 → 줄 선 다음 돌이 다시 굴러와 또 버티고 또 민다.
    //     줄이 다 비면 clearGap 동안 새 돌이 안 와서 둘이 다음 회피 지점으로 올라간다.
    //   E를 떼거나 Space = 옆으로 비키며 놓기 → 돌은 흘러 지나감(줄 선 돌도 따라 굴러옴). 게이지가 다 닳으면 가드 브레이크(돌이 이김, 사람은 밀려 내려감).
    //   막지 않고 맞으면 돌 앞에 붙어 밀려 내려가다 넘어짐. 회피 지점 안·길 가장자리에 매달린 사람은 안 맞음.
    // 동기화: 칸마다 돌 번호·단계·단계 시작 시각·시작 위치·버티는 사람 (IRockfallState). 위치는 각 PC가 계산.
    // 애니메이션 (없으면 건너뜀): Bool RockBlock(버티기 자세), Trigger RockBlockHit(붙잡는 순간), Bool RockPushed(밀림), Trigger RockShove(밀기)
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
        [Tooltip("경사로 옆 피할 자리들 (안에 서 있으면 안 맞음). 순서 상관없음")]
        [SerializeField] Transform[] alcoves;
        [SerializeField, Min(0.3f)] float alcoveRadius = 1.3f;
        [Tooltip("켜면 회피 지점 하나에 한 명만 들어갈 수 있다. 이미 누가 있으면 나중에 들어온 사람은 길 쪽으로 밀려난다 (경사로 끝 밖의 출발 지점은 제외)")]
        [SerializeField] bool alcoveOneAtATime = true;
        [SerializeField] string alcoveFullLabel = "자리가 없다! (한 명만)";

        [Header("모양 · 연출 (비우면 임시)")]
        [SerializeField] GameObject rockPrefab;
        [SerializeField] Material rockMaterial;
        [SerializeField] Material shadowMaterial;
        [Tooltip("예고 자갈·먼지 / 돌 떨어짐 / 붙잡을 때 흙먼지 / 물보라 (선택)")]
        [SerializeField] GameObject dustVfx, debrisVfx, deflectVfx, splashVfx;
        [Tooltip("구르는 소리 / 쿵 / 붙잡는 충돌음 / 물에 빠짐 (선택, 비우면 임시음)")]
        [SerializeField] AudioClip rumbleClip, impactClip, deflectClip, splashClip;
        [Tooltip("붙잡는 순간 카메라 흔들림 (선택). 카메라에 CinemachineImpulseListener가 있어야 보인다")]
        [SerializeField] Unity.Cinemachine.CinemachineImpulseSource catchImpulse;

        [Header("멀리서 보이는 미리보기 (구경용)")]
        [Tooltip("내 캐릭터가 낙석 길에서 이 거리(m) 안이지만 아직 길에 오지 않았을 때, 멀리서 돌이 굴러떨어지는 모습만 보여 준다 (판정 없음, 내 화면만). 0 = 끔")]
        [SerializeField, Min(0f)] float previewDistance = 180f;
        [Tooltip("미리보기 돌 간격 (초)")]
        [SerializeField, Min(0.5f)] float previewInterval = 3.5f;
        [Tooltip("미리보기 소리 크기 (0 = 소리 없음)")]
        [SerializeField, Range(0f, 1f)] float previewVolume = 0.35f;

        [Header("상호작용 표시")]
        [SerializeField] string braceLabel = "버티기 (E 홀드)";
        [SerializeField] string shoveLabel = "밀어 떨어뜨리기 (E)";

        // =====================================================================
        // UI용
        // =====================================================================
        static readonly List<RockfallZone> all = new List<RockfallZone>();
        public static IReadOnlyList<RockfallZone> All => all;
        public static bool HasUi { get; set; }
        public bool Active { get { var s = S; if (s == null) return false; for (int i = 0; i < s.SlotCount; i++) if (Busy(s.Phase(i))) return true; return false; } }
        public RockPhase CurrentPhase { get { int f = FocusSlot(); return f >= 0 ? S.Phase(f) : RockPhase.Idle; } }
        public int AlcoveCount => order.Length;
        public Vector3 AlcovePosition(int i) => i >= 0 && i < order.Length ? alcoves[order[i]].position : transform.position;
        public int LocalAlcove { get { foreach (var p in PlayerController.All) if (p != null && p.IsLocal) return AlcoveOf(p); return -1; } }
        /// <summary>내가 버티기 자세(대기·붙잡는 중)인지</summary>
        public bool LocalBlocking { get { foreach (var kv in guards) if (kv.Key != null && kv.Key.IsLocal) return true; return false; } }
        /// <summary>내가 돌을 붙잡고 버티는 중인지 (게이지 소모 중)</summary>
        public bool LocalHolding { get { foreach (var p in PlayerController.All) if (p != null && p.IsLocal && HeldSlotOf(RoleOf(p)) >= 0) return true; return false; } }
        /// <summary>남은 버티기 게이지 (1→0). 내가 버티면 내 돌, 아니면 누군가 버티는 돌. 없으면 1</summary>
        public float HoldGauge01
        {
            get
            {
                int k = -1;
                foreach (var p in PlayerController.All) if (p != null && p.IsLocal) { k = HeldSlotOf(RoleOf(p)); break; }
                if (k < 0) k = AnyHeldSlot();
                return k >= 0 ? Gauge(k) : 1f;
            }
        }
        public float LocalBlockRemaining01 => LocalHolding ? HoldGauge01 : (LocalBlocking ? 1f : 0f);
        /// <summary>게이지가 경고 비율 아래 (돌이 크게 떨리는 중)</summary>
        public bool HoldWarning => AnyHeldSlot() >= 0 && HoldGauge01 <= Cfg.holdWarnRatio;
        /// <summary>그 역할이 지금 돌을 버티는 중</summary>
        public bool IsBracing(PlayerRole role) => HeldSlotOf(role) >= 0;
        /// <summary>돌이 내 앞으로 다가와 '버티기' 안내가 떠 있음</summary>
        public bool LocalBraceAvailable { get { foreach (var kv in approaching) if (kv.Key != null && kv.Key.IsLocal && kv.Value) return true; return false; } }
        /// <summary>돌이 내 옆에 와서 '밀어 떨어뜨리기 (E)' 안내가 떠 있음</summary>
        public bool LocalShoveAvailable { get { foreach (var kv in shoveReady) if (kv.Key != null && kv.Key.IsLocal && kv.Value) return true; return false; } }
        /// <summary>돌이 옆으로 밀려 물로 떨어지는 중 (하나라도)</summary>
        public bool PushedOff { get { var s = S; if (s == null) return false; for (int i = 0; i < s.SlotCount; i++) if (s.Phase(i) == RockPhase.PushedRight || s.Phase(i) == RockPhase.PushedLeft) return true; return false; } }
        /// <summary>예고 중인 돌이 있으면 떨어질 자리와 남은 시간</summary>
        public bool NextTelegraph(out Vector3 at, out float timeToImpact)
        {
            at = Vector3.zero; timeToImpact = 0f;
            var s = S; if (s == null) return false;
            float best = float.MaxValue; bool any = false;
            for (int i = 0; i < s.SlotCount; i++)
            {
                if (s.Phase(i) != RockPhase.Telegraph) continue;
                float tti = Mathf.Max(0f, Cfg.telegraphDuration - (float)(Now - s.PhaseStart(i))) + FallDuration;
                if (tti < best) { best = tti; any = true; }
            }
            if (!any) return false;
            at = TopImpact; timeToImpact = best;
            return true;
        }
        public event Action<PlayerController> PlayerHit;
        public event Action<PlayerController> GuardBroken;
        /// <summary>돌이 옆으로 밀려 떨어지기 시작 (모든 PC). 인자 = 민 사람 역할</summary>
        public event Action<PlayerRole> RockShoved;
        /// <summary>낙석 칸의 단계가 바뀐 순간 (모든 PC, 연출용). (칸 번호, 새 단계, 이전 단계)</summary>
        public event Action<int, RockPhase, RockPhase> SlotPhaseChanged;
        /// <summary>돌이 떨어져 나오는 산 자리 / 돌이 처음 떨어지는 경사로 윗 지점 / 산→윗 지점 낙하 시간(초) / 예고 시간(초)</summary>
        public Vector3 SourcePosition => SourcePos;
        public Vector3 ImpactPosition => TopImpact;
        public float FallSeconds => FallDuration;
        public float TelegraphSeconds => Cfg.telegraphDuration;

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
        float Spacing => Cfg.rockRadius * 2f + Mathf.Max(0f, Cfg.queueGap); // 줄 선 돌 중심 사이 거리
        // 버티는 동안 점점 밀고 내려감. 버티는 사람이 길 끝 밖으로 밀려나지 않게 한도
        float HeldCap => L - Cfg.rockRadius - 1.2f;
        float HeldS(float s0, float t)
        {
            t = Mathf.Max(0f, t);
            return Mathf.Min(Mathf.Max(s0, HeldCap), s0 + Cfg.holdCreepSpeed * t + 0.5f * Cfg.holdCreepAccel * t * t);
        }

        static bool Busy(RockPhase ph) => ph != RockPhase.Idle && ph != RockPhase.Wait && ph != RockPhase.Shattered;
        static bool Blocking(RockPhase ph) => ph == RockPhase.Held || ph == RockPhase.Queued;

        int[] order = new int[0];

        // 내 캐릭터 상태
        sealed class Guard { public float since, lat; public bool holding; public int slot = -1, seq; public Transform carrier; }
        readonly Dictionary<PlayerController, Guard> guards = new Dictionary<PlayerController, Guard>();
        readonly Dictionary<PlayerController, bool> approaching = new Dictionary<PlayerController, bool>();
        readonly Dictionary<PlayerController, bool> shoveReady = new Dictionary<PlayerController, bool>();
        readonly Dictionary<PlayerController, bool> prevInteract = new Dictionary<PlayerController, bool>();
        float shoveSentUntil = -1f;
        readonly Dictionary<PlayerController, float> hitUntil = new Dictionary<PlayerController, float>();
        readonly Dictionary<PlayerController, float> stunUntil = new Dictionary<PlayerController, float>();
        readonly Dictionary<PlayerController, Animator> animators = new Dictionary<PlayerController, Animator>();
        readonly Dictionary<PlayerController, bool> animBlock = new Dictionary<PlayerController, bool>();
        readonly HashSet<PlayerController> needRepress = new HashSet<PlayerController>();
        sealed class Push { public int slot, seq; public float until, lat; public Transform carrier; }
        readonly Dictionary<PlayerController, Push> pushes = new Dictionary<PlayerController, Push>();
        float lastSeenPlayers;
        float hitStopUntil = -1f;
        GUIStyle style;

        // 권한 PC: 돌 흐름
        double lastSpawnAt = double.NegativeInfinity;
        double gapUntil = double.NegativeInfinity;
        int seqCounter;

        static readonly int RockBlockHash = Animator.StringToHash("RockBlock");
        static readonly int RockBlockHitHash = Animator.StringToHash("RockBlockHit");
        static readonly int RockPushedHash = Animator.StringToHash("RockPushed");
        static readonly int RockShoveHash = Animator.StringToHash("RockShove");

        // 그리기 (칸마다)
        Transform[] rockViews, shadowViews;
        int[] seenSeq;
        RockPhase[] seenPhase;
        Vector3[] lastRockPos;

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

        // ---------- 칸 조회 ----------
        int HeldSlotOf(PlayerRole role)
        {
            var s = S; if (s == null || role == PlayerRole.None) return -1;
            for (int i = 0; i < s.SlotCount; i++) if (s.Phase(i) == RockPhase.Held && s.Holder(i) == role) return i;
            return -1;
        }

        public int AnyHeldSlot()
        {
            var s = S; if (s == null) return -1;
            for (int i = 0; i < s.SlotCount; i++) if (s.Phase(i) == RockPhase.Held && s.Holder(i) != PlayerRole.None) return i;
            return -1;
        }

        float Gauge(int k) => Mathf.Clamp01(1f - (float)(Now - S.PhaseStart(k)) / Mathf.Max(0.1f, Cfg.maxHoldDuration));

        // UI가 볼 대표 돌: 버티는 돌 > 굴러오는 돌 > 떨어지는 돌 > 예고 > 밀려 떨어짐 > 틈으로 떨어짐
        int FocusSlot()
        {
            var s = S; if (s == null) return -1;
            RockPhase[] prio = { RockPhase.Held, RockPhase.Moving, RockPhase.Queued, RockPhase.Falling, RockPhase.Telegraph, RockPhase.PushedRight, RockPhase.PushedLeft, RockPhase.Dropping };
            foreach (var ph in prio) for (int i = 0; i < s.SlotCount; i++) if (s.Phase(i) == ph) return i;
            return -1;
        }

        // =====================================================================
        // 돌 위치 (모든 PC 같은 계산)
        // =====================================================================
        bool RockNow(int i, double now, out Vector3 pos, out float s, out RockPhase ph) => RockNow(i, now, out pos, out s, out ph, 0);

        bool RockNow(int i, double now, out Vector3 pos, out float s, out RockPhase ph, int depth)
        {
            pos = Vector3.zero; s = 0f;
            var st = S;
            ph = st != null ? st.Phase(i) : RockPhase.Idle;
            if (st == null) return false;
            float t = (float)(now - st.PhaseStart(i));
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
                    s = Mathf.Min(DropS, st.PhaseS(i) + Cfg.rockMoveSpeed * Mathf.Max(0f, t));
                    pos = LanePoint(s);
                    return true;
                case RockPhase.Held:
                {
                    s = HeldS(st.PhaseS(i), t);
                    pos = LanePoint(s);
                    if (st.Holder(i) != PlayerRole.None)
                    {
                        // 버티는 중 미세하게 떨림, 게이지가 경고 아래면 크게
                        float amp = Gauge(i) <= Cfg.holdWarnRatio ? 0.12f : 0.03f;
                        pos += Side * (Mathf.Sin(Time.time * 37f) * amp) + Vector3.up * (Mathf.Sin(Time.time * 29f) * amp * 0.5f);
                    }
                    return true;
                }
                case RockPhase.Queued:
                {
                    // 앞 돌(PhaseS = 칸 번호) 바로 뒤에 줄 섬
                    int lead = Mathf.Clamp(Mathf.RoundToInt(st.PhaseS(i)), 0, st.SlotCount - 1);
                    float ls = LandS + Spacing;
                    if (lead != i && depth < st.SlotCount && RockNow(lead, now, out _, out float leadS, out _, depth + 1)) ls = leadS;
                    s = Mathf.Max(LandS, ls - Spacing);
                    pos = LanePoint(s);
                    return true;
                }
                case RockPhase.Dropping:
                {
                    // 길 끝을 넘어 같은 방향으로 굴러 나가며 틈으로 떨어짐
                    t = Mathf.Max(0f, t);
                    var edge = LanePoint(st.PhaseS(i));
                    float reach = Mathf.Max(0.1f, Cfg.endDropForward);
                    float fwd = reach * (1f - Mathf.Exp(-Cfg.rockMoveSpeed * t / reach));
                    pos = edge + DownFlat * fwd + Vector3.down * (4.9f * t * t);
                    s = st.PhaseS(i) + fwd;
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
                    pos = LanePoint(st.PhaseS(i)) + Side * (sign * v * t) + Down * (Cfg.pushOffForward * t) + Vector3.down * (4.9f * tf * tf);
                    s = st.PhaseS(i) + Cfg.pushOffForward * t;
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
            UpdateRockViews(s, now);
            UpdatePreview(s);
        }

        // ---------- 멀리서 보이는 미리보기 (구경용, 내 화면만) ----------
        // 실제 낙석은 사람이 길 근처에 와야 시작된다. 그 전에는 멀리서 보는 사람에게 "저 구간은 돌이 떨어진다"를 보여 주려고
        // 돌이 산에서 떨어져 길을 굴러 내려가 틈으로 떨어지는 모습만 같은 계산으로 그린다. 동기화·판정 없음.
        readonly List<float> previewStarts = new List<float>();
        readonly List<Transform> previewViews = new List<Transform>();
        float nextPreviewAt;

        void UpdatePreview(IRockfallState s)
        {
            bool want = false;
            if (previewDistance > 0f && !Active)
            {
                foreach (var p in PlayerController.All)
                {
                    if (p == null || !p.IsLocal) continue;
                    var pos = p.transform.position;
                    float ps = Mathf.Clamp(SOf(pos), 0f, L);
                    want = Vector3.Distance(pos, TopPos + Down * ps) <= previewDistance && !NearPath(pos, Cfg.activateMargin + 4f);
                    break;
                }
            }
            if (!want) { previewStarts.Clear(); nextPreviewAt = Time.time + 0.5f; foreach (var v in previewViews) if (v != null && v.gameObject.activeSelf) v.gameObject.SetActive(false); return; }

            if (Time.time >= nextPreviewAt)
            {
                previewStarts.Add(Time.time);
                nextPreviewAt = Time.time + previewInterval;
                if (previewVolume > 0f) PlayAt(rumbleClip, "sfx_s1_rockfall_approach", TopPos, previewVolume);
            }
            float roll = (DropS - LandS) / Mathf.Max(0.1f, Cfg.rockMoveSpeed);
            float total = FallDuration + roll + 2.5f;
            for (int i = previewStarts.Count - 1; i >= 0; i--) if (Time.time - previewStarts[i] > total) previewStarts.RemoveAt(i);
            while (previewViews.Count < previewStarts.Count) previewViews.Add(MakeRockView("PreviewRock_" + previewViews.Count));
            for (int i = 0; i < previewViews.Count; i++)
            {
                var v = previewViews[i];
                bool on = i < previewStarts.Count;
                if (v.gameObject.activeSelf != on) v.gameObject.SetActive(on);
                if (!on) continue;
                float t = Time.time - previewStarts[i];
                Vector3 pos; bool rolling = false;
                if (t < FallDuration)
                {
                    float u = t / Mathf.Max(0.01f, FallDuration);
                    pos = Vector3.Lerp(SourcePos, TopImpact, u) + Vector3.up * (Cfg.fallArc * 4f * u * (1f - u));
                }
                else if (t < FallDuration + roll) { pos = LanePoint(LandS + Cfg.rockMoveSpeed * (t - FallDuration)); rolling = true; }
                else
                {
                    float td = t - FallDuration - roll;
                    float reach = Mathf.Max(0.1f, Cfg.endDropForward);
                    pos = LanePoint(DropS) + DownFlat * (reach * (1f - Mathf.Exp(-Cfg.rockMoveSpeed * td / reach))) + Vector3.down * (4.9f * td * td);
                    rolling = true;
                    if (pos.y < Cfg.waterY) { v.gameObject.SetActive(false); continue; }
                }
                var prev = v.position;
                v.position = pos;
                if (rolling)
                {
                    var d = pos - prev; d.y = 0f; float moved = d.magnitude;
                    if (moved > 1e-4f && moved < 5f) v.Rotate(Vector3.Cross(Vector3.up, d / moved), moved / Mathf.Max(0.1f, Cfg.rockRadius) * Mathf.Rad2Deg, Space.World);
                }
            }
        }

        Transform MakeRockView(string name)
        {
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
            go.name = name;
            if (go.transform.childCount >= 2)
            {
                int pick = previewViews.Count % go.transform.childCount;
                for (int i = 0; i < go.transform.childCount; i++) go.transform.GetChild(i).gameObject.SetActive(i == pick);
            }
            go.SetActive(false);
            return go.transform;
        }

        // ---------- 권한 PC: 돌 여러 개의 흐름 ----------
        void UpdateAuthority(IRockfallState s, double now)
        {
            var c = Cfg;
            int n = s.SlotCount;
            bool anyone = false;
            int nearCount = 0;
            foreach (var p in PlayerController.All)
            {
                if (p == null || (GameServices.IsOnline && p.Role == PlayerRole.None)) continue;
                if (NearPath(p.transform.position, c.activateMargin)) { anyone = true; nearCount++; }
            }
            // 두 명이 다 구간 안이면 돌 간격을 Duo Interval Cut만큼 줄인다 (0.5초 아래로는 안 줄임)
            float interval = nearCount >= 2 ? Mathf.Max(0.5f, c.streamInterval - c.duoIntervalCut) : c.streamInterval;
            if (anyone) lastSeenPlayers = Time.time;
            for (int i = 0; i < n; i++) seqCounter = Mathf.Max(seqCounter, s.Seq(i));

            // 요청 처리. 동시에 오면 먼저 도착한 사람만
            while (s.TakeRequest(out int k, out var role, out int seq, out int kind))
            {
                if (k < 0 || k >= n || seq != s.Seq(k)) continue;
                RockNow(k, now, out _, out float rs, out _);
                var ph = s.Phase(k);
                if (kind == 1 && ph == RockPhase.Moving && HeldSlotOf(role) < 0)
                    s.SetRock(k, seq, RockPhase.Held, now, rs, role);                 // 붙잡음 (점점 밀고 내려감)
                else if ((kind == 2 || kind == 3) && ph == RockPhase.Held && s.Holder(k) == role)
                    s.SetRock(k, seq, RockPhase.Moving, now, rs, PlayerRole.None);    // 놓기 / 가드 브레이크: 다시 굴러감
                else if ((kind == 4 || kind == 5) && ph == RockPhase.Held && s.Holder(k) != PlayerRole.None && s.Holder(k) != role)
                { s.SetRock(k, seq, kind == 4 ? RockPhase.PushedRight : RockPhase.PushedLeft, now, rs, role); gapUntil = now + c.clearGap; } // 옆으로 밀려 물로 → 잠깐 새 돌 없음 (둘이 올라갈 틈)
            }

            bool block = false, entering = false;
            for (int i = 0; i < n; i++)
            {
                var ph = s.Phase(i);
                float t = (float)(now - s.PhaseStart(i));
                switch (ph)
                {
                    case RockPhase.Telegraph:
                        entering = true;
                        if (t >= c.telegraphDuration) s.SetRock(i, s.Seq(i), RockPhase.Falling, now, LandS, PlayerRole.None);
                        break;
                    case RockPhase.Falling:
                        entering = true;
                        if (t >= FallDuration) s.SetRock(i, s.Seq(i), RockPhase.Moving, now, LandS, PlayerRole.None);
                        break;
                    case RockPhase.Moving:
                    {
                        float ms = s.PhaseS(i) + c.rockMoveSpeed * t;
                        if (ms >= DropS) { s.SetRock(i, s.Seq(i), RockPhase.Dropping, now, DropS, PlayerRole.None); break; }
                        // 앞에 멈춘 돌(버티는 돌·줄 선 돌)에 닿으면 그 뒤에 줄 선다
                        int lead = BlockerAhead(s, i, ms, now, out float leadS);
                        if (lead >= 0 && ms + Spacing >= leadS) s.SetRock(i, s.Seq(i), RockPhase.Queued, now, lead, PlayerRole.None);
                        break;
                    }
                    case RockPhase.Queued:
                    {
                        block = true;
                        int lead = Mathf.Clamp(Mathf.RoundToInt(s.PhaseS(i)), 0, n - 1);
                        if (!Blocking(s.Phase(lead)) || lead == i)
                        {
                            // 앞 돌이 사라지거나 다시 굴러감 → 나도 다시 굴러감
                            RockNow(i, now, out _, out float qs, out _);
                            s.SetRock(i, s.Seq(i), RockPhase.Moving, now, qs, PlayerRole.None);
                        }
                        break;
                    }
                    case RockPhase.Held:
                        block = true;
                        // 버티던 PC가 끊겨 놓기를 못 보내도 한계 시간이 지나면 다시 굴러간다
                        if (t > c.maxHoldDuration + 0.5f) { RockNow(i, now, out _, out float hs, out _); s.SetRock(i, s.Seq(i), RockPhase.Moving, now, hs, PlayerRole.None); }
                        break;
                    case RockPhase.Dropping:
                    case RockPhase.PushedRight:
                    case RockPhase.PushedLeft:
                        if (t > 6f || !RockNow(i, now, out _, out _, out _)) s.SetRock(i, s.Seq(i), RockPhase.Wait, now, 0f, PlayerRole.None);
                        break;
                    case RockPhase.Shattered:
                        s.SetRock(i, s.Seq(i), RockPhase.Wait, now, 0f, PlayerRole.None);
                        break;
                }
            }

            // 쉬는 틈은 파트너가 밀어 떨어뜨렸을 때만 생긴다 (위 요청 처리). 혼자 버티다 놓거나 가드 브레이크로 풀리면 쉬지 않는다 (혼자 악용 방지)

            // 새 돌: 근처에 사람이 있고, 아무도 안 버티고, 들어오는 돌이 없고, 간격이 지났을 때
            if (!anyone && Time.time - lastSeenPlayers > c.idleTimeout) return;
            if (block || entering || now < gapUntil || now - lastSpawnAt < interval) return;
            for (int i = 0; i < n; i++)
            {
                if (Busy(s.Phase(i))) continue;
                if (!anyone) return;
                s.SetRock(i, ++seqCounter, RockPhase.Telegraph, now, 0f, PlayerRole.None);
                lastSpawnAt = now;
                return;
            }
        }

        // 내 앞(아래쪽, s가 더 큰 쪽)에서 가장 가까운 멈춘 돌
        int BlockerAhead(IRockfallState s, int self, float selfS, double now, out float leadS)
        {
            int best = -1; leadS = float.MaxValue;
            for (int j = 0; j < s.SlotCount; j++)
            {
                if (j == self || !Blocking(s.Phase(j))) continue;
                if (!RockNow(j, now, out _, out float js, out _)) continue;
                if (js <= selfS) continue;
                if (js < leadS) { leadS = js; best = j; }
            }
            return best;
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

        // 회피 지점 한 명 제한: 내 캐릭터가 막 들어온 회피 지점에 다른 사람이 이미 있으면 길 쪽으로 밀어낸다 (각 PC가 자기 캐릭터만)
        readonly Dictionary<PlayerController, int> inAlcove = new Dictionary<PlayerController, int>();
        readonly Dictionary<PlayerController, float> fullMsgUntil = new Dictionary<PlayerController, float>();

        int GateAlcove(PlayerController p, int k)
        {
            inAlcove.TryGetValue(p, out int was);
            if (!inAlcove.ContainsKey(p)) was = -1;
            if (k < 0 || !alcoveOneAtATime || was == k || p.IsSeated || p.IsDead) { inAlcove[p] = k; return k; }
            // 경사로 끝 밖(출발 지점)은 두 사람이 같이 서는 자리라 제한 없음
            if (SOf(alcoves[order[k]].position) > L - 0.5f) { inAlcove[p] = k; return k; }
            bool taken = false;
            foreach (var o in PlayerController.All)
            {
                if (o == null || o == p || o.IsDead) continue;
                if (AlcoveIndexAt(o.transform.position) == k) { taken = true; break; }
            }
            if (!taken) { inAlcove[p] = k; return k; }
            // 이미 누가 있음 → 회피 지점 가장자리 바깥, 길 쪽으로 밀어냄
            var c = alcoves[order[k]].position;
            var onPath = TopPos + Down * SOf(c);
            var toPath = onPath - c; toPath.y = 0f;
            if (toPath.sqrMagnitude < 1e-4f) { toPath = p.transform.position - c; toPath.y = 0f; }
            toPath = toPath.sqrMagnitude > 1e-4f ? toPath.normalized : -Side;
            var outPos = c + toPath * (alcoveRadius + 0.5f);
            outPos.y = p.transform.position.y;
            p.Teleport(outPos, p.transform.rotation);
            fullMsgUntil[p] = Time.time + 1.2f;
            inAlcove[p] = -1;
            return -1;
        }

        int AlcoveIndexAt(Vector3 pos)
        {
            for (int i = 0; i < order.Length; i++)
            {
                var d = pos - alcoves[order[i]].position;
                if (Mathf.Abs(d.y) > 1.8f) continue;
                d.y = 0f;
                if (d.magnitude <= alcoveRadius) return i;
            }
            return -1;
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

        // 막지 않은 사람이 돌에 맞았는가. 굴러가는 중에는 길 폭 전체 + 길 밖 edgeHitMargin까지 막는다 (돌 판정 우선)
        bool RockHits(Vector3 pos, Vector3 rockPos, float rockS, RockPhase ph)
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

        // 돌 옆에 나란히 서 있어 밀 수 있는지. sign = 미는 방향 (+1 = +Side 쪽)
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

        // 내 앞에서 굴러오는 돌 중 가장 가까운 것 (버티기 대상)
        int NearestIncoming(IRockfallState s, PlayerController p, double now, out float gap, out float rockS)
        {
            int best = -1; gap = float.MaxValue; rockS = 0f;
            for (int i = 0; i < s.SlotCount; i++)
            {
                if (s.Phase(i) != RockPhase.Moving) continue;
                if (!RockNow(i, now, out _, out float rs, out _)) continue;
                float g = GapToRock(p, rs);
                if (g < -0.5f || g >= gap) continue;
                gap = g; best = i; rockS = rs;
            }
            return best;
        }

        void UpdateLocalPlayers(IRockfallState s, double now)
        {
            var c = Cfg;
            int n = s.SlotCount;
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal) continue;
                int k = GateAlcove(p, AlcoveOf(p));
                if (fullMsgUntil.TryGetValue(p, out float fm) && Time.time < fm) InteractPrompt.Show(p, p.transform.position + Vector3.up * 2.3f, alcoveFullLabel);
                var rdr = p.GetComponent<PlayerInputReader>();
                bool eNow = rdr != null && rdr.InteractHeld && !PlayerInputReader.Blocked;
                prevInteract.TryGetValue(p, out bool ePrev);
                prevInteract[p] = eNow;
                if (!eNow) needRepress.Remove(p);
                var role = RoleOf(p);

                if (stunUntil.TryGetValue(p, out float su) && Time.time >= su) stunUntil.Remove(p);

                if (pushes.ContainsKey(p)) { UpdatePush(p, s, now); continue; }
                if (guards.ContainsKey(p)) { UpdateGuard(p, s, now); continue; }

                var pos = p.transform.position;
                bool free = !p.IsDead && !p.IsSeated && !p.IsHanging && !stunUntil.ContainsKey(p);

                // 파트너가 버티고 있는 돌 옆(회피 지점)에서만 '밀어 떨어뜨리기 (E)'
                int shoveSlot = -1; int shoveSign = 0; Vector3 shovePos = Vector3.zero;
                if (free)
                    for (int i = 0; i < n && shoveSlot < 0; i++)
                    {
                        if (s.Phase(i) != RockPhase.Held || s.Holder(i) == PlayerRole.None || s.Holder(i) == role) continue;
                        if (!RockNow(i, now, out var rp, out float rs, out _)) continue;
                        if (CanShove(p, rp, rs, out int sg)) { shoveSlot = i; shoveSign = sg; shovePos = rp; }
                    }
                shoveReady[p] = shoveSlot >= 0;
                if (shoveSlot >= 0)
                {
                    InteractPrompt.Show(p, p.transform.position + Vector3.up * 2.3f, shoveLabel);
                    if (eNow && !ePrev && Time.time >= shoveSentUntil)
                    {
                        shoveSentUntil = Time.time + 0.5f;
                        s.RequestPushOff(shoveSlot, role, s.Seq(shoveSlot), shoveSign);
                        var face = shovePos - pos; face.y = 0f;
                        if (face.sqrMagnitude > 0.01f) p.Teleport(pos, Quaternion.LookRotation(face.normalized, Vector3.up));
                        FireTrigger(p, RockShoveHash);
                    }
                    approaching[p] = false;
                    continue;
                }

                // 돌이 다가오면 '버티기 (E 홀드)' 안내. E를 누르고 있으면 버티기 자세
                bool near = false;
                if (k < 0 && free && HeldSlotOf(role) < 0)
                {
                    NearestIncoming(s, p, now, out float gap, out _);
                    near = gap <= c.promptDistance;
                }
                approaching[p] = near;
                if (near)
                {
                    InteractPrompt.Show(p, p.transform.position + Vector3.up * 2.3f, braceLabel);
                    if (eNow && !needRepress.Contains(p)) { StartGuard(p); continue; } // E 한 번에 돌 하나 (2026-12-09 KJ)
                }

                // 맞음 (막지 않음). 회피 지점 안·잠깐 무적·매달림이면 안 맞는다
                if (k >= 0 || p.IsDead || p.IsSeated || p.IsHanging) continue;
                if (hitUntil.TryGetValue(p, out float hu) && Time.time < hu) continue;
                for (int i = 0; i < n; i++)
                {
                    var ph = s.Phase(i);
                    if (ph != RockPhase.Moving && ph != RockPhase.Falling) continue;
                    if (!RockNow(i, now, out var rp, out float rs, out _)) continue;
                    if (!RockHits(pos, rp, rs, ph)) continue;
                    hitUntil[p] = Time.time + c.hitCooldown;
                    StartPush(p, i, s.Seq(i));
                    PlayAt(impactClip, "sfx_s1_stone_hit", rp, 0.9f);
                    PlayerHit?.Invoke(p);
                    break;
                }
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

        void UpdateGuard(PlayerController p, IRockfallState s, double now)
        {
            var g = guards[p];
            var c = Cfg;
            var role = RoleOf(p);
            var reader = p.GetComponent<PlayerInputReader>();
            bool held = reader != null && reader.InteractHeld;
            bool dodge = (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame) || (Gamepad.current != null && Gamepad.current.buttonSouth.wasPressedThisFrame);

            if (!g.holding)
            {
                // 대기 자세: 가장 가까운 굴러오는 돌이 닿을 거리에 오면 붙잡기 요청
                if (!held || p.IsDead) { EndGuard(p, false, false); return; }
                int k = NearestIncoming(s, p, now, out float gap, out _);
                if (k >= 0 && gap <= c.blockCatchRadius)
                {
                    g.slot = k; g.seq = s.Seq(k);
                    s.RequestHold(k, role, g.seq);
                    g.holding = true;
                    g.since = Time.time;
                }
                else if (k < 0 || gap > c.promptDistance + 2f) { if (Time.time - g.since > 1.5f) EndGuard(p, false, false); }
                return;
            }

            bool iHold = g.slot >= 0 && s.Seq(g.slot) == g.seq && s.Phase(g.slot) == RockPhase.Held && s.Holder(g.slot) == role;
            if (iHold)
            {
                RockNow(g.slot, now, out _, out float rockS, out _);
                if (g.carrier == null)
                {
                    g.carrier = new GameObject("RockHold_" + p.name).transform;
                    g.carrier.SetParent(transform, true);
                    g.carrier.rotation = Quaternion.LookRotation(-DownFlat, Vector3.up);
                    g.lat = Mathf.Clamp(LatOf(p.transform.position), -pathWidth * 0.5f + 0.4f, pathWidth * 0.5f - 0.4f);
                    g.carrier.position = TopPos + Down * (rockS + c.rockRadius - 0.1f) + Side * g.lat;
                    p.SetSeat(g.carrier, false);
                    FireTrigger(p, RockBlockHitHash);
                    hitStopUntil = Time.time + c.catchHitStop;
                    Spawn(deflectVfx, LanePoint(s.PhaseS(g.slot)) + DownFlat * c.rockRadius, new Color(0.6f, 0.5f, 0.4f), 2f);
                    PlayAt(deflectClip, "sfx_s1_rockfall_shove", p.transform.position, 1f);
                    if (catchImpulse != null) catchImpulse.GenerateImpulse();
                }
                // 돌이 점점 밀고 내려감 → 버티는 사람도 같이 밀려남
                if (Time.time >= hitStopUntil) g.carrier.position = TopPos + Down * (rockS + c.rockRadius - 0.1f) + Side * g.lat;
                float left = c.maxHoldDuration - (float)(now - s.PhaseStart(g.slot));
                if (left <= 0f) { int slot = g.slot, seq = g.seq; s.RequestRelease(slot, role, seq, true); EndGuard(p, false, true); StartPush(p, slot, seq); return; } // 가드 브레이크
                if (dodge || p.IsDead) { s.RequestRelease(g.slot, role, g.seq, false); EndGuard(p, !p.IsDead, false); return; } // 스페이스 → 옆으로 비킴
                if (!held)
                {
                    // E를 뗌 → 돌이 다시 굴러가며 그대로 밀고 내려간다 (통과 금지, 2026-12-09 KJ)
                    int slot = g.slot, seq = g.seq;
                    s.RequestRelease(slot, role, seq, false);
                    EndGuard(p, false, false);
                    hitUntil[p] = Time.time + c.pushTime + c.hitCooldown;
                    StartPush(p, slot, seq);
                    return;
                }
                return;
            }
            // 버티던 돌이 파트너에게 밀려 떨어짐(또는 다른 이유로 끝남) → 바로 자세 풀기 (E를 계속 누르고 있으면 다음 돌을 또 버틸 수 있다)
            if (g.carrier != null) { EndGuard(p, false, false); return; }
            // 아직 응답 전이거나 거절됨(다른 사람이 먼저 붙잡음)
            if (Time.time - g.since > 0.5f) { EndGuard(p, false, false); return; }
            if (!held) EndGuard(p, false, false);
        }

        // dodge = 옆으로 비키며 놓기, guardBreak = 한계 초과 → 돌에 밀려남
        void EndGuard(PlayerController p, bool dodge, bool guardBreak)
        {
            if (!guards.TryGetValue(p, out var g)) return;
            guards.Remove(p);
            if (p == null) return;
            if (g.carrier != null) needRepress.Add(p); // 돌 하나를 붙잡았으면 E를 뗐다 다시 눌러야 다음 돌을 막는다
            SetAnimBool(p, RockBlockHash, false);
            if (g.carrier != null && p.Seat == g.carrier) p.SetSeat(null);
            if (g.carrier != null) Destroy(g.carrier.gameObject);
            p.InputLocked = false;
            var c = Cfg;
            if (dodge)
            {
                float dir = LatOf(p.transform.position) >= 0f ? 1f : -1f;
                p.Teleport(p.transform.position + Side * (dir * c.releaseDodge), Quaternion.LookRotation(-DownFlat, Vector3.up));
                hitUntil[p] = Time.time + c.releaseImmunity;
            }
            else if (guardBreak)
            {
                hitUntil[p] = Time.time + c.pushTime + c.hitCooldown;
                stunUntil[p] = Time.time + c.pushTime + c.guardBreakStun;
                GuardBroken?.Invoke(p);
            }
        }

        // ---------- 밀림 (막지 않고 맞음) ----------
        void StartPush(PlayerController p, int slot, int seq)
        {
            var carrier = new GameObject("RockPush_" + p.name).transform;
            carrier.SetParent(transform, true);
            carrier.position = p.transform.position;
            carrier.rotation = Quaternion.LookRotation(-DownFlat, Vector3.up);
            pushes[p] = new Push { slot = slot, seq = seq, until = Time.time + Cfg.pushTime, lat = Mathf.Clamp(LatOf(p.transform.position), -pathWidth * 0.5f + 0.4f, pathWidth * 0.5f - 0.4f), carrier = carrier };
            p.SetSeat(carrier, false);
            SetAnimBool(p, RockPushedHash, true);
        }

        void UpdatePush(PlayerController p, IRockfallState s, double now)
        {
            var push = pushes[p];
            bool has = RockNow(push.slot, now, out _, out float rs, out var ph);
            bool end = Time.time >= push.until || p.IsDead || p.Seat != push.carrier || s.Seq(push.slot) != push.seq || !has
                       || ph == RockPhase.Dropping || ph == RockPhase.PushedRight || ph == RockPhase.PushedLeft;
            // 돌이 길 끝까지 와서 틈으로 떨어지기 시작 = 같이 밀려 온 사람도 길 끝 너머(틈)로 밀려 나간다
            bool offEdge = has && ph == RockPhase.Dropping && s.Seq(push.slot) == push.seq;
            if (has && (ph == RockPhase.Moving || ph == RockPhase.Held || ph == RockPhase.Queued || ph == RockPhase.Falling))
            {
                float ps = Mathf.Min(L, rs + Cfg.rockRadius + 0.25f);
                push.carrier.position = TopPos + Down * ps + Side * push.lat;
                if (ps >= L) { end = true; offEdge = true; }
            }
            if (end && offEdge && !p.IsDead) EndPushOffEdge(p);
            else if (end) EndPush(p, true);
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
                    // Teleport를 쓰지 않는다: 온라인에서 틱 밖 Teleport는 다음 틱에 다시 적용되며 속도를 0으로 지워
                    // 바로 뒤 Launch(튕김)가 사라진다 → 끝에서 밀려도 안 떨어지던 원인 (2026-12-07). 방향만 맞춘다
                    p.transform.rotation = push.carrier.rotation;
                    // 돌 판정 우선: 돌이 그대로 지나가므로 가까운 가장자리 쪽 옆으로 튕겨 나간다
                    if (tumble)
                    {
                        float dir = push.lat >= 0f ? 1f : -1f;
                        p.Launch(Side * (dir * Cfg.knockbackForce) + DownFlat * (Cfg.knockbackForce * 0.4f) + Vector3.up * Cfg.knockbackUp);
                    }
                }
            }
            if (push.carrier != null) Destroy(push.carrier.gameObject);
        }

        // 길 끝에서 밀림이 끝남: 옆이 아니라 앞(경사로 아랫끝 틈) 쪽으로 밀어낸다. 옆으로 튕기면 끝 근처 땅에 내려앉아 안 떨어지는 자리가 있었다 (2026-12-07)
        void EndPushOffEdge(PlayerController p)
        {
            if (!pushes.TryGetValue(p, out var push)) return;
            EndPush(p, false); // 좌석에서 내림 (위치 = 길 끝 가장자리의 운반체 자리, Teleport 없음)
            if (p.Seat != null) return;
            p.transform.rotation = Quaternion.LookRotation(DownFlat, Vector3.up);
            bool ok = p.Launch(DownFlat * Cfg.endPushSpeed + Vector3.up * Cfg.endPushUp);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Rockfall] {p.name} 길 끝에서 틈으로 밀려남 (Launch {(ok ? "OK" : "실패")})");
#endif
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
                bool blocking = HeldSlotOf(p.Role) >= 0;
                animBlock.TryGetValue(p, out bool prev);
                if (prev == blocking) continue;
                animBlock[p] = blocking;
                SetAnimBool(p, RockBlockHash, blocking);
                if (blocking) FireTrigger(p, RockBlockHitHash);
            }
        }

        // =====================================================================
        // 돌 그리기 · 연출 (칸마다)
        // =====================================================================
        void UpdateRockViews(IRockfallState s, double now)
        {
            EnsureViews(s.SlotCount);
            bool stop = Time.time < hitStopUntil; // 붙잡는 순간 멈칫
            for (int i = 0; i < s.SlotCount; i++)
            {
                var ph = s.Phase(i);
                if (s.Seq(i) != seenSeq[i] || ph != seenPhase[i])
                {
                    OnSlotChanged(s, i, ph);
                    if (s.Seq(i) != seenSeq[i]) PickVariant(i, s.Seq(i));
                    seenSeq[i] = s.Seq(i);
                    seenPhase[i] = ph;
                }

                // 예고: 윗 지점 그림자가 커짐
                bool tele = ph == RockPhase.Telegraph || ph == RockPhase.Falling;
                var sh = shadowViews[i];
                if (sh.gameObject.activeSelf != tele) sh.gameObject.SetActive(tele);
                if (tele)
                {
                    float total = Cfg.telegraphDuration + FallDuration;
                    float tt = (float)(now - s.PhaseStart(i));
                    float k = ph == RockPhase.Telegraph ? tt / total : (Cfg.telegraphDuration + tt) / total;
                    float d = Mathf.Lerp(0.4f, Cfg.rockRadius * 2.2f, Mathf.Clamp01(k));
                    var ip = TopImpact;
                    sh.position = new Vector3(ip.x, SurfaceY(LandS) + 0.05f, ip.z);
                    sh.localScale = new Vector3(d, 0.01f, d);
                }

                if (stop) continue;
                var view = rockViews[i];
                bool show = RockNow(i, now, out var pos, out _, out _);
                if (view.gameObject.activeSelf != show) view.gameObject.SetActive(show);
                if (!show) continue;
                var prev = view.position;
                view.position = pos;
                lastRockPos[i] = pos;
                if (ph == RockPhase.Moving || ph == RockPhase.Dropping || ph == RockPhase.PushedRight || ph == RockPhase.PushedLeft)
                {
                    var d = pos - prev; d.y = 0f;
                    float moved = d.magnitude;
                    if (moved > 1e-4f && moved < 5f) view.Rotate(Vector3.Cross(Vector3.up, d / moved), moved / Mathf.Max(0.1f, Cfg.rockRadius) * Mathf.Rad2Deg, Space.World);
                }
                else if (ph == RockPhase.Falling) view.Rotate(Vector3.right, 360f * Time.deltaTime, Space.Self);
            }
        }

        // 인스펙터에 지정한 클립이 있으면 그걸, 없으면 06_Sound 파일(없으면 임시음)
        static void PlayAt(AudioClip custom, string soundName, Vector3 at, float volume)
        {
            // 낙석은 산 위에서 떨어지므로 멀리서도 들려야 한다 (선형 감쇠: 12m까지 최대, 140m에서 0)
            if (custom != null) GameAudio.PlayAt(soundName, at, volume, 1f, custom, 12f, 140f);
            else GameAudio.PlayAt(soundName, at, volume, 1f, TempSfx.Thud, 12f, 140f);
        }

        // 칸의 단계가 바뀐 순간 연출 (모든 PC)
        void OnSlotChanged(IRockfallState s, int i, RockPhase ph)
        {
            var before = seenPhase[i];
            SlotPhaseChanged?.Invoke(i, ph, before);
            switch (ph)
            {
                case RockPhase.Telegraph:
                    Spawn(dustVfx, SourcePos, new Color(0.55f, 0.5f, 0.45f), 2.5f);
                    PlayAt(rumbleClip, "sfx_s1_rockfall_approach", TopPos, 0.6f);
                    break;
                case RockPhase.Moving:
                    if (before == RockPhase.Falling)
                    {
                        Spawn(debrisVfx, TopImpact, new Color(0.5f, 0.45f, 0.4f), 2.5f);
                        PlayAt(impactClip, "sfx_s1_stone_hit", TopImpact, 0.9f);
                    }
                    break;
                case RockPhase.Queued:
                    // 앞 돌에 부딪혀 멈춤: 작게 쿵
                    PlayAt(impactClip, "sfx_s1_stone_hit", lastRockPos[i], 0.5f);
                    break;
                case RockPhase.PushedRight:
                case RockPhase.PushedLeft:
                {
                    float sign = ph == RockPhase.PushedRight ? 1f : -1f;
                    Spawn(deflectVfx, lastRockPos[i] - Side * (sign * Cfg.rockRadius), new Color(0.6f, 0.5f, 0.4f), 2f);
                    PlayAt(deflectClip, "sfx_s1_rockfall_shove", lastRockPos[i], 1f);
                    foreach (var p in PlayerController.All)
                        if (p != null && !p.IsLocal && p.Role == s.Holder(i)) FireTrigger(p, RockShoveHash);
                    RockShoved?.Invoke(s.Holder(i));
                    break;
                }
                case RockPhase.Wait:
                    if (before == RockPhase.Dropping || before == RockPhase.PushedRight || before == RockPhase.PushedLeft)
                    {
                        var splash = new Vector3(lastRockPos[i].x, Cfg.waterY + 0.2f, lastRockPos[i].z);
                        Spawn(splashVfx, splash, new Color(0.75f, 0.9f, 1f), Cfg.rockRadius * 2.5f);
                        PlayAt(splashClip, "sfx_s1_rockfall_splash", splash, 0.8f);
                    }
                    break;
            }
        }

        void EnsureViews(int n)
        {
            if (rockViews != null && rockViews.Length == n) return;
            rockViews = new Transform[n];
            shadowViews = new Transform[n];
            seenSeq = new int[n];
            seenPhase = new RockPhase[n];
            lastRockPos = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                seenSeq[i] = -1;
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
                go.name = "Rock_" + i;
                go.SetActive(false);
                rockViews[i] = go.transform;

                var sh = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Destroy(sh.GetComponent<Collider>());
                sh.name = "RockShadow_" + i;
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
                shadowViews[i] = sh.transform;
            }
        }

        // 돌 모델에 자식 모양이 여러 개(Rock_A·B·C 등) 있으면 돌 번호마다 하나만 켠다 (모든 PC 같은 모양)
        void PickVariant(int slot, int seq)
        {
            var v = rockViews[slot];
            if (v == null || v.childCount < 2) return;
            int pick = ((seq % v.childCount) + v.childCount) % v.childCount;
            for (int i = 0; i < v.childCount; i++) v.GetChild(i).gameObject.SetActive(i == pick);
            v.rotation = Quaternion.Euler(seq * 47f, seq * 113f, 0f);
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
            var dp = b + DownFlat * Cfg.endDropForward + Vector3.up * Cfg.rockRadius;
            Gizmos.color = new Color(0.3f, 0.6f, 1f);
            Gizmos.DrawWireSphere(dp, Cfg.rockRadius);
            if (alcoves == null) return;
            Gizmos.color = new Color(0.3f, 1f, 0.5f);
            foreach (var t in alcoves) if (t != null) Gizmos.DrawWireSphere(t.position, alcoveRadius);
        }
    }
}
