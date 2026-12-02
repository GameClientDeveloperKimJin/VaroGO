using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// 가시 넝쿨에 묶였을 때 안내 (2026-11-30, 예전 "묶였어요! ... (0/10)" 대체). 구출 안내(UI_RescuePrompt)와 같은 알약.
    ///   묶인 사람 화면:    [가시] 동료를 기다려요
    ///   구하러 온 사람 화면: [가시] 가시 풀기 [A] ⇄ [D]   (묶인 동료 가까이 갔을 때, 풀리면 숨김)
    /// 숫자(0/10)는 보여주지 않는다. PlayerController가 로컬 플레이어마다 하나 만든다 (PlayerTuning.thornPromptUi).
    /// </summary>
    public class ThornRescuePromptUI : MonoBehaviour
    {
        [SerializeField] TMP_FontAsset font;
        [SerializeField] Sprite pillSprite;
        [SerializeField] Sprite iconSprite;
        [SerializeField] Sprite keySprite;
        [SerializeField] string boundLabel = "동료를 기다려요";
        [SerializeField] string rescuerLabel = "가시 풀기";
        [Tooltip("A와 D 사이 기호. 글꼴에 없으면 ↔ 로 바꾼다")]
        [SerializeField] string swapSymbol = "⇄";

        [Header("크기 (기준 해상도 1920×1080)")]
        [SerializeField] float height = 56f;
        [SerializeField] float iconSize = 50f;
        [Tooltip("화면 아래에서 판 가운데까지 (px)")]
        [SerializeField] float bottomOffset = 300f;
        [SerializeField] float padLeft = 8f, padRight = 34f, spacing = 12f;
        [SerializeField] int sortingOrder = 55;

        [Header("색")]
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);

        PlayerController owner;
        RectTransform root;
        TMP_Text label;
        GameObject[] rescuerParts;
        int shownMode = -1;

        public void Bind(PlayerController p) => owner = p;

        void Awake()
        {
            Build();
            root.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            int mode = owner != null ? owner.ThornPromptMode : 0;
            if (mode != 0 && mode != shownMode)
            {
                shownMode = mode;
                label.text = mode == 1 ? boundLabel : rescuerLabel;
                foreach (var g in rescuerParts) g.SetActive(mode == 2);
            }
            bool on = mode != 0;
            if (root.gameObject.activeSelf != on) root.gameObject.SetActive(on);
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

            root = NewRect("Pill", (RectTransform)transform);
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0f);
            root.pivot = new Vector2(0.5f, 0.5f);
            root.anchoredPosition = new Vector2(0f, bottomOffset);
            root.sizeDelta = new Vector2(200f, height);
            var pill = root.gameObject.AddComponent<Image>();
            pill.sprite = pillSprite;
            pill.type = Image.Type.Sliced;
            pill.color = pillColor;
            pill.raycastTarget = false;
            if (pillSprite != null) pill.pixelsPerUnitMultiplier = Mathf.Max(0.01f, pillSprite.rect.height / height);
            var row = root.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(Mathf.RoundToInt(padLeft), Mathf.RoundToInt(padRight), 0, 0);
            row.spacing = spacing;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            root.gameObject.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

            var icon = NewRect("ThornIcon", root);
            Size(icon, iconSize, iconSize);
            Img(icon, iconSprite);

            var labelRt = NewRect("Label", root);
            label = Text(labelRt, boundLabel, Mathf.Round(height * 0.52f), textColor);
            labelRt.gameObject.AddComponent<LayoutElement>().preferredHeight = height;

            float keySize = Mathf.Round(height * 0.76f);
            var keyA = Key("KeyA", "A", keySize);
            var swap = NewRect("Swap", root);
            string sym = swapSymbol;
            if (font != null && !string.IsNullOrEmpty(sym) && !font.HasCharacter(sym[0], true, true)) sym = "↔";
            Text(swap, sym, Mathf.Round(height * 0.4f), textColor);
            swap.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
            var keyD = Key("KeyD", "D", keySize);
            rescuerParts = new[] { keyA.gameObject, swap.gameObject, keyD.gameObject };
        }

        RectTransform Key(string n, string letter, float size)
        {
            var key = NewRect(n, root);
            Size(key, size, size);
            Img(key, keySprite);
            var t = NewRect("Text", key);
            t.anchorMin = Vector2.zero;
            t.anchorMax = Vector2.one;
            t.offsetMin = t.offsetMax = Vector2.zero;
            Text(t, letter, Mathf.Round(size * 0.6f), keyTextColor);
            return key;
        }

        static void Size(RectTransform rt, float w, float h)
        {
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = w;
            le.preferredHeight = h;
        }

        static RectTransform NewRect(string n, RectTransform parent)
        {
            var go = new GameObject(n, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        static void Img(RectTransform rt, Sprite s)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = s;
            img.preserveAspect = true;
            img.raycastTarget = false;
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
