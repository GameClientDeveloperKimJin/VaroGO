using UnityEngine;
using VaroGO.Shared;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine.InputSystem;
#endif

namespace VaroGO.Client
{
    // C-10 / C2-05: Player 프리팹에 붙인다. 로컬 플레이어만 죽음을 판정하고 부활시킨다.
    // KillZone 태그 트리거에 들어가거나 killHeight 아래로 떨어지면 사망
    // → 그 자리에서 가루가 되어 흩어짐(PlayerDeathFx) → deathDuration초 뒤(끝부분만 화면 페이드) → 공용 체크포인트(ICheckpointState.ActiveOrder, 없으면 시작 위치)에서 부활.
    // 죽은 플레이어만 이동한다. 파트너는 그대로
    [RequireComponent(typeof(PlayerController))]
    public class PlayerRespawn : MonoBehaviour
    {
        const string KillZoneTag = "KillZone";

        [Tooltip("이 높이(Y)보다 낮아지면 사망. 씬에 StageKillHeight가 있으면 그 값이 우선")]
        [SerializeField] float killHeight = -5f;
        [Tooltip("사망(가루가 됨)부터 리스폰까지 (초)")]
        [SerializeField] float deathDuration = 2f;
        [Tooltip("리스폰 직전 화면이 어두워지는 시간 (초). 가루 연출이 보이도록 대기 시간의 끝부분에만 쓴다. 0이면 페이드 없음")]
        [SerializeField] float fadeOutDuration = 0.3f;
        [Tooltip("부활 후 화면이 다시 밝아지는 시간 (초)")]
        [SerializeField] float fadeInDuration = 0.25f;
        [Tooltip("파트너에게 밀린 뒤 이 시간(초) 안에 죽으면 \"밀려 떨어짐\"으로 본다")]
        [SerializeField] float pushedDeathWindow = 3f;
        [Tooltip("사망 원인 메시지를 부활 후 더 보여주는 시간 (초)")]
        [SerializeField] float deathMessageDuration = 2f;
        [Tooltip("부활 직후 이 시간(초) 동안은 높이·KillZone 사망을 무시한다. 온라인에서 틱 밖 순간이동이 다음 틱까지 잠깐 예전(떨어진) 위치로 되돌려져, 부활하자마자 한 번 더 죽고 두 번 부활하던 문제 방지")]
        [SerializeField] float respawnGrace = 0.5f;
        float respawnGraceUntil = float.NegativeInfinity;

        // C2-04: 재접속하면 코스 씬이 처음부터 다시 열린다. 로컬이 된 직후 이 시간 안에
        // 공용 체크포인트가 활성이면(= 이어서 하는 중) 그 지점으로 옮긴다. 새 게임은 ActiveOrder가 -1이라 그대로
        const float StartPlacementWindow = 3f;

        PlayerController player;
        Vector3 startPosition;
        Quaternion startRotation;
        float deathTimer;
        float fadeAlpha;
        float startTimer;
        bool startPlaced;
        bool startCaptured;
        string deathMessage;
        float deathMessageUntil;

        // C2-07: 마지막 사망 원인. 나를 민 역할, 혼자 떨어졌으면 None
        public PlayerRole LastDeathPushedBy { get; private set; }

        static PlayerRole LocalRole => GameServices.Role != null ? GameServices.Role.LocalRole : PlayerRole.None;

        // 지금 부활할 체크포인트. 없으면 null (시작 위치)
        public Checkpoint Current
        {
            get
            {
                var state = GameServices.Checkpoints;
                return state != null && state.ActiveOrder >= 0 ? Checkpoint.Find(state.ActiveOrder) : null;
            }
        }

        void Awake()
        {
            player = GetComponent<PlayerController>();
            // 어디서 부활시키든(체크포인트·짚라인 추락 등) 부활 직후 잠깐은 다시 죽지 않게
            player.EventRaised += e =>
            {
                if (!player.IsLocal) return;
                if (e == PlayerEvent.Respawned) respawnGraceUntil = Time.time + respawnGrace;
                // Kill()을 거치지 않고 PlayerController.Die()로 바로 죽어도(가시 넝쿨 둘 다 묶임 등) 부활 대기를 처음부터 센다.
                // 예전엔 지난 죽음의 타이머가 남아 다음 프레임에 바로 부활 → 상대 PC가 죽음을 못 보고 지나갔다 (2026-12-07 #16)
                if (e == PlayerEvent.Died) deathTimer = 0f;
            };
            startPosition = transform.position;
            startRotation = transform.rotation;
        }

        public void ReachCheckpoint(Checkpoint checkpoint)
        {
            if (!player.IsLocal || player.IsDead) return;
            var state = GameServices.Checkpoints;
            var role = player.Role; // 로컬이면 내 역할과 같다 (한 에디터 2인 테스트는 몸마다 역할이 다름)
            startPlaced = true; // 직접 체크포인트를 밟았으면 시작 위치 옮기기는 하지 않는다
            if (state == null || role == PlayerRole.None || state.IsReached(checkpoint.Order, role)) return;
            // 앞 구간으로만 갱신하는 판단은 상태 구현이 한다
            state.ReportReached(checkpoint.Order, role);
            Debug.Log($"[Respawn] 체크포인트 도착 {checkpoint.name} (order {checkpoint.Order}, {role}) → 활성 order {state.ActiveOrder}");
        }

