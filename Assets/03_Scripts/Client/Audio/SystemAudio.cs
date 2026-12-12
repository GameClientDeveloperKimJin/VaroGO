using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VaroGO.Net;
using VaroGO.Shared;
using Loop = VaroGO.Client.GameAudio.AudioLoop;

namespace VaroGO.Client
{
    /// <summary>
    /// 타이틀·로비의 배경음/환경음, 로비 진행 소리, 체크포인트·씬 전환 소리 (김정훈 사운드, 2026-12-12).
    /// 게임 시작 때 한 번 만들어 계속 남는다. 서버 코드는 고치지 않고 NetBootstrap 상태를 읽기만 한다. 각 PC 로컬 재생.
    /// </summary>
    public sealed class SystemAudio : MonoBehaviour
    {
        const string TitleScene = "TitleScene", LobbyScene = "LobbyScene";
        const float BgmVolume = 0.45f;

        static readonly Dictionary<string, float> nextAt = new();

        /// <summary>interval 안에 같은 소리를 다시 내지 않는 2D 재생</summary>
        public static void Once(string name, float volume = 1f, float interval = 0.1f)
        {
            float now = Time.unscaledTime;
            if (nextAt.TryGetValue(name, out float t) && now < t && t - now <= interval) return;
            nextAt[name] = now + interval;
            GameAudio.Play2D(name, volume);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var go = new GameObject("SystemAudio (sound)");
            DontDestroyOnLoad(go);
            go.AddComponent<SystemAudio>();
        }

        Loop titleBgm, titleWind, lobbyBgm, portalIdle;
        string scene;

        void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
        void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        void Start() => Enter(SceneManager.GetActiveScene().name);

        void OnSceneLoaded(Scene s, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single || scene == null) return;
            // 타이틀 → 로비는 시작음(ui_ttl_start)이 전환음을 겸한다
            if (!(scene == TitleScene && s.name == LobbyScene)) Once("ui_com_scene_transition", 0.8f, 1f);
            Enter(s.name);
        }

        void Enter(string name)
        {
            scene = name;
            Toggle(ref titleBgm, name == TitleScene, "bgm_ttl_whimsical", AudioKind.Bgm, BgmVolume);
            Toggle(ref titleWind, name == TitleScene, "amb_ttl_forest_wind", AudioKind.Bgm, 0.3f);
            Toggle(ref lobbyBgm, name == LobbyScene, "bgm_lob_theme", AudioKind.Bgm, BgmVolume);
            wasInRoom = false;
            if (name == LobbyScene) HookLobbyButtons();
        }

        static void Toggle(ref Loop loop, bool on, string sound, AudioKind kind, float volume)
        {
            if (on && loop == null) { loop = GameAudio.Loop(sound, kind, volume, 1.5f); }
            else if (!on && loop != null) { loop.Stop(1f); loop = null; }
        }

        static void HookLobbyButtons()
        {
            foreach (var b in FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                string sound = b.name switch
                {
                    "RefreshButton" => "ui_lob_refresh",
                    "CopyCodeButton" => "ui_lob_code_copy",
                    "PasteButton" => "ui_lob_code_paste",
                    _ => null,
                };
                if (sound != null) b.onClick.AddListener(() => Once(sound, 0.9f));
            }
        }

        // ---------- 로비 상태 ----------

        SessionState lastState = SessionState.Idle;
        bool wasInRoom, wasAllReady;
        readonly RoomSlot[] lastSlots = new RoomSlot[2];
        string lastJoinError = string.Empty;

        void UpdateLobby()
        {
            var net = NetBootstrap.Instance;
            if (net == null) return;
            var state = net.State;
            bool inRoom = state == SessionState.WaitingPartner || state == SessionState.Lobby;

            if (state != lastState)
            {
                if (state == SessionState.Browsing && scene == LobbyScene) Once("ui_lob_connected", 0.8f, 2f);
                if (inRoom && (lastState == SessionState.Connecting || lastState == SessionState.Browsing || lastState == SessionState.Idle))
                    Once(net.IsRoomHost ? "ui_lob_room_create" : "ui_lob_room_join", 0.9f, 2f);
                if (state == SessionState.LoadingCourse && lastState == SessionState.Lobby) Once("sfx_lob_game_start", 1f, 3f);
                lastState = state;
            }

            if (net.JoinError != lastJoinError)
            {
                lastJoinError = net.JoinError;
                if (!string.IsNullOrEmpty(lastJoinError)) Once("ui_com_denied", 0.8f);
            }

            bool anyEmpty = false;
            if (inRoom)
            {
                bool allReady = true;
                for (int i = 0; i < 2; i++)
                {
                    var now = net.GetSlot(i);
                    var old = lastSlots[i];
                    lastSlots[i] = now;
                    anyEmpty |= !now.Present;
                    allReady &= now.Present && now.Ready;
                    if (!wasInRoom || !now.Present || !old.Present) continue;
                    if (now.Team != old.Team && now.Team != PlayerRole.None)
                        Once(now.Team == PlayerRole.A_Red ? "ui_lob_team_red" : "ui_lob_team_blue", 0.9f);
                    if (now.Ready != old.Ready) Once(now.Ready ? "ui_lob_ready_on" : "ui_lob_ready_off", 0.9f);
                }
                if (wasInRoom && allReady && !wasAllReady) Once("ui_lob_all_ready", 0.9f, 1f);
                wasAllReady = allReady;
            }
            wasInRoom = inRoom;
            Toggle(ref portalIdle, inRoom && anyEmpty && scene == LobbyScene, "amb_lob_portal_idle", AudioKind.Sfx, 0.25f);
        }

        // ---------- 체크포인트 ----------

        ICheckpointState checkpoints;
        int lastOrder = -1;

        void UpdateCheckpoints()
        {
            var current = GameServices.Checkpoints;
            if (current != checkpoints)
            {
                checkpoints = current;
                lastOrder = current != null ? current.ActiveOrder : -1;
                return;
            }
            if (current == null) return;
            int order = current.ActiveOrder;
            if (order > lastOrder) Once("ui_com_checkpoint", 0.8f, 1f);
            lastOrder = order;
        }

        void Update()
        {
            UpdateLobby();
            UpdateCheckpoints();
        }
    }
}
