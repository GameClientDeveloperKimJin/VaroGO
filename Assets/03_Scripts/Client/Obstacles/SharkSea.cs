using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    // 바다를 계속 지나가는 청상아리 무리 (분위기 연출, 아직 공격 없음).
    // 내 캐릭터가 시작선(동굴 출구)을 넘어 바깥쪽에 있는 동안, 내 캐릭터 주변 바다에서 상어가 한 마리씩 지나간다.
    // 가끔 내 캐릭터 근처에서 뛰쳐나와 발밑 아래까지 솟는 '겁주기 점프'도 한다 (공격 없음, 점프 구간 안에서는 안 함).
    // 각 상어: 물속 깊은 곳에서 떠올라 → 등지느러미를 물 위로 내놓고 일직선(살짝 S자)으로 헤엄 → 다시 깊이 잠수 → 다른 자리에서 다시.
    // 섬·절벽과 겹치지 않는 길만 고른다. 각 PC가 자기 화면에서만 돌린다(동기화 없음, 지나가는 연출이라 두 화면이 달라도 된다).
    public class SharkSea : MonoBehaviour
    {
        [Header("켜짐")]
        [Tooltip("시작선 (동굴 출구). 내 캐릭터가 이 선의 바깥쪽(Outside Sign 방향)에 있는 동안 상어가 지나간다. 비우면 항상")]
        [SerializeField] Transform startLine;
        [Tooltip("+1 = 시작선 오브젝트의 앞(+Z) 쪽이 바깥, -1 = 뒤쪽이 바깥")]
        [SerializeField] int outsideSign = -1;
        [Tooltip("상어가 다니는 바다 범위 (월드 XZ). 이 밖으로는 길을 만들지 않는다")]
        [SerializeField] Rect seaArea = new Rect(-90f, 125f, 390f, 750f);

        [Header("상어")]
        [Tooltip("상어 모양 (루트 = 몸 중심, 자식 Tail = 꼬리지느러미). 앞 = +Z")]
        [SerializeField] GameObject sharkPrefab;
        [Tooltip("동시에 헤엄치는 상어 수")]
        [SerializeField, Range(1, 12)] int count = 5;
        [Tooltip("상어 크기 배율 (모델 길이 약 3m)")]
        [SerializeField, Min(0.2f)] float sharkScale = 1.6f;
        [Tooltip("물 표면 높이 (y)")]
        [SerializeField] float waterY = -13f;
        [Tooltip("헤엄칠 때 몸 중심의 물 아래 깊이 (m). 작을수록 등지느러미가 많이 나온다")]
        [SerializeField, Min(0f)] float swimDepth = 0.55f;
        [Tooltip("떠오르기 전·잠수 후 깊이 (m)")]
        [SerializeField, Min(1f)] float hiddenDepth = 6f;
        [Tooltip("헤엄 속도 범위 (m/s)")]
        [SerializeField] Vector2 speedRange = new Vector2(6f, 10f);

        [Header("지나가는 길")]
        [Tooltip("내 캐릭터에서 옆으로 떨어진 거리 범위 (m)")]
        [SerializeField] Vector2 sideDistance = new Vector2(14f, 45f);
        [Tooltip("한 번 지나가는 길이 (m)")]
        [SerializeField] Vector2 passLength = new Vector2(45f, 80f);
        [Tooltip("떠오르기·잠수에 쓰는 거리 (m, 길 양 끝)")]
        [SerializeField, Min(1f)] float surfaceRamp = 7f;
        [Tooltip("다음 길을 고르기 전 쉬는 시간 범위 (초)")]
        [SerializeField] Vector2 restRange = new Vector2(0.5f, 4f);
        [Tooltip("섬과 겹치는지 볼 때 몸 둘레 여유 (m)")]
        [SerializeField, Min(0.5f)] float clearance = 3f;

        [Header("헤엄 모양")]
        [Tooltip("꼬리 흔들림 각도 (도)")]
        [SerializeField] float tailSwing = 28f;
        [Tooltip("꼬리 흔들림 빠르기 (초당 번)")]
        [SerializeField] float tailFrequency = 1.6f;
        [Tooltip("몸이 꼬리 반대로 살짝 도는 각도 (도)")]
        [SerializeField] float bodyYaw = 5f;
        [Tooltip("S자로 좌우 흔들리며 가는 폭 (m)")]
        [SerializeField] float weave = 0.8f;

        sealed class Shark
        {
            public Transform root, tail;
            public Quaternion tailBase;
            public SharkSwimDriver driver;
            public Vector3 a, b;      // 길 시작·끝 (물 높이 기준 XZ)
            public float length, speed, dist, restUntil, phase;
            public bool swimming;
        }

        readonly List<Shark> sharks = new List<Shark>();
        bool active;
        readonly Collider[] overlap = new Collider[8];

        // 물 높이를 지나는 섬·절벽 모양 범위 (충돌체 없는 겉모습 메시도 피하려고). 물·하늘·아주 큰 배경은 뺀다
        readonly List<Bounds> blockers = new List<Bounds>();

        void CollectBlockers()
        {
            blockers.Clear();
            float lo = waterY - hiddenDepth, hi = waterY + 1f;
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (r == null || !r.enabled || r.transform.IsChildOf(transform)) continue;
                var b = r.bounds;
                if (b.min.y > hi || b.max.y < lo) continue;
                if (b.size.x > 250f || b.size.z > 250f) continue; // 물 표면·먼 배경
                if (r.name.IndexOf("Water", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (!seaArea.Overlaps(new Rect(b.min.x, b.min.z, b.size.x, b.size.z))) continue;
                blockers.Add(b);
            }
        }

        void Start()
        {
            if (sharkPrefab == null) { enabled = false; return; }
            CollectBlockers();
            for (int i = 0; i < count; i++)
            {
                var go = Instantiate(sharkPrefab, transform);
                go.name = "Shark_" + i;
                go.transform.localScale = Vector3.one * sharkScale;
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var s = new Shark { root = go.transform, tail = go.transform.Find("Tail"), phase = Random.value * 10f, driver = go.GetComponent<SharkSwimDriver>() };
                if (s.tail != null) s.tailBase = s.tail.localRotation;
                s.restUntil = Time.time + Random.Range(0f, restRange.y + 2f) + i * 0.7f;
                go.SetActive(false);
                sharks.Add(s);
            }
        }

        PlayerController LocalPlayer()
        {
            foreach (var p in PlayerController.All) if (p != null && p.IsLocal) return p;
            return null;
        }

        bool Outside(Vector3 pos)
        {
            if (startLine == null) return true;
            return Vector3.Dot(pos - startLine.position, startLine.forward) * outsideSign > 0f;
        }

        void Update()
        {
            var me = LocalPlayer();
            active = me != null && Outside(me.transform.position) && seaArea.Contains(new Vector2(me.transform.position.x, me.transform.position.z));
            float t = Time.time;
            foreach (var s in sharks)
            {
                if (!s.swimming)
                {
                    if (!active || t < s.restUntil) continue;
                    if (!PickPass(s, me.transform.position)) { s.restUntil = t + 1f; continue; }
                    s.swimming = true;
                    s.dist = 0f;
                    s.root.gameObject.SetActive(true);
                }
                s.dist += s.speed * Time.deltaTime;
                if (s.dist >= s.length)
                {
                    s.swimming = false;
                    s.root.gameObject.SetActive(false);
                    s.restUntil = t + Random.Range(restRange.x, restRange.y);
                    continue;
                }
                Pose(s, t);
            }
            UpdateScare(me, t);
        }

        // ---------- 겁주기 점프 (공격 없음) ----------
        // 내 캐릭터 근처 바다에서 상어가 뛰쳐나와 발밑 조금 아래까지 솟았다가 다시 바다로. 절대 닿지 않는다.
        // 청상아리 점프 구간(Attack Zone)의 출발 섬·발판 위에서는 하지 않는다 (거기선 진짜 점프가 돈다).
        [Header("겁주기 점프 (동굴 출구 ~ 점프 구간 전, 공격 없음 · 연출용)")]
        [Tooltip("진짜 점프 구간. 내 캐릭터가 그 구간(출발 섬 포함) 안이면 겁주기 안 함. 비우면 항상 함")]
        [SerializeField] SharkAttackZone attackZone;
        [Tooltip("동시에 뛸 수 있는 겁주기 상어 수")]
        [SerializeField, Range(1, 8)] int scareCount = 4;
        [Tooltip("상어마다 다음 겁주기 점프까지 간격 범위 (초)")]
        [SerializeField] Vector2 scareInterval = new Vector2(1.5f, 4f);
        [Tooltip("내 캐릭터에서 수평으로 떨어진 거리 범위 (m). 가까울수록 무섭지만 이 안으로는 절대 안 옴")]
        [SerializeField] Vector2 scareDistance = new Vector2(7f, 16f);
        [Tooltip("꼭대기 높이: 내 발 높이 기준 범위 (m, + = 발보다 위). 옆으로 떨어져 있어서 닿지 않는다")]
        [SerializeField] Vector2 scareHeight = new Vector2(-1f, 6f);
        [Tooltip("물에서 나와 다시 들어가기까지 범위 (초)")]
        [SerializeField] Vector2 scareTime = new Vector2(1.6f, 2.4f);
        [Tooltip("물에서 나오는 자리와 들어가는 자리 사이 거리 (m)")]
        [SerializeField] Vector2 scareSpan = new Vector2(6f, 12f);
        [Tooltip("겁주기 상어 크기 배율")]
        [SerializeField, Min(0.2f)] float scareScale = 1.3f;

        sealed class Scare
        {
            public Transform root, tail;
            public Quaternion tailBase;
            public SharkSwimDriver driver;
            public float next = -1f, start = -1f, duration, apexY, spin;
            public Vector3 a, b;
            public bool splashEnd;
        }
        readonly List<Scare> scares = new List<Scare>();

        void UpdateScare(PlayerController me, float t)
        {
            while (scares.Count < scareCount && sharkPrefab != null)
            {
                var go = Instantiate(sharkPrefab, transform);
                go.name = "ScareShark_" + scares.Count;
                go.transform.localScale = Vector3.one * scareScale;
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var sc = new Scare { root = go.transform, tail = go.transform.Find("Tail"), driver = go.GetComponent<SharkSwimDriver>() };
                if (sc.tail != null) sc.tailBase = sc.tail.localRotation;
                go.SetActive(false);
                scares.Add(sc);
            }

            bool can = active && me != null && (attackZone == null || !attackZone.InArena(me.transform.position)) && !me.IsDead;
            foreach (var sc in scares)
            {
                if (sc.start >= 0f)
                {
                    float k = (t - sc.start) / sc.duration;
                    if (k >= 1f)
                    {
                        sc.start = -1f;
                        sc.root.gameObject.SetActive(false);
                        sc.next = t + Random.Range(scareInterval.x, scareInterval.y);
                        continue;
                    }
                    float h = sc.apexY - (waterY - 1f);
                    var pos = Vector3.Lerp(sc.a, sc.b, k) + Vector3.up * (h * 4f * k * (1f - k));
                    var vel = (sc.b - sc.a) + Vector3.up * (h * 4f * (1f - 2f * k));
                    // 공중에서 몸을 비틀며 (가끔 한 바퀴 구르기)
                    sc.root.SetPositionAndRotation(pos, Quaternion.LookRotation(vel.normalized, Vector3.up) * Quaternion.Euler(0f, 0f, Mathf.Sin(t * 9f) * 10f + sc.spin * k));
                    if (sc.tail != null) sc.tail.localRotation = sc.tailBase * Quaternion.Euler(0f, Mathf.Sin(t * 22f) * 35f, 0f);
                    if (sc.driver != null)
                    {
                        // 물 박차고 솟구침 → 공중 입 벌렸다 닫기 → 머리부터 다이브
                        if (k < 0.22f) { sc.driver.SetPose(SharkSwimDriver.LeapUp); sc.driver.SetJaw(-1f); }
                        else if (k > 0.8f) { sc.driver.SetPose(SharkSwimDriver.Dive); sc.driver.SetJaw(-1f); }
                        else { sc.driver.SetPose(SharkSwimDriver.LeapAir); sc.driver.SetJaw(19f + 19f * Mathf.Sin(t * 7f)); }
                    }
                    if (!sc.splashEnd && k > 0.93f) { sc.splashEnd = true; FlightFx.Burst(new Vector3(pos.x, waterY, pos.z), new Color(0.8f, 0.9f, 1f), 3.5f, 0.6f); }
                    continue;
                }
                if (!can) continue;
                if (sc.next < 0f) { sc.next = t + Random.Range(0.3f, scareInterval.y); continue; }
                if (t < sc.next) continue;
                if (!PickScare(sc, me.transform.position)) { sc.next = t + 0.8f; continue; }
                sc.start = t;
                sc.splashEnd = false;
                if (sc.driver != null) sc.driver.SetPose(SharkSwimDriver.LeapUp, true);
                sc.root.gameObject.SetActive(true);
                FlightFx.Burst(new Vector3(sc.a.x, waterY, sc.a.z), new Color(0.8f, 0.9f, 1f), 3f, 0.6f);
            }
        }

        // 카메라에 보이는 쪽(내 캐릭터 앞·옆) 바다에서, 섬·발판에 막히지 않는 점프 길. 내 캐릭터와는 scareDistance.x 이상 떨어진다
        bool PickScare(Scare sc, Vector3 me)
        {
            var cam = Camera.main;
            var fwd = cam != null ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized : Vector3.forward;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            for (int tries = 0; tries < 12; tries++)
            {
                var toward = Quaternion.Euler(0f, Random.Range(-80f, 80f), 0f) * fwd;
                var mid = new Vector3(me.x, waterY - 1f, me.z) + toward * Random.Range(scareDistance.x, scareDistance.y);
                var lane = Quaternion.Euler(0f, Random.Range(50f, 130f), 0f) * toward; // 시선을 가로지르게
                float half = Random.Range(scareSpan.x, scareSpan.y) * 0.5f;
                var a = mid - lane * half; var b = mid + lane * half;
                // 길 전체가 내 캐릭터에서 충분히 떨어져 있어야 함 (절대 안 닿음)
                if (FlatDist(a, me) < scareDistance.x * 0.8f || FlatDist(b, me) < scareDistance.x * 0.8f) continue;
                if (!Clear(new Vector3(a.x, waterY, a.z), new Vector3(b.x, waterY, b.z))) continue;
                float apex = Mathf.Max(waterY + 5f, me.y + Random.Range(scareHeight.x, scareHeight.y));
                bool blocked = false;
                for (int i = 1; i <= 4 && !blocked; i++)
                {
                    float k = i / 5f;
                    var p = Vector3.Lerp(a, b, k) + Vector3.up * ((apex - (waterY - 1f)) * 4f * k * (1f - k));
                    if (p.y > waterY + 1f && Physics.CheckSphere(p, 2f, ~0, QueryTriggerInteraction.Ignore)) blocked = true;
                }
                if (blocked) continue;
                sc.a = a; sc.b = b; sc.apexY = apex;
                sc.duration = Random.Range(scareTime.x, scareTime.y);
                sc.spin = Random.value < 0.3f ? (Random.value < 0.5f ? 360f : -360f) : 0f;
                return true;
            }
            return false;
        }

        static float FlatDist(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        void Pose(Shark s, float t)
        {
            var dir = (s.b - s.a) / s.length;
            var side = Vector3.Cross(Vector3.up, dir);
            float w = Mathf.Sin(s.dist * 0.35f + s.phase) * weave;
            float wSlope = Mathf.Cos(s.dist * 0.35f + s.phase) * weave * 0.35f;
            // 길 양 끝에서 깊은 곳 ↔ 헤엄 깊이 (부드럽게)
            float up = Mathf.Min(Mathf.Clamp01(s.dist / surfaceRamp), Mathf.Clamp01((s.length - s.dist) / surfaceRamp));
            up = up * up * (3f - 2f * up);
            float depth = Mathf.Lerp(hiddenDepth, swimDepth, up);
            float rise = (s.dist < s.length * 0.5f ? 1f : -1f) * (up < 1f ? (hiddenDepth - swimDepth) / surfaceRamp : 0f);
            var pos = s.a + dir * s.dist + side * w;
            pos.y = waterY - depth;
            var fwd = (dir + side * wSlope).normalized;
            float pitch = -Mathf.Atan(rise * 0.6f) * Mathf.Rad2Deg;
            float swing = Mathf.Sin((t + s.phase) * tailFrequency * Mathf.PI * 2f * (s.speed / 8f));
            s.root.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(pitch, -swing * bodyYaw, 0f));
            if (s.tail != null) s.tail.localRotation = s.tailBase * Quaternion.Euler(0f, swing * tailSwing, 0f);
            if (s.driver != null)
            {
                var pose = SharkSwimDriver.Swim; pose.speed *= s.speed / 8f;
                s.driver.SetPose(pose);
            }
        }

        // 내 캐릭터 옆 바다를 가로지르는 길 하나. 섬·절벽과 겹치거나 바다 밖이면 다시 뽑는다
        bool PickPass(Shark s, Vector3 me)
        {
            for (int tries = 0; tries < 12; tries++)
            {
                float ang = Random.value * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                var side = Vector3.Cross(Vector3.up, dir);
                float len = Random.Range(passLength.x, passLength.y);
                float off = Random.Range(sideDistance.x, sideDistance.y) * (Random.value < 0.5f ? -1f : 1f);
                float along = Random.Range(-0.3f, 0.3f) * len;
                var mid = new Vector3(me.x, waterY, me.z) + side * off + dir * along;
                var a = mid - dir * (len * 0.5f);
                var b = mid + dir * (len * 0.5f);
                if (!Clear(a, b)) continue;
                s.a = a; s.b = b; s.length = len;
                s.speed = Random.Range(speedRange.x, speedRange.y);
                return true;
            }
            return false;
        }

        bool Clear(Vector3 a, Vector3 b)
        {
            int steps = Mathf.CeilToInt(Vector3.Distance(a, b) / 4f);
            for (int i = 0; i <= steps; i++)
            {
                var p = Vector3.Lerp(a, b, i / (float)steps);
                if (!seaArea.Contains(new Vector2(p.x, p.z))) return false;
                foreach (var bb in blockers)
                {
                    var e = bb; e.Expand(clearance * 2f);
                    if (p.x > e.min.x && p.x < e.max.x && p.z > e.min.z && p.z < e.max.z) return false;
                }
                // 물 표면 바로 위·아래에 섬·절벽 충돌체가 있으면 안 됨 (물 표면·트리거 제외)
                p.y = waterY + 1f;
                int n = Physics.OverlapSphereNonAlloc(p, clearance, overlap, ~0, QueryTriggerInteraction.Ignore);
                for (int k = 0; k < n; k++) if (overlap[k] != null && !overlap[k].transform.IsChildOf(transform)) return false;
                p.y = waterY - hiddenDepth;
                n = Physics.OverlapSphereNonAlloc(p, clearance, overlap, ~0, QueryTriggerInteraction.Ignore);
                for (int k = 0; k < n; k++) if (overlap[k] != null && !overlap[k].transform.IsChildOf(transform)) return false;
            }
            return true;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.2f, 0.5f, 1f, 0.6f);
            Gizmos.DrawWireCube(new Vector3(seaArea.center.x, waterY, seaArea.center.y), new Vector3(seaArea.width, 0.1f, seaArea.height));
            if (startLine != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawRay(startLine.position, startLine.forward * outsideSign * 6f);
            }
            Gizmos.color = Color.red;
            foreach (var s in sharks) if (s.swimming) Gizmos.DrawLine(s.a, s.b);
        }
    }
}
