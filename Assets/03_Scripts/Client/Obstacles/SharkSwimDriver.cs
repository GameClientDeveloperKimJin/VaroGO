using UnityEngine;

namespace VaroGO.Client
{
    // 청상아리 헤엄 동작 (셰이더 방식, 아트 2026-12-04). 몸 휘기·꼬리·지느러미·턱은 재질(VAROGO/FishSwim)이 정점으로 움직이고,
    // 이 컴포넌트가 동작 프리셋 값을 MaterialPropertyBlock으로 넣는다 (상어마다 따로, 재질 공유).
    // 이동·방향·기울기·전체 회전은 루트를 움직이는 코드(SharkSea·SharkAttackZone)가 한다.
    // 프리셋 값은 Assets/05_Docs/02_아트/청상아리_규격.md "동작별 값 프리셋".
    public class SharkSwimDriver : MonoBehaviour
    {
        public struct Pose
        {
            public float speed, amp, waves, twist, curl, fold, finAmp, jaw;
            public Pose(float speed, float amp, float waves, float twist, float curl, float fold, float finAmp, float jaw)
            { this.speed = speed; this.amp = amp; this.waves = waves; this.twist = twist; this.curl = curl; this.fold = fold; this.finAmp = finAmp; this.jaw = jaw; }

            public static Pose Lerp(Pose a, Pose b, float t)
            {
                t = Mathf.Clamp01(t);
                return new Pose(Mathf.Lerp(a.speed, b.speed, t), Mathf.Lerp(a.amp, b.amp, t), Mathf.Lerp(a.waves, b.waves, t),
                                Mathf.Lerp(a.twist, b.twist, t), Mathf.Lerp(a.curl, b.curl, t), Mathf.Lerp(a.fold, b.fold, t),
                                Mathf.Lerp(a.finAmp, b.finAmp, t), Mathf.Lerp(a.jaw, b.jaw, t));
            }
        }

        // 아트 프리셋 (Speed/Amp/Waves/Twist/Curl/Fold/FinAmp/Jaw). Jaw: 0 = 입 크게 벌림, 38~40 = 닫힘
        public static readonly Pose Swim = new Pose(0.8f, 0.45f, 0.9f, 0f, 0f, 0f, 0.12f, 20f);
        public static readonly Pose Circle = new Pose(0.8f, 0.3f, 0.9f, 0f, 1.1f, 0f, 0.12f, 20f);
        public static readonly Pose LeapUp = new Pose(2f, 0.7f, 0.6f, 0f, 0f, 0f, 0.05f, 12f);
        public static readonly Pose LeapAir = new Pose(1.2f, 0.15f, 0.9f, 12f, 0f, 0f, 0.25f, 0f);
        public static readonly Pose Dive = new Pose(1f, 0.1f, 0.6f, 0f, 0f, -0.8f, 0f, 38f);
        public static readonly Pose BiteHang = new Pose(1.25f, 1f, 0.6f, 28f, 0f, 0f, 0.25f, 0f);
        public static readonly Pose Shaken = new Pose(2.5f, 0.9f, 0.6f, 30f, 0f, 0f, 0.3f, 0f);
        public static readonly Pose Fall = new Pose(1f, 0.8f, 1.2f, 15f, 0f, 0f, 0.3f, 0f);

        static readonly int SpeedId = Shader.PropertyToID("_Speed");
        static readonly int AmpId = Shader.PropertyToID("_Amplitude");
        static readonly int WavesId = Shader.PropertyToID("_Waves");
        static readonly int FinId = Shader.PropertyToID("_FinAmp");
        static readonly int TwistId = Shader.PropertyToID("_Twist");
        static readonly int CurlId = Shader.PropertyToID("_Curl");
        static readonly int FoldId = Shader.PropertyToID("_Fold");
        static readonly int JawId = Shader.PropertyToID("_JawClose");
        static readonly int PhaseId = Shader.PropertyToID("_Phase");

        [Tooltip("동작이 바뀔 때 섞이는 빠르기 (클수록 빨리 바뀜)")]
        [SerializeField, Min(0.1f)] float blendSpeed = 8f;

        Renderer[] renderers;
        MaterialPropertyBlock mpb;
        Pose current = Swim, target = Swim;
        float phase;
        float jawOverride = -1f;

        void Awake()
        {
            renderers = GetComponentsInChildren<Renderer>(true);
            mpb = new MaterialPropertyBlock();
            phase = Random.value * 10f; // 상어마다 다르게 (모두 같은 박자로 흔들리지 않게)
            Apply();
        }

        /// <summary>목표 동작. 곧바로 바꾸려면 snap</summary>
        public void SetPose(Pose pose, bool snap = false)
        {
            target = pose;
            if (snap) current = pose;
        }

        /// <summary>턱 값을 직접 정한다 (0 = 크게 벌림, 38 = 닫힘). 음수면 동작 값 사용</summary>
        public void SetJaw(float jawClose) => jawOverride = jawClose;

        void LateUpdate()
        {
            current = Pose.Lerp(current, target, 1f - Mathf.Exp(-blendSpeed * Time.deltaTime));
            Apply();
        }

        void Apply()
        {
            if (renderers == null) return;
            foreach (var r in renderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(mpb);
                mpb.SetFloat(SpeedId, current.speed);
                mpb.SetFloat(AmpId, current.amp);
                mpb.SetFloat(WavesId, current.waves);
                mpb.SetFloat(FinId, current.finAmp);
                mpb.SetFloat(TwistId, current.twist);
                mpb.SetFloat(CurlId, current.curl);
                mpb.SetFloat(FoldId, current.fold);
                mpb.SetFloat(JawId, jawOverride >= 0f ? jawOverride : current.jaw);
                mpb.SetFloat(PhaseId, phase);
                r.SetPropertyBlock(mpb);
            }
        }
    }
}
