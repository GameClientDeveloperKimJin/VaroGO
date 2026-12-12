using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // 기절 (Stage2 Z7 롤러, 사용자 결정 2026-12-04).
    // 묶임(bound)의 한 종류라 입력 잠금·동기화(Bound)·"둘 다 묶이면 체크포인트"를 그대로 쓴다.
    // 다른 점: 파트너가 A/D가 아니라 E로 매달림 구출 QTE를 열어 깨운다. 기절 중 또 맞으면 이 사람만 체크포인트로 돌아간다.
    // 판정은 맞은 사람 PC에서 한다. 상대 화면은 NetPlayer.Stunned로 안다.
    public partial class PlayerController
    {
        bool stunned;
        bool remoteStunned;
        GameObject stunFxInstance;
        /// <summary>둘 다 기절해 체크포인트로 돌아가는 순간 (이 PC의 로컬 플레이어). Z7 대피 홈 배치 바꾸기에 쓴다 (2026-12-10)</summary>
        public static event System.Action<PlayerController> BothStunnedReset;
        bool bothStunLatched;   // 둘 다 기절한 것을 한 번이라도 봄 → 파트너 상태와 상관없이 곧 체크포인트로
        float bothStunFor;

        /// <summary>기절 중 (로컬·원격 모두)</summary>
        public bool IsStunned => Simulated ? bound && stunned : remoteStunned;
        /// <summary>이 PC가 판정하는 기절 (NetPlayer가 올린다)</summary>
        public bool IsStunnedLocal => bound && stunned;

        public void SetRemoteStunned(bool value)
        {
            if (Simulated) return;
            remoteStunned = value;
        }

        /// <summary>롤러에 맞음. 0 = 무시, 1 = 기절, 2 = 체크포인트로 (기절 중 또 맞음)</summary>
        public int RollerHit()
        {
            if (!Simulated || dead || seat != null) return 0;
            if (bound && stunned)
            {
                if (boundFor < tuning.stunHitGrace) return 0;
                Die();
                return 2;
            }
            if (bound || hanging || climbing) return 0;
            stunned = true; // Bind가 Bound 이벤트를 내기 전에 켠다 (연출이 기절로 보도록)
            if (Bind()) return 1;
            stunned = false;
            return 0;
        }

        /// <summary>날아오는 것(Z3 불화살 등)에 맞음. 롤러와 같은 기절 규칙. 0 = 무시, 1 = 기절, 2 = 체크포인트로</summary>
        public int ProjectileHit() => RollerHit();

        // UpdateBound에서 (bound && stunned일 때)
        void UpdateStun(float dt)
        {
            boundFor += dt;
            pendingShakes = 0;
            if (ledgeRescueShakes > 0)
            {
                ledgeRescueShakes = 0;
                // 구출 QTE를 열 수 없으면(꺼짐·네트워크 준비 전) 바로 깨운다
                if (!QteBegin()) { Free(); return; }
            }
            if (UpdateQteHanger()) return;
            if (!GameServices.IsOnline && tuning.stunOfflineAutoWake > 0f && boundFor >= tuning.stunOfflineAutoWake
                && !QteLive(QteState)) Free();
        }

        // 둘 다 기절 → 둘 다 체크포인트 (UpdateBound, 로컬 플레이어만).
        // 2026-12-04 2차 피드백: 이전엔 묶임 규칙(2초, 파트너가 계속 묶여 있어야 함)을 그대로 써서
        // 그 사이 한 명이 또 맞아 혼자 돌아가면 남은 사람은 깨워 줄 사람 없이 기절한 채 남았다. 그래서 본 순간 잠근다.
        bool UpdateBothStunned(PlayerController partner, float dt)
        {
            if (!(bound && stunned)) { bothStunLatched = false; bothStunFor = 0f; return false; }
            if (!bothStunLatched && partner != null && partner.IsStunned)
            {
                bothStunLatched = true;
                bothStunFor = 0f;
            }
            if (!bothStunLatched) return false;
            bothStunFor += dt;
            if (bothStunFor < tuning.bothStunResetDelay) return true;
            Debug.Log($"[Z7] 둘 다 기절 → 둘 다 체크포인트 ({Role})");
            BothStunnedReset?.Invoke(this);
            if (!GameServices.IsOnline && partner != null && partner.bound) partner.Free(); // 오프라인 더미는 죽지 않으므로 풀어 준다
            Die();
            return true;
        }

        // 구하는 쪽: QTE 동안 기절한 파트너를 바라보고 제자리에 선다
        void StartWakePose(PlayerController target)
        {
            pullUpUntil = simTime + PullUpLock;
            pullSnapUntil = float.NegativeInfinity;
            horizontalVelocity = Vector3.zero;
            var d = target.transform.position - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(d);
            facingLocked = true;
        }

        const string StunHeadBone = "spine.005";
        // 머리뼈 기준 정수리 방향 (C1·C2 공통, Idle 자세에서 잰 값)
        static readonly Vector3 StunCrownAxis = new Vector3(0f, 0.22f, 0.975f);
        const float StunCrownReach = 0.27f; // 고개를 숙인 만큼 별도 앞으로 나간다 (m)
        Transform stunHead;

        // 별 가운데: 기절하면 무릎을 꿇고 고개를 숙이므로 머리뼈를 따라간다. 머리뼈가 없으면 고정 높이
        Vector3 StunFxPoint()
        {
            if (stunHead == null || !stunHead.gameObject.activeInHierarchy)
                return transform.position + Vector3.up * tuning.stunFxHeight;
            return stunHead.position + stunHead.rotation * StunCrownAxis * StunCrownReach + Vector3.up * tuning.stunFxHeadGap;
        }

        // 머리 위 별 (모든 PC, UpdateGimmickAnimator에서)
        void UpdateStunFx()
        {
            bool show = IsStunned && !IsDead && tuning != null && tuning.stunFx != null;
            if (show && stunFxInstance == null)
            {
                stunFxInstance = Instantiate(tuning.stunFx, transform);
                stunFxInstance.name = "StunFx";
            }
            if (stunFxInstance == null) return;
            if (stunFxInstance.activeSelf != show) stunFxInstance.SetActive(show);
            if (show)
                stunFxInstance.transform.SetPositionAndRotation(StunFxPoint(), Quaternion.Euler(0f, Time.time * 220f, 0f)); // 몸 방향과 상관없이 빙글빙글
        }
    }
}
