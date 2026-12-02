using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// Stage2 Z5 거꾸로 문 미로 안내 (사용자 결정 2026-12-02: 정식 UI). 내 캐릭터가 미로 안에 있을 때만 보인다.
    /// - 위: 공동 문 열기 기회 (1/0) + 기회를 쓴 뒤 방을 옮긴 사람 (빨강·파랑 점이 밝아짐)
    /// - 아래: 문 앞 안내 ("[E] 문 열기" / 동료 색 문 / 기회 없음 / 열린 문). 구출 안내(LedgeRescuePromptUI)와 같은 알약 판.
    /// - 가운데 위: 알림 (붕괴, 새 배치, 통과) 잠깐
    /// 그림·폰트는 구출 UI 것을 재사용한다 (UI_RescuePrompt / UI_RescueBar).
    /// </summary>
    public class DoorMazeHud : MonoBehaviour
    {
        [SerializeField] DoorMaze maze;
        [SerializeField] TMP_FontAsset font;
        [SerializeField] Sprite pillSprite;
        [SerializeField] Sprite keySprite;
        [SerializeField] Sprite redDot;
        [SerializeField] Sprite blueDot;

        [Header("크기 (기준 해상도 1920×1080)")]
        [SerializeField] float height = 56f;
        [Tooltip("화면 아래에서 문 안내 가운데까지 (px)")]
        [SerializeField] float promptBottom = 300f;
        [Tooltip("화면 위에서 기회 판 가운데까지 (px)")]
        [SerializeField] float creditTop = 90f;
        [Tooltip("화면 위에서 알림 가운데까지 (px)")]
        [SerializeField] float noticeTop = 200f;
        [SerializeField] float noticeSeconds = 2.5f;
        [SerializeField] int sortingOrder = 54;

        [Header("색")]
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);
        [SerializeField] Color creditOnColor = new Color32(255, 214, 120, 255);
        [SerializeField] Color creditOffColor = new Color32(170, 160, 150, 255);
        [SerializeField] Color dotDim = new Color(1f, 1f, 1f, 0.25f);

        RectTransform prompt, credit, notice;
        RectTransform promptKey;
        TMP_Text promptText, creditText, noticeText;
        Image dotRed, dotBlue;
        float noticeUntil;

        void Awake()
        {
            Build();
            prompt.gameObject.SetActive(false);
            credit.gameObject.SetActive(false);
            notice.gameObject.SetActive(false);
        }

        void OnEnable() { if (maze != null) maze.Notice += ShowNotice; }
        void OnDisable() { if (maze != null) maze.Notice -= ShowNotice; }

        void ShowNotice(string msg)
        {
            noticeText.text = msg;
            noticeUntil = Time.time + noticeSeconds;
        }

        void LateUpdate()
        {
            bool noticeOn = Time.time < noticeUntil;
            if (notice.gameObject.activeSelf != noticeOn) notice.gameObject.SetActive(noticeOn);

            var s = maze != null ? maze.State : null;
            bool inMaze = s != null && s.Ready && maze.ViewerInMaze;
            if (credit.gameObject.activeSelf != inMaze) credit.gameObject.SetActive(inMaze);
            if (inMaze)
            {
                creditText.text = s.Credit ? "문 열기 기회 1" : "문 열기 기회 0 · 둘 다 다른 방으로 옮기면 다시 1";
                creditText.color = s.Credit ? creditOnColor : creditOffColor;
                bool showDots = !s.Credit;
                dotRed.gameObject.SetActive(showDots);
                dotBlue.gameObject.SetActive(showDots);
                dotRed.color = (s.MovedMask & 1) != 0 ? Color.white : dotDim;
                dotBlue.color = (s.MovedMask & 2) != 0 ? Color.white : dotDim;
            }

            string label = null; bool key = false;
            if (inMaze)
            {
                switch (maze.Hint)
                {
                    case DoorMaze.DoorHint.Open: label = "문 열기"; key = true; break;
                    case DoorMaze.DoorHint.PartnerColor: label = "동료 색 문이에요 · 동료가 열 수 있어요"; break;
                    case DoorMaze.DoorHint.NoCredit: label = "기회가 없어요 · 둘 다 다른 방으로 옮기세요"; break;
                    case DoorMaze.DoorHint.AlreadyOpen: label = "열린 문 · 둘 다 지나갈 수 있어요"; break;
                }
            }
            bool on = label != null;
            if (prompt.gameObject.activeSelf != on) prompt.gameObject.SetActive(on);
            if (on)
            {
                if (promptText.text != label) promptText.text = label;
                if (promptKey.gameObject.activeSelf != key) promptKey.gameObject.SetActive(key);
            }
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

            // 아래: 문 안내 (구출 안내와 같은 모양)
            prompt = Pill("DoorPrompt", new Vector2(0.5f, 0f), new Vector2(0f, promptBottom));
            promptKey = KeyIcon(prompt);
            promptText = Label(prompt, "문 열기");

            // 위: 기회 판
            credit = Pill("Credit", new Vector2(0.5f, 1f), new Vector2(0f, -creditTop));
            dotRed = Dot(credit, "MovedRed", redDot);
            dotBlue = Dot(credit, "MovedBlue", blueDot);
            creditText = Label(credit, "문 열기 기회 1");
            // 점은 글자 앞에 둔다
            dotRed.transform.SetAsFirstSibling();
            dotBlue.transform.SetSiblingIndex(1);

            // 가운데 위: 알림
            notice = Pill("Notice", new Vector2(0.5f, 1f), new Vector2(0f, -noticeTop));
            noticeText = Label(notice, "");
        }

        RectTransform Pill(string n, Vector2 anchor, Vector2 pos)
        {
            var rt = NewRect(n, (RectTransform)transform);
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(200f, height);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = pillSprite;
            img.type = Image.Type.Sliced;
            img.color = pillColor;
            img.raycastTarget = false;
            if (pillSprite != null) img.pixelsPerUnitMultiplier = Mathf.Max(0.01f, pillSprite.rect.height / height);
            var row = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(16, 34, 0, 0);
            row.spacing = 12f;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            var fit = rt.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            return rt;
        }

        RectTransform KeyIcon(RectTransform parent)
        {
            float size = Mathf.Round(height * 0.76f);
            var key = NewRect("KeyE", parent);
            var le = key.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = le.preferredHeight = size;
            var img = key.gameObject.AddComponent<Image>();
            img.sprite = keySprite;
            img.preserveAspect = true;
            img.raycastTarget = false;
            var t = NewRect("Text", key);
            t.anchorMin = Vector2.zero; t.anchorMax = Vector2.one; t.offsetMin = t.offsetMax = Vector2.zero;
            Text(t, "E", Mathf.Round(size * 0.6f), keyTextColor);
            return key;
        }

        Image Dot(RectTransform parent, string n, Sprite sprite)
        {
            float size = Mathf.Round(height * 0.5f);
            var rt = NewRect(n, parent);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = le.preferredHeight = size;
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
        }

        TMP_Text Label(RectTransform parent, string s)
        {
            var rt = NewRect("Label", parent);
            var t = Text(rt, s, Mathf.Round(height * 0.5f), textColor);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = height;
            return t;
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
