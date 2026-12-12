using System.Collections.Generic;
using HiddenPath.Blockout;
using UnityEngine;

namespace VaroGO.Client
{
    // Z3 동굴 갈림길의 동물 (그림판 자리). 각 PC에서 따로 보이는 겉모습 전용 — 판정은 Z3ForestPuzzle 그대로.
    //   어둠 속: 빛나는 두 눈만 보인다 (동물마다 눈 모양·색이 달라 눈만 보고도 맞힐 수 있다)
    //   내 캐릭터가 다가오면(Reveal Radius) 동물이 드러나고 눈은 꺼진다. 멀어지면(Hide Radius) 다시 눈만.
    //   이 길이 정답으로 골라지면(누가 골라도) 동물이 다음 문제까지 앞장서 달려가고(부엉이는 날아가고) 사라진다.
    //   새 라운드(누가 틀림)가 되면 제자리로 돌아온다.
    // 모델이 없으면 Model 칸에 지금 그림판을 넣어 둔다. 동물 모델이 오면 Model만 바꾸면 된다.
    // 연출을 덧붙이려면 아래 정적 이벤트(Revealed/Hidden/GuideStarted/GuideEnded)를 쓴다.
    public class CaveAnimal : MonoBehaviour
    {
        public enum Species { Owl, Fox, Deer }

        [Header("동물")]
        [SerializeField] Species species;
        [Tooltip("드러날 때 보이는 모습 (동물 모델, 임시로 그림판)")]
        [SerializeField] Transform model;
        [Tooltip("울음소리 (드러날 때, 길잡이 시작할 때). 비우면 소리 없음")]
        [SerializeField] AudioClip cry;

        [Header("퍼즐")]
        [SerializeField] Z3ForestPuzzle puzzle;
        [Tooltip("몇 번째 문제 (0부터)")]
        [SerializeField] int fork;
        [Tooltip("이 문제에서 몇 번째 길 (0 부엉이, 1 여우, 2 사슴)")]
        [SerializeField] int branch;

        [Header("드러나기")]
        [Tooltip("내 캐릭터가 이 거리(m) 안에 오면 드러난다")]
        [SerializeField] float revealRadius = 7f;
        [Tooltip("이 거리(m) 밖으로 멀어지면 다시 눈만 보인다")]
        [SerializeField] float hideRadius = 13f;
        [Tooltip("드러나고 사라지는 시간 (초)")]
        [SerializeField] float fadeTime = 0.35f;

        [Header("눈")]
        [Tooltip("눈 높이 (m, 이 오브젝트 기준)")]
        [SerializeField] float eyeHeight = 1.4f;
        [Tooltip("눈 사이 거리 (m)")]
        [SerializeField] float eyeSpacing = 0.32f;
        [Tooltip("눈 크기 (m). 가로·세로")]
        [SerializeField] Vector2 eyeSize = new Vector2(0.16f, 0.16f);
        [ColorUsage(false, true)]
        [SerializeField] Color eyeColor = new Color(2.5f, 2.0f, 0.3f);
        [Tooltip("눈 깜빡임 간격 (초, 최소~최대)")]
        [SerializeField] Vector2 blinkInterval = new Vector2(2.5f, 6f);

        [Header("길잡이")]
        [Tooltip("정답일 때 먼저 지나갈 곳 (이 길의 선택 판정 위치)")]
        [SerializeField] Transform guideVia;
        [Tooltip("달려가 멈출 곳 (다음 문제 입구). 비우면 Via에서 앞으로 20m")]
        [SerializeField] Transform guideEnd;
        [Tooltip("달리는 속도 (m/s)")]
        [SerializeField] float guideSpeed = 7f;
        [Tooltip("날아가는 높이 (m, 부엉이만)")]
        [SerializeField] float flyHeight = 3.5f;

