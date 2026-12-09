using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z6 협곡을 가로지르는 용암탄. 한쪽 벽에서 예고 표시 → 포물선으로 반대편까지 날아간다. 주기마다 방향이 바뀐다.
    // 시간 함수라 두 PC가 같은 자리 (동기화 없음). 맞으면 화상(PlayerBurn).
    // 출처: 기획자 시제품 Assets/Stage2_Z6/Z6LavaArc.cs (2026-12-02). 원래는 즉사 → PDF대로 화상 (사용자 결정 2026-12-02).
    public class LavaArc : MonoBehaviour
    {
        [SerializeField] Transform projectile;
        [SerializeField] Transform warning;
        [Tooltip("왼쪽 끝 (이 오브젝트 기준)")]
        [SerializeField] Vector3 left;
        [Tooltip("오른쪽 끝 (이 오브젝트 기준)")]
        [SerializeField] Vector3 right;
        [Tooltip("한 번 쏘는 주기 (초)")]
        [SerializeField] float period = 7f;
        [SerializeField] float phase;
        [Tooltip("예고 표시 시간 (초)")]
        [SerializeField] float warnSeconds = 1.1f;
        [Tooltip("예고 원판을 발사 지점보다 이만큼 위에 띄운다 (m). 발사 지점이 용암 높이라 그네에서 안 보여서 (5단계 평가 1회차)")]
        [SerializeField] float warningLift = 6.5f;
        [Tooltip("날아가는 시간 (초)")]
        [SerializeField] float flightSeconds = 2.5f;
        [Tooltip("포물선 꼭대기 높이 (m)")]
        [SerializeField] float arcHeight = 8f;
        [Tooltip("캐릭터 가슴에서 이 거리 안이면 맞음 (m)")]
        [SerializeField] float hitRadius = 1.05f;

        [Header("화상")]
        [Tooltip("밀려나는 수평 빠르기 (m/s)")]
        [SerializeField] float burnSpeed = 6f;
        [Tooltip("튀어 오르는 빠르기 (m/s)")]
        [SerializeField] float burnUp = 5f;
        [Tooltip("조작할 수 없는 시간 (초)")]
        [SerializeField] float burnLockSeconds = 0.8f;
        [Tooltip("다시 맞지 않는 시간 (초)")]
        [SerializeField] float burnImmuneSeconds = 1.5f;
        [Tooltip("화상 불꽃 연출 (없으면 생략)")]
        [SerializeField] GameObject burnFx;

        Vector3 previous;
        int lastCycle = -1;
        bool wasActive;
        TrailRenderer trail;

        // 용암탄 겉모습: 몸통(projectile의 렌더러)과 자식 파티클(불꽃 꼬리·연기·불씨).
        // 날아가기가 끝나면 몸통만 숨기고 파티클은 방출만 멈춰, 남은 꼬리가 자연스럽게 사라진 뒤 끈다
        ParticleSystem[] fx;
        Renderer body;

        void Awake()
        {
            if (!projectile) return;
            trail = projectile.GetComponent<TrailRenderer>();
            body = projectile.GetComponent<Renderer>();
            fx = projectile.GetComponentsInChildren<ParticleSystem>(true);
        }

        void SetFlying(bool on)
        {
            if (on)
            {
                projectile.gameObject.SetActive(true);
                if (body) body.enabled = true;
                if (trail) trail.emitting = true;
                foreach (var ps in fx) { ps.Clear(true); ps.Play(true); }
            }
            else
            {
                if (body) body.enabled = false;
                if (trail) trail.emitting = false;
                foreach (var ps in fx) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
        }

        bool AnyParticleAlive()
        {
            foreach (var ps in fx) if (ps.IsAlive(true)) return true;
            return false;
        }

        Vector3 L => transform.TransformPoint(left);
        Vector3 R => transform.TransformPoint(right);

        public Vector3 Sample(float u, bool forward) =>
            Vector3.Lerp(forward ? L : R, forward ? R : L, u) + Vector3.up * (4f * arcHeight * u * (1f - u));

        void Update()
        {
            float t = (GameServices.Clock != null ? (float)GameServices.Clock.Now : 0f) + phase;
            int cycle = Mathf.FloorToInt(t / period);
            float local = Mathf.Repeat(t, period);
            bool forward = cycle % 2 == 0;
            bool active = local >= warnSeconds && local < warnSeconds + flightSeconds;
            if (warning)
            {
                warning.gameObject.SetActive(local < warnSeconds);
                warning.position = (forward ? L : R) + Vector3.up * warningLift;
                // 원판을 세워 입구 쪽(-z)을 보게 한다: 그네 위·입구에서 둥글게 보이도록 (평가 3회차: 수평이면 납작한 선으로 보임)
                if (warningLift > 0.01f) warning.rotation = Quaternion.FromToRotation(Vector3.up, Vector3.back);
            }
            if (projectile && !active && projectile.gameObject.activeSelf)
            {
                if (wasActive) SetFlying(false);
                if (!AnyParticleAlive()) projectile.gameObject.SetActive(false);
            }
            if (active && projectile)
            {
                Vector3 p = Sample((local - warnSeconds) / flightSeconds, forward);
                bool started = !wasActive || cycle != lastCycle || !projectile.gameObject.activeSelf;
                if (started) previous = p;
                projectile.position = p;
                // 자리를 옮긴 뒤에 켜고 지운다 → 지난번 끝 지점에서 새 시작 지점까지 꼬리가 그어지지 않는다
                if (started)
                {
                    SetFlying(true); if (trail) trail.Clear();
                    GameAudio.PlayAt("sfx_s2_lava_eruption", p, 0.9f, 1f, null, 6f, 60f); // 분출
                }
                Vector3 d = p - previous;
                foreach (var actor in PlayerController.All)
                {
                    if (actor == null || actor.IsDead || actor.IsSeated) continue;
                    Vector3 chest = actor.transform.position + Vector3.up * 0.9f;
                    float u = Mathf.Clamp01(Vector3.Dot(chest - previous, d) / Mathf.Max(d.sqrMagnitude, 0.0001f));
                    if (Vector3.Distance(chest, previous + d * u) < hitRadius)
                        PlayerBurn.Apply(actor, burnSpeed, burnUp, burnLockSeconds, burnImmuneSeconds, burnFx);
                }
                previous = p;
            }
            wasActive = active;
            lastCycle = cycle;
        }
    }
}
