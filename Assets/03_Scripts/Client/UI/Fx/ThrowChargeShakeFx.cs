using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// 돌 던지기 충전 중 몸 떨림 (연출 세션, 2026-12-07 KJ). 돌을 들고 E를 누르고 있는 동안 캐릭터 모델이 부들부들 떨고,
    /// 게이지가 찰수록 세진다. 던지거나 취소하면 바로 원래 자세.
    ///  - 흔드는 건 보이는 모델(Animator가 붙은 자식)뿐. 루트·콜라이더·카메라·동기화 위치는 그대로 (판정·네트워크 영향 없음).
    ///  - 충전 여부는 Animator Bool "ThrowCharging"을 본다 → 로컬은 PlayerController, 원격은 NetPlayer가 동기화해 넣는 값이라
    ///    상대 화면에서도 똑같이 떨린다. 파워는 동기화되지 않으므로 충전 시작부터 지난 시간으로 같은 공식(PlayerTuning
    ///    throwChargeTime·throwChargePingPong)을 써서 각 PC가 계산한다.
    /// PlayerController에 실행 중 자동으로 붙는다. 로컬 연출, timeScale 무관.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-500)] // Update에서 지난 프레임 흔들림을 먼저 되돌린다
    public class ThrowChargeShakeFx : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() => FxAutoAttach.Register<PlayerController, ThrowChargeShakeFx>();

        static readonly int ThrowChargingHash = Animator.StringToHash("ThrowCharging");

        const float PosMin = 0.004f, PosMax = 0.03f;   // 위치 떨림 (m): 충전 시작 → 최대
        const float RotMin = 0.4f, RotMax = 3f;        // 기울기 떨림 (도)
        const float Freq = 26f;                         // 떨림 빠르기 (초당)
        const float FullBonus = 1.35f;                  // 최대 근처에서 한 단계 더 세게
        const float RampIn = 0.12f;                     // 시작할 때 0에서 부드럽게 (초)

        PlayerController player;
        Transform model;
        Animator anim;
        bool hasParam;
        float findAt;
        bool charging;
        float chargeStart;
        Vector3 appliedPos;
        Quaternion appliedRot = Quaternion.identity;
        bool applied;
        float seed;

        void Awake()
        {
            player = GetComponent<PlayerController>();
            seed = Random.value * 100f;
        }

        void OnDisable() => Restore();

        void Update() => Restore();

        void Restore()
        {
            if (!applied) return;
            if (model != null)
            {
                model.localPosition -= appliedPos;
                model.localRotation = model.localRotation * Quaternion.Inverse(appliedRot);
            }
            appliedPos = Vector3.zero;
            appliedRot = Quaternion.identity;
            applied = false;
        }

        void LateUpdate()
        {
            if (player == null) return;
            FindModel();
            if (model == null || anim == null || !hasParam) return;

            bool now = anim.isActiveAndEnabled && anim.GetBool(ThrowChargingHash);
            if (now && !charging) chargeStart = Time.time;
            charging = now;
            if (!charging) return; // 던짐·취소 → Update에서 이미 되돌림

            float power = Power(Time.time - chargeStart);
            float ramp = Mathf.Clamp01((Time.time - chargeStart) / RampIn);
            float k = Mathf.Pow(power, 1.4f) * (power > 0.92f ? FullBonus : 1f);
            float pos = Mathf.Lerp(PosMin, PosMax, k) * ramp;
            float rot = Mathf.Lerp(RotMin, RotMax, k) * ramp;

            float t = Time.time * Freq + seed;
            float nx = Mathf.PerlinNoise(t, 0.1f) * 2f - 1f;
            float ny = Mathf.PerlinNoise(0.3f, t) * 2f - 1f;
            float nz = Mathf.PerlinNoise(t, 5.7f) * 2f - 1f;
            float nr = Mathf.PerlinNoise(9.1f, t) * 2f - 1f;
            float nq = Mathf.PerlinNoise(t, 13.3f) * 2f - 1f;

            appliedPos = new Vector3(nx * pos, ny * pos * 0.5f, nz * pos);
            appliedRot = Quaternion.Euler(nq * rot * 0.6f, 0f, nr * rot);
            model.localPosition += appliedPos;
            model.localRotation = model.localRotation * appliedRot;
            applied = true;
        }

        float Power(float elapsed)
        {
            var tuning = player.Tuning;
            float time = tuning != null ? tuning.throwChargeTime : 0.8f;
            bool ping = tuning == null || tuning.throwChargePingPong;
            float x = elapsed / Mathf.Max(0.05f, time);
            return ping ? Mathf.PingPong(x, 1f) : Mathf.Clamp01(x);
        }

        // 역할에 따라 보이는 모델이 바뀔 수 있어(PlayerModelSwap) 0.5초마다 켜진 Animator를 다시 찾는다
        void FindModel()
        {
            if (model != null && anim != null && anim.isActiveAndEnabled && Time.time < findAt) return;
            findAt = Time.time + 0.5f;
            Animator best = null;
            foreach (var a in GetComponentsInChildren<Animator>())
                if (a.isActiveAndEnabled && a.transform != transform) { best = a; break; }
            if (best == anim) return;
            Restore();
            anim = best;
            model = best != null ? best.transform : null;
            hasParam = false;
            charging = false;
            if (best == null || best.runtimeAnimatorController == null) return;
            foreach (var p in best.parameters)
                if (p.nameHash == ThrowChargingHash && p.type == AnimatorControllerParameterType.Bool) { hasParam = true; break; }
        }
    }
}
