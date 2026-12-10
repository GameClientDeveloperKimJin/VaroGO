using System;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using VaroGO.Client.UI;
using VaroGO.Net;
using VaroGO.Shared;

namespace VaroGO.Client.Multiview
{
    /// <summary>
    /// 관전자 멀티뷰 (멀티뷰·관전 개발 문서 8~11장). 관전자 PC의 게임 씬에서만 생긴다 (MultiviewBoot가 만든다).
    /// 카메라 두 대(A = 레드, B = 블루)의 Camera.rect·enabled만 바꿔 분할 / A / B 화면을 만든다. 렌더 텍스처 없음.
    /// 키: 1 = A, 2 = B, 3 = 분할, Tab = 순환, H = HUD, Esc = 관전 메뉴. Fusion 입력이 아니라 로컬 Update에서 읽는다.
    /// 관전자는 캐릭터가 없으므로 WASD·Space는 아무 일도 하지 않는다.
    /// </summary>
    public class MultiviewController : MonoBehaviour
    {
        public static MultiviewController Instance { get; private set; }

        static readonly Rect Full = new Rect(0f, 0f, 1f, 1f);
        static readonly Rect Left = new Rect(0f, 0f, 0.5f, 1f);
        static readonly Rect Right = new Rect(0.5f, 0f, 0.5f, 1f);

        public ViewMode Mode { get; private set; } = ViewMode.Split;
        public SpectatorCameraRig RigA => rigA;
        public SpectatorCameraRig RigB => rigB;

        SpectatorCameraRig rigA, rigB;
        AudioListener listenerA, listenerB;
        MultiviewHUD hud;
        bool hasA, hasB;
        bool inCutscene;
        ViewMode modeBeforeCutscene;
        MultiviewStatus statusA = (MultiviewStatus)(-1), statusB = (MultiviewStatus)(-1);
        string nameA, nameB;
        float nextScan, nextVoiceScan;
        bool lastDebugShowAll;
        bool optionsOpenLastFrame;
        Camera mainCam;
        OutputChannels mainBrainMask;

        // ---- 생성 ----

        public static MultiviewController Create()
        {
            if (Instance != null) return Instance;
            var go = new GameObject("Multiview (Spectator)");
            return go.AddComponent<MultiviewController>();
        }

        void Awake()
        {
            Instance = this;
            TeamView.SpectatorView = true;
            MagicVisibility.RefreshAll(); // 팀 전용 빛은 관전 화면에서 켠다

            // A = 씬의 메인 카메라(후처리·URP 설정 그대로), B = 그 복제
            var main = Camera.main;
            if (main == null) { var br = FindAnyObjectByType<CinemachineBrain>(); if (br != null) main = br.GetComponent<Camera>(); }
            if (main == null) main = new GameObject("Multiview Cam A").AddComponent<Camera>();
            // 꺼진 부모 아래에 복제 → 복제본의 연출 스크립트 Awake가 돌기 전에 지운다
            var holder = new GameObject("Multiview Clone Holder");
            holder.SetActive(false);
            var bGo = Instantiate(main.gameObject, holder.transform);
            StripExtras(bGo);
            bGo.transform.SetParent(null, false);
            bGo.transform.SetPositionAndRotation(main.transform.position, main.transform.rotation);
            Destroy(holder);
            bGo.name = "Multiview Cam B";
            bGo.tag = "Untagged";
            var camB = bGo.GetComponent<Camera>();

            // 플레이어용 리스너가 남아 있으면 끈다 (한 씬에 하나만)
            foreach (var l in FindObjectsByType<AudioListener>(FindObjectsSortMode.None)) l.enabled = false;
            listenerA = main.GetComponent<AudioListener>();
            if (listenerA == null) listenerA = main.gameObject.AddComponent<AudioListener>();
            listenerB = camB.GetComponent<AudioListener>();
            if (listenerB == null) listenerB = bGo.AddComponent<AudioListener>();
            mainCam = main;
            var mainBrain = main.GetComponent<CinemachineBrain>();
            mainBrainMask = mainBrain != null ? mainBrain.ChannelMask : (OutputChannels)(-1);

            rigA = main.gameObject.AddComponent<SpectatorCameraRig>();
            rigA.Init(main, PlayerRole.A_Red, OutputChannels.Channel01);
            rigB = bGo.AddComponent<SpectatorCameraRig>();
            rigB.Init(camB, PlayerRole.B_Blue, OutputChannels.Channel02);

            hud = MultiviewHUD.Create();
            hud.LeaveRequested += OnLeaveRequested;
            hud.OptionsRequested += OnOptionsRequested;

            NetPlayer.PlayerSpawned += OnPlayerSpawned;
            NetPlayer.PlayerDespawned += OnPlayerDespawned;
            lastDebugShowAll = MagicVisibility.DebugShowAll;
            ScanPlayers();
            EnsureEventSystem();
            SetMode(ViewMode.Split, force: true);
            Debug.Log("[Multiview] 관전 멀티뷰 시작");
        }

