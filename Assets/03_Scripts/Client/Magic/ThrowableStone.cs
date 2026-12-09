using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // P18: 줍고 던지는 돌멩이 (활 대신). E로 줍고 E로 카메라 방향으로 던진다.
    // 숨겨진 발판(RevealablePlatform)에 맞으면 그 발판이 잠시 보인다.
    // 돌이 박히는 발판(StoneStickPlatform)에 맞으면 발판이 계속 보이고 돌은 그 자리에 붙는다 (다시 못 주움).
    // 줍기·들기·물리 권한은 공통 바탕 CarryItem (2026-12-09 일반화). 여기는 돌만의 발판 드러내기
    public class ThrowableStone : CarryItem
    {
        bool stuck; // 권한 PC: 지금 발판에 붙어 물리를 멈춘 상태
        float stuckAt = float.NegativeInfinity;

        // 드러난 "돌이 박히는 발판"에 붙어 있는가 (모든 PC에서 같은 답)
        public bool Stuck => StickToPlatforms && Holder == PlayerRole.None && StoneStickPlatform.AnyHolds(transform.position, radius);
        public override bool Locked => Stuck;
        protected override bool Frozen => stuck;

        protected override bool UpdateGrounded()
        {
            if (State != null && State.HasAuthority)
            {
                // 붙음 상태를 규칙과 맞춘다: 방장이 바뀌었거나(늦게 권한 받음) 구역 리셋으로 발판이 숨으면 풀린다
                // 붙인 직후 잠깐은 발판 켜짐이 상태에 반영되기를 기다린다
                bool should = Stuck || (stuck && Time.time - stuckAt < 0.5f);
                if (should != stuck) { stuck = should; if (stuck) stuckAt = Time.time; ApplyPhysics(); }
            }
            return !stuck;
        }

        // 이 속도(m/초)보다 느리게 닿으면 발판을 드러내지 않는다.
        // 놓여 있던 돌이 숨는 발판(트리거)과 겹쳐 다시 드러내는 것을 막는다. 던지기·밀기만 인정
        const float MinRevealSpeed = 1.5f;

        void OnCollisionEnter(Collision collision) => TryReveal(collision.collider, collision.relativeVelocity.magnitude);

        // 숨겨진 발판이 통과형(트리거)일 때
        void OnTriggerEnter(Collider other) => TryReveal(other, rb != null ? rb.linearVelocity.magnitude : 0f);

        void TryReveal(Collider other, float speed)
        {
            if (Holder != PlayerRole.None || State == null || !State.HasAuthority || stuck) return;
            if (speed < MinRevealSpeed) return;
            GameAudio.PlayAtEvery(this, 0.4f, "sfx_s1_stone_hit", transform.position, 0.9f);
            var platform = other.GetComponentInParent<RevealablePlatform>();
            if (platform != null) platform.Reveal(lastHolder);
            // KJ 2026-12-03: 돌은 어떤 발판에도 붙지 않는다 (돌이 박히는 발판도 드러나기만 하고 돌은 튕겨 나감)
            if (StickToPlatforms)
            {
                var sticky = StoneStickPlatform.Of(other);
                if (sticky != null) StickTo(sticky, other);
            }
        }

        // 돌이 '돌이 박히는 발판'에 붙는 기능. 꺼 두면 그 발판도 숨겨진 발판처럼 드러나기만 한다
        const bool StickToPlatforms = false;

        // 권한 PC: 맞은 자리에 붙인다. 물리를 멈추고 위치는 NetworkTransform으로 다른 PC에 전달된다
        void StickTo(StoneStickPlatform sticky, Collider hit)
        {
            Vector3 p = sticky.SnapPoint(hit, transform.position, radius);
            rb.linearVelocity = rb.angularVelocity = Vector3.zero;
            stuck = true;
            stuckAt = Time.time;
            ApplyPhysics();
            rb.position = p;
            transform.position = p;
        }
    }
}