        void OnTriggerEnter(Collider other)
        {
            if (other.CompareTag(KillZoneTag) && Time.time >= respawnGraceUntil) Kill();
        }

        public void Kill()
        {
            if (!player.IsLocal || player.IsDead) return;
            // 부활 직후 잠깐은 어떤 경로로도(톱날·상어 등 기믹의 Kill 포함) 다시 죽지 않는다 → 두 번 부활 방지 (2026-12-11 #15)
            if (Time.time < respawnGraceUntil) return;
            player.Die();
            deathTimer = 0f;
            RecordDeathCause();
        }

        // 기믹이 추락을 직접 처리하는 동안 높이 사망을 잠시 막는다 (예: Stage2 Z1 유리 다리 추락 보기).
        // KillZone 트리거와 Kill() 호출은 그대로 된다
        float heightKillSuppressedUntil = float.NegativeInfinity;

        public void SuppressHeightKill(float seconds)
        {
            heightKillSuppressedUntil = Mathf.Max(heightKillSuppressedUntil, Time.time + seconds);
        }

        // 다음 부활 한 번만 체크포인트 대신 이 위치에서 한다 (예: Stage2 Z5 미로 붕괴 → 각자 자기 시작 방).
        // 공용 체크포인트 저장은 바꾸지 않는다. 가루 연출·페이드·대기 시간은 일반 사망과 같다
        bool respawnOverride;
        Vector3 overridePosition;
        Quaternion overrideRotation;

        // 죽이지는 않고, 다음에 죽으면 한 번만 이 위치에서 부활하게 예약한다 (예: 짚라인 추락 → 물에 빠져 낙사 → 짚라인 시작점).
        // ClearNextRespawn으로 취소
        public void SetNextRespawnAt(Vector3 position, Quaternion rotation)
        {
            if (!player.IsLocal) return;
            respawnOverride = true;
            overridePosition = position;
            overrideRotation = rotation;
        }

        public void ClearNextRespawn() => respawnOverride = false;

        public void KillAndRespawnAt(Vector3 position, Quaternion rotation)
        {
            if (!player.IsLocal || player.IsDead || Time.time < respawnGraceUntil) return;
            respawnOverride = true;
            overridePosition = position;
            overrideRotation = rotation;
            Kill();
        }

        // C2-07: 밀린 PC가 기록한 LastPushedBy/LastPushedAt으로 판정한다 (온라인·오프라인 같음)
        void RecordDeathCause()
        {
            bool pushed = player.LastPushedBy != PlayerRole.None && Time.time - player.LastPushedAt <= pushedDeathWindow;
            LastDeathPushedBy = pushed ? player.LastPushedBy : PlayerRole.None;
            // 혼자 떨어진 경우는 문구를 띄우지 않는다 (가루 연출로 대신함). 밀려 떨어졌을 때만 알린다 (C2-07)
            deathMessage = pushed ? $"{RoleLabel(LastDeathPushedBy)}에게 밀려 떨어짐" : null;
            deathMessageUntil = float.PositiveInfinity; // 부활할 때 남은 시간을 정한다
            Debug.Log($"[Respawn] 사망 원인: {(pushed ? deathMessage : "혼자 떨어짐")}");
        }

        static string RoleLabel(PlayerRole role)
        {
            return role == PlayerRole.A_Red ? "A(빨강)" : role == PlayerRole.B_Blue ? "B(파랑)" : "파트너";
        }

