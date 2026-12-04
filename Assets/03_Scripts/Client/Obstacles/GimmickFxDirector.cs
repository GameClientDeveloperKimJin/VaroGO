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
                }
            zips.RemoveWhere(z => z == null);

            foreach (var p in FindObjectsByType<PlayerController>(FindObjectsSortMode.None))
                if (!bound.ContainsKey(p)) { bound[p] = p.IsBound; players.Add(p); }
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

        // ---------- 딱따구리 (격퇴·밧줄 끊김·추락) ----------
        // 깃털·나무 파편 본 이펙트는 ZipRope가 낸다(featherVfx/woodVfx). 여기서는 섬광·흔들림·소리·보조 파티클만.
        const float RepelImpulse = 0.25f, SnapImpulse = 0.8f, FallShake = 0.12f;
        ZipRope fallingZip;
        AudioSource windSource;
        float nextFallShake;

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
            AudioSource.PlayClipAtPoint(TempSfx.Click, at, 1f);
            AudioSource.PlayClipAtPoint(TempSfx.Thud, at, 1f);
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

        void Flash(Vector3 at, Color color, float intensity, float time)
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
            Burst(at, color, 10, 3f, new Vector2(0.15f, 0.3f));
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

        void OnZipState(ZipRope zip, ZipRideState st)
        {
            switch (st)
            {
                case ZipRideState.Moving:
                    // 출발: 손잡이에서 휙 소리 + 출발대 먼지 조금
                    AudioSource.PlayClipAtPoint(TempSfx.Click, zip.HandlePosition, 0.8f);
                    Burst(zip.HandlePosition, new Color(0.7f, 0.62f, 0.5f, 1f), 10, 1.2f, new Vector2(0.12f, 0.3f));
                    break;
                case ZipRideState.Arrived:
                    // 끝 도착: 고정점에 쿵 + 먼지 + 가까우면 흔들림
                    var end = zip.HandlePosition;
                    AudioSource.PlayClipAtPoint(TempSfx.Thud, end, 1f);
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
            AudioSource.PlayClipAtPoint(TempSfx.Thud, at, 0.6f);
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