        [Header("모델 동작 (Animator 있을 때)")]
        [Tooltip("드러나 있는 동안 몸을 내 캐릭터 쪽으로 돌린다 (고개 돌림 대신)")]
        [SerializeField] bool faceLocalPlayer = true;
        [Tooltip("서 있을 때 상태 이름")]
        [SerializeField] string idleState = "Idle";
        [Tooltip("길잡이로 달릴 때 상태 이름 (부엉이는 날기)")]
        [SerializeField] string runState = "Run";
        [Tooltip("뼈대 애니가 없는 모델(정지 모델)이 달릴 때 통통 튀는 높이 (m)")]
        [SerializeField] float gaitHop = 0.18f;
        [Tooltip("정지 모델이 달릴 때 발걸음 빠르기 (초당 걸음)")]
        [SerializeField] float gaitHz = 3.2f;
        [Tooltip("정지 모델이 달릴 때 몸이 앞뒤로 끄덕이는 각도 (도)")]
        [SerializeField] float gaitPitch = 8f;

        [Header("달릴 때 고개 끄덕임 (뼈대 애니 위에 덧붙임)")]
        [Tooltip("달리는 애니 위에 목·머리를 앞뒤로 더 흔드는 각도 (도, 한쪽 기준). 0이면 끔")]
        [SerializeField] float headNodAngle = 14f;
        [Tooltip("끄덕임을 나눠 받을 뼈 이름 (목 → 머리 순). 모델에 없는 이름은 건너뜀")]
        [SerializeField] string[] headNodBones = { "neck.002", "neck.003", "neck.004", "head" };
        [Tooltip("끄덕임 박자 맞춤 (0~1). 발 디딤과 고개 숙임이 어긋나 보이면 조절")]
        [Range(0f, 1f)] [SerializeField] float headNodPhase = 0f;

        public Species Kind => species;
        public bool IsRevealed { get; private set; }
        public bool IsGuiding => guiding;

        public static event System.Action<CaveAnimal> Revealed, Hidden, GuideStarted, GuideEnded;

        Transform eyes, eyeL, eyeR;
        Vector3 homePos; Quaternion homeRot; Vector3 modelScale;
        float reveal;            // 0 눈만, 1 드러남
        bool guiding, gone;
        Vector3[] route; int routeIndex; float routeT;
        int seenRound = int.MinValue;
        float nextBlink, blinkUntil;
        AudioSource audioSource;
        Animator animator;
        Quaternion modelRot;
        Vector3 modelPos;
        float gaitT, lastGroundY; bool hasGround;
        Transform[] nodBones;
        float nodWeight;

        void Awake()
        {
            homePos = transform.position; homeRot = transform.rotation;
            if (model != null) { modelScale = model.localScale; modelRot = model.localRotation; modelPos = model.localPosition; animator = model.GetComponentInChildren<Animator>(true); }
            BuildEyes();
            SetReveal(0f, true);
        }

        // 달리기 애니(Animator)가 그린 자세 위에 목·머리 앞뒤 끄덕임을 덧붙인다. 애니 재생 박자(normalizedTime)에 맞춘다.
        void LateUpdate()
        {
            if (animator == null || headNodAngle <= 0f || species == Species.Owl) return;
            bool on = guiding && animator.isActiveAndEnabled && HasRunAnim();
            nodWeight = Mathf.MoveTowards(nodWeight, on ? 1f : 0f, Time.deltaTime * 4f);
            if (nodWeight <= 0f) return;
            if (nodBones == null)
            {
                var all = animator.GetComponentsInChildren<Transform>(true);
                var found = new List<Transform>();
                foreach (var n in headNodBones)
                    foreach (var t in all) if (t.name == n) { found.Add(t); break; }
                nodBones = found.ToArray();
                nodBase = new Quaternion[nodBones.Length];
                nodWritten = new Quaternion[nodBones.Length];
                for (int i = 0; i < nodBones.Length; i++) nodBase[i] = nodWritten[i] = nodBones[i].localRotation;
            }
            if (nodBones.Length == 0) return;
            float cycle = animator.GetCurrentAnimatorStateInfo(0).normalizedTime + headNodPhase;
            float angle = headNodAngle * nodWeight * Mathf.Sin(cycle * Mathf.PI * 2f) / nodBones.Length;
            Vector3 axis = transform.right; // 양수 = 코가 아래로
            for (int i = 0; i < nodBones.Length; i++)
            {
                var b = nodBones[i];
                // Animator가 이번 프레임에 뼈를 안 썼으면(화면 밖 컬링 등) 지난번 애니 자세를 기준으로 해서 끄덕임이 쌓이지 않게 한다
                if (b.localRotation != nodWritten[i]) nodBase[i] = b.localRotation;
                else b.localRotation = nodBase[i];
                b.rotation = Quaternion.AngleAxis(angle, axis) * b.rotation;
                nodWritten[i] = b.localRotation;
            }
        }
        Quaternion[] nodBase, nodWritten;

