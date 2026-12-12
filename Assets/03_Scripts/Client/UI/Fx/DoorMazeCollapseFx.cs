using System.Collections;
using Unity.Cinemachine;
using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// Stage2 Z5 미로 함정(천장 붕괴) 연출 (연출 세션, 2026-12-12 KJ). 각 PC 로컬, timeScale 무관, 판정 없음.
    /// 천장 조각 움직임·붕괴 소리·죽음은 DoorMaze가 한다. 여기서는 카메라 흔들림과 먼지만 더한다.
    ///  - CollapseStarted: 덮칠 때까지 카메라가 잘게 떨리고(점점 세게) 천장에서 돌가루가 떨어짐
    ///  - CollapseImpact: 크게 한 번 쿵 + 바닥에서 먼지 구름
    /// 두 이벤트는 미로 밖 PC에서도 울리므로 내 캐릭터가 미로 안일 때만(ViewerInMaze) 재생한다.
    /// 실행 중 DoorMaze에 자동으로 붙는다.
    /// </summary>
    [DisallowMultipleComponent]
    public class DoorMazeCollapseFx : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() => FxAutoAttach.Register<DoorMaze, DoorMazeCollapseFx>();

        // 떨림: 짧은 흔들림을 이어 붙여 점점 세게
        const float TremorMax = 3f;                 // 덮치는 이벤트가 안 와도 멈추는 시간 (초)
        const float TremorStep = 0.09f, TremorTime = 0.16f, TremorFrom = 0.05f, TremorTo = 0.16f, TremorRamp = 1.6f;
        const float ImpactForce = 0.5f, ImpactTime = 0.55f;
        // 먼지: 내 캐릭터 둘레만
        const float GritRange = 4.5f, GritPerSecond = 130f, PuffPerSecond = 24f, CloudRange = 5f;
        const int CloudCount = 80, ImpactGrit = 60;
        const float DefaultCeiling = 4f, MaxCeiling = 8f;

        static readonly Color GritA = new Color(0.3f, 0.29f, 0.28f, 1f), GritB = new Color(0.52f, 0.48f, 0.43f, 1f);
        static readonly Color DustA = new Color(0.5f, 0.47f, 0.43f, 0.5f), DustB = new Color(0.66f, 0.62f, 0.56f, 0.4f);

        DoorMaze maze;
        GameObject root;
        ParticleSystem grit, dust;
        Material gritMat, dustMat;
        Texture2D softTex, chipTex;
        CinemachineImpulseSource tremor, impact;
        Coroutine running;

        void OnEnable()
        {
            maze = GetComponent<DoorMaze>();
            if (maze == null) return;
            maze.CollapseStarted += OnStarted;
            maze.CollapseImpact += OnImpact;
        }

        void OnDisable()
        {
            if (maze != null) { maze.CollapseStarted -= OnStarted; maze.CollapseImpact -= OnImpact; }
            StopTremor();
        }

        void OnDestroy()
        {
            if (root != null) Destroy(root);
            if (gritMat != null) Destroy(gritMat);
            if (dustMat != null) Destroy(dustMat);
            if (softTex != null) Destroy(softTex);
            if (chipTex != null) Destroy(chipTex);
        }

        void OnStarted()
        {
            StopTremor();
            if (!maze.ViewerInMaze) return;
            Build();
            running = StartCoroutine(Tremor());
        }

        void OnImpact()
        {
            StopTremor();
            if (!maze.ViewerInMaze) return;
            var me = Viewer();
            if (me == null) return;
            Build();
            Shake(impact, Vector3.down * ImpactForce);

            Vector3 feet = me.transform.position;
            float h = CeilingHeight(feet);
            // 사방으로 밀려 나가는 먼지 구름. 천장 조각이 바닥을 덮으므로 낮은 먼지는 묻힌다 → 조각 위 높이까지 채우고 위로 솟게 한다
            var ep = new ParticleSystem.EmitParams();
            for (int i = 0; i < CloudCount; i++)
            {
                var o = Random.insideUnitCircle * CloudRange;
                var dir = new Vector3(o.x, 0f, o.y).normalized;
                ep.position = feet + new Vector3(o.x, Random.Range(0.4f, Mathf.Min(h, 3.4f)), o.y);
                ep.velocity = dir * Random.Range(0.8f, 2.4f) + Vector3.up * Random.Range(0.6f, 1.8f);
                ep.startSize = Random.Range(1.6f, 3.2f);
                ep.startLifetime = Random.Range(0.9f, 1.7f); // 부활해서 화면이 밝아지기 전에 걷힌다
                ep.startColor = Color.Lerp(DustA, DustB, Random.value);
                ep.rotation = Random.Range(0f, 360f);
                dust.Emit(ep, 1);
            }
            for (int i = 0; i < ImpactGrit; i++) EmitGrit(feet, h * Random.Range(0.3f, 0.9f), 2f);
        }

        IEnumerator Tremor()
        {
            float nextShake = 0f, gritDebt = 0f, puffDebt = 0f;
            for (float t = 0f; t < TremorMax; t += Time.deltaTime)
            {
                var me = Viewer();
                if (me == null || me.IsDead || !maze.ViewerInMaze) break;
                float k = Mathf.Clamp01(t / TremorRamp);
                if (t >= nextShake)
                {
                    nextShake = t + TremorStep;
                    Shake(tremor, Random.onUnitSphere * Mathf.Lerp(TremorFrom, TremorTo, k));
                }
                Vector3 feet = me.transform.position;
                float h = CeilingHeight(feet);
                gritDebt += GritPerSecond * Mathf.Lerp(0.5f, 1.4f, k) * Time.deltaTime;
                for (; gritDebt >= 1f; gritDebt--) EmitGrit(feet, h, 0.3f);
                puffDebt += PuffPerSecond * Time.deltaTime;
                for (; puffDebt >= 1f; puffDebt--) EmitPuff(feet, h);
                yield return null;
            }
            running = null;
        }

        void StopTremor()
        {
            if (running != null) StopCoroutine(running);
            running = null;
        }

        // ---------- 돌가루 ----------
        void EmitGrit(Vector3 feet, float height, float side)
        {
            var o = Random.insideUnitCircle * GritRange;
            var ep = new ParticleSystem.EmitParams
            {
                position = feet + new Vector3(o.x, height, o.y),
                velocity = new Vector3(Random.Range(-side, side), Random.Range(-1f, 0f), Random.Range(-side, side)),
                startSize = Random.Range(0.05f, 0.16f),
                startLifetime = Mathf.Sqrt(2f * Mathf.Max(0.2f, height) / 9.81f), // 바닥에 닿을 때쯤 사라짐
                startColor = Color.Lerp(GritA, GritB, Random.value),
                rotation = Random.Range(0f, 360f)
            };
            grit.Emit(ep, 1);
        }

        // 천장에서 스르르 내려오는 옅은 먼지
        void EmitPuff(Vector3 feet, float height)
        {
            var o = Random.insideUnitCircle * GritRange;
            var ep = new ParticleSystem.EmitParams
            {
                position = feet + new Vector3(o.x, height - 0.2f, o.y),
                velocity = Vector3.down * Random.Range(1.2f, 2.6f),
                startSize = Random.Range(0.7f, 1.5f),
                startLifetime = Random.Range(0.8f, 1.3f),
                startColor = Color.Lerp(DustA, DustB, Random.value),
                rotation = Random.Range(0f, 360f)
            };
            dust.Emit(ep, 1);
        }

        // 머리 위 천장까지 높이 (발 기준). 천장 충돌은 붕괴 중에도 제자리라 그대로 잰다
        static float CeilingHeight(Vector3 feet)
        {
            var from = feet + Vector3.up * 2.2f; // 캐릭터 머리 위에서 시작
            return Physics.Raycast(from, Vector3.up, out var hit, MaxCeiling, ~0, QueryTriggerInteraction.Ignore)
                ? 2.2f + hit.distance : DefaultCeiling;
        }

        static PlayerController Viewer()
        {
            var role = SwitchStates.LocalRole;
            PlayerController first = null;
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal) continue;
                if (first == null) first = p;
                if (p.Role == role) return p;
            }
            return first;
        }

        // ---------- 흔들림 ----------
        static void Shake(CinemachineImpulseSource source, Vector3 velocity)
        {
            var cam = Camera.main;
            if (cam == null) return;
            var brain = cam.GetComponent<CinemachineBrain>();
            if (brain != null && brain.ActiveVirtualCamera is CinemachineCamera vcam && vcam.GetComponent<CinemachineImpulseListener>() == null)
                vcam.gameObject.AddComponent<CinemachineImpulseListener>();
            source.GenerateImpulseAt(cam.transform.position, velocity);
        }

        CinemachineImpulseSource MakeImpulse(string childName, CinemachineImpulseDefinition.ImpulseShapes shape, float time)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(root.transform, false);
            var src = go.AddComponent<CinemachineImpulseSource>();
            // 코드로 붙이면 Legacy(신호 없음)로 시작 → 직접 맞춘다
            var def = src.ImpulseDefinition;
            def.ImpulseType = CinemachineImpulseDefinition.ImpulseTypes.Uniform;
            def.ImpulseShape = shape;
            def.ImpulseDuration = time;
            return src;
        }

        // ---------- 만들기 (처음 무너질 때 한 번) ----------
        void Build()
        {
            if (root != null) return;
            root = new GameObject("DoorMazeCollapse (fx)");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, gameObject.scene);
            tremor = MakeImpulse("Tremor", CinemachineImpulseDefinition.ImpulseShapes.Bump, TremorTime);
            impact = MakeImpulse("Impact", CinemachineImpulseDefinition.ImpulseShapes.Explosion, ImpactTime);

            softTex = MakeSoftTex();
            gritMat = MakeMat("MazeGrit (runtime)", chipTex = MakeChipTex());
            dustMat = MakeMat("MazeDust (runtime)", softTex);

            grit = MakePs("Grit", gritMat, 600, 1f, AnimationCurve.Constant(0f, 1f, 1f), false, 0.02f);
            dust = MakePs("Dust", dustMat, 200, 0f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 1.5f), true, 0.7f);
        }

        ParticleSystem MakePs(string childName, Material mat, int max, float gravity, AnimationCurve size, bool fade, float maxScreen)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(root.transform, false);
            var p = go.AddComponent<ParticleSystem>();
            p.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = p.main;
            main.playOnAwake = false; main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f; main.maxParticles = max; main.gravityModifier = gravity;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            var em = p.emission; em.enabled = false;
            var sh = p.shape; sh.enabled = false;
            var sz = p.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, size);
            if (fade)
            {
                var col = p.colorOverLifetime; col.enabled = true;
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                          new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.7f, 0.5f), new GradientAlphaKey(0f, 1f) });
                col.color = g;
            }
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.sharedMaterial = mat;
            r.maxParticleSize = maxScreen; // 카메라 바로 앞 입자가 화면에 크게 보이지 않게
            p.Play();
            return p;
        }

        static Material MakeMat(string matName, Texture2D tex)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")) { name = matName };
            m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            m.SetTexture("_BaseMap", tex);
            return m;
        }

        // 모난 돌 조각 모양 (그냥 네모로 보이지 않게)
        static Texture2D MakeChipTex()
        {
            const int n = 32;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "MazeChip (runtime)" };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float ang = Mathf.Atan2(dy, dx);
                    float edge = 0.68f + 0.14f * Mathf.Sin(ang * 3f + 0.7f) + 0.08f * Mathf.Sin(ang * 5f + 2f);
                    float a = Mathf.Clamp01((edge - Mathf.Sqrt(dx * dx + dy * dy)) * 8f);
                    float shade = Mathf.Lerp(0.65f, 1f, Mathf.Clamp01(0.5f + dy * 0.6f - dx * 0.2f));
                    t.SetPixel(x, y, new Color(shade, shade, shade, a));
                }
            t.Apply();
            return t;
        }

        static Texture2D MakeSoftTex()
        {
            const int n = 64;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "MazeDust (runtime)" };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    float noise = Mathf.Lerp(0.6f, 1f, Mathf.PerlinNoise(x * 0.11f + 3f, y * 0.11f + 7f));
                    t.SetPixel(x, y, new Color(1f, 1f, 1f, a * a * (3f - 2f * a) * noise));
                }
            t.Apply();
            return t;
        }
    }
}
