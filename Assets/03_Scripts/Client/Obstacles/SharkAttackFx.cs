using Unity.Cinemachine;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// 청상아리 공격(SharkAttackZone) 월드 연출. SharkAttack 프리팹 루트(SharkAttackZone과 같은 오브젝트)에 붙인다.
    /// 각 PC 로컬 연출 — 동기화된 단계(PhaseChanged)에 맞춰 각자 재생한다. timeScale 무관.
    ///  - Telegraph: 상어가 나올 자리 수면에 물결 고리가 계속 퍼짐 + 경고음 (점점 빨라짐)
    ///  - Leap 시작: 튀어나오는 물보라 + 가까우면 카메라 살짝 흔들림
    ///  - 입수(Leap → Idle): 들어가는 물보라
    ///  - Released: 상어가 튕겨 나가는 타격감 (흔들림 + 소리 + 파편)
    /// 파티클은 코드로 만든다. 카메라 흔들림은 Cinemachine Impulse (카메라에 CinemachineImpulseListener가 있어야 보임).
    /// </summary>
    [RequireComponent(typeof(SharkAttackZone))]
    public class SharkAttackFx : MonoBehaviour
    {
        [Header("재질 (비우면 Sprites/Default)")]
        [SerializeField] Material ringMaterial;
        [SerializeField] Material splashMaterial;

        [Header("물보라 프리팹 (아트_이펙트, 비우면 코드 파티클만)")]
        [Tooltip("튀어나올 때·들어갈 때 큰 물보라")]
        [SerializeField] GameObject splashBigPrefab;
        [Tooltip("작은 물보라 (바다 상어 지느러미 떠오름·잠수 — SharkSeaFx가 가져다 씀)")]
        [SerializeField] GameObject splashSmallPrefab;
        [Tooltip("헤엄 물살 루프 (SharkSeaFx가 가져다 씀)")]
        [SerializeField] GameObject wakePrefab;
        public GameObject SplashBigPrefab => splashBigPrefab;
        public GameObject SplashSmallPrefab => splashSmallPrefab;
        public GameObject WakePrefab => wakePrefab;

        [Header("예고 (Telegraph)")]
        [SerializeField] Color ringColor = new(0.85f, 0.95f, 1f, 0.9f);
        [Tooltip("고리 간격 (초) — 처음 → 끝 (점점 빨라짐)")]
        [SerializeField] Vector2 ringInterval = new(0.6f, 0.25f);
        [SerializeField] float ringSize = 4.5f;
        [SerializeField] float ringLife = 1.1f;
        [SerializeField] AudioClip warnClip;
        [Range(0f, 1f)]
        [SerializeField] float warnVolume = 0.45f;
        [Tooltip("경고음을 고리 몇 개마다 한 번 낼지")]
        [SerializeField] int warnEvery = 2;

        [Header("물보라")]
        [SerializeField] Color splashColor = new(0.85f, 0.95f, 1f, 1f);
        [SerializeField] int splashCount = 60;
        [SerializeField] float splashUp = 7f;
        [SerializeField] float splashSide = 3f;

        [Header("떼어내기 성공 (Released)")]
        [SerializeField] AudioClip releaseClip;
        [Range(0f, 1f)]
        [SerializeField] float releaseVolume = 0.9f;
        [SerializeField] Color releaseColor = new(1f, 0.95f, 0.8f, 1f);

        [Header("카메라 흔들림 (Cinemachine Impulse)")]
        [SerializeField] CinemachineImpulseSource impulse;
        [SerializeField] float leapImpulse = 0.25f;
        [SerializeField] float releaseImpulse = 0.5f;
        [Tooltip("내 캐릭터가 이 거리(m) 안에 있을 때만 흔든다")]
        [SerializeField] float impulseRange = 25f;

        SharkAttackZone zone;
        ParticleSystem rings, splash;
        SharkPhase phase;
        float phaseAt, nextRing;
        int ringCount;

        void Awake()
        {
            zone = GetComponent<SharkAttackZone>();
            if (impulse == null) impulse = GetComponent<CinemachineImpulseSource>();
        }

        void OnEnable()
        {
            if (zone != null) zone.PhaseChanged += OnPhase;
        }

        void OnDisable()
        {
            if (zone != null) zone.PhaseChanged -= OnPhase;
        }

        void OnDestroy()
        {
            if (rings != null) Destroy(rings.gameObject);
            if (splash != null) Destroy(splash.gameObject);
        }

        void OnPhase(SharkPhase p)
        {
            var prev = phase;
            phase = p;
            phaseAt = Time.time;
            switch (p)
            {
                case SharkPhase.Telegraph:
                    ringCount = 0;
                    nextRing = Time.time;
                    break;
                case SharkPhase.Leap:
                    Splash(zone.LeapEntryPoint, 1f);
                    Shake(zone.LeapEntryPoint, leapImpulse);
                    break;
                case SharkPhase.Idle:
                    if (prev == SharkPhase.Leap) Splash(zone.LeapExitPoint, 0.8f);
                    break;
                case SharkPhase.Released:
                    Released(zone.SharkPosition);
                    break;
            }
        }

        void Update()
        {
            if (phase != SharkPhase.Telegraph || zone == null) return;
            if (Time.time < nextRing) return;
            float k = zone.TelegraphTime > 0f ? Mathf.Clamp01((Time.time - phaseAt) / zone.TelegraphTime) : 1f;
            nextRing = Time.time + Mathf.Lerp(ringInterval.x, ringInterval.y, k);
            Ring(zone.LeapEntryPoint);
            if (warnEvery > 0 && ringCount % warnEvery == 0)
            {
                GameAudio.PlayAt("sfx_s1_shark_telegraph", zone.LeapEntryPoint, Mathf.Max(warnVolume, 0.7f), 1f, warnClip != null ? warnClip : TempSfx.Beep, 6f, 50f);
            }
            ringCount++;
        }

        void Ring(Vector3 at)
        {
            if (rings == null) rings = MakeRings();
            var ep = new ParticleSystem.EmitParams
            {
                position = new Vector3(at.x, zone.WaterY + 0.05f, at.z),
                startSize = ringSize,
                startLifetime = ringLife,
                startColor = ringColor,
                applyShapeToPosition = false,
            };
            rings.Emit(ep, 1);
        }

        void Splash(Vector3 at, float scale)
        {
            if (splash == null) splash = MakeSplash();
            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            var c = new Vector3(at.x, zone.WaterY, at.z);
            // 아트 물보라가 있으면 그걸 주로 쓰고, 코드 물방울은 보조로 조금만
            if (splashBigPrefab != null)
            {
                var fx = Instantiate(splashBigPrefab, c, Quaternion.identity);
                fx.transform.localScale = Vector3.one * scale;
                Destroy(fx, 3f);
                scale *= 0.3f;
            }
            int n = Mathf.RoundToInt(splashCount * scale);
            for (int i = 0; i < n; i++)
            {
                var r = Random.insideUnitCircle;
                ep.position = c + new Vector3(r.x, 0f, r.y) * 0.8f;
                ep.velocity = new Vector3(r.x * splashSide, Random.Range(0.4f, 1f) * splashUp, r.y * splashSide) * scale;
                ep.startSize = Random.Range(0.15f, 0.45f) * scale;
                ep.startLifetime = Random.Range(0.7f, 1.3f);
                ep.startColor = splashColor;
                splash.Emit(ep, 1);
            }
            // 수면 고리 하나 더 (물결)
            Ring(at);
        }

        void Released(Vector3 at)
        {
            if (splash == null) splash = MakeSplash();
            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            for (int i = 0; i < 30; i++)
            {
                ep.position = at;
                ep.velocity = Random.onUnitSphere * Random.Range(2f, 5f) + Vector3.up * 2f;
                ep.startSize = Random.Range(0.1f, 0.25f);
                ep.startLifetime = Random.Range(0.4f, 0.8f);
                ep.startColor = releaseColor;
                splash.Emit(ep, 1);
            }
            GameAudio.PlayAt("sfx_s1_shark_released", at, releaseVolume, 1f, releaseClip != null ? releaseClip : TempSfx.Oof, 6f, 50f);
            Shake(at, releaseImpulse);
        }

        void Shake(Vector3 at, float force)
        {
            if (impulse == null || force <= 0f) return;
            var me = LocalPlayer();
            if (me == null || (me.transform.position - at).sqrMagnitude > impulseRange * impulseRange) return;
            impulse.GenerateImpulseAt(me.transform.position, Vector3.down * force);
        }

        static PlayerController LocalPlayer()
        {
            foreach (var p in FindObjectsByType<PlayerController>(FindObjectsSortMode.None))
                if (p.IsLocal) return p;
            return null;
        }

        ParticleSystem MakeRings()
        {
            var ps = NewPs("SharkRings (fx)", ringMaterial, ParticleSystemRenderMode.HorizontalBillboard, 0f);
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.15f, 0f, 2.5f), new Keyframe(1f, 1f, 0.2f, 0f)));
            Fade(ps, 0f, 0.15f, 1f);
            return ps;
        }

        ParticleSystem MakeSplash()
        {
            var ps = NewPs("SharkSplash (fx)", splashMaterial, ParticleSystemRenderMode.Billboard, 1.6f);
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.3f)));
            Fade(ps, 1f, 0.6f, 1f);
            return ps;
        }

        static void Fade(ParticleSystem ps, float a0, float holdAt, float end)
        {
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(a0, 0f), new GradientAlphaKey(1f, holdAt), new GradientAlphaKey(0f, end) });
            col.color = g;
        }

        static ParticleSystem NewPs(string name, Material mat, ParticleSystemRenderMode mode, float gravity)
        {
            var go = new GameObject(name);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.maxParticles = 600;
            main.gravityModifier = gravity;
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = mode;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.sharedMaterial = mat != null ? mat : new Material(Shader.Find("Sprites/Default")) { name = name + " (runtime)" };
            return ps;
        }
    }
}
