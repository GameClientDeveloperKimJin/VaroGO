using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// 매달린 동료 옆에 섰을 때 구하는 사람 화면에만 뜨는 안내 "[E] 끌어올리기" (2026-11-30 KJ 확정 D안).
    /// 둥근 알약 판(9-slice) + 왼쪽 E 키 그림 + 크림 글자. 폭은 글자에 맞춰 자동.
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

        [Header("색")]
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);

        PlayerController owner;
        RectTransform root;

        public void Bind(PlayerController p) => owner = p;

        void Awake()
        {
            Build();
            root.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            bool on = owner != null && owner.ShowLedgeRescuePrompt;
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
            var fit = root.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

            float keySize = Mathf.Round(height * 0.76f);
            var key = NewRect("KeyE", root);
            var keyLe = key.gameObject.AddComponent<LayoutElement>();
            keyLe.preferredWidth = keyLe.preferredHeight = keySize;
            var keyImg = key.gameObject.AddComponent<Image>();
            keyImg.sprite = keySprite;
            keyImg.preserveAspect = true;
            keyImg.raycastTarget = false;
            var keyTextRt = NewRect("Text", key);
            keyTextRt.anchorMin = Vector2.zero;
            keyTextRt.anchorMax = Vector2.one;
            keyTextRt.offsetMin = keyTextRt.offsetMax = Vector2.zero;
            Text(keyTextRt, "E", Mathf.Round(keySize * 0.6f), keyTextColor);

            var labelRt = NewRect("Label", root);
            var t = Text(labelRt, label, Mathf.Round(height * 0.52f), textColor);
            var le = labelRt.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = height;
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
