using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.SceneManagement;
using VaroGO.Shared;
using Loop = VaroGO.Client.GameAudio.AudioLoop;

namespace VaroGO.Client
{
    /// <summary>
    /// PlayScene_Stage2의 배경음·환경음 담당 (씬 로드 때 자동 생성, 씬과 함께 사라짐). 각 PC 로컬 재생 — 동기화 없음.
    ///  - 배경음: 내 캐릭터가 있는 구역에 따라 한 번에 한 곡. Z5 미로 / Z6 용암 / Z7 오르막 / Z8 피날레(마법의 돌 연출 시작 때, 한 번 재생).
    ///    Z0~Z3 탐험곡 + Z1~Z3에서는 퍼즐 층을 겹친다.
    ///  - 깔리는 환경음: 던전 전체, Z1·Z2 낭떠러지 바람, Z6·Z7 용암. 3D: 횃불(가까운 2개)·중앙 수정.
    ///  - 3D 환경음: 레일 톱날, 철 그네 사슬, 체인 협곡, 박쥐 접근. 가까울 때만 재생하고 멀면 끈다.
    ///  - 용암 사망음: Z6에서 톱날 아닌 이유로 죽으면.
    /// 구역 판정: 씬의 "Z숫자" 뿌리 오브젝트들의 범위를 계산해 가장 가까운 구역을 쓴다. 바뀔 때 로그 [Audio] 구역.
    /// 음량은 아래 상수에서 조절한다 (옵션 창 음량이 곱해진다).
    /// </summary>
    public sealed class Stage2AudioDirector : MonoBehaviour
    {
        const string SceneName = "PlayScene_Stage2";

        const float BgmBase = 0.45f;       // 모든 배경음 공통 (음성 채팅이 우선이라 작게)
        const float BgmOut = 1.5f, BgmIn = 2f;
        const float StableTime = 1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            SceneManager.sceneLoaded += (s, _) => TryCreate(s);
            for (int i = 0; i < SceneManager.sceneCount; i++) TryCreate(SceneManager.GetSceneAt(i));
        }

