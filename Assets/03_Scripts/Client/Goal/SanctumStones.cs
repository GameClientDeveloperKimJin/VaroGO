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
        [Tooltip("빛줄기 굵기 (m)")]
        [SerializeField] float beamWidth = 0.14f;
        [Tooltip("빛줄기 색")]
        [SerializeField] Color beamColor = new Color(0.35f, 0.9f, 1f, 0.85f);

        static readonly int EmissiveId = Shader.PropertyToID("_EmissiveColor");

        class Stone
        {
            public List<(Light l, float intensity)> lights = new();
            public List<(Material m, Color baseColor)> mats = new();
            public Vector3 beamFrom;
            public LineRenderer beam;
            public float level = -1f;
        }

        readonly List<Stone> list = new();
        Material beamMaterial;

        // 마지막 선돌이 다 켜지는 시각
        public float Duration => stones == null || stones.Length == 0 ? 0f : (stones.Length - 1) * stepSeconds + igniteSeconds;

        void Awake()
        {
            if (stones == null) return;
            beamMaterial = new Material(Shader.Find("Sprites/Default")) { name = "M_SanctumBeam (runtime)" };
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

                var go = new GameObject("Beam");
                go.transform.SetParent(t, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.sharedMaterial = beamMaterial;
                lr.widthMultiplier = beamWidth;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.numCapVertices = 4;
                lr.positionCount = 2;
                lr.enabled = false;
                s.beam = lr;
            }
            Evaluate(-1f);
        }

        void OnDestroy()
        {
            foreach (var s in list)
                foreach (var (m, _) in s.mats)
                    if (m != null) Destroy(m);
            if (beamMaterial != null) Destroy(beamMaterial);
        }

        // t = 클리어 뒤 지난 시간(초). 0보다 작으면 모두 꺼짐
        public void Evaluate(float t)
        {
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
                if (s.beam == null) continue;
                bool show = level > 0f && target != null;
                if (s.beam.enabled != show) s.beam.enabled = show;
                if (!show) continue;
                // 돌에서 마법의 돌 쪽으로 뻗어 나간다. 닿은 뒤에는 살짝 숨 쉬듯 굵기가 바뀐다 (돌이 떠오르면 끝점도 따라간다)
                s.beam.SetPosition(0, s.beamFrom);
                s.beam.SetPosition(1, Vector3.Lerp(s.beamFrom, target.position, level));
                var c0 = beamColor; c0.a *= level;
                var c1 = beamColor; c1.a *= level * 0.55f;
                s.beam.startColor = c0;
                s.beam.endColor = c1;
                s.beam.widthMultiplier = beamWidth * (1f + 0.15f * Mathf.Sin(Time.time * 5f + i));
            }
        }
    }
}