        void Update()
        {
            if (!player.IsLocal) return;
            // 네트워크 스폰은 원점에서 만든 뒤 위치를 옮긴다. Awake 값 대신 로컬이 된 첫 프레임 위치를 시작 위치로 쓴다
            if (!startCaptured)
            {
                startCaptured = true;
                startPosition = transform.position;
                startRotation = transform.rotation;
            }
            if (!startPlaced) TryPlaceAtStart();

            if (player.IsDead)
            {
                deathTimer += Time.deltaTime;
                // 가루가 흩어지는 동안은 밝게 두고, 리스폰 직전 fadeOutDuration 동안만 어두워진다
                float fade = Mathf.Min(fadeOutDuration, deathDuration);
                fadeAlpha = fade > 0f ? Mathf.Clamp01((deathTimer - (deathDuration - fade)) / fade) : 0f;
                if (deathTimer >= deathDuration) RespawnAtCurrent();
            }
            else
            {
                fadeAlpha = Mathf.MoveTowards(fadeAlpha, 0f, Time.deltaTime / Mathf.Max(0.01f, fadeInDuration));
                // 씬에 StageKillHeight가 있으면 그 값을 쓴다 (씬마다 바닥 높이가 다름)
                float limit = StageKillHeight.Current ?? killHeight;
                if (transform.position.y < limit && Time.time >= heightKillSuppressedUntil && Time.time >= respawnGraceUntil) Kill();
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var keyboard = Keyboard.current;
            if (keyboard == null || player.IsDead) return;
            if (keyboard.f5Key.wasPressedThisFrame) RespawnAtCurrent();
            if (keyboard.f6Key.wasPressedThisFrame) JumpToNextCheckpoint();
            if (keyboard.f7Key.wasPressedThisFrame) DebugPushedByPartner();
#endif
        }

        // 체크포인트 상태는 접속 뒤에 늦게 도착할 수 있어서 잠깐 기다린다
        void TryPlaceAtStart()
        {
            startTimer += Time.deltaTime;
            var current = Current;
            if (current != null && !player.IsDead)
            {
                var p = current.GetSpawnPose(LocalRole);
                player.Teleport(p.position, p.rotation);
                startPlaced = true;
                Debug.Log($"[Respawn] 이어서 시작: 활성 체크포인트 {current.name} (order {current.Order})");
            }
            else if (startTimer >= StartPlacementWindow)
            {
                startPlaced = true;
            }
        }

        void RespawnAtCurrent()
        {
            if (deathMessage != null) deathMessageUntil = Time.time + deathMessageDuration;
            if (respawnOverride)
            {
                respawnOverride = false;
                player.Respawn(overridePosition, overrideRotation);
                return;
            }
            var current = Current;
            if (current != null)
            {
                var p = current.GetSpawnPose(LocalRole);
                player.Respawn(p.position, p.rotation);
                current.NotifyRespawned(player);
            }
            else
            {
                player.Respawn(startPosition, startRotation);
            }
        }

        // F6: 다음 리스폰 지점으로 이동하고 내 역할 도착을 알린다. 마지막이면 처음으로 돌아간다.
        // Stage2는 Z구역 단위: 한 구역에 체크포인트가 여러 개면(Z3) 첫 번째만 친다.
        // 기준은 마지막 F6 이동한 곳과 활성 체크포인트 중 더 앞선 곳 (둘 다 없으면 시작 구역).
        // 저장은 공용 규칙을 따른다 (온라인이면 파트너도 밟아야 저장)
        const string ZoneJumpScene = "PlayScene_Stage2";
        Checkpoint devTarget;

        void JumpToNextCheckpoint()
        {
            var list = Checkpoint.All; // Order 순
            if (list.Count == 0) return;
            var from = Current;
            if (devTarget != null && (from == null || devTarget.Order > from.Order)) from = devTarget;
            int index = from == null ? 0 : Mathf.Max(0, IndexOf(from));

            bool byZone = gameObject.scene.name == ZoneJumpScene || UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == ZoneJumpScene;
            int next = index + 1;
            if (byZone)
                while (next < list.Count && ZoneOf(list[next]) == ZoneOf(list[index])) next++;

            devTarget = list[next % list.Count];
            var p = devTarget.GetSpawnPose(LocalRole);
            player.Teleport(p.position, p.rotation);
            ReachCheckpoint(devTarget);
            Debug.Log($"[DevCheat] F6 → {devTarget.name}");
        }

        // 체크포인트 이름의 "Z3" 같은 구역 번호. 없으면 이름 전체 (= 혼자 한 구역)
        static string ZoneOf(Checkpoint cp)
        {
            var m = System.Text.RegularExpressions.Regex.Match(cp.name, @"Z\d+");
            return m.Success ? m.Value : cp.name;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // F7: 파트너에게 뒤로 밀린 것처럼 (C2-07 "밀려 떨어짐" 테스트)
        void DebugPushedByPartner()
        {
            var role = SwitchStates.LocalRole;
            var from = role == PlayerRole.B_Blue ? PlayerRole.A_Red : PlayerRole.B_Blue;
            player.DebugReceivePush(from, -transform.forward);
        }
#endif

        static int IndexOf(Checkpoint checkpoint)
        {
            var list = Checkpoint.All;
            for (int i = 0; i < list.Count; i++)
                if (list[i] == checkpoint) return i;
            return -1;
        }

        // 그레이박스용 임시 페이드. UI가 들어오면 교체한다.
        void OnGUI()
        {
            if (!player.IsLocal) return;
            if (fadeAlpha > 0f)
            {
                var prev = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, fadeAlpha);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = prev;
            }
            // 그레이박스용 사망 원인 메시지. UI가 들어오면 교체한다
            if (deathMessage != null && Time.time < deathMessageUntil)
            {
                bool byPartner = LastDeathPushedBy != PlayerRole.None;
                var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 32, fontStyle = FontStyle.Bold };
                style.normal.textColor = byPartner ? new Color(1f, 0.55f, 0.3f) : Color.white;
                GUI.Label(new Rect(0, Screen.height * 0.3f, Screen.width, 50), deathMessage, style);
            }
        }
    }
}
