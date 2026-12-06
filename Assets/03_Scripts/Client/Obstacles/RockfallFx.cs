using System.Collections;
using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// 낙석(RockfallZone) 돌산 절벽 부스러기 연출 (연출 세션, 2026-12-05). 각 PC 로컬, timeScale 무관, 판정 없음(장식).
    /// RockfallZone.SlotPhaseChanged(동기화된 단계 변화)에 맞춰 각자 재생한다. 실행 중 RockfallZone에 자동으로 붙는다.
    ///  - Telegraph 시작: 윗 지점 좌우 절벽 앞면(플레이어 쪽에서 보이는 면)에서 자갈 몇 개가 먼저 후두둑 (예고)
    ///  - Falling 시작: 큰 돌과 함께 자갈 + 흙먼지가 절벽 면을 타고 쏟아짐 (돌 낙하 시간 동안 길을 따라 먼지)
    ///  - Falling → Moving: 윗 지점 착지 자갈 튐 + 먼지 고리
    /// 자갈(0.3~0.9m)은 바닥·절벽에 튀고(충돌) 3~4초 뒤 작아지며 사라진다. 최대 개수 제한으로 쌓이지 않음.
    /// 플레이어 카메라는 산에서 약 50m 떨어져 있으므로 크기·먼지 진하기는 그 거리 기준.
    /// </summary>
    [DisallowMultipleComponent]
    public class RockfallFx : MonoBehaviour
    {
        // 스테이지 내용은 Addressables로 늦게 생기므로 1초마다 찾아 붙인다
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() => FxAutoAttach.Register<RockfallZone, RockfallFx>();

        static readonly Color PebbleA = new Color(0.42f, 0.38f, 0.33f);
        static readonly Color PebbleB = new Color(0.58f, 0.52f, 0.44f);
        static readonly Color DustColor = new Color(0.66f, 0.6f, 0.52f, 0.85f);

        RockfallZone zone;
        static ParticleSystem pebbles, dust;

        void Start()
        {
            zone = GetComponent<RockfallZone>();
            if (zone != null) zone.SlotPhaseChanged += OnPhase;
        }

        void OnDestroy()
        {
            if (zone != null) zone.SlotPhaseChanged -= OnPhase;
        }

        void OnPhase(int slot, RockPhase now, RockPhase before)
        {
            if (!isActiveAndEnabled) return;
            switch (now)
            {
                case RockPhase.Telegraph:
                    StartCoroutine(Trickle());
                    break;
                case RockPhase.Falling:
                    StartCoroutine(Cascade());
                    break;
                case RockPhase.Moving:
                    if (before == RockPhase.Falling) Impact();
                    break;
            }
        }

        // 산 → 윗 지점 방향(수평)과 절벽 옆 방향
        Vector3 Out
        {
            get
            {
                var d = zone.ImpactPosition - zone.SourcePosition; d.y = 0f;
                return d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.right;
            }
        }
        Vector3 Side => Vector3.Cross(Vector3.up, Out);

        // 플레이어 쪽에서 보이는 절벽 앞면 위 점 (2026-12-05 수정: 예전엔 산 자리 뒤 바위 안쪽이라 가려졌음)
        // 윗 지점 좌우(Side)·위쪽 목표점을 잡고, 플레이어 쪽(+Out)에서 산 쪽으로 쏴서 바위 표면을 찾는다.
        Vector3 FacePoint(float upMin, float upMax, float side)
        {
            var target = zone.ImpactPosition + Vector3.up * Random.Range(upMin, upMax) + Side * Random.Range(-side, side);
            var from = target + Out * 25f;
            if (Physics.Raycast(from, -Out, out var hit, 40f, ~(1 << 2), QueryTriggerInteraction.Ignore))
                return hit.point + hit.normal * 0.6f;
            return target + Out * 0.5f;
        }

        // 절벽 면을 타고 흘러내리는 먼지 줄기 (위 → 아래로 차례로)
        IEnumerator DustStream(Vector3 top, float drop, float time, float size)
        {
            const int steps = 7;
            for (int k = 0; k < steps; k++)
            {
                var p = top + Vector3.down * (drop * k / (steps - 1)) + Out * (0.3f * k);
                EmitDust(p, Out * 0.6f + Vector3.down * 0.8f, Random.Range(size * 0.7f, size), 2.2f);
                yield return new WaitForSeconds(time / steps);
            }
        }

        // ---------- 예고: 자갈 몇 개가 먼저 ----------
        IEnumerator Trickle()
        {
            float span = Mathf.Clamp(zone.TelegraphSeconds * 0.8f, 0.4f, 2f);
            int n = Random.Range(4, 7);
            for (int i = 0; i < n; i++)
            {
                var p = FacePoint(6f, 14f, 6f);
                EmitPebble(p, Out * Random.Range(0.8f, 2f) + Vector3.up * Random.Range(0f, 1f), Random.Range(0.25f, 0.5f));
                EmitDust(p, Out * 0.5f + Vector3.down * 0.5f, Random.Range(1.5f, 2.5f), 1.8f);
                yield return new WaitForSeconds(span / n * Random.Range(0.5f, 1.5f));
            }
        }

        // ---------- 낙하: 절벽 면을 타고 쏟아짐 ----------
        IEnumerator Cascade()
        {
            // 떨어져 나오는 순간 와르르: 윗 지점 좌우 절벽 높은 곳에서
            for (int i = 0; i < 12; i++)
                EmitPebble(FacePoint(5f, 15f, 8f), Out * Random.Range(1f, 3f) + Vector3.up * Random.Range(0f, 1.5f) + Side * Random.Range(-1f, 1f),
                           Random.Range(0.35f, 0.9f));
            for (int i = 0; i < 3; i++)
                StartCoroutine(DustStream(FacePoint(8f, 14f, 7f), Random.Range(7f, 11f), Random.Range(0.9f, 1.4f), Random.Range(3f, 4f)));

            // 돌이 내려가는 동안 길을 따라 먼지 + 자갈 흘림
            float t = 0f, fall = Mathf.Max(0.2f, zone.FallSeconds), next = 0f;
            while (t < fall)
            {
                t += Time.deltaTime;
                if (t >= next)
                {
                    next += 0.08f;
                    var p = Vector3.Lerp(zone.SourcePosition, zone.ImpactPosition, t / fall) + Side * Random.Range(-1.5f, 1.5f);
                    EmitDust(p, Vector3.up * 0.3f + Random.insideUnitSphere * 0.4f, Random.Range(2f, 3f), 2f);
                    if (Random.value < 0.4f) EmitPebble(p, Out * Random.Range(0.5f, 2.5f) + Random.insideUnitSphere, Random.Range(0.3f, 0.6f));
                }
                yield return null;
            }

            // 뒤따라 늦게 떨어지는 자갈 몇 개
            for (int i = 0; i < 6; i++)
            {
                yield return new WaitForSeconds(Random.Range(0.1f, 0.3f));
                EmitPebble(FacePoint(4f, 14f, 8f), Out * Random.Range(0.5f, 2f), Random.Range(0.3f, 0.6f));
            }
        }

        // ---------- 착지: 윗 지점에서 튐 ----------
        void Impact()
        {
            var at = zone.ImpactPosition + Vector3.up * 0.5f;
            for (int i = 0; i < 10; i++)
            {
                var r = Random.insideUnitCircle.normalized;
                var v = new Vector3(r.x, 0f, r.y) * Random.Range(2f, 5f) + Vector3.up * Random.Range(3f, 6f) + Out * 1.5f;
                EmitPebble(at, v, Random.Range(0.3f, 0.7f));
            }
            for (int i = 0; i < 12; i++)
            {
                float a = i / 12f * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                EmitDust(at + dir * 0.8f, dir * Random.Range(2.5f, 3.5f) + Vector3.up * 0.6f, Random.Range(2.5f, 3.5f), 1.8f);
            }
        }

        // ---------- 입자 ----------
        static void EmitPebble(Vector3 at, Vector3 vel, float size)
        {
            if (pebbles == null) pebbles = MakePebbles();
            var ep = new ParticleSystem.EmitParams
            {
                position = at,
                velocity = vel,
                startSize = size,
                startLifetime = Random.Range(3f, 4f),
                startColor = Color.Lerp(PebbleA, PebbleB, Random.value),
                rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f)),
                angularVelocity3D = Random.insideUnitSphere * 400f,
                applyShapeToPosition = false,
            };
            pebbles.Emit(ep, 1);
        }

        static void EmitDust(Vector3 at, Vector3 vel, float size, float life)
        {
            if (dust == null) dust = MakeDust();
            var ep = new ParticleSystem.EmitParams
            {
                position = at,
                velocity = vel,
                startSize = size,
                startLifetime = Random.Range(life * 0.7f, life),
                startColor = DustColor,
                rotation = Random.Range(0f, 360f),
                applyShapeToPosition = false,
            };
            dust.Emit(ep, 1);
        }

        static ParticleSystem MakePebbles()
        {
            var go = new GameObject("RockfallFx Pebbles");
            DontDestroyOnLoad(go);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.startRotation3D = true;
            main.maxParticles = 100;
            main.gravityModifier = 1f;
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var size = ps.sizeOverLifetime; size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.75f, 1f), new Keyframe(1f, 0f)));
            var rot = ps.rotationOverLifetime; rot.enabled = false;
            // 절벽·경사로에 튀기 (판정 아님, 모양만)
            var col = ps.collision; col.enabled = true;
            col.type = ParticleSystemCollisionType.World;
            col.mode = ParticleSystemCollisionMode.Collision3D;
            col.quality = ParticleSystemCollisionQuality.Medium;
            col.bounce = 0.35f;
            col.dampen = 0.45f;
            col.lifetimeLoss = 0f;
            col.radiusScale = 0.5f;
            col.collidesWith = ~0 & ~(1 << 2); // Ignore Raycast 제외
            col.enableDynamicColliders = false;
            col.sendCollisionMessages = false;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Mesh;
            rend.mesh = PebbleMesh();
            rend.alignment = ParticleSystemRenderSpace.World;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.sharedMaterial = PebbleMat();
            ps.Play();
            return ps;
        }

        static ParticleSystem MakeDust()
        {
            var go = new GameObject("RockfallFx Dust");
            DontDestroyOnLoad(go);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.maxParticles = 160;
            main.gravityModifier = -0.03f; // 살짝 떠오름
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var lim = ps.limitVelocityOverLifetime; lim.enabled = true; lim.limit = 0.5f; lim.dampen = 0.12f;
            var size = ps.sizeOverLifetime; size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(0.3f, 1f), new Keyframe(1f, 1.4f)));
            var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
            var c = ps.colorOverLifetime; c.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0f, 1f) });
            c.color = g;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.sharedMaterial = DustMat();
            ps.Play();
            return ps;
        }

        // 자갈 모양: 기본 큐브 꼭짓점을 제각각 찌그러뜨린 작은 돌
        static Mesh pebbleMesh;
        static Mesh PebbleMesh()
        {
            if (pebbleMesh != null) return pebbleMesh;
            var src = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            pebbleMesh = Instantiate(src);
            pebbleMesh.name = "RockfallFx Pebble";
            var v = pebbleMesh.vertices;
            var rng = new System.Random(7);
            // 같은 꼭짓점(위치 같은 정점)은 같은 만큼 움직여야 틈이 안 생긴다
            var map = new System.Collections.Generic.Dictionary<Vector3, Vector3>();
            for (int i = 0; i < v.Length; i++)
            {
                if (!map.TryGetValue(v[i], out var nv))
                {
                    nv = Vector3.Scale(v[i], new Vector3(0.7f + (float)rng.NextDouble() * 0.5f, 0.55f + (float)rng.NextDouble() * 0.4f, 0.7f + (float)rng.NextDouble() * 0.5f));
                    map[v[i]] = nv;
                }
                v[i] = nv;
            }
            pebbleMesh.vertices = v;
            pebbleMesh.RecalculateNormals();
            pebbleMesh.RecalculateBounds();
            return pebbleMesh;
        }

        static Material pebbleMat, dustMat;
        static Material PebbleMat()
        {
            if (pebbleMat != null) return pebbleMat;
            // 빛 받는 입자 셰이더(없으면 기본)
            var sh = Shader.Find("Universal Render Pipeline/Particles/Simple Lit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            pebbleMat = new Material(sh) { name = "M_RockfallFx Pebble (runtime)" };
            if (pebbleMat.HasProperty("_BaseColor")) pebbleMat.SetColor("_BaseColor", Color.white);
            return pebbleMat;
        }

        static Material DustMat()
        {
            if (dustMat != null) return dustMat;
            dustMat = new Material(Shader.Find("Sprites/Default")) { name = "M_RockfallFx Dust (runtime)" };
            dustMat.mainTexture = SoftDot();
            return dustMat;
        }

        // 가장자리가 부드러운 둥근 먼지 (텍스처 없이)
        static Texture2D SoftDot()
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "RockfallFx SoftDot", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * (3f - 2f * a);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            pebbles = null; dust = null;
        }
    }
}