        // 메인 카메라 복제본에서 카메라·브레인·URP 데이터·리스너 말고는 뺀다 (화면 연출 스크립트가 두 번 돌지 않게)
        static void StripExtras(GameObject go)
        {
            foreach (var mb in go.GetComponents<MonoBehaviour>())
            {
                if (mb is CinemachineBrain) continue;
                if (mb.GetType().Name == "UniversalAdditionalCameraData") continue;
                DestroyImmediate(mb);
            }
            for (int i = go.transform.childCount - 1; i >= 0; i--) DestroyImmediate(go.transform.GetChild(i).gameObject);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            NetPlayer.PlayerSpawned -= OnPlayerSpawned;
            NetPlayer.PlayerDespawned -= OnPlayerDespawned;
            if (hud != null)
            {
                hud.LeaveRequested -= OnLeaveRequested;
                hud.OptionsRequested -= OnOptionsRequested;
                Destroy(hud.gameObject);
            }
            TeamView.SpectatorView = false;
            MagicVisibility.RefreshAll();
            if (rigB != null) Destroy(rigB.gameObject);
            if (rigA != null) Destroy(rigA);
            // 같은 씬에 남는 경우(관전 종료 직후) 메인 카메라를 원래대로
            if (mainCam != null)
            {
                mainCam.rect = Full;
                mainCam.enabled = true;
                var brain = mainCam.GetComponent<CinemachineBrain>();
                if (brain != null) brain.ChannelMask = mainBrainMask;
                if (listenerA != null) listenerA.enabled = true;
            }
        }

        // ---- 플레이어 연결 (늦은 입장·역할 늦게 옴 대비) ----

        void OnPlayerSpawned(NetPlayer p) => ScanPlayers();

        void OnPlayerDespawned(NetPlayer p)
        {
            if (rigA != null && rigA.Target == p) rigA.Release();
            if (rigB != null && rigB.Target == p) rigB.Release();
            RefreshPresence();
        }

        void ScanPlayers()
        {
            if (rigA != null && !rigA.HasTarget) rigA.Follow(NetPlayer.Find(PlayerRole.A_Red));
            if (rigB != null && !rigB.HasTarget) rigB.Follow(NetPlayer.Find(PlayerRole.B_Blue));
            RefreshPresence();
        }

        void RefreshPresence()
        {
            bool a = rigA != null && rigA.HasTarget, b = rigB != null && rigB.HasTarget;
            string na = a ? NicknameOf(rigA.Target) : string.Empty, nb = b ? NicknameOf(rigB.Target) : string.Empty;
            if (na != nameA || nb != nameB) { nameA = na; nameB = nb; hud?.SetNames(na, nb); }
            if (a == hasA && b == hasB) return;
            hasA = a; hasB = b;
            // 보고 있던 쪽이 나가면 분할로
            if ((Mode == ViewMode.A && !hasA) || (Mode == ViewMode.B && !hasB)) SetMode(ViewMode.Split, force: true);
            else SetMode(Mode, force: true);
        }

