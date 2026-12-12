using System;
using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z3 밧줄 구조. 먼저 올라간 사람이
    //   1) 상층에서 밧줄을 줍고(E) → 2) 구조 고리에 건다(E, 창살이 열리고 밧줄이 내려감)
    //   → 3) 아래 표식에 선 파트너를 끌어올린다(E, 3.5초) → 4) 끝나면 출구 문이 열린다.
    // 단계는 두 PC가 공유한다(IRopeRescueState). 끌려 올라가는 이동은 끌려가는 본인 PC가 자기 캐릭터를 좌석에 붙여 옮긴다
    // (위치는 플레이어 동기화로 전달). 오프라인 혼자 테스트에서는 파트너가 없으면 끌어올리기를 바로 끝낸다.
    // 2026-12-04 연출: 주운 밧줄 뭉치는 주운 사람 오른손에 붙는다. 건 밧줄은 줄(LineRenderer)로 고리 → 턱 모서리 → 아래로 늘어져
    // 벽을 뚫지 않는다. 끌려 올라가는 사람은 턱 바깥에 매달린 자세로 세 번에 나눠 올라온 뒤 턱을 넘어 올라선다(끄는 사람은 당기는 동작).
    // 연출은 동기화하지 않고 각 PC가 공유 단계·당김 이벤트를 보고 자기 화면에서 재생한다(위치는 플레이어 동기화).
    public class RopeRescue : MonoBehaviour
    {
        [Tooltip("주울 밧줄 (주우면 숨김)")]
        [SerializeField] GameObject ropeCoil;
        [Tooltip("고리에 건 뒤 보이는 내려간 밧줄")]
        [SerializeField] GameObject ropeLine;
        [Tooltip("고리에 걸면 열리는 창살 (숨김)")]
        [SerializeField] GameObject rescueGate;
        [Tooltip("구조가 끝나면 열리는 출구 문 (숨김)")]
        [SerializeField] GameObject exitGate;
        [Tooltip("밧줄을 거는 고리 위치 (끌어올리기도 여기서)")]
        [SerializeField] Transform anchor;
        [Tooltip("파트너가 서서 기다리는 아래 표식")]
        [SerializeField] Transform rescueBottom;
        [Tooltip("끌어올린 파트너가 도착하는 위 위치")]
        [SerializeField] Transform rescueTop;
        [SerializeField, Min(0.5f)] float useRange = 2.5f;
        [SerializeField, Min(0.5f)] float waitRange = 2.5f;
        [SerializeField, Min(0.5f)] float pullSeconds = 3.5f;

        [Header("밧줄 연출")]
        [Tooltip("턱 모서리: 걸린 밧줄이 여기서 꺾여 아래로 늘어지고, 끌려 오는 사람은 이 바로 바깥에 매달려 올라온다")]
        [SerializeField] Transform ropeLip;
        [SerializeField, Min(0.01f)] float ropeWidth = 0.07f;
        [Tooltip("손에 든 밧줄 뭉치 크기 (m)")]
        [SerializeField, Min(0.05f)] float heldCoilSize = 0.42f;
        [Tooltip("손에 든 밧줄 뭉치 위치 (손 기준. x 오른쪽, y 위, z 앞)")]
        [SerializeField] Vector3 heldCoilOffset = new Vector3(0.05f, -0.15f, 0.08f);
        [Tooltip("매달린 사람이 턱 바깥에서 떨어진 거리 (m)")]
        [SerializeField, Min(0.1f)] float hangOut = 0.45f;
        [Tooltip("매달린 자세에서 발이 턱 윗면보다 낮은 정도 (m)")]
        [SerializeField, Min(0.5f)] float hangDrop = 1.75f;
        [Tooltip("턱을 넘어 올라서는 시간 (초). 끌어올리기 전체 시간(pullSeconds)에 들어간다")]
        [SerializeField, Min(0.2f)] float climbSeconds = 0.6f;
        [Tooltip("몇 번에 나눠 당기는지")]
        [SerializeField, Range(1, 5)] int pullCount = 3;

        [Header("상호작용 표시 (링+E)")]
        [Tooltip("밧줄 줍기 때 표시 지점. 비우면 밧줄 뭉치 모델 윗면")]
        [SerializeField] Transform coilPromptPoint;
        [Tooltip("고리 걸기·끌어올리기 때 표시 지점. 비우면 고리(Anchor) 위치")]
        [SerializeField] Transform anchorPromptPoint;
        [Tooltip("단계별 동작 문구 (줍기, 걸기, 끌어올리기). 비우면 링+화살표+E 키만")]
        [SerializeField] string pickLabel = "밧줄 줍기";
        [SerializeField] string hookLabel = "밧줄 걸기";
        [SerializeField] string pullLabel = "끌어올리기";

        int localStage;
        int appliedStage = -1;

        IRopeRescueState net;
        bool netResolved;
        IRopeRescueState Net
        {
            get
            {
                if (!GameServices.IsOnline) return null;
                if (!netResolved)
                {
                    netResolved = true;
                    net = GetComponent<IRopeRescueState>();
                    if (net != null) { net.Changed += Apply; net.Pulled += OnPulled; }
                }
                return net != null && net.Ready ? net : null;
            }
        }
        bool Ready => !GameServices.IsOnline || Net != null;
        int Stage => Net != null ? Net.Stage : localStage;

        string prompt;
        bool promptUsable; // 지금 E로 쓸 수 있는 안내인지 (동료 기다림 안내는 아님)
        Renderer[] coilRenderers;

        // 끌어올리는 중 (내 캐릭터)
        PlayerController passenger;
        Transform carrier;
        Vector3 liftStart;
        float liftTime;

        // 연출 (모든 PC)
        PlayerController holder;          // 밧줄 뭉치를 든 사람
        Transform heldCoil;               // 손에 든 뭉치 (ropeCoil 모양 복사본)
        LineRenderer rope;                // 걸린 밧줄
        readonly List<Vector3> ropePoints = new List<Vector3>();
        PlayerController showPassenger, showPuller;
        float showTime = -1f;
        int showPulls, showClimbed;

        const float SnapSeconds = 0.3f;
        float RiseSeconds => Mathf.Max(0.5f, pullSeconds - SnapSeconds - climbSeconds);

        void Start()
        {
            BuildVisuals();
            Apply();
        }

        void OnDestroy()
        {
            if (net != null) { net.Changed -= Apply; net.Pulled -= OnPulled; }
            UnsubscribeAll();
            Release();
        }

        void Apply()
        {
            if (!Ready) return;
            int s = Stage;
            if (s == appliedStage) return;
            if (appliedStage >= 0 && s > appliedStage) StageSound(s);
            appliedStage = s;
            if (ropeCoil != null) ropeCoil.SetActive(s < 1);
            if (ropeLine != null) ropeLine.SetActive(s >= 2);
            if (s == 1) holder = Nearest(ropeCoil != null ? ropeCoil.transform.position : transform.position, null);
            if (rescueGate != null) rescueGate.SetActive(s < 2);
            if (exitGate != null) exitGate.SetActive(s < 3);
        }

        void StageSound(int s)
        {
            var at = anchor != null ? anchor.position : transform.position;
            if (s == 1) GameAudio.PlayAt("sfx_s2_rope_find", ropeCoil != null ? ropeCoil.transform.position : at, 0.9f);
            else if (s == 2)
            {
                GameAudio.PlayAt("sfx_s2_rope_hook", at, 0.9f);
                Invoke(nameof(LowerSound), 0.5f); // 고리 걸기 직후 이어서
            }
            else if (s == 3) GameAudio.Play2D("sfx_s2_rescue_done", 0.9f);
        }

        void LowerSound() => GameAudio.PlayAt("sfx_s2_rope_lower", anchor != null ? anchor.position : transform.position, 0.9f);

        // 로컬 몸마다 상호작용을 구독한다 (온라인은 1명, 한 에디터 2인 테스트는 2명)
        readonly Dictionary<PlayerController, Action> handlers = new Dictionary<PlayerController, Action>();
        readonly List<PlayerController> stale = new List<PlayerController>();

        void SubscribeLocals()
        {
            stale.Clear();
            foreach (var kv in handlers)
                if (kv.Key == null || !kv.Key.IsLocal || !kv.Key.isActiveAndEnabled) stale.Add(kv.Key);
            foreach (var p in stale)
            {
                if (p != null) p.Interacted -= handlers[p];
                handlers.Remove(p);
            }
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal || handlers.ContainsKey(p)) continue;
                var who = p;
                Action h = () => OnInteract(who);
                handlers[p] = h;
                p.Interacted += h;
            }
        }

        void UnsubscribeAll()
        {
            foreach (var kv in handlers) if (kv.Key != null) kv.Key.Interacted -= kv.Value;
            handlers.Clear();
        }

        static PlayerController Local()
        {
            foreach (var p in PlayerController.All) if (p != null && p.IsLocal) return p;
            return null;
        }

        bool Near(PlayerController p, Transform t, float range) =>
            p != null && t != null && Vector3.Distance(p.transform.position, t.position) <= range;

        bool Near(PlayerController p, GameObject g, float range) => g != null && Near(p, g.transform, range);

        void Update()
        {
            if (Ready && appliedStage != Stage) Apply();
            var local = Local();
            SubscribeLocals();
            prompt = null;
            promptUsable = false;
            if (local != null && Ready && passenger == null && !local.IsDead)
            {
                int s = Stage;
                if (s == 0 && ropeCoil != null)
                {
                    if (coilRenderers == null) coilRenderers = ropeCoil.GetComponentsInChildren<Renderer>(true);
                    Vector3 point = coilPromptPoint != null ? coilPromptPoint.position
                        : PromptPoints.TopOf(coilRenderers, ropeCoil.transform.position + Vector3.up * 0.3f);
                    if (Near(local, ropeCoil, useRange))
                    {
                        prompt = "E: 밧줄 줍기";
                        promptUsable = true;
                        InteractPrompt.Show(local, point, pickLabel);
                    }
                    else InteractPrompt.Hint(point); // 먼 표시: 지금 단계 지점만
                }
                else if ((s == 1 || s == 2) && anchor != null)
                {
                    Vector3 point = anchorPromptPoint != null ? anchorPromptPoint.position : anchor.position;
                    bool canPull = s == 1 || PartnerWaiting(local) || !HasPartner(local);
                    if (Near(local, anchor, useRange))
                    {
                        prompt = s == 1 ? "E: 고리에 밧줄 걸기" : canPull ? "E: 동료 끌어올리기" : "동료가 아래 밧줄 표식에 서야 합니다";
                        promptUsable = canPull;
                        if (canPull) InteractPrompt.Show(local, point, s == 1 ? hookLabel : pullLabel);
                    }
                    else if (canPull) InteractPrompt.Hint(point);
                }
            }
            UpdateLift();
        }

        static bool HasPartner(PlayerController local) => local.Partner != null;
        bool PartnerWaiting(PlayerController local) => Near(local.Partner, rescueBottom, waitRange);

        void OnInteract(PlayerController local)
        {
            if (local == null || !Ready || passenger != null) return;
            int s = Stage;
            if (s == 0 && Near(local, ropeCoil, useRange)) SetStage(1);
            else if (s == 1 && Near(local, anchor, useRange)) SetStage(2);
            else if (s == 2 && Near(local, anchor, useRange))
            {
                var partner = local.Partner;
                if (partner == null)
                {
                    if (!GameServices.IsOnline) SetStage(3); // 혼자 테스트: 끌어올릴 사람이 없으면 바로 끝
                    return;
                }
                if (!PartnerWaiting(local)) return;
                var n = Net;
                if (n != null) n.RequestPull(partner.Role);
                else if (!GameServices.IsOnline) StartLift(partner);
            }
        }

        void SetStage(int stage)
        {
            var n = Net;
            if (n != null) { n.RequestStage(stage); return; }
            if (GameServices.IsOnline) return;
            if (stage > localStage) localStage = stage;
            Apply();
        }

        // 온라인: 끌어올리기 시작. 끌려가는 본인 PC만 자기 캐릭터를 옮긴다
        void OnPulled()
        {
            if (net == null) return;
            PlayerController local = null, target = null;
            foreach (var p in PlayerController.All)
            {
                if (p == null || p.Role != net.PullTarget) continue;
                target = p;
                if (p.IsLocal) local = p;
            }
            if (local == null)
            {
                // 상대 PC: 끌려 오는 사람(원격)의 자세·끄는 사람 동작만 재생한다
                if (target != null && Near(target, rescueBottom, waitRange + 1.5f)) BeginShow(target);
                return;
            }
            if (!Near(local, rescueBottom, waitRange + 1.5f)) return;
            StartLift(local);
        }

        void StartLift(PlayerController p)
        {
            if (rescueTop == null || passenger != null) return;
            passenger = p;
            liftStart = p.transform.position;
            liftTime = 0f;
            if (carrier == null)
            {
                carrier = new GameObject("RopeRescueCarrier").transform;
                carrier.SetParent(transform, false);
            }
            carrier.SetPositionAndRotation(liftStart, p.transform.rotation);
            p.SetSeat(carrier, false);
            BeginShow(p);
        }

        // 턱 모서리 (밧줄이 꺾이는 곳). 비우면 기다리는 표식 바로 위 + 도착 높이
        Vector3 LipPoint => ropeLip != null ? ropeLip.position
            : rescueBottom != null && rescueTop != null ? new Vector3(rescueBottom.position.x, rescueTop.position.y, rescueBottom.position.z + 0.5f)
            : transform.position;

        // 벽 쪽 방향 (턱 모서리 → 도착 위치, 수평)
        Vector3 WallDir
        {
            get
            {
                var d = rescueTop != null ? rescueTop.position - LipPoint : Vector3.forward;
                d.y = 0f;
                return d.sqrMagnitude > 0.0001f ? d.normalized : Vector3.forward;
            }
        }

        void UpdateLift()
        {
            if (passenger == null) return;
            if (passenger.IsDead || passenger.Seat != carrier) { Release(); return; }
            liftTime += Time.deltaTime;
            var end = rescueTop.position;
            Vector3 lip = LipPoint, wall = WallDir;
            // 턱 바깥 매달림 줄: 턱 모서리에서 hangOut만큼 벽 반대쪽
            var hangBase = new Vector3(lip.x, liftStart.y, lip.z) - wall * hangOut;
            var hangTop = new Vector3(hangBase.x, lip.y - hangDrop, hangBase.z);
            var face = Quaternion.LookRotation(wall);
            float t = liftTime, rise = RiseSeconds;
            if (t < SnapSeconds)
            {
                // 밧줄을 잡으러 매달림 줄로 붙는다
                float k = Mathf.SmoothStep(0f, 1f, t / SnapSeconds);
                carrier.SetPositionAndRotation(Vector3.Lerp(liftStart, hangBase, k), Quaternion.Slerp(carrier.rotation, face, k));
                return;
            }
            if (t < SnapSeconds + rise)
            {
                // 당길 때마다 쑥 올라갔다 잠깐 멈춘다 (한 번씩 천천히 시작해 천천히 멈춤) + 작은 흔들림
                float k = (t - SnapSeconds) / rise * pullCount;
                float i = Mathf.Floor(k), f = k - i;
                float e = Mathf.Clamp01((i + Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(f * 1.25f))) / pullCount);
                var pos = Vector3.Lerp(hangBase, hangTop, e);
                pos += Vector3.Cross(Vector3.up, wall) * (Mathf.Sin(t * 4.2f) * 0.06f * (1f - e));
                carrier.SetPositionAndRotation(pos, face);
                return;
            }
            float c = (t - SnapSeconds - rise) / climbSeconds;
            if (c < 1f)
            {
                // 턱을 넘어 올라선다: 먼저 위로, 이어서 안쪽으로
                var stand = end;
                float y = Mathf.Lerp(hangTop.y, stand.y, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(c * 1.6f)));
                float h = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((c - 0.4f) / 0.6f));
                var xz = Vector3.Lerp(new Vector3(hangTop.x, 0f, hangTop.z), new Vector3(stand.x, 0f, stand.z), h);
                carrier.SetPositionAndRotation(new Vector3(xz.x, y, xz.z), face);
                return;
            }
            var p = passenger;
            Release();
            p.Teleport(end, rescueTop.rotation);
            SetStage(3);
        }

        void Release()
        {
            if (passenger != null && passenger.Seat == carrier) passenger.SetSeat(null);
            passenger = null;
        }

        void OnDisable()
        {
            Release();
            EndShow();
            if (heldCoil != null) heldCoil.gameObject.SetActive(false);
        }

        // ---------- 연출 (모든 PC) ----------
        PlayerController Nearest(Vector3 pos, PlayerController except)
        {
            PlayerController best = null;
            float bd = float.MaxValue;
            foreach (var p in PlayerController.All)
            {
                if (p == null || p == except || p.IsDead) continue;
                float d = (p.transform.position - pos).sqrMagnitude;
                if (d < bd) { bd = d; best = p; }
            }
            return best;
        }

        void BuildVisuals()
        {
            // 손에 들 뭉치: ropeCoil 겉모습만 복사 (충돌 없음)
            if (ropeCoil != null && heldCoil == null)
            {
                var src = ropeCoil.transform.childCount > 0 ? ropeCoil.transform.GetChild(0).gameObject : ropeCoil;
                var go = Instantiate(src, transform);
                go.name = "Held_RopeCoil";
                foreach (var col in go.GetComponentsInChildren<Collider>(true)) Destroy(col);
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                go.transform.localScale = Vector3.one;
                var b = new Bounds(go.transform.position, Vector3.zero);
                bool first = true;
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds); }
                float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                if (size > 0.001f) go.transform.localScale = Vector3.one * (heldCoilSize / size);
                heldCoil = go.transform;
                go.SetActive(false);
            }
            // 걸린 밧줄: 원기둥 대신 줄로 그린다 (원기둥 재질을 그대로 쓴다)
            if (ropeLine != null && rope == null)
            {
                var mr = ropeLine.GetComponent<Renderer>();
                var go = new GameObject("Rope_Line");
                go.transform.SetParent(transform, false);
                rope = go.AddComponent<LineRenderer>();
                rope.useWorldSpace = true;
                rope.widthMultiplier = ropeWidth;
                rope.numCapVertices = 2;
                rope.numCornerVertices = 2;
                rope.textureMode = LineTextureMode.Tile;
                rope.generateLightingData = true;
                rope.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (mr != null) { rope.sharedMaterial = mr.sharedMaterial; mr.enabled = false; }
                rope.enabled = false;
            }
        }

        void BeginShow(PlayerController p)
        {
            EndShow();
            GameAudio.PlayAt("sfx_s2_rope_pull", p.transform.position, 0.9f, 1f, null, 6f, 45f);
            showPassenger = p;
            showPuller = Nearest(anchor != null ? anchor.position : transform.position, p);
            showTime = 0f;
            showPulls = 0;
            showClimbed = 0;
        }

        void EndShow()
        {
            if (showPassenger != null) showPassenger.ExternalHangPose = false;
            showPassenger = null;
            showPuller = null;
            showTime = -1f;
        }

        void UpdateShow()
        {
            if (showTime < 0f) return;
            if (showPassenger == null || showPassenger.IsDead) { EndShow(); return; }
            showTime += Time.deltaTime;
            float rise = RiseSeconds;
            showPassenger.ExternalHangPose = showTime >= SnapSeconds * 0.5f && showTime < SnapSeconds + rise;
            // 당길 때마다 끄는 사람 동작
            while (showPulls < pullCount && showTime >= SnapSeconds + rise * showPulls / pullCount)
            {
                if (showPuller != null) showPuller.PlayPullUpAnim();
                showPulls++;
            }
            if (showClimbed == 0 && showTime >= SnapSeconds + rise)
            {
                showClimbed = 1;
                showPassenger.ExternalHangPose = false;
                showPassenger.PlayClimbAnim();
            }
            if (showTime >= SnapSeconds + rise + climbSeconds + 0.2f) EndShow();
        }

        void LateUpdate()
        {
            UpdateShow();
            int s = Ready ? Stage : -1;

            // 손에 든 뭉치
            if (heldCoil != null)
            {
                if (s == 1 && (holder == null || holder.IsDead)) holder = Nearest(ropeCoil != null ? ropeCoil.transform.position : transform.position, null);
                bool show = s == 1 && holder != null;
                if (heldCoil.gameObject.activeSelf != show) heldCoil.gameObject.SetActive(show);
                if (show)
                {
                    var rot = holder.transform.rotation;
                    heldCoil.SetPositionAndRotation(holder.RightHandPoint + rot * heldCoilOffset, rot * Quaternion.Euler(0f, 0f, 90f));
                }
            }

            // 걸린 밧줄: 고리 → (끄는 사람 손) → 턱 모서리 → 아래 (매달린 사람 손 또는 바닥 가까이)
            if (rope != null)
            {
                bool show = s >= 2 && anchor != null;
                if (rope.enabled != show) rope.enabled = show;
                if (!show) return;
                ropePoints.Clear();
                Vector3 lip = LipPoint, wall = WallDir;
                Vector3 a = anchor.position + Vector3.up * 0.05f;
                ropePoints.Add(a);
                bool pulling = showTime >= 0f && showClimbed == 0;
                if (pulling && showPuller != null)
                {
                    // 끄는 사람이 고리와 턱 사이(벽 쪽에서 볼 때 고리 앞)에 있으면 그 손을 거쳐 간다
                    var hp = showPuller.RightHandPoint;
                    if (Vector3.Dot(hp - lip, wall) > 0.2f && Vector3.Dot(a - hp, wall) > -0.5f) ropePoints.Add(hp);
                }
                var edge = lip - wall * 0.04f + Vector3.up * 0.04f;
                ropePoints.Add(edge);
                Vector3 bottom;
                if (pulling && showPassenger != null) bottom = showPassenger.RightHandPoint;
                else
                {
                    float floorY = rescueBottom != null ? rescueBottom.position.y : edge.y - 6f;
                    bottom = new Vector3(edge.x, floorY + 0.15f, edge.z) - wall * 0.02f;
                }
                // 늘어진 부분은 살짝 처지게 (가운데 하나)
                var mid = Vector3.Lerp(edge, bottom, 0.5f) - wall * (pulling ? 0.03f : 0.08f);
                ropePoints.Add(mid);
                ropePoints.Add(bottom);
                rope.positionCount = ropePoints.Count;
                for (int i = 0; i < ropePoints.Count; i++) rope.SetPosition(i, ropePoints[i]);
            }
        }

        // 상호작용 표시 UI가 있으면 E 안내는 그쪽이 띄운다. 동료 기다림 안내는 계속 글자로
        void OnGUI()
        {
            if (string.IsNullOrEmpty(prompt)) return;
            if (promptUsable && InteractPrompt.HasUi) return;
            var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 20 };
            GUI.Label(new Rect(0, Screen.height * 0.65f, Screen.width, 30), prompt, style);
        }
    }
}
