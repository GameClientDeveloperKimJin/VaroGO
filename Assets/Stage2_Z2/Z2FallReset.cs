using UnityEngine;
using VaroGO.Client;
using VaroGO.Shared;
namespace HiddenPath.Stage2Z2
{
    public class Z2FallReset:MonoBehaviour
    {
        public Z2Sequence sequence;
        void OnTriggerEnter(Collider other)
        {
            var p=other.GetComponentInParent<PlayerController>();if(!p||!p.IsLocal||p.IsDead)return;
            // 리셋 요청은 Z2Sequence가 죽음을 보고 한다 (Z2 안에서 죽으면 언제나 — 2026-12-09)
            GameAudio.Play2D("sfx_s2_z2_reset",.9f);
            p.Die();
        }
    }
}
