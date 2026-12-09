using UnityEngine;

namespace VaroGO.Client
{
    // Stage2 Z6 용암 화상 (PDF: 맞으면 화상 반응, 잠깐 조작할 수 없고 무작위 방향으로 밀림. 사용자 결정 2026-12-02).
    // 맞은 사람의 PC에서만 날린다(R6). 다른 PC는 불꽃 연출만 보여 준다. 플레이어에게 필요할 때 붙는다.
    public class PlayerBurn : MonoBehaviour
    {
        PlayerController player;
        float lockUntil, immuneUntil, fxUntil;
        bool locking;
        GameObject fx;
        GameAudio.AudioLoop burnLoop;

        public bool Burning => Time.time < fxUntil;

        // 내 캐릭터면 날리고 조작을 잠근다. 원격 캐릭터면 불꽃만
        public static void Apply(PlayerController p, float horizontalSpeed, float upSpeed, float lockSeconds, float immuneSeconds, GameObject fxPrefab)
        {
            if (p == null || p.IsDead || p.IsSeated) return;
            var b = p.GetComponent<PlayerBurn>();
            if (b == null) b = p.gameObject.AddComponent<PlayerBurn>();
            b.Hit(horizontalSpeed, upSpeed, lockSeconds, immuneSeconds, fxPrefab);
        }

        void Awake() => player = GetComponent<PlayerController>();

        // 타는 동안 불 소리 (그 캐릭터 위치). 끝나거나 죽으면 서서히 멈춘다
        void UpdateBurnSound()
        {
            bool on = Burning && player != null && !player.IsDead;
            if (on && (burnLoop == null || !burnLoop.IsPlaying))
                burnLoop = GameAudio.Loop("sfx_com_burn_loop", AudioKind.Sfx, 0.7f, 0.1f, true, () => this != null ? transform.position : Vector3.zero, 3f, 30f);
            else if (!on && burnLoop != null) { burnLoop.Stop(0.3f); burnLoop = null; }
        }

        void OnDisable()
        {
            burnLoop?.Stop(0.2f); burnLoop = null;
        }

        void Hit(float horizontalSpeed, float upSpeed, float lockSeconds, float immuneSeconds, GameObject fxPrefab)
        {
            if (Time.time < immuneUntil) return;
            immuneUntil = Time.time + immuneSeconds;
            fxUntil = Time.time + Mathf.Max(lockSeconds, 0.8f);
            ShowFx(fxPrefab);
            if (!player.IsLocal) return;
            var d = Random.insideUnitCircle;
            if (d.sqrMagnitude < 0.01f) d = Vector2.right;
            d.Normalize();
            player.Launch(new Vector3(d.x, 0f, d.y) * horizontalSpeed + Vector3.up * upSpeed);
            lockUntil = Time.time + lockSeconds;
            Debug.Log($"[Z6] 화상 {player.Role} 방향=({d.x:F2},{d.y:F2})");
        }

        void ShowFx(GameObject prefab)
        {
            if (prefab == null) return;
            if (fx == null)
            {
                fx = Instantiate(prefab, transform);
                fx.transform.localPosition = Vector3.up * 0.9f;
            }
            fx.SetActive(true);
        }

        void Update()
        {
            if (fx != null && fx.activeSelf && Time.time >= fxUntil) fx.SetActive(false);
            UpdateBurnSound();
            if (player == null || !player.IsLocal) return;
            bool on = Time.time < lockUntil && !player.IsDead;
            if (on) { player.InputLocked = true; locking = true; }
            else if (locking) { player.InputLocked = false; locking = false; }
        }
    }
}
