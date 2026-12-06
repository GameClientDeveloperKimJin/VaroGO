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
        [SerializeField] AudioClip respawnClip;
        [Range(0f, 1f)]
        [SerializeField] float volume = 0.7f;

        bool flying;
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
            if (respawnClip == null) respawnClip = TempSfx.Chime;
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
                    if (flying) Play("sfx_com_land_heavy", heavyLandClip);
                    flying = false;
                    break;
                case PlayerEvent.Died:
                    flying = false;
                    if (audioSource != null) audioSource.Stop(); // 떨어지며 비명이 계속 나지 않게
                    if (GameAudio.Has("sfx_com_death")) GameAudio.PlayAt("sfx_com_death", transform.position, volume, 1f, null, 5f, 40f);
                    break;
                case PlayerEvent.Respawned:
                    if (deathFx == null || !deathFx.PlaysRespawnSparkle)
                        Emit(respawnSparkle, transform.position + Vector3.up * sparkleHeight, sparkleCount);
                    Play("sfx_com_respawn", respawnClip);
                    break;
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
