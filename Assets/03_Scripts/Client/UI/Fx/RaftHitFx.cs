using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// 비행 뗏목 피격 파편 연출 (연출 세션, 2026-12-11 KJ). 내구도가 깎이는 순간(FlightCourse) 각 PC가 호출 — 로컬 재생.
    ///  - 부서진 판자 조각(아트 VARCO 모델 BrokenPlank_A)이 뗏목에서 회전하며 튀어나가 떨어지고, 끝에 작아지며 사라진다
    ///  - 나무 가루 먼지가 같이 퍼진다
    /// 파편은 뗏목 기준 공간에서 움직여 날아가는 뗏목 옆에 보인다. 모델은 Resources/Fx/BrokenPlank 프리팹 (없으면 납작한 상자).
    /// 예전 임시 보라색 구체(FlightFx.Burst)를 대체. timeScale 무관.
    /// </summary>
    public class RaftHitFx : MonoBehaviour
    {
        const int PlankCount = 8, DustCount = 26;
        const float PlankSizeMin = 0.4f, PlankSizeMax = 0.75f;
        const float Life = 1.9f;
        static readonly Color DustColor = new Color(0.62f, 0.48f, 0.32f, 0.75f);

        static Mesh plankMesh;
        static Material plankMat, dustMat;
        static Texture2D dustTex;
        static bool loaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { plankMesh = null; plankMat = null; dustMat = null; dustTex = null; loaded = false; }

        /// <summary>뗏목이 맞은 순간. raft 없으면 at 위치에 월드 기준으로</summary>
        public static void Play(Transform raft, Vector3 at)
        {
            Load();
            var half = LightningHitFx.RaftHalfSize(raft);
            var go = new GameObject("RaftHitFx");
            go.transform.position = raft != null ? raft.position + Vector3.up * half.y : at;
            if (raft != null) go.transform.rotation = raft.rotation;

            var planks = MakePlanks(go.transform, raft, half);
            planks.Play(); // 멈춘 상태에서 Emit만 하면 입자가 움직이지 않는다
            planks.Emit(PlankCount);
            var dust = MakeDust(go.transform, raft, half);
            dust.Play();
            dust.Emit(DustCount);
            Destroy(go, Life + 0.6f);
        }

        static void Load()
        {
            if (loaded) return;
            loaded = true;
            var prefab = Resources.Load<GameObject>("Fx/BrokenPlank");
            if (prefab != null)
            {
                var mf = prefab.GetComponent<MeshFilter>();
                var mr = prefab.GetComponent<MeshRenderer>();
                if (mf != null) plankMesh = mf.sharedMesh;
                if (mr != null) plankMat = mr.sharedMaterial;
            }
            if (plankMesh == null)
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                plankMesh = cube.GetComponent<MeshFilter>().sharedMesh;
                Destroy(cube);
            }
            if (plankMat == null)
            {
                plankMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                plankMat.SetColor("_BaseColor", new Color(0.55f, 0.36f, 0.2f));
            }
        }

        static ParticleSystem NewSystem(string name, Transform parent, Transform space)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.duration = Life + 0.5f;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate; // 화면 밖이어도 멈추지 않게
            if (space != null)
            {
                // 뗏목과 같이 움직이는 공간: 날아가는 뗏목 옆에 파편이 보인다
                main.simulationSpace = ParticleSystemSimulationSpace.Custom;
                main.customSimulationSpace = space;
            }
            else main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission;
            em.rateOverTime = 0f;
            return ps;
        }

        static ParticleSystem MakePlanks(Transform parent, Transform raft, Vector3 half)
        {
            var ps = NewSystem("Planks", parent, raft);
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(Life * 0.8f, Life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(7f, 10.5f); // 위로 솟는 힘 (꼭대기까지 약 0.5~0.75초, 2~4m)
            main.startSize = new ParticleSystem.MinMaxCurve(PlankSizeMin, PlankSizeMax);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 1.45f;
            main.maxParticles = 32;

            var shape = ps.shape;
            // 위로 벌어진 원뿔: 솟구치며 바깥으로 퍼졌다가 포물선으로 떨어진다 (2026-12-11 KJ)
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 38f;
            shape.radius = Mathf.Max(half.x, half.z) * 0.7f;
            shape.randomDirectionAmount = 0.15f;
            shape.rotation = new Vector3(-90f, 0f, 0f); // 원뿔을 위로

            // 빙글빙글
            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.separateAxes = true;
            rot.x = new ParticleSystem.MinMaxCurve(-9f, 9f);
            rot.y = new ParticleSystem.MinMaxCurve(-6f, 6f);
            rot.z = new ParticleSystem.MinMaxCurve(-9f, 9f);

            // 끝 무렵 작아지며 사라짐 (불투명 재질이라 투명도 대신 크기)
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 1f), new Keyframe(0.78f, 1f), new Keyframe(1f, 0f)));

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = plankMesh;
            r.sharedMaterial = plankMat;
            r.alignment = ParticleSystemRenderSpace.World;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return ps;
        }

        static ParticleSystem MakeDust(Transform parent, Transform raft, Vector3 half)
        {
            var ps = NewSystem("Dust", parent, raft);
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.5f, 1.2f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = DustColor;
            main.gravityModifier = -0.05f;
            main.maxParticles = 64;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(half.x * 2f, half.y, half.z * 2f);
            shape.randomDirectionAmount = 1f;

            var vel = ps.limitVelocityOverLifetime;
            vel.enabled = true;
            vel.limit = 0.5f;
            vel.dampen = 0.15f;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 1.6f));

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.sharedMaterial = DustMat();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return ps;
        }

        static Material DustMat()
        {
            if (dustMat != null) return dustMat;
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh != null)
            {
                dustMat = new Material(sh);
                dustMat.SetFloat("_Surface", 1f);
                dustMat.SetFloat("_Blend", 0f); // 알파 블렌드
                dustMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                dustMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                dustMat.SetFloat("_ZWrite", 0f);
                dustMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                dustMat.renderQueue = 3000;
                dustMat.SetTexture("_BaseMap", DustTex());
            }
            else
            {
                dustMat = new Material(Shader.Find("Sprites/Default"));
                dustMat.mainTexture = DustTex();
            }
            return dustMat;
        }

        static Texture2D DustTex()
        {
            if (dustTex != null) return dustTex;
            const int N = 64;
            dustTex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float n = Mathf.PerlinNoise(x * 0.12f, y * 0.12f);
                    float a = Mathf.Clamp01(1f - d) * Mathf.Lerp(0.6f, 1f, n);
                    px[y * N + x] = new Color(1f, 1f, 1f, a * a);
                }
            dustTex.SetPixels(px);
            dustTex.Apply();
            return dustTex;
        }
    }
}
