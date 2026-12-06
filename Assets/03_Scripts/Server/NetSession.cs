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

        public static NetSession Instance { get; private set; }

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
                foreach (var p in Runner.ActivePlayers)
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
                var players = Runner.ActivePlayers.ToList();
                return players.Count >= 2 && players.All(IsReady);
            }
        }

        /// <summary>두 사람이 서로 다른 팀(레드 1명 + 블루 1명)을 골랐는지. 게임 시작 조건.</summary>
        public bool TeamsDistinct
        {
            get
            {
                if (!spawned) return false;
                var teams = Runner.ActivePlayers.Select(TeamOf).ToList();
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
            foreach (var p in Runner.ActivePlayers)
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
            if (InCourse) return;
            if (ready && (TeamOf(player) == PlayerRole.None || Runner.ActivePlayers.Count() < 2)) return;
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

            // 나간 사람의 닉네임·대기실 팀·준비 지우기 (Capacity 4 안에서 재입장이 반복돼도 차지 않게)
            RemoveGone(active);

            // 빈 역할 자동 배정은 코스 중(S2-05 재접속)에만. 대기실에서는 각자 팀을 고른다 (로비 기획서 p10)
            if (InCourse)
            {
                Assign(Runner.LocalPlayer);
                foreach (var p in active.OrderBy(p => p.PlayerId))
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
            int players = Runner.ActivePlayers.Count();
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

            if (PausedNet && !timeoutRequested && LostSeconds >= ReconnectTimeoutSeconds)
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

        // ----

        public override void FixedUpdateNetwork()
        {
            if (!HasStateAuthority) return;

            // 혼자 남으면 준비 해제 (p11 "P2 이탈 → 준비 해제")
            if (LobbyReady.Count > 0 && Runner.ActivePlayers.Count() < 2)
                ClearReadyAll();

            UpdateRoles();
            UpdatePause();
        }
    }
}
