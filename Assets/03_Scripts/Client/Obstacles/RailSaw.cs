using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z6 레일 톱날. 레일을 따라 좌우로 오가며 돈다 (시간 함수 → 두 PC가 같은 자리, 동기화 없음).
    // 닿으면 닿은 사람만 사망하고 체크포인트에서 부활한다 (사용자 결정 2026-12-02, 시제품대로). 판정은 각 PC가 자기 캐릭터만.
    // 출처: 기획자 시제품 Z6Course의 톱 계산 (2026-12-02).
    public class RailSaw : MonoBehaviour
    {
        [Tooltip("가운데에서 한쪽 끝까지 거리 (m)")]
        [SerializeField] float travel = 5f;
        [Tooltip("오가는 빠르기 (라디안/초). 1.0이면 한 번 왕복에 약 6.3초 (0.8이면 7.9초)")]
        [SerializeField] float speed = 1.0f; // 2026-12-11 0.8 → 1.0 (사용자: 조금 더 빠르게)
        [Tooltip("시작 어긋남 (라디안). 톱마다 다르게")]
        [SerializeField] float phase;
        [Tooltip("도는 빠르기 (도/초)")]
        [SerializeField] float spinDegrees = 130f;
        [Tooltip("캐릭터 가슴에서 톱 가운데까지 이 거리 안이면 사망 (m)")]
        [SerializeField] float hitRadius = 1.5f;

        Vector3 home;
        Quaternion homeRot;

        void Awake()
        {
            home = transform.position;
            homeRot = transform.rotation;
        }

        void Update()
        {
            float t = GameServices.Clock != null ? (float)GameServices.Clock.Now : 0f;
            transform.position = home + Vector3.right * Mathf.Sin(t * speed + phase) * travel;
            transform.rotation = homeRot * Quaternion.Euler(0f, 0f, t * spinDegrees);

            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal || p.IsDead || p.IsSeated) continue;
                if (Vector3.Distance(p.transform.position + Vector3.up * 0.9f, transform.position) >= hitRadius) continue;
                var respawn = p.GetComponent<PlayerRespawn>();
                GameAudio.PlayAt("sfx_s2_saw_hit", transform.position, 0.9f, 1f, null, 4f, 35f);
                if (respawn != null) { respawn.Kill(); Debug.Log($"[Z6] 톱날 사망 {p.Role}"); }
            }
        }
    }
}