        static string NicknameOf(NetPlayer p)
        {
            if (p == null || p.Object == null || NetBootstrap.Instance == null) return string.Empty;
            return NetBootstrap.Instance.NicknameOf(p.Object.StateAuthority) ?? string.Empty;
        }

        // ---- 화면 전환 ----

        public void SetMode(ViewMode m) => SetMode(m, force: false);

        void SetMode(ViewMode m, bool force)
        {
            if (m == ViewMode.A && !hasA) return;
            if (m == ViewMode.B && !hasB) return;
            if (!force && m == Mode) { hud?.NotifyKey(); return; } // 같은 화면 다시 누름 = 무시 (키 가이드만 다시 보임)
            Mode = m;
            if (!inCutscene)
            {
                rigA.Cam.enabled = m != ViewMode.B;
                rigB.Cam.enabled = m != ViewMode.A;
                rigA.Cam.rect = m == ViewMode.Split ? Left : Full;
                rigB.Cam.rect = m == ViewMode.Split ? Right : Full;
            }
            // 소리: 분할·A = A 위치, B = B 위치
            listenerA.enabled = m != ViewMode.B;
            listenerB.enabled = m == ViewMode.B;
            hud?.Show(m, hasA, hasB);
        }

        public void Cycle() => SetMode(Mode == ViewMode.Split ? ViewMode.A : Mode == ViewMode.A ? ViewMode.B : ViewMode.Split);

        // ---- 컷신 (지금은 받는 자리만. 컷신 시스템이 생기면 시작·끝에서 부른다) ----

        /// <summary>컷신이 자기 카메라로 전체 화면을 쓸 때. 관전자가 아니면 아무것도 안 한다</summary>
        public static void NotifyCutscene(bool started)
        {
            var c = Instance;
            if (c == null || c.inCutscene == started) return;
            if (started)
            {
                c.modeBeforeCutscene = c.Mode;
                c.inCutscene = true;
                c.rigA.Cam.enabled = false;
                c.rigB.Cam.enabled = false;
                c.hud?.SetHidden(true);
            }
            else
            {
                c.inCutscene = false;
                c.hud?.SetHidden(false);
                c.SetMode(c.modeBeforeCutscene, force: true);
            }
        }

        // ---- 매 프레임 ----

        void Update()
        {
            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 0.5f;
                ScanPlayers(); // 스폰 직후 역할(None)이 늦게 정해지는 경우
            }
            UpdateStatus();
            if (MagicVisibility.DebugShowAll != lastDebugShowAll)
            {
                lastDebugShowAll = MagicVisibility.DebugShowAll;
                rigA.ApplyMask(); rigB.ApplyMask();
            }
            if (Time.unscaledTime >= nextVoiceScan)
            {
                nextVoiceScan = Time.unscaledTime + 1f;
                MakeVoice2D();
            }
            ReadKeys();
        }

        void ReadKeys()
        {
            var kb = Keyboard.current;
            if (kb == null || hud == null) return;
            // 옵션 창이 열려 있거나 이번 프레임에 Esc로 막 닫혔으면 그쪽이 키를 쓴다 (닫는 Esc로 관전 메뉴가 다시 열리지 않게)
            bool optionsOpen = PauseMenu.IsOpen;
            bool skip = optionsOpen || optionsOpenLastFrame;
            optionsOpenLastFrame = optionsOpen;
            if (skip) return;
            if (hud.MenuOpen)
            {
                if (kb.escapeKey.wasPressedThisFrame) { hud.CloseMenu(); PauseMenu.MarkEscHandled(); }
                return;
            }
            if (kb.digit1Key.wasPressedThisFrame) SetMode(ViewMode.A);
            else if (kb.digit2Key.wasPressedThisFrame) SetMode(ViewMode.B);
            else if (kb.digit3Key.wasPressedThisFrame) SetMode(ViewMode.Split);
            else if (kb.tabKey.wasPressedThisFrame) Cycle();
            if (kb.hKey.wasPressedThisFrame) hud.ToggleVisible();
            if (kb.escapeKey.wasPressedThisFrame) { EnsureEventSystem(); hud.OpenMenu(); PauseMenu.MarkEscHandled(); }
        }

