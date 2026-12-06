using System;
using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // 청상아리 점프 구간 (스테이지1 Z4: Safe_Island_03 → Safe_Island_04 사이 발판).
    // 누가 출발 섬(Safe_Island_03)에 도착하면 시작: 청상아리가 두 섬 사이 발판 중 하나를 골라
    //   예고(그 발판 옆 바다에서 등지느러미가 맴돎) → 물에서 뛰쳐나와 발판 위를 넘어 반대편 바다로 점프한다.
    //   플레이어는 점프 타이밍을 보고 발판을 옮긴다. 상어가 지나갈 때 그 발판 위(공중 포함)에서 몸에 닿으면 물린다.
    // 물림(피격 상태): 그 자리에 붙잡혀 못 움직임 → biteHoldTime 안에 파트너가 가까이 와서 E = 상어를 떼어냄(상어는 바다로)
    //   → 시간이 다 되면 상어가 문 채로 같이 바다로 떨어짐 (낙사 → 체크포인트).
    // 섬 위는 안전. 동굴 출구 ~ 출발 섬 사이는 공격 없음 (SharkSea가 겁주기만 한다).
    // 동기화: 점프 번호·단계·시작 시각·물린 사람·발판 번호·방향 (ISharkAttackState). 방장(오프라인 = 나)이 점프 순서를 정하고,
    //   각 PC는 자기 캐릭터가 상어에 닿으면 '물림', 도우면 '떼어내기'를 요청한다. 물린 사람의 붙잡힘·끌려감은 그 사람 PC가 한다.
    public class SharkAttackZone : MonoBehaviour
    {
        [Header("구간")]
        [Tooltip("출발 안전 섬. 누가 여기 도착하면 점프가 시작된다 (섬 위는 안전)")]
        [SerializeField] Transform fromIsland;
        [Tooltip("도착 안전 섬 (섬 위는 안전)")]
        [SerializeField] Transform toIsland;
        [Tooltip("점프가 넘어가는 발판 묶음 (선택). 비우면 두 섬 사이에 놓인 숨겨진 발판(RevealablePlatform)을 Play 시작 때 자동으로 찾는다")]
        [SerializeField] Transform[] platformGroups;
        [Tooltip("자동 찾기: 두 섬을 잇는 선에서 옆으로 이 거리(m) 안의 발판")]
        [SerializeField, Min(1f)] float laneHalfWidth = 20f;
        [Tooltip("섬 충돌체 범위에서 수평으로 이만큼(m) 더 넓게 섬 위(안전)로 본다")]
        [SerializeField, Min(0f)] float safeMargin = 0.5f;
        [Tooltip("섬에 충돌체가 없을 때만: 섬 가운데에서 이 거리(m) 안은 섬 위")]
        [SerializeField, Min(0f)] float safeRadius = 7f;
        [Tooltip("발판 가장자리에서 수평으로 이만큼(m)까지 구간 안으로 본다 (발판 사이 점프 중 포함)")]
        [SerializeField, Min(0f)] float platformMargin = 2.6f;
        [Tooltip("물 표면 높이 (y)")]
        [SerializeField] float waterY = -13f;

        [Header("점프 순서")]
        [Tooltip("출발 섬에 도착한 뒤 첫 점프 예고까지 (초)")]
        [SerializeField, Min(0f)] float firstDelay = 1.5f;
        [Tooltip("점프와 다음 예고 사이 쉬는 시간 범위 (초)")]
        [SerializeField] Vector2 restRange = new Vector2(0.6f, 1.8f);
        [Tooltip("예고 시간 (초): 점프할 발판 옆 바다에서 지느러미가 맴돈다")]
        [SerializeField, Min(0.2f)] float telegraphTime = 1.1f;
        [Tooltip("물에서 나와 발판을 넘어 반대편 바다에 들어가기까지 (초)")]
        [SerializeField, Min(0.4f)] float leapTime = 1.6f;
        [Tooltip("점프 자리를 사람 가까운 발판 몇 개 중에서 고를지")]
        [SerializeField, Range(1, 6)] int pickNearest = 3;
        [Tooltip("물린 뒤·떼어낸 뒤 다음 점프까지 쉬는 시간 (초)")]
        [SerializeField, Min(0f)] float cooldown = 3f;

        [Header("물림 · 떼어내기")]
        [Tooltip("상어 몸(코~꼬리 선)에서 이 거리(m) 안에 몸 중심이 들어오면 물림")]
        [SerializeField, Min(0.2f)] float hitRadius = 0.9f;
        [Tooltip("물린 채로 버티는 시간 (초) = n초. 이 안에 파트너가 떼어내지 못하면 같이 바다로 떨어진다")]
        [SerializeField, Min(0.5f)] float biteHoldTime = 4f;
        [Tooltip("문 채로 바다까지 떨어지는 시간 (초)")]
        [SerializeField, Min(0.3f)] float dragTime = 1.4f;
        [Tooltip("떼어낸 상어가 바다로 떨어지는 시간 (초)")]
        [SerializeField, Min(0.3f)] float fallTime = 1.2f;
        [Tooltip("물린 파트너와 이 거리(m, 수평) 안이면 E로 떼어낼 수 있다")]
        [SerializeField, Min(0.5f)] float helpRadius = 2.6f;
        [SerializeField] string helpLabel = "청상아리 떼어내기 (E)";

        [Header("상어 모양")]
        [Tooltip("점프하는 상어 모양 (루트 = 몸 중심, 자식 Tail). 앞 = +Z")]
        [SerializeField] GameObject sharkPrefab;
        [Tooltip("크기 배율 (모델 길이 약 3m)")]
        [SerializeField, Min(0.2f)] float sharkScale = 1.2f;
        [Tooltip("발판에서 수평으로 이 거리(m) 떨어진 바다에서 나와 반대편 같은 거리로 들어간다")]
        [SerializeField, Min(1f)] float leapDistance = 8f;
        [Tooltip("발판 윗면 위로 몸 중심이 지나가는 높이 (m). 서 있는 사람·점프한 사람 모두 닿는 높이")]
        [SerializeField] float leapApex = 1f;
        [Tooltip("물기·물보라 (선택, 비우면 임시)")]
        [SerializeField] GameObject biteVfx, splashVfx;
        [Tooltip("무는 소리 / 물에 빠짐 (선택, 비우면 임시음)")]
        [SerializeField] AudioClip biteClip, splashClip;

        // UI·연출용 (각 PC)
        public event Action<PlayerRole> Bit;
        public event Action<PlayerRole> Freed;
        public event Action<PlayerRole> DraggedDown;
        /// <summary>점프 단계가 바뀔 때마다 한 번 (Telegraph·Leap·Bitten·Dragged·Released·Idle, 각 PC). 연출용</summary>
        public event Action<SharkPhase> PhaseChanged;

        // ---------- 연출용 읽기 (연출 세션 SharkAttackFx) ----------
        /// <summary>지금 단계</summary>
        public SharkPhase CurrentPhase => S != null ? S.Phase : SharkPhase.Idle;
        /// <summary>점프할 발판 윗면 가운데 (월드)</summary>
        public Vector3 CurrentSpot { get { var sp = Spots(); var s = S; return s != null && s.Spot >= 0 && s.Spot < sp.Count ? sp[s.Spot] : transform.position; } }
        /// <summary>점프 방향: 발판에서 이 방향 바다에서 나와 반대편(-)으로 들어간다</summary>
        public Vector3 CurrentDir => Dir(S != null ? S.Angle : 0f);
        /// <summary>물린 사람 (Bitten 이후)</summary>
        public PlayerRole CurrentTarget => S != null ? S.Target : PlayerRole.None;
        public float WaterY => waterY;
        public float LeapDistance => leapDistance;
        public float LeapTime => leapTime;
        public float TelegraphTime => telegraphTime;
        /// <summary>지금 점프 상어 위치 (안 보이면 마지막 위치)</summary>
        public Vector3 SharkPosition => shark != null && shark.gameObject.activeSelf ? shark.position : lastSharkPos;
        /// <summary>물에서 나오는 자리 / 들어가는 자리 (수면 높이)</summary>
        public Vector3 LeapEntryPoint { get { var c = CurrentSpot; return new Vector3(c.x, waterY, c.z) + CurrentDir * leapDistance; } }
        public Vector3 LeapExitPoint { get { var c = CurrentSpot; return new Vector3(c.x, waterY, c.z) - CurrentDir * leapDistance; } }

        [Header("기본 이펙트 (연출 세션 연출과 겹치면 끈다)")]
        [Tooltip("끄면 점프 시작·입수 물보라, 물기·떼어내기 임시 이펙트와 소리를 이 스크립트가 직접 내지 않는다")]
        [SerializeField] bool playDefaultFx = true;

        static readonly int BittenHash = Animator.StringToHash("SharkBitten");
        static readonly int BiteHash = Animator.StringToHash("SharkBite");
        static readonly int ShoveHash = Animator.StringToHash("RockShove");

        ISharkAttackState net;
        bool netResolved;
        readonly LocalSharkAttackState local = new LocalSharkAttackState();
        ISharkAttackState S
        {
            get
            {
                if (!GameServices.IsOnline) return local;
                if (!netResolved) { netResolved = true; net = GetComponent<ISharkAttackState>(); }
                return net != null && net.Ready ? net : null;
            }
        }

        static double Now => SwitchStates.Now;

        // 권한 PC
        float armedSince = -1f;
        float nextRest;

        // 내 캐릭터
        sealed class Hold { public int seq; public Transform carrier; public Vector3 from; public bool dragging; public float dragStart; }
        readonly Dictionary<PlayerController, Hold> holds = new Dictionary<PlayerController, Hold>();
        readonly Dictionary<PlayerController, bool> prevInteract = new Dictionary<PlayerController, bool>();
        readonly Dictionary<PlayerController, bool> remoteBitten = new Dictionary<PlayerController, bool>();
        readonly Dictionary<PlayerController, Animator> animators = new Dictionary<PlayerController, Animator>();
        float helpSentUntil;
        int biteSentSeq = -1;
        bool localHelpReady;

        // 상어 모양
        Transform shark, sharkTail;
        SharkSwimDriver sharkDriver;
        Quaternion tailBase;
        int seenSeq = -1;
        SharkPhase seenPhase = SharkPhase.Idle;
        Vector3 anchorTarget;
        Vector3 lastSharkPos;
        Quaternion lastSharkRot = Quaternion.identity;
        bool splashed;

        // ---------- 조회 (UI) ----------
        public bool Armed { get; private set; }
        public bool LocalBitten { get { var me = LocalPlayer(); return me != null && S != null && S.Phase == SharkPhase.Bitten && S.Target == RoleOf(me); } }
        public bool LocalCanHelp => localHelpReady;
        /// <summary>내가 아닌 사람(파트너)이 물려 있다</summary>
        public bool PartnerBitten { get { var me = LocalPlayer(); return me != null && S != null && S.Phase == SharkPhase.Bitten && S.Target != PlayerRole.None && S.Target != RoleOf(me); } }
        public bool LocalInArena { get { var me = LocalPlayer(); return me != null && InArena(me.transform.position); } }
        public float BiteRemaining => S != null && S.Phase == SharkPhase.Bitten ? Mathf.Max(0f, biteHoldTime - (float)(Now - S.PhaseStart)) : 0f;
        public float BiteHoldTime => biteHoldTime;

        Vector3 Dir(float angle) => Quaternion.Euler(0f, angle, 0f) * Vector3.forward;

        static PlayerRole RoleOf(PlayerController p)
        {
            var r = p.Role;
            if (r == PlayerRole.None && !GameServices.IsOnline) r = PlayerRole.A_Red;
            return r;
        }

        static PlayerController LocalPlayer()
        {
            foreach (var p in PlayerController.All) if (p != null && p.IsLocal) return p;
            return null;
        }

        static PlayerController PlayerOf(PlayerRole role)
        {
            if (role == PlayerRole.None) return null;
            foreach (var p in PlayerController.All) if (p != null && RoleOf(p) == role) return p;
            return null;
        }

        // ---------- 구간 ----------
        // 점프 자리 = 발판 윗면 가운데 (모든 PC가 같은 순서)
        List<Vector3> spots;
        List<Vector3> Spots()
        {
            if (spots != null && Application.isPlaying) return spots;
            spots = new List<Vector3>();
            // 발판 = 밟으면 반응하는 StepFx가 붙은 오브젝트 (숨겨진 발판·일반 발판 Platform_Common 모두)
            var list = new List<StepFx>();
            if (platformGroups != null && platformGroups.Length > 0)
            {
                foreach (var g in platformGroups) if (g != null) list.AddRange(g.GetComponentsInChildren<StepFx>(true));
            }
            else if (fromIsland != null && toIsland != null)
            {
                // 자동: 두 섬 사이(잇는 선 옆 laneHalfWidth 안)에 놓인 발판 전부
                foreach (var fx in FindObjectsByType<StepFx>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (BetweenIslands(fx.transform.position)) list.Add(fx);
            }
            foreach (var fx in list)
            {
                // 이 발판 자신의 충돌체만 (안에 든 다른 발판 것은 빼기)
                bool any = false; var b = new Bounds(fx.transform.position, Vector3.zero);
                foreach (var c in fx.GetComponentsInChildren<Collider>(true))
                {
                    if (c.GetComponentInParent<StepFx>() != fx) continue;
                    if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
                }
                if (!any || b.size.x > 10f || b.size.z > 10f) continue; // 큰 땅은 발판 아님
                spots.Add(new Vector3(b.center.x, b.max.y, b.center.z));
            }
            // 발판 번호를 모든 PC가 같게: 출발 섬 → 도착 섬 순서로 정렬
            spots.Sort((a, b) => { int c = Along(a).CompareTo(Along(b)); return c != 0 ? c : a.x.CompareTo(b.x); });
            return spots;
        }

        float Along(Vector3 p)
        {
            if (fromIsland == null || toIsland == null) return p.z;
            var a = fromIsland.position; var ab = toIsland.position - a; ab.y = 0f;
            return Vector3.Dot(p - a, ab) / Mathf.Max(0.01f, ab.sqrMagnitude);
        }

        bool BetweenIslands(Vector3 pos)
        {
            float t = Along(pos);
            if (t <= 0f || t > 1.05f) return false;
            var a = fromIsland.position; var ab = toIsland.position - a; ab.y = 0f;
            var onLine = a + ab * t;
            return new Vector2(pos.x - onLine.x, pos.z - onLine.z).magnitude <= laneHalfWidth && !OnIsland(fromIsland, pos) && !OnIsland(toIsland, pos);
        }

        // 두 섬 사이 발판 위·근처 (섬 위는 아님)
        public bool InZone(Vector3 pos)
        {
            // 출발 섬보다 앞(동굴 출구 쪽)은 절대 공격 구간이 아니다
            if (fromIsland != null && toIsland != null && Along(pos) <= 0f) return false;
            if (OnIsland(fromIsland, pos) || OnIsland(toIsland, pos)) return false;
            foreach (var sp in Spots())
            {
                var d = pos - sp;
                if (Mathf.Abs(d.x) <= 1.3f + platformMargin && Mathf.Abs(d.z) <= 1.3f + platformMargin && d.y > -4f && d.y < 6f) return true;
            }
            return false;
        }

        // 출발 섬 위 또는 구간 안 = 점프가 돌아가는 곳
        public bool InArena(Vector3 pos)
        {
            if (fromIsland != null && OnIsland(fromIsland, pos) && pos.y > waterY + 3f) return true;
            return InZone(pos);
        }

        readonly Dictionary<Transform, Rect> islandRects = new Dictionary<Transform, Rect>();
        bool OnIsland(Transform island, Vector3 pos)
        {
            if (island == null) return false;
            if (!islandRects.TryGetValue(island, out var r))
            {
                bool any = false; var b = new Bounds();
                foreach (var c in island.GetComponentsInChildren<Collider>())
                {
                    if (c.isTrigger) continue;
                    if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
                }
                r = any ? Rect.MinMaxRect(b.min.x - safeMargin, b.min.z - safeMargin, b.max.x + safeMargin, b.max.z + safeMargin)
                        : new Rect(island.position.x - safeRadius, island.position.z - safeRadius, safeRadius * 2f, safeRadius * 2f);
                if (Application.isPlaying) islandRects[island] = r;
            }
            return r.Contains(new Vector2(pos.x, pos.z));
        }

        void Start()
        {
            if (sharkPrefab != null)
            {
                var go = Instantiate(sharkPrefab, transform);
                go.name = "JumpShark";
                go.transform.localScale = Vector3.one * sharkScale;
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
                shark = go.transform;
                sharkTail = shark.Find("Tail");
                sharkDriver = go.GetComponent<SharkSwimDriver>();
                if (sharkTail != null) tailBase = sharkTail.localRotation;
                go.SetActive(false);
            }
        }

        void OnDisable()
        {
            foreach (var kv in holds) EndHold(kv.Key, kv.Value, true);
            holds.Clear();
        }

        void Update()
        {
            var s = S;
            if (s == null) return;
            double now = Now;
            Armed = false;
            foreach (var p in PlayerController.All) if (p != null && !p.IsDead && InArena(p.transform.position)) { Armed = true; break; }
            if (s.HasAuthority) UpdateAuthority(s, now);
            UpdateLocalPlayers(s, now);
            UpdateView(s, now);
        }

        // ---------- 권한 PC ----------
        void UpdateAuthority(ISharkAttackState s, double now)
        {
            if (Armed) { if (armedSince < 0f) armedSince = Time.time; }
            else armedSince = -1f;

            while (s.TakeRequest(out var role, out int seq, out int kind))
            {
                if (seq != s.Seq) continue;
                if (kind == 1 && s.Phase == SharkPhase.Leap)
                {
                    s.SetAttack(s.Seq, SharkPhase.Bitten, now, role, s.Spot, s.Angle); // 먼저 닿은 한 사람
                    return;
                }
                if (kind == 2 && s.Phase == SharkPhase.Bitten && role != s.Target)
                {
                    var hp = PlayerOf(role); var tp = PlayerOf(s.Target);
                    if (hp == null || tp == null || hp.IsDead) continue;
                    var d = hp.transform.position - tp.transform.position;
                    if (new Vector2(d.x, d.z).magnitude > helpRadius + 1.5f || Mathf.Abs(d.y) > 3.5f) continue; // 지연 여유
                    s.SetAttack(s.Seq, SharkPhase.Released, now, s.Target, s.Spot, s.Angle);
                    return;
                }
            }

            float t = (float)(now - s.PhaseStart);
            var target = PlayerOf(s.Target);
            switch (s.Phase)
            {
                case SharkPhase.Telegraph:
                    if (t >= telegraphTime) s.SetAttack(s.Seq, SharkPhase.Leap, now, PlayerRole.None, s.Spot, s.Angle);
                    break;
                case SharkPhase.Leap:
                    if (t >= leapTime) GoIdle(s, now, UnityEngine.Random.Range(restRange.x, restRange.y));
                    break;
                case SharkPhase.Bitten:
                    if (target == null || target.IsDead) { s.SetAttack(s.Seq, SharkPhase.Released, now, s.Target, s.Spot, s.Angle); break; }
                    if (t >= biteHoldTime) s.SetAttack(s.Seq, SharkPhase.Dragged, now, s.Target, s.Spot, s.Angle);
                    break;
                case SharkPhase.Dragged:
                    if (t >= dragTime) GoIdle(s, now, cooldown);
                    break;
                case SharkPhase.Released:
                case SharkPhase.Missed:
                    if (t >= fallTime) GoIdle(s, now, cooldown);
                    break;
                default: // Idle
                    if (!Armed || Time.time - armedSince < firstDelay || t < nextRest) break;
                    int spot = PickSpot();
                    if (spot < 0) break;
                    s.SetAttack(s.Seq + 1, SharkPhase.Telegraph, now, PlayerRole.None, spot, PickLeapAngle(Spots()[spot]));
                    break;
            }
        }

        void GoIdle(ISharkAttackState s, double now, float rest)
        {
            nextRest = rest;
            s.SetAttack(s.Seq, SharkPhase.Idle, now, PlayerRole.None, s.Spot, s.Angle);
        }

        // 구간 안·출발 섬 위 사람에게 가까운 발판 몇 개 중 무작위
        int PickSpot()
        {
            var sp = Spots();
            if (sp.Count == 0) return -1;
            var dist = new List<KeyValuePair<float, int>>();
            for (int i = 0; i < sp.Count; i++)
            {
                float best = float.MaxValue;
                foreach (var p in PlayerController.All)
                {
                    if (p == null || p.IsDead || !InArena(p.transform.position)) continue;
                    var d = p.transform.position - sp[i]; d.y = 0f;
                    best = Mathf.Min(best, d.magnitude);
                }
                dist.Add(new KeyValuePair<float, int>(best, i));
            }
            dist.Sort((a, b) => a.Key.CompareTo(b.Key));
            return dist[UnityEngine.Random.Range(0, Mathf.Min(pickNearest, dist.Count))].Value;
        }

        // 발판을 가로지르는 점프 방향: 양쪽 다 섬·절벽에 막히지 않는 방향 (발판·사람은 무시)
        float PickLeapAngle(Vector3 spot)
        {
            float start = UnityEngine.Random.value * 360f;
            for (int i = 0; i < 12; i++)
            {
                float ang = start + i * 30f;
                if (Clear(spot, Dir(ang)) && Clear(spot, -Dir(ang))) return ang;
            }
            return start;
        }

        readonly Collider[] overlap = new Collider[8];
        bool Clear(Vector3 spot, Vector3 dir)
        {
            for (int k = 1; k <= 6; k++)
            {
                float f = k / 6f;
                var p = Vector3.Lerp(spot + Vector3.up * leapApex + dir * 2f, new Vector3(spot.x, waterY, spot.z) + dir * leapDistance, f);
                int n = Physics.OverlapSphereNonAlloc(p, 1.3f, overlap, ~0, QueryTriggerInteraction.Ignore);
                for (int j = 0; j < n; j++)
                    if (overlap[j] != null && overlap[j].GetComponentInParent<RevealablePlatform>() == null && overlap[j].GetComponentInParent<PlayerController>() == null) return false;
            }
            return true;
        }

        // ---------- 점프 경로 (모든 PC 같은 계산) ----------
        // k 0→1: 발판 한쪽 바다 → 발판 위 (leapApex 높이) → 반대쪽 바다. 몸 중심 위치와 앞 방향
        void LeapPose(Vector3 spot, float angle, float k, out Vector3 pos, out Vector3 fwd)
        {
            var dir = Dir(angle);
            var a = new Vector3(spot.x, waterY - 1f, spot.z) + dir * leapDistance;
            var b = new Vector3(spot.x, waterY - 1f, spot.z) - dir * leapDistance;
            float h = spot.y + leapApex - (waterY - 1f);
            pos = Vector3.Lerp(a, b, k) + Vector3.up * (h * 4f * k * (1f - k));
            var vel = (b - a) + Vector3.up * (h * 4f * (1f - 2f * k));
            fwd = vel.sqrMagnitude > 1e-4f ? vel.normalized : -dir;
        }

        float BodyHalf => 1.45f * sharkScale;

        // ---------- 내 캐릭터 ----------
        void UpdateLocalPlayers(ISharkAttackState s, double now)
        {
            localHelpReady = false;
            foreach (var p in PlayerController.All)
            {
                if (p == null) continue;
                if (!p.IsLocal)
                {
                    bool bitten = s.Target == RoleOf(p) && (s.Phase == SharkPhase.Bitten || s.Phase == SharkPhase.Dragged);
                    remoteBitten.TryGetValue(p, out bool was);
                    if (bitten != was)
                    {
                        remoteBitten[p] = bitten;
                        SetAnimBool(p, BittenHash, bitten);
                        if (bitten) FireTrigger(p, BiteHash);
                    }
                    continue;
                }

                var role = RoleOf(p);
                var rdr = p.GetComponent<PlayerInputReader>();
                bool eNow = rdr != null && rdr.InteractHeld && !PlayerInputReader.Blocked;
                prevInteract.TryGetValue(p, out bool ePrev);
                prevInteract[p] = eNow;

                holds.TryGetValue(p, out var hold);
                bool targeted = s.Target == role;

                if (targeted && s.Phase == SharkPhase.Bitten && hold == null && !p.IsDead) { StartHold(p, s); continue; }
                if (hold != null)
                {
                    if (hold.seq == s.Seq && s.Phase == SharkPhase.Bitten) { Struggle(hold, s); continue; }
                    if (hold.seq == s.Seq && s.Phase == SharkPhase.Dragged) { UpdateDrag(p, hold, s); continue; }
                    EndHold(p, hold, true); holds.Remove(p);
                    continue;
                }

                // 점프하는 상어 몸에 닿음 → 물림 요청 (한 점프에 한 번)
                if (s.Phase == SharkPhase.Leap && biteSentSeq != s.Seq && !p.IsDead && !p.IsSeated && InZone(p.transform.position))
                {
                    var sp = Spots();
                    if (s.Spot >= 0 && s.Spot < sp.Count)
                    {
                        float k = Mathf.Clamp01((float)(now - s.PhaseStart) / leapTime);
                        LeapPose(sp[s.Spot], s.Angle, k, out var c, out var f);
                        var body = p.transform.position + Vector3.up * 0.8f;
                        if (DistToSegment(body, c - f * BodyHalf, c + f * BodyHalf) <= hitRadius)
                        {
                            biteSentSeq = s.Seq;
                            s.RequestBite(role, s.Seq);
                        }
                    }
                }

                // 파트너가 물림 → 가까이 가서 E
                if (s.Phase == SharkPhase.Bitten && !targeted && !p.IsDead && !p.IsSeated)
                {
                    var tp = PlayerOf(s.Target);
                    if (tp == null) continue;
                    var d = tp.transform.position - p.transform.position;
                    if (new Vector2(d.x, d.z).magnitude > helpRadius || Mathf.Abs(d.y) > 2.5f) continue;
                    localHelpReady = true;
                    InteractPrompt.Show(p, tp.transform.position + Vector3.up * 2.3f, helpLabel);
                    if (eNow && !ePrev && Time.time >= helpSentUntil)
                    {
                        helpSentUntil = Time.time + 0.5f;
                        s.RequestRelease(role, s.Seq);
                        d.y = 0f;
                        if (d.sqrMagnitude > 0.01f) p.Teleport(p.transform.position, Quaternion.LookRotation(d.normalized, Vector3.up));
                        FireTrigger(p, ShoveHash);
                    }
                }
            }
        }

        static float DistToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-5f, ab.sqrMagnitude));
            return Vector3.Distance(p, a + ab * t);
        }

        // 물린 애니(C?_SharkBitten)는 오른다리를 뒤에서 물린 자세 → 상어가 오른발 뒤(뒤쪽 30° 오른쪽)에 오도록 몸을 돌린다
        Quaternion BittenFacing(float angle) => Quaternion.LookRotation(Quaternion.Euler(0f, 30f, 0f) * -Dir(angle), Vector3.up);

        void StartHold(PlayerController p, ISharkAttackState s)
        {
            var pos = p.transform.position;
            if (Physics.Raycast(pos + Vector3.up * 0.3f, Vector3.down, out var hit, 4f, ~0, QueryTriggerInteraction.Ignore)) pos = hit.point;
            var carrier = new GameObject("SharkHold_" + p.name).transform;
            carrier.SetParent(transform, true);
            carrier.position = pos;
            carrier.rotation = BittenFacing(s.Angle);
            holds[p] = new Hold { seq = s.Seq, carrier = carrier, from = pos };
            p.SetSeat(carrier, false);
            p.InputLocked = true;
            SetAnimBool(p, BittenHash, true);
            FireTrigger(p, BiteHash);
        }

        void Struggle(Hold h, ISharkAttackState s)
        {
            if (h.carrier == null) return;
            float w = Mathf.Sin(Time.time * 18f) * 0.04f;
            h.carrier.position = h.from + Dir(s.Angle) * (0.15f + w);
        }

        void UpdateDrag(PlayerController p, Hold h, ISharkAttackState s)
        {
            if (!h.dragging) { h.dragging = true; h.dragStart = Time.time; }
            float k = (Time.time - h.dragStart) / dragTime;
            h.carrier.position = DragPoint(h.from, s.Angle, Mathf.Clamp01(k));
            if (k >= 1f || h.carrier.position.y <= waterY + 0.3f)
            {
                EndHold(p, h, false);
                holds.Remove(p);
                var resp = p.GetComponent<PlayerRespawn>();
                if (resp != null) resp.Kill();
            }
        }

        Vector3 DragPoint(Vector3 from, float angle, float k)
        {
            var dir = Dir(angle);
            float drop = from.y - waterY;
            return from + dir * (leapDistance * 0.7f * k) + Vector3.up * (1.2f * Mathf.Sin(k * Mathf.PI) - drop * k * k);
        }

        void EndHold(PlayerController p, Hold h, bool freed)
        {
            if (p == null) return;
            if (h.carrier != null && p.Seat == h.carrier)
            {
                p.SetSeat(null);
                p.Teleport(h.carrier.position, h.carrier.rotation);
            }
            p.InputLocked = false;
            SetAnimBool(p, BittenHash, false);
            if (!freed) { var a = AnimOf(p); if (a != null) a.Play("Fall", 0, 0f); } // 낙사: 털어내기 건너뜀
            if (h.carrier != null) Destroy(h.carrier.gameObject);
        }

        // ---------- 상어 모양 (모든 PC) ----------
        void UpdateView(ISharkAttackState s, double now)
        {
            if (shark == null) return;
            var target = PlayerOf(s.Target);
            if (s.Seq != seenSeq || s.Phase != seenPhase)
            {
                OnPhaseChanged(s, target);
                seenPhaseJustChanged = true;
                seenSeq = s.Seq;
                seenPhase = s.Phase;
            }

            float t = (float)(now - s.PhaseStart);
            var dir = Dir(s.Angle);
            var sp = Spots();
            var spot = s.Spot >= 0 && s.Spot < sp.Count ? sp[s.Spot] : transform.position;
            var tp = target != null ? target.transform.position : anchorTarget;
            Vector3 pos; Quaternion rot; float tailSpeed = 1.6f, tailAmp = 28f;
            var pose = SharkSwimDriver.Swim; float jaw = -1f;
            bool show = true;

            switch (s.Phase)
            {
                case SharkPhase.Telegraph:
                {
                    // 점프해 나올 자리 근처 바다에서 지느러미가 맴돎 (처음 0.4초는 깊은 곳에서 떠오름)
                    var c = new Vector3(spot.x, waterY, spot.z) + dir * (leapDistance * 0.75f);
                    float r = 3f, ang = s.Angle * Mathf.Deg2Rad + t * 2.6f;
                    pos = c + new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * r;
                    pos.y = waterY - Mathf.Lerp(5f, 0.45f, Mathf.Clamp01(t / 0.4f));
                    var tangent = new Vector3(Mathf.Cos(ang), 0f, -Mathf.Sin(ang));
                    rot = Quaternion.LookRotation(tangent, Vector3.up) * Quaternion.Euler(0f, 0f, -12f);
                    tailSpeed = 2.6f;
                    pose = SharkSwimDriver.Circle;
                    break;
                }
                case SharkPhase.Leap:
                {
                    float k = Mathf.Clamp01(t / leapTime);
                    LeapPose(spot, s.Angle, k, out pos, out var f);
                    rot = Quaternion.LookRotation(f, Vector3.up);
                    show = k < 1f;
                    if (k > 0.9f) Splash(new Vector3(pos.x, waterY, pos.z));
                    tailSpeed = 3.5f;
                    // 물 박차고 솟구침 → 공중에서 입 벌렸다 닫기 → 머리부터 다이브
                    if (k < 0.2f) pose = SharkSwimDriver.LeapUp;
                    else if (k > 0.82f) pose = SharkSwimDriver.Dive;
                    else { pose = SharkSwimDriver.LeapAir; jaw = 19f + 19f * Mathf.Sin(t * 8f); }
                    break;
                }
                case SharkPhase.Bitten:
                {
                    float thrash = Mathf.Sin(t * 13f);
                    var fwd = (-dir * 0.55f + Vector3.up * 0.85f).normalized;
                    rot = Quaternion.LookRotation(fwd, dir) * Quaternion.Euler(0f, thrash * 9f, thrash * 14f);
                    pos = BitePoint(tp, dir) - rot * Vector3.forward * (1.4f * sharkScale);
                    tailSpeed = 3.2f; tailAmp = 40f;
                    pose = SharkSwimDriver.BiteHang;
                    break;
                }
                case SharkPhase.Dragged:
                {
                    float k = Mathf.Clamp01(t / dragTime);
                    var p = DragPoint(anchorTarget, s.Angle, k);
                    var fwd = (-dir * 0.4f + Vector3.up * 0.9f).normalized;
                    rot = Quaternion.LookRotation(fwd, dir) * Quaternion.Euler(0f, 0f, Mathf.Sin(t * 11f) * 12f);
                    pos = BitePoint(p, dir) - rot * Vector3.forward * (1.4f * sharkScale);
                    show = k < 1f && pos.y > waterY - 3f;
                    if (pos.y < waterY + 0.2f) Splash(pos);
                    tailSpeed = 3f; tailAmp = 40f;
                    pose = SharkSwimDriver.BiteHang;
                    break;
                }
                case SharkPhase.Released:
                {
                    float k = Mathf.Clamp01(t / fallTime);
                    float drop = lastSharkPos.y - (waterY - 3f);
                    pos = lastSharkPos + dir * (3f * k) + Vector3.up * (1.5f * Mathf.Sin(k * Mathf.PI) - drop * k * k);
                    rot = lastSharkRot * Quaternion.Euler(90f * k, 0f, 140f * k);
                    show = k < 1f && pos.y > waterY - 3f;
                    if (pos.y < waterY + 0.2f) Splash(new Vector3(pos.x, waterY, pos.z));
                    tailSpeed = 4f; tailAmp = 35f;
                    pose = t < 0.35f ? SharkSwimDriver.Shaken : SharkSwimDriver.Fall; // 떼어내져 튕김 → 허우적 떨어짐
                    break;
                }
                default:
                    pos = Vector3.zero; rot = Quaternion.identity; show = false;
                    break;
            }

            if (shark.gameObject.activeSelf != show) shark.gameObject.SetActive(show);
            if (!show) return;
            shark.SetPositionAndRotation(pos, rot);
            if (s.Phase == SharkPhase.Bitten) { lastSharkPos = pos; lastSharkRot = rot; }
            if (sharkTail != null) sharkTail.localRotation = tailBase * Quaternion.Euler(0f, Mathf.Sin(Time.time * tailSpeed * Mathf.PI * 2f) * tailAmp, 0f);
            if (sharkDriver != null) { sharkDriver.SetPose(pose, seenPhaseJustChanged); sharkDriver.SetJaw(jaw); }
            seenPhaseJustChanged = false;
        }
        bool seenPhaseJustChanged;

        static Vector3 BitePoint(Vector3 playerPos, Vector3 dir) => playerPos + Vector3.up * 0.4f + dir * 0.45f; // 오른발 뒤꿈치 근처

        void OnPhaseChanged(ISharkAttackState s, PlayerController target)
        {
            if (target != null) anchorTarget = target.transform.position;
            splashed = false;
            var sp = Spots();
            var spot = s.Spot >= 0 && s.Spot < sp.Count ? sp[s.Spot] : transform.position;
            switch (s.Phase)
            {
                case SharkPhase.Leap:
                    if (playDefaultFx)
                    {
                        Spawn(splashVfx, new Vector3(spot.x, waterY, spot.z) + Dir(s.Angle) * leapDistance, new Color(0.8f, 0.9f, 1f), 2.5f);
                        GameAudio.PlayAt("sfx_s1_shark_leap", spot, 0.9f, 1f, splashClip != null ? splashClip : TempSfx.Thud, 6f, 50f);
                    }
                    break;
                case SharkPhase.Bitten:
                    if (playDefaultFx)
                    {
                        Spawn(biteVfx, BitePoint(anchorTarget, Dir(s.Angle)), new Color(1f, 0.35f, 0.3f), 1.2f);
                        GameAudio.PlayAt("sfx_s1_shark_bite", anchorTarget, 1f, 1f, biteClip != null ? biteClip : TempSfx.Thud, 6f, 50f);
                    }
                    Bit?.Invoke(s.Target);
                    break;
                case SharkPhase.Dragged:
                    foreach (var kv in holds) if (kv.Value.seq == s.Seq) anchorTarget = kv.Value.from;
                    GameAudio.PlayAt("sfx_s1_shark_drag", anchorTarget, 0.9f, 1f, null, 6f, 50f);
                    DraggedDown?.Invoke(s.Target);
                    break;
                case SharkPhase.Released:
                    if (playDefaultFx)
                    {
                        Spawn(biteVfx, lastSharkPos, new Color(0.9f, 0.9f, 0.8f), 1.2f);
                    }
                    Freed?.Invoke(s.Target);
                    break;
            }
            PhaseChanged?.Invoke(s.Phase);
        }

        void Splash(Vector3 at)
        {
            if (splashed) return;
            splashed = true;
            if (!playDefaultFx) return;
            Spawn(splashVfx, new Vector3(at.x, waterY, at.z), new Color(0.8f, 0.9f, 1f), 3f);
            GameAudio.PlayAt("sfx_s1_shark_dive", at, 0.8f, 1f, splashClip != null ? splashClip : TempSfx.Thud, 6f, 50f);
        }

        static void Spawn(GameObject prefab, Vector3 at, Color fallback, float size)
        {
            if (prefab != null) Destroy(Instantiate(prefab, at, Quaternion.identity), 4f);
            else FlightFx.Burst(at, fallback, size, 0.6f);
        }

        // ---------- 애니메이터 ----------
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

        // ---------- 맴도는 상어 무리 (보기만, 각 PC 따로) ----------
        // 구간 아래 바다에서 상어 여러 마리가 발판 밑을 원을 그리며 맴돈다 (등지느러미가 물 위로). 공격·판정 없음
        [Header("맴도는 상어 무리 (보기만)")]
        [Tooltip("구간 아래 바다에서 맴도는 상어 수 (점프하는 상어 1마리와 별도)")]
        [SerializeField, Range(0, 16)] int circlingCount = 7;
        [Tooltip("맴도는 원 반지름 범위 (m)")]
        [SerializeField] Vector2 circleRadius = new Vector2(4f, 11f);
        [Tooltip("헤엄 속도 범위 (m/s)")]
        [SerializeField] Vector2 circleSpeed = new Vector2(3.5f, 7f);
        [Tooltip("몸 중심의 물 아래 깊이 (m). 작을수록 지느러미가 많이 나온다")]
        [SerializeField, Min(0f)] float circleDepth = 0.5f;
        [Tooltip("출발 섬에서 이 거리(m) 안에 내 캐릭터가 오면 맴돌기 시작 (멀리서도 보이게)")]
        [SerializeField, Min(0f)] float circleShowDistance = 60f;

        sealed class Circler
        {
            public Transform root, tail;
            public Quaternion tailBase;
            public SharkSwimDriver driver;
            public Vector3 center;
            public float radius, speed, angle, dirSign, phase, relocateAt;
        }
        readonly List<Circler> circlers = new List<Circler>();

        void UpdateCirclers()
        {
            var sp = Spots();
            var me = LocalPlayer();
            bool show = me != null && sp.Count > 0 && fromIsland != null && !me.IsDead
                        && (InArena(me.transform.position) || FlatDistance(me.transform.position, fromIsland.position) < circleShowDistance);
            while (circlers.Count < circlingCount && sharkPrefab != null)
            {
                var go = Instantiate(sharkPrefab, transform);
                go.name = "CircleShark_" + circlers.Count;
                go.transform.localScale = Vector3.one * (sharkScale * UnityEngine.Random.Range(0.85f, 1.15f));
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var cs = new Circler { root = go.transform, tail = go.transform.Find("Tail"), phase = UnityEngine.Random.value * 10f, driver = go.GetComponent<SharkSwimDriver>() };
                if (cs.tail != null) cs.tailBase = cs.tail.localRotation;
                go.SetActive(false);
                circlers.Add(cs);
            }
            float t = Time.time;
            foreach (var cs in circlers)
            {
                if (cs.root.gameObject.activeSelf != show) cs.root.gameObject.SetActive(show);
                if (!show) continue;
                if (t >= cs.relocateAt || cs.radius <= 0f)
                {
                    // 발판 하나 밑을 골라 몇 바퀴 돌다가 다른 발판으로
                    var spot = sp[UnityEngine.Random.Range(0, sp.Count)];
                    cs.center = new Vector3(spot.x, waterY, spot.z) + new Vector3(UnityEngine.Random.Range(-3f, 3f), 0f, UnityEngine.Random.Range(-3f, 3f));
                    cs.radius = UnityEngine.Random.Range(circleRadius.x, circleRadius.y);
                    cs.speed = UnityEngine.Random.Range(circleSpeed.x, circleSpeed.y);
                    cs.dirSign = UnityEngine.Random.value < 0.5f ? -1f : 1f;
                    if (cs.relocateAt <= 0f) cs.angle = UnityEngine.Random.value * Mathf.PI * 2f;
                    cs.relocateAt = t + UnityEngine.Random.Range(6f, 14f);
                }
                cs.angle += cs.dirSign * cs.speed / cs.radius * Time.deltaTime;
                var off = new Vector3(Mathf.Sin(cs.angle), 0f, Mathf.Cos(cs.angle));
                var pos = cs.center + off * cs.radius;
                pos.y = waterY - circleDepth - Mathf.Sin(t * 0.7f + cs.phase) * 0.25f;
                var tangent = new Vector3(Mathf.Cos(cs.angle), 0f, -Mathf.Sin(cs.angle)) * cs.dirSign;
                float swing = Mathf.Sin((t + cs.phase) * 1.8f * Mathf.PI * 2f);
                // 원 안쪽으로 몸을 살짝 기울임
                cs.root.SetPositionAndRotation(pos, Quaternion.LookRotation(tangent, Vector3.up) * Quaternion.Euler(0f, -swing * 5f, -10f * cs.dirSign));
                if (cs.tail != null) cs.tail.localRotation = cs.tailBase * Quaternion.Euler(0f, swing * 28f, 0f);
                if (cs.driver != null) { var cp = SharkSwimDriver.Circle; cp.curl *= cs.dirSign; cp.speed *= cs.speed / 5f; cs.driver.SetPose(cp); }
            }
        }

        static float FlatDistance(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        // ---------- 첫 진입 안내 (한 번만) ----------
        [Header("첫 진입 안내 (한 번만)")]
        [Tooltip("내 캐릭터가 처음 출발 섬·점프 구간에 들어왔을 때 한 번 띄우는 문구")]
        [SerializeField] string announceText = "청상아리의 공격성이 높아졌다";
        [Tooltip("문구를 보여 주는 시간 (초)")]
        [SerializeField, Min(0.5f)] float announceTime = 3f;
        bool announced;
        float announceUntil = -1f;

        /// <summary>첫 진입 안내를 띄우는 순간 (UI용, 이 PC에서 한 번만)</summary>
        public event Action<string> Announced;
        public bool AnnounceVisible => Time.time < announceUntil;
        public string AnnounceText => announceText;

        [Tooltip("첫 진입 경고 배너 UI 프리팹 (UI_SharkBanner). 비우면 임시 글자")]
        [SerializeField] SharkBannerUI announceUi;

        void LateUpdate()
        {
            UpdateCirclers();
            if (announced || !LocalInArena) return;
            announced = true;
            announceUntil = Time.time + announceTime;
            if (announceUi != null) Instantiate(announceUi).Show(announceText, announceTime);
            Announced?.Invoke(announceText);
        }

        // ---------- 임시 안내 (아트_UI 세션 UI로 교체 예정) ----------
        [Header("임시 안내 문구 (하단 중앙, 숫자 없이 짧게)")]
        [SerializeField] string bittenText = "물렸다! 파트너를 기다려";
        [SerializeField] string partnerBittenText = "파트너가 물렸다!";
        [SerializeField] string helpReadyText = "E  떼어내기";

        // 임시 안내 (아트_UI 세션 그림으로 교체 예정). 하단 중앙, 짧은 문구 + 남은 시간 막대(숫자 없음)
        [Tooltip("물림 화면 안내 UI 프리팹 (UI_SharkBite). 있으면 아래 임시 글자 대신 쓴다")]
        [SerializeField] SharkBiteUI biteUi;
        SharkBiteUI biteUiInstance;

        void OnGUI()
        {
            if (biteUi != null)
            {
                if (biteUiInstance == null && Application.isPlaying) { biteUiInstance = Instantiate(biteUi); biteUiInstance.Bind(this); }
                return;
            }
            var s = S;
            if (s == null) return;
            string text = null;
            if (LocalBitten) text = bittenText;
            else if (localHelpReady) text = helpReadyText;
            else if (s.Phase == SharkPhase.Bitten && LocalPlayer() != null) text = partnerBittenText;
            else if (Time.time < announceUntil && announceUi == null) text = announceText;
            if (text == null) return;
            var style = new GUIStyle(GUI.skin.box) { fontSize = 22, alignment = TextAnchor.MiddleCenter };
            style.normal.textColor = LocalBitten ? new Color(1f, 0.5f, 0.45f) : Color.white;
            float w = 360f, h = 40f, y = Screen.height - 150f;
            GUI.Box(new Rect(Screen.width * 0.5f - w * 0.5f, y, w, h), text, style);
            if (LocalBitten)
            {
                float k = BiteRemaining / Mathf.Max(0.01f, biteHoldTime);
                GUI.Box(new Rect(Screen.width * 0.5f - 160f, y + h + 6f, 320f, 12f), GUIContent.none);
                var old = GUI.color; GUI.color = new Color(1f, 0.3f, 0.25f);
                GUI.DrawTexture(new Rect(Screen.width * 0.5f - 158f, y + h + 8f, 316f * k, 8f), Texture2D.whiteTexture);
                GUI.color = old;
            }
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.3f, 0.2f, 0.8f);
            foreach (var sp in Spots()) Gizmos.DrawWireCube(sp + Vector3.up * leapApex, new Vector3(2.6f, 0.2f, 2.6f));
            Gizmos.color = Color.green;
            if (fromIsland != null) Gizmos.DrawWireSphere(fromIsland.position, 2f);
            if (toIsland != null) Gizmos.DrawWireSphere(toIsland.position, 2f);
        }
    }
}
