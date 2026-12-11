using DG.Tweening;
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
    ///  - 발판 전조 (2026-12-11 KJ): Telegraph 동안 상어가 넘을 발판 윗면 바로 위(0.5m)에 작은 '!' 배지(톡 등장 → 점점 빠르게 까딱·번쩍, 점프 순간 팡 터짐)
    ///    점프가 끝나면 사라진다. (12-11 2차 피드백: 공중 부유 → 발판 바로 위, 크기 절반 이하, 빨간 원 삭제)
    ///    '!'는 둥근 경고 배지(빨강→주황 원 + 굵은 흰 '!' + 진한 외곽선, 살짝 기울어진 만화풍, 코드로 그린 텍스처) — 12-11 KJ 피드백으로 교체, 방향 화살표·빨간 원은 삭제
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

        [Header("발판 전조 (Telegraph ~ Leap)")]
        [SerializeField] Color warnColor = new(1f, 0.18f, 0.12f, 1f);
        [Tooltip("'!' 높이 (발판 윗면에서 m)")]
        [SerializeField] float markHeight = 0.5f;
        [Tooltip("'!' 크기 (m)")]
        [SerializeField] float markSize = 0.55f;
        [Tooltip("경고 배지 기울기 (도, 만화풍)")]
        [SerializeField] float markTilt = -10f;
        [Tooltip("맥박·깜빡임 빠르기 (초당) — 처음 → 끝")]
        [SerializeField] Vector2 warnHz = new(2f, 7f);

        SharkAttackZone zone;
        ParticleSystem rings, splash;
        Transform warnRoot, mark;
        Material markMat;
        float warnFade, markPop = 1f;
        Tween warnTween;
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
            warnTween?.Kill();
            if (warnRoot != null) Destroy(warnRoot.gameObject);
            if (markMat != null) Destroy(markMat);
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
                    WarnOn();
                    break;
                case SharkPhase.Leap:
                    MarkBurst();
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
            if (p != SharkPhase.Telegraph && p != SharkPhase.Leap) WarnOff();
        }

        void Update()
        {
            UpdateWarn();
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

        // ---------- 발판 전조 ----------

        void WarnOn()
        {
            if (zone == null) return;
            if (warnRoot == null || mark == null) BuildWarn();
            var spot = zone.CurrentSpot;
            var dir = zone.CurrentDir; dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) dir = Vector3.forward;
            warnRoot.position = spot;
            warnRoot.rotation = Quaternion.LookRotation(-dir.normalized, Vector3.up); // 띠 화살표: 들어오는 바다 → 나가는 바다
            warnRoot.gameObject.SetActive(true);
            mark.gameObject.SetActive(true);
            mark.localPosition = Vector3.up * markHeight;
            warnTween?.Kill();
            warnFade = 0f;
            markPop = 0f;
            warnTween = DOTween.Sequence().SetLink(gameObject)
                .Join(DOTween.To(() => warnFade, v => warnFade = v, 1f, 0.2f))
                .Join(DOTween.To(() => markPop, v => markPop = v, 1f, 0.35f).SetEase(Ease.OutBack, 2.6f));
        }

        // 점프 순간: '!'가 팡 커지며 사라진다 (원·띠는 점프 끝까지 유지)
        void MarkBurst()
        {
            if (mark == null || !mark.gameObject.activeSelf) return;
            warnTween?.Kill();
            warnFade = 1f;
            warnTween = DOTween.To(() => markPop, v => markPop = v, 1.9f, 0.22f).SetEase(Ease.OutQuad).SetLink(gameObject)
                .OnComplete(() => { if (mark != null) mark.gameObject.SetActive(false); });
        }

        void WarnOff()
        {
            if (warnRoot == null || !warnRoot.gameObject.activeSelf) return;
            warnTween?.Kill();
            warnTween = DOTween.To(() => warnFade, v => warnFade = v, 0f, 0.25f).SetLink(gameObject)
                .OnComplete(() => { if (warnRoot != null) warnRoot.gameObject.SetActive(false); });
        }

        void UpdateWarn()
        {
            if (warnRoot == null || !warnRoot.gameObject.activeSelf || zone == null) return;
            float t = Time.time - phaseAt;
            // 예고 진행도 0 → 1 (점프 중엔 1)
            float k = phase == SharkPhase.Telegraph ? (zone.TelegraphTime > 0f ? Mathf.Clamp01(t / zone.TelegraphTime) : 1f) : 1f;
            float hz = Mathf.Lerp(warnHz.x, warnHz.y, k * k);
            float beat = 0.5f + 0.5f * Mathf.Cos(Time.time * hz * Mathf.PI * 2f); // 1 → 0 → 1

            // '!': 카메라를 바라보고, 빠르게 깜빡이며 커진다
            if (mark.gameObject.activeSelf)
            {
                var cam = Camera.main;
                bool bursting = phase == SharkPhase.Leap;
                // 기울어진 채 좌우로 까딱 (갈수록 빠르게)
                float wobble = bursting ? 0f : Mathf.Sin(Time.time * hz * Mathf.PI) * Mathf.Lerp(4f, 9f, k);
                if (cam != null) mark.rotation = Quaternion.LookRotation(mark.position - cam.transform.position, Vector3.up) * Quaternion.Euler(0f, 0f, markTilt + wobble);
                float s = markSize * markPop * (bursting ? 1f : Mathf.Lerp(1f, 1.3f, k) * (1f + 0.1f * beat));
                mark.localScale = Vector3.one * s;
                // 배지 색은 텍스처 그대로, 박자에 맞춰 살짝 밝게 번쩍
                float a = bursting ? Mathf.Clamp01(1.9f - markPop) / 0.9f : 1f;
                float glow = 1f + (bursting ? 0.6f : 0.35f * beat * k);
                markMat.SetColor("_BaseColor", new Color(glow, glow, glow, a * warnFade));
            }


        }

        void BuildWarn()
        {
            if (warnRoot != null) Destroy(warnRoot.gameObject);
            warnRoot = new GameObject("SharkWarn (fx)").transform;


            // 경고 배지 (카메라를 바라보는 사각판)
            markMat = WarnMat(BadgeTex(), "SharkWarnBadge");
            markMat.renderQueue = 3150;
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "Mark";
            Destroy(q.GetComponent<Collider>());
            q.transform.SetParent(warnRoot, false);
            var mr = q.GetComponent<MeshRenderer>();
            mr.sharedMaterial = markMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mark = q.transform;
            warnRoot.gameObject.SetActive(false);
        }

        static Material WarnMat(Texture2D tex, string name)
        {
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            Material m;
            if (sh != null)
            {
                m = new Material(sh) { name = name };
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.SetFloat("_Cull", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = 3100; // 반투명 발판 위에 그려지게
                m.SetTexture("_BaseMap", tex);
            }
            else m = new Material(Shader.Find("Sprites/Default")) { name = name, mainTexture = tex };
            return m;
        }

        // 둥근 경고 배지: 진한 외곽선 + 빨강(아래)→주황(위) 원 + 윗부분 하이라이트 + 굵은 흰 '!'(진한 테두리)
        static Texture2D BadgeTex()
        {
            const int N = 256;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "SharkWarnBadge" };
            var px = new Color[N * N];
            float aa = 2.5f / N;
            var outline = new Color(0.22f, 0.04f, 0.03f);
            var red = new Color(0.86f, 0.1f, 0.06f);
            var orange = new Color(1f, 0.55f, 0.08f);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    var p = new Vector2((x + 0.5f) / N * 2f - 1f, (y + 0.5f) / N * 2f - 1f);
                    float d = p.magnitude;
                    // 원 (외곽선 포함)
                    float outer = 1f - Smooth(0.93f - aa, 0.93f, d);
                    float inner = 1f - Smooth(0.8f - aa, 0.8f, d);
                    var fill = Color.Lerp(red, orange, Mathf.Clamp01(p.y * 0.6f + 0.55f));
                    // 윗부분 반달 하이라이트
                    float hl = (1f - Smooth(0.6f, 0.66f, (p - new Vector2(-0.08f, 0.18f)).magnitude)) * Smooth(0.25f, 0.55f, p.y);
                    fill = Color.Lerp(fill, new Color(1f, 0.85f, 0.55f), hl * 0.45f);
                    var c = Color.Lerp(outline, fill, inner);
                    // '!' : 위가 굵은 막대 + 아래 점 (거리장)
                    float bar = SegDist(p, new Vector2(0f, 0.08f), new Vector2(0f, 0.5f)) - Mathf.Lerp(0.1f, 0.15f, Mathf.InverseLerp(0.08f, 0.5f, p.y));
                    float dot = (p - new Vector2(0f, -0.32f)).magnitude - 0.13f;
                    float g = Mathf.Min(bar, dot);
                    float glyph = 1f - Smooth(-aa, 0f, g);
                    float glyphEdge = 1f - Smooth(0.06f - aa, 0.06f, g);
                    c = Color.Lerp(c, outline, glyphEdge * inner);
                    c = Color.Lerp(c, Color.white, glyph);
                    c.a = outer;
                    px[y * N + x] = c;
                }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        // GLSL smoothstep (Mathf.SmoothStep은 보간이라 다름)
        static float Smooth(float e0, float e1, float x) { float t = Mathf.Clamp01((x - e0) / (e1 - e0)); return t * t * (3f - 2f * t); }

        static float SegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return (p - a - ab * h).magnitude;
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
