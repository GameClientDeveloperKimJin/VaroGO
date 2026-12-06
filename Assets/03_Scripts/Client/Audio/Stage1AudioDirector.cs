using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.SceneManagement;
using VaroGO.Client.Map;
using Loop = VaroGO.Client.GameAudio.AudioLoop;

namespace VaroGO.Client
{
    /// <summary>
    /// PlayScene_Stage1의 배경음·환경음 담당 (씬 로드 때 자동 생성, 씬과 함께 사라짐). 각 PC 로컬 재생 — 동기화 없음.
    ///  - 배경음: 내 캐릭터가 있는 구역(Z0~Z8)에 따라 층을 겹친다.
    ///      Z0~Z2 숲 탐험 / Z3 + 퍼즐 레이어 / Z4 퍼즐 레이어 강조 / Z5~Z7 위험 레이어 / Z8 출구 곡
    ///      동굴(CaveDarkness 안)에서는 모든 곡을 줄이고 조용한 동굴 곡 + 물 떨어지는 소리만.
    ///  - 환경음: 숲 바람·새·곤충(동굴 밖), 협곡 바람(Z4·Z7), 동굴 박쥐 간간이.
    ///  - 효과음 일부: 버섯으로 날아오른 동안 바람, 낙석 버티기·떨림, 출구 포털 공명.
    /// 구역 판정: 씬의 "Z숫자_" 로 시작하는 뿌리 오브젝트들의 범위를 계산해 가장 가까운 구역을 쓴다. 바뀔 때 로그 [Audio] 구역.
    /// 음량 숫자는 아래 상수에서 조절한다 (옵션 창 음량이 곱해진다).
    /// </summary>
    public sealed class Stage1AudioDirector : MonoBehaviour
    {
        const string SceneName = "PlayScene_Stage1";

        // ---- 음량 (0~1) ----
        const float BgmBase = 0.45f;       // 모든 배경음 공통 (음성 채팅이 우선이라 작게)
        const float ForestWindVol = 0.35f, BirdsVol = 0.3f, CanyonVol = 0.4f, CaveDripVol = 0.5f;
        const float ZoneFade = 2.5f;       // 구역이 바뀔 때 층이 바뀌는 시간
        const float CaveFade = 1.5f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            SceneManager.sceneLoaded += (s, _) => TryCreate(s);
            for (int i = 0; i < SceneManager.sceneCount; i++) TryCreate(SceneManager.GetSceneAt(i));
        }

