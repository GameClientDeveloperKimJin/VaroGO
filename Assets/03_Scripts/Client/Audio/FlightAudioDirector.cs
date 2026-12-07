using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using VaroGO.Shared;
using Loop = VaroGO.Client.GameAudio.AudioLoop;

namespace VaroGO.Client
{
    /// <summary>
    /// PlayScene_Flight의 배경음·환경음·진행 효과음 담당 (씬 로드 때 자동 생성). 각 PC 로컬 재생 — 동기화 없음.
    ///  - 배경음은 한 번에 한 곡: 소환~카운트다운 intro / T1~T3 main / T4 storm_layer / T5~착륙 calm. 곡이 바뀌면 이전 곡이 사라진 뒤 새 곡이 들어온다.
    ///  - 환경음: 비행 중 바람(속도에 따라 커짐, T5부터 고요한 바람), T4 폭풍, 뗏목 흔들림.
    ///  - 진행 효과음: 뗏목 조립, 카운트다운 틱/출발, 이륙, 착륙, 재도전, 좌우 급선회.
    /// 장애물·번개·내구도·좌석 소리는 각 스크립트가 직접 낸다.
    /// </summary>
    public sealed class FlightAudioDirector : MonoBehaviour
    {
        const string SceneName = "PlayScene_Flight";
        const float BgmBase = 0.45f, BgmOut = 1.5f, BgmIn = 2f, StableTime = 0.8f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            SceneManager.sceneLoaded += (s, _) => TryCreate(s);
            for (int i = 0; i < SceneManager.sceneCount; i++) TryCreate(SceneManager.GetSceneAt(i));
        }

