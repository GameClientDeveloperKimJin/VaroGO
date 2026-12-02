using UnityEngine;
using UnityEngine.Rendering;

namespace VaroGO.Client
{
    // 구역 분위기 후처리(색감·블룸): 카메라가 구역 상자 안에 있으면 이 Volume을 켜고, 밖으로 나가면 blend(m)에 걸쳐 부드럽게 끈다.
    // 상자 트리거 충돌체를 쓰지 않는다 — 이 프로젝트는 모든 레이어가 충돌하고 레이 판정이 트리거도 맞히므로(카메라 벽 피하기 등) 큰 트리거를 두면 위험하다.
    // 각 PC가 자기 카메라 기준으로 계산한다(동기화 없음). Stage2 Z5~Z8 (2026-12-02)
    [RequireComponent(typeof(Volume))]
    public class ZoneVolume : MonoBehaviour
    {
        [Tooltip("구역 상자 (월드 좌표)")]
        [SerializeField] Bounds area = new Bounds(Vector3.zero, Vector3.one * 10f);
        [Tooltip("상자 밖으로 이 거리(m)만큼 나가면 완전히 꺼진다")]
        [SerializeField] float blend = 4f;

        Volume volume;
        Camera cam;

        public void Configure(Bounds worldArea, float blendDistance) { area = worldArea; blend = blendDistance; }

        void Awake()
        {
            volume = GetComponent<Volume>();
            volume.isGlobal = true;
            volume.weight = 0f;
        }

        void LateUpdate()
        {
            if (cam == null || !cam.isActiveAndEnabled) { cam = Camera.main; if (cam == null) return; }
            float d = Mathf.Sqrt(area.SqrDistance(cam.transform.position));
            volume.weight = 1f - Mathf.Clamp01(d / Mathf.Max(0.01f, blend));
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.6f, 0.8f, 1f, 0.6f);
            Gizmos.DrawWireCube(area.center, area.size);
        }
    }
}