        void OnEnable() { if (puzzle != null) puzzle.CorrectChosen += OnCorrect; }
        void OnDisable() { if (puzzle != null) puzzle.CorrectChosen -= OnCorrect; }

        void BuildEyes()
        {
            eyes = new GameObject("Eyes") { hideFlags = HideFlags.DontSave }.transform;
            eyes.SetParent(transform, false);
            eyes.localPosition = new Vector3(0f, eyeHeight, 0f);
            var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { hideFlags = HideFlags.DontSave };
            mat.SetColor("_BaseColor", eyeColor);
            eyeL = MakeEye(-eyeSpacing * 0.5f, mat);
            eyeR = MakeEye(eyeSpacing * 0.5f, mat);
        }

        Transform MakeEye(float x, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Eye"; go.hideFlags = HideFlags.DontSave;
            Destroy(go.GetComponent<Collider>());
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.transform.SetParent(eyes, false);
            go.transform.localPosition = new Vector3(x, 0f, 0f);
            go.transform.localScale = new Vector3(eyeSize.x, eyeSize.y, eyeSize.x);
            return go.transform;
        }

        void Update()
        {
            if (puzzle != null && puzzle.RoundVersion != seenRound)
            {
                // 새 라운드: 제자리로
                if (seenRound != int.MinValue) ResetHome();
                seenRound = puzzle.RoundVersion;
            }

            if (guiding) { StepGuide(); return; }
            if (gone) return;

            var me = Viewer(transform.position);
            if (me != null)
            {
                float d = Vector3.Distance(me.transform.position, transform.position);
                if (!IsRevealed && d < revealRadius) { IsRevealed = true; Play(); Revealed?.Invoke(this); }
                else if (IsRevealed && d > hideRadius) { IsRevealed = false; Hidden?.Invoke(this); }
                // 눈은 플레이어 쪽을 본다
                if (eyes != null)
                {
                    var to = Vector3.ProjectOnPlane(me.transform.position - eyes.position, Vector3.up);
                    if (to.sqrMagnitude > 0.01f) eyes.rotation = Quaternion.LookRotation(-to);
                }
                // 드러난 모습은 내 캐릭터 쪽으로 몸을 돌린다
                if (faceLocalPlayer && model != null && model.gameObject.activeSelf)
                {
                    var look = Vector3.ProjectOnPlane(me.transform.position - model.position, Vector3.up);
                    if (look.sqrMagnitude > 0.01f)
                        model.rotation = Quaternion.Slerp(model.rotation, Quaternion.LookRotation(look) * modelRot, 4f * Time.deltaTime);
                }
            }
            float target = IsRevealed ? 1f : 0f;
            if (!Mathf.Approximately(reveal, target))
                SetReveal(Mathf.MoveTowards(reveal, target, Time.deltaTime / Mathf.Max(0.01f, fadeTime)), false);
            Blink();
        }

        void Blink()
        {
            if (eyes == null || !eyes.gameObject.activeSelf) return;
            if (Time.time >= nextBlink)
            {
                blinkUntil = Time.time + 0.12f;
                nextBlink = Time.time + Random.Range(blinkInterval.x, blinkInterval.y);
            }
            float sy = Time.time < blinkUntil ? 0.15f : 1f;
            eyeL.localScale = eyeR.localScale = new Vector3(eyeSize.x, eyeSize.y * sy, eyeSize.x);
        }