        static void TryCreate(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || scene.name != SceneName) return;
            foreach (var d in FindObjectsByType<Stage1AudioDirector>(FindObjectsSortMode.None))
                if (d.gameObject.scene == scene) return;
            var go = new GameObject("Stage1AudioDirector (sound)");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<Stage1AudioDirector>();
        }

        // ---------- 구역 ----------

        struct ZoneBox { public int zone; public Bounds bounds; }
        readonly List<ZoneBox> zones = new();
        static readonly Regex ZoneName = new(@"^Z(\d)_", RegexOptions.Compiled);
        float nextZoneScan;
        int zone = -1;
        float nextZoneEval;

        void ScanZones()
        {
            zones.Clear();
            foreach (var t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                if (t.gameObject.scene != gameObject.scene) continue;
                var m = ZoneName.Match(t.name);
                if (!m.Success) continue;
                // 부모도 Z 뿌리면 부모가 대표
                if (t.parent != null && ZoneName.IsMatch(t.parent.name)) continue;
                Bounds b = default; bool any = false;
                foreach (var r in t.GetComponentsInChildren<Renderer>(false))
                {
                    if (r is ParticleSystemRenderer) continue;
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
                if (any) zones.Add(new ZoneBox { zone = m.Groups[1].Value[0] - '0', bounds = b });
            }
        }

        int ZoneAt(Vector3 p)
        {
            int best = -1; float bestScore = float.MaxValue;
            foreach (var z in zones)
            {
                float d = Mathf.Sqrt(z.bounds.SqrDistance(p));
                // 안에 있으면 작은 범위가 더 구체적이다 (점수 = 거리, 같으면 부피)
                float vol = z.bounds.size.x * z.bounds.size.y * z.bounds.size.z;
                float score = d * 1000f + (d <= 0.01f ? vol * 1e-6f : 0f);
                if (score < bestScore) { bestScore = score; best = z.zone; }
            }
            return best;
        }

        // ---------- 소리들 ----------

        Loop explore, puzzle, danger, cave, exit, forestWind, birds, canyon, drip, air;
        readonly List<CaveDarkness> caves = new();
        bool inCave;
        float nextBat;
        float nextShake;

        // 낙석 버티기
        readonly Dictionary<RockfallZone, Loop> braces = new();
        readonly Dictionary<RockfallZone, int> heldCount = new();
        readonly HashSet<RockfallZone> hooked = new();
        float nextHook;

        // 공중 바람
        float airUntil;

        void OnEnable() => JumpMushroom.Bounced += OnBounced;

        void OnDisable()
        {
            JumpMushroom.Bounced -= OnBounced;
        }

        void OnDestroy()
        {
            foreach (var l in new[] { explore, puzzle, danger, cave, exit, forestWind, birds, canyon, drip, air }) l?.Stop(1f);
            foreach (var m in emitters) m.loop?.Stop(0.5f);
            foreach (var kv in braces) kv.Value?.Stop(0.5f);
            foreach (var z in new List<RockfallZone>(hooked)) if (z != null) z.SlotPhaseChanged -= OnSlotPhase;
        }

        void Start()
        {
            // 층 배경음은 같은 순간에 같이 시작해야 박자가 맞는다 (볼륨 0으로 시작해 구역에 따라 올림)
            explore = GameAudio.Loop("bgm_s1_explore", AudioKind.Bgm, 0f, ZoneFade);
            puzzle = GameAudio.Loop("bgm_s1_puzzle_layer", AudioKind.Bgm, 0f, ZoneFade);
            forestWind = GameAudio.Loop("amb_s1_forest_wind", AudioKind.Sfx, 0f, 2f);
            birds = GameAudio.Loop("amb_s1_birds_insects", AudioKind.Sfx, 0f, 2f);
            canyon = GameAudio.Loop("amb_s1_canyon_wind", AudioKind.Sfx, 0f, 3f);
            cave = GameAudio.Loop("bgm_s1_cave_quiet", AudioKind.Bgm, 0f, BgmIn);
        }

        void Update()
        {
            if (Time.unscaledTime >= nextZoneScan)
            {
                nextZoneScan = Time.unscaledTime + (zones.Count == 0 ? 2f : 20f); // 늦게 생기는 것도 잡는다
                ScanZones();
                caves.Clear();
                caves.AddRange(FindObjectsByType<CaveDarkness>(FindObjectsSortMode.None));
            }
            if (Time.unscaledTime >= nextHook) { nextHook = Time.unscaledTime + 1f; HookScene(); }

            var me = LocalPlayer();
            Vector3 pos = me != null ? me.transform.position : (Camera.main != null ? Camera.main.transform.position : Vector3.zero);

            if (Time.unscaledTime >= nextZoneEval)
            {
                nextZoneEval = Time.unscaledTime + 0.4f;
                int z = ZoneAt(pos);
                if (z != zone)
                {
                    Debug.Log($"[Audio] 구역 {zone} → {z}");
                    zone = z;
                }
                bool nowCave = false;
                foreach (var c in caves) if (c != null && c.IsInside(pos)) { nowCave = true; break; }
                if (nowCave != inCave) { inCave = nowCave; OnCaveChanged(); }
                ApplyMix();
            }

            if (inCave && Time.time >= nextBat)
            {
                nextBat = Time.time + Random.Range(10f, 20f);
                var around = Random.onUnitSphere; around.y = Mathf.Abs(around.y) * 0.5f + 0.5f;
                GameAudio.PlayAt("sfx_s1_cave_bats", pos + around * Random.Range(6f, 12f), 0.5f);
            }

            UpdateEmitters(pos);
            UpdateAir(me);
            UpdateRockShake();
        }

        static PlayerController LocalPlayer()
        {
            var all = PlayerController.All;
            for (int i = 0; i < all.Count; i++) if (all[i] != null && all[i].IsLocal) return all[i];
            return null;
        }

        void OnCaveChanged()
        {
            if (inCave) drip = GameAudio.Loop("amb_s1_cave_drip", AudioKind.Sfx, CaveDripVol, CaveFade);
            else { drip?.Stop(CaveFade); drip = null; }
        }

        // ---------- 배경음: 한 번에 한 곡만. 곡이 바뀌면 이전 곡이 먼저 사라진 뒤 새 곡이 들어온다 ----------
        const float BgmOut = 1.5f, BgmIn = 2f;
        string playing;      // 지금 들리는(또는 들어오는) 곡
        const float StableTime = 1f;
        string rawWant, wantStable;
        float rawSince;

        string DesiredTrack()
        {
            // 배경음은 한 번에 한 곡: 동굴 > Z3·Z4 퍼즐곡 > Z8 출구곡 > 나머지 탐험곡 (danger_layer는 쓰지 않음)
            if (inCave) return "cave";
            switch (zone)
            {
                case 3: case 4: return "puzzle";
                case 8: return "exit";
                default: return "explore";
            }
        }

        Loop TrackLoop(string t) => t switch { "explore" => explore, "puzzle" => puzzle, "danger" => danger, "cave" => cave, "exit" => exit, _ => null };

        void ApplyMix()
        {
            // 구역 경계에서 판정이 왔다 갔다 해도 곡이 흔들리지 않게, 같은 곡을 StableTime 동안 원할 때만 바꾼다
            string raw = DesiredTrack();
            if (raw != rawWant) { rawWant = raw; rawSince = Time.time; }
            string want = playing == null || Time.time - rawSince >= StableTime ? rawWant : (wantStable ?? playing);
            wantStable = want;
            if (playing == null) playing = want;
            if (want != playing)
            {
                // 이전 곡이 완전히 사라진 뒤에만 새 곡을 들여온다 → 두 곡이 동시에 들리지 않는다
                var old = TrackLoop(playing);
                old?.SetVolume(0f, BgmOut);
                if (old == null || old.Level <= 0.005f)
                {
                    if (playing == "exit") { exit?.Stop(0.1f); exit = null; } // 다시 들어오면 처음부터
                    Debug.Log($"[Audio] BGM {playing} → {want}");
                    playing = want;
                }
            }

            if (playing == "exit" && exit == null) exit = GameAudio.Loop("bgm_s1_exit", AudioKind.Bgm, 0f, BgmIn);
            foreach (var t in new[] { "explore", "puzzle", "danger", "cave", "exit" })
            {
                if (t == playing && want == playing) TrackLoop(t)?.SetVolume(BgmBase, BgmIn);
                else if (t != playing) TrackLoop(t)?.SetVolume(0f, BgmOut);
                // t == playing 이지만 다른 곡을 원하는 중이면 위 if 블록이 이미 줄이는 중
            }

            float outdoor = inCave ? 0f : 1f;
            forestWind?.SetVolume(ForestWindVol * outdoor, 2f);
            birds?.SetVolume(BirdsVol * outdoor, 2f);
            canyon?.SetVolume((zone == 4 || zone == 7) && !inCave ? CanyonVol : 0f, 3f);
        }

        // ---------- 버섯으로 날아오른 동안 바람 ----------

        void OnBounced(JumpMushroom m)
        {
            var me = LocalPlayer();
            if (me == null || (me.transform.position - m.transform.position).sqrMagnitude > 4f * 4f) return;
            airUntil = Time.time + 8f; // 최대 8초, 착지하면 바로 끈다
            airStart = Time.time;
        }

        float airStart;

        void UpdateAir(PlayerController me)
        {
            bool flying = me != null && Time.time < airUntil && !(me.IsGrounded && Time.time - airStart > 0.4f);
            if (!flying && Time.time < airUntil && me != null && me.IsGrounded) airUntil = 0f;
            if (flying)
            {
                if (air == null || !air.IsPlaying) air = GameAudio.Loop("amb_s1_air_rush", AudioKind.Sfx, 0.7f, 0.3f);
                air?.SetVolume(0.7f);
            }
            else if (air != null)
            {
                air.Stop(0.4f); air = null;
            }
        }

        // ---------- 낙석 버티기·떨림, 출구 포털 ----------

        void HookScene()
        {
            foreach (var z in FindObjectsByType<RockfallZone>(FindObjectsSortMode.None))
                if (hooked.Add(z)) { z.SlotPhaseChanged += OnSlotPhase; }

            if (!emittersBuilt) BuildEmitters();
        }

        // ---------- 오브젝트 고유의 3D 소리 (가까울 때만 재생, 멀면 끈다) ----------
        sealed class Emitter
        {
            public Transform t; public string sound; public float volume, min, max; public System.Func<bool> active; public Loop loop;
        }
        readonly List<Emitter> emitters = new();
        bool emittersBuilt;
        float nextEmitter;

        void Add(Transform t, string sound, float vol, float min, float max, System.Func<bool> active = null)
        {
            if (t != null) emitters.Add(new Emitter { t = t, sound = sound, volume = vol, min = min, max = max, active = active });
        }

        void BuildEmitters()
        {
            var fp = FindFirstObjectByType<FlightPortal>();
            if (fp == null && Time.time < 5f) return; // 씬이 아직 다 안 떴을 수 있다
            emittersBuilt = true;
            if (fp != null) Add(fp.transform, "amb_s1_exit_portal_hum", 0.6f, 3f, 28f);
            // Z4 시간 발판: 켜져 있는 동안 웅웅
            foreach (var z in FindObjectsByType<HiddenPath.Blockout.Z4ExpiryWarning>(FindObjectsSortMode.None))
            {
                var zz = z;
                Add(z.transform, "amb_s1_platform_hum", 0.45f, 2f, 16f, () => zz != null && zz.Lit);
            }
        }

        void UpdateEmitters(Vector3 listener)
        {
            if (Time.unscaledTime < nextEmitter) return;
            nextEmitter = Time.unscaledTime + 0.3f;
            foreach (var m in emitters)
            {
                bool want = m.t != null && m.t.gameObject.activeInHierarchy
                    && (m.t.position - listener).sqrMagnitude < (m.max * 1.1f) * (m.max * 1.1f)
                    && (m.active == null || m.active());
                if (want && (m.loop == null || !m.loop.IsPlaying))
                {
                    var tr = m.t;
                    m.loop = GameAudio.Loop(m.sound, AudioKind.Sfx, m.volume, 0.6f, true, () => tr != null ? tr.position : Vector3.zero, m.min, m.max);
                }
                else if (!want && m.loop != null) { m.loop.Stop(0.5f); m.loop = null; }
            }
        }

        void OnSlotPhase(int slot, RockPhase ph, RockPhase before)
        {
            foreach (var z in hooked)
            {
                if (z == null) continue;
                bool holding = z.AnyHeldSlot() >= 0;
                braces.TryGetValue(z, out var l);
                if (holding && (l == null || !l.IsPlaying))
                {
                    var zz = z;
                    braces[z] = GameAudio.Loop("sfx_s1_rockfall_brace", AudioKind.Sfx, 0.8f, 0.2f, true, () => zz != null ? zz.AlcovePosition(Mathf.Max(0, zz.AnyHeldSlot())) : Vector3.zero, 8f, 70f);
                }
                else if (!holding && l != null) { l.Stop(0.3f); braces.Remove(z); }
            }
        }

        void UpdateRockShake()
        {
            if (Time.time < nextShake) return;
            foreach (var z in hooked)
            {
                if (z == null || !z.HoldWarning) continue;
                nextShake = Time.time + 2.2f; // 흔들림 소리가 끝나갈 때쯤 다시
                GameAudio.PlayAt("sfx_s1_rockfall_shake", z.AlcovePosition(Mathf.Max(0, z.AnyHeldSlot())), 0.9f, 1f, null, 8f, 70f);
                break;
            }
        }
    }
}
