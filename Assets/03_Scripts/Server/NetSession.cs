using System.Linq;
using Fusion;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Net
{
    /// <summary>
    /// 세션 공용 상태. 방을 만들면(LobbyScene) 마스터가 스폰한다.
    /// 스폰 플래그 DontDestroyOnLoad(코스 씬으로 넘어가도 유지) + SharedModeStateAuthMasterClient(상태 권한 = 항상 현재 마스터,
    /// 마스터가 나가면 새 마스터로 넘어감). 프리팹: 02_Prefabs/Net/NetSession.prefab
    /// - 대기실 팀·준비 (로비 기획서 p10·p11): 팀 = 역할 칸(레드 = A, 블루 = B). 요청은 RPC, 먼저 온 요청만 승인
    /// - 역할 배정 (S2-05): 코스 중 다시 들어온 사람에게 빈 역할을 자동으로 준다. 대기실에서는 자동 배정하지 않는다
    /// - 파트너 끊김 일시정지 (S2-04): 코스 중 혼자 남으면 시계 정지, 둘이 모이면 재개, 60초 넘으면 로비 대기로
    /// - 구역 리셋 (S2-07): 요청 → 상태 권한이 스위치를 되돌림 → 모든 PC에 ZoneReset
    /// 상태 권한 쪽 로직은 모두 FixedUpdateNetwork에서 돌아서, 마스터가 바뀌어도 새 마스터가 그대로 이어받는다.
    /// </summary>
    public class NetSession : NetworkBehaviour
    {
        public const float ReconnectTimeoutSeconds = 60f;
        const float RoleFallbackSeconds = 3f;
        public const int MaxPlayers = 2;
        public const int MaxSpectators = 2;

        public static NetSession Instance { get; private set; }

        // ---- 입장 역할 (멀티뷰·관전, 2026-12-11) ----
        // Shared 모드는 ConnectionToken·Disconnect(player)를 쓸 수 없다(Fusion: 서버 전용).
        // 그래서 들어온 PC가 자기 역할을 RPC로 알리고, 상태 권한(= 마스터)이 슬롯에 넣거나 거절 이유를 그 PC에만 보낸다.
        // 거절당한 PC는 스스로 나간다. 슬롯에 없는 사람(등록 전·거절됨)은 팀·준비·시작·일시정지 어디에도 세지 않는다.
        [Networked, Capacity(MaxPlayers)] NetworkArray<PlayerRef> PlayerSlots => default;
        [Networked, Capacity(MaxSpectators)] NetworkArray<PlayerRef> SpectatorSlots => default;

        /// <summary>플레이어로 승인된 사람(최대 2). 관전자·등록 전 사람은 빠진다.</summary>
        public System.Collections.Generic.List<PlayerRef> Players => Collect(PlayerSlots);
        /// <summary>관전자로 승인된 사람(최대 2).</summary>
        public System.Collections.Generic.List<PlayerRef> Spectators => Collect(SpectatorSlots);
        public int PlayerSlotCount => Count(PlayerSlots);
        public int SpectatorCount => Count(SpectatorSlots);
        public bool IsPlayer(PlayerRef p) => Contains(PlayerSlots, p);
        public bool IsSpectator(PlayerRef p) => Contains(SpectatorSlots, p);
        public bool IsRegistered(PlayerRef p) => IsPlayer(p) || IsSpectator(p);
        public bool IsLocalSpectator => spawned && IsSpectator(Runner.LocalPlayer);

        System.Collections.Generic.List<PlayerRef> Collect(NetworkArray<PlayerRef> slots)
        {
            var list = new System.Collections.Generic.List<PlayerRef>(2);
            if (!spawned) return list;
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] != PlayerRef.None) list.Add(slots[i]);
            return list;
        }

        int Count(NetworkArray<PlayerRef> slots)
        {
            if (!spawned) return 0;
            int n = 0;
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] != PlayerRef.None) n++;
            return n;
        }

        bool Contains(NetworkArray<PlayerRef> slots, PlayerRef p)
        {
            if (!spawned || p == PlayerRef.None) return false;
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] == p) return true;
            return false;
        }

        static bool AddTo(NetworkArray<PlayerRef> slots, PlayerRef p)
        {
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] == PlayerRef.None) { slots.Set(i, p); return true; }
            return false;
        }

        // 나간 사람 슬롯 비우기
        static bool RemoveGoneFrom(NetworkArray<PlayerRef> slots, System.Collections.Generic.List<PlayerRef> active)
        {
            bool changed = false;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] != PlayerRef.None && !active.Contains(slots[i]))
                {
                    Debug.Log($"[Net] 슬롯 비움: {slots[i]}");
                    slots.Set(i, PlayerRef.None);
                    changed = true;
                }
            }
            return changed;
        }

        /// <summary>승인이 안 오면 NetBootstrap이 다시 부른다 (마스터 교대 중 RPC 유실 대비). 이미 등록됐으면 무시된다.</summary>
        public void ResendJoinRole()
        {
            if (spawned && !IsRegistered(Runner.LocalPlayer)) SendJoinRole();
        }

        void SendJoinRole()
        {
            var role = NetBootstrap.Instance != null ? NetBootstrap.Instance.LocalJoinRole : JoinRole.Player;
            RPC_RegisterRole((byte)role);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_RegisterRole(byte roleValue, RpcInfo info = default)
        {
            var player = SourceOf(info);
            if (IsRegistered(player)) return;
            var role = (JoinRole)roleValue;
            var reason = TryRegister(player, role);
            if (reason == JoinRejectReason.None)
            {
                Debug.Log($"[Net] 입장 승인: {player} → {role} (플레이어 {PlayerSlotCount}/{MaxPlayers}, 관전 {SpectatorCount}/{MaxSpectators})");
                return;
            }
            Debug.Log($"[Net] 입장 거절: {player} {role} → {reason}");
            RPC_JoinRejected(player, (byte)reason);
        }

        // 승인 규칙 (멀티뷰 개발 문서 3장, Shared 기준). 방장 자신은 Spawned에서 바로 Player로 들어간다
        JoinRejectReason TryRegister(PlayerRef player, JoinRole role)
        {
            if (role == JoinRole.Spectator)
                return AddTo(SpectatorSlots, player) ? JoinRejectReason.None : JoinRejectReason.SpectatorFull;

            // 코스 중 자리가 비어 있으면 끊긴 파트너의 재접속(S2-05)으로 보고 받는다
            if (PlayerSlotCount >= MaxPlayers)
                return InCourse ? JoinRejectReason.InGame : JoinRejectReason.PlayerFull;
            AddTo(PlayerSlots, player);
            return JoinRejectReason.None;
        }

        // 모든 PC에 가지만 대상 PC만 처리한다 ([RpcTarget]은 Shared에서 상태 권한 → 특정 PC 전송)
        [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
        void RPC_JoinRejected([RpcTarget] PlayerRef target, byte reason)
        {
            NetBootstrap.Instance?.HandleJoinRejected((JoinRejectReason)reason);
        }

        // 게임 역할 칸 (None = 비어 있음). 대기실에서 고른 팀으로 게임 시작 때 확정한다(CommitRoles)
        [Networked] PlayerRef RedPlayer { get; set; }
        [Networked] PlayerRef BluePlayer { get; set; }

        // 대기실 팀·준비 (사람별). 같은 팀도 고를 수 있다 — 시작할 때만 서로 달라야 한다 (2026-11-09 기획 변경)
        [Networked, Capacity(4)] NetworkDictionary<PlayerRef, int> LobbyTeams => default;
        [Networked, Capacity(4)] NetworkDictionary<PlayerRef, NetworkBool> LobbyReady => default;

        // 대기실 P1(방장) 슬롯 표시용. 해산 판정에는 쓰지 않는다 (NetBootstrap.IsRoomHost)
        [Networked] PlayerRef HostPlayerNet { get; set; }

        // 닉네임 (P22, C-1109-1). 각 PC가 자기 PlayerNickname을 RPC로 보내고 상태 권한이 기록한다
        [Networked, Capacity(4)] NetworkDictionary<PlayerRef, NetworkString<_16>> Nicknames => default;

        // 게임 시작 연출 중 (대기실 캐릭터가 모닥불에서 일어나는 동안). 방장이 켜고, 코스 로드 직전 끈다 (2026-12-04 클라 요청)
        [Networked] NetworkBool StartingNet { get; set; }
        public bool Starting => spawned && StartingNet;
        public void SetStarting(bool value)
        {
            if (!spawned || !HasStateAuthority) return;
            StartingNet = value;
        }

        // 코스(스테이지) 씬 로딩 준비 (2026-12-04 클라 요청). 각 PC가 에셋 로드·스폰·프레임 안정이 끝나면 true를 보낸다.
        // 둘 다 true일 때 로딩 화면(클라 CourseLoadingCover)이 같이 걷힌다. 씬 이동 직전에 방장이 비운다(ResetCourseReady).
        [Networked, Capacity(4)] NetworkDictionary<PlayerRef, NetworkBool> CourseReady => default;

        /// <summary>접속 중인 모든 플레이어가 준비됐으면 true. 혼자(오프라인)면 내가 준비되면 true.</summary>
        public bool AllCourseReady
        {
            get
            {
                if (!spawned) return true;
                int n = 0;
                foreach (var p in Players) // 관전자는 로딩 준비를 기다리지 않는다
                {
                    n++;
                    if (!(CourseReady.TryGet(p, out var r) && r)) return false;
                }
                return n > 0;
            }
        }

        public bool LocalCourseReady => spawned && CourseReady.TryGet(Runner.LocalPlayer, out var r) && r;

        /// <summary>내 PC가 이 씬에서 준비됐다고 알린다.</summary>
        public void RequestCourseReady()
        {
            if (!spawned) return;
            RPC_SetCourseReady();
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_SetCourseReady(RpcInfo info = default)
        {
            CourseReady.Set(SourceOf(info), true);
        }

        /// <summary>상태 권한(방장)에서만. 씬 이동 직전에 부른다 — 이전 씬에서 true였던 값을 비운다.</summary>
        public void ResetCourseReady()
        {
            if (!spawned || !HasStateAuthority) return;
            CourseReady.Clear();
        }

        // S2-04 코스 진행 중 여부·일시정지
        [Networked] NetworkBool InCourse { get; set; }
        [Networked] NetworkBool PausedNet { get; set; }
        [Networked] int PauseStartTick { get; set; }
        [Networked] int PausedTicks { get; set; }

        bool spawned;
        // 상태 권한에서만: 나간 역할의 골 진입 표시를 지워야 하는지 (골 권한이 넘어올 때까지 다시 시도)
        bool pendingClearRed, pendingClearBlue;
        bool timeoutRequested;

        /// <summary>코스(게임) 진행 중인지. 대기실이면 false.</summary>
        public bool IsInCourse => spawned && InCourse;

        /// <summary>파트너가 끊겨 시계가 멈춰 있는지.</summary>
        public bool Paused => spawned && PausedNet;

        /// <summary>멈춘 뒤 지난 초. 멈추지 않았으면 0.</summary>
        public float LostSeconds => Paused ? Mathf.Max(0, Runner.Tick.Raw - PauseStartTick) * Runner.DeltaTime : 0f;

        public override void Spawned()
        {
            spawned = true;
            Instance = this;
            // 스폰하는 사람 = 방을 만든 마스터
            if (HasStateAuthority && HostPlayerNet == PlayerRef.None) HostPlayerNet = Runner.LocalPlayer;
            // 방장(스폰한 마스터)은 항상 플레이어. 나머지 PC는 자기 역할을 알린다 (재스폰·마스터 교대 때 중복 요청은 무시됨)
            if (HasStateAuthority && !IsRegistered(Runner.LocalPlayer) && Count(PlayerSlots) == 0) AddTo(PlayerSlots, Runner.LocalPlayer);
            else SendJoinRole();
            // 방에 들어온 PC(방장 포함)가 각자 자기 닉네임을 알린다. 방 안에서 바꾸면 다시 보낸다
            PlayerNickname.Changed += SendNickname;
            SendNickname(PlayerNickname.Current);
        }

        public override void Despawned(NetworkRunner runner, bool hasState)
        {
            PlayerNickname.Changed -= SendNickname;
            spawned = false;
            if (Instance == this) Instance = null;
        }

        // ---- 닉네임 (P22, C-1109-1) ----

        /// <summary>그 플레이어의 닉네임. 아직 안 왔거나 없으면 빈 문자열.</summary>
        public string NicknameOf(PlayerRef player)
        {
            if (!spawned || player == PlayerRef.None) return string.Empty;
            return Nicknames.TryGet(player, out var name) ? name.Value : string.Empty;
        }

        void SendNickname(string nickname)
        {
            if (!spawned || string.IsNullOrEmpty(nickname)) return;
            RPC_SetNickname(nickname);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_SetNickname(string nickname, RpcInfo info = default)
        {
            if (!PlayerNickname.IsValid(nickname)) return;     // 규칙 밖 값은 받지 않는다
            Nicknames.Set(SourceOf(info), nickname);
        }

        // ---- 대기실 팀·준비 (로비 기획서 p10·p11) ----

        /// <summary>대기실 P1(방장) 슬롯에 둘 플레이어. 스폰 전에는 None.</summary>
        public PlayerRef HostPlayer => spawned ? HostPlayerNet : PlayerRef.None;

        /// <summary>대기실에서 그 플레이어가 고른 팀. 코스 중이면 확정된 역할. 없으면 None.</summary>
        public PlayerRole TeamOf(PlayerRef player)
        {
            if (!spawned || player == PlayerRef.None) return PlayerRole.None;
            if (InCourse) return RoleOf(player);
            return LobbyTeams.TryGet(player, out var team) ? (PlayerRole)team : PlayerRole.None;
        }

        /// <summary>그 플레이어가 준비했는지. 팀이 없으면 false.</summary>
        public bool IsReady(PlayerRef player)
        {
            if (!spawned || player == PlayerRef.None || TeamOf(player) == PlayerRole.None) return false;
            return LobbyReady.TryGet(player, out var ready) && ready;
        }

        /// <summary>2명이 모두 팀을 고르고 준비. 같은 팀이어도 true — 방장 시작 버튼이 눌리는 조건.</summary>
        public bool BothReady
        {
            get
            {
                if (!spawned) return false;
                var players = Players; // 관전자 제외, 플레이어 2명 기준
                return players.Count >= MaxPlayers && players.All(IsReady);
            }
        }

        /// <summary>두 사람이 서로 다른 팀(레드 1명 + 블루 1명)을 골랐는지. 게임 시작 조건.</summary>
        public bool TeamsDistinct
        {
            get
            {
                if (!spawned) return false;
                var teams = Players.Select(TeamOf).ToList();
                return teams.Count == 2 && teams.Contains(PlayerRole.A_Red) && teams.Contains(PlayerRole.B_Blue);
            }
        }

        /// <summary>
        /// 상태 권한(= 방장)에서만. 대기실에서 고른 팀으로 게임 역할을 확정한다. 서로 다른 팀이 아니면 false.
        /// NetBootstrap.StartGame이 코스를 열기 직전에 부른다.
        /// </summary>
        public bool CommitRoles()
        {
            if (!spawned || !HasStateAuthority || !TeamsDistinct) return false;
            RedPlayer = PlayerRef.None;
            BluePlayer = PlayerRef.None;
            foreach (var p in Players)
            {
                var team = TeamOf(p);
                if (team == PlayerRole.A_Red) RedPlayer = p;
                else if (team == PlayerRole.B_Blue) BluePlayer = p;
            }
            Debug.Log($"[Net] 역할 확정: A_Red={RedPlayer}, B_Blue={BluePlayer}");
            return true;
        }

        /// <summary>내 팀 선택 요청. 준비 중이면 상태 권한이 거절한다. 상대와 같은 팀도 고를 수 있다.</summary>
        public void RequestTeam(PlayerRole team)
        {
            if (!spawned) return;
            RPC_RequestTeam((int)team);
        }

        /// <summary>내 준비 요청. 팀이 없거나 2명 미만이면 상태 권한이 거절한다.</summary>
        public void RequestReady(bool ready)
        {
            if (!spawned) return;
            RPC_SetReady(ready);
        }

        /// <summary>상태 권한에서만. 재접속 시간 초과로 대기실에 돌아온 남은 사람을 P1(방장) 슬롯에 둔다.</summary>
        public void SetHostToSelf()
        {
            if (spawned && HasStateAuthority) HostPlayerNet = Runner.LocalPlayer;
        }

        // 상태 권한이 자기 자신에게 보낸 RPC는 Source가 비어 있을 수 있다 → 내 PlayerRef로 본다
        PlayerRef SourceOf(RpcInfo info) => info.Source == PlayerRef.None ? Runner.LocalPlayer : info.Source;

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_RequestTeam(int team, RpcInfo info = default)
        {
            var player = SourceOf(info);
            if (!IsPlayer(player)) return;                        // 관전자·등록 전 요청은 무시
            var want = (PlayerRole)team;
            if (InCourse || (want != PlayerRole.A_Red && want != PlayerRole.B_Blue)) return;
            if (IsReady(player)) return;                          // 준비 중엔 팀 변경 불가 (p10 ④)
            if (TeamOf(player) == want) return;
            LobbyTeams.Set(player, (int)want);                    // 같은 팀 중복 허용 (시작 때 검사)
            Debug.Log($"[Net] 팀 선택: {player} → {want}");
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_SetReady(NetworkBool ready, RpcInfo info = default)
        {
            var player = SourceOf(info);
            if (!IsPlayer(player)) return;                        // 관전자·등록 전 요청은 무시
            if (InCourse) return;
            if (ready && (TeamOf(player) == PlayerRole.None || PlayerSlotCount < MaxPlayers)) return;
            if (ready) LobbyReady.Set(player, true);
            else LobbyReady.Remove(player);
        }

        void ClearReadyAll()
        {
            LobbyReady.Clear();
        }

        // ---- 역할 (S2-05) ----

        /// <summary>그 플레이어에게 배정된 역할. 아직 없으면 None.</summary>
        public PlayerRole RoleOf(PlayerRef player)
        {
            if (!spawned || player == PlayerRef.None) return PlayerRole.None;
            if (RedPlayer == player) return PlayerRole.A_Red;
            if (BluePlayer == player) return PlayerRole.B_Blue;
            return PlayerRole.None;
        }

        /// <summary>NetSession이 끝내 안 올 때(프리팹 미연결 등) 쓰는 예전 규칙을 써도 되는 시간.</summary>
        public static float RoleFallbackDelay => RoleFallbackSeconds;

        void UpdateRoles()
        {
            var active = Runner.ActivePlayers.ToList();

            // 나간 사람 칸 비우기. 그 역할의 골 진입 표시도 지운다 (C-1031-2 ③)
            if (RedPlayer != PlayerRef.None && !active.Contains(RedPlayer))
            {
                Debug.Log($"[Net] 역할 칸 비움: A_Red ({RedPlayer})");
                RedPlayer = PlayerRef.None;
                pendingClearRed = true;
            }
            if (BluePlayer != PlayerRef.None && !active.Contains(BluePlayer))
            {
                Debug.Log($"[Net] 역할 칸 비움: B_Blue ({BluePlayer})");
                BluePlayer = PlayerRef.None;
                pendingClearBlue = true;
            }

            // 나간 사람의 플레이어·관전 슬롯 비우기
            RemoveGoneFrom(PlayerSlots, active);
            RemoveGoneFrom(SpectatorSlots, active);

            // 나간 사람의 닉네임·대기실 팀·준비 지우기 (Capacity 4 안에서 재입장이 반복돼도 차지 않게)
            RemoveGone(active);

            // 빈 역할 자동 배정은 코스 중(S2-05 재접속)에만. 대기실에서는 각자 팀을 고른다 (로비 기획서 p10)
            if (InCourse)
            {
                // 플레이어 슬롯에 있는 사람만 (관전자에게 역할을 주지 않는다)
                foreach (var p in Players.OrderBy(p => p.PlayerId))
                    Assign(p);
            }

            if (pendingClearRed && NetGoalState.ClearRoleAll(PlayerRole.A_Red)) pendingClearRed = false;
            if (pendingClearBlue && NetGoalState.ClearRoleAll(PlayerRole.B_Blue)) pendingClearBlue = false;
        }

        // 한 틱에 사전마다 하나씩만 지운다 (순회 중 수정 방지)
        void RemoveGone(System.Collections.Generic.List<PlayerRef> active)
        {
            var gone = PlayerRef.None;
            foreach (var kv in Nicknames)
                if (!active.Contains(kv.Key)) { gone = kv.Key; break; }
            if (gone != PlayerRef.None) Nicknames.Remove(gone);

            gone = PlayerRef.None;
            foreach (var kv in LobbyTeams)
                if (!active.Contains(kv.Key)) { gone = kv.Key; break; }
            if (gone != PlayerRef.None) LobbyTeams.Remove(gone);

            gone = PlayerRef.None;
            foreach (var kv in LobbyReady)
                if (!active.Contains(kv.Key)) { gone = kv.Key; break; }
            if (gone != PlayerRef.None) LobbyReady.Remove(gone);

            gone = PlayerRef.None;
            foreach (var kv in CourseReady)
                if (!active.Contains(kv.Key)) { gone = kv.Key; break; }
            if (gone != PlayerRef.None) CourseReady.Remove(gone);
        }

        void Assign(PlayerRef p)
        {
            if (p == PlayerRef.None || RoleOf(p) != PlayerRole.None) return;
            if (RedPlayer == PlayerRef.None) RedPlayer = p;
            else if (BluePlayer == PlayerRef.None) BluePlayer = p;
            else return;
            Debug.Log($"[Net] 역할 배정: {p} → {RoleOf(p)}");
        }

        // ---- 일시정지·공유 시계 (S2-04) ----

        /// <summary>상태 권한에서만. 호스트가 코스를 시작할 때 부른다.</summary>
        public void MarkInCourse(bool value)
        {
            if (!spawned || !HasStateAuthority) return;
            if (!value) Resume();
            InCourse = value;
            timeoutRequested = false;
        }

        /// <summary>
        /// NetGameClock이 부른다. SimulationTime에서 멈춰 있던 시간을 뺀다.
        /// 멈춘 동안은 멈춘 순간 값에 고정, 재개하면 그 값에서 이어진다(튀지 않음).
        /// </summary>
        public double AdjustClock(double simulationTime)
        {
            if (!spawned) return simulationTime;
            double dt = Runner.DeltaTime;
            double t = PausedNet ? System.Math.Min(simulationTime, PauseStartTick * dt) : simulationTime;
            return t - PausedTicks * dt;
        }

        void UpdatePause()
        {
            int players = PlayerSlotCount; // 관전자가 남아 있어도 플레이어가 1명이면 멈춘다
            if (InCourse && !PausedNet && players < 2)
            {
                PausedNet = true;
                PauseStartTick = Runner.Tick.Raw;
                Debug.Log($"[Net] 파트너 끊김 → 일시정지 (tick={PauseStartTick})");
            }
            else if (PausedNet && players >= 2
                     && NetPlayer.Find(PlayerRole.A_Red) != null && NetPlayer.Find(PlayerRole.B_Blue) != null)
            {
                // 다시 들어온 사람이 코스에 스폰돼 역할까지 받은 뒤 재개
                Resume();
                Debug.Log($"[Net] 파트너 재접속 → 재개 (멈춘 틱 합계={PausedTicks})");
            }

            // 마스터가 잠깐 관전자에게 넘어간 경우(방장 이탈 직후) 로비 복귀는 플레이어 마스터가 한다
            if (PausedNet && !timeoutRequested && LostSeconds >= ReconnectTimeoutSeconds && !IsSpectator(Runner.LocalPlayer))
            {
                timeoutRequested = true;
                Debug.Log($"[Net] 재접속 대기 {ReconnectTimeoutSeconds}초 초과 → 로비 대기로");
                ClearReadyAll();
                InCourse = false;
                Resume();
                NetBootstrap.Instance?.ReturnToLobbyAfterTimeout();
            }
        }

        void Resume()
        {
            if (!PausedNet) return;
            PausedTicks += Mathf.Max(0, Runner.Tick.Raw - PauseStartTick);
            PausedNet = false;
        }

        // ---- 구역 리셋 (S2-07) ----

        /// <summary>리셋 장치를 쓴 로컬 PC에서 호출 (NetZoneReset).</summary>
        public void RequestZoneReset(int zone)
        {
            if (!spawned) return;
            RPC_ZoneReset(zone);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_ZoneReset(int zone)
        {
            int count = NetSwitchState.ResetZone(zone);
            Debug.Log($"[Net] 구역 리셋 처리 zone={zone} 스위치 {count}개");
            RPC_ZoneResetDone(zone);
        }

        [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
        void RPC_ZoneResetDone(int zone)
        {
            NetZoneReset.Raise(zone);
        }

        // ---- 관전 보조 ----

        int publishedSpectators = -1;
        int masterHandoffTick;

        // 방 리스트 "관전 n/2" (세션 속성 spec). 마스터만 바꿀 수 있다
        void PublishSpectatorCount()
        {
            int n = SpectatorCount;
            if (n == publishedSpectators) return;
            if (NetBootstrap.Instance != null && NetBootstrap.Instance.PublishSpectatorCount(n)) publishedSpectators = n;
        }

        // 마스터(= 이 오브젝트 상태 권한·씬 권한)가 관전자에게 넘어오면 남은 플레이어에게 넘긴다.
        // 관전자가 방 상태를 맡으면 그 관전자가 나갈 때 또 넘어가야 하고, 재접속 시간 초과 로비 복귀도 못 한다
        void KeepMasterOnPlayer()
        {
            if (!IsSpectator(Runner.LocalPlayer)) return;
            if (Runner.Tick.Raw - masterHandoffTick < Runner.TickRate) return; // 1초에 한 번만 시도
            masterHandoffTick = Runner.Tick.Raw;
            foreach (var p in Players)
            {
                if (!Runner.ActivePlayers.Contains(p)) continue;
                Debug.Log($"[Net] 마스터가 관전자에게 넘어옴 → 플레이어 {p}에게 넘김");
                Runner.SetMasterClient(p);
                return;
            }
        }

        // ----

        public override void FixedUpdateNetwork()
        {
            if (!HasStateAuthority) return;

            // 혼자 남으면 준비 해제 (p11 "P2 이탈 → 준비 해제")
            if (LobbyReady.Count > 0 && PlayerSlotCount < MaxPlayers)
                ClearReadyAll();

            UpdateRoles();
            UpdatePause();
            KeepMasterOnPlayer();
            PublishSpectatorCount();
        }
    }
}
