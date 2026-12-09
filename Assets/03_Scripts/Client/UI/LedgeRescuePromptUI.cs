using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// 화면 아래 E 키 안내 알약 (2026-11-30 KJ 확정 D안). 처음엔 "[E] 끌어올리기" 전용, 지금은 E 안내 공용:
    ///   끌어올리기 · 던지기 · 잡기(밀 물체) · "앞으로 걸어 밀기 [E] 놓기" — 문구와 조건은 PlayerController.TryGetKeyPrompt.
    /// 돌을 들고 있으면 "[E] 던지기" 옆에 "[G] 놓기" 알약이 하나 더 뜬다 (TryGetSecondKeyPrompt, 두 알약을 가운데 정렬).
    /// 둥근 알약 판(9-slice) + (앞 문구) + E 키 그림 + 크림 글자. 폭은 글자에 맞춰 자동.
    /// 매달린 사람 화면에는 띄우지 않는다. 구출 QTE가 시작되면 QTE 화면이 대신 안내한다.
    /// PlayerController가 로컬 플레이어마다 하나 만들고 Bind(주인)를 부른다 (PlayerTuning.rescuePromptUi).
    /// </summary>
    public class LedgeRescuePromptUI : MonoBehaviour
    {
        [SerializeField] TMP_FontAsset font;
        [SerializeField] Sprite pillSprite;
        [SerializeField] Sprite keySprite;
        [SerializeField] string label = "끌어올리기";

        [Header("크기 (기준 해상도 1920×1080)")]
        [SerializeField] float height = 56f;
        [Tooltip("화면 아래에서 판 가운데까지 (px)")]
        [SerializeField] float bottomOffset = 300f;
        [SerializeField] float padLeft = 12f, padRight = 34f, spacing = 12f;
        [SerializeField] int sortingOrder = 55;
        [Tooltip("알약 두 개일 때 사이 간격 (px)")]
        [SerializeField] float pillGap = 16f;

        [Header("색")]
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);

        [Tooltip("알림 한 줄(방패 '한 명만' 등)을 알약 위 몇 px에 띄울지")]
        [SerializeField] float noticeGap = 70f;

        PlayerController owner;
        RectTransform root, second, noticeRoot;
        TMP_Text prefixText, actionText, secondKeyText, secondActionText, firstKeyText, noticeText;
        LayoutElement secondKeyLayout, firstKeyLayout;
        string shownPrefix, shownAction, shownKey, shownSecond, shownFirstKey = "E", shownNotice;

        public void Bind(PlayerController p) => owner = p;

        void Awake()
        {
            Build();
            root.gameObject.SetActive(false);
            second.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            string prefix = null, action = null;
            bool on = owner != null && owner.TryGetKeyPrompt(out prefix, out action);
            if (on)
            {
                // 첫 알약 키: 보통 E, 상자·방패를 들고 쓸 곳이 없으면 놓기 키(G)
                string firstKey = owner.FirstKeyName;
                if (shownFirstKey != firstKey)
                {
                    shownFirstKey = firstKey;
                    firstKeyText.text = firstKey;
                    firstKeyLayout.preferredWidth = Mathf.Max(firstKeyLayout.preferredHeight, firstKeyText.GetPreferredValues(firstKey).x + 16f);
                }
                if (shownAction != action) { shownAction = action; actionText.text = action; }
                if (shownPrefix != prefix)
                {
                    shownPrefix = prefix;
                    bool has = !string.IsNullOrEmpty(prefix);
                    prefixText.gameObject.SetActive(has);
                    if (has) prefixText.text = prefix;
                }
            }
            if (root.gameObject.activeSelf != on) root.gameObject.SetActive(on);

            string key = null, secondAction = null;
            bool two = on && owner.TryGetSecondKeyPrompt(out key, out secondAction);
            if (two)
            {
                if (shownKey != key)
                {
                    shownKey = key;
                    secondKeyText.text = key;
                    // 긴 키 이름은 키 그림을 넓힌다
                    secondKeyLayout.preferredWidth = Mathf.Max(secondKeyLayout.preferredHeight, secondKeyText.GetPreferredValues(key).x + 16f);
                }
                if (shownSecond != secondAction) { shownSecond = secondAction; secondActionText.text = secondAction; }
            }
            if (second.gameObject.activeSelf != two) second.gameObject.SetActive(two);

            // 두 알약을 묶어서 화면 가운데에
            float x1 = two ? -(second.rect.width + pillGap) * 0.5f : 0f;
            float x2 = two ? (root.rect.width + pillGap) * 0.5f : 0f;
            root.anchoredPosition = new Vector2(x1, bottomOffset);
            second.anchoredPosition = new Vector2(x2, bottomOffset);

            // 알림 한 줄 (키 그림 없는 알약). 메뉴가 열려 있으면 숨긴다
            string n = owner != null && !PlayerInputReader.MenuOpen && !PlayerInputReader.PauseOpen ? owner.NoticeText : null;
            bool showNotice = !string.IsNullOrEmpty(n);
            if (showNotice && shownNotice != n) { shownNotice = n; noticeText.text = n; }
            if (noticeRoot.gameObject.activeSelf != showNotice) noticeRoot.gameObject.SetActive(showNotice);
            if (showNotice) noticeRoot.anchoredPosition = new Vector2(0f, bottomOffset + noticeGap); // 키 알약 자리 위 (겹치지 않게 항상)
        }

        void Build()
        {
            if (font == null) font = TMP_Settings.defaultFontAsset;
            var canvas = GetComponent<Canvas>();
            if (canvas == null) canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = GetComponent<CanvasScaler>();
            if (scaler == null) scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            root = NewPill("Pill", "E", label, out prefixText, out firstKeyText, out firstKeyLayout, out actionText);
            second = NewPill("Pill2", "G", "놓기", out _, out secondKeyText, out secondKeyLayout, out secondActionText);
            // 알림: 키 그림을 끈 알약에 문구만
            noticeRoot = NewPill("Notice", "", "", out _, out _, out var noticeKey, out noticeText);
            noticeKey.gameObject.SetActive(false);
            noticeRoot.gameObject.SetActive(false);
        }

        // 알약 하나: (앞 문구) + 키 그림 + 동작 글자
        RectTransform NewPill(string n, string keyName, string actionName, out TMP_Text prefix, out TMP_Text keyText, out LayoutElement keyLe, out TMP_Text action)
        {
            var pillRt = NewRect(n, (RectTransform)transform);
            pillRt.anchorMin = pillRt.anchorMax = new Vector2(0.5f, 0f);
            pillRt.pivot = new Vector2(0.5f, 0.5f);
            pillRt.anchoredPosition = new Vector2(0f, bottomOffset);
            pillRt.sizeDelta = new Vector2(200f, height);
            var pill = pillRt.gameObject.AddComponent<Image>();
            pill.sprite = pillSprite;
            pill.type = Image.Type.Sliced;
            pill.color = pillColor;
            pill.raycastTarget = false;
            if (pillSprite != null) pill.pixelsPerUnitMultiplier = Mathf.Max(0.01f, pillSprite.rect.height / height);
            var row = pillRt.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(Mathf.RoundToInt(padLeft), Mathf.RoundToInt(padRight), 0, 0);
            row.spacing = spacing;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            var fit = pillRt.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

            // 앞 문구 (밀기 중 "앞으로 걸어 밀기" 등). 없으면 꺼 둔다
            var prefixRt = NewRect("Prefix", pillRt);
            prefix = Text(prefixRt, "", Mathf.Round(height * 0.52f), textColor);
            prefixRt.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
            prefixRt.gameObject.SetActive(false);

            float keySize = Mathf.Round(height * 0.76f);
            var key = NewRect("Key" + keyName, pillRt);
            keyLe = key.gameObject.AddComponent<LayoutElement>();
            keyLe.preferredWidth = keyLe.preferredHeight = keySize;
            var keyImg = key.gameObject.AddComponent<Image>();
            keyImg.sprite = keySprite;
            keyImg.raycastTarget = false;
            var keyTextRt = NewRect("Text", key);
            keyTextRt.anchorMin = Vector2.zero;
            keyTextRt.anchorMax = Vector2.one;
            keyTextRt.offsetMin = keyTextRt.offsetMax = Vector2.zero;
            keyText = Text(keyTextRt, keyName, Mathf.Round(keySize * 0.6f), keyTextColor);

            var labelRt = NewRect("Label", pillRt);
            action = Text(labelRt, actionName, Mathf.Round(height * 0.52f), textColor);
            labelRt.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
            return pillRt;
        }

        static RectTransform NewRect(string n, RectTransform parent)
        {
            var go = new GameObject(n, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        TMP_Text Text(RectTransform rt, string s, float size, Color c)
        {
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.text = s;
            t.fontSize = size;
            t.color = c;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            return t;
        }
    }
}
