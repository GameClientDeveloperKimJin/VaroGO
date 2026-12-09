using System;
using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// Stage2 Z3 창고 기믹 (2026-12-09 재구현): 상자 3개를 받침대 앞 쌓는 칸에 놓아 계단을 만들고,
    /// 방패 든 사람이 2층 밧줄 방 문 옆 꽂는 곳에 방패를 꽂으면 불화살이 멈추고 문이 열린다.
    /// - 칸 0 = 앞 칸(상자 1개), 칸 1·2 = 뒤 칸 아래·위(상자 2개). 칸 근처에 상자를 내려놓으면 칸에 고정(다시 못 듦).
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

        [Header("쌓는 칸")]
        [Tooltip("칸 0 = 앞 칸, 1 = 뒤 칸 아래, 2 = 뒤 칸 위. 상자 가운데가 올 자리")]
        [SerializeField] Transform[] slots = new Transform[3];
        [Tooltip("상자를 이 거리(수평, m) 안에 내려놓으면 칸에 들어간다")]
        [SerializeField] float placeRadius = 3f;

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
                Changed?.Invoke(on);
            }
            // 칸·꽂는 곳에 들어간 물건은 고정(물리 멈춤)으로 바뀐다
            foreach (var c in crates) if (c != null) c.RefreshLock();
            foreach (var s in shields) if (s != null) s.RefreshLock();
        }

        // ---------- 상자 ----------
        public int SlotOf(CarryCrate crate)
        {
            if (crate == null || State == null || !State.Ready) return -1;
            for (int i = 0; i < Z3ArmoryRules.SlotCount; i++)
                if (State.SlotCrate(i) == crate.Index) return i;
            return -1;
        }

        public bool SlotPose(int slot, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            if (slot < 0 || slot >= slots.Length || slots[slot] == null) return false;
            position = slots[slot].position;
            rotation = slots[slot].rotation;
            return true;
        }

        /// <summary>권한 PC: 내려놓은 상자가 칸 근처면 칸에 넣는다</summary>
        public void TryPlace(CarryCrate crate, Vector3 at)
        {
            if (crate == null || State == null || !State.Ready || SlotOf(crate) >= 0) return;
            int slot = PickSlot(at);
            if (slot < 0) return;
            Debug.Log($"[Z3] 상자 {crate.Index} → 칸 {slot}");
            State.RequestPlace(slot, crate.Index);
        }

        // 가까운 칸 기둥(앞 / 뒤)을 고르고, 뒤 칸은 아래가 비었으면 아래, 차 있으면 위
        int PickSlot(Vector3 at)
        {
            int best = -1;
            float bestSqr = placeRadius * placeRadius;
            for (int column = 0; column < 2; column++)
            {
                int baseSlot = column == 0 ? 0 : 1;
                if (baseSlot >= slots.Length || slots[baseSlot] == null) continue;
                Vector3 d = slots[baseSlot].position - at;
                d.y = 0f;
                float sqr = d.sqrMagnitude;
                if (sqr > bestSqr) continue;
                int slot = baseSlot;
                if (column == 1 && State.SlotCrate(1) >= 0) slot = 2;
                if (State.SlotCrate(slot) >= 0) continue; // 꽉 참
                best = slot;
                bestSqr = sqr;
            }
            return best;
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
            return d.magnitude <= socketRange;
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

            // 꽂는 곳 표시 (방패를 든 내 캐릭터에게만)
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal || p.IsDead || socket == null || IsOn) continue;
                if (!(p.CarriedItem is CarryShield)) continue;
                if (CanInsert(p)) InteractPrompt.Show(p, socket.position, insertLabel);
                else InteractPrompt.Hint(socket.position);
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
            foreach (var c in crates) if (c != null && !c.Locked) c.ReturnToStart();
            foreach (var s in shields) if (s != null && !s.Locked) s.ReturnToStart();
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.6f, 0.1f);
            foreach (var s in slots) if (s != null) Gizmos.DrawWireCube(s.position, new Vector3(1.4f, 1.3f, 1.4f));
            if (socket != null) { Gizmos.color = Color.cyan; Gizmos.DrawWireSphere(socket.position, socketRange); }
            Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.5f);
            Gizmos.DrawWireCube(resetZone.center, resetZone.size);
        }
    }
}