        // 0 = 눈만, 1 = 모습. 모습은 부풀어 오르듯 나타나고, 눈은 반대로 사라진다
        void SetReveal(float v, bool force)
        {
            reveal = v;
            if (model != null)
            {
                bool show = v > 0.001f;
                if (model.gameObject.activeSelf != show || force) model.gameObject.SetActive(show);
                float s = Mathf.SmoothStep(0.6f, 1f, v);
                model.localScale = modelScale * s;
            }
            if (eyes != null) eyes.gameObject.SetActive(v < 0.5f && !gone);
        }

        void OnCorrect(int f, int b)
        {
            if (f != fork || b != branch || guiding || gone) return;
            BuildRoute();
            guiding = true; routeIndex = 0; routeT = 0f;
            IsRevealed = true; SetReveal(1f, true);
            ResetGait(); // 달리는 방향 = 이 오브젝트 앞
            PlayState(runState);
            Play();
            GuideStarted?.Invoke(this);
        }

        void BuildRoute()
        {
            Vector3 start = transform.position;
            Vector3 via = guideVia != null ? guideVia.position : start + transform.forward * 8f;
            Vector3 end = guideEnd != null ? guideEnd.position : via + Vector3.ProjectOnPlane(via - start, Vector3.up).normalized * 20f;
            if (species == Species.Owl) { route = new[] { start, via, end }; return; }

            // 땅 동물: Via(판정 상자 가운데, 땅보다 높음)를 땅 높이로 내리고,
            // Via→End 직선이 낭떠러지를 가로지르면 땅이 이어진 길을 찾아 돌아간다.
            float startY = start.y;
            via.y = GroundAt(via.x, via.z, startY - 1.5f, startY + 1f, out float vy) ? vy : startY;
            var pts = new List<Vector3> { start, via };
            var path = SegmentGrounded(via, end) ? null : FindGroundPath(via, end);
            if (path != null) for (int i = 1; i < path.Count - 1; i++) pts.Add(path[i]);
            pts.Add(end);
            route = pts.ToArray();
        }

        // ---- 땅 따라가는 길 찾기 (길잡이 시작할 때 한 번) ----
        const float PathCell = 1f, PathStep = 0.8f;

        bool GroundAt(float x, float z, float lo, float hi, out float y)
        {
            y = float.NegativeInfinity;
            var hits = Physics.RaycastAll(new Vector3(x, hi + 2f, z), Vector3.down, hi - lo + 3f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h.point.y > hi || h.point.y < lo || h.point.y <= y) continue;
                var c = h.collider;
                if (c.transform.IsChildOf(transform) || c.GetComponentInParent<PlayerController>() != null) continue;
                y = h.point.y;
            }
            return y > float.NegativeInfinity;
        }

        void Range(Vector3 a, Vector3 b, out float lo, out float hi)
        {
            lo = Mathf.Min(a.y, b.y) - 1.5f; hi = Mathf.Max(a.y, b.y) + 0.6f;
        }

        bool SegmentGrounded(Vector3 a, Vector3 b)
        {
            Range(a, b, out float lo, out float hi);
            float len = Vector3.Distance(new Vector3(a.x, 0f, a.z), new Vector3(b.x, 0f, b.z));
            int n = Mathf.Max(1, Mathf.CeilToInt(len / 0.5f));
            float prev = a.y;
            for (int i = 0; i <= n; i++)
            {
                var p = Vector3.Lerp(a, b, i / (float)n);
                if (!GroundAt(p.x, p.z, lo, hi, out float y) || Mathf.Abs(y - prev) > PathStep) return false;
                prev = y;
            }
            return true;
        }

