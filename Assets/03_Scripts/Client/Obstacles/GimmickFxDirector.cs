using System.Collections.Generic;
using DG.Tweening;
using Unity.Cinemachine;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// 프리팹을 건드리지 않고 붙는 기믹 연출 모음 (게임 시작 시 자동 생성, 씬마다 하나). 각 PC 로컬 연출, timeScale 무관.
    ///  - 낙석 밀어 떨어뜨리기 성공(RockfallZone.RockShoved): 민 사람 앞 흙먼지 + 쿵 소리 + 가까우면 카메라 흔들림
    ///  - 가시 넝쿨에 묶이는 순간(PlayerController.IsBound 켜짐, 원격 포함): 몸 주변 가시 파편 + 소리 + 내 캐릭터면 흔들림
    ///  - 줄 활강(ZipRope): 출발 소리·먼지, 끝 도착 쿵·먼지·흔들림, 뛰어내려 착지할 때 먼지·소리
    ///  - 체크포인트 선돌: 자식 Point Light를 활성 전엔 꺼 두고, 팀원 모두 도착하면 서서히 켬 (부활할 때 문양 반짝임은 따로)
    ///  - 딱따구리가 플레이어 머리 쪼기: 쪼일 때마다 고개 움찔 + 머리 위 별 + 불티, 털어내면 별이 흩어지고 고개가 젖혀짐
    /// 씬의 RockfallZone·PlayerController를 1초마다 다시 찾아 구독한다(나중에 생성되는 것 포함).
    /// </summary>
    public class GimmickFxDirector : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (_, __) => EnsureInstance();
            EnsureInstance();
        }

        static GimmickFxDirector instance;

        static void EnsureInstance()
        {
            if (instance != null) return;
            var go = new GameObject("GimmickFxDirector (fx)");
            instance = go.AddComponent<GimmickFxDirector>();
            DontDestroyOnLoad(go);
        }

        const float RockImpulse = 0.35f, BoundImpulse = 0.2f, ImpulseRange = 18f;

        readonly HashSet<RockfallZone> rockZones = new();
        readonly HashSet<ZipRope> zips = new();
        readonly Dictionary<PlayerController, bool> bound = new();
        readonly List<PlayerController> players = new();
        CinemachineImpulseSource impulse;
        ParticleSystem ps;
        float nextScan;

        void Awake()
        {
            Checkpoint.PlayerRespawnedHere += OnCheckpointRespawn;
            impulse = gameObject.AddComponent<CinemachineImpulseSource>();
            // 코드로 붙이면 Legacy(신호 없음)로 시작해 아무것도 안 흔들린다 → 에디터에서 붙일 때 기본값과 같게
            var def = impulse.ImpulseDefinition;
            def.ImpulseType = CinemachineImpulseDefinition.ImpulseTypes.Uniform;
            def.ImpulseShape = CinemachineImpulseDefinition.ImpulseShapes.Bump;
            def.ImpulseDuration = 0.25f;
        }

        void Update()
        {
            UpdateFall();
            UpdateSwing();
            UpdatePeck();
            UpdateStones();
            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 1f;
                Scan();
            }

            for (int i = players.Count - 1; i >= 0; i--)
            {
                var p = players[i];
                if (p == null) { players.RemoveAt(i); continue; }
                bool now = p.IsBound;
                bound.TryGetValue(p, out bool was);
                if (now && !was) OnBound(p);
                else if (!now && was && !p.IsDead) OnFreed(p);
                bound[p] = now;
            }
        }

        void Scan()
        {
            foreach (var z in FindObjectsByType<RockfallZone>(FindObjectsSortMode.None))
                if (rockZones.Add(z)) { var zz = z; z.RockShoved += role => OnShoved(zz, role); }
            rockZones.RemoveWhere(z => z == null);

            foreach (var z in FindObjectsByType<ZipRope>(FindObjectsSortMode.None))
                if (zips.Add(z))
                {
                    var zz = z;
                    z.RideStateChanged += st => OnZipState(zz, st);
                    z.Dismounted += role => OnZipLand(PlayerOf(role));
                    z.Repelled += i => OnZipRepelled(zz, i);
                    z.Hit += i => OnZipHit(zz, i);
                    z.Failed += () => OnZipFailed(zz);
                    z.Dodged += i => OnZipDodged(zz, i);
                }
            zips.RemoveWhere(z => z == null);

            foreach (var p in FindObjectsByType<PlayerController>(FindObjectsSortMode.None))
                if (!bound.ContainsKey(p))
                {
                    bound[p] = p.IsBound;
                    players.Add(p);
                    var pp = p;
                    p.EventRaised += e => { if (e == PlayerEvent.Respawned && pp != null && !pp.IsLocal) StartCoroutine(RemoteCheckpointGlow(pp)); };
                }
        }

        void OnShoved(RockfallZone zone, PlayerRole holder)
        {
            var p = PlayerOf(holder);
            var at = p != null ? p.transform.position + p.transform.forward * 1.2f : zone.transform.position;
            Burst(at + Vector3.up * 0.3f, new Color(0.62f, 0.52f, 0.4f, 1f), 40, 3f, new Vector2(0.25f, 0.6f));
            AudioSource.PlayClipAtPoint(TempSfx.Thud, at, 1f);
            Shake(at, RockImpulse);
        }

        // ---------- 줄 활강 ----------
        const float ZipArriveImpulse = 0.3f;
        const float ZipNearRange = 6f;

        // ---------- 체크포인트 부활: 선돌 문양 반짝임 ----------
        // 내 캐릭터: Checkpoint.PlayerRespawnedHere (정확한 체크포인트). 파트너: 원격 Respawned 뒤 위치가 맞춰지면 가장 가까운 체크포인트.
        // 문양 발광(_EmissiveColor)을 돌 전용 재질 복사본에서 잠깐 올렸다 내린다 — 공용 재질은 그대로.
        static readonly int EmissiveId = Shader.PropertyToID("_EmissiveColor");
        // 원래 문양 색이 이미 HDR로 포화(하늘색 8)라 배수만 올리면 화면에 차이가 안 보인다 → 흰빛 쪽으로 색을 옮기며 올린다.
        // 부활 직후 화면 페이드(0.25초)에 가리지 않게 살짝 늦게 시작하고 잠깐 유지한다.
        const float GlowDelay = 0.15f, GlowRise = 0.1f, GlowHold = 0.35f, GlowFall = 1.0f;
        const float GlowWhiten = 0.65f, GlowBoost = 2.5f, RemoteMatchRange = 6f;

        // ---------- 체크포인트 선돌 빛: 활성 전 꺼 두고, 팀원 모두 도착하면 켬 (2026-12-07 KJ) ----------
        // 선돌 프리팹(P_fwOF_Standing_Stone_0x)마다 자식 "Point Light"가 있다 → 체크포인트 전에는 그 오브젝트를 비활성,
        // 활성되면 다시 켜고 밝기를 0에서 원래 값까지 서서히 올린다.
        // Light만 끄면 문양 자체(재질 _EmissiveColor 청록 발광)는 계속 빛나므로, 문양 발광도 돌 전용 재질 복사본에서 같이 0 ↔ 원래 값.
        // 조건은 체크포인트 원판 색과 같다(Order <= ActiveOrder 이고 도착 기록 있음). 온라인은 NetCheckpointState 규칙(두 역할 모두 도착),
        // 오프라인은 OfflineBootstrap.checkpointRequireBoth 설정을 그대로 따른다. 각 PC가 동기화된 상태를 보고 로컬로 켠다.
        const float StoneLightTime = 1.6f;   // 활성 순간 밝아지는 시간
        static readonly bool StoneAllScenes = false;   // false = Stage1만. Stage2 체크포인트 돌에도 쓰려면 true
        class StoneLights
        {
            public Transform stone;
            public List<(Light l, float intensity)> lights;
            public bool lit, orphan; // orphan = 체크포인트 없는 선돌 (항상 꺼짐)
            public Tween tween;
        }
        readonly Dictionary<Transform, StoneLights> stoneLights = new();
        float nextStoneScan;

        StoneLights LightsOf(Transform stone)
        {
            if (stoneLights.TryGetValue(stone, out var sl)) return sl;
            var list = new List<(Light l, float intensity)>();
            foreach (var l in stone.GetComponentsInChildren<Light>(true)) list.Add((l, l.intensity));
            if (list.Count == 0) return null;
            sl = new StoneLights { stone = stone, lights = list };
            stoneLights[stone] = sl;
            return sl;
        }

        static void SetLights(StoneLights sl, bool on, float k)
        {
            foreach (var (l, i) in sl.lights)
            {
                if (l == null) continue;
                if (l.gameObject.activeSelf != on) l.gameObject.SetActive(on);
                l.intensity = i * k;
            }
        }

        // 문양 발광 상태 (돌 전용 재질 복사본) — 체크포인트 켜짐 + 부활 반짝임
        class StoneState
        {
            public Transform stone;
            public List<(Renderer r, Color baseColor)> parts;
            public List<(Material m, Color baseColor)> mats; // 이 돌 전용 재질 복사본
            public float level, glowK;
            public Tween glow;
        }
        readonly Dictionary<Transform, StoneState> stones = new();

        // PC 렌더 설정(PC_RPAsset)은 GPU Resident Drawer가 켜져 있어 MaterialPropertyBlock 값이 화면에 안 먹을 수 있다
        // → 돌마다 재질 복사본(renderer.materials)을 만들어 그 복사본의 _EmissiveColor만 바꾼다. 공용 재질·다른 돌은 그대로.
        StoneState StoneOf(Transform stone)
        {
            if (stone == null) return null;
            if (stones.TryGetValue(stone, out var st)) return st;
            var list = new List<(Renderer r, Color baseColor)>();
            var mats = new List<(Material m, Color baseColor)>();
            foreach (var r in stone.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                bool any = false;
                foreach (var sm in r.sharedMaterials)
                    if (sm != null && sm.HasProperty(EmissiveId)) { any = true; break; }
                if (!any) continue;
                var inst = r.materials; // 이 렌더러 전용 복사본
                foreach (var m in inst)
                    if (m != null && m.HasProperty(EmissiveId)) mats.Add((m, m.GetColor(EmissiveId)));
                list.Add((r, mats[mats.Count - 1].baseColor));
            }
            if (list.Count == 0) return null;
            st = new StoneState { stone = stone, parts = list, mats = mats, level = 1f };
            stones[stone] = st;
            return st;
        }

        void ApplyStone(StoneState st)
        {
            foreach (var (m, c) in st.mats)
            {
                if (m == null) continue;
                var hot = Color.Lerp(c, Color.white * Mathf.Max(1f, c.maxColorComponent), GlowWhiten) * GlowBoost;
                m.SetColor(EmissiveId, Color.LerpUnclamped(c * st.level, hot, st.glowK));
            }
        }

        static bool CheckpointActive(Checkpoint cp, ICheckpointState s)
            => s != null && cp.Order <= s.ActiveOrder
               && (s.IsReached(cp.Order, PlayerRole.A_Red) || s.IsReached(cp.Order, PlayerRole.B_Blue));

        void UpdateStones()
        {
            var state = GameServices.Checkpoints;
            var cps = Checkpoint.All;
            for (int i = 0; i < cps.Count; i++)
            {
                var cp = cps[i];
                if (cp == null) continue;
                var sp = cp.SpawnPoint;
                if (sp == cp.transform) continue; // 돌 없이 자기 위치가 부활 지점
                if (!StoneAllScenes && !cp.gameObject.scene.name.Contains("Stage1")) continue;
                bool isNew = !stoneLights.ContainsKey(sp);
                var sl = LightsOf(sp);
                if (sl == null) continue;
                var st = StoneOf(sp); // 문양 재질 발광 (없으면 null)
                bool want = CheckpointActive(cp, state);
                if (isNew)
                {
                    // 처음 본 돌: 현재 상태로 바로 (늦게 들어옴·씬 재진입·부활 뒤에도 같은 모습)
                    sl.lit = want;
                    SetLights(sl, want, 1f);
                    if (st != null) { st.level = want ? 1f : 0f; ApplyStone(st); }
                    continue;
                }
                if (want == sl.lit) continue;
                sl.lit = want;
                sl.tween?.Kill();
                if (want)
                {
                    float k = 0f;
                    SetLights(sl, true, 0f);
                    sl.tween = DOTween.To(() => k, v =>
                    {
                        k = v; SetLights(sl, true, k);
                        if (st != null) { st.level = k; ApplyStone(st); }
                    }, 1f, StoneLightTime).SetEase(Ease.InOutSine).SetLink(sp.gameObject);
                    // 처음 켜지는 순간에만 이펙트. 입구(시작 지점)·씬 시작 직후 자동 도착은 조용히 켠다
                    if (cp.Order > 0 && Time.timeSinceLevelLoad > AwakenQuietTime) StoneAwaken(sp);
                }
                else
                {
                    SetLights(sl, false, 1f); // 상태 초기화(새 판) 등
                    if (st != null) { st.level = 0f; ApplyStone(st); }
                }
            }
            // 사라진 돌 정리 + 체크포인트 없는 선돌 찾기
            if (Time.unscaledTime >= nextStoneScan) // 첫 프레임부터, 이후 1초마다
            {
                nextStoneScan = Time.unscaledTime + 1f;
                DarkenOrphanStones();
                List<Transform> dead = null;
                foreach (var kv in stoneLights) if (kv.Key == null) (dead ??= new List<Transform>()).Add(kv.Key);
                if (dead != null) foreach (var d in dead) { stoneLights[d].tween?.Kill(); stoneLights.Remove(d); }
                dead = null;
                foreach (var kv in stones) if (kv.Key == null) (dead ??= new List<Transform>()).Add(kv.Key);
                if (dead != null)
                    foreach (var d in dead)
                    {
                        var st = stones[d];
                        st.glow?.Kill();
                        foreach (var (m, _) in st.mats) if (m != null) Destroy(m); // 복사본 정리
                        stones.Remove(d);
                    }
            }
        }

        // 체크포인트와 짝이 없는 선돌(예: Z2 T1 섬 돌)은 부활 지점이 아니므로 항상 꺼 둔다 (2026-12-07 KJ: 리스폰 돌만 체크포인트 뒤 빛남).
        // 선돌 = 자식 Point Light가 있고 TriForge 선돌 재질(M_fwOF_Standing_Stones_*)을 쓰는 오브젝트. 횃불 등 다른 Point Light는 제외.
        void DarkenOrphanStones()
        {
            foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var stone = l.transform.parent;
                if (stone == null || l.type != LightType.Point || stoneLights.ContainsKey(stone)) continue;
                if (!StoneAllScenes && !stone.gameObject.scene.name.Contains("Stage1")) continue;
                if (!IsStandingStone(stone)) continue;
                var sl = LightsOf(stone);
                if (sl == null) continue;
                sl.lit = false; sl.orphan = true;
                SetLights(sl, false, 1f);
                var st = StoneOf(stone);
                if (st != null) { st.level = 0f; ApplyStone(st); }
            }
        }

        static bool IsStandingStone(Transform t)
        {
            foreach (var r in t.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                    if (m != null && m.name.Contains("Standing_Stones")) return true;
            return false;
        }

        // ---------- 선돌 깨어남 이펙트 (2026-12-07 KJ: 문양 활성화 순간 눈에 띄게) ----------
        // 1) 문양 섬광(점광원 번쩍) 2) 바닥에서 퍼지는 청록 빛 파동 링 두 겹 3) 돌을 감싸는 짧은 빛기둥
        // 4) 돌 둘레에서 나선을 그리며 오르는 빛 알갱이. 전부 런타임 생성(VARCO·에셋 없음), 1.5초 안에 사라짐. 로컬 재생.
        const float AwakenQuietTime = 4f; // 씬 시작 후 이 시간 안에 켜지는 건 이펙트 없이 (시작 지점 자동 도착)
        static readonly Color AwakenColor = new Color(0.3f, 0.95f, 1f, 1f);
        static Texture2D ringTex, pillarTex, moteTex;
        Material ringMat, pillarMat;
        ParticleSystem motePs;

        void StoneAwaken(Transform stone)
        {
            var rs = stone.GetComponentsInChildren<MeshRenderer>();
            if (rs.Length == 0) return;
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            // 바닥 높이: 돌 아래로 쏴서 돌 아닌 땅
            float groundY = b.min.y;
            foreach (var h in Physics.RaycastAll(new Vector3(b.center.x, b.max.y + 0.5f, b.center.z), Vector3.down, b.size.y + 4f, ~(1 << 2), QueryTriggerInteraction.Ignore))
                if (!h.collider.transform.IsChildOf(stone)) { groundY = h.point.y; break; }
            var foot = new Vector3(b.center.x, groundY + 0.06f, b.center.z);
            float radius = Mathf.Max(b.extents.x, b.extents.z);
            var lightT = stone.GetComponentInChildren<Light>(true);
            var glyph = lightT != null ? lightT.transform.position : b.center;

            // 1) 문양 섬광
            Flash(glyph, AwakenColor, 12f, 0.9f, burst: false);
            // 2) 빛 파동 링 두 겹
            Ring(foot, radius * 0.6f, radius + 5f, 1.1f, 0f);
            Ring(foot + Vector3.up * 0.02f, radius * 0.4f, radius + 3f, 0.9f, 0.18f);
            // 3) 빛기둥
            Pillar(foot, b.size.y + 6f, radius * 1.6f + 0.6f, 1.3f);
            // 4) 나선으로 오르는 빛 알갱이
            Motes(foot, radius + 0.5f, b.size.y + 2f);
            if (TempSfx.Chime != null) AudioSource.PlayClipAtPoint(TempSfx.Chime, glyph, 0.6f);
        }

        void Ring(Vector3 at, float from, float to, float time, float delay)
        {
            if (ringMat == null) ringMat = FxMat("M_StoneRing (runtime)", RingTex());
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "StoneRing (fx)";
            Destroy(go.GetComponent<Collider>());
            go.transform.position = at;
            go.transform.rotation = Quaternion.Euler(90f, Random.Range(0f, 360f), 0f);
            go.transform.localScale = Vector3.one * from * 2f;
            var mr = go.GetComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var m = new Material(ringMat);
            mr.sharedMaterial = m;
            var c = HdrColor(3f); c.a = 0f; m.color = c;
            var seq = DOTween.Sequence().SetLink(go);
            seq.AppendInterval(delay);
            seq.Append(go.transform.DOScale(to * 2f, time).SetEase(Ease.OutCubic));
            seq.Join(DOTween.To(() => m.color.a, a => { var cc = m.color; cc.a = a; m.color = cc; }, 1f, time * 0.12f));
            seq.Insert(delay + time * 0.25f, DOTween.To(() => m.color.a, a => { var cc = m.color; cc.a = a; m.color = cc; }, 0f, time * 0.75f).SetEase(Ease.InQuad));
            seq.OnComplete(() => { Destroy(m); Destroy(go); });
        }

        void Pillar(Vector3 foot, float height, float width, float time)
        {
            if (pillarMat == null) pillarMat = FxMat("M_StonePillar (runtime)", PillarTex());
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "StonePillar (fx)";
            Destroy(go.GetComponent<Collider>());
            var mr = go.GetComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var m = new Material(pillarMat);
            mr.sharedMaterial = m;
            float w = 0f, a = 0f;
            System.Action apply = () =>
            {
                if (go == null) return;
                var cam = Camera.main;
                go.transform.position = foot + Vector3.up * (height * 0.5f);
                if (cam != null) // 세로축은 고정하고 카메라 쪽으로만 돌림
                {
                    var d = cam.transform.position - go.transform.position; d.y = 0f;
                    if (d.sqrMagnitude > 0.001f) go.transform.rotation = Quaternion.LookRotation(-d.normalized, Vector3.up);
                }
                go.transform.localScale = new Vector3(Mathf.Max(0.001f, width * w), height, 1f);
                var c = HdrColor(2.2f); c.a = a; m.color = c;
            };
            apply();
            var seq = DOTween.Sequence().SetLink(go);
            seq.Append(DOTween.To(() => w, v => w = v, 1f, time * 0.18f).SetEase(Ease.OutBack, 2f));
            seq.Join(DOTween.To(() => a, v => a = v, 1f, time * 0.12f));
            seq.Append(DOTween.To(() => w, v => w = v, 0.25f, time * 0.82f).SetEase(Ease.InQuad));
            seq.Join(DOTween.To(() => a, v => a = v, 0f, time * 0.82f).SetEase(Ease.InQuad));
            seq.OnUpdate(() => apply());
            seq.OnComplete(() => { Destroy(m); Destroy(go); });
        }

        void Motes(Vector3 foot, float radius, float rise)
        {
            if (motePs == null) motePs = MakeMotePs();
            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            const int n = 36;
            for (int i = 0; i < n; i++)
            {
                float ang = i * Mathf.PI * 2f / n * 2f + Random.Range(-0.15f, 0.15f); // 두 바퀴 나선
                float h = (float)i / n;
                var dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                var tangent = new Vector3(-dir.z, 0f, dir.x);
                ep.position = foot + dir * radius * Random.Range(0.8f, 1.1f) + Vector3.up * (h * 0.8f);
                ep.velocity = Vector3.up * Random.Range(rise * 0.45f, rise * 0.7f) + tangent * 1.6f - dir * 0.35f;
                ep.startSize = Random.Range(0.12f, 0.26f);
                ep.startLifetime = Random.Range(1.0f, 1.5f);
                ep.startColor = Color.Lerp(AwakenColor, Color.white, Random.Range(0f, 0.5f));
                motePs.Emit(ep, 1);
            }
        }

        ParticleSystem MakeMotePs()
        {
            var go = new GameObject("StoneMotes (fx)");
            go.transform.SetParent(transform, false);
            var p = go.AddComponent<ParticleSystem>();
            p.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = p.main;
            main.playOnAwake = false; main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f; main.maxParticles = 300; main.gravityModifier = 0f;
            var em = p.emission; em.enabled = false;
            var sh = p.shape; sh.enabled = false;
            var drag = p.limitVelocityOverLifetime; drag.enabled = true; drag.dampen = 0.08f; drag.limit = 2.5f;
            var sz = p.sizeOverLifetime; sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.3f), new Keyframe(0.15f, 1f), new Keyframe(1f, 0f)));
            var col = p.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.1f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.sharedMaterial = FxMat("M_StoneMote (runtime)", MoteTex());
            r.sharedMaterial.color = new Color(2.2f, 2.2f, 2.2f, 1f); // 블룸에 걸리게 밝게
            p.Play();
            return p;
        }

        static Color HdrColor(float k) => new Color(AwakenColor.r * k, AwakenColor.g * k, AwakenColor.b * k, 1f);

        static Material FxMat(string name, Texture2D tex)
        {
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            Material m;
            if (sh != null)
            {
                m = new Material(sh) { name = name };
                // 더하기 블렌드 (빛처럼 겹칠수록 밝게)
                m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 2f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
                m.SetInt("_ZWrite", 0);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                m.SetTexture("_BaseMap", tex);
                m.SetColor("_BaseColor", Color.white);
                m.SetFloat("_Cull", 0f);
            }
            else m = new Material(Shader.Find("Sprites/Default")) { name = name };
            m.mainTexture = tex;
            return m;
        }

        static Texture2D RingTex()
        {
            if (ringTex != null) return ringTex;
            const int n = 128;
            ringTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "StoneRing (runtime)" };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float r = new Vector2(x - n * 0.5f + 0.5f, y - n * 0.5f + 0.5f).magnitude / (n * 0.5f);
                    float band = Mathf.Exp(-Mathf.Pow((r - 0.86f) / 0.07f, 2f));     // 밝은 테두리
                    float inner = Mathf.Clamp01(r / 0.86f) * 0.25f * (r < 0.86f ? 1f : 0f); // 안쪽 옅은 빛
                    float a = Mathf.Clamp01(band + inner * inner * 4f);
                    ringTex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            ringTex.Apply();
            return ringTex;
        }

        static Texture2D PillarTex()
        {
            if (pillarTex != null) return pillarTex;
            const int w = 32, h = 128;
            pillarTex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "StonePillar (runtime)" };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float u = Mathf.Abs((x + 0.5f) / w * 2f - 1f);
                    float v = (y + 0.5f) / h;
                    float side = Mathf.Pow(1f - u, 2.2f);
                    float vert = Mathf.Clamp01(v / 0.08f) * Mathf.Pow(1f - v, 1.4f); // 아래 진하고 위로 갈수록 옅게
                    pillarTex.SetPixel(x, y, new Color(1f, 1f, 1f, side * vert));
                }
            pillarTex.Apply();
            return pillarTex;
        }

        static Texture2D MoteTex()
        {
            if (moteTex != null) return moteTex;
            const int n = 32;
            moteTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "StoneMote (runtime)" };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float r = new Vector2(x - n * 0.5f + 0.5f, y - n * 0.5f + 0.5f).magnitude / (n * 0.5f);
                    float a = Mathf.Clamp01(1f - r); a = a * a * (0.6f + 0.4f * (r < 0.25f ? 1f : 0f));
                    moteTex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            moteTex.Apply();
            return moteTex;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStoneFxStatics() { ringTex = null; pillarTex = null; moteTex = null; }

        void OnDestroy() => Checkpoint.PlayerRespawnedHere -= OnCheckpointRespawn;

        void OnCheckpointRespawn(Checkpoint cp, PlayerController p)
        {
            if (cp != null) GlowStone(cp);
        }

        System.Collections.IEnumerator RemoteCheckpointGlow(PlayerController p)
        {
            yield return new WaitForSeconds(0.15f); // 위치 동기화가 따라오도록
            if (p == null) yield break;
            Checkpoint best = null; float bestD = RemoteMatchRange * RemoteMatchRange;
            foreach (var cp in FindObjectsByType<Checkpoint>(FindObjectsSortMode.None))
            {
                float d = (cp.SpawnPoint.position - p.transform.position).sqrMagnitude;
                if (d < bestD) { bestD = d; best = cp; }
            }
            if (best != null) GlowStone(best);
        }

        // 체크포인트 부활: 선돌 문양 반짝임 (지형 물결은 2026-12-11 KJ 요청으로 취소)
        void GlowStone(Checkpoint cp)
        {
            if (cp == null) return;
            var stone = cp.SpawnPoint;
            var st = StoneOf(stone);
            if (st == null)
            {
                // 선돌이 없는 체크포인트(Stage2 등): 물결 + 부활 자리에 작은 빛 펄스·빛 가루
                if (stone == null) return;
                var plainColor = new Color(0.3f, 0.7f, 1f, 1f);
                var plainPos = stone.position + Vector3.up * 0.9f;
                DOVirtual.DelayedCall(GlowDelay, () =>
                {
                    Flash(plainPos, plainColor, 10f, 1.2f, burst: false);
                    Trail(plainPos, Vector3.up, plainColor, 40, 1.8f, new Vector2(0.12f, 0.26f));
                }).SetLink(stone.gameObject);
                return;
            }
            var list = st.parts;

            st.glow?.Kill();
            st.glowK = 0f;
            var seq = DOTween.Sequence().SetLink(stone.gameObject);
            seq.AppendInterval(GlowDelay);
            seq.Append(DOTween.To(() => st.glowK, v => { st.glowK = v; ApplyStone(st); }, 1f, GlowRise).SetEase(Ease.OutQuad));
            seq.AppendInterval(GlowHold);
            seq.Append(DOTween.To(() => st.glowK, v => { st.glowK = v; ApplyStone(st); }, 0f, GlowFall).SetEase(Ease.InOutSine));
            seq.OnComplete(() => { st.glowK = 0f; ApplyStone(st); });
            st.glow = seq;

            // 문양 앞 빛 펄스 + 위로 피어오르는 빛 가루
            var b = list[0].r.bounds;
            foreach (var (r, _) in list) if (r != null) b.Encapsulate(r.bounds);
            var glowColor = list[0].baseColor.maxColorComponent > 0f ? (list[0].baseColor / list[0].baseColor.maxColorComponent) : new Color(0.3f, 0.7f, 1f);
            glowColor.a = 1f;
            var center = b.center;
            DOVirtual.DelayedCall(GlowDelay, () =>
            {
                Flash(center, glowColor, 8f, 1.2f, burst: false); // 사방으로 튀는 조각 없이 빛만
                Trail(center, Vector3.up, glowColor, 30, 1.6f, new Vector2(0.08f, 0.18f));
                // 부활 소리는 PlayerReactionFx의 sfx_com_respawn 하나만 낸다 (임시 차임 제거, 2026-12-11 KJ)
            }).SetLink(stone.gameObject);
        }

        // ---------- 딱따구리 (격퇴·밧줄 끊김·추락) ----------
        // 깃털·나무 파편 본 이펙트는 ZipRope가 낸다(featherVfx/woodVfx). 여기서는 섬광·흔들림·소리·보조 파티클만.
        const float RepelImpulse = 0.25f, SnapImpulse = 0.8f, FallShake = 0.12f;
        ZipRope fallingZip;
        AudioSource windSource;
        float nextFallShake;

        // ---------- 짚라인 흔들기 (2026-12-04 방식 변경: 두 사람이 같은 방향 A/D를 길게 눌러 밧줄을 흔든다) ----------
        // 타고 있는 내 화면만: 크게 흔들리면 바람 소리, 끝에서 되돌아올 때 삐걱 + 약한 흔들림,
        // 두 사람이 서로 반대로 누르면(힘이 상쇄) 손잡이가 부르르 떠는 소리.
        const float SwingBig = 0.6f, SwingTurnImpulse = 0.12f, RattleInterval = 0.14f, DodgeImpulse = 0.1f;
        ZipRope swingZip;
        float lastSwing, lastSwingVel, nextRattle;
        AudioSource swingWind;
        static AudioClip creak, whoosh;

        void UpdateSwing()
        {
            ZipRope zip = null;
            foreach (var z in zips)
                if (z != null && z.LocalRiding && (z.CurrentRideState == ZipRideState.Moving || z.CurrentRideState == ZipRideState.Damaged)) { zip = z; break; }

            if (zip != swingZip) { swingZip = zip; lastSwing = zip != null ? zip.Swing01 : 0f; lastSwingVel = 0f; }
            float target = 0f;
            if (zip != null)
            {
                float s = zip.Swing01;
                float vel = (s - lastSwing) / Mathf.Max(0.0001f, Time.deltaTime);
                // 끝에서 되돌아옴 = 크게 흔들린 상태에서 움직이는 방향이 바뀜
                if (Mathf.Abs(s) > SwingBig && Mathf.Abs(lastSwingVel) > 0.05f && Mathf.Sign(vel) != Mathf.Sign(lastSwingVel) && Mathf.Abs(vel) > 0.05f)
                {
                    Play2D(CreakClip(), 0.5f, Random.Range(0.9f, 1.1f));
                    ShakeLocal(SwingTurnImpulse);
                }
                if (Mathf.Abs(vel) > 0.05f) lastSwingVel = vel;
                lastSwing = s;
                target = Mathf.InverseLerp(0.4f, 1f, Mathf.Abs(s)) * 0.4f;

                // 서로 반대로 누름 → 손잡이 부르르
                int a = zip.LeanOf(PlayerRole.A_Red), b = zip.LeanOf(PlayerRole.B_Blue);
                if (a != 0 && b != 0 && a != b && Mathf.Abs(zip.SwingDrive) < 0.01f && Time.time >= nextRattle)
                {
                    nextRattle = Time.time + RattleInterval;
                    Play2D(TempSfx.Click, 0.25f, Random.Range(0.55f, 0.75f));
                }
            }

            if (swingWind == null)
            {
                if (target <= 0f) return;
                swingWind = gameObject.AddComponent<AudioSource>();
                swingWind.clip = WindClip(); swingWind.loop = true; swingWind.spatialBlend = 0f; swingWind.volume = 0f;
                swingWind.Play();
            }
            swingWind.volume = Mathf.MoveTowards(swingWind.volume, target, Time.deltaTime * 1.5f);
            swingWind.pitch = 0.9f + 0.4f * Mathf.Abs(lastSwing);
        }

        // 새가 빈 자리를 휙 지나감 (흔들어서 피함)
        void OnZipDodged(ZipRope zip, int i)
        {
            var at = zip.HazardPosition(i);
            if (zip.LocalRiding)
            {
                Play2D(WhooshClip(), 0.6f, Random.Range(0.95f, 1.15f));
                ShakeLocal(DodgeImpulse);
            }
            else AudioSource.PlayClipAtPoint(WhooshClip(), at, 0.5f);
        }

        AudioSource sfx2D;
        void Play2D(AudioClip clip, float volume, float pitch)
        {
            if (clip == null) return;
            if (sfx2D == null) { sfx2D = gameObject.AddComponent<AudioSource>(); sfx2D.spatialBlend = 0f; sfx2D.playOnAwake = false; }
            sfx2D.pitch = pitch;
            sfx2D.PlayOneShot(clip, volume);
        }

        // 임시 삐걱 소리: 낮은 톱니파가 떨리며 미끄러짐 (0.3초)
        static AudioClip CreakClip()
        {
            if (creak != null) return creak;
            const int rate = 22050; int n = (int)(rate * 0.3f);
            var d = new float[n]; float ph = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float f = 140f + 60f * Mathf.Sin(t * 40f) - 50f * t;
                ph += f / rate; ph -= Mathf.Floor(ph);
                float env = Mathf.Sin(t * Mathf.PI) * (0.7f + 0.3f * Mathf.Sin(t * 90f));
                d[i] = (ph * 2f - 1f) * env * 0.5f;
            }
            creak = AudioClip.Create("TempCreak", n, 1, rate, false); creak.SetData(d, 0);
            return creak;
        }

        // 임시 바람 가르는 소리: 노이즈가 커졌다 작아지며 높낮이가 내려감 (0.45초)
        static AudioClip WhooshClip()
        {
            if (whoosh != null) return whoosh;
            const int rate = 22050; int n = (int)(rate * 0.45f);
            var d = new float[n]; float lp = 0f; var rng = new System.Random(11);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += (white - lp) * Mathf.Lerp(0.5f, 0.08f, t);
                float env = Mathf.Pow(Mathf.Sin(t * Mathf.PI), 1.5f);
                d[i] = lp * env * 1.6f;
            }
            whoosh = AudioClip.Create("TempWhoosh", n, 1, rate, false); whoosh.SetData(d, 0);
            return whoosh;
        }

        void OnZipRepelled(ZipRope zip, int i)
        {
            var at = zip.HazardPosition(i);
            var perch = zip.PerchPositionOf(i);
            Flash(at, new Color(1f, 0.95f, 0.75f), 4f, 0.25f);
            // 튕겨 날아가는 방향(붙어 있던 자리 → 딱따구리 쪽)으로 깃털 꼬리
            var away = at - perch; away.y = Mathf.Max(away.y, 0.2f);
            away = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.up;
            Trail(at, away, new Color(0.85f, 0.8f, 0.7f, 1f), 14, 5f, new Vector2(0.06f, 0.14f));
            if (zip.LocalRiding) ShakeLocal(RepelImpulse);

            // 머리 쪼던 새를 털어냄: 머리에서 통 튕겨 나감 — 별이 사방으로 흩어지고, 맞던 사람 고개가 뒤로 젖혀졌다 돌아옴
            var victim = PlayerOf(zip.HazardTarget(i));
            if (victim != null)
            {
                Trail(perch, Vector3.up, new Color(1f, 0.88f, 0.3f, 1f), 16, 3.5f, new Vector2(0.08f, 0.16f));
                Burst(perch, Color.white, 8, 2.5f, new Vector2(0.05f, 0.1f));
                headKick[victim] = -1f; // 음수 = 뒤로 젖힘
                AudioSource.PlayClipAtPoint(TempSfx.Click, perch, 0.7f);
                if (victim.IsLocal) { Play2D(WhooshClip(), 0.45f, 1.4f); Rumble(0.3f, 0.5f, 0.12f); }
            }
            StopPeck(zip, i);
        }

        void OnZipHit(ZipRope zip, int i)
        {
            var at = zip.PerchPositionOf(i);
            bool onPlayer = zip.HazardTarget(i) != PlayerRole.None;
            if (!GameAudio.Has("sfx_s1_zip_rope_snap")) { AudioSource.PlayClipAtPoint(TempSfx.Click, at, 1f); AudioSource.PlayClipAtPoint(TempSfx.Thud, at, 1f); } // 소리 파일이 있으면 ZipRope가 낸다
            Flash(at, new Color(1f, 0.85f, 0.6f), 3f, 0.2f);
            // 플레이어 머리 쪼기였으면 나무 부스러기 대신 노란 별 (밧줄이 아니라 사람이 맞음)
            if (onPlayer) Burst(at, new Color(1f, 0.85f, 0.3f, 1f), 24, 3.5f, new Vector2(0.08f, 0.18f));
            else Burst(at, new Color(0.55f, 0.38f, 0.22f, 1f), 30, 4f, new Vector2(0.08f, 0.2f));
            var victim = onPlayer ? PlayerOf(zip.HazardTarget(i)) : null;
            if (victim != null) { headKick[victim] = 1.4f; if (victim.IsLocal) Rumble(0.6f, 0.8f, 0.25f); }
            StopPeck(zip, i);
            if (zip.LocalRiding) ShakeLocal(SnapImpulse);
            else Shake(at, SnapImpulse * 0.4f);
        }

        // ---------- 딱따구리가 플레이어 머리 쪼기 (2026-12-07, ZipRope.HazardTarget) ----------
        // 새 머리 동작(ZipRope: sin(t·16) 위쪽 반)에 맞춰 부리가 정수리에 닿을 때마다:
        //  맞는 사람 고개가 움찔(아래로 끄덕) + 머리 위 별 3개가 빙글빙글(쪼일 때마다 통 커짐) + 흰 불티
        //  내 캐릭터면 화면 아주 약하게 톡 + 패드 짧은 진동. 털어내면 별이 흩어지고 고개가 뒤로 젖혀짐(OnZipRepelled)
        const float PeckSpeed = 16f, PeckImpulse = 0.04f, HeadNod = 24f, HeadKickDecay = 7f;
        readonly Dictionary<long, float> peckPhase = new();
        readonly Dictionary<PlayerController, float> headKick = new();
        readonly List<PlayerController> kickKeys = new();
        PlayerController starVictim;
        Vector3 starAt;
        float starPulse, starAlpha;
        Transform starRing;
        static Texture2D starTex;

        static long PeckKey(ZipRope zip, int i) => ((long)zip.GetInstanceID() << 8) | (long)(i & 0xff);

        void StopPeck(ZipRope zip, int i)
        {
            peckPhase.Remove(PeckKey(zip, i));
            if (starVictim != null && starVictim == PlayerOf(zip.HazardTarget(i))) starVictim = null;
        }

        void UpdatePeck()
        {
            PlayerController victimNow = null;
            foreach (var zip in zips)
            {
                if (zip == null) continue;
                for (int i = 0; i < zip.HazardCount; i++)
                {
                    long key = PeckKey(zip, i);
                    var role = zip.HazardTarget(i);
                    if (role == PlayerRole.None || zip.GetHazard(i, out _, out _) != ZipHazardPhase.Gnawing) { peckPhase.Remove(key); continue; }
                    var victim = PlayerOf(role);
                    if (victim == null) continue;
                    victimNow = victim;
                    starAt = zip.PerchPositionOf(i);

                    // 부리가 가장 깊이 내려간 순간 = sin(t·16)이 최고점(π/2)을 지날 때
                    float ph = Mathf.Repeat(Time.time * PeckSpeed, Mathf.PI * 2f);
                    if (peckPhase.TryGetValue(key, out float last) && last < Mathf.PI * 0.5f && ph >= Mathf.PI * 0.5f) Peck(victim, starAt);
                    peckPhase[key] = ph;
                }
            }
            starVictim = victimNow;
            starAlpha = Mathf.MoveTowards(starAlpha, starVictim != null ? 1f : 0f, Time.deltaTime * (starVictim != null ? 6f : 4f));
            starPulse = Mathf.MoveTowards(starPulse, 0f, Time.deltaTime * 5f);
        }

        void Peck(PlayerController victim, Vector3 head)
        {
            headKick[victim] = 1f;
            starPulse = 1f;
            // (2026-12-11 KJ: 쪼는 순간 흰 사각형 입자 제거)
            if (victim.IsLocal) { ShakeLocal(PeckImpulse); Rumble(0.12f, 0.3f, 0.05f); }
        }

        // 고개 움찔 (애니메이터가 뼈를 쓴 뒤 덧씌움) + 머리 위 별
        void LateUpdate()
        {
            kickKeys.Clear();
            kickKeys.AddRange(headKick.Keys);
            foreach (var p in kickKeys)
            {
                float k = headKick[p];
                if (p == null || Mathf.Abs(k) < 0.01f) { headKick.Remove(p); continue; }
                var head = HeadBone(p);
                // 양수 = 아래로 끄덕(쪼임), 음수 = 뒤로 젖힘(털어냄)
                if (head != null) head.rotation = Quaternion.AngleAxis(k * HeadNod, p.transform.right) * head.rotation;
                headKick[p] = Mathf.MoveTowards(k, 0f, Time.deltaTime * HeadKickDecay * (k < 0f ? 0.5f : 1f));
            }
            UpdateStars();
        }

        readonly Dictionary<PlayerController, Transform> heads = new();
        Transform HeadBone(PlayerController p)
        {
            if (heads.TryGetValue(p, out var h) && h != null) return h;
            var anim = p.GetComponentInChildren<Animator>();
            h = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
            if (h == null && anim != null)
            {
                // 휴머노이드가 아니면(지금 캐릭터: Rigify식 spine ~ spine.005) 이름으로: "head" 뼈, 없으면 가장 끝 spine.00N
                int best = -1;
                foreach (var t in anim.GetComponentsInChildren<Transform>())
                {
                    var n = t.name.ToLowerInvariant();
                    if (n == "head" || n.EndsWith("_head") || n.EndsWith(".head")) { h = t; break; }
                    if (n.StartsWith("spine.") && int.TryParse(n.Substring(6), out int k) && k > best) { best = k; h = t; }
                }
            }
            heads[p] = h;
            return h;
        }

        void UpdateStars()
        {
            if (starAlpha <= 0f) { if (starRing != null && starRing.gameObject.activeSelf) starRing.gameObject.SetActive(false); return; }
            if (starRing == null) starRing = MakeStars();
            if (!starRing.gameObject.activeSelf) starRing.gameObject.SetActive(true);
            var cam = Camera.main;
            // 새가 앉은 자리(머리 위)보다 조금 아래 = 정수리 둘레
            starRing.position = starAt + Vector3.down * 0.12f;
            float scale = (0.85f + 0.5f * starPulse) * starAlpha;
            for (int s = 0; s < starRing.childCount; s++)
            {
                var star = starRing.GetChild(s);
                float a = Time.time * 4f + s * Mathf.PI * 2f / starRing.childCount;
                star.localPosition = new Vector3(Mathf.Cos(a) * 0.38f, Mathf.Sin(a * 2f) * 0.04f, Mathf.Sin(a) * 0.38f);
                if (cam != null) star.rotation = Quaternion.LookRotation(star.position - cam.transform.position, cam.transform.up) * Quaternion.Euler(0f, 0f, Time.time * 200f);
                star.localScale = Vector3.one * 0.22f * scale;
            }
        }

        Transform MakeStars()
        {
            var root = new GameObject("PeckStars (fx)").transform;
            root.SetParent(transform, false);
            var mat = new Material(Shader.Find("Sprites/Default")) { name = "M_PeckStar (runtime)", mainTexture = StarTex(), color = new Color(1f, 0.88f, 0.3f, 1f) };
            for (int s = 0; s < 3; s++)
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(q.GetComponent<Collider>());
                q.name = "Star" + s;
                q.transform.SetParent(root, false);
                var r = q.GetComponent<Renderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            return root;
        }

        // 5각 별 (가장자리 부드럽게)
        static Texture2D StarTex()
        {
            if (starTex != null) return starTex;
            const int n = 64;
            starTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "PeckStar", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float ang = Mathf.Atan2(dy, dx) - Mathf.PI * 0.5f;
                    // 뾰족 5개: 각도에 따라 반지름 0.45 ~ 0.95
                    float w = Mathf.Abs(Mathf.Repeat(ang / (Mathf.PI * 2f / 5f), 1f) - 0.5f) * 2f; // 꼭짓점 1, 사이 0
                    float edge = Mathf.Lerp(0.42f, 0.95f, w * w);
                    float a = Mathf.Clamp01((edge - r) * 12f);
                    float core = Mathf.Clamp01(1f - r * 1.6f);
                    byte c = (byte)(Mathf.Lerp(0.85f, 1f, core) * 255f);
                    px[y * n + x] = new Color32(255, 255, c, (byte)(a * 255f));
                }
            starTex.SetPixels32(px);
            starTex.Apply(false, true);
            return starTex;
        }

        static void Rumble(float low, float high, float time)
        {
            var pad = UnityEngine.InputSystem.Gamepad.current;
            if (pad == null) return;
            pad.SetMotorSpeeds(low, high);
            DOVirtual.DelayedCall(time, () => { if (pad != null) pad.SetMotorSpeeds(0f, 0f); }, true);
        }

        void OnZipFailed(ZipRope zip)
        {
            if (!zip.LocalRiding) return; // 떨어지는 사람 화면만
            fallingZip = zip;
            nextFallShake = 0f;
            if (windSource == null)
            {
                windSource = gameObject.AddComponent<AudioSource>();
                windSource.clip = WindClip();
                windSource.loop = true;
                windSource.spatialBlend = 0f;
            }
            windSource.volume = 0f;
            windSource.Play();
            DOTween.Kill(windSource);
            windSource.DOFade(0.55f, 0.4f).SetTarget(windSource);
        }

        void UpdateFall()
        {
            if (fallingZip == null) return;
            var me = Local();
            bool still = fallingZip != null && fallingZip.CurrentRideState == ZipRideState.Failed && me != null && !me.IsDead;
            if (!still)
            {
                fallingZip = null;
                if (windSource != null) { DOTween.Kill(windSource); windSource.DOFade(0f, 0.3f).SetTarget(windSource).OnComplete(() => windSource.Stop()); }
                return;
            }
            // 떨어지는 동안 잔잔하게 계속 흔들림
            if (Time.time >= nextFallShake)
            {
                nextFallShake = Time.time + 0.18f;
                ShakeLocal(FallShake);
            }
        }

        static AudioClip wind;

        // 바람 소리 (임시 합성음): 걸러진 잡음이 천천히 커졌다 작아짐
        static AudioClip WindClip()
        {
            if (wind != null) return wind;
            const int rate = 22050; const float len = 2f;
            int n = (int)(rate * len);
            var data = new float[n];
            float lp = 0f, lp2 = 0f;
            var rng = new System.Random(7);
            for (int i = 0; i < n; i++)
            {
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += (white - lp) * 0.08f;
                lp2 += (lp - lp2) * 0.15f;
                float env = 0.75f + 0.25f * Mathf.Sin(i / (float)n * Mathf.PI * 2f);
                data[i] = lp2 * 3f * env;
            }
            // 이음새 없게 끝 0.1초를 처음과 섞음
            int fade = rate / 10;
            for (int i = 0; i < fade; i++) { float k = i / (float)fade; data[n - fade + i] = Mathf.Lerp(data[n - fade + i], data[i], k); }
            wind = AudioClip.Create("TempWind", n, 1, rate, false);
            wind.SetData(data, 0);
            return wind;
        }

        void Flash(Vector3 at, Color color, float intensity, float time, bool burst = true)
        {
            var go = new GameObject("Flash (fx)");
            go.transform.position = at;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.range = 5f;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            l.DOIntensity(0f, time).SetEase(Ease.OutQuad).OnComplete(() => Destroy(go));
            if (burst) Burst(at, color, 10, 3f, new Vector2(0.15f, 0.3f));
        }

        void Trail(Vector3 at, Vector3 dir, Color color, int count, float speed, Vector2 size)
        {
            Ensure();
            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            for (int i = 0; i < count; i++)
            {
                ep.position = at + Random.insideUnitSphere * 0.2f;
                ep.velocity = (dir + Random.insideUnitSphere * 0.35f).normalized * speed * Random.Range(0.5f, 1f);
                ep.startSize = Random.Range(size.x, size.y);
                ep.startLifetime = Random.Range(0.6f, 1.2f);
                ep.startColor = color;
                ps.Emit(ep, 1);
            }
        }

        readonly System.Collections.Generic.Dictionary<ZipRope, GameAudio.AudioLoop> zipLoops = new();

        void StartZipLoop(ZipRope zip)
        {
            if (zipLoops.TryGetValue(zip, out var old)) old?.Stop(0.2f);
            var z = zip;
            var l = GameAudio.Loop("sfx_s1_zip_ride", AudioKind.Sfx, 0.7f, 0.3f, true, () => z != null ? z.HandlePosition : Vector3.zero, 6f, 45f);
            if (l != null) zipLoops[zip] = l;
            else AudioSource.PlayClipAtPoint(TempSfx.Click, zip.HandlePosition, 0.8f);
        }

        void OnZipState(ZipRope zip, ZipRideState st)
        {
            if (st != ZipRideState.Moving && zipLoops.TryGetValue(zip, out var ride)) { ride?.Stop(0.3f); zipLoops.Remove(zip); }
            switch (st)
            {
                case ZipRideState.Moving:
                    // 출발: 손잡이에서 휙 소리 + 출발대 먼지 조금
                    StartZipLoop(zip);
                    Burst(zip.HandlePosition, new Color(0.7f, 0.62f, 0.5f, 1f), 10, 1.2f, new Vector2(0.12f, 0.3f));
                    break;
                case ZipRideState.Arrived:
                    // 끝 도착: 고정점에 쿵 + 먼지 + 가까우면 흔들림
                    var end = zip.HandlePosition;
                    GameAudio.PlayAt("sfx_s1_zip_arrive", end, 1f, 1f, TempSfx.Thud, 6f, 45f);
                    Burst(end, new Color(0.7f, 0.62f, 0.5f, 1f), 25, 2.2f, new Vector2(0.2f, 0.45f));
                    Shake(end, ZipArriveImpulse);
                    // 상대 캐릭터 착지는 이벤트가 없으므로 뛰어내리는 시간 뒤에 그 캐릭터 발밑에서 (내 캐릭터는 Dismounted가 처리)
                    StartCoroutine(RemoteLand(end, zip.DismountTime));
                    break;
            }
        }

        System.Collections.IEnumerator RemoteLand(Vector3 near, float delay)
        {
            yield return new WaitForSeconds(delay);
            foreach (var p in players)
                if (p != null && !p.IsLocal && (p.transform.position - near).sqrMagnitude < ZipNearRange * ZipNearRange * 4f)
                    OnZipLand(p);
        }

        void OnZipLand(PlayerController p)
        {
            if (p == null) return;
            var at = p.transform.position + Vector3.up * 0.1f;
            Burst(at, new Color(0.68f, 0.6f, 0.48f, 1f), 18, 1.8f, new Vector2(0.18f, 0.4f));
            if (!p.IsLocal || !GameAudio.Has("sfx_s1_zip_land")) GameAudio.PlayAt("sfx_s1_zip_land", at, 0.6f, 1f, TempSfx.Thud);
        }

        void OnBound(PlayerController p)
        {
            var at = p.transform.position + Vector3.up * 0.9f;
            // 기절(Z7 롤러)은 노란 별가루, 가시 묶임은 초록 파편
            var color = p.IsStunned ? new Color(1f, 0.85f, 0.25f, 1f) : new Color(0.35f, 0.55f, 0.22f, 1f);
            Burst(at, color, 22, 2.2f, new Vector2(0.06f, 0.14f));
            AudioSource.PlayClipAtPoint(TempSfx.Oof, at, 0.7f);
            if (p.IsLocal) Shake(at, BoundImpulse);
        }

        // 가시가 풀리는 순간 (원격 포함): 넝쿨 조각이 터져 나가고 맑은 소리 + 근처면 약한 흔들림
        const float FreedImpulse = 0.15f;
        void OnFreed(PlayerController p)
        {
            var at = p.transform.position + Vector3.up * 0.9f;
            Burst(at, new Color(0.45f, 0.7f, 0.28f, 1f), 26, 3.2f, new Vector2(0.06f, 0.16f));
            Trail(at, Vector3.up, new Color(1f, 0.85f, 0.45f, 1f), 14, 1.4f, new Vector2(0.06f, 0.12f));
            if (TempSfx.Chime != null) AudioSource.PlayClipAtPoint(TempSfx.Chime, at, 0.55f);
            Shake(at, FreedImpulse);
        }

        void Shake(Vector3 at, float force)
        {
            var me = Local();
            if (me == null || (me.transform.position - at).sqrMagnitude > ImpulseRange * ImpulseRange) return;
            impulse.GenerateImpulseAt(me.transform.position, Vector3.down * force);
        }

        // 거리 상관없이 내 화면만 흔든다 (흔들림은 내 캐릭터 위치에서 발생 — 소스가 원점에 있으면 멀리서 안 닿음)
        void ShakeLocal(float force)
        {
            var me = Local();
            if (me != null) impulse.GenerateImpulseAt(me.transform.position, Vector3.down * force);
        }

        PlayerController Local()
        {
            foreach (var p in players) if (p != null && p.IsLocal) return p;
            return null;
        }

        PlayerController PlayerOf(PlayerRole role)
        {
            foreach (var p in players) if (p != null && p.Role == role) return p;
            return null;
        }

        void Burst(Vector3 at, Color color, int count, float speed, Vector2 size)
        {
            Ensure();
            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            for (int i = 0; i < count; i++)
            {
                var d = Random.onUnitSphere; d.y = Mathf.Abs(d.y) * 0.8f + 0.2f;
                ep.position = at + Random.insideUnitSphere * 0.3f;
                ep.velocity = d * Random.Range(0.4f, 1f) * speed;
                ep.startSize = Random.Range(size.x, size.y);
                ep.startLifetime = Random.Range(0.5f, 1.1f);
                ep.startColor = Color.Lerp(color, Color.white, Random.value * 0.2f);
                ps.Emit(ep, 1);
            }
        }

        void Ensure()
        {
            if (ps != null) return;
            var go = new GameObject("GimmickFx Particles");
            go.transform.SetParent(transform, false);
            ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.maxParticles = 500;
            main.gravityModifier = 0.6f;
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var drag = ps.limitVelocityOverLifetime;
            drag.enabled = true; drag.dampen = 0.12f; drag.limit = 3f;
            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.2f, 1f), new Keyframe(1f, 0.2f)));
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.sharedMaterial = new Material(Shader.Find("Sprites/Default")) { name = "M_GimmickFx (runtime)" };
        }
    }
}
