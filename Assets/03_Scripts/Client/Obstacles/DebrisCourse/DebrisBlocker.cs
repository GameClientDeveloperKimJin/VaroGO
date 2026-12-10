using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    // Stage2 Z7 대피 홈 입구의 투명 벽: 굴러오는 물건만 막고 사람은 지나간다 (5단계 평가 1회차, 사용자 결정 2026-12-02).
    // 캐릭터 충돌체와의 충돌만 끈다(Physics.IgnoreCollision). 카메라 가림 판정에 걸리지 않게 Ignore Raycast 층에 둔다.
    // 캐릭터는 네트워크로 늦게 생기므로 잠깐마다 새 캐릭터를 찾아 끈다.
    [RequireComponent(typeof(Collider))]
    public class DebrisBlocker : MonoBehaviour
    {
        Collider[] mine;
        readonly HashSet<Collider> ignored = new HashSet<Collider>();
        float nextScan;

        void Awake()
        {
            mine = GetComponents<Collider>();
            gameObject.layer = 2; // Ignore Raycast
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
        }

        // 꺼졌다 켜지면(대피 홈 배치 바꾸기, 2026-12-10) Unity가 충돌 무시를 풀어 버린다 → 기억을 지우고 다시 건다
        void OnEnable() { ignored.Clear(); nextScan = 0f; }

        void Update()
        {
            if (Time.time < nextScan) return;
            nextScan = Time.time + 0.5f;
            foreach (var p in PlayerController.All)
            {
                if (p == null) continue;
                foreach (var c in p.GetComponentsInChildren<Collider>(true))
                {
                    if (c == null || ignored.Contains(c)) continue;
                    foreach (var m in mine) Physics.IgnoreCollision(m, c, true);
                    ignored.Add(c);
                }
            }
            ignored.RemoveWhere(c => c == null);
        }
    }
}
