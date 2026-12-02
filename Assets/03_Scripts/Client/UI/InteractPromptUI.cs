using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// 상호작용 오브젝트가 "지금 E로 쓸 수 있다"고 알리는 창구 (2026-11-30).
    /// 오브젝트는 내 플레이어가 범위 안에 있는 동안 매 프레임(Update) Show를 부른다. 안 부르면 그 프레임에는 숨김.
    /// 여러 오브젝트가 부르면 플레이어에 가장 가까운 지점 하나만 띄운다.
    /// </summary>
    public static class InteractPrompt
    {
        static int frame = -1;
        static Vector3 point;
        static string label;
        static float bestSqr;

        /// <summary>화면 UI(InteractPromptUI)가 떠 있으면 true. false면 오브젝트가 예전 회색 글자(OnGUI)를 그리면 된다</summary>
        public static bool HasUi => InteractPromptUI.LiveCount > 0;

        /// <param name="local">범위 안의 내 플레이어</param>
        /// <param name="worldPoint">표시를 겹칠 지점 (손잡이 등)</param>
        /// <param name="actionLabel">동작 문구 (예 "당기기"). 비우면 링+화살표+E 키(A안), 있으면 알약 [E] 문구(B안)</param>
        public static void Show(PlayerController local, Vector3 worldPoint, string actionLabel = null)
        {
            if (local == null || !local.IsLocal) return;
            float d = (worldPoint - local.transform.position).sqrMagnitude;
            if (frame == Time.frameCount && d >= bestSqr) return;
            frame = Time.frameCount;
            point = worldPoint;
            label = actionLabel;
            bestSqr = d;
        }

        static int farFrame = -1;
        static readonly System.Collections.Generic.List<Vector3> farPoints = new System.Collections.Generic.List<Vector3>();

        /// <summary>
        /// 먼 표시(링만, 작고 옅게): 상호작용 오브젝트는 쓸 수 있는 상태면 거리와 상관없이 매 프레임 부른다.
        /// 얼마나 멀리까지 보일지는 UI(InteractPromptUI.farRange)가 정한다. 같은 프레임에 Show된 지점은 가까이 표시로 대신한다.
        /// </summary>
        public static void Hint(Vector3 worldPoint)
        {
            if (farFrame != Time.frameCount) { farFrame = Time.frameCount; farPoints.Clear(); }
            farPoints.Add(worldPoint);
        }

        internal static System.Collections.Generic.List<Vector3> FarPoints =>
            farFrame == Time.frameCount ? farPoints : null;

        internal static bool TryGet(out Vector3 p, out string l)
        {
            p = point;
            l = label;
            return frame == Time.frameCount;
        }
    }

    /// <summary>
    /// 상호작용 가능 표시 (아트 A안): 오브젝트 지점 위 금색 링 + 아래 화살표 + E 키. 문구가 오면 E 키 대신 알약 [E] 문구 (B안).
    /// 화면 크기 고정 (멀어도 작아지지 않음). 자기 화면에만. PlayerController가 로컬 플레이어마다 하나 만든다 (PlayerTuning.interactPromptUi).
    /// 링 깜빡임·커짐 연출은 연출 세션 몫.
    /// </summary>
    public class InteractPromptUI : MonoBehaviour
    {
        internal static int LiveCount;

        [SerializeField] TMP_FontAsset font;
        [SerializeField] Sprite ringSprite, arrowSprite, keySprite, pillSprite;

        [Header("크기 (기준 해상도 1920×1080)")]
        [SerializeField] float ringSize = 110f;
        [SerializeField] float arrowSize = 28f;
        [SerializeField] float keySize = 55f;
        [Tooltip("링·화살표·키 사이 간격")]
        [SerializeField] float gap = 4f;
        [Tooltip("B안 알약 높이")]
        [SerializeField] float pillHeight = 56f;
        [SerializeField] int sortingOrder = 54;

        [Header("먼 표시 (E 범위 밖, 링만)")]
        [Tooltip("이 거리(m) 안의 상호작용 지점에 작은 링을 띄운다. 0 = 먼 표시 끔")]
        [SerializeField] float farRange = 9f;
        [Tooltip("먼 링 크기 (가까이 링 대비 배율)")]
        [Range(0.2f, 1f)] [SerializeField] float farScale = 0.7f;
        [Range(0f, 1f)] [SerializeField] float farAlpha = 0.75f;

        [Header("색")]
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);

        PlayerController owner;
        Canvas canvas;
        RectTransform root, keyRt, pillRt, farRoot;
        readonly System.Collections.Generic.List<RectTransform> farRings = new System.Collections.Generic.List<RectTransform>();
        TMP_Text pillLabel;
        string shownLabel;

        public void Bind(PlayerController p) => owner = p;

        // 연출 세션용 읽기 전용 공개 값. 0 = 숨김, 1 = 멀리(링만), 2 = 가까이(E 키/알약)
        public int Stage { get; private set; }
        public RectTransform MarkerRoot => root;   // 가까이 표시 전체. 위치는 매 프레임 여기서 덮어씀 → 크기·알파만 건드릴 것
        public RectTransform KeyRoot => keyRt;     // A안 E 키 (활성일 때만 보임)
        public RectTransform PillRoot => pillRt;   // B안 알약 (활성일 때만 보임)
        public RectTransform FarRoot => farRoot;   // 먼 링 부모. 링은 풀링(FarRing)이라 개수가 바뀜
        public int ActiveFarCount { get; private set; }

        void OnEnable() => LiveCount++;
        void OnDisable() => LiveCount--;

        void Awake()
        {
            Build();
            root.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            bool on = Visible(out var screen, out var label);
            if (on)
            {
                float s = canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
                root.anchoredPosition = new Vector2(screen.x / s, screen.y / s);
                bool useLabel = !string.IsNullOrEmpty(label);
                if (keyRt.gameObject.activeSelf == useLabel) keyRt.gameObject.SetActive(!useLabel);
                if (pillRt.gameObject.activeSelf != useLabel) pillRt.gameObject.SetActive(useLabel);
                if (useLabel && shownLabel != label) { shownLabel = label; pillLabel.text = label; }
            }
            if (root.gameObject.activeSelf != on) root.gameObject.SetActive(on);
            UpdateFar(on);
            Stage = on ? 2 : (ActiveFarCount > 0 ? 1 : 0);
        }

        bool OwnerFree =>
            owner != null && owner.IsLocal && !owner.IsDead && !owner.IsBound && !owner.IsHanging
            && !PlayerInputReader.Blocked && !PlayerInputReader.MenuOpen && !PlayerInputReader.PauseOpen;

        bool Visible(out Vector3 screen, out string label)
        {
            screen = default;
            label = null;
            if (!OwnerFree) return false;
            if (!InteractPrompt.TryGet(out var p, out label)) return false;
            var cam = Camera.main;
            if (cam == null) return false;
            screen = cam.WorldToScreenPoint(p);
            return screen.z > 0f;
        }

        // 먼 표시: E 범위 밖이지만 farRange 안의 지점마다 작고 옅은 링. 가까이 표시 중인 지점은 뺀다. 물건을 들고 있으면 끔
        void UpdateFar(bool nearOn)
        {
            int used = 0;
            var pts = InteractPrompt.FarPoints;
            var cam = Camera.main;
            if (pts != null && cam != null && farRange > 0f && OwnerFree && !owner.IsCarrying)
            {
                InteractPrompt.TryGet(out var nearPoint, out _);
                float s = canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
                var me = owner.transform.position;
                foreach (var p in pts)
                {
                    if ((p - me).sqrMagnitude > farRange * farRange) continue;
                    if (nearOn && (p - nearPoint).sqrMagnitude < 0.04f) continue;
                    var sp = cam.WorldToScreenPoint(p);
                    if (sp.z <= 0f) continue;
                    var ring = FarRing(used++);
                    ring.anchoredPosition = new Vector2(sp.x / s, sp.y / s);
                    if (!ring.gameObject.activeSelf) ring.gameObject.SetActive(true);
                }
            }
            ActiveFarCount = used;
            for (int i = used; i < farRings.Count; i++)
                if (farRings[i].gameObject.activeSelf) farRings[i].gameObject.SetActive(false);
        }

        RectTransform FarRing(int i)
        {
            while (farRings.Count <= i)
            {
                var rt = NewRect("FarRing", farRoot);
                rt.anchorMin = rt.anchorMax = Vector2.zero;
                float size = ringSize * farScale;
                rt.sizeDelta = new Vector2(size, size);
                var img = Img(rt, ringSprite);
                img.color = new Color(1f, 1f, 1f, farAlpha);
                farRings.Add(rt);
            }
            return farRings[i];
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

            // 먼 링들 (가까이 표시보다 뒤에)
            farRoot = NewRect("FarRings", (RectTransform)transform);
            farRoot.anchorMin = farRoot.anchorMax = Vector2.zero;
            farRoot.sizeDelta = Vector2.zero;

            // root = 오브젝트 지점 (화면 왼쪽 아래 기준 좌표)
            root = NewRect("Marker", (RectTransform)transform);
            root.anchorMin = root.anchorMax = Vector2.zero;
            root.sizeDelta = Vector2.zero;

            var ring = NewRect("Ring", root);
            ring.sizeDelta = new Vector2(ringSize, ringSize);
            Img(ring, ringSprite);

            float arrowY = ringSize * 0.5f + gap + arrowSize * 0.5f;
            var arrow = NewRect("Arrow", root);
            arrow.sizeDelta = new Vector2(arrowSize, arrowSize);
            arrow.anchoredPosition = new Vector2(0f, arrowY);
            Img(arrow, arrowSprite);

            float topY = arrowY + arrowSize * 0.5f + gap;

            // A안: E 키
            keyRt = NewRect("KeyE", root);
            keyRt.sizeDelta = new Vector2(keySize, keySize);
            keyRt.anchoredPosition = new Vector2(0f, topY + keySize * 0.5f);
            Img(keyRt, keySprite);
            var keyText = NewRect("Text", keyRt);
            Stretch(keyText);
            Text(keyText, "E", Mathf.Round(keySize * 0.6f), keyTextColor);

            // B안: 알약 [E] 문구 (구출 안내와 같은 모양)
            pillRt = NewRect("Pill", root);
            pillRt.pivot = new Vector2(0.5f, 0f);
            pillRt.anchoredPosition = new Vector2(0f, topY);
            pillRt.sizeDelta = new Vector2(200f, pillHeight);
            var pill = Img(pillRt, pillSprite);
            pill.preserveAspect = false;
            pill.type = Image.Type.Sliced;
            pill.color = pillColor;
            if (pillSprite != null) pill.pixelsPerUnitMultiplier = Mathf.Max(0.01f, pillSprite.rect.height / pillHeight);
            var row = pillRt.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(12, 34, 0, 0);
            row.spacing = 12f;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            pillRt.gameObject.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            float k = Mathf.Round(pillHeight * 0.76f);
            var pk = NewRect("KeyE", pillRt);
            var pkLe = pk.gameObject.AddComponent<LayoutElement>();
            pkLe.preferredWidth = pkLe.preferredHeight = k;
            Img(pk, keySprite);
            var pkText = NewRect("Text", pk);
            Stretch(pkText);
            Text(pkText, "E", Mathf.Round(k * 0.6f), keyTextColor);
            var lbl = NewRect("Label", pillRt);
            pillLabel = Text(lbl, "", Mathf.Round(pillHeight * 0.52f), textColor);
            lbl.gameObject.AddComponent<LayoutElement>().preferredHeight = pillHeight;
            pillRt.gameObject.SetActive(false);
        }

        static RectTransform NewRect(string n, RectTransform parent)
        {
            var go = new GameObject(n, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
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
