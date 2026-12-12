using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace VaroGO.Client.UI
{
    /// <summary>
    /// 옵션 창 (UI_PauseVoice의 VoicePanel, 2026-11-29 타이틀 옵션과 통합). 타이틀·인게임 같은 창.
    /// 탭 [사운드] / [조작키]. 음성 설정(마이크·장치·입력 확인·스피커·상대 음성)은 PauseMenu가 그대로 맡고,
    /// 여기서는 탭, 배경음·효과음·언어, 마우스 감도, 조작키 바꾸기만 한다. 값은 GameSettings에 저장.
    /// 조작키: 플레이어 입력의 키보드·마우스 키를 하나씩 바꾼다. 누른 키가 다른 동작에 쓰이고 있으면 서로 바꾼다. Esc = 취소.
    /// </summary>
    public class OptionsPanel : MonoBehaviour
    {
        [System.Serializable]
        public class TabSkin
        {
            public Sprite normal, highlighted, pressed;
            public Color textColor = Color.white;
            public Material textMaterial;
        }

        [Header("탭")]
        [SerializeField] Button soundTab;
        [SerializeField] Button controlsTab;
        [SerializeField] GameObject soundPage;
        [SerializeField] GameObject controlsPage;
        [SerializeField] TabSkin tabOn;
        [SerializeField] TabSkin tabOff;

        [Header("사운드")]
        [SerializeField] Slider bgmSlider;
        [SerializeField] TMP_Text bgmValue;
        [SerializeField] Slider sfxSlider;
        [SerializeField] TMP_Text sfxValue;
        [SerializeField] TMP_Dropdown languageDropdown;

        [Header("조작키")]
        [SerializeField] InputActionAsset actions;
        [SerializeField] Slider mouseSlider;
        [SerializeField] TMP_Text mouseValue;
        [Tooltip("키 한 줄 원본 (Name 글자 + KeyButton/Label). 켜 둔 채로 두면 숨기고 복제해서 쓴다")]
        [SerializeField] RectTransform keyRowTemplate;
        [SerializeField] Button resetKeysButton;

        // 보여 줄 키 목록: 액션 이름, 합성 부분 이름(없으면 null), 화면 이름
        static readonly (string action, string part, string label)[] KeyList =
        {
            ("Move", "up", "앞으로"), ("Move", "down", "뒤로"), ("Move", "left", "왼쪽"), ("Move", "right", "오른쪽"),
            ("Jump", null, "점프"), ("Interact", null, "상호작용"), ("Push", null, "밀기"), ("Drop", null, "놓기"),
            ("Ping", null, "핑"), ("Prone", null, "엎드리기"), // 빠른 이동(FastTravel)은 KJ 지시로 목록에서 뺌 (2026-12-07). 기능·키(M)는 그대로
        };
        const string KeyboardGroup = "Keyboard&Mouse";

        class Row
        {
            public InputAction action;
            public int bindingIndex;
            public TMP_Text keyLabel;
            public Button button;
        }

        readonly List<Row> rows = new List<Row>();
        InputActionMap map;
        InputActionRebindingExtensions.RebindingOperation rebinding;
        Row rebindingRow;
        bool built;

        /// <summary>키를 기다리는 중이면 true. 이 동안 Esc는 메뉴를 닫지 않고 키 바꾸기만 취소한다.</summary>
        public static bool Rebinding => rebindingActive || Time.frameCount <= rebindEndFrame + 1;
        static bool rebindingActive;
        static int rebindEndFrame = -10; // Esc로 취소한 그 프레임·다음 프레임에 메뉴가 같이 닫히지 않게

        void Awake() => Build();

        void OnEnable()
        {
            if (!built) Build();
            ShowTab(true);
            Refresh();
        }

        void OnDisable() => CancelRebind();

        void OnDestroy()
        {
            CancelRebind();
            GameSettings.BindingsChanged -= RefreshKeys;
        }

        void Build()
        {
            if (built) return;
            built = true;
            if (soundTab != null) soundTab.onClick.AddListener(() => ShowTab(true));
            if (controlsTab != null) controlsTab.onClick.AddListener(() => ShowTab(false));

            Setup(bgmSlider, 0f, 100f, v => { GameSettings.BgmVolume = Mathf.RoundToInt(v); Refresh(); });
            Setup(sfxSlider, 0f, 100f, v => { GameSettings.SfxVolume = Mathf.RoundToInt(v); Refresh(); });
            if (languageDropdown != null)
            {
                languageDropdown.ClearOptions();
                languageDropdown.AddOptions(new List<string>(GameSettings.Languages));
                languageDropdown.onValueChanged.AddListener(i => GameSettings.Language = i);
            }
            if (mouseSlider != null)
            {
                mouseSlider.wholeNumbers = false;
                mouseSlider.minValue = GameSettings.MinMouse;
                mouseSlider.maxValue = GameSettings.MaxMouse;
                mouseSlider.onValueChanged.AddListener(v => { GameSettings.MouseSensitivity = v; Refresh(); });
            }

            if (actions != null)
            {
                map = Instantiate(actions).FindActionMap("Player", true);
                GameSettings.ApplyBindings(map);
                GameSettings.BindingsChanged += RefreshKeys;
                BuildKeyRows();
            }
            if (resetKeysButton != null) resetKeysButton.onClick.AddListener(ResetKeys);
        }

        static void Setup(Slider s, float min, float max, UnityEngine.Events.UnityAction<float> onChange)
        {
            if (s == null) return;
            s.minValue = min;
            s.maxValue = max;
            s.wholeNumbers = true;
            s.onValueChanged.AddListener(onChange);
            s.onValueChanged.AddListener(_ => SystemAudio.Once("ui_ttl_slider_tick", 0.6f, 0.12f)); // 드래그 중에는 드문드문
        }

        void BuildKeyRows()
        {
            if (keyRowTemplate == null) return;
            keyRowTemplate.gameObject.SetActive(false);
            foreach (var k in KeyList)
            {
                var action = map.FindAction(k.action);
                if (action == null) continue;
                int index = FindBinding(action, k.part);
                if (index < 0) continue;
                var go = Instantiate(keyRowTemplate.gameObject, keyRowTemplate.parent);
                go.name = "Key_" + k.label;
                go.SetActive(true);
                var name = go.transform.Find("Name")?.GetComponent<TMP_Text>();
                if (name != null) name.text = k.label;
                var row = new Row
                {
                    action = action,
                    bindingIndex = index,
                    button = go.transform.Find("KeyButton")?.GetComponent<Button>(),
                };
                row.keyLabel = row.button != null ? row.button.GetComponentInChildren<TMP_Text>(true) : null;
                if (row.button != null) row.button.onClick.AddListener(() => StartRebind(row));
                rows.Add(row);
            }
            // 기본값 버튼 줄은 키 목록 맨 아래
            if (resetKeysButton != null && resetKeysButton.transform.parent != null && resetKeysButton.transform.parent.parent == keyRowTemplate.parent)
                resetKeysButton.transform.parent.SetAsLastSibling();
        }

        // 키보드·마우스 묶음의 바인딩 번호 (합성이면 그 부분)
        static int FindBinding(InputAction action, string part)
        {
            var b = action.bindings;
            for (int i = 0; i < b.Count; i++)
            {
                if (b[i].isComposite) continue;
                if (string.IsNullOrEmpty(b[i].groups) || !b[i].groups.Contains(KeyboardGroup)) continue;
                if (part != null && (!b[i].isPartOfComposite || b[i].name != part)) continue;
                if (part == null && b[i].isPartOfComposite) continue;
                return i;
            }
            return -1;
        }

        // ---------- 화면 ----------

        void ShowTab(bool sound)
        {
            CancelRebind();
            if (soundPage != null) soundPage.SetActive(sound);
            if (controlsPage != null) controlsPage.SetActive(!sound);
            Skin(soundTab, sound ? tabOn : tabOff);
            Skin(controlsTab, sound ? tabOff : tabOn);
        }

        static void Skin(Button b, TabSkin s)
        {
            if (b == null || s == null || s.normal == null) return;
            if (b.image != null) { b.image.sprite = s.normal; b.image.color = Color.white; }
            b.spriteState = new SpriteState { highlightedSprite = s.highlighted, selectedSprite = s.highlighted, pressedSprite = s.pressed };
            var t = b.GetComponentInChildren<TMP_Text>(true);
            if (t != null)
            {
                t.color = s.textColor;
                if (s.textMaterial != null) t.fontSharedMaterial = s.textMaterial;
            }
        }

        void Refresh()
        {
            int bgm = GameSettings.BgmVolume, sfx = GameSettings.SfxVolume;
            if (bgmSlider != null) bgmSlider.SetValueWithoutNotify(bgm);
            if (bgmValue != null) bgmValue.text = bgm.ToString();
            if (sfxSlider != null) sfxSlider.SetValueWithoutNotify(sfx);
            if (sfxValue != null) sfxValue.text = sfx.ToString();
            if (languageDropdown != null) languageDropdown.SetValueWithoutNotify(GameSettings.Language);
            float m = GameSettings.MouseSensitivity;
            if (mouseSlider != null) mouseSlider.SetValueWithoutNotify(m);
            if (mouseValue != null) mouseValue.text = m.ToString("0.0");
            RefreshKeys();
        }

        void RefreshKeys()
        {
            if (map == null) return;
            if (rebinding == null) GameSettings.ApplyBindings(map);
            foreach (var r in rows)
            {
                if (r.keyLabel == null) continue;
                r.keyLabel.text = r == rebindingRow ? "키를 누르세요… (Esc 취소)" : KeyName(r.action, r.bindingIndex);
            }
        }

        static string KeyName(InputAction action, int index)
        {
            string s = action.GetBindingDisplayString(index, InputBinding.DisplayStringOptions.DontIncludeInteractions);
            if (string.IsNullOrEmpty(s)) return "-";
            switch (s)
            {
                case "LMB": return "마우스 왼쪽";
                case "RMB": return "마우스 오른쪽";
                case "MMB": return "마우스 휠 클릭";
                case "Space": return "스페이스";
                default: return s;
            }
        }

        // ---------- 키 바꾸기 ----------

        void StartRebind(Row row)
        {
            CancelRebind();
            rebindingRow = row;
            rebindingActive = true;
            RefreshKeys();
            map.Disable();
            string oldPath = row.action.bindings[row.bindingIndex].effectivePath;
            rebinding = row.action.PerformInteractiveRebinding(row.bindingIndex)
                .WithControlsExcluding("<Gamepad>")
                .WithControlsExcluding("<Mouse>/delta")
                .WithControlsExcluding("<Mouse>/position")
                .WithControlsExcluding("<Mouse>/scroll")
                .WithControlsExcluding("<Pointer>/position")
                .WithControlsExcluding("<Pointer>/delta")
                .WithCancelingThrough("<Keyboard>/escape")
                .OnMatchWaitForAnother(0.1f)
                .OnComplete(op => FinishRebind(row, oldPath))
                .OnCancel(op => FinishRebind(null, null))
                .Start();
        }

        void FinishRebind(Row row, string oldPath)
        {
            if (row != null)
            {
                string newPath = row.action.bindings[row.bindingIndex].effectivePath;
                // 같은 키를 쓰던 다른 동작은 내 예전 키로 바꾼다 (한 키 = 한 동작)
                foreach (var other in rows)
                {
                    if (other == row) continue;
                    if (other.action.bindings[other.bindingIndex].effectivePath == newPath)
                        other.action.ApplyBindingOverride(other.bindingIndex, oldPath);
                }
                GameSettings.SaveBindings(map);
            }
            var op2 = rebinding;
            rebinding = null;
            rebindingRow = null;
            rebindingActive = false;
            rebindEndFrame = Time.frameCount;
            op2?.Dispose();
            RefreshKeys();
        }

        void CancelRebind()
        {
            if (rebinding == null) return;
            rebinding.Cancel(); // OnCancel → FinishRebind(null)에서 정리된다
            if (rebinding != null) { rebinding.Dispose(); rebinding = null; }
            rebindingRow = null;
            rebindingActive = false;
        }

        void ResetKeys()
        {
            CancelRebind();
            map.RemoveAllBindingOverrides();
            GameSettings.ResetBindings();
            RefreshKeys();
        }
    }
}