        static void TryCreate(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || scene.name != SceneName) return;
            foreach (var d in FindObjectsByType<FlightAudioDirector>(FindObjectsSortMode.None))
                if (d.gameObject.scene == scene) return;
            var go = new GameObject("FlightAudioDirector (sound)");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<FlightAudioDirector>();
        }

        FlightCourse course;
        readonly Dictionary<string, Loop> bgm = new();
        static readonly string[] Tracks = { "intro", "main", "storm", "calm" };
        static string FileOf(string t) => t switch { "intro" => "bgm_flt_intro", "main" => "bgm_flt_main", "storm" => "bgm_flt_storm_layer", _ => "bgm_flt_calm" };
        string playing = "", rawWant = "", wantStable = "";
        float rawSince;
        Loop wind, calmWind, storm, raft;
        int countdownCount;

        // 뗏목 조립 소리 예약
        float nextAssemble = -1f; int assembleLeft;
        // 카운트다운 틱 예약
        float nextTick = -1f; int tickLeft;
        float lastTurn = -10f, lastSign;

        void Start()
        {
            foreach (var t in Tracks) bgm[t] = GameAudio.Loop(FileOf(t), AudioKind.Bgm, 0f, BgmIn);
            wind = GameAudio.Loop("amb_flt_wind", AudioKind.Bgm, 0f, 1.5f);
            calmWind = GameAudio.Loop("amb_flt_calm_wind", AudioKind.Bgm, 0f, 2f);
            storm = GameAudio.Loop("amb_flt_storm", AudioKind.Bgm, 0f, 2f);
            raft = GameAudio.Loop("amb_flt_raft", AudioKind.Bgm, 0f, 1.5f);
        }

        void OnDestroy()
        {
            foreach (var kv in bgm) kv.Value?.Stop(1f);
            wind?.Stop(1f); calmWind?.Stop(1f); storm?.Stop(1f); raft?.Stop(1f);
            if (course != null) { course.PhaseChanged -= OnPhase; }
        }

        void Update()
        {
            if (course == null)
            {
                course = FindFirstObjectByType<FlightCourse>();
                if (course == null) return;
                course.PhaseChanged += OnPhase;
            }
            var phase = course.Phase;
            int zone = course.ZoneIndex;
            UpdateBgm(phase, zone);
            UpdateAmbience(phase, zone);
            UpdateScheduled(phase);
            UpdateTurn(phase);
        }

        string DesiredBgm(FlightPhase phase, int zone)
        {
            switch (phase)
            {
                case FlightPhase.Summoning: case FlightPhase.Boarding: case FlightPhase.Countdown: return "intro";
                case FlightPhase.Flying: return zone <= 2 ? "main" : zone == 3 ? "storm" : "calm";
                case FlightPhase.Landing: case FlightPhase.Arrived: return "calm";
                default: return ""; // Idle·Failed: 조용히
            }
        }

        void UpdateBgm(FlightPhase phase, int zone)
        {
            string raw = DesiredBgm(phase, zone);
            if (raw != rawWant) { rawWant = raw; rawSince = Time.time; }
            string want = Time.time - rawSince >= StableTime ? rawWant : wantStable;
            wantStable = want;
            if (want != playing)
            {
                Loop old = playing != "" && bgm.TryGetValue(playing, out var o) ? o : null;
                old?.SetVolume(0f, BgmOut);
                if (old == null || old.Level <= 0.005f)
                {
                    Debug.Log($"[Audio] Flight BGM {(playing == "" ? "(없음)" : playing)} → {(want == "" ? "(없음)" : want)}");
                    playing = want;
                }
            }
            foreach (var kv in bgm)
            {
                if (kv.Key == playing && want == playing) kv.Value?.SetVolume(BgmBase, BgmIn);
                else if (kv.Key != playing) kv.Value?.SetVolume(0f, BgmOut);
            }
        }

        void UpdateAmbience(FlightPhase phase, int zone)
        {
            bool flying = phase == FlightPhase.Flying;
            float speed01 = course.MaxForwardSpeed > 0f ? Mathf.Clamp01(course.ForwardSpeed / course.MaxForwardSpeed) : 0.5f;
            bool calm = zone >= 4;
            wind?.SetVolume(flying && !calm ? 0.25f + 0.35f * speed01 : 0f, 1.5f);
            calmWind?.SetVolume((flying || phase == FlightPhase.Landing) && calm ? 0.35f : 0f, 2f);
            storm?.SetVolume(flying && zone == 3 ? 0.55f : 0f, 2f);
            raft?.SetVolume(flying ? 0.2f : 0f, 1.5f);
        }

        void OnPhase(FlightPhase phase)
        {
            switch (phase)
            {
                case FlightPhase.Summoning:
                    countdownCount = 0;
                    assembleLeft = 5;
                    nextAssemble = Time.time + course.AssemblyDelay;
                    break;
                case FlightPhase.Countdown:
                    countdownCount++;
                    if (countdownCount > 1) GameAudio.Play2D("sfx_flt_retry", 0.8f);
                    tickLeft = 3;
                    nextTick = Time.time;
                    break;
                case FlightPhase.Flying:
                    nextTick = -1f;
                    GameAudio.Play2D("ui_flt_countdown_go", 0.9f);
                    GameAudio.Play2D("sfx_flt_takeoff", 0.9f);
                    break;
                case FlightPhase.Landing:
                    GameAudio.Play2D("sfx_flt_landing", 0.9f);
                    break;
            }
        }

        void UpdateScheduled(FlightPhase phase)
        {
            if (phase == FlightPhase.Summoning && assembleLeft > 0 && nextAssemble > 0f && Time.time >= nextAssemble)
            {
                float span = Mathf.Max(1f, course.SummonDuration - 2f - course.AssemblyDelay) / 5f; // 조립이 끝나는 시점까지 균등하게
                GameAudio.Play2D("sfx_flt_raft_assemble", 0.8f, Random.Range(0.97f, 1.03f));
                assembleLeft--;
                nextAssemble = Time.time + span;
            }
            if (phase == FlightPhase.Countdown && tickLeft > 0 && nextTick >= 0f && Time.time >= nextTick)
            {
                GameAudio.Play2D("ui_flt_countdown_tick", 0.8f, tickLeft == 1 ? 1.15f : 1f);
                tickLeft--;
                nextTick = Time.time + course.CountdownDuration / 3f;
            }
        }

        void UpdateTurn(FlightPhase phase)
        {
            if (phase != FlightPhase.Flying || course.State == null) { lastSign = 0f; return; }
            float v = course.State.LateralVelocity;
            float sign = Mathf.Abs(v) < 0.5f ? 0f : Mathf.Sign(v);
            // 좌우가 빠르게 뒤집힐 때(급선회) 한 번
            if (sign != 0f && lastSign != 0f && sign != lastSign && Time.time - lastTurn > 1f)
            {
                lastTurn = Time.time;
                GameAudio.Play2D("sfx_flt_turn", 0.7f);
            }
            if (sign != 0f) lastSign = sign;
        }
    }
}