        List<Vector3> FindGroundPath(Vector3 from, Vector3 to)
        {
            const int pad = 8;
            Range(from, to, out float lo, out float hi);
            float x0 = Mathf.Min(from.x, to.x) - pad, z0 = Mathf.Min(from.z, to.z) - pad;
            int nx = Mathf.CeilToInt((Mathf.Abs(from.x - to.x) + 2 * pad) / PathCell) + 1;
            int nz = Mathf.CeilToInt((Mathf.Abs(from.z - to.z) + 2 * pad) / PathCell) + 1;
            if (nx * nz > 10000) return null;
            var h = new float[nx * nz];
            var ok = new bool[nx * nz];
            for (int iz = 0; iz < nz; iz++)
                for (int ix = 0; ix < nx; ix++)
                {
                    int k = iz * nx + ix;
                    ok[k] = GroundAt(x0 + ix * PathCell, z0 + iz * PathCell, lo, hi, out h[k]);
                }
            int Cell(Vector3 p)
            {
                int cx = Mathf.Clamp(Mathf.RoundToInt((p.x - x0) / PathCell), 0, nx - 1), cz = Mathf.Clamp(Mathf.RoundToInt((p.z - z0) / PathCell), 0, nz - 1);
                int best = -1; float bd = float.MaxValue;
                for (int dz = -2; dz <= 2; dz++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int x = cx + dx, z = cz + dz;
                        if (x < 0 || z < 0 || x >= nx || z >= nz || !ok[z * nx + x]) continue;
                        float d = dx * dx + dz * dz;
                        if (d < bd) { bd = d; best = z * nx + x; }
                    }
                return best;
            }
            int s = Cell(from), g = Cell(to);
            if (s < 0 || g < 0) return null;
            var prevCell = new int[nx * nz];
            for (int i = 0; i < prevCell.Length; i++) prevCell[i] = -2;
            var q = new Queue<int>();
            q.Enqueue(s); prevCell[s] = -1;
            while (q.Count > 0 && prevCell[g] == -2)
            {
                int c = q.Dequeue(), cx = c % nx, cz = c / nx;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int x = cx + dx, z = cz + dz;
                        if (x < 0 || z < 0 || x >= nx || z >= nz) continue;
                        int k = z * nx + x;
                        if (!ok[k] || prevCell[k] != -2 || Mathf.Abs(h[k] - h[c]) > PathStep) continue;
                        if (dx != 0 && dz != 0 && (!ok[cz * nx + x] || !ok[z * nx + cx])) continue; // 모서리 대각선 금지
                        prevCell[k] = c; q.Enqueue(k);
                    }
            }
            if (prevCell[g] == -2) return null;
            var cells = new List<Vector3>();
            for (int c = g; c >= 0; c = prevCell[c]) cells.Add(new Vector3(x0 + (c % nx) * PathCell, h[c], z0 + (c / nx) * PathCell));
            cells.Reverse();
            cells[0] = from; cells[cells.Count - 1] = to;
            // 줄 당기기: 땅이 이어지는 한 멀리 직선으로
            var outPts = new List<Vector3> { cells[0] };
            int at = 0;
            while (at < cells.Count - 1)
            {
                int far = at + 1;
                for (int j = cells.Count - 1; j > at + 1; j--)
                    if (SegmentGrounded(cells[at], cells[j])) { far = j; break; }
                outPts.Add(cells[far]);
                at = far;
            }
            return outPts;
        }

        void StepGuide()
        {
            if (route == null || routeIndex >= route.Length - 1) { EndGuide(); return; }
            Vector3 a = route[routeIndex], b = route[routeIndex + 1];
            float len = Mathf.Max(0.01f, Vector3.Distance(a, b));
            routeT += guideSpeed * Time.deltaTime / len;
            if (routeT >= 1f) { routeIndex++; routeT = 0f; return; }
            Vector3 p = Vector3.Lerp(a, b, routeT);
            if (species == Species.Owl)
                p.y = Mathf.Lerp(a.y, b.y, routeT) + flyHeight * Mathf.Sin(Mathf.PI * Mathf.Min(1f, (routeIndex + routeT) / (route.Length - 1)) ) + 0.3f * Mathf.Sin(Time.time * 9f);
            else
                p.y = GroundY(p, Mathf.Lerp(a.y, b.y, routeT));
            Vector3 dir = Vector3.ProjectOnPlane(b - a, Vector3.up);
            transform.position = p;
            if (species != Species.Owl) RunGait();
            if (dir.sqrMagnitude > 0.01f) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), 10f * Time.deltaTime);
        }

        // 땅 높이. 경로선 높이보다 많이 높은 것(투명 막이 벽 윗면·천장·다리 위 등)과 플레이어·자기 자신은 무시한다.
        // 못 찾으면 직전 땅 높이를 그대로 쓴다 (경로 표시점이 공중에 있어도 뜨지 않게).
        float GroundY(Vector3 p, float lineY)
        {
            if (GroundAt(p.x, p.z, lineY - 8f, lineY + 0.6f, out float y)) { lastGroundY = y; hasGround = true; }
            return hasGround ? lastGroundY : lineY;
        }

        // 뼈대 애니(Run)가 없는 정지 모델(여우 등)은 코드로 뛰는 몸짓을 준다: 통통 튀기 + 앞뒤 끄덕임
        void RunGait()
        {
            if (model == null || HasRunAnim()) return;
            gaitT += Time.deltaTime * gaitHz * Mathf.PI * 2f;
            float s = Mathf.Sin(gaitT);
            model.localPosition = modelPos + Vector3.up * (gaitHop * Mathf.Abs(s));
            model.localRotation = modelRot * Quaternion.Euler(gaitPitch * Mathf.Cos(gaitT), 0f, 0f);
        }

        bool HasRunAnim() => animator != null && animator.runtimeAnimatorController != null && !string.IsNullOrEmpty(runState)
                             && animator.HasState(0, Animator.StringToHash(runState));

        void ResetGait()
        {
            gaitT = 0f; hasGround = false;
            if (model != null) { model.localPosition = modelPos; model.localRotation = modelRot; }
        }

        void EndGuide()
        {
            ResetGait();
            guiding = false; gone = true;
            IsRevealed = false; SetReveal(0f, true);
            if (model != null) model.gameObject.SetActive(false);
            PlayState(idleState);
            GuideEnded?.Invoke(this);
        }

        void ResetHome()
        {
            guiding = false; gone = false;
            transform.SetPositionAndRotation(homePos, homeRot);
            ResetGait();
            IsRevealed = false; SetReveal(0f, true);
            PlayState(idleState);
        }

        void PlayState(string state)
        {
            if (animator == null || string.IsNullOrEmpty(state) || animator.runtimeAnimatorController == null) return;
            if (!animator.gameObject.activeInHierarchy) return;
            int h = Animator.StringToHash(state);
            if (animator.HasState(0, h)) animator.CrossFadeInFixedTime(h, 0.2f, 0);
        }

        void Play()
        {
            if (cry == null) return;
            if (audioSource == null)
            {
                audioSource = gameObject.AddComponent<AudioSource>();
                audioSource.spatialBlend = 1f; audioSource.minDistance = 3f; audioSource.maxDistance = 35f;
                audioSource.playOnAwake = false;
            }
            audioSource.PlayOneShot(cry);
        }

        // 내 캐릭터. 관전 멀티뷰(내 캐릭터 없음)면 가장 가까운 플레이어 기준으로 드러난다
        static PlayerController Viewer(Vector3 at)
        {
            var all = PlayerController.All;
            PlayerController near = null;
            float best = float.MaxValue;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].IsLocal) return all[i];
                float d = (all[i].transform.position - at).sqrMagnitude;
                if (d < best) { best = d; near = all[i]; }
            }
            return TeamView.SpectatorView ? near : null;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.85f, 0.3f, 0.6f);
            Gizmos.DrawWireSphere(transform.position, revealRadius);
            Gizmos.color = new Color(0.4f, 0.8f, 1f);
            Vector3 a = transform.position;
            if (guideVia != null) { Gizmos.DrawLine(a, guideVia.position); a = guideVia.position; }
            if (guideEnd != null) Gizmos.DrawLine(a, guideEnd.position);
        }
    }
}
