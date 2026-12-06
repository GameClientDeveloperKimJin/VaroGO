using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// 물 위에 떠 있는 장식(수련잎·꽃·통나무·나뭇가지·난파선 조각 등)을 물결에 맞춰 살짝 움직인다. 보기만 하는 연출, 각 PC 따로.
    /// 이 오브젝트의 자식마다: 위아래로 둥실(Bob) + 좌우로 살짝 기울기(Tilt) + 천천히 제자리 돌기(Spin) + 처음 자리 주변을 천천히 떠돌기(Drift).
    /// 자식마다 박자가 달라 같이 움직이지 않는다. 충돌체는 건드리지 않는다(장식에는 충돌체를 두지 않는 것을 권장).
    /// 카메라에서 멀면 움직임을 쉰다.
    /// </summary>
    public class FloatingDecor : MonoBehaviour
    {
        [Tooltip("위아래로 둥실 움직이는 높이 (m)")]
        [SerializeField, Min(0f)] float bob = 0.12f;
        [Tooltip("둥실 빠르기 (초당 번)")]
        [SerializeField, Min(0f)] float bobSpeed = 0.35f;
        [Tooltip("물결에 기우는 각도 (도)")]
        [SerializeField, Min(0f)] float tilt = 4f;
        [Tooltip("제자리에서 천천히 도는 빠르기 (도/초, 자식마다 ± 무작위)")]
        [SerializeField, Min(0f)] float spin = 3f;
        [Tooltip("처음 자리 주변을 떠도는 반경 (m)")]
        [SerializeField, Min(0f)] float drift = 0.8f;
        [Tooltip("떠도는 한 바퀴 시간 (초)")]
        [SerializeField, Min(1f)] float driftPeriod = 40f;
        [Tooltip("카메라가 이 거리(m)보다 멀면 움직이지 않는다")]
        [SerializeField, Min(10f)] float activeDistance = 160f;
        [Tooltip("이 이름이 들어간 자식은 움직이지 않는다 (예: 바닥에 박힌 돛대)")]
        [SerializeField] string staticNameContains = "_Static";

        sealed class Item { public Transform t; public Vector3 pos; public Quaternion rot; public float phase, spinDir, scale; }
        readonly List<Item> items = new List<Item>();
        Bounds area;

        void Start()
        {
            foreach (Transform c in transform)
            {
                if (!string.IsNullOrEmpty(staticNameContains) && c.name.Contains(staticNameContains)) continue;
                var h = (uint)c.GetInstanceID() * 2654435761u; // 자식마다 다른 박자
                items.Add(new Item
                {
                    t = c, pos = c.localPosition, rot = c.localRotation,
                    phase = (h % 1000) / 1000f * 100f,
                    spinDir = (h & 1) == 0 ? 1f : -1f,
                    scale = 0.6f + (h % 7) / 10f, // 큰 것(통나무·배)은 덜 움직이게 자식 크기와 상관없이 약간 섞음
                });
            }
            area = new Bounds(transform.position, Vector3.zero);
            foreach (var r in GetComponentsInChildren<Renderer>()) area.Encapsulate(r.bounds);
        }

        void Update()
        {
            var cam = Camera.main;
            if (cam != null && area.SqrDistance(cam.transform.position) > activeDistance * activeDistance) return;
            float time = Time.time;
            foreach (var it in items)
            {
                if (it.t == null) continue;
                float ph = time + it.phase;
                float w = Mathf.PI * 2f;
                var d = new Vector3(Mathf.Cos(ph * w / driftPeriod), 0f, Mathf.Sin(ph * w / driftPeriod * 0.7f)) * (drift * it.scale);
                var p = it.pos + d + Vector3.up * (Mathf.Sin(ph * bobSpeed * w) * bob);
                var r = it.rot
                        * Quaternion.AngleAxis(ph * spin * it.spinDir, Vector3.up)
                        * Quaternion.Euler(Mathf.Sin(ph * bobSpeed * w * 0.9f) * tilt, 0f, Mathf.Cos(ph * bobSpeed * w * 0.7f) * tilt);
                it.t.localPosition = p;
                it.t.localRotation = r;
            }
        }
    }
}
