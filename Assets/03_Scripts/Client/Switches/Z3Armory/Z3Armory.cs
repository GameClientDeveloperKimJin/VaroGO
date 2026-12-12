using System;
using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// Stage2 Z3 창고 기믹 (2026-12-09 재구현): 상자 3개를 받침대 앞에 놓아 계단을 만들고,
    /// 방패 든 사람이 2층 밧줄 방 문 옆 꽂는 곳에 방패를 꽂으면 불화살이 멈추고 문이 열린다.
    /// - 받침대 앞 구역(placeZone)에서 상자를 들면 몸 앞에 놓일 자리가 반투명으로 보이고, G로 그 모습 그대로 놓는다
    ///   (마인크래프트식, 자유 위치). 놓인 상자는 물리로 안 밀리고, 다시 들 수 있다(위에 상자가 얹혀 있으면 못 듦).
    /// - 방패는 2개지만 한 번에 한 명만 가진다 (CarryShield). 꽂힌 방패는 꽂는 곳에 고정.
    /// - Door·ArrowLauncher는 이 컴포넌트를 ISwitchState로 본다: on = 방패가 꽂힘.
    /// - 둘 다 기절해 체크포인트로 돌아가면, 칸·꽂는 곳에 없는 상자·방패를 처음 자리로 (방장 PC).
    /// 공유 값은 IZ3ArmoryState (오프라인 LocalZ3ArmoryState, 온라인 NetZ3ArmoryState).
    /// </summary>
    public class Z3Armory : MonoBehaviour, ISwitchState
    {
        [Header("물건")]
        [SerializeField] CarryCrate[] crates = new CarryCrate[0];
        [SerializeField] CarryShield[] shields = new CarryShield[0];

        [Header("상자 놓는 구역")]
        [Tooltip("받침대 앞 구역 (월드 기준 상자). 이 안에서 상자를 들면 놓을 자리 미리보기가 보이고, G로 그 자리에 놓는다. 밖에서는 그냥 바닥에 내려놓는다")]
        [SerializeField] Bounds placeZone = new Bounds(new Vector3(-55f, 8.25f, 100.75f), new Vector3(10f, 4.5f, 5.5f));
        [Tooltip("미리보기가 받칠 곳을 찾기 시작하는 높이: 발 위 (m). 이보다 높은 곳에는 못 놓는다")]
        [SerializeField] float castHeight = 2.8f;
        [Tooltip("몸 겉면과 놓을 상자 사이 (m)")]
        [SerializeField] float placeGap = 0.1f;
        [Tooltip("미리보기 재질 (반투명). 색은 아래 두 값으로 바뀐다")]
        [SerializeField] Material ghostMaterial;
        [SerializeField] Color ghostOk = new Color(1f, 1f, 1f, 0.35f);
        [SerializeField] Color ghostBad = new Color(1f, 0.2f, 0.15f, 0.4f);
        [SerializeField] string cannotPlaceMessage = "여기에는 놓을 수 없습니다";

        [Header("방패 꽂는 곳")]
        [Tooltip("꽂힌 방패가 놓일 자리·방향")]
        [SerializeField] Transform socket;
        [Tooltip("방패 든 사람이 이 거리 안에서 E를 누르면 꽂는다 (m)")]
        [SerializeField] float socketRange = 2.2f;
        [SerializeField] string insertLabel = "방패 꽂기";

        [Header("리셋")]
        [Tooltip("두 사람이 이 구역(월드 기준 상자) 안에서 둘 다 기절하면, 돌아간 뒤 바닥의 물건을 처음 자리로")]
        [SerializeField] Bounds resetZone = new Bounds(new Vector3(-57f, 9f, 102f), new Vector3(56f, 22f, 64f));

        [Tooltip("상태 오브젝트. 비우면 자기 자신")]
        [SerializeField] GameObject stateObject;

        IZ3ArmoryState state;
        bool subscribed;
        bool lastOn;

        // ---------- ISwitchState (문·화살이 본다) ----------
        public bool IsOn => State != null && State.Ready && State.SocketShield >= 0;
        public event Action<bool> Changed;
        public void RequestSet(bool on, PlayerRole requester) { } // 방패를 꽂아야만 켜진다

        IZ3ArmoryState State
        {
            get
            {
                if (state == null)
                {
                    state = SwitchStates.Pick<IZ3ArmoryState, LocalZ3ArmoryState>(stateObject != null ? stateObject : gameObject, null, this);
                    if (state != null && !subscribed)
                    {
                        state.Changed += OnStateChanged;
                        subscribed = true;
                    }
                }
                return state;
            }
        }

        public IReadOnlyList<CarryShield> Shields => shields;

        void Awake()
        {
            for (int i = 0; i < crates.Length; i++) if (crates[i] != null) crates[i].Bind(this, i);
            for (int i = 0; i < shields.Length; i++) if (shields[i] != null) shields[i].Bind(this, i);
        }

        void OnEnable()
        {
            GameServices.Registered += ResetState;
        }

        void OnDisable()
        {
            GameServices.Registered -= ResetState;
            if (state != null && subscribed) state.Changed -= OnStateChanged;
            state = null;
            subscribed = false;
            UnsubscribeAll();
        }

        void ResetState()
        {
            if (state != null && subscribed) state.Changed -= OnStateChanged;
            state = null;
            subscribed = false;
        }

        void OnStateChanged()
        {
            bool on = IsOn;
            if (on != lastOn)
            {
                lastOn = on;
                Debug.Log($"[Z3] 방패 꽂힘 → 불화살 멈춤·문 열림");
                if (on) GameAudio.PlayAt("sfx_s2_shield_insert", socket != null ? socket.position : transform.position, 0.9f);
                Changed?.Invoke(on);
            }
            // 칸·꽂는 곳에 들어간 물건은 고정(물리 멈춤)으로 바뀐다
            foreach (var c in crates) if (c != null) c.RefreshLock();
            foreach (var s in shields) if (s != null) s.RefreshLock();
        }

        // ---------- 상자 ----------
        public string CannotPlaceMessage => cannotPlaceMessage;

        public bool IsPlaced(CarryCrate crate) => crate != null && State != null && State.Ready && State.CratePose(crate.Index, out _, out _);

        public bool PlacedPose(CarryCrate crate, out Vector3 position, out Quaternion rotation)
        {
            rotation = Quaternion.identity;
            position = default;
            if (crate == null || State == null || !State.Ready || !State.CratePose(crate.Index, out position, out float yaw)) return false;
            rotation = Quaternion.Euler(0f, yaw, 0f);
            return true;
        }

        /// <summary>든 사람 PC: G로 놓은 자세를 공유 상태에 요청</summary>
        public void RequestPlace(CarryCrate crate, Vector3 position, Quaternion rotation)
        {
            if (crate == null || State == null || !State.Ready) return;
            Debug.Log($"[Z3] 상자 {crate.Index} 놓기 요청 ({position.x:F2}, {position.y:F2}, {position.z:F2}) 방향 {rotation.eulerAngles.y:F0}");
            State.RequestPlace(crate.Index, position, rotation.eulerAngles.y);
        }

        /// <summary>권한 PC: 놓인 상자를 누가 들었다 → 놓임 해제</summary>
        public void Lift(CarryCrate crate)
        {
            if (crate == null || State == null || !State.Ready) return;
            Debug.Log($"[Z3] 상자 {crate.Index} 다시 들기 → 놓임 해제");
            State.RequestLift(crate.Index);
        }

        bool InZone(Vector3 p)
        {
            Vector3 min = placeZone.min, max = placeZone.max;
            return p.x >= min.x && p.x <= max.x && p.z >= min.z && p.z <= max.z && p.y >= min.y - 0.5f && p.y <= max.y;
        }

        static Vector3 FlatForward(Transform t)
        {
            Vector3 f = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            return f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.forward;
        }

        static bool IsPart(Collider c, CarryCrate crate) => crate != null && c.transform.IsChildOf(crate.transform);

        /// <summary>
        /// 든 사람 몸 앞에 놓일 자세. 발이 구역 밖이면 false(미리보기 없음 → 그냥 바닥에 내려놓기).
        /// valid = 실제로 놓을 수 있나 (받칠 곳이 있고, 벽·받침대·다른 상자·사람과 안 겹침)
        /// </summary>
        public bool PreviewPose(PlayerController holder, CarryCrate crate, out Vector3 position, out Quaternion rotation, out bool valid)
        {
            position = default;
            rotation = Quaternion.identity;
            valid = false;
            if (holder == null || crate == null) return false;
            Vector3 feet = holder.transform.position;
            Vector3 fwd = FlatForward(holder.transform);
            rotation = Quaternion.LookRotation(fwd);
            Vector3 half = crate.HalfSize;
            var cc = holder.GetComponent<CharacterController>();
            float body = cc != null ? cc.radius : 0.4f;
            Vector3 c = feet + fwd * (body + placeGap + half.z);
            if (!InZone(feet)) return false; // 발이 구역 안이면 보인다 (받침대 쪽을 봐도 꺼지지 않고 빨갛게)

            position = new Vector3(c.x, feet.y + half.y + 0.01f, c.z); // 받칠 곳이 없을 때 보이는 자리
            Vector3 start = new Vector3(c.x, feet.y + castHeight, c.z);
            // 받칠 곳 = 상자 가운데 바로 아래 (모서리만 걸친 곳에 얹히지 않게). 옆에 조금 걸리는 것은 아래 Nudge가 민다
            var hits = Physics.RaycastAll(start, Vector3.down, castHeight + 3f, ~0, QueryTriggerInteraction.Ignore);
            RaycastHit best = default;
            bool found = false;
            foreach (var h in hits)
            {
                if (h.collider == null || IsPart(h.collider, crate)) continue;
                if (!found || h.distance < best.distance) { best = h; found = true; }
            }
            if (!found) return true;
            position.y = best.point.y + half.y + 0.01f;
            if (best.collider is CharacterController || best.normal.y < 0.7f) return true; // 사람 위·비탈
            valid = Clear(position, rotation, half, crate, true);
            // 벽·받침대·다른 상자에 조금 걸리면 겹치지 않는 쪽으로 밀어 붙인다 (딱 붙여 놓기 쉽게)
            if (!valid && Nudge(ref position, rotation, half, crate))
            {
                // 민 자리에서도 같은 높이에 받칠 곳이 있어야 한다 (상자 위에서 밀려 떨어지지 않게)
                bool supported = Physics.Raycast(position, Vector3.down, out var under, half.y + 0.1f, ~0, QueryTriggerInteraction.Ignore)
                    && !IsPart(under.collider, crate) && !(under.collider is CharacterController) && Mathf.Abs(under.point.y - (position.y - half.y - 0.01f)) < 0.05f;
                valid = supported && Clear(position, rotation, half, crate, true);
            }
            return true;
        }

        [Tooltip("미리보기가 벽·받침대·상자에 조금 걸렸을 때 밀어 붙이는 최대 거리 (m)")]
        [SerializeField] float maxNudge = 0.4f;

        // 겹친 물체에서 수평으로 빠져나오는 가장 짧은 방향(x 또는 z)으로 민다. 사람과 겹친 것은 밀지 않는다
        bool Nudge(ref Vector3 position, Quaternion rotation, Vector3 half, CarryCrate crate)
        {
            Vector3 start = position;
            for (int iter = 0; iter < 3; iter++)
            {
                Vector3 shrink = half - new Vector3(0.03f, 0.03f, 0.03f);
                int n = Physics.OverlapBoxNonAlloc(position, shrink, overlap, rotation, ~0, QueryTriggerInteraction.Ignore);
                bool any = false;
                // 회전한 상자의 수평 반폭 (월드 축)
                Vector3 r = rotation * Vector3.right, f = rotation * Vector3.forward;
                float ex = Mathf.Abs(r.x) * half.x + Mathf.Abs(f.x) * half.z;
                float ez = Mathf.Abs(r.z) * half.x + Mathf.Abs(f.z) * half.z;
                for (int i = 0; i < n; i++)
                {
                    var col = overlap[i];
                    if (col == null || IsPart(col, crate)) continue;
                    if (col is CharacterController) return false;
                    any = true;
                    Bounds b = col.bounds;
                    float pushXp = b.max.x - (position.x - ex), pushXn = (position.x + ex) - b.min.x;
                    float pushZp = b.max.z - (position.z - ez), pushZn = (position.z + ez) - b.min.z;
                    float best = float.PositiveInfinity;
                    Vector3 move = Vector3.zero;
                    if (pushXp > 0f && pushXp < best) { best = pushXp; move = new Vector3(pushXp + 0.01f, 0f, 0f); }
                    if (pushXn > 0f && pushXn < best) { best = pushXn; move = new Vector3(-pushXn - 0.01f, 0f, 0f); }
                    if (pushZp > 0f && pushZp < best) { best = pushZp; move = new Vector3(0f, 0f, pushZp + 0.01f); }
                    if (pushZn > 0f && pushZn < best) { best = pushZn; move = new Vector3(0f, 0f, -pushZn - 0.01f); }
                    position += move;
                    break; // 한 번에 하나씩 밀고 다시 잰다
                }
                if (!any) break;
            }
            Vector3 d = position - start;
            d.y = 0f;
            if (d.magnitude > maxNudge) { position = start; return false; }
            return true;
        }

        // 그 자세에 상자를 놓아도 안 겹치나. people = 사람도 막힘으로 볼지
        static readonly Collider[] overlap = new Collider[32];
        bool Clear(Vector3 position, Quaternion rotation, Vector3 half, CarryCrate crate, bool people)
        {
            Vector3 shrink = half - new Vector3(0.03f, 0.03f, 0.03f);
            int n = Physics.OverlapBoxNonAlloc(position, shrink, overlap, rotation, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var col = overlap[i];
                if (col == null || IsPart(col, crate)) continue;
                if (!people && col is CharacterController) continue;
                return false;
            }
            return true;
        }

        /// <summary>권한 PC: 놓기 요청 검사 (구역 근처, 벽·다른 상자와 안 겹침. 사람은 움직이므로 보지 않음)</summary>
        public bool ValidatePlace(int crate, Vector3 position, float yaw)
        {
            if (crate < 0 || crate >= crates.Length || crates[crate] == null) return false;
            var zone = placeZone;
            zone.Expand(2f);
            if (!zone.Contains(position)) { Debug.Log($"[Z3] 상자 {crate} 놓기 거부: 구역 밖"); return false; }
            Vector3 half = crates[crate].HalfSize - new Vector3(0.07f, 0.07f, 0.07f); // 화면마다 조금 다른 위치 허용
            if (!Clear(position, Quaternion.Euler(0f, yaw, 0f), half + new Vector3(0.03f, 0.03f, 0.03f), crates[crate], false))
            {
                Debug.Log($"[Z3] 상자 {crate} 놓기 거부: 겹침");
                return false;
            }
            return true;
        }

        // ---------- 미리보기 (든 사람 화면에만) ----------
        readonly Dictionary<CarryCrate, GameObject> ghosts = new Dictionary<CarryCrate, GameObject>();
        MaterialPropertyBlock ghostBlock;

        GameObject Ghost(CarryCrate crate)
        {
            if (ghosts.TryGetValue(crate, out var g) && g != null) return g;
            g = new GameObject("PlaceGhost_" + crate.name);
            g.transform.SetParent(transform, false);
            // 거리별 모델(LOD)이 있으면 가장 자세한 것(LOD0)만 복사한다
            var lodKeep = new HashSet<Renderer>();
            var lodAll = new HashSet<Renderer>();
            foreach (var lg in crate.GetComponentsInChildren<LODGroup>(true))
            {
                var lods = lg.GetLODs();
                for (int i = 0; i < lods.Length; i++)
                    foreach (var r in lods[i].renderers) if (r != null) { lodAll.Add(r); if (i == 0) lodKeep.Add(r); }
            }
            foreach (var mf in crate.GetComponentsInChildren<MeshFilter>(true))
            {
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || mf.sharedMesh == null) continue;
                if (lodAll.Contains(mr) && !lodKeep.Contains(mr)) continue;
                var part = new GameObject(mf.name);
                part.transform.SetParent(g.transform, false);
                part.transform.localPosition = crate.transform.InverseTransformPoint(mf.transform.position);
                part.transform.localRotation = Quaternion.Inverse(crate.transform.rotation) * mf.transform.rotation;
                part.transform.localScale = mf.transform.lossyScale;
                part.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                var r = part.AddComponent<MeshRenderer>();
                var mats = new Material[mr.sharedMaterials.Length];
                for (int i = 0; i < mats.Length; i++) mats[i] = ghostMaterial;
                r.sharedMaterials = mats;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            g.SetActive(false);
            ghosts[crate] = g;
            return g;
        }

        void UpdatePreview()
        {
            foreach (var crate in crates)
            {
                if (crate == null) continue;
                var h = crate.Holder;
                var p = h != PlayerRole.None ? PlayerController.FindByRole(h) : null;
                Vector3 pos = default;
                Quaternion rot = Quaternion.identity;
                bool valid = false;
                bool show = ghostMaterial != null && p != null && p.IsLocal && !p.IsDead && !p.IsPuttingDown && ReferenceEquals(p.CarriedItem, crate)
                    && PreviewPose(p, crate, out pos, out rot, out valid);
                if (!show)
                {
                    if (ghosts.TryGetValue(crate, out var old) && old != null && old.activeSelf) old.SetActive(false);
                    continue;
                }
                var g = Ghost(crate);
                g.transform.SetPositionAndRotation(pos, rot);
                if (ghostBlock == null) ghostBlock = new MaterialPropertyBlock();
                ghostBlock.SetColor("_BaseColor", valid ? ghostOk : ghostBad);
                foreach (var r in g.GetComponentsInChildren<MeshRenderer>(true)) r.SetPropertyBlock(ghostBlock);
                if (!g.activeSelf) g.SetActive(true);
            }
        }

        // ---------- 방패 ----------
        public bool IsInserted(CarryShield shield) => shield != null && State != null && State.Ready && State.SocketShield == shield.Index;

        public bool SocketPose(out Vector3 position, out Quaternion rotation)
        {
            position = socket != null ? socket.position : transform.position;
            rotation = socket != null ? socket.rotation : transform.rotation;
            return socket != null;
        }

        // 거리는 수평으로 잰다 (꽂는 곳은 가슴 높이라 발 기준 3D 거리는 1m 넘게 늘어난다). 높이는 같은 층(±2.5m)만
        bool CanInsert(PlayerController p)
        {
            if (p == null || socket == null || IsOn || !(p.CarriedItem is CarryShield)) return false;
            Vector3 d = socket.position - p.transform.position;
            if (d.y < -1f || d.y > 2.5f) return false;
            d.y = 0f;
            if (d.magnitude > socketRange) return false;
            // 꽂는 곳을 바라볼 때만 (2026-12-09 "물건 앞에서만"). 아주 가까우면 방향 무관
            Vector3 fwd = FlatForward(p.transform);
            return d.sqrMagnitude <= 0.09f || Vector3.Dot(fwd, d.normalized) >= 0f;
        }

        /// <summary>방패를 든 내 캐릭터의 E 안내 ("방패 꽂기"). 쓸 수 없으면 null</summary>
        public string ShieldUseLabel(PlayerController holder) => CanInsert(holder) ? insertLabel : null;

        // 로컬 몸마다 E를 받는다 (던지지 않는 물건을 든 E는 Interacted로 넘어온다)
        readonly Dictionary<PlayerController, Action> handlers = new Dictionary<PlayerController, Action>();
        readonly List<PlayerController> stale = new List<PlayerController>();

        void SubscribeLocals()
        {
            stale.Clear();
            foreach (var kv in handlers)
                if (kv.Key == null || !kv.Key.IsLocal || !kv.Key.isActiveAndEnabled) stale.Add(kv.Key);
            foreach (var p in stale)
            {
                if (p != null) p.Interacted -= handlers[p];
                handlers.Remove(p);
            }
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

        void OnInteract(PlayerController p)
        {
            if (!CanInsert(p)) return;
            var shield = p.CarriedItem as CarryShield;
            Debug.Log($"[Z3] {p.Role} 방패 {shield.Index} 꽂기 요청");
            State.RequestInsert(shield.Index, p.Role);
            p.ReleaseCarriedTo(socket.position); // 손에서 내려놓기 (꽂힌 뒤에는 꽂는 곳에 고정되어 보인다)
        }

        // ---------- 매 프레임 ----------
        bool bothStunSeen;

        void Update()
        {
            SubscribeLocals();
            if (State != null && State.Ready && IsOn != lastOn) OnStateChanged();
            UpdatePreview();

            // 꽂는 곳 표시 (방패를 든 내 캐릭터에게만)
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal || p.IsDead || socket == null || IsOn) continue;
                if (!(p.CarriedItem is CarryShield)) continue;
                if (CanInsert(p)) InteractPrompt.Show(p, socket.position, insertLabel); // 먼 표시는 없앰 (가까이서 바라볼 때만)
            }

            UpdateReset();
        }

        // 둘 다 기절 → 체크포인트로 돌아간 뒤(둘 다 깨어 있음) 바닥 물건을 처음 자리로. 권한 PC만 옮긴다
        void UpdateReset()
        {
            int players = 0, stunnedInZone = 0, down = 0;
            foreach (var p in PlayerController.All)
            {
                if (p == null || p.Role == PlayerRole.None) continue;
                players++;
                if (p.IsStunned || p.IsDead) down++;
                if (p.IsStunned && resetZone.Contains(p.transform.position)) stunnedInZone++;
            }
            if (players >= 2 && stunnedInZone >= 2) bothStunSeen = true;
            if (!bothStunSeen || down > 0) return;
            bothStunSeen = false;
            Debug.Log("[Z3] 둘 다 기절 뒤 다시 시작 → 바닥의 상자·방패를 처음 자리로");
            foreach (var c in crates) if (c != null && !IsPlaced(c)) c.ReturnToStart(); // 놓인 상자는 그대로
            foreach (var s in shields) if (s != null && !s.Locked) s.ReturnToStart();
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.6f, 0.1f);
            Gizmos.DrawWireCube(placeZone.center, placeZone.size);
            if (socket != null) { Gizmos.color = Color.cyan; Gizmos.DrawWireSphere(socket.position, socketRange); }
            Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.5f);
            Gizmos.DrawWireCube(resetZone.center, resetZone.size);
        }
    }
}
