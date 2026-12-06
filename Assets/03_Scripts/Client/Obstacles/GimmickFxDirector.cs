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
        // 문양 발광(_EmissiveColor)을 MaterialPropertyBlock으로 잠깐 올렸다 내린다 — 공용 재질은 그대로.
        static readonly int EmissiveId = Shader.PropertyToID("_EmissiveColor");
        // 원래 문양 색이 이미 HDR로 포화(하늘색 8)라 배수만 올리면 화면에 차이가 안 보인다 → 흰빛 쪽으로 색을 옮기며 올린다.
        // 부활 직후 화면 페이드(0.25초)에 가리지 않게 살짝 늦게 시작하고 잠깐 유지한다.
        const float GlowDelay = 0.15f, GlowRise = 0.1f, GlowHold = 0.35f, GlowFall = 1.0f;
        const float GlowWhiten = 0.65f, GlowBoost = 2.5f, RemoteMatchRange = 6f;
        readonly Dictionary<Transform, Tween> glowing = new();
        MaterialPropertyBlock glowBlock;

        void OnDestroy() => Checkpoint.PlayerRespawnedHere -= OnCheckpointRespawn;

        void OnCheckpointRespawn(Checkpoint cp, PlayerController p)
        {
            if (cp != null) GlowStone(cp.SpawnPoint);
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
            if (best != null) GlowStone(best.SpawnPoint);
        }

        void GlowStone(Transform stone)
        {
            if (stone == null) return;
            var rs = stone.GetComponentsInChildren<Renderer>(true);
            var list = new List<(Renderer r, Color baseColor)>();
            foreach (var r in rs)
            {
                var m = r.sharedMaterial;
                if (m != null && m.HasProperty(EmissiveId)) list.Add((r, m.GetColor(EmissiveId)));
            }
            if (list.Count == 0) return;
            if (glowBlock == null) glowBlock = new MaterialPropertyBlock();

            if (glowing.TryGetValue(stone, out var old)) old.Kill();
            float k = 1f;
            System.Action apply = () =>
            {
                foreach (var (r, c) in list)
                {
                    if (r == null) continue;
                    r.GetPropertyBlock(glowBlock);
                    var hot = Color.Lerp(c, Color.white * Mathf.Max(1f, c.maxColorComponent), GlowWhiten) * GlowBoost;
                    glowBlock.SetColor(EmissiveId, Color.LerpUnclamped(c, hot, k));
                    r.SetPropertyBlock(glowBlock);
                }
            };
            k = 0f;
            var seq = DOTween.Sequence().SetLink(stone.gameObject);
            seq.AppendInterval(GlowDelay);
            seq.Append(DOTween.To(() => k, v => { k = v; apply(); }, 1f, GlowRise).SetEase(Ease.OutQuad));
            seq.AppendInterval(GlowHold);
            seq.Append(DOTween.To(() => k, v => { k = v; apply(); }, 0f, GlowFall).SetEase(Ease.InOutSine));
            seq.OnComplete(() =>
            {
                // 원래대로: 블록에서 발광 값을 지워 재질 값을 그대로 쓰게
                foreach (var (r, _) in list)
                {
                    if (r == null) continue;
                    r.GetPropertyBlock(glowBlock);
                    glowBlock.Clear();
                    r.SetPropertyBlock(glowBlock);
                }
                glowing.Remove(stone);
            });
            glowing[stone] = seq;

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
                if (TempSfx.Chime != null) AudioSource.PlayClipAtPoint(TempSfx.Chime, center, 0.5f);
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
            Flash(at, new Color(1f, 0.95f, 0.75f), 4f, 0.25f);
            // 튕겨 날아가는 방향(도르래 → 딱따구리 쪽)으로 깃털 꼬리
            var away = at - zip.PerchPosition; away.y = Mathf.Max(away.y, 0.2f);
            away = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.up;
            Trail(at, away, new Color(0.85f, 0.8f, 0.7f, 1f), 14, 5f, new Vector2(0.06f, 0.14f));
            if (zip.LocalRiding) ShakeLocal(RepelImpulse);
        }

        void OnZipHit(ZipRope zip, int i)
        {
            var at = zip.PerchPosition;
            if (!GameAudio.Has("sfx_s1_zip_rope_snap")) { AudioSource.PlayClipAtPoint(TempSfx.Click, at, 1f); AudioSource.PlayClipAtPoint(TempSfx.Thud, at, 1f); } // 소리 파일이 있으면 ZipRope가 낸다
            Flash(at, new Color(1f, 0.85f, 0.6f), 3f, 0.2f);
            Burst(at, new Color(0.55f, 0.38f, 0.22f, 1f), 30, 4f, new Vector2(0.08f, 0.2f));
            if (zip.LocalRiding) ShakeLocal(SnapImpulse);
            else Shake(at, SnapImpulse * 0.4f);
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