        void UpdateStatus()
        {
            var a = StatusOf(rigA); var b = StatusOf(rigB);
            if (a != statusA) { statusA = a; hud?.SetStatus(true, a); }
            if (b != statusB) { statusB = b; hud?.SetStatus(false, b); }
        }

        static MultiviewStatus StatusOf(SpectatorCameraRig rig)
        {
            if (rig == null || !rig.HasTarget) return MultiviewStatus.Disconnected;
            return rig.Target.Dead ? MultiviewStatus.Respawning : MultiviewStatus.None;
        }

        // 관전자 PC에서만: 두 플레이어 보이스가 거리와 상관없이 들리게 2D로 (플레이어끼리 설정은 그대로)
        static void MakeVoice2D()
        {
            foreach (var src in FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
                if (src.spatialBlend != 0f && src.GetComponent("Speaker") != null) src.spatialBlend = 0f;
        }

        // ---- 관전 메뉴 ----

        void OnLeaveRequested()
        {
            Debug.Log("[Multiview] 관전 종료 → 로비");
            GameServices.Session?.Leave();
        }

        void OnOptionsRequested()
        {
            EnsurePauseMenu();
            if (!PauseMenu.Exists) { Debug.LogWarning("[Multiview] 옵션 창(PauseMenu)을 만들 수 없음"); return; }
            hud.CloseMenu();
            EnsureEventSystem();
            PauseMenu.OpenOptions(); // 캐릭터가 없어 옵션 창만 뜬다(standalone). 닫기·Esc로 닫힘
        }

        // 코스 씬에는 EventSystem이 없다 (PauseMenu는 열 때 직접 만든다). 없으면 관전 메뉴 버튼이 눌리지 않는다 (2026-12-11 관전 테스트 버그).
        // 지금 씬에 귀속: 로비처럼 EventSystem이 있는 씬으로 가면 같이 사라져 2개가 되지 않는다
        static void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
            new GameObject("EventSystem (Multiview)", typeof(EventSystem), typeof(InputSystemUIInputModule));
        }

        // 옵션 창(PauseMenu)은 보통 로컬 플레이어가 만든다 → 관전자는 캐릭터가 없어 없다. 원격 플레이어의 튜닝에 있는 같은 프리팹으로 만든다
        static void EnsurePauseMenu()
        {
            if (PauseMenu.Exists) return;
            foreach (var p in PlayerController.All)
            {
                var prefab = p != null && p.Tuning != null ? p.Tuning.pauseMenuUi : null;
                if (prefab == null) continue;
                var go = Instantiate(prefab);
                go.name = prefab.name;
                return;
            }
        }
    }

    /// <summary>
    /// 관전자면 게임 씬(PlayScene_*)마다 MultiviewController를 만든다. 대기실을 거치지 않는 게임 중 입장(late join)도 이 경로로 들어온다.
    /// 관전이 끝나면(방 나감) 지운다.
    /// </summary>
    public class MultiviewBoot : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var go = new GameObject("MultiviewBoot");
            go.hideFlags = HideFlags.HideInHierarchy;
            DontDestroyOnLoad(go);
            go.AddComponent<MultiviewBoot>();
        }

        float nextCheck;

        void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 0.25f;
            bool spectator = GameServices.IsOnline && GameServices.Session != null && GameServices.Session.IsLocalSpectator;
            bool gameScene = SceneManager.GetActiveScene().name.StartsWith("PlayScene_", StringComparison.Ordinal);
            var c = MultiviewController.Instance;
            if (spectator && gameScene && c == null) MultiviewController.Create();
            else if ((!spectator || !gameScene) && c != null) Destroy(c.gameObject);
        }
    }
}
