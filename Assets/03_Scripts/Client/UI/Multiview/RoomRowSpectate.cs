using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client.UI
{
    /// <summary>
    /// 방 리스트 한 줄의 관전 칸 표시 (2026-12-11, 기획서 v0.2 04 로비 방 리스트·관전).
    /// RoomItem_Template에 붙는다. 표시만: 서버 LobbyUI가 Set()을 부르고 SpectateButton.onClick에 입장을 연결한다.
    /// - 관전 인원 "현재 / 최대"
    /// - 관전 버튼: spec < specMax면 "관전", 가득이면 "가득" + 비활성 (게임 중 방도 관전 가능)
    /// - 플레이어 자리와 관전석이 모두 가득이면 줄 전체 회색 (RowFull)
    /// 오브젝트: SpectatorCountText, SpectateButton/Label, SpectateButtonRim
    /// </summary>
    public class RoomRowSpectate : MonoBehaviour
    {
        [SerializeField] TMP_Text countText;
        [SerializeField] Button spectateButton;
        [SerializeField] TMP_Text buttonLabel;
        [SerializeField] Image rim;
        [SerializeField] string spectateText = "관전";
        [SerializeField] string fullText = "가득";
        [SerializeField] Color rimColor = new Color32(150, 95, 230, 255);
        [SerializeField] Color rimDisabledColor = new Color32(150, 150, 150, 160);
        [SerializeField] Color labelColor = new Color32(110, 60, 170, 255);
        [SerializeField] Color labelDisabledColor = new Color32(120, 120, 120, 255);

        public Button SpectateButton => spectateButton;
        /// <summary>관전석이 남아 있는지 (마지막 Set 기준).</summary>
        public bool CanSpectate { get; private set; } = true;

        void Awake()
        {
            if (countText == null) countText = Find<TMP_Text>("SpectatorCountText");
            if (spectateButton == null) spectateButton = Find<Button>("SpectateButton");
            if (buttonLabel == null && spectateButton != null) buttonLabel = spectateButton.GetComponentInChildren<TMP_Text>(true);
            if (rim == null) rim = Find<Image>("SpectateButtonRim");
        }

        /// <summary>관전 인원 표시. 반환값 = 관전 가능 여부.</summary>
        public bool Set(int spectators, int maxSpectators)
        {
            if (countText == null) Awake();
            CanSpectate = spectators < maxSpectators;
            if (countText != null) countText.text = $"{spectators} / {maxSpectators}";
            if (spectateButton != null) spectateButton.interactable = CanSpectate;
            if (buttonLabel != null)
            {
                buttonLabel.text = CanSpectate ? spectateText : fullText;
                buttonLabel.color = CanSpectate ? labelColor : labelDisabledColor;
            }
            if (rim != null) rim.color = CanSpectate ? rimColor : rimDisabledColor;
            return CanSpectate;
        }

        /// <summary>참가도 관전도 안 되면 줄을 회색으로 (기존 "2/2 회색" 규칙이 관전석까지 가득일 때로 바뀜).</summary>
        public static bool RowFull(bool canJoin, bool canSpectate) => !canJoin && !canSpectate;

        T Find<T>(string n) where T : Component
        {
            var t = transform.Find(n);
            return t != null ? t.GetComponent<T>() : null;
        }
    }
}