        static void TryCreate(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || scene.name != SceneName) return;
            foreach (var d in FindObjectsByType<Stage2AudioDirector>(FindObjectsSortMode.None))
                if (d.gameObject.scene == scene) return;
            var go = new GameObject("Stage2AudioDirector (sound)");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<Stage2AudioDirector>();
        }

        // ---------- 구역 ----------

        struct ZoneBox { public int zone; public Bounds bounds; }
        readonly List<ZoneBox> zones = new();
        static readonly Regex ZoneName = new(@"^Z(\d)(_|$)", RegexOptions.Compiled);
        float nextScan, nextZoneEval, nextEmitter;
        int zone = -1;

        void ScanZones()
        {
            zones.Clear();
            foreach (var t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                if (t.gameObject.scene != gameObject.scene) continue;
                var m = ZoneName.Match(t.name);
                if (!m.Success) continue;
                if (t.parent != null && ZoneName.IsMatch(t.parent.name)) continue; // 부모도 Z 뿌리면 부모가 대표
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
                float vol = z.bounds.size.x * z.bounds.size.y * z.bounds.size.z;
                float score = d * 1000f + (d <= 0.01f ? vol * 1e-6f : 0f); // 안에 있으면 작은 범위가 더 구체적
                if (score < bestScore) { bestScore = score; best = z.zone; }
            }
            return best;
        }

        static PlayerController LocalPlayer()
        {
            var all = PlayerController.All;
            for (int i = 0; i < all.Count; i++) if (all[i] != null && all[i].IsLocal) return all[i];
            return null;
        }

        // ---------- 배경음: 한 번에 한 곡. 곡이 바뀌면 이전 곡이 먼저 사라진 뒤 새 곡이 들어온다 ----------

        Loop maze, lava, ascent, finale, explore, puzzle, room, abyss, bubble;
        MagicStoneFinale finaleStone;
        string playing, rawWant, wantStable;
        float rawSince;

        string DesiredTrack()
        {
            if (finaleStone != null && finaleStone.Started) return "finale";
            switch (zone)
            {
                case 5: return "maze";
                case 6: return "lava";
                case 7: return "ascent";
                case 8: return "finale";
                case 0: case 1: case 2: case 3: return "explore";
                default: return null; // 곡 없는 구역은 조용
            }
        }

        Loop TrackLoop(string t) => t switch { "maze" => maze, "lava" => lava, "ascent" => ascent, "finale" => finale, "explore" => explore, _ => null };

        void Start()
        {
            // 곡들은 볼륨 0으로 시작해 구역에 따라 올린다 (같은 순간 시작해야 전환이 매끄럽다)
            maze = GameAudio.Loop("bgm_s2_maze", AudioKind.Bgm, 0f, BgmIn);
            lava = GameAudio.Loop("bgm_s2_lava", AudioKind.Bgm, 0f, BgmIn);
            ascent = GameAudio.Loop("bgm_s2_ascent", AudioKind.Bgm, 0f, BgmIn);
            explore = GameAudio.Loop("bgm_s2_explore", AudioKind.Bgm, 0f, BgmIn);
            puzzle = GameAudio.Loop("bgm_s2_puzzle_layer", AudioKind.Bgm, 0f, BgmIn);
            room = GameAudio.Loop("amb_s2_dungeon_room", AudioKind.Bgm, 0.25f, 2f);
            abyss = GameAudio.Loop("amb_s2_abyss_wind", AudioKind.Bgm, 0f, 1.5f);
            bubble = GameAudio.Loop("amb_s2_lava_bubble", AudioKind.Bgm, 0f, 1.5f);
        }

        void OnDestroy()
        {
            foreach (var l in new[] { maze, lava, ascent, finale, explore, puzzle, room, abyss, bubble }) l?.Stop(1f);
            foreach (var m in emitters) m.loop?.Stop(0.5f);
        }

        void ApplyMix()
        {
            // 구역 경계에서 판정이 왔다 갔다 해도 곡이 흔들리지 않게, 같은 곡을 StableTime 동안 원할 때만 바꾼다
            string raw = DesiredTrack();
            if (raw != rawWant) { rawWant = raw; rawSince = Time.time; }
            string want = Time.time - rawSince >= StableTime ? rawWant : wantStable;
            wantStable = want;

            if (want != playing)
            {
                // 이전 곡이 완전히 사라진 뒤에만 새 곡을 들여온다 → 두 곡이 동시에 들리지 않는다
                var old = playing != null ? TrackLoop(playing) : null;
                old?.SetVolume(0f, BgmOut);
                if (old == null || old.Level <= 0.005f)
                {
                    Debug.Log($"[Audio] S2 BGM {playing ?? "없음"} → {want ?? "없음"}");
                    playing = want;
                }
            }

            // 피날레는 한 번만 재생하는 곡: 들어올 때 새로 시작한다
            if (playing == "finale" && finale == null) finale = GameAudio.Loop("bgm_s2_finale", AudioKind.Bgm, 0f, 0.5f, false);
            foreach (var t in new[] { "maze", "lava", "ascent", "finale", "explore" })
            {
                if (t == playing && want == playing) TrackLoop(t)?.SetVolume(BgmBase, BgmIn);
                else if (t != playing) TrackLoop(t)?.SetVolume(0f, BgmOut);
            }

            puzzle?.SetVolume(playing == "explore" && want == playing && zone >= 1 ? BgmBase * 0.7f : 0f, BgmIn);
            abyss?.SetVolume(zone == 1 || zone == 2 ? 0.35f : 0f, 2f);
            bubble?.SetVolume(zone == 6 ? 0.4f : zone == 7 ? 0.15f : 0f, 2f);
        }

        // ---------- 오브젝트 고유의 3D 소리 (가까울 때만 재생, 멀면 끈다) ----------

        sealed class Emitter
        {
            public Transform t; public string sound; public float volume, min, max; public System.Func<bool> active; public Loop loop;
        }
        readonly List<Emitter> emitters = new();
        readonly HashSet<Object> registered = new();
        readonly HashSet<Transform> torches = new();
        readonly List<Transform> nearTorches = new(), sorted = new();

        void Add(Component c, string sound, float vol, float min, float max, System.Func<bool> active = null)
        {
            if (c == null || !registered.Add(c)) return;
            emitters.Add(new Emitter { t = c.transform, sound = sound, volume = vol, min = min, max = max, active = active });
        }

        void BuildEmitters()
        {
            foreach (var s in FindObjectsByType<RailSaw>(FindObjectsSortMode.None)) Add(s, "amb_s2_saw_loop", 0.7f, 3f, 28f);
            foreach (var s in FindObjectsByType<IronSwing>(FindObjectsSortMode.None)) Add(s, "amb_s2_swing_chain", 0.5f, 3f, 24f);
            foreach (var c in FindObjectsByType<ChainChasm>(FindObjectsSortMode.None))
            {
                var cc = c;
                // 협곡 구간 안에 내 캐릭터가 있을 때만 (코스 가운데에서 크게 들린다)
                Add(c, "amb_s2_chain_move", 0.45f, 8f, 45f, () => { var me = LocalPlayer(); return cc != null && me != null && cc.InCourse(me); });
            }
            foreach (var b in FindObjectsByType<CarrierBat>(FindObjectsSortMode.None))
            {
                var bb = b;
                Add(b, "sfx_s2_bat_approach", 0.8f, 3f, 35f, () => bb != null && bb.IsFlying);
            }
            finaleStone = finaleStone != null ? finaleStone : FindFirstObjectByType<MagicStoneFinale>();
            Add(finaleStone, "amb_s2_stone_hum", 0.6f, 4f, 22f);
            foreach (var t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                if (t.name != "Torch_Bracket" && t.name != "Z7_Torch_Light" && t.name != "BridgeTorch_Light") continue;
                var tr = t;
                torches.Add(tr);
                Add(tr, "amb_s2_torch", 0.5f, 1.5f, 10f, () => nearTorches.Contains(tr));
            }
        }

        void UpdateEmitters(Vector3 listener)
        {
            if (Time.unscaledTime < nextEmitter) return;
            nextEmitter = Time.unscaledTime + 0.3f;
            // 횃불은 가까운 2개만
            sorted.Clear();
            foreach (var t in torches) if (t != null) sorted.Add(t);
            sorted.Sort((a, b) => (a.position - listener).sqrMagnitude.CompareTo((b.position - listener).sqrMagnitude));
            nearTorches.Clear();
            for (int i = 0; i < sorted.Count && i < 2; i++) nearTorches.Add(sorted[i]);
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

        // ---------- 용암 사망음 ----------

        readonly HashSet<PlayerController> hooked = new();
        float lastLavaDeath;

        void HookPlayers()
        {
            foreach (var p in PlayerController.All)
            {
                if (p == null || !hooked.Add(p)) continue;
                var who = p;
                p.EventRaised += e => { if (e == PlayerEvent.Died) OnDied(who); };
            }
        }

        void OnDied(PlayerController p)
        {
            if (p == null || zone != 6 || Time.time - lastLavaDeath < 2f) return;
            // 톱날에 닿아 죽었으면 톱날 소리가 이미 난다
            foreach (var s in FindObjectsByType<RailSaw>(FindObjectsSortMode.None))
                if (Vector3.Distance(p.transform.position + Vector3.up * 0.9f, s.transform.position) < 3f) return;
            lastLavaDeath = Time.time;
            GameAudio.PlayAt("sfx_s2_lava_death", p.transform.position, 0.9f, 1f, null, 5f, 40f);
        }

        // ---------- 매 프레임 ----------

        void Update()
        {
            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + (zones.Count == 0 ? 2f : 10f); // 늦게 생기는 것도 잡는다
                ScanZones();
                BuildEmitters();
                HookPlayers();
            }

            var me = LocalPlayer();
            Vector3 pos = me != null ? me.transform.position : (Camera.main != null ? Camera.main.transform.position : Vector3.zero);

            if (Time.unscaledTime >= nextZoneEval)
            {
                nextZoneEval = Time.unscaledTime + 0.4f;
                int z = ZoneAt(pos);
                if (z != zone) { Debug.Log($"[Audio] S2 구역 {zone} → {z}"); zone = z; }
                ApplyMix();
            }

            UpdateEmitters(pos);
        }
    }
}
