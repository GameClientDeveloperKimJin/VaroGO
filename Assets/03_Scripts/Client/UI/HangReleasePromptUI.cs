using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// 매달려 있는 내 화면에만 뜨는 "[Space] 놓고 떨어지기" 안내 (2026-12-02). 구출 안내(UI_RescuePrompt)와 같은 알약.
    /// 표시 조건은 PlayerController.HangReleasePrompt (QTE 중·사망·셀프클라임이면 false).
    /// 키 그림: UI_Rescue_KeySpace (가로 키, 좌우 9-slice).
    /// PlayerController가 로컬 플레이어마다 하나 만든다 (PlayerTuning.hangPromptUi).
    /// </summary>
    public class HangReleasePromptUI : MonoBehaviour
    {
        [SerializeField] TMP_FontAsset font;
        [SerializeField] Sprite pillSprite;
        [SerializeField] Sprite keySprite;
        [SerializeField] string label = "놓고 떨어지기";
        [Tooltip("키 그림 위에 쓰는 글자 (Space, E 등)")]
        [SerializeField] string keyText = "Space";

        [Header("크기 (기준 해상도 1920×1080)")]
        [SerializeField] float height = 56f;
        [Tooltip("화면 아래에서 판 가운데까지 (px). 구출 안내와 같은 높이")]
        [SerializeField] float bottomOffset = 300f;
        [SerializeField] float keyWidth = 84f;
        [SerializeField] float padLeft = 12f, padRight = 34f, spacing = 11f;
        [SerializeField] int sortingOrder = 55;

        [Header("색")]
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);

        PlayerController owner;
        RectTransform root;

        bool manualVisible;

        public void Bind(PlayerController p) => owner = p;

        /// <summary>
        /// 플레이어에 묶지 않고 쓰는 경우(Z1 관측 장치의 "[E] 돌아가기" 등): 띄우는 쪽이 직접 켜고 끈다.
        /// 메뉴·일시정지 중에는 켜 두어도 숨는다.
        /// </summary>
        public void SetVisible(bool on) => manualVisible = on;

        void Awake()
        {
            Build();
            root.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            bool on = (owner != null ? owner.HangReleasePrompt : manualVisible)
                && !PlayerInputReader.MenuOpen && !PlayerInputReader.PauseOpen;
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

            float k = Mathf.Round(height * 0.76f);
            var key = NewRect("KeySpace", root);
            var le = key.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = keyWidth;
            le.preferredHeight = k;
            var img = key.gameObject.AddComponent<Image>();
            img.sprite = keySprite;
            img.type = Image.Type.Sliced; // 좌우 9-slice (UI_Rescue_KeySpace)
            img.preserveAspect = false;
            img.raycastTarget = false;
            var kt = NewRect("Text", key);
            kt.anchorMin = Vector2.zero;
            kt.anchorMax = Vector2.one;
            kt.offsetMin = kt.offsetMax = Vector2.zero;
            // 한 글자 키(E)는 글자를 키우고, 긴 글자(Space)는 기존 크기
            Text(kt, keyText, Mathf.Round(k * (keyText != null && keyText.Length <= 1 ? 0.6f : 0.42f)), keyTextColor);

            var lbl = NewRect("Label", root);
            lbl.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
            Text(lbl, label, Mathf.Round(height * 0.52f), textColor);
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
