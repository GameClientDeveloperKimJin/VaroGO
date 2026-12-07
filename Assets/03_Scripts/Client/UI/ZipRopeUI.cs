using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// 줄 활강(ZipRope) 화면 안내 (2026-12-02). 기다리는 단계(Phase.Waiting)에서만 뜨고, 출발(Sliding)하면 모두 숨긴다.
    ///   · 잡는 자리 표시: 손잡이 왼쪽(빨강)·오른쪽(파랑) 자리 위 작은 링. 빈 자리 = 옅은 링, 잡은 자리 = 그 색 동그라미로 채움
    ///   · 하단 중앙 알약: "파트너를 기다리는 중… (1/2)" (아직 다 안 잡았을 때), "[E] 놓기" (내가 매달려 있을 때)
    /// ZipRope.HasUi를 켜서 줄 활강의 임시 글자(OnGUI)를 끈다. PlayerController가 로컬 플레이어마다 하나 만든다 (PlayerTuning.zipRopeUi).
    /// 비행 포탈 안에서 파트너를 기다릴 때도 같은 대기 알약을 쓴다 (FlightPortal.TryGetWaiting, 2026-12-07).
    /// 잡기 안내("손잡이 잡기")는 ZipRope가 InteractPrompt로 직접 띄운다.
    /// </summary>
    public class ZipRopeUI : MonoBehaviour
    {
        [SerializeField] TMP_FontAsset font;
        [SerializeField] Sprite ringSprite, dotRed, dotBlue, pillSprite, keySprite;
        [SerializeField] string waitText = "파트너를 기다리는 중…";
        [SerializeField] string releaseText = "놓기";

        [Header("잡는 자리 표시 (기준 해상도 1920×1080)")]
        [SerializeField] float ringSize = 46f;
        [SerializeField] float dotSize = 30f;
        [Range(0f, 1f)] [SerializeField] float emptyAlpha = 0.7f;
        [Tooltip("이 거리(m) 안에서만 자리 표시를 띄운다")]
        [SerializeField] float showRange = 14f;

        [Header("하단 중앙 알약")]
        [SerializeField] float pillHeight = 56f;
        [SerializeField] Vector2 margin = new Vector2(60f, 90f);
        [SerializeField] float pillGap = 12f;
        [SerializeField] int sortingOrder = 54;
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);

        PlayerController owner;
        Canvas canvas;
        RectTransform markRoot, waitPill, releasePill;
        TMP_Text waitLabel;
        readonly System.Collections.Generic.List<Mark> marks = new System.Collections.Generic.List<Mark>();
        string shownWait;

        class Mark { public RectTransform root; public Image dot; }

        public void Bind(PlayerController p) => owner = p;

        /// <summary>대기 알약 (연출 세션용 읽기 전용. 위치는 이 파일이 정하니 크기·알파만 건드릴 것)</summary>
        public RectTransform WaitPill => waitPill;

        void OnEnable() { ZipRope.HasUi = true; FlightPortal.HasWaitUi = true; }
        void OnDisable() { ZipRope.HasUi = false; FlightPortal.HasWaitUi = false; }

        void Awake()
        {
            Build();
            waitPill.gameObject.SetActive(false);
            releasePill.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            bool free = owner != null && owner.IsLocal && !owner.IsDead
                && !PlayerInputReader.Blocked && !PlayerInputReader.MenuOpen && !PlayerInputReader.PauseOpen;
            int used = 0;
            bool showWait = false, showRelease = false;
            var cam = Camera.main;
            float s = canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
            string waitNow = null;
            foreach (var z in ZipRope.All)
            {
                if (z == null || !z.isActiveAndEnabled || z.Phase != ZipPhase.Waiting) continue;
                if (z.LocalHanging)
                {
                    showRelease = true;
                    if (z.HeldCount < z.NeededCount)
                    {
                        showWait = true;
                        waitNow = $"{waitText} ({z.HeldCount}/{z.NeededCount})";
                    }
                }
                if (!free || cam == null) continue;
                for (int i = 0; i < 2; i++)
                {
                    var role = i == 0 ? PlayerRole.A_Red : PlayerRole.B_Blue;
                    var p = z.GripPoint(role);
                    if ((p - owner.transform.position).sqrMagnitude > showRange * showRange) continue;
                    var sp = cam.WorldToScreenPoint(p);
                    if (sp.z <= 0f) continue;
                    var m = GetMark(used++);
                    m.root.anchoredPosition = new Vector2(sp.x / s, sp.y / s);
                    bool held = z.IsHeld(role);
                    m.dot.gameObject.SetActive(held);
                    if (held) m.dot.sprite = role == PlayerRole.A_Red ? dotRed : dotBlue;
                    if (!m.root.gameObject.activeSelf) m.root.gameObject.SetActive(true);
                }
            }
            for (int i = used; i < marks.Count; i++)
                if (marks[i].root.gameObject.activeSelf) marks[i].root.gameObject.SetActive(false);

            if (!showWait && FlightPortal.TryGetWaiting(out int inPortal, out int needPortal))
            {
                showWait = true;
                waitNow = $"{waitText} ({inPortal}/{needPortal})";
            }

            showWait &= free;
            showRelease &= free;
            if (showWait && shownWait != waitNow) { shownWait = waitNow; waitLabel.text = waitNow; }
            if (waitPill.gameObject.activeSelf != showWait) waitPill.gameObject.SetActive(showWait);
            if (releasePill.gameObject.activeSelf != showRelease) releasePill.gameObject.SetActive(showRelease);
        }

        Mark GetMark(int i)
        {
            while (marks.Count <= i)
            {
                var root = NewRect("GripMark", markRoot);
                root.anchorMin = root.anchorMax = Vector2.zero;
                root.sizeDelta = new Vector2(ringSize, ringSize);
                var ring = Img(root, ringSprite);
                ring.color = new Color(1f, 1f, 1f, emptyAlpha);
                var dotRt = NewRect("Dot", root);
                dotRt.sizeDelta = new Vector2(dotSize, dotSize);
                var dot = Img(dotRt, dotRed);
                marks.Add(new Mark { root = root, dot = dot });
            }
            return marks[i];
        }

        void Build()
        {
            if (font == null) font = TMP_Settings.defaultFontAsset;
            canvas = GetComponent<Canvas>();
            if (canvas == null) canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = GetComponent<CanvasScaler>();
            if (scaler == null) scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            markRoot = NewRect("GripMarks", (RectTransform)transform);
            markRoot.anchorMin = markRoot.anchorMax = Vector2.zero;
            markRoot.sizeDelta = Vector2.zero;

            // 위: 대기 문구, 아래: 놓기
            releasePill = Pill("ReleasePill", margin.y, out _, releaseText, true);
            waitPill = Pill("WaitPill", margin.y + pillHeight + pillGap, out waitLabel, waitText, false);
        }

        RectTransform Pill(string n, float bottom, out TMP_Text label, string text, bool withKey)
        {
            var rt = NewRect(n, (RectTransform)transform);
            // 하단 중앙 (2026-12-02 KJ)
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, bottom);
            rt.sizeDelta = new Vector2(200f, pillHeight);
            var pill = rt.gameObject.AddComponent<Image>();
            pill.sprite = pillSprite;
            pill.type = Image.Type.Sliced;
            pill.color = pillColor;
            pill.raycastTarget = false;
            if (pillSprite != null) pill.pixelsPerUnitMultiplier = Mathf.Max(0.01f, pillSprite.rect.height / pillHeight);
            var row = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(withKey ? 12 : 34, 34, 0, 0);
            row.spacing = 12f;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            rt.gameObject.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            if (withKey)
            {
                float k = Mathf.Round(pillHeight * 0.76f);
                var key = NewRect("KeyE", rt);
                var le = key.gameObject.AddComponent<LayoutElement>();
                le.preferredWidth = le.preferredHeight = k;
                Img(key, keySprite);
                var t = NewRect("Text", key);
                t.anchorMin = Vector2.zero;
                t.anchorMax = Vector2.one;
                t.offsetMin = t.offsetMax = Vector2.zero;
                Text(t, "E", Mathf.Round(k * 0.6f), keyTextColor);
            }
            var lbl = NewRect("Label", rt);
            label = Text(lbl, text, Mathf.Round(pillHeight * 0.52f), textColor);
            lbl.gameObject.AddComponent<LayoutElement>().preferredHeight = pillHeight;
            return rt;
        }

        static RectTransform NewRect(string n, RectTransform parent)
        {
            var go = new GameObject(n, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        static Image Img(RectTransform rt, Sprite s)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = s;
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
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
