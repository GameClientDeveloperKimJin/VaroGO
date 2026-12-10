using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client.UI
{
    /// <summary>
    /// 코드로 참가 팝업의 입장 방식 세그먼트 [플레이어로 참가 | 관전으로 참가] (2026-12-11, 기획서 v0.2 04 로비).
    /// 표시만 한다: 실제 입장은 서버 LobbyUI가 Spectator 값을 읽어 처리한다.
    /// - 기본은 플레이어. 고르면 참가 버튼 글자가 "참가" / "관전"으로 바뀐다.
    /// - SetPlayerLocked(true): 플레이어 2/2·게임 중 → 관전으로 고정, 플레이어 쪽 비활성, 안내 문구 표시.
    /// 오브젝트: JoinCodePopup/Window/JoinModeSegment/{PlayerModeToggle, SpectatorModeToggle}, Window/ModeNoticeText.
    /// </summary>
    public class JoinModeSegment : MonoBehaviour
    {
        [SerializeField] Toggle playerToggle;
        [SerializeField] Toggle spectatorToggle;
        [Tooltip("자동 전환 안내 문구 (평소 꺼 둔다)")]
        [SerializeField] GameObject noticeObject;
        [Tooltip("참가 버튼 글자 (JoinButton/Label)")]
        [SerializeField] TMP_Text joinButtonLabel;
        [SerializeField] string playerButtonText = "참가";
        [SerializeField] string spectatorButtonText = "관전";
        [Range(0f, 1f)] [SerializeField] float lockedAlpha = 0.4f;

        /// <summary>관전으로 참가를 골랐으면 true.</summary>
        public bool Spectator => spectatorToggle != null && spectatorToggle.isOn;
        /// <summary>플레이어 자리가 없어 관전으로 고정됐는지.</summary>
        public bool PlayerLocked { get; private set; }
        /// <summary>고른 방식이 바뀔 때 (true = 관전).</summary>
        public event Action<bool> Changed;

        void Awake()
        {
            if (playerToggle != null) playerToggle.onValueChanged.AddListener(on => { if (on) Refresh(); });
            if (spectatorToggle != null) spectatorToggle.onValueChanged.AddListener(on => { if (on) Refresh(); });
        }

        /// <summary>팝업 열 때: 플레이어로, 고정 해제, 안내 숨김.</summary>
        void OnEnable() => ResetMode();

        public void ResetMode()
        {
            PlayerLocked = false;
            SetSpectator(false);
        }

        /// <summary>방식 고르기 (코드에서).</summary>
        public void SetSpectator(bool spectator)
        {
            if (spectator && spectatorToggle != null) spectatorToggle.SetIsOnWithoutNotify(true);
            if (!spectator && playerToggle != null) playerToggle.SetIsOnWithoutNotify(true);
            if (spectatorToggle != null && !spectator) spectatorToggle.SetIsOnWithoutNotify(false);
            if (playerToggle != null && spectator) playerToggle.SetIsOnWithoutNotify(false);
            Refresh();
        }

        /// <summary>플레이어 자리가 없으면(2/2·게임 중) true → 관전으로 고정하고 안내 문구를 띄운다.</summary>
        public void SetPlayerLocked(bool locked)
        {
            PlayerLocked = locked;
            if (locked) SetSpectator(true);
            else Refresh();
        }

        void Refresh()
        {
            bool spec = Spectator;
            if (playerToggle != null)
            {
                playerToggle.interactable = !PlayerLocked;
                var g = playerToggle.GetComponent<CanvasGroup>();
                if (g == null) g = playerToggle.gameObject.AddComponent<CanvasGroup>();
                g.alpha = PlayerLocked ? lockedAlpha : 1f;
            }
            if (noticeObject != null) noticeObject.SetActive(PlayerLocked);
            if (joinButtonLabel != null) joinButtonLabel.text = spec ? spectatorButtonText : playerButtonText;
            Changed?.Invoke(spec);
        }
    }
}
