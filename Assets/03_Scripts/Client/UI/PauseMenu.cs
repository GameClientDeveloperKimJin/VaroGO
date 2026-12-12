using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using VaroGO.Client.Voice;

namespace VaroGO.Client.UI
{
    /// <summary>
    /// ESC 일시정지 메뉴 + 음성 설정 팝업 (인게임 보이스 설계서 01·03·04).
    /// - ESC(패드 Start)로 열고 닫는다. 음성 설정에서 ESC = 뒤로.
    /// - 게임은 멈추지 않는다(2인 실시간). 메뉴가 열린 동안 내 입력만 막고 커서를 푼다.
    /// - 음성은 끊기지 않는다. 마이크·장치·상대 음성 볼륨은 바꾸는 즉시 반영·저장.
    /// 씬에 미리 놓은 PersistentUI 프리팹 안에 있다. 모양은 프리팹에서 바꾼다.
    /// </summary>
    public class PauseMenu : MonoBehaviour
    {
        enum Page { Closed, Pause, Voice }

        [Header("화면")]
        [Tooltip("메뉴 전체(뒤 화면 어둡게 포함). 닫히면 꺼진다")]
        [SerializeField] GameObject menuRoot;
        [SerializeField] GameObject pausePanel;
        [SerializeField] GameObject voicePanel;

        [Header("일시정지")]
        [SerializeField] Button continueButton;
        [SerializeField] Button optionButton;

        [Header("음성 설정")]
        [SerializeField] Button closeButton;
        [SerializeField] Button backButton;
        [SerializeField] Button micOnButton;
        [SerializeField] Button micOffButton;
        [SerializeField] TMP_Dropdown deviceDropdown;
        [Tooltip("입력 확인 막대의 채움 부분. 가로 길이가 입력 크기만큼 늘어난다")]
        [SerializeField] RectTransform levelFill;
        [SerializeField] Slider partnerVolumeSlider;
        [SerializeField] TMP_Text partnerVolumeText;

        [Header("마이크 버튼 색 (아래 그림이 비어 있을 때만)")]
        [SerializeField] Color selectedColor = new(0.3f, 0.45f, 0.75f);
        [SerializeField] Color unselectedColor = new(0.22f, 0.24f, 0.3f);

        [System.Serializable]
        public class MicSkin
        {
            public Sprite normal, highlighted, pressed;
            public Color textColor = Color.white;
            public Material textMaterial;
        }
        [Header("마이크 버튼 그림 (로비 세트, 2026-11-29). 채우면 색 대신 그림을 바꿔 끼운다")]
        [SerializeField] MicSkin micSelected;
        [SerializeField] MicSkin micUnselected;

        const string DefaultDeviceLabel = "기본 장치";

        static PauseMenu instance;
        static int escHandledFrame = -1;

        Page page = Page.Closed;
        readonly List<string> deviceValues = new();

        public static bool IsOpen => instance != null && instance.page != Page.Closed;
        // 씬에 메뉴가 있는가. 없으면 로컬 플레이어가 PlayerTuning.pauseMenuUi로 만든다 (코스 씬 바로 Play)
        public static bool Exists => instance != null;

        // 다른 메뉴가 이번 프레임 Esc를 이미 썼다고 알린다
        public static void MarkEscHandled() => escHandledFrame = Time.frameCount;

        void Awake()
        {
            if (instance == null) instance = this;

            continueButton.onClick.AddListener(Close);
            optionButton.onClick.AddListener(() => ShowPage(Page.Voice));
            closeButton.onClick.AddListener(Close);
            backButton.onClick.AddListener(() => ShowPage(Page.Pause));
            micOnButton.onClick.AddListener(() => VoiceManager.SetMicEnabled(true));
            micOffButton.onClick.AddListener(() => VoiceManager.SetMicEnabled(false));
            deviceDropdown.onValueChanged.AddListener(OnDeviceChanged);
            partnerVolumeSlider.minValue = 0f;
            partnerVolumeSlider.maxValue = VoiceSettings.MaxPartnerVolume;
            partnerVolumeSlider.wholeNumbers = true;
            partnerVolumeSlider.onValueChanged.AddListener(v => VoiceSettings.PartnerVolume = Mathf.RoundToInt(v));

            ShowPage(Page.Closed);
        }

        void OnDestroy()
        {
            if (instance != this) return;
            if (page != Page.Closed) PlayerInputReader.PauseOpen = false;
            instance = null;
        }

