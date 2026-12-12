using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // C-15: 날아갈 때 비명, 착지 먼지, 부활 반짝임. EventRaised만 보므로
    // 서버가 PlayRemoteEvent로 전달하면 원격 플레이어도 똑같이 재생한다.
    // 친구가 날아가는 모습을 보는 게 코미디의 절반이다.
    public class PlayerReactionFx : MonoBehaviour
    {
        [SerializeField] PlayerController player;
        [Tooltip("끄면 원격 플레이어에게만 재생한다")]
        [SerializeField] bool playOnLocal = true;

        [Header("파티클 (월드 공간, Emit으로 터뜨린다)")]
        [SerializeField] ParticleSystem dust;
        [Tooltip("보통 착지 때 먼지 수")]
        [SerializeField] int dustCount = 6;
        [Tooltip("강한 넉백 뒤 착지 때 먼지 수")]
        [SerializeField] int bigDustCount = 24;
        [SerializeField] ParticleSystem respawnSparkle;
        [SerializeField] int sparkleCount = 30;
        [Tooltip("부활 반짝임 높이 (발밑 기준)")]
        [SerializeField] float sparkleHeight = 1f;

        [Header("소리 (비어 있으면 임시 합성음)")]
        [SerializeField] AudioSource audioSource;
        [SerializeField] AudioClip screamClip;
        [SerializeField] AudioClip heavyLandClip;
        [SerializeField] AudioClip lightHitClip;
        [Range(0f, 1f)]
        [SerializeField] float volume = 0.7f;

        [Header("발소리·착지 (06_Sound sfx_com_footstep_* / land_*)")]
        [Tooltip("이만큼(m) 움직일 때마다 한 걸음 소리")]
        [SerializeField] float stepDistance = 2f;
        [Tooltip("이 속도(m/s)보다 느리면 발소리를 안 낸다")]
        [SerializeField] float stepMinSpeed = 1.2f;
        [Range(0f, 1f)]
        [SerializeField] float stepVolume = 0.5f;
        [Tooltip("이 높이(m) 이상 떨어져 착지하면 무거운 착지음")]
        [SerializeField] float heavyFallHeight = 4f;

        bool flying;
        float peakY, stepAccum;
        Vector3 lastPos;
        bool hasLast;
        int qteAttempt, qteOutcome; bool qteSeen;
        PlayerLandFx landFx; // 있으면 착지 먼지는 그쪽(바닥 종류별 이펙트)이 띄운다
        PlayerDeathFx deathFx; // 리스폰 반짝이를 띄우면 예전 부활 반짝임은 생략한다

        void Awake()
        {
            if (player == null) player = GetComponentInParent<PlayerController>();
            if (audioSource == null) audioSource = GetComponent<AudioSource>();
            if (player != null) landFx = player.GetComponentInChildren<PlayerLandFx>(true);
            if (player != null) deathFx = player.GetComponentInChildren<PlayerDeathFx>(true);
            if (screamClip == null) screamClip = TempSfx.Scream;
            if (heavyLandClip == null) heavyLandClip = TempSfx.Thud;
            if (lightHitClip == null) lightHitClip = TempSfx.Oof;
            peakY = transform.position.y;
        }

        void OnEnable()
        {
            if (player != null) player.EventRaised += OnPlayerEvent;
        }

        void OnDisable()
        {
            if (player != null) player.EventRaised -= OnPlayerEvent;
            flying = false;
        }

        void OnPlayerEvent(PlayerEvent e)
        {
            if (player.IsLocal && !playOnLocal) return;
            switch (e)
            {
                case PlayerEvent.KnockbackHeavy:
                    flying = true;
                    Play("sfx_com_hurt_scream", screamClip);
                    break;
                case PlayerEvent.KnockbackLight:
                    Play("sfx_com_hurt_oof", lightHitClip);
                    break;
                case PlayerEvent.Landed:
                    if (landFx == null || !landFx.Active) Emit(dust, transform.position, flying ? bigDustCount : dustCount);
                    PlayLandSound();
                    flying = false;
                    peakY = player.transform.position.y;
                    break;
                case PlayerEvent.Jumped: PlayNamed(OnPartnerHead() ? "sfx_s2_partner_stepjump" : "sfx_com_jump", 0.6f); break;
                case PlayerEvent.Pushed: PlayNamed("sfx_com_push_partner", 0.8f); break;
                case PlayerEvent.LedgeGrab: PlayNamed("sfx_com_ledge_grab", 0.7f); break;
                case PlayerEvent.LedgeClimb: PlayNamed("sfx_com_ledge_climb", 0.7f); break;
                case PlayerEvent.Bound: PlayNamed("sfx_com_bound", 0.8f); break;
                case PlayerEvent.Freed: PlayNamed("sfx_com_freed", 0.8f); break;
                case PlayerEvent.PickedUp: PlayNamed("sfx_com_pickup", 0.7f); break;
                case PlayerEvent.PutDown: PlayNamed("sfx_com_putdown", 0.7f); break;
                case PlayerEvent.Thrown: PlayNamed("sfx_com_throw", 0.8f); break;
                case PlayerEvent.Died:
                    flying = false;
                    peakY = player.transform.position.y;
                    if (audioSource != null) audioSource.Stop(); // 떨어지며 비명이 계속 나지 않게 (사망 효과음은 쓰지 않는다, 2026-12-11 KJ)
                    break;
                case PlayerEvent.Respawned:
                    peakY = player.transform.position.y; hasLast = false;
                    // 온라인 내 캐릭터는 부활 자리가 화면에 확정된 뒤 (PlayerController.AfterRespawnSettled)
                    player.AfterRespawnSettled(() =>
                    {
                        if (deathFx == null || !deathFx.PlaysRespawnSparkle)
                            Emit(respawnSparkle, transform.position + Vector3.up * sparkleHeight, sparkleCount);
                        // 부활 소리는 이것 하나만, 내 캐릭터가 부활할 때만 (파트너 부활 소리는 내 PC에서 안 낸다, 2026-12-11 KJ)
                        if (player.IsLocal) PlayNamed("sfx_com_respawn", volume);
                    });
                    break;
            }
        }

        void PlayNamed(string soundName, float vol)
        {
            if (GameAudio.Has(soundName)) GameAudio.PlayAt(soundName, transform.position, vol, 1f, null, 4f, 35f);
        }

        // 파트너 머리 위에서 뛰는 점프인가
        bool OnPartnerHead()
        {
            var other = player.Partner;
            if (other == null) return false;
            Vector3 d = player.transform.position - other.transform.position;
            return d.y > 0.8f && d.y < 2.4f && d.x * d.x + d.z * d.z < 0.8f;
        }

        // 착지: 날아간 뒤 → knockback_thud / 높은 곳 → land_heavy / 보통 → 바닥별 land_*
        void PlayLandSound()
        {
            float fall = peakY - player.transform.position.y;
            if (flying) { Play("sfx_com_knockback_thud", heavyLandClip); return; }
            if (fall >= heavyFallHeight && GameAudio.Has("sfx_com_land_heavy")) { PlayNamed("sfx_com_land_heavy", volume); return; }
            if (GlassBridge.IsOnGlass(player.transform.position)) { PlayNamed("sfx_s2_glass_step", 0.8f); return; } // 돌 착지음 대신
            if (!PlayerLandFx.SurfaceUnder(player, out var type, out bool hidden, out _) || hidden) return;
            string n = type switch
            {
                LandSurfaceType.Stone => "sfx_com_land_stone",
                LandSurfaceType.Wood => "sfx_com_land_wood",
                LandSurfaceType.MagicRed or LandSurfaceType.MagicBlue or LandSurfaceType.MagicTimed => "sfx_com_land_magic",
                _ => "sfx_com_land_dirt",
            };
            PlayNamed(n, Mathf.Clamp(0.35f + fall * 0.12f, 0.35f, 0.8f));
        }

        // 걷는·달리는 동안 일정 거리마다 발소리 (원격 캐릭터도 동기화된 위치로 낸다)
        void LateUpdate()
        {
            if (player == null) return;
            float y = player.transform.position.y;
            if (y > peakY) peakY = y;
            UpdateFootsteps();
            UpdateRescueSounds();
        }

        // 발소리는 쓰는 번호만 지정 (2026-12-11 KJ): 흙 03·05 랜덤, 돌 01·05 랜덤, 나무 04, 마법은 blue_01 하나
        static readonly string[] DirtSteps = { "sfx_com_footstep_dirt_03", "sfx_com_footstep_dirt_05" };
        static readonly string[] StoneSteps = { "sfx_com_footstep_stone_01", "sfx_com_footstep_stone_05" };
        const string WoodStep = "sfx_com_footstep_wood_04";
        const string MagicStep = "sfx_com_footstep_magic_blue_01";

        static string Pick(string[] names) => names[Random.Range(0, names.Length)];

        void UpdateFootsteps()
        {
            Vector3 pos = player.transform.position;
            if (!hasLast) { lastPos = pos; hasLast = true; return; }
            Vector3 d = pos - lastPos; lastPos = pos;
            d.y = 0f;
            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            float speed = d.magnitude / dt;
            if (player.IsDead || player.IsHanging || player.IsSeated || speed < stepMinSpeed || speed > 14f) { stepAccum = 0f; return; }
            if (!PlayerLandFx.SurfaceUnder(player, out var type, out bool hidden, out float gap) || gap > 0.35f || hidden) return;
            stepAccum += d.magnitude;
            if (stepAccum < stepDistance) return;
            stepAccum = 0f;
            if (player.IsProne) // 개구멍 엎드려 이동
            {
                GameAudio.PlayAt("sfx_s2_crawl", pos, player.IsLocal ? stepVolume : stepVolume * 0.8f, 1f, null, 2.5f, 22f);
                return;
            }
            string n = type switch
            {
                LandSurfaceType.Stone => Pick(StoneSteps),
                LandSurfaceType.Wood => WoodStep,
                // 모든 마법 발판(비대칭 발판 포함)은 플레이어·색과 상관없이 같은 마법 소리 (2026-12-09 KJ)
                LandSurfaceType.MagicRed or LandSurfaceType.MagicBlue or LandSurfaceType.MagicTimed => MagicStep,
                _ => Pick(DirtSteps),
            };
            if (GameAudio.Has(n)) GameAudio.PlayAt(n, pos, player.IsLocal ? stepVolume : stepVolume * 0.8f, 1f, null, 2.5f, 22f);
        }

        // 구출 QTE: 시작 / 성공 / 실패 (내 화면 기준, 2D)
        void UpdateRescueSounds()
        {
            if (!player.IsLocal) return;
            if (!player.TryGetRescueQteView(out var v)) { qteSeen = false; qteAttempt = 0; qteOutcome = 0; return; }
            if (!qteSeen || v.Attempt != qteAttempt)
            {
                qteSeen = true; qteAttempt = v.Attempt; qteOutcome = 0;
                GameAudio.Play2D("sfx_com_rescue_request", 0.7f);
            }
            if (v.Outcome != 0 && v.Outcome != qteOutcome)
            {
                qteOutcome = v.Outcome;
                GameAudio.Play2D(v.Outcome == 1 ? "sfx_com_rescue_success" : "sfx_com_rescue_fail", 0.8f);
            }
        }

        static void Emit(ParticleSystem ps, Vector3 position, int count)
        {
            if (ps == null || count <= 0) return;
            var emit = new ParticleSystem.EmitParams { position = position, applyShapeToPosition = true };
            ps.Emit(emit, count);
        }

        // 06_Sound에 sfx_com_* 파일이 있으면 그것을(3D, 그 캐릭터 위치), 없으면 임시 합성음을 낸다
        void Play(string soundName, AudioClip fallback)
        {
            if (GameAudio.Has(soundName)) GameAudio.PlayAt(soundName, transform.position, volume, 1f, null, 5f, 40f);
            else Play(fallback);
        }

        void Play(AudioClip clip)
        {
            if (audioSource != null && clip != null) audioSource.PlayOneShot(clip, volume);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // 오프라인 원격 테스트: F7 = 원격 플레이어 날리기(1초 뒤 착지), F8 = 원격 플레이어 부활 연출
        void Update()
        {
            if (GameServices.IsOnline || player == null || player.IsLocal) return;
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (keyboard.f7Key.wasPressedThisFrame) StartCoroutine(DebugFly());
            if (keyboard.f8Key.wasPressedThisFrame) player.PlayRemoteEvent(PlayerEvent.Respawned);
        }

        IEnumerator DebugFly()
        {
            player.PlayRemoteEvent(PlayerEvent.KnockbackHeavy);
            yield return new WaitForSeconds(1f);
            player.PlayRemoteEvent(PlayerEvent.Landed);
        }
#endif
    }
}
