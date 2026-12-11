using System.Collections.Generic;
using DG.Tweening;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// 비행 번개 피격 연출 (연출 세션, 2026-12-11 KJ). LightningStrike.PlayHit()에서 각 PC가 호출 (로컬 재생, 동기화 불필요).
    ///  ① 하얀 화면 플래시: 번쩍 두 번 (0.06초 → 꺼짐 → 약하게 한 번 더) 후 0.35초 동안 사라짐
    ///  ② 뗏목 주변 전기 스파크 ~1초: 뗏목을 감싸는 지그재그 전기 줄기(파지직 깜빡임) + 튀는 불꽃 + 순간 빛
    ///  ③ 카메라 짧은 흔들림: Cinemachine 3 Impulse (비행 카메라에 Listener가 없으면 실행 중 붙인다)
    ///  ④ 감전 소리: GameAudio "sfx_flt_lightning_shock" (파일 없으면 코드로 만든 지직 소리)
    /// 내구도 HUD 플래시·판자(FlightHudFx), 캐릭터 감전 애니(SeatAnim 5)는 그대로 두고 그 위에 더한다. timeScale 무관.
    /// </summary>
    public class LightningHitFx : MonoBehaviour
    {
        // ① 화면 플래시
        const float FlashAlpha = 0.75f, FlashSecond = 0.4f, FlashFade = 0.35f;
        // ② 스파크
        const float SparkTime = 1.0f;
        const int ArcCount = 7, ArcPoints = 9;
        const float ArcFlicker = 0.045f;       // 줄기 모양 바뀌는 간격 (초)
        const float ArcWidth = 0.09f;
        const float LightRange = 9f, LightPeak = 9f;
        static readonly Color ArcColor = new Color(0.65f, 0.9f, 1f);
        static readonly Color ArcCore = new Color(1f, 1f, 1f);
        // ③ 흔들림
        const float ImpulseForce = 0.7f, ImpulseTime = 0.35f;
        // ④ 소리
        const string ShockSfx = "sfx_flt_lightning_shock";

        static Material arcMat, sparkMat;
        static Texture2D sparkTex;
        static AudioClip shockClip;
        static Image flashImg;
        static Sequence flashSeq;
        static CinemachineImpulseSource impulse;

        Transform follow;
        Vector3 halfSize;
        readonly List<LineRenderer> arcs = new List<LineRenderer>();
        Light glow;
        ParticleSystem sparks;
        float start, nextShape;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            arcMat = null; sparkMat = null; sparkTex = null; shockClip = null;
            flashImg = null; flashSeq = null; impulse = null;
        }

        /// <summary>번개가 뗏목에 맞은 순간. raft = 뗏목(없으면 at 위치에서), at = 번개 지점</summary>
        public static void Play(Transform raft, Vector3 at)
        {
            ScreenFlash();
            Shake();
            GameAudio.Play2D(ShockSfx, 0.9f, 1f, ShockClip());

            var go = new GameObject("LightningHitFx");
            var fx = go.AddComponent<LightningHitFx>();
            fx.follow = raft;
            fx.halfSize = RaftHalfSize(raft);
            go.transform.position = raft != null ? raft.position + Vector3.up * fx.halfSize.y : at;
            fx.Build();
        }

        // ---------- ① 화면 플래시 ----------

        static void ScreenFlash()
        {
            if (flashImg == null)
            {
                var go = new GameObject("LightningFlash", typeof(RectTransform));
                DontDestroyOnLoad(go);
                var canvas = go.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 400; // HUD 위, 페이드(검은 화면) 아래가 되도록 적당히
                var img = new GameObject("White", typeof(RectTransform)).AddComponent<Image>();
                img.transform.SetParent(go.transform, false);
                var rt = img.rectTransform;
                rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
                rt.offsetMin = rt.offsetMax = Vector2.zero;
                img.raycastTarget = false;
                img.color = new Color(1f, 1f, 1f, 0f);
                flashImg = img;
            }
            flashSeq?.Kill();
            var c = new Color(0.92f, 0.97f, 1f, 0f);
            flashImg.color = c;
            flashSeq = DOTween.Sequence().SetUpdate(true)
                .Append(flashImg.DOFade(FlashAlpha, 0.03f))
                .AppendInterval(0.04f)
                .Append(flashImg.DOFade(0.05f, 0.05f))
                .Append(flashImg.DOFade(FlashAlpha * FlashSecond, 0.03f))
                .Append(flashImg.DOFade(0f, FlashFade).SetEase(Ease.OutQuad));
        }

        // ---------- ③ 흔들림 ----------

        static void Shake()
        {
            var brain = Camera.main != null ? Camera.main.GetComponent<CinemachineBrain>() : null;
            if (brain != null && brain.ActiveVirtualCamera is CinemachineCamera vcam
                && vcam.GetComponent<CinemachineImpulseListener>() == null)
                vcam.gameObject.AddComponent<CinemachineImpulseListener>();
            if (impulse == null)
            {
                var go = new GameObject("LightningImpulse");
                DontDestroyOnLoad(go);
                impulse = go.AddComponent<CinemachineImpulseSource>();
                // 코드로 붙이면 Legacy(신호 없음)로 시작 → 기본값처럼 맞춘다
                var def = impulse.ImpulseDefinition;
                def.ImpulseType = CinemachineImpulseDefinition.ImpulseTypes.Uniform;
                def.ImpulseShape = CinemachineImpulseDefinition.ImpulseShapes.Rumble;
                def.ImpulseDuration = ImpulseTime;
            }
            var at = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
            impulse.GenerateImpulseAt(at, new Vector3(0.4f, -1f, 0.2f).normalized * ImpulseForce);
        }

        // ---------- ② 스파크 ----------

        internal static Vector3 RaftHalfSize(Transform raft)
        {
            if (raft == null) return new Vector3(1.5f, 0.6f, 2f);
            bool any = false;
            var b = new Bounds(raft.position, Vector3.zero);
            foreach (var r in raft.GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer || r is LineRenderer || !r.enabled) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (!any) return new Vector3(1.5f, 0.6f, 2f);
            var e = b.extents;
            return new Vector3(Mathf.Clamp(e.x, 0.8f, 4f), Mathf.Clamp(e.y, 0.4f, 2f), Mathf.Clamp(e.z, 0.8f, 5f));
        }

        void Build()
        {
            start = Time.time;
            for (int i = 0; i < ArcCount; i++)
            {
                var lr = new GameObject("Arc").AddComponent<LineRenderer>();
                lr.transform.SetParent(transform, false);
                lr.useWorldSpace = false;
                lr.positionCount = ArcPoints;
                lr.sharedMaterial = ArcMat();
                lr.numCapVertices = 2;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(ArcColor, 0f), new GradientColorKey(ArcCore, 0.5f), new GradientColorKey(ArcColor, 1f) },
                          new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
                lr.colorGradient = g;
                arcs.Add(lr);
            }

            glow = new GameObject("ShockLight").AddComponent<Light>();
            glow.transform.SetParent(transform, false);
            glow.type = LightType.Point;
            glow.color = ArcColor;
            glow.range = LightRange;
            glow.intensity = LightPeak;
            glow.shadows = LightShadows.None;

            sparks = BuildSparks();
            sparks.Play(); // 멈춘 상태에서 Emit만 하면 입자가 움직이지 않는다
            sparks.Emit(60);

            Reshape();
            Update();
        }

        ParticleSystem BuildSparks()
        {
            var go = new GameObject("Sparks");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = SparkTime;
            main.loop = false;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.45f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 11f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.14f);
            main.startColor = new ParticleSystem.MinMaxGradient(ArcCore, ArcColor);
            main.gravityModifier = 1.2f;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 300;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            var em = ps.emission;
            em.rateOverTime = 0f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = halfSize * 2f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(ArcColor, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.06f;
            r.lengthScale = 2f;
            r.sharedMaterial = SparkMat();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return ps;
        }

        void Update()
        {
            float t = (Time.time - start) / SparkTime;
            if (t >= 1f) { Destroy(gameObject); return; }
            if (follow != null) transform.position = follow.position + Vector3.up * halfSize.y;

            // 파지직: 일정 간격으로 줄기 모양을 새로 만들고, 갈수록 켜지는 줄기가 줄어든다
            if (Time.time >= nextShape) Reshape();
            float fade = 1f - t * t;
            foreach (var lr in arcs) lr.widthMultiplier = ArcWidth * Mathf.Lerp(0.5f, 1.2f, fade);
            glow.intensity = LightPeak * fade * Random.Range(0.45f, 1f);

            // 남은 동안 띄엄띄엄 불꽃
            if (Random.value < 0.35f * fade) sparks.Emit(Random.Range(2, 7));
        }

        void Reshape()
        {
            nextShape = Time.time + ArcFlicker * Random.Range(0.7f, 1.4f);
            float t = (Time.time - start) / SparkTime;
            float on = Mathf.Lerp(1f, 0.25f, t);
            foreach (var lr in arcs)
            {
                bool show = Random.value < on;
                lr.enabled = show;
                if (!show) continue;
                // 뗏목 겉면 위 두 점을 지그재그로 잇는다 (가끔 위로 튀는 줄기)
                Vector3 a = OnHull(), b = Random.value < 0.25f ? a + new Vector3(Random.Range(-1f, 1f), Random.Range(1.2f, 2.5f), Random.Range(-1f, 1f)) : OnHull();
                float jag = Mathf.Max(0.15f, (b - a).magnitude * 0.18f);
                for (int i = 0; i < ArcPoints; i++)
                {
                    float k = i / (float)(ArcPoints - 1);
                    var p = Vector3.Lerp(a, b, k);
                    if (i > 0 && i < ArcPoints - 1) p += Random.insideUnitSphere * jag;
                    lr.SetPosition(i, p);
                }
            }
        }

        Vector3 OnHull()
        {
            var h = halfSize * 1.15f;
            var p = new Vector3(Random.Range(-h.x, h.x), Random.Range(-h.y, h.y), Random.Range(-h.z, h.z));
            // 한 축을 겉면으로 밀어 뗏목을 감싸게
            int axis = Random.Range(0, 3);
            p[axis] = Mathf.Sign(Random.value - 0.5f) * h[axis];
            return p;
        }

        // ---------- 재료 ----------

        static Material AdditiveMat(Texture tex)
        {
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            Material m;
            if (sh != null)
            {
                m = new Material(sh);
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 2f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                m.SetFloat("_ZWrite", 0f);
                m.SetFloat("_Cull", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = 3100;
                m.SetColor("_BaseColor", new Color(2.2f, 2.4f, 2.6f, 1f)); // HDR → 블룸
                if (tex != null) m.SetTexture("_BaseMap", tex);
            }
            else
            {
                m = new Material(Shader.Find("Sprites/Default"));
                if (tex != null) m.mainTexture = tex;
            }
            return m;
        }

        static Material ArcMat() => arcMat != null ? arcMat : arcMat = AdditiveMat(null);
        static Material SparkMat() => sparkMat != null ? sparkMat : sparkMat = AdditiveMat(SparkTex());

        static Texture2D SparkTex()
        {
            if (sparkTex != null) return sparkTex;
            const int N = 32;
            sparkTex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    px[y * N + x] = new Color(1f, 1f, 1f, a * a);
                }
            sparkTex.SetPixels(px);
            sparkTex.Apply();
            return sparkTex;
        }

        // 지직 소리 (파일 없을 때): 끊기는 잡음 + 낮은 웅 소리, 0.7초
        static AudioClip ShockClip()
        {
            if (shockClip != null) return shockClip;
            const int rate = 44100;
            const float len = 0.7f;
            int n = (int)(rate * len);
            var data = new float[n];
            var rnd = new System.Random(7);
            float gate = 1f, lp = 0f;
            int gateLeft = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                if (gateLeft-- <= 0)
                {
                    gate = rnd.NextDouble() < 0.7 ? 1f : 0.1f;
                    gateLeft = rnd.Next(rate / 200, rate / 40);
                }
                float noise = (float)(rnd.NextDouble() * 2 - 1);
                lp += (noise - lp) * 0.55f;
                float buzz = Mathf.Sign(Mathf.Sin(2f * Mathf.PI * 110f * t)) * 0.25f;
                float env = Mathf.Exp(-t * 3.2f) * Mathf.Clamp01(t * 200f);
                data[i] = (lp * gate * 0.8f + buzz * gate) * env * 0.7f;
            }
            shockClip = AudioClip.Create("TempShock", n, 1, rate, false);
            shockClip.SetData(data, 0);
            return shockClip;
        }
    }
}
