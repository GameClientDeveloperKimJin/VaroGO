using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    // 가시 넝쿨이 살아 움직이는 연출 (보이기만 한다. 묶임 판정은 ThornHazard 그대로).
    // - 가시 몸체 표면에서 덩굴 몇 가닥이 자라 나와 계속 꿈틀거린다.
    // - 이 가시에 묶인 플레이어가 있으면 가까운 덩굴이 뻗어 나가 몸을 나선으로 감고, 풀리면 풀려서 제자리로 돌아간다.
    // - 몸체 모델도 숨 쉬듯 살짝 흔들린다 (보이는 복제본만 움직이고, 판정 콜라이더는 그대로).
    // 묶임 여부는 동기화된 PlayerController.IsBound를 보고 각 PC에서 똑같이 그린다 → 상대 화면에서도 감긴다. 네트워크 추가 없음.
    [RequireComponent(typeof(ThornHazard))]
    public class ThornVines : MonoBehaviour
    {
        [Header("덩굴 모양")]
        [Tooltip("몸체에서 자라 나오는 덩굴 가닥 수")]
        [SerializeField, Range(0, 24)] int vineCount = 10;
        [Tooltip("덩굴 길이 (최소, 최대 m). 오브젝트 크기(Scale)에 맞춰 같이 커진다")]
        [SerializeField] Vector2 lengthRange = new Vector2(1.2f, 2.2f);
        [Tooltip("덩굴 뿌리 쪽 굵기 (반지름 m). 끝으로 갈수록 가늘어진다")]
        [SerializeField, Min(0.005f)] float thickness = 0.11f;
        [Tooltip("덩굴에 돋은 가시 크기 (0 = 가시 없음)")]
        [SerializeField, Range(0f, 1f)] float thornAmount = 0.7f;
        [Tooltip("덩굴 재질. 비우면 몸체 모델 재질")]
        [SerializeField] Material vineMaterial;
        [Tooltip("덩굴 뿌리 자리 고르기 (바꾸면 다른 배치)")]
        [SerializeField] int seed = 7;
        [Tooltip("통로 안쪽(아치 가운데)을 향한 면에서는 덩굴을 내지 않는다 → 지나갈 길이 막혀 보이지 않게")]
        [SerializeField] bool keepPassageClear = true;

        [Header("꿈틀거림")]
        [Tooltip("꿈틀거리며 휘는 정도 (도)")]
        [SerializeField, Range(0f, 120f)] float writheAngle = 45f;
        [Tooltip("꿈틀거리는 빠르기")]
        [SerializeField, Min(0f)] float writheSpeed = 1.4f;
        [Tooltip("몸체가 흔들리는 각도 (도). 0이면 몸체는 가만히")]
        [SerializeField, Range(0f, 5f)] float bodySway = 0.8f;
        [Tooltip("몸체가 숨 쉬듯 부푸는 정도 (0.02 = 2%)")]
        [SerializeField, Range(0f, 0.1f)] float bodyBreath = 0.015f;
        [SerializeField, Min(0f)] float bodySpeed = 0.8f;

        [Header("감기")]
        [Tooltip("묶인 플레이어 하나를 감는 덩굴 수")]
        [SerializeField, Range(1, 6)] int wrapVines = 3;
        [Tooltip("이 거리(m) 안의 덩굴만 감으러 간다")]
        [SerializeField, Min(0.5f)] float reach = 3.5f;
        [Tooltip("뻗어 나가 감기까지 (초)")]
        [SerializeField, Min(0.05f)] float wrapTime = 0.4f;
        [Tooltip("풀려서 돌아가기까지 (초)")]
        [SerializeField, Min(0.05f)] float releaseTime = 0.35f;
        [Tooltip("몸을 몇 바퀴 감을지")]
        [SerializeField, Range(0.5f, 4f)] float wrapTurns = 2.2f;
        [Tooltip("감는 몸통 두께 (반지름 m). 캐릭터 몸에 붙어 보이게")]
        [SerializeField, Min(0.05f)] float bodyRadius = 0.27f;
        [Tooltip("감는 높이 (발바닥 기준 m, 아래·위)")]
        [SerializeField] Vector2 wrapHeight = new Vector2(0.25f, 1.25f);
        [Tooltip("감은 채로 조이는 정도")]
        [SerializeField, Range(0f, 0.3f)] float squeeze = 0.12f;
        [Tooltip("묶인 사람이 가시에서 이 거리(m) 안에 있으면 이 가시가 감은 것으로 본다")]
        [SerializeField, Min(0f)] float detectMargin = 0.5f;

        [Tooltip("카메라가 이보다 멀면 움직임을 멈춘다 (m, 성능)")]
        [SerializeField, Min(5f)] float animateDistance = 45f;

        const int Segments = 30;   // 덩굴 한 가닥 마디 수
        const int Sides = 6;       // 둘레 꼭짓점 수
        const float ArcPart = 0.3f; // 감을 때 덩굴 길이 중 뿌리 → 몸까지 가는 몫 (나머지는 나선)

        struct Vine
        {
            public Vector3 root, normal;     // 몸체 보이는 모델 기준 (같이 흔들린다)
            public float length, phase, phase2, curl, spin;
            public Vector3 tipPos;           // 고를 때 쓰는 끝 위치 (월드)
        }

        class Grab
        {
            public PlayerController pc;
            public readonly List<int> vines = new List<int>();
            public float g;       // 0 = 제자리, 1 = 다 감음
            public bool holding;
            public Vector3 feet;  // 감은 자리 (발 위치). 놓은 뒤에는 마지막 자리에서 풀린다 → 떠나는 사람을 따라 늘어나지 않게
            // 구출 진행 (2026-12-11 KJ): 파트너가 A/D를 누를 때마다 덩굴이 살짝 느슨해지며 움찔
            public int lastCount;
            public float loose;    // 누른 순간 1 → 빠르게 0 (움찔)
            public float progress; // 누른 횟수 / 필요 횟수 (0~1, 점점 헐거워짐)
        }

        ThornHazard hazard;
        Transform body;           // 흔들리는 보이는 몸체 (복제본)
        Transform vineRoot;
        Mesh mesh;
        MeshRenderer vineRenderer;
        Vine[] vines;
        readonly List<Grab> grabs = new List<Grab>();
        readonly Dictionary<int, Grab> vineOwner = new Dictionary<int, Grab>();
        Vector3[] verts, norms;
        readonly Vector3[] pts = new Vector3[Segments + 1];
        readonly Vector3[] idle = new Vector3[Segments + 1];
        float scale = 1f, time, excite, bodyPhase;
        bool built;

        void Awake()
        {
            hazard = GetComponent<ThornHazard>();
            scale = Mathf.Pow(Mathf.Abs(transform.lossyScale.x * transform.lossyScale.y * transform.lossyScale.z), 1f / 3f);
            var mf = GetComponentInChildren<MeshFilter>();
            var mr = mf != null ? mf.GetComponent<MeshRenderer>() : null;
            if (mf == null || mr == null || mf.sharedMesh == null) { enabled = false; return; }

            // 보이는 몸체를 복제해 그것만 흔든다 (원래 모델의 콜라이더는 움직이지 않음)
            var copy = new GameObject("BodyVisual");
            body = copy.transform;
            body.SetParent(mf.transform, false);
            copy.layer = mf.gameObject.layer;
            copy.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            var cr = copy.AddComponent<MeshRenderer>();
            cr.sharedMaterials = mr.sharedMaterials;
            cr.shadowCastingMode = mr.shadowCastingMode;
            cr.receiveShadows = mr.receiveShadows;
            mr.enabled = false;

            PickRoots(mf.sharedMesh, mf.transform);

            var go = new GameObject("Vines");
            go.layer = gameObject.layer;
            vineRoot = go.transform;
            vineRoot.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh = new Mesh { name = "ThornVines" };
            mesh.MarkDynamic();
            vineRenderer = go.AddComponent<MeshRenderer>();
            vineRenderer.sharedMaterial = vineMaterial != null ? vineMaterial : mr.sharedMaterial;
            BuildMesh();
        }

        // 몸체 표면 꼭짓점 중 바깥·위를 향한 곳에서 서로 멀리 떨어진 자리를 고른다
        void PickRoots(Mesh m, Transform model)
        {
            var mv = m.vertices; var mn = m.normals;
            // 같은 프리팹이라도 놓인 자리마다 배치가 달라지게
            Vector3 wp = transform.position;
            var rng = new System.Random(seed ^ (Mathf.RoundToInt(wp.x * 10f) * 73856093) ^ (Mathf.RoundToInt(wp.z * 10f) * 19349663));
            Vector3 c = m.bounds.center;
            if (keepPassageClear) FindPassage(mv, m.bounds);
            var cand = new List<int>();
            int tries = Mathf.Min(mv.Length, 1500);
            for (int k = 0; k < tries; k++)
            {
                int i = rng.Next(mv.Length);
                if (mn.Length <= i) continue;
                // 월드 방향으로 바꿔서 본다 (모델은 비균일 크기·회전)
                Vector3 n = model.TransformDirection(mn[i]).normalized;
                Vector3 p = model.TransformPoint(mv[i]);
                Vector3 off = p - model.TransformPoint(c); off.y = 0f;
                bool up = n.y > 0.45f;
                bool outward = off.sqrMagnitude > 1e-4f && Vector3.Dot(new Vector3(n.x, 0f, n.z), off.normalized) > 0.35f;
                if (n.y < -0.2f) continue;              // 아래(땅) 쪽 제외
                if (p.y - model.TransformPoint(m.bounds.min).y < 0.1f * scale) continue; // 땅에 붙은 곳 제외
                if (keepPassageClear && !up && !outward) continue;
                if (InPassage(mv[i], passageWidth * 0.3f)) continue; // 통로 안쪽 벽·바닥 근처
                cand.Add(i);
            }
            int count = Mathf.Min(vineCount, cand.Count);
            vines = new Vine[count];
            var chosen = new List<Vector3>();
            for (int v = 0; v < count; v++)
            {
                int best = -1; float bestD = -1f;
                for (int k = 0; k < cand.Count; k++)
                {
                    Vector3 p = model.TransformPoint(mv[cand[k]]);
                    float d = float.MaxValue;
                    foreach (var q in chosen) d = Mathf.Min(d, (p - q).sqrMagnitude);
                    if (chosen.Count == 0) d = (float)rng.NextDouble();
                    if (d > bestD) { bestD = d; best = cand[k]; }
                }
                chosen.Add(model.TransformPoint(mv[best]));
                vines[v] = new Vine
                {
                    // 몸체 복제본(=모델과 같은 기준)의 로컬 위치·방향으로 기억 → 몸체가 흔들리면 같이 움직인다
                    root = mv[best],
                    normal = mn[best],
                    length = Mathf.Lerp(lengthRange.x, lengthRange.y, (float)rng.NextDouble()) * scale,
                    phase = (float)rng.NextDouble() * 10f,
                    phase2 = (float)rng.NextDouble() * 10f,
                    curl = Mathf.Lerp(-60f, 60f, (float)rng.NextDouble()),
                    spin = rng.Next(2) == 0 ? 1f : -1f,
                };
            }
        }

        // 아치 통로 찾기 (모델 로컬 기준). 아래쪽 높이의 꼭짓점을 폭 방향으로 늘어놓고 가장 넓은 빈 틈 = 기둥 사이 통로.
        // 틈이 폭의 20% 미만이면 통로 없음 (덤불 등)
        bool hasPassage;
        int passageAxis;            // 0 = x, 2 = z (폭이 넓은 쪽)
        float passageMin, passageMax, passageTop, passageWidth;

        void FindPassage(Vector3[] mv, Bounds b)
        {
            hasPassage = false;
            passageAxis = b.size.x >= b.size.z ? 0 : 2;
            float lo = b.min.y + b.size.y * 0.05f, hi = b.min.y + b.size.y * 0.35f;
            var xs = new List<float>();
            foreach (var v in mv) if (v.y >= lo && v.y <= hi) xs.Add(v[passageAxis]);
            if (xs.Count < 2) return;
            xs.Sort();
            float bestGap = 0f, a = 0f, z = 0f;
            for (int i = 1; i < xs.Count; i++)
                if (xs[i] - xs[i - 1] > bestGap) { bestGap = xs[i] - xs[i - 1]; a = xs[i - 1]; z = xs[i]; }
            float width = b.size[passageAxis];
            if (bestGap < width * 0.2f) return;
            // 통로 천장 = 틈 가운데 위로 가장 낮은 꼭짓점
            float top = b.max.y, inA = Mathf.Lerp(a, z, 0.1f), inZ = Mathf.Lerp(a, z, 0.9f);
            foreach (var v in mv) if (v[passageAxis] > inA && v[passageAxis] < inZ && v.y > lo) top = Mathf.Min(top, v.y);
            hasPassage = true;
            passageMin = a; passageMax = z; passageTop = top; passageWidth = bestGap;
        }

        bool InPassage(Vector3 local, float margin) =>
            hasPassage && local.y < passageTop + margin &&
            local[passageAxis] > passageMin - margin && local[passageAxis] < passageMax + margin;

        // 덩굴 점이 통로 안에 들어가면 가장 가까운 면(양쪽 기둥 벽 또는 천장)으로 밀어낸다 (통로가 비어 보이게)
        Vector3 KeepOutOfPassage(Vector3 world)
        {
            if (!hasPassage) return world;
            Vector3 l = body.InverseTransformPoint(world);
            // 덩굴 굵기 + 가시 길이만큼 더 밀어서 겉면도 통로에 안 걸치게
            float axisScale = Mathf.Max(0.001f, Mathf.Abs(body.lossyScale[passageAxis]));
            float margin = thickness * scale * (1f + 2.2f * thornAmount) / axisScale;
            if (!InPassage(l, margin)) return world;
            float k = l[passageAxis];
            float toMin = (k - (passageMin - margin)) * axisScale;
            float toMax = (passageMax + margin - k) * axisScale;
            float toTop = (passageTop + margin - l.y) * Mathf.Abs(body.lossyScale.y);
            if (toTop < toMin && toTop < toMax) l.y = passageTop + margin;
            else l[passageAxis] = toMin < toMax ? passageMin - margin : passageMax + margin;
            return body.TransformPoint(l);
        }

        void BuildMesh()
        {
            int n = vines.Length;
            int ring = Segments + 1;
            verts = new Vector3[n * ring * Sides];
            norms = new Vector3[verts.Length];
            var uv = new Vector2[verts.Length];
            var tris = new int[n * Segments * Sides * 6];
            int t = 0;
            for (int v = 0; v < n; v++)
            {
                int b = v * ring * Sides;
                for (int i = 0; i < ring; i++)
                    for (int j = 0; j < Sides; j++)
                        uv[b + i * Sides + j] = new Vector2((float)j / Sides, (float)i / Segments);
                for (int i = 0; i < Segments; i++)
                    for (int j = 0; j < Sides; j++)
                    {
                        int a0 = b + i * Sides + j, a1 = b + i * Sides + (j + 1) % Sides;
                        int b0 = a0 + Sides, b1 = a1 + Sides;
                        // 겉면이 앞면이 되는 순서 (반대로 두면 관 안쪽만 보여 덩굴이 찢어진 것처럼 깨져 보인다)
                        tris[t++] = a0; tris[t++] = a1; tris[t++] = b0;
                        tris[t++] = a1; tris[t++] = b1; tris[t++] = b0;
                    }
            }
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uv;
            mesh.triangles = tris;
        }

        void LateUpdate()
        {
            if (vines == null) return;
            float dt = Time.deltaTime;
            UpdateGrabs(dt);

            var cam = Camera.main;
            bool near = cam == null || (cam.transform.position - transform.position).sqrMagnitude < animateDistance * animateDistance;
            if (built && grabs.Count == 0 && (!near || !vineRenderer.isVisible)) return;

            excite = Mathf.MoveTowards(excite, 0f, dt * 1.2f);
            time += dt * writheSpeed * (1f + excite * 2.5f);
            bodyPhase += dt * bodySpeed * (1f + excite * 3f);

            // 몸체: 숨 쉬듯 살짝 부풀고 흔들린다 (감을 때는 더 크게 움찔)
            float sway = bodySway * (1f + excite * 2f);
            body.localRotation = Quaternion.Euler(Mathf.Sin(bodyPhase * 1.3f) * sway, 0f, Mathf.Sin(bodyPhase) * sway);
            float br = 1f + bodyBreath * (Mathf.Sin(bodyPhase * 2f) * (1f + excite * 2f));
            body.localScale = new Vector3(2f - br, br, 2f - br);

            for (int v = 0; v < vines.Length; v++) Pose(v);
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.RecalculateBounds();
            built = true;
        }

        // 이 가시에 묶인 사람을 찾아 덩굴을 배정하고, 감기 진행도를 움직인다
        void UpdateGrabs(float dt)
        {
            foreach (var pc in PlayerController.All)
            {
                if (pc == null) continue;
                bool held = pc.IsBound && hazard.IsNear(pc, detectMargin);
                var g = grabs.Find(x => x.pc == pc);
                if (held && (g == null || !g.holding))
                {
                    if (g == null) { g = new Grab { pc = pc }; grabs.Add(g); AssignVines(g); }
                    g.holding = true;
                    g.lastCount = pc.RescueProgressCount;
                    g.loose = 0f; g.progress = 0f;
                    excite = 1f;
                }
                // held가 아니면 아래에서 놓아야 한다 (held를 안 보면 구출 뒤에도 덩굴이 계속 따라가며 늘어난다, 2026-12-13)
                if (held && g != null && g.holding)
                {
                    g.feet = pc.transform.position;
                    int count = pc.RescueProgressCount;
                    if (count > g.lastCount)
                    {
                        g.loose = 1f;
                        excite = Mathf.Max(excite, 0.7f);
                    }
                    g.lastCount = count;
                    g.progress = Mathf.Clamp01((float)count / Mathf.Max(1, pc.RescuePressesNeeded));
                }
                else if (g != null && g.holding)
                {
                    g.holding = false;
                    excite = Mathf.Max(excite, 0.6f);
                }
            }
            for (int k = grabs.Count - 1; k >= 0; k--)
            {
                var g = grabs[k];
                if (g.pc == null) g.holding = false;
                g.loose = Mathf.MoveTowards(g.loose, 0f, dt * 3.5f);
                g.g = Mathf.MoveTowards(g.g, g.holding ? 1f : 0f, dt / (g.holding ? wrapTime : releaseTime));
                if (!g.holding && g.g <= 0f)
                {
                    foreach (int v in g.vines) vineOwner.Remove(v);
                    grabs.RemoveAt(k);
                }
            }
        }

        void AssignVines(Grab g)
        {
            Vector3 chest = g.pc.transform.position + Vector3.up * wrapHeight.y;
            var order = new List<int>();
            for (int v = 0; v < vines.Length; v++)
                if (!vineOwner.ContainsKey(v)) order.Add(v);
            order.Sort((a, b) => (RootWorld(a) - chest).sqrMagnitude.CompareTo((RootWorld(b) - chest).sqrMagnitude));
            foreach (int v in order)
            {
                if (g.vines.Count >= wrapVines) break;
                if ((RootWorld(v) - chest).sqrMagnitude > reach * reach * scale * scale && g.vines.Count > 0) break;
                g.vines.Add(v);
                vineOwner[v] = g;
            }
        }

        Vector3 RootWorld(int v) => body.TransformPoint(vines[v].root);

        void Pose(int v)
        {
            var vine = vines[v];
            Vector3 root = body.TransformPoint(vine.root);
            Vector3 n = body.TransformDirection(vine.normal).normalized;
            Vector3 dir0 = (n + Vector3.up * 0.5f).normalized;
            Vector3 a1 = Vector3.Cross(dir0, Mathf.Abs(dir0.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 a2 = Vector3.Cross(dir0, a1);

            // 꿈틀거리는 평소 모양: 마디마다 조금씩 꺾여 끝으로 갈수록 크게 휜다
            float amp = writheAngle * (1f + excite * 1.5f);
            float seg = vine.length / Segments;
            Vector3 p = root, d = dir0;
            idle[0] = root;
            for (int i = 1; i <= Segments; i++)
            {
                float s = (float)i / Segments;
                float w1 = amp * 2.2f / Segments * Mathf.Sin(time + vine.phase + s * 3.2f) + vine.curl / Segments;
                float w2 = amp * 1.4f / Segments * Mathf.Sin(time * 1.37f + vine.phase2 + s * 4.1f);
                d = Quaternion.AngleAxis(w1, a1) * Quaternion.AngleAxis(w2, a2) * d;
                p += d * seg;
                // 밀어낸 자리에서 이어서 자란다. 따로 계산하면 이웃 마디가 좌우 벽으로 갈라져 통로를 가로지르는 곧은 띠가 생긴다
                if (keepPassageClear) p = KeepOutOfPassage(p);
                idle[i] = p;
            }

            vineOwner.TryGetValue(v, out var grab);
            float gk = grab != null ? grab.g : 0f;
            // 구출이 진행될수록 끝이 조금씩 풀리고, 누를 때마다 순간 더 풀렸다 다시 조인다
            if (grab != null && grab.holding) gk = Mathf.Max(0f, gk - grab.progress * 0.16f - grab.loose * 0.14f);
            if (gk > 0f && grab.pc != null)
            {
                int slot = grab.vines.IndexOf(v);
                for (int i = 0; i <= Segments; i++)
                {
                    float s = (float)i / Segments;
                    // 뿌리 쪽이 먼저, 끝이 나중에 따라와 감긴다 (풀릴 때는 끝부터 풀림)
                    float w = Mathf.Clamp01(gk * 2f - s);
                    w = w * w * (3f - 2f * w);
                    pts[i] = w > 0f ? Vector3.Lerp(idle[i], WrapPoint(grab, slot, vine, root, dir0, s), w) : idle[i];
                }
            }
            else System.Array.Copy(idle, pts, pts.Length);

            WriteTube(v, gk);
        }

        // 감을 때 길: 뿌리 → (휘며) 몸 옆 → 몸통을 나선으로 감아 올라간다
        Vector3 WrapPoint(Grab grab, int slot, Vine vine, Vector3 root, Vector3 dir0, float s)
        {
            Vector3 feet = grab.feet;
            int count = Mathf.Max(1, grab.vines.Count);
            float k = count > 1 ? (float)slot / (count - 1) : 0.5f;
            // 가닥마다 감는 높이를 나눠 맡는다 (아래·가운데·위)
            float span = wrapHeight.y - wrapHeight.x; // 캐릭터 기준이라 오브젝트 크기와 무관
            float lo = wrapHeight.x + span * k * 0.45f;
            float hi = lo + span * 0.55f;
            float r = (bodyRadius + thickness * scale * 0.8f) * (1f - squeeze * (0.5f + 0.5f * Mathf.Sin(Time.time * 5f + slot)));
            r *= 1f + grab.progress * 0.3f + grab.loose * 0.45f; // 헐거워짐 (구출 진행)

            Vector3 toRoot = root - feet; toRoot.y = 0f;
            float a0 = Mathf.Atan2(toRoot.z, toRoot.x);
            float spin = vine.spin;
            Vector3 Helix(float t)
            {
                float ang = a0 + spin * t * wrapTurns * Mathf.PI * 2f;
                return feet + new Vector3(Mathf.Cos(ang) * r, Mathf.Lerp(lo, hi, t), Mathf.Sin(ang) * r);
            }
            if (s >= ArcPart) return Helix((s - ArcPart) / (1f - ArcPart));
            // 뿌리 → 나선 시작점까지 곡선 (뿌리 방향으로 나갔다가 몸에 닿는다)
            float u = s / ArcPart;
            Vector3 e = Helix(0f);
            Vector3 eOut = e + (new Vector3(e.x - feet.x, 0f, e.z - feet.z).normalized * 0.4f + Vector3.up * 0.2f) * scale;
            Vector3 c1 = root + dir0 * 0.5f * scale;
            float iu = 1f - u;
            return iu * iu * iu * root + 3f * iu * iu * u * c1 + 3f * iu * u * u * eOut + u * u * u * e;
        }

        // 마디 점(pts)을 따라 관 모양을 만든다. 끝으로 갈수록 가늘고, 군데군데 가시가 돋는다
        void WriteTube(int v, float wrap)
        {
            int b = v * (Segments + 1) * Sides;
            Vector3 normal = Vector3.zero;
            float r0 = thickness * scale;
            for (int i = 0; i <= Segments; i++)
            {
                Vector3 tan = i < Segments ? pts[i + 1] - pts[i] : pts[i] - pts[i - 1];
                if (tan.sqrMagnitude < 1e-8f) tan = Vector3.up;
                tan.Normalize();
                if (i == 0) normal = Vector3.Cross(tan, Mathf.Abs(tan.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                else { normal -= tan * Vector3.Dot(normal, tan); if (normal.sqrMagnitude < 1e-6f) normal = Vector3.Cross(tan, Vector3.right); normal.Normalize(); }
                Vector3 bin = Vector3.Cross(tan, normal);
                float s = (float)i / Segments;
                // 감을 때는 끝까지 덜 가늘어진다 (몸을 감은 부분이 보이게)
                float taper = Mathf.Lerp(1f - s * 0.92f, 1f - s * 0.6f, wrap);
                float r = r0 * Mathf.Max(0f, taper);
                if (i == Segments) r = 0f;
                bool thorn = thornAmount > 0f && i > 1 && i < Segments - 1 && i % 3 == 0;
                int spike = (i / 3 * 2 + v) % Sides;
                for (int j = 0; j < Sides; j++)
                {
                    float ang = (float)j / Sides * Mathf.PI * 2f;
                    Vector3 off = normal * Mathf.Cos(ang) + bin * Mathf.Sin(ang);
                    float rr = r;
                    if (thorn && j == spike) rr = r + r0 * 2.2f * thornAmount;
                    verts[b + i * Sides + j] = vineRoot.InverseTransformPoint(pts[i] + off * rr);
                    norms[b + i * Sides + j] = vineRoot.InverseTransformDirection(off);
                }
            }
        }
    }
}
