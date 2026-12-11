using DG.Tweening;
using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// Z3 동굴 갈림길 동물(CaveAnimal) 연출 (연출 세션, 2026-12-04). 각 PC 로컬, timeScale 무관.
    /// 씬을 고치지 않도록 실행 중 모든 CaveAnimal에 자동으로 붙는다.
    ///  1) 눈: 숨 쉬듯 밝기 변화 + 자연스러운 깜빡임 (부엉이 느리고 크게 / 여우 빠르고 가늘게, 가끔 두 번 / 사슴 가끔 고개 숙임)
    ///  2) 드러남: 빛 가루 + 모델이 톡 튀며 등장 (부엉이는 날개 펼치듯 가로로 벌어졌다 접힘)
    ///  3) 길잡이: 출발 반짝임 + 황금색 빛 꼬리(TrailRenderer, 1.4초 잔상), 도착해서 사라질 때 빛 가루로 흩어짐
    ///  4) 오답 동물: 정답 동물이 출발하면 같은 문제의 나머지 둘이 움찔하고 눈이 어두워짐
    /// CaveAnimal이 Update에서 쓰는 눈 크기·모델 크기 위에 LateUpdate로 덧씌운다. CaveAnimal 코드는 건드리지 않는다.
    /// 모델·애니(Idle/Notice/Run/Fly)가 오면 Animator 트리거는 여기 OnRevealed/OnGuideStarted에서 연결한다.
    /// </summary>
    [DisallowMultipleComponent]
    public class CaveAnimalFx : MonoBehaviour
    {
        // ---------- 자동 부착 ----------
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            // 스테이지 내용은 Addressables로 늦게 생기므로 1초마다 찾아 붙인다 (이벤트 때도 없으면 바로 붙임)
            FxAutoAttach.Register<CaveAnimal, CaveAnimalFx>();
            CaveAnimal.Revealed -= OnRevealedStatic; CaveAnimal.Revealed += OnRevealedStatic;
            CaveAnimal.GuideStarted -= OnGuideStartedStatic; CaveAnimal.GuideStarted += OnGuideStartedStatic;
            CaveAnimal.GuideEnded -= OnGuideEndedStatic; CaveAnimal.GuideEnded += OnGuideEndedStatic;
        }

        static CaveAnimalFx Fx(CaveAnimal a)
        {
            if (a == null) return null;
            var fx = a.GetComponent<CaveAnimalFx>();
            return fx != null ? fx : a.gameObject.AddComponent<CaveAnimalFx>();
        }
        static void OnRevealedStatic(CaveAnimal a) => Fx(a)?.OnRevealed();
        static void OnGuideStartedStatic(CaveAnimal a)
        {
            Fx(a)?.OnGuideStarted();
            // 같은 문제(Question_0X)의 다른 동물들은 움찔
            var q = Question(a);
            if (q == null) return;
            foreach (var other in q.GetComponentsInChildren<CaveAnimal>())
                if (other != a) Fx(other)?.OnLost();
        }
        static void OnGuideEndedStatic(CaveAnimal a) => Fx(a)?.OnGuideEnded();

        // 계층: Question_0X / Animal_Marker_N / CaveAnimal_*
        static Transform Question(CaveAnimal a)
        {
            var p = a.transform.parent;
            return p != null ? p.parent : null;
        }

        // ---------- 동물별 성격 ----------
        struct Mood
        {
            public float breathPeriod, breathAmp;      // 밝기 숨쉬기 (초, 폭 0~1)
            public float blinkClose;                   // 감는 데 걸리는 시간 전체 (초)
            public Vector2 blinkInterval;
            public float doubleBlinkChance;
            public float squint;                       // 평소 세로 비율 (1 = 그대로)
            public float lookDownChance;               // 가끔 눈이 아래로 (사슴 풀 뜯기)
            public Color dust;
        }

        static Mood MoodOf(CaveAnimal.Species s)
        {
            switch (s)
            {
                case CaveAnimal.Species.Owl:
                    return new Mood { breathPeriod = 3.4f, breathAmp = 0.4f, blinkClose = 0.32f, blinkInterval = new Vector2(4f, 8f), doubleBlinkChance = 0f, squint = 1f, lookDownChance = 0f, dust = new Color(1f, 0.9f, 0.45f, 1f) };
                case CaveAnimal.Species.Fox:
                    return new Mood { breathPeriod = 1.3f, breathAmp = 0.22f, blinkClose = 0.1f, blinkInterval = new Vector2(1.8f, 4f), doubleBlinkChance = 0.35f, squint = 0.75f, lookDownChance = 0f, dust = new Color(1f, 0.6f, 0.25f, 1f) };
                default:
                    return new Mood { breathPeriod = 2.4f, breathAmp = 0.28f, blinkClose = 0.16f, blinkInterval = new Vector2(3f, 6f), doubleBlinkChance = 0.1f, squint = 1f, lookDownChance = 0.3f, dust = new Color(0.55f, 1f, 0.5f, 1f) };
            }
        }

        // ---------- 상태 ----------
        CaveAnimal animal;
        Mood mood;
        Transform eyes, model;
        readonly List<Transform> eyeTs = new();
        readonly List<Renderer> eyeRs = new();
        Vector2 eyeSize = new(0.16f, 0.16f);
        Color eyeColor = new(2.5f, 2f, 0.3f);
        Vector3 eyesBasePos;
        MaterialPropertyBlock mpb;
        float phase;
        float blinkStart = -10f, nextBlink, pendingSecondBlink = -1f;
        float lookDownUntil = -1f, nextLookDown;
        float dim = 1f;                 // 오답 반응 때 눈 어둡게
        Vector3 popMul = Vector3.one;   // 모델 크기에 덧곱
        Tween popTween;
        TrailRenderer trail;

        static ParticleSystem dustPs;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        void Awake()
        {
            animal = GetComponent<CaveAnimal>();
            mood = MoodOf(animal != null ? animal.Kind : CaveAnimal.Species.Deer);
            phase = Random.value * 10f;
            nextBlink = Time.time + Random.Range(mood.blinkInterval.x, mood.blinkInterval.y);
            nextLookDown = Time.time + Random.Range(4f, 9f);
            mpb = new MaterialPropertyBlock();
            var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var t = typeof(CaveAnimal);
            if (t.GetField("eyeSize", bf)?.GetValue(animal) is Vector2 es) eyeSize = es;
            if (t.GetField("eyeColor", bf)?.GetValue(animal) is Color ec) eyeColor = ec;
            model = t.GetField("model", bf)?.GetValue(animal) as Transform;
        }

        void OnDestroy()
        {
            popTween?.Kill();
            if (trail != null) Destroy(trail.gameObject);
        }

        bool FindEyes()
        {
            if (eyes != null) return true;
            eyes = transform.Find("Eyes");
            if (eyes == null) return false;
            eyesBasePos = eyes.localPosition;
            foreach (Transform c in eyes)
            {
                eyeTs.Add(c);
                var r = c.GetComponent<Renderer>();
                if (r != null) eyeRs.Add(r);
            }
            return true;
        }

        void LateUpdate()
        {
            UpdateEyes();
            ApplyPop();
            UpdateOwlPose();
        }

        // ---------- 부엉이 자세 (셰이더 VAROGO/OwlPose, 뼈대 없음) ----------
        // 부엉이마다 MaterialPropertyBlock으로 넣는다 (재질 에셋을 바꾸면 전부 같이 움직임).
        //  Idle: 숨쉬기(_Breath 0↔1 천천히) + 살짝 둥실(_Bob)
        //  Notice(드러날 때): 고개 갸웃(_HeadTilt ~22) + 돌아봄(_HeadYaw ~20) → 1.5초 뒤 천천히 풀림
        //  Fly(길잡이 중): 날갯짓(_WingFlap 0↔50 반복)
        static readonly int BreathId = Shader.PropertyToID("_Breath"), BobId = Shader.PropertyToID("_Bob"),
            TiltId = Shader.PropertyToID("_HeadTilt"), YawId = Shader.PropertyToID("_HeadYaw"), FlapId = Shader.PropertyToID("_WingFlap");
        const float OwlBreathPeriod = 3.2f, OwlBob = 0.02f, OwlTilt = 22f, OwlYaw = 20f, OwlFlapMax = 50f, OwlFlapHz = 3.2f;
        readonly List<Renderer> owlRs = new();
        Transform owlModelSeen;
        float notice, flap, noticeSide = 1f;
        MaterialPropertyBlock owlMpb;

        void UpdateOwlPose()
        {
            if (animal == null || animal.Kind != CaveAnimal.Species.Owl || model == null) return;
            if (owlModelSeen != model)
            {
                owlModelSeen = model;
                owlRs.Clear();
                foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                    if (r.sharedMaterial != null && r.sharedMaterial.shader != null && r.sharedMaterial.shader.name == "VAROGO/OwlPose") owlRs.Add(r);
            }
            if (owlRs.Count == 0 || !model.gameObject.activeInHierarchy) return;

            float t = Time.time + phase;
            float breath = 0.5f + 0.5f * Mathf.Sin(t * Mathf.PI * 2f / OwlBreathPeriod);
            float bob = OwlBob * Mathf.Sin(t * Mathf.PI * 2f / (OwlBreathPeriod * 0.5f));
            float flapTarget = animal.IsGuiding ? 1f : 0f;
            flap = Mathf.MoveTowards(flap, flapTarget, Time.deltaTime * 4f);
            float wing = flap * OwlFlapMax * (0.5f + 0.5f * Mathf.Sin(Time.time * OwlFlapHz * Mathf.PI * 2f));

            if (owlMpb == null) owlMpb = new MaterialPropertyBlock();
            foreach (var r in owlRs)
            {
                if (r == null) continue;
                r.GetPropertyBlock(owlMpb);
                owlMpb.SetFloat(BreathId, breath);
                owlMpb.SetFloat(BobId, bob * (1f - flap));
                owlMpb.SetFloat(TiltId, OwlTilt * notice * noticeSide);
                owlMpb.SetFloat(YawId, OwlYaw * notice * noticeSide);
                owlMpb.SetFloat(FlapId, Mathf.Max(wing, wingFlare));
                r.SetPropertyBlock(owlMpb);
            }
        }

        void OwlNotice()
        {
            if (animal.Kind != CaveAnimal.Species.Owl) return;
            DOTween.Kill(owlMpbTarget);
            noticeSide = Random.value < 0.5f ? -1f : 1f;
            DOTween.Sequence().SetTarget(owlMpbTarget).SetLink(gameObject)
                .Append(DOTween.To(() => notice, v => notice = v, 1f, 0.3f).SetEase(Ease.OutBack, 2f))
                .AppendInterval(1.5f)
                .Append(DOTween.To(() => notice, v => notice = v, 0f, 0.8f).SetEase(Ease.InOutSine));
        }
        readonly object owlMpbTarget = new(), wingTarget = new();
        float wingFlare;

        // ---------- 1) 눈 ----------
        void UpdateEyes()
        {
            if (!FindEyes() || !eyes.gameObject.activeInHierarchy) return;
            float now = Time.time;

            // 깜빡임 (감기 40%, 뜨기 60%)
            if (now >= nextBlink)
            {
                blinkStart = now;
                nextBlink = now + Random.Range(mood.blinkInterval.x, mood.blinkInterval.y);
                if (Random.value < mood.doubleBlinkChance) pendingSecondBlink = now + mood.blinkClose + 0.08f;
            }
            if (pendingSecondBlink > 0f && now >= pendingSecondBlink) { blinkStart = now; pendingSecondBlink = -1f; }
            float bt = (now - blinkStart) / Mathf.Max(0.01f, mood.blinkClose);
            float open = 1f;
            if (bt >= 0f && bt < 1f)
                open = bt < 0.4f ? 1f - Mathf.SmoothStep(0f, 1f, bt / 0.4f) : Mathf.SmoothStep(0f, 1f, (bt - 0.4f) / 0.6f);
            open = Mathf.Max(0.08f, open);

            float sy = eyeSize.y * mood.squint * open;
            foreach (var e in eyeTs) if (e != null) e.localScale = new Vector3(eyeSize.x, sy, eyeSize.x);

            // 사슴: 가끔 고개 숙이듯 눈이 내려갔다 올라옴
            float down = 0f;
            if (mood.lookDownChance > 0f && now >= nextLookDown)
            {
                nextLookDown = now + Random.Range(4f, 9f);
                if (Random.value < mood.lookDownChance) lookDownUntil = now + 1.6f;
            }
            if (now < lookDownUntil) down = Mathf.Sin(Mathf.Clamp01(1f - (lookDownUntil - now) / 1.6f) * Mathf.PI) * 0.35f;
            eyes.localPosition = eyesBasePos + Vector3.down * down;

            // 숨쉬기 밝기
            float breath = 1f - mood.breathAmp * (0.5f + 0.5f * Mathf.Sin((now + phase) * Mathf.PI * 2f / mood.breathPeriod));
            var c = eyeColor * (breath * dim);
            c.a = 1f;
            foreach (var r in eyeRs)
            {
                if (r == null) continue;
                r.GetPropertyBlock(mpb);
                mpb.SetColor(BaseColorId, c);
                r.SetPropertyBlock(mpb);
            }
        }

        // ---------- 모델 크기 덧곱 ----------
        // CaveAnimal은 드러나는 0.35초 동안만 모델 크기를 쓴다. 이번 프레임에 CaveAnimal이 새로 썼으면 그 값이 기준,
        // 아니면 지난번 기준을 그대로 써서 배수가 쌓이지 않게 한다.
        Vector3 popBase, popWritten;
        bool popActive;

        void ApplyPop()
        {
            if (model == null) return;
            bool want = popMul != Vector3.one;
            if (!want && !popActive) return;
            var s = model.localScale;
            if (!popActive || s != popWritten) popBase = s;
            model.localScale = popWritten = Vector3.Scale(popBase, popMul);
            popActive = want;
        }

        void Pop(Vector3 from, float time, float overshoot)
        {
            popTween?.Kill();
            popMul = from;
            popTween = DOTween.To(() => popMul, v => popMul = v, Vector3.one, time).SetEase(Ease.OutBack, overshoot).SetLink(gameObject);
        }

        // ---------- 2) 드러남 ----------
        void OnRevealed()
        {
            var center = Center();
            Dust(center, mood.dust, 18, 1.2f, new Vector2(0.05f, 0.12f), 0.9f);
            OwlNotice();
            if (animal.Kind == CaveAnimal.Species.Owl)
            {
                // 실제 모델(OwlPose)이 있으면 진짜 날개를 한 번 폈다 접고, 없으면(그림판) 가로로 벌어지는 크기 팝
                if (owlRs.Count > 0)
                {
                    Pop(new Vector3(1.08f, 0.92f, 1f), 0.4f, 2f);
                    DOTween.Kill(wingTarget);
                    wingFlare = 0f;
                    DOTween.Sequence().SetTarget(wingTarget).SetLink(gameObject)
                        .Append(DOTween.To(() => wingFlare, v => wingFlare = v, 40f, 0.15f).SetEase(Ease.OutQuad))
                        .Append(DOTween.To(() => wingFlare, v => wingFlare = v, 0f, 0.45f).SetEase(Ease.InOutSine));
                }
                else Pop(new Vector3(1.45f, 0.8f, 1f), 0.55f, 2.2f);  // 날개 펼쳤다 접는 느낌
            }
            else if (animal.Kind == CaveAnimal.Species.Fox)
            {
                Pop(new Vector3(0.85f, 1.2f, 1f), 0.3f, 3f);          // 톡 튀어 오름
                Hop(0.25f, 0.3f);
            }
            else
                Pop(new Vector3(0.9f, 1.15f, 1f), 0.45f, 2f);         // 고개 드는 느낌
        }

        void Hop(float height, float time)
        {
            if (model == null) return;
            model.DOKill(true);
            model.DOPunchPosition(Vector3.up * height, time, 1, 0f).SetLink(model.gameObject);
        }

        // ---------- 3) 길잡이 ----------
        void OnGuideStarted()
        {
            var center = Center();
            Dust(center, mood.dust, 26, 2f, new Vector2(0.06f, 0.14f), 1f);
            Pop(new Vector3(1.2f, 0.85f, 1f), 0.3f, 2f);
            if (trail == null) trail = MakeTrail();
            trail.Clear();
            trail.emitting = true;
        }

        void OnGuideEnded()
        {
            var center = Center();
            Dust(center, mood.dust, 40, 2.2f, new Vector2(0.06f, 0.16f), 1.3f);
            if (trail != null) trail.emitting = false;
            popTween?.Kill(); popMul = Vector3.one;
        }

        TrailRenderer MakeTrail()
        {
            var go = new GameObject("GuideTrail (fx)");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.up * (animal.Kind == CaveAnimal.Species.Owl ? 0.6f : 0.5f);
            var tr = go.AddComponent<TrailRenderer>();
            // 2026-12-11 KJ: 어두운 동굴에서 지나간 길이 보이게 황금색 빛줄기(잔상)로. 길게 남고, 빛나는(HDR) 재질
            tr.time = 1.4f;
            tr.minVertexDistance = 0.08f;
            tr.widthCurve = new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(0.4f, 0.22f), new Keyframe(1f, 0f));
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.97f, 0.8f), 0f), new GradientColorKey(new Color(1f, 0.8f, 0.3f), 0.25f), new GradientColorKey(new Color(1f, 0.6f, 0.12f), 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.75f, 0.35f), new GradientAlphaKey(0f, 1f) });
            tr.colorGradient = g;
            tr.alignment = LineAlignment.View;
            tr.numCapVertices = 4;
            tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            tr.receiveShadows = false;
            tr.sharedMaterial = GoldTrailMat();
            tr.emitting = false;
            return tr;
        }

        // ---------- 4) 오답 동물 ----------
        void OnLost()
        {
            // 움찔: 몸을 움츠렸다 돌아옴 + 눈이 잠깐 어두워짐
            if (model != null && model.gameObject.activeInHierarchy)
            {
                Pop(new Vector3(1.1f, 0.8f, 1f), 0.4f, 1.5f);
                model.DOKill(true);
                model.DOShakePosition(0.3f, new Vector3(0.08f, 0f, 0.08f), 25, 90f, false, true).SetLink(model.gameObject);
            }
            DOTween.Kill(this);
            dim = 1f;
            DOTween.Sequence().SetTarget(this).SetLink(gameObject)
                .Append(DOTween.To(() => dim, v => dim = v, 0.25f, 0.25f))
                .AppendInterval(1.5f)
                .Append(DOTween.To(() => dim, v => dim = v, 1f, 1f));
        }

        // ---------- 공용 ----------
        Vector3 Center()
        {
            if (model != null && model.gameObject.activeInHierarchy)
            {
                var r = model.GetComponentInChildren<Renderer>();
                if (r != null) return r.bounds.center;
            }
            return transform.position + Vector3.up * 0.8f;
        }

        static void Dust(Vector3 at, Color color, int count, float speed, Vector2 size, float life)
        {
            if (dustPs == null) dustPs = MakeDust();
            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            for (int i = 0; i < count; i++)
            {
                ep.position = at + Random.insideUnitSphere * 0.35f;
                ep.velocity = (Random.onUnitSphere + Vector3.up * 0.6f) * speed * Random.Range(0.3f, 1f);
                ep.startSize = Random.Range(size.x, size.y);
                ep.startLifetime = Random.Range(life * 0.6f, life);
                ep.startColor = color;
                dustPs.Emit(ep, 1);
            }
        }

        static Material sharedMat;
        static Material goldTrailMat;
        // 황금 잔상: 틴트를 1보다 크게(HDR) 줘서 어둠 속에서 빛나 보이게 (블룸이 있으면 번짐)
        static Material GoldTrailMat()
        {
            if (goldTrailMat == null)
            {
                goldTrailMat = new Material(Shader.Find("Sprites/Default")) { name = "M_CaveAnimalGoldTrail (runtime)" };
                goldTrailMat.color = new Color(2.4f, 1.8f, 0.7f, 1f);
            }
            return goldTrailMat;
        }

        static Material SharedMat()
        {
            if (sharedMat == null) sharedMat = new Material(Shader.Find("Sprites/Default")) { name = "M_CaveAnimalFx (runtime)" };
            return sharedMat;
        }

        static ParticleSystem MakeDust()
        {
            var go = new GameObject("CaveAnimalFx Dust");
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.maxParticles = 500;
            main.gravityModifier = -0.05f;   // 살짝 떠오름
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var vel = ps.limitVelocityOverLifetime; vel.enabled = true; vel.limit = 0.6f; vel.dampen = 0.15f;
            var size = ps.sizeOverLifetime; size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(0.2f, 1f), new Keyframe(1f, 0f)));
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.sharedMaterial = SharedMat();
            return ps;
        }
    }
}
