using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// Stage2 Z3 불화살 발사대 (2026-12-09). 벽에 붙어 앞(파란 축)으로 일직선 불화살을 쏜다.
    /// 공유 시계(GameServices.Clock) + 어긋남(phase)으로 시간이 정해져 두 PC가 같은 때 같은 자리에 쏜다 (동기화 없음, LavaArc와 같은 방식).
    /// - 쏘기 전 warnSeconds 동안 예고(warnObject)를 켠다.
    /// - 들려 있는 방패 판(CarryShield.BlocksSegment)을 지나면 거기서 멈춘다.
    /// - 맞은 사람은 기절(PlayerController.ProjectileHit). 판정은 맞은 사람의 PC.
    /// - stopState(Z3Armory)가 켜지면(방패가 꽂히면) 더 쏘지 않는다.
    /// </summary>
    public class ArrowLauncher : MonoBehaviour
    {
        [Tooltip("날아가는 화살 (자식). 앞(파란 축)이 날아가는 방향")]
        [SerializeField] Transform arrow;
        [Tooltip("쏘기 전에 켜지는 예고 (빛나는 발사구 등). 비우면 생략")]
        [SerializeField] GameObject warnObject;
        [Tooltip("화살이 방패에 막힐 때 그 자리에 잠깐 켜는 연출 (없으면 생략)")]
        [SerializeField] GameObject blockFx;
        [Tooltip("화살이 벽·상자에 닿거나 끝까지 갔을 때 그 자리에서 잠깐 켜는 연출 (없어도 됨)")]
        [SerializeField] GameObject impactFx;

        [Header("시간")]
        [Tooltip("한 번 쏘는 주기 (초)")]
        [SerializeField] float period = 6f;
        [Tooltip("다른 발사대와 차례를 어긋나게 하는 값 (초)")]
        [SerializeField] float phase;
        [Tooltip("쏘기 전 예고 시간 (초)")]
        [SerializeField] float warnSeconds = 0.8f;

        [Header("화살")]
        [Tooltip("날아가는 빠르기 (m/s)")]
        [SerializeField] float speed = 15f;
        [Tooltip("날아가는 거리 = 맞은편 벽까지 (m)")]
        [SerializeField] float range = 50f;
        [Tooltip("캐릭터 몸(발~머리 선)에서 이 거리 안이면 맞음 (m)")]
        [SerializeField] float hitRadius = 0.45f;

        [Header("멈춤")]
        [Tooltip("켜지면 더 쏘지 않는 스위치 상태 (Z3Armory: 방패가 꽂히면 켜짐)")]
        [SerializeField] GameObject stopState;

        ISwitchState stop;
        bool stopResolved;
        Vector3 previous;
        int lastCycle = int.MinValue;
        int blockedCycle = int.MinValue;
        int hitCycle = int.MinValue;
        bool wasFlying;
        float blockFxUntil, impactFxUntil;
        Light warnLight; float warnLightBase;
        Light arrowLight;
        Renderer[] arrowRenderers;
        ParticleSystem[] arrowFx;
        TrailRenderer trail;
        readonly List<CarryShield> shields = new List<CarryShield>();

        public float Period => period;
        public float Phase => phase;
        public float WarnSeconds => warnSeconds;
        public float Speed => speed;
        public float Range => range;
        public float HitRadius => hitRadius;
        public bool IsStopped => Stopped;

        void Awake()
        {
            if (arrow != null)
            {
                // 숨길 때는 화살 겉모습(메시)만 끈다: 불꽃 입자·꼬리는 월드에 남아 자연스럽게 사라진다 (2026-12-09 효과 개선)
                var list = new List<Renderer>();
                foreach (var r in arrow.GetComponentsInChildren<Renderer>(true))
                    if (!(r is ParticleSystemRenderer) && !(r is TrailRenderer)) list.Add(r);
                arrowRenderers = list.ToArray();
                arrowFx = arrow.GetComponentsInChildren<ParticleSystem>(true);
                trail = arrow.GetComponentInChildren<TrailRenderer>(true);
                arrowLight = arrow.GetComponentInChildren<Light>(true);
                arrow.gameObject.SetActive(true);
                HideArrow();
            }
            if (warnObject != null)
            {
                warnLight = warnObject.GetComponentInChildren<Light>(true);
                if (warnLight != null) warnLightBase = warnLight.intensity;
                warnObject.SetActive(false);
            }
            if (blockFx != null) blockFx.SetActive(false);
            if (impactFx != null) impactFx.SetActive(false);
        }

        bool Stopped
        {
            get
            {
                if (!stopResolved && stopState != null)
                {
                    stopResolved = true;
                    stop = SwitchStates.Resolve(stopState, null, this);
                }
                return stop != null && stop.IsOn;
            }
        }

        Vector3 Origin => transform.position;
        Vector3 Dir => transform.forward;
        float FlightSeconds => range / Mathf.Max(0.1f, speed);

        void SetFlying(bool on)
        {
            if (arrow == null) return;
            if (on)
            {
                foreach (var r in arrowRenderers) if (r != null) r.enabled = true;
                if (arrowLight != null) arrowLight.enabled = true;
                if (trail != null) { trail.Clear(); trail.emitting = true; }
                foreach (var ps in arrowFx) { ps.Clear(true); ps.Play(true); }
            }
            else HideArrow();
        }

        void HideArrow()
        {
            if (arrowRenderers != null) foreach (var r in arrowRenderers) if (r != null) r.enabled = false;
            if (arrowLight != null) arrowLight.enabled = false;
            if (trail != null) trail.emitting = false;
            if (arrowFx != null) foreach (var ps in arrowFx) if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        // 연출 한 번 켜기 (껐다 켜서 입자를 처음부터)
        static void PlayFx(GameObject fx, Vector3 at, ref float until, float seconds)
        {
            if (fx == null) return;
            fx.transform.position = at;
            fx.SetActive(false);
            fx.SetActive(true);
            until = Time.time + seconds;
        }

        void OnDisable()
        {
            // 꺼지면 날던 화살·예고 빛을 거둔다 (시험용으로 끌 때 화살이 공중에 멈춰 남지 않게)
            if (warnObject != null) warnObject.SetActive(false);
            if (wasFlying) { SetFlying(false); wasFlying = false; }
        }

        void Update()
        {
            if (blockFx != null && blockFx.activeSelf && Time.time > blockFxUntil) blockFx.SetActive(false);
            if (impactFx != null && impactFx.activeSelf && Time.time > impactFxUntil) impactFx.SetActive(false);
            if (GameServices.Clock == null || Stopped)
            {
                if (warnObject != null && warnObject.activeSelf) warnObject.SetActive(false);
                if (wasFlying) { SetFlying(false); wasFlying = false; }
                return;
            }

            double t = GameServices.Clock.Now + phase;
            int cycle = (int)System.Math.Floor(t / period);
            float local = (float)(t - (double)cycle * period);
            bool warn = local < warnSeconds;
            bool flying = local >= warnSeconds && local < warnSeconds + FlightSeconds
                && cycle != blockedCycle && cycle != hitCycle;
            if (warnObject != null && warnObject.activeSelf != warn) warnObject.SetActive(warn);
            if (warn && warnLight != null) warnLight.intensity = warnLightBase * Mathf.Clamp01(local / Mathf.Max(0.05f, warnSeconds)); // 예고 빛이 차오른다

            if (!flying)
            {
                // 끝까지 날아가 사라질 때 그 자리에서 작게 터진다 (막히거나 맞은 화살은 이미 처리됨)
                if (wasFlying && cycle == lastCycle && local >= warnSeconds + FlightSeconds)
                    PlayFx(impactFx, Origin + Dir * range, ref impactFxUntil, 0.8f);
                if (wasFlying) SetFlying(false);
                wasFlying = false;
                lastCycle = cycle;
                return;
            }

            Vector3 p = Origin + Dir * (speed * (local - warnSeconds));
            bool started = !wasFlying || cycle != lastCycle;
            if (started) previous = Origin;
            if (arrow != null) arrow.SetPositionAndRotation(p, Quaternion.LookRotation(Dir));
            if (started) SetFlying(true);
            wasFlying = true;
            lastCycle = cycle;

            // 방패 판에 막힘 (모든 PC가 같은 계산). 쌓은 상자·벽에 닿아도 멈춘다
            bool byShield = TryBlock(previous, p, out var blockedAt, out var blocker);
            if (byShield || HitsSolid(previous, p, out blockedAt))
            {
                if (byShield) Debug.Log($"[Z3] 불화살 {name} 방패에 막힘 (방패={blocker.Holder}) 위치=({blockedAt.x:F1}, {blockedAt.z:F1})");
                blockedCycle = cycle;
                SetFlying(false);
                wasFlying = false;
                if (byShield) PlayFx(blockFx, blockedAt, ref blockFxUntil, 0.9f);
                else PlayFx(impactFx != null ? impactFx : blockFx, blockedAt, ref impactFxUntil, 0.8f);
                return;
            }

            // 맞음: 판정은 그 캐릭터를 조종하는 PC (ProjectileHit가 아니면 무시)
            Vector3 d = p - previous;
            foreach (var actor in PlayerController.All)
            {
                if (actor == null || actor.IsDead || actor.IsSeated || !actor.IsLocal) continue;
                if (SegmentDistance(previous, p, actor.transform.position + Vector3.up * 0.3f, actor.transform.position + Vector3.up * 1.5f) > hitRadius) continue;
                int r = actor.ProjectileHit();
                if (r == 0) continue;
                Debug.Log($"[Z3] 불화살 {name} → {actor.Role} 맞음 ({(r == 1 ? "기절" : "체크포인트")})");
                hitCycle = cycle; // 맞힌 화살은 내 화면에서 사라진다
                SetFlying(false);
                wasFlying = false;
                return;
            }
            previous = p;
        }

        bool TryBlock(Vector3 a, Vector3 b, out Vector3 at, out CarryShield by)
        {
            at = default;
            by = null;
            shields.Clear();
            foreach (var it in CarryItem.All)
                if (it is CarryShield s) shields.Add(s);
            float best = float.PositiveInfinity;
            foreach (var s in shields)
            {
                if (!s.BlocksSegment(a, b, out var h)) continue;
                float dist = (h - a).sqrMagnitude;
                if (dist < best) { best = dist; at = h; by = s; }
            }
            return best < float.PositiveInfinity;
        }

        readonly RaycastHit[] solidHits = new RaycastHit[8];

        // 캐릭터가 아닌 단단한 물체 (상자·벽). 발사대 자기 충돌체는 뺀다
        bool HitsSolid(Vector3 a, Vector3 b, out Vector3 at)
        {
            at = default;
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 0.0001f) return false;
            int n = Physics.RaycastNonAlloc(a, d / len, solidHits, len, ~0, QueryTriggerInteraction.Ignore);
            float best = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                var c = solidHits[i].collider;
                if (c == null || c is CharacterController || c.transform.IsChildOf(transform)) continue;
                if (solidHits[i].distance < best) { best = solidHits[i].distance; at = solidHits[i].point; }
            }
            return best < float.PositiveInfinity;
        }

        // 두 선분 사이 가장 가까운 거리 (화살 이동 구간 ↔ 캐릭터 발~머리)
        static float SegmentDistance(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
        {
            Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            float s, t;
            if (a <= 1e-6f && e <= 1e-6f) return (p1 - p2).magnitude;
            if (a <= 1e-6f) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= 1e-6f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float b = Vector3.Dot(d1, d2), denom = a * e - b * b;
                    s = denom > 1e-6f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }
            return ((p1 + d1 * s) - (p2 + d2 * t)).magnitude;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.4f, 0.1f);
            Gizmos.DrawLine(transform.position, transform.position + transform.forward * range);
            Gizmos.DrawWireSphere(transform.position + transform.forward * range, hitRadius);
        }
    }
}
