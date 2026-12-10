using DG.Tweening;
using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// 숨겨진 발판(RevealablePlatform) 연출. 같은 오브젝트에 붙인다. 각 PC 로컬 연출 — 상태는 RevealablePlatform이 가진 동기화 값만 읽는다.
    ///  - 힌트: 이 PC 화면에 힌트가 보일 때(HintVisibleToLocal) 발판 윗면에서 은은한 마법 반짝이가 천천히 피어오른다.
    ///  - 드러남: 숨김 → 드러남으로 바뀌는 순간 반짝이 폭발 + 빛 번쩍 + 소리.
    /// 파티클은 코드로 만든다(프리팹 없음). 재질은 sparkleMaterial (비우면 Sprites/Default 네모).
    /// </summary>
    [RequireComponent(typeof(RevealablePlatform))]
    public class RevealHintFx : MonoBehaviour
    {
        [SerializeField] Material sparkleMaterial;
        [Tooltip("힌트·드러남 반짝이 색")]
        [SerializeField] Color hintColor = new(0.55f, 0.85f, 1f, 1f);
        [SerializeField] Color revealColor = new(1f, 0.95f, 0.7f, 1f);

        [Header("힌트 (숨어 있을 때, 힌트 역할 화면에만)")]
        [Tooltip("초당 반짝이 수 (발판 넓이 1㎡ 기준)")]
        [SerializeField] float hintRatePerSqm = 1.2f;
        [SerializeField] Vector2 hintSize = new(0.05f, 0.12f);
        [SerializeField] Vector2 hintLifetime = new(1.2f, 2.2f);
        [Tooltip("위로 떠오르는 속도 (m/s)")]
        [SerializeField] float hintRise = 0.25f;

        [Header("드러남 (돌에 맞은 순간)")]
        [SerializeField] int revealBurst = 45;
        [SerializeField] Vector2 revealSize = new(0.08f, 0.2f);
        [SerializeField] float revealSpeed = 2.2f;
        [Tooltip("빛 번쩍 세기 (0이면 끔)")]
        [SerializeField] float flashIntensity = 3f;
        [SerializeField] float flashRange = 5f;
        [SerializeField] float flashTime = 0.5f;
        [SerializeField] AudioClip revealClip;
        [Range(0f, 1f)]
        [SerializeField] float revealVolume = 0.8f;

        RevealablePlatform platform;
        ParticleSystem ps;
        Light flash;
        Bounds bounds;
        float hintAccum;
        bool wasRevealed;
        bool started;

        void Awake() => platform = GetComponent<RevealablePlatform>();

        void Start()
        {
            bounds = CalcBounds();
            wasRevealed = platform.Revealed;
            started = true;
        }

        void OnDestroy()
        {
            if (ps != null) Destroy(ps.gameObject);
        }

        Bounds CalcBounds()
        {
            // 렌더러가 꺼져 있어도(숨김) 크기는 메시 기준으로 잡힌다
            var rs = GetComponentsInChildren<Renderer>(true);
            var b = new Bounds(transform.position, Vector3.one);
            bool first = true;
            foreach (var r in rs)
            {
                if (r is ParticleSystemRenderer) continue;
                if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        void Update()
        {
            if (!started || platform == null) return;
            bool revealed = platform.Revealed;
            if (revealed && !wasRevealed) OnRevealed();
            wasRevealed = revealed;

            if (platform.HintVisibleToLocal)
            {
                float area = Mathf.Max(0.5f, bounds.size.x * bounds.size.z);
                hintAccum += hintRatePerSqm * area * Time.deltaTime;
                int n = (int)hintAccum;
                if (n > 0)
                {
                    hintAccum -= n;
                    EmitHint(n);
                }
            }
            else hintAccum = 0f;
        }

        void EmitHint(int n)
        {
            Ensure();
            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            for (int i = 0; i < n; i++)
            {
                ep.position = new Vector3(
                    Random.Range(bounds.min.x, bounds.max.x),
                    bounds.max.y + Random.Range(-0.05f, 0.1f),
                    Random.Range(bounds.min.z, bounds.max.z));
                ep.velocity = new Vector3(Random.Range(-0.05f, 0.05f), hintRise * Random.Range(0.6f, 1.2f), Random.Range(-0.05f, 0.05f));
                ep.startSize = Random.Range(hintSize.x, hintSize.y);
                ep.startLifetime = Random.Range(hintLifetime.x, hintLifetime.y);
                ep.startColor = hintColor;
                ps.Emit(ep, 1);
            }
        }

        void OnRevealed()
        {
            Ensure();
            bounds = CalcBounds();
            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            for (int i = 0; i < revealBurst; i++)
            {
                var p = new Vector3(Random.Range(bounds.min.x, bounds.max.x), bounds.max.y, Random.Range(bounds.min.z, bounds.max.z));
                ep.position = p;
                var dir = (p - bounds.center); dir.y = 0f;
                ep.velocity = dir.normalized * Random.Range(0.3f, 1f) * revealSpeed + Vector3.up * Random.Range(0.5f, 1.5f) * revealSpeed * 0.6f;
                ep.startSize = Random.Range(revealSize.x, revealSize.y);
                ep.startLifetime = Random.Range(0.5f, 1.1f);
                ep.startColor = Color.Lerp(revealColor, hintColor, Random.value * 0.4f);
                ps.Emit(ep, 1);
            }
            if (flashIntensity > 0f)
            {
                if (flash == null)
                {
                    var go = new GameObject("RevealFlash (fx)");
                    go.transform.SetParent(transform, false);
                    flash = go.AddComponent<Light>();
                    flash.type = LightType.Point;
                    flash.shadows = LightShadows.None;
                }
                flash.transform.position = bounds.center + Vector3.up * 0.5f;
                flash.color = revealColor;
                flash.range = flashRange;
                flash.enabled = true;
                flash.intensity = flashIntensity;
                DOTween.Kill(flash);
                flash.DOIntensity(0f, flashTime).SetEase(Ease.OutQuad).SetLink(gameObject)
                    .OnComplete(() => { if (flash != null) flash.enabled = false; });
            }
            var clip = revealClip != null ? revealClip : TempSfx.Chime;
            if (revealClip != null) AudioSource.PlayClipAtPoint(revealClip, bounds.center, revealVolume);
            else GameAudio.PlayAt("sfx_s1_reveal_platform", bounds.center, revealVolume, 1f, clip);
        }

        void Ensure()
        {
            if (ps != null) return;
            var go = new GameObject("RevealHint (fx)");
            if (platform != null && platform.HintLayer >= 0) go.layer = platform.HintLayer; // 관전 화면: 힌트 팀 화면에만
            ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.maxParticles = 400;
            main.gravityModifier = 0f;
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.15f;
            noise.frequency = 0.6f;

            var drag = ps.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.dampen = 0.1f;
            drag.limit = 0.6f;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.2f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0f)));

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.sharedMaterial = sparkleMaterial != null ? sparkleMaterial : new Material(Shader.Find("Sprites/Default")) { name = "M_RevealHint (runtime)" };
        }
    }
}