        void Update()
        {
            if (instance != this) return;

            // 내 캐릭터가 없거나 끊김 화면이 뜨면 닫는다 (타이틀에서 옵션만 연 경우는 캐릭터 없이 유지)
            if (!standalone && (FindLocal() == null || PlayerInputReader.Blocked))
            {
                if (page != Page.Closed) Close();
                return;
            }

            if (page == Page.Voice) RefreshVoice();

            bool esc = (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                    || (Gamepad.current != null && Gamepad.current.startButton.wasPressedThisFrame);
            if (!esc || escHandledFrame == Time.frameCount) return;
            if (OptionsPanel.Rebinding) return; // 조작키 바꾸는 중 Esc = 키 바꾸기 취소만

            if (standalone)
            {
                if (page == Page.Voice && deviceDropdown.IsExpanded) deviceDropdown.Hide();
                else Close();
                MarkEscHandled();
                return;
            }

            switch (page)
            {
                case Page.Closed:
                    if (!PlayerInputReader.MenuOpen) Open(); // 빠른 이동 메뉴가 열려 있으면 그쪽이 Esc를 쓴다
                    break;
                case Page.Pause:
                    Close();
                    break;
                case Page.Voice:
                    if (deviceDropdown.IsExpanded) deviceDropdown.Hide(); // 펼친 목록부터 닫는다
                    else ShowPage(Page.Pause);
                    break;
            }
            MarkEscHandled();
        }

        static PlayerController FindLocal()
        {
            var all = PlayerController.All;
            for (int i = 0; i < all.Count; i++)
                if (all[i].IsLocal) return all[i];
            return null;
        }

        void Open()
        {
            EnsureEventSystem();
            PlayerInputReader.PauseOpen = true;
            Cursor.lockState = CursorLockMode.None;
            ShowPage(Page.Pause);
            SystemAudio.Once("ui_com_pause_open", 0.8f);
        }

        void Close()
        {
            SystemAudio.Once("ui_com_pause_close", 0.8f);
            ShowPage(Page.Closed);
            PlayerInputReader.PauseOpen = false;
            standalone = false;
            // 캐릭터가 있을 때만 커서를 다시 잠근다 (타이틀에서는 풀어 둔다)
            if (FindLocal() != null && !PlayerInputReader.Blocked && !PlayerInputReader.MenuOpen) Cursor.lockState = CursorLockMode.Locked;
        }

        // 타이틀 옵션 버튼: 일시정지 화면 없이 옵션 창만 연다 (캐릭터 없음). 닫기·Esc로 닫힌다
        bool standalone;

        public static void OpenOptions()
        {
            if (instance == null) return;
            instance.standalone = FindLocal() == null;
            EnsureEventSystem();
            PlayerInputReader.PauseOpen = true;
            Cursor.lockState = CursorLockMode.None;
            instance.ShowPage(Page.Voice);
        }

        void ShowPage(Page next)
        {
            page = next;
            if (menuRoot != null) menuRoot.SetActive(next != Page.Closed);
            pausePanel.SetActive(next == Page.Pause);
            voicePanel.SetActive(next == Page.Voice);

            if (next == Page.Voice)
            {
                FillDevices();
                partnerVolumeSlider.SetValueWithoutNotify(VoiceSettings.PartnerVolume);
                RefreshVoice();
            }

            // 패드로도 고를 수 있게 첫 버튼을 선택해 둔다
            var es = EventSystem.current;
            if (es == null) return;
            if (next == Page.Pause) es.SetSelectedGameObject(continueButton.gameObject);
            else if (next == Page.Voice) es.SetSelectedGameObject(micOnButton.gameObject);
            else es.SetSelectedGameObject(null);
        }

        void FillDevices()
        {
            var voice = VoiceManager.Current;
            string[] devices = voice != null ? voice.MicDevices : Microphone.devices;
            string current = voice != null ? voice.MicDevice : VoiceSettings.MicDevice;

            deviceValues.Clear();
            deviceValues.Add(""); // 0번 = 기본 장치
            var labels = new List<string> { DefaultDeviceLabel };
            if (devices != null)
                foreach (var d in devices) { deviceValues.Add(d); labels.Add(d); }

            deviceDropdown.ClearOptions();
            deviceDropdown.AddOptions(labels);
            int index = deviceValues.IndexOf(current ?? "");
            deviceDropdown.SetValueWithoutNotify(index < 0 ? 0 : index);
            deviceDropdown.RefreshShownValue();
        }

        void OnDeviceChanged(int index)
        {
            if (index < 0 || index >= deviceValues.Count) return;
            VoiceManager.SetMicDevice(deviceValues[index]);
        }

        void RefreshVoice()
        {
            var voice = VoiceManager.Current;
            bool micOn = voice != null ? voice.MicEnabled : VoiceSettings.MicEnabled;
            Tint(micOnButton, micOn);
            Tint(micOffButton, !micOn);

            if (levelFill != null)
            {
                float level = voice != null ? voice.InputLevel : 0f;
                levelFill.anchorMax = new Vector2(Mathf.Clamp01(level), levelFill.anchorMax.y);
            }

            if (partnerVolumeText != null) partnerVolumeText.text = VoiceSettings.PartnerVolume.ToString();
        }

        void Tint(Button button, bool selected)
        {
            if (button == null) return;
            var skin = selected ? micSelected : micUnselected;
            if (skin == null || skin.normal == null)
            {
                if (button.targetGraphic != null) button.targetGraphic.color = selected ? selectedColor : unselectedColor;
                return;
            }
            // 로비 그림은 색을 곱하면 탁해진다 → 고른 쪽/안 고른 쪽 그림을 바꿔 끼우고 색은 흰색
            if (button.image != null)
            {
                if (button.image.sprite != skin.normal) button.image.sprite = skin.normal;
                if (button.image.color != Color.white) button.image.color = Color.white;
            }
            var st = button.spriteState;
            if (st.highlightedSprite != skin.highlighted || st.pressedSprite != skin.pressed)
                button.spriteState = new SpriteState { highlightedSprite = skin.highlighted, selectedSprite = skin.highlighted, pressedSprite = skin.pressed };
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                if (label.color != skin.textColor) label.color = skin.textColor;
                if (skin.textMaterial != null && label.fontSharedMaterial != skin.textMaterial) label.fontSharedMaterial = skin.textMaterial;
            }
        }

        // 코스 씬에는 EventSystem이 없을 수 있다. 없으면 버튼이 눌리지 않으므로 만든다.
        // 지금 씬에 귀속(DontDestroyOnLoad 아님): 로비 등 EventSystem이 있는 씬으로 가면 같이 사라져 2개가 되지 않는다 (S-1107-3).
        // 메뉴를 열 때마다 다시 확인하므로 EventSystem이 없는 씬에 가도 그때 새로 만든다
        static void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
            new GameObject("EventSystem (PauseMenu)", typeof(EventSystem), typeof(InputSystemUIInputModule));
        }
    }
}
