using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    // Stage2 Z8 둘레 선돌 (사용자 결정 2026-12-09): 처음엔 모두 꺼져 있다가, 클리어되면 차례로 켜지며 가운데 마법의 돌로 빛줄기를 잇는다.
    // 시간은 MagicStoneFinale이 Evaluate(지난 시간)으로 넘겨 준다 — 각 PC가 자기 화면에서 같은 순서로 재생한다(네트워크 상태 없음).
    // 끄고 켜는 방법은 GimmickFxDirector의 체크포인트 선돌과 같다: 자식 Light 오브젝트 끄기 + 돌 전용 재질 복사본의 _EmissiveColor 0 ↔ 원래 값
    // (PC 렌더 설정은 GPU Resident Drawer 때문에 MaterialPropertyBlock이 안 먹을 수 있어 복사본을 쓴다).
    public class SanctumStones : MonoBehaviour
    {
        [Tooltip("선돌 (켜지는 순서대로)")]
        [SerializeField] Transform[] stones;
        [Tooltip("빛줄기가 닿는 곳 (마법의 돌)")]
        [SerializeField] Transform target;
        [Tooltip("다음 선돌이 켜지기까지 (초)")]
        [SerializeField] float stepSeconds = 0.5f;
        [Tooltip("선돌 하나가 다 밝아지고 빛줄기가 닿기까지 (초)")]
        [SerializeField] float igniteSeconds = 0.6f;
        [Header("빛줄기 겉모습 (2026-12-10 팀 피드백: 빛 연출 퀄리티)")]
        [Tooltip("빛줄기 재질 (VAROGO/Beam, M_SanctumBeam). 비면 단색 선")]
        [SerializeField] Material beamMaterial;
        [Tooltip("섬광·불꽃 재질 (VAROGO/Beam, _Radial 1, M_SanctumFlare). 비면 섬광 없음")]
        [SerializeField] Material flareMaterial;
        [Tooltip("가운데 심 굵기 (m) — 하얗고 가는 줄")]
        [SerializeField] float coreWidth = 0.06f;
        [Tooltip("둘레 빛 굵기 (m) — 색이 있고 넓게 번지는 줄")]
        [SerializeField] float glowWidth = 0.38f;
        [Tooltip("둘레 빛 색 (심은 흰색에 가깝게)")]
        [SerializeField] Color beamColor = new Color(0.45f, 0.85f, 1f, 1f);
        [Tooltip("빛줄기가 살짝 일렁이는 폭 (m, 양 끝은 고정)")]
        [SerializeField] float wobble = 0.09f;
        [Tooltip("선돌 쪽 발사 섬광 크기 (m)")]
        [SerializeField] float muzzleSize = 1.5f;
        [Tooltip("마법의 돌 쪽 충돌 섬광 크기 (m, 닿은 빛줄기가 많을수록 커짐)")]
        [SerializeField] float impactSize = 2.6f;
        [Tooltip("충돌 섬광을 화면 쪽으로 당기는 거리 (m, 마법의 돌에 가려지지 않게)")]
        [SerializeField] float impactLift = 2.2f; // 마법의 돌 폭 약 2.8m: 겉면 깊이를 써서 그보다 앞에 둬야 보인다
        [Tooltip("마법의 돌 쪽 불빛 세기 (빛줄기가 다 닿았을 때)")]
        [SerializeField] float impactLight = 10f;
        [Tooltip("빛줄기 끝을 마법의 돌 가운데에서 이만큼 앞에서 멈춘다 (m). 0 = 가운데까지 → 끝이 항상 돌 속에 묻힌다 (2026-12-10 온라인 검수: 1.6이면 돌이 돌아 얇은 면일 때 끝이 떠 보였음)")]
        [SerializeField] float endGap = 0f;
        [Tooltip("선돌마다 발사 높이를 조금씩 다르게 (m, 빛줄기가 한 판으로 겹쳐 보이지 않게)")]
        [SerializeField] float heightSpread = 0.15f;
        [Tooltip("마법의 돌 쪽 불꽃 수 (초당, 빛줄기 하나당)")]
        [SerializeField] float sparksPerBeam = 18f;

        static readonly int EmissiveId = Shader.PropertyToID("_EmissiveColor");
        const int Points = 16;
        static readonly Color CoreColor = new Color(0.9f, 1f, 1f, 1f);

        class Stone
        {
            public List<(Light l, float intensity)> lights = new();
            public List<(Material m, Color baseColor)> mats = new();
            public Vector3 beamFrom;
            public LineRenderer core, glow;
            public Transform muzzle;
            public float level = -1f;
        }

        readonly List<Stone> list = new();
        readonly Vector3[] pts = new Vector3[Points];
        Material fallbackMaterial;
        Mesh quadMesh;
        Transform impact;
        Light impactLamp;
        ParticleSystem sparks;

        // 마지막 선돌이 다 켜지는 시각
        public float Duration => stones == null || stones.Length == 0 ? 0f : (stones.Length - 1) * stepSeconds + igniteSeconds;

        void Awake()
        {
            if (stones == null) return;
            var lineMat = beamMaterial;
            if (lineMat == null) lineMat = fallbackMaterial = new Material(Shader.Find("Sprites/Default")) { name = "M_SanctumBeam (runtime)" };
            if (flareMaterial != null) quadMesh = MakeQuad();
            foreach (var t in stones)
            {
                var s = new Stone();
                list.Add(s);
                if (t == null) continue;
                foreach (var l in t.GetComponentsInChildren<Light>(true)) s.lights.Add((l, l.intensity));
                Bounds b = default; bool any = false;
                foreach (var r in t.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer || r is LineRenderer) continue;
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                    bool emissive = false;
                    foreach (var sm in r.sharedMaterials)
                        if (sm != null && sm.HasProperty(EmissiveId)) { emissive = true; break; }
                    if (!emissive) continue;
                    foreach (var m in r.materials) // 이 렌더러 전용 복사본
                        if (m != null && m.HasProperty(EmissiveId)) s.mats.Add((m, m.GetColor(EmissiveId)));
                }
                // 빛줄기는 문양 앞 불빛 자리에서 나간다. 불빛이 없으면 돌 꼭대기
                s.beamFrom = s.lights.Count > 0 ? s.lights[0].l.transform.position
                    : any ? new Vector3(b.center.x, b.max.y, b.center.z) : t.position;
                // 넓은 둘레 빛을 먼저, 가는 심을 나중에 (둘 다 가산이라 순서는 겉모습에 큰 차이 없음)
                s.glow = MakeLine(t, "Beam_Glow", lineMat);
                s.core = MakeLine(t, "Beam_Core", lineMat);
                if (quadMesh != null) { s.muzzle = MakeFlare(t, "Beam_Muzzle"); s.muzzle.position = s.beamFrom; }
            }
            if (quadMesh != null)
            {
                impact = MakeFlare(transform, "Beam_Impact");
                var lg = new GameObject("Beam_ImpactLight");
                lg.transform.SetParent(impact, false);
                impactLamp = lg.AddComponent<Light>();
                impactLamp.type = LightType.Point;
                impactLamp.color = beamColor;
                impactLamp.range = 7f;
                impactLamp.shadows = LightShadows.None;
                impactLamp.enabled = false;
                sparks = MakeSparks(transform);
            }
            Evaluate(-1f);
        }

        LineRenderer MakeLine(Transform parent, string name, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.sharedMaterial = mat;
            lr.textureMode = LineTextureMode.Stretch; // uv.x = 길이 0..1 (셰이더의 흐름·끝 밝기)
            lr.alignment = LineAlignment.View;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.numCapVertices = 4;
            // 끝 15%는 가늘어지며 사라진다 → 돌 겉면에서 잘린 뚜껑 모양이 보이지 않게
            lr.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.85f, 1f), new Keyframe(1f, 0f));
            lr.positionCount = Points;
            lr.enabled = false;
            return lr;
        }

        Transform MakeFlare(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = quadMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = flareMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            go.SetActive(false);
            return go.transform;
        }

        ParticleSystem MakeSparks(Transform parent)
        {
            var go = new GameObject("Beam_Sparks");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.16f);
            main.startColor = new ParticleSystem.MinMaxGradient(Color.white, beamColor);
            main.gravityModifier = 0.35f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 200;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.2f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) }); // 정점 알파 = 밝기 → 사라지며 어두워짐
            col.color = g;
            var em = ps.emission;
            em.rateOverTime = 0f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = flareMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        static Mesh MakeQuad()
        {
            var m = new Mesh { name = "SanctumFlareQuad" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f) };
            m.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            m.colors = new[] { Color.white, Color.white, Color.white, Color.white }; // 셰이더가 정점 색을 곱한다
            m.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            m.RecalculateBounds();
            return m;
        }

        void OnDestroy()
        {
            foreach (var s in list)
                foreach (var (m, _) in s.mats)
                    if (m != null) Destroy(m);
            if (fallbackMaterial != null) Destroy(fallbackMaterial);
            if (quadMesh != null) Destroy(quadMesh);
        }

        // t = 클리어 뒤 지난 시간(초). 0보다 작으면 모두 꺼짐
        public void Evaluate(float t)
        {
            var cam = Camera.main;
            float now = Time.time;
            float hit = 0f; // 마법의 돌에 닿은 빛줄기 (0 ~ 선돌 수)
            for (int i = 0; i < list.Count; i++)
            {
                var s = list[i];
                float k = t < 0f ? 0f : Mathf.Clamp01((t - i * stepSeconds) / Mathf.Max(0.01f, igniteSeconds));
                float level = k * k * (3f - 2f * k);
                if (!Mathf.Approximately(level, s.level))
                {
                    s.level = level;
                    bool on = level > 0f;
                    foreach (var (l, intensity) in s.lights)
                    {
                        if (l == null) continue;
                        if (l.gameObject.activeSelf != on) l.gameObject.SetActive(on);
                        l.intensity = intensity * level;
                    }
                    foreach (var (m, c) in s.mats)
                        if (m != null) m.SetColor(EmissiveId, c * level);
                }
                if (s.core == null) continue;
                bool show = level > 0f && target != null;
                if (s.core.enabled != show) { s.core.enabled = show; s.glow.enabled = show; }
                if (s.muzzle != null && s.muzzle.gameObject.activeSelf != show) s.muzzle.gameObject.SetActive(show);
                if (!show) continue;
                hit += Mathf.Clamp01((level - 0.9f) / 0.1f);

                // 돌에서 마법의 돌 쪽으로 뻗어 나간다 (돌이 떠오르면 끝점도 따라간다). 가운데만 살짝 일렁인다
                var from = s.beamFrom + Vector3.up * (((i % 3) - 1) * heightSpread);
                var toT = target.position - from;
                var stop = target.position - (toT.sqrMagnitude > 0.01f ? toT.normalized * Mathf.Min(endGap, toT.magnitude * 0.5f) : Vector3.zero);
                var end = Vector3.Lerp(from, stop, level);
                var dir = end - from;
                float len = dir.magnitude;
                var fwd = len > 0.001f ? dir / len : Vector3.forward;
                var side = Vector3.Cross(fwd, Vector3.up); if (side.sqrMagnitude < 0.001f) side = Vector3.right; side.Normalize();
                var up = Vector3.Cross(side, fwd);
                for (int j = 0; j < Points; j++)
                {
                    float f = j / (Points - 1f);
                    float env = Mathf.Sin(f * Mathf.PI) * wobble;
                    pts[j] = from + dir * f
                        + side * (Mathf.Sin(f * 9f + now * 7f + i) * env)
                        + up * (Mathf.Cos(f * 7f - now * 5f + i * 1.3f) * env);
                }
                s.core.SetPositions(pts);
                s.glow.SetPositions(pts);
                float breathe = 1f + 0.12f * Mathf.Sin(now * 5f + i);
                s.core.widthMultiplier = coreWidth * breathe;
                s.glow.widthMultiplier = glowWidth * breathe;
                var cc = CoreColor; cc.a = level;
                var gc = beamColor; gc.a = level;
                var gcEnd = beamColor; gcEnd.a = level * 0.8f;
                s.core.startColor = cc; s.core.endColor = cc;
                s.glow.startColor = gc; s.glow.endColor = gcEnd;
                if (s.muzzle != null)
                {
                    s.muzzle.position = from + fwd * 0.15f; // 선돌 겉면에 묻히지 않게 빛줄기 쪽으로
                    if (cam != null) s.muzzle.rotation = cam.transform.rotation;
                    s.muzzle.localScale = Vector3.one * (muzzleSize * level * (1f + 0.15f * Mathf.Sin(now * 9f + i * 2f)));
                }
            }

            if (impact == null) return;
            bool showImpact = hit > 0f && target != null;
            if (impact.gameObject.activeSelf != showImpact) impact.gameObject.SetActive(showImpact);
            if (impactLamp != null && impactLamp.enabled != showImpact) impactLamp.enabled = showImpact;
            float frac = list.Count > 0 ? hit / list.Count : 0f;
            if (sparks != null)
            {
                var em = sparks.emission; // 모듈은 매번 ParticleSystem에서 꺼낸다 (보관한 모듈은 쓰면 안 됨)
                em.rateOverTime = showImpact ? sparksPerBeam * hit : 0f;
                if (target != null) sparks.transform.position = target.position;
            }
            if (!showImpact) return;
            // 마법의 돌 속에 묻히지 않게 화면 쪽으로 조금 당긴다
            impact.position = cam != null ? target.position + (cam.transform.position - target.position).normalized * impactLift : target.position;
            if (cam != null) impact.rotation = cam.transform.rotation;
            impact.localScale = Vector3.one * (impactSize * (0.45f + 0.55f * frac) * (1f + 0.1f * Mathf.Sin(now * 11f)));
            if (impactLamp != null) impactLamp.intensity = impactLight * frac;
        }
    }
}
