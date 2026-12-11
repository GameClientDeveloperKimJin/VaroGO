using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // [임시 진단] 참가자(비방장) PC에서 발판을 밟을 때 낙하(Fall) 애니가 살짝 보이는 버그 측정용 (2026-12-11).
    // 내 캐릭터가 바닥 가까이(0.6m 안)에서 낙하 계열 애니를 틀면 콘솔에 [FallDiag] 한 줄을 남긴다.
    // 원인 찾으면 이 파일과 UpdateAnimator의 FallDiagTick() 호출을 지운다.
    public partial class PlayerController
    {
        static readonly int FallStateHash = Animator.StringToHash("Base Layer.Fall");
        static readonly int RunFallStateHash = Animator.StringToHash("Base Layer.RunFall");
        static readonly int FallLoopStateHash = Animator.StringToHash("Base Layer.FallLoop");

        int diagFrame = -1;
        int diagTicksThisFrame;
        bool diagLogged;
        float diagAirSince = float.NegativeInfinity;
        bool diagWasGrounded = true;

        void FallDiagTick()
        {
            if (!IsLocal || animator == null || !animator.isActiveAndEnabled) return;
            if (Time.frameCount != diagFrame) { diagFrame = Time.frameCount; diagTicksThisFrame = 0; }
            diagTicksThisFrame++;

            if (diagWasGrounded && !grounded) diagAirSince = simTime;
            diagWasGrounded = grounded;
            if (grounded) { diagLogged = false; return; }

            var st = animator.GetCurrentAnimatorStateInfo(0);
            var next = animator.GetNextAnimatorStateInfo(0);
            bool fallNow = IsFallState(st.fullPathHash) || (animator.IsInTransition(0) && IsFallState(next.fullPathHash));
            if (!fallNow || diagLogged) return;

            Vector3 feet = transform.position + cc.center - Vector3.up * (cc.height * 0.5f - cc.radius);
            float dist = -1f;
            string under = "-";
            if (Physics.SphereCast(feet, cc.radius * 0.9f, Vector3.down, out RaycastHit hit, 3f, ~0, QueryTriggerInteraction.Ignore))
            {
                dist = hit.distance - cc.radius * 0.1f;
                under = hit.collider.name;
            }
            if (dist < 0f || dist > 0.6f) return; // 진짜 높은 곳 낙하는 기록하지 않는다
            diagLogged = true;
            Debug.Log($"[FallDiag] role={Role} online={GameServices.IsOnline} t={simTime:F2} air={simTime - diagAirSince:F2}s " +
                      $"jumping={jumping} vv={verticalVelocity:F2} pos.y={transform.position.y:F3} groundDist={dist:F3} under={under} " +
                      $"ticksThisFrame={diagTicksThisFrame} dt={Time.deltaTime * 1000f:F1}ms state={(st.fullPathHash == FallStateHash ? "Fall" : st.fullPathHash == RunFallStateHash ? "RunFall" : st.fullPathHash == FallLoopStateHash ? "FallLoop" : "other→fall")}");
        }

        static bool IsFallState(int h) => h == FallStateHash || h == RunFallStateHash || h == FallLoopStateHash;
    }
}
