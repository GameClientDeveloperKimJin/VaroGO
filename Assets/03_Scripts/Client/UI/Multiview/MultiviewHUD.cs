using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using VaroGO.Client.Multiview;

namespace VaroGO.Client.UI
{
    public enum MultiviewStatus { None, Respawning, Disconnected }

    /// <summary>
    /// 관전자 멀티뷰 HUD (2026-12-11, 기획서 v0.2 07 멀티뷰). 관전자 클라에서만 MultiviewController가 Create()로 만든다.
    /// 자기 Screen Space Overlay 캔버스를 코드로 만든다. 모양 리소스는 Resources/UI_MultiviewHUD 프리팹에 연결.
    /// 표시만 한다: 키 입력·카메라·네트워크는 MultiviewController(멀티뷰 세션) 담당.
    /// - 상단 중앙: "관전 중" 태그만 (모드 글자는 12-11 KJ 테스트로 뺌, ModeTag는 꺼 둠)
    /// - 이름표: 닉네임만, 팀 색. 분할 A 좌상단·B 우상단(바깥쪽), 단일 좌상단 하나. 화면 테두리 + 분할 가운데 구분선
    /// - 상태 배지: 부활 중 / 연결 끊김 (연결 끊김이면 그 화면을 어둡게)
    /// - 키 가이드: 하단 중앙(1·2·3·Tab·H, Esc 메뉴 표시는 뺌), 몇 초 뒤 흐려지고 NotifyKey()로 다시 보임. 단일 화면은 우하단에 다음 키 힌트
    /// - 관전 메뉴(Esc): 관전 종료 / 옵션 / 닫기 → 이벤트만 낸다. 자기 캔버스(menuSortingOrder)로 다른 UI 위에 뜨고, EventSystem이 없으면 만든다
    /// </summary>
    public class MultiviewHUD : MonoBehaviour
    {
        const string ResourcePath = "UI_MultiviewHUD";

        [Header("모양 (프리팹에 연결)")]
        [SerializeField] TMP_FontAsset font;
        [SerializeField] Material outlineMaterial;
        [Tooltip("이름표·관전 중 태그 (흰 알약, 색을 입힌다)")]
        [SerializeField] Sprite tagSprite;
        [Tooltip("모드 표시 (나무 이름판)")]
        [SerializeField] Sprite modeSprite;
        [Tooltip("배지·키 가이드 배경 (흰 알약, 어둡게 칠한다)")]
        [SerializeField] Sprite pillSprite;
        [SerializeField] Sprite keySprite;
        [SerializeField] Sprite panelSprite, titleBarSprite, primaryButton, primaryHover, primaryPressed, secondaryButton, secondaryHover, secondaryPressed;

        [Header("색")]
        [SerializeField] Color redColor = new Color(0.92f, 0.3f, 0.25f);
        [SerializeField] Color blueColor = new Color(0.3f, 0.55f, 0.95f);
        [SerializeField] Color spectateColor = new Color32(140, 90, 215, 255);
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 170);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color darkTextColor = new Color32(94, 56, 26, 255);
        [SerializeField] Color dividerColor = new Color32(25, 18, 12, 255);

        [Header("크기·시간")]
        [SerializeField] int sortingOrder = 60;
        [Tooltip("관전 메뉴만 따로 이 순서로 (일시정지 창 UI_PauseVoice 900보다 위)")]
        [SerializeField] int menuSortingOrder = 950;
        [SerializeField] float borderWidth = 6f;
        [SerializeField] float dividerWidth = 4f;
        [SerializeField] float tagHeight = 50f;
        [SerializeField] Vector2 margin = new Vector2(24f, 24f);
        [SerializeField] float guideFadeDelay = 5f;
        [Range(0f, 1f)] [SerializeField] float guideFadedAlpha = 0.25f;
        [SerializeField] float emphasisSeconds = 1.5f;

        [Header("문구")]
        [SerializeField] string spectatingText = "관전 중";
        [SerializeField] string splitText = "분할 화면";
        [SerializeField] string aText = "A 화면";
        [SerializeField] string bText = "B 화면";
        [SerializeField] string respawningText = "부활 중";
        [SerializeField] string disconnectedText = "연결 끊김";

        class View
        {
            public RectTransform area, tag, badge, shade;
            public Image[] border = new Image[4];
            public TMP_Text tagText, badgeText;
            public MultiviewStatus status;
            public string nick, team;
        }

        class Key
        {
            public Image bg;
            public TMP_Text keyText, labelText;
        }

        /// <summary>관전 종료(로비로) 버튼.</summary>
        public event Action LeaveRequested;
        /// <summary>옵션 버튼.</summary>
        public event Action OptionsRequested;

        public ViewMode Mode { get; private set; } = ViewMode.Split;
        public bool Visible { get; private set; } = true;
        public bool MenuOpen => menu != null && menu.gameObject.activeSelf;

        RectTransform root, hud, divider, modeTag, guide, nextHint, menu;
        CanvasGroup hudGroup, guideGroup;
        TMP_Text modeText, nextHintText;
        readonly View a = new View(), b = new View();
        Key keyA, keyB;
        bool hasA = true, hasB = true, hidden, built;
        float guideShownAt, emphasisAt = -10f;
        CursorLockMode prevLock;
        bool prevCursorVisible;

        /// <summary>관전자 클라에서만 호출. 프리팹(Resources/UI_MultiviewHUD)이 없으면 모양 없이 만든다.</summary>
        public static MultiviewHUD Create(Transform parent = null)
        {
            var prefab = Resources.Load<MultiviewHUD>(ResourcePath);
            var hud = prefab != null ? Instantiate(prefab, parent) : new GameObject("UI_MultiviewHUD").AddComponent<MultiviewHUD>();
            hud.name = "UI_MultiviewHUD";
            if (parent != null && hud.transform.parent != parent) hud.transform.SetParent(parent, false);
            hud.Build();
            return hud;
        }

        void Awake() => Build();

        // ---------- 호출 인터페이스 ----------

        /// <summary>모드 전환. 이름표 위치·테두리·구분선·다음 키 힌트를 맞춘다.</summary>
        public void Show(ViewMode mode, bool hasA, bool hasB)
        {
            Build();
            bool changed = mode != Mode;
            Mode = mode;
            this.hasA = hasA;
            this.hasB = hasB;
            if (changed) emphasisAt = Time.unscaledTime;
            Layout();
        }

        /// <summary>이름표 닉네임. 빈 문자열이면 "A · 레드"까지만.</summary>
        public void SetNames(string aName, string bName)
        {
            Build();
            a.nick = aName;
            b.nick = bName;
            ApplyNames();
        }

        // 이름표는 닉네임만 (없으면 팀 이름). 분할·단일 모두 (12-11 KJ 테스트)
        void ApplyNames()
        {
            foreach (var v in new[] { a, b })
            {
                v.tagText.text = string.IsNullOrWhiteSpace(v.nick) ? v.team : v.nick.Trim();
                FitTag(v);
            }
        }

        public void SetStatus(bool isA, MultiviewStatus status)
        {
            Build();
            var v = isA ? a : b;
            v.status = status;
            ApplyStatus(v);
        }

        /// <summary>H: HUD 숨기기/보이기 (구분선은 남긴다).</summary>
        public void ToggleVisible()
        {
            Visible = !Visible;
            NotifyKey();
            ApplyVisible();
        }

        /// <summary>멀티뷰 키를 누를 때마다. 흐려진 키 가이드를 다시 보인다.</summary>
        public void NotifyKey() => guideShownAt = Time.unscaledTime;

        /// <summary>컷신 동안 전부 끄기.</summary>
        public void SetHidden(bool value)
        {
            hidden = value;
            if (hidden) CloseMenu();
            ApplyVisible();
        }

        public void OpenMenu()
        {
            Build();
            if (menu == null || MenuOpen || hidden) return;
            EnsureEventSystem();
            prevLock = Cursor.lockState;
            prevCursorVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            menu.gameObject.SetActive(true);
        }

        public void CloseMenu()
        {
            if (!MenuOpen) return;
            menu.gameObject.SetActive(false);
            Cursor.lockState = prevLock;
            Cursor.visible = prevCursorVisible;
        }

        // ---------- 화면 ----------

        void Update()
        {
            if (!built) return;
            float since = Time.unscaledTime - guideShownAt;
            float fade = Mathf.Clamp01((since - guideFadeDelay) / 0.5f);
            guideGroup.alpha = Mathf.Lerp(1f, guideFadedAlpha, fade);

            float e = (Time.unscaledTime - emphasisAt) / Mathf.Max(0.01f, emphasisSeconds);
            float k = e < 1f ? Mathf.Sin(Mathf.Clamp01(e * 4f) * Mathf.PI) * (1f - e) : 0f;
            modeTag.localScale = Vector3.one * (1f + 0.18f * k);
        }

        void Layout()
        {
            bool split = Mode == ViewMode.Split;
            SetArea(a, split ? new Rect(0f, 0f, 0.5f, 1f) : new Rect(0f, 0f, 1f, 1f), Mode != ViewMode.B, false, split);
            SetArea(b, split ? new Rect(0.5f, 0f, 0.5f, 1f) : new Rect(0f, 0f, 1f, 1f), Mode != ViewMode.A, split, split);
            divider.gameObject.SetActive(split);
            modeTag.gameObject.SetActive(false); // 모드 글자는 어느 화면에서도 안 씀 (12-11 KJ 테스트)
            modeText.text = split ? splitText : Mode == ViewMode.A ? aText : bText;
            FitPill(modeTag, modeText, 70f, 200f);
            ApplyNames();

            // 키 가이드: 없는 쪽 키는 흐리게
            Dim(keyA, hasA);
            Dim(keyB, hasB);

            // 단일 화면: 우하단에 갈 수 있는 화면 두 가지
            nextHint.gameObject.SetActive(!split);
            if (!split)
            {
                string other = Mode == ViewMode.A ? (hasB ? "2 → B 화면 · " : "") : (hasA ? "1 → A 화면 · " : "");
                nextHintText.text = other + "3 → 분할";
                FitPill(nextHint, nextHintText, 40f, 120f);
            }
            NotifyKey();
            ApplyVisible();
        }

        void SetArea(View v, Rect r, bool on, bool tagRight, bool split)
        {
            v.area.gameObject.SetActive(on);
            v.area.anchorMin = r.min;
            v.area.anchorMax = r.max;
            v.area.offsetMin = v.area.offsetMax = Vector2.zero;
            // 분할 가운데 쪽 테두리는 구분선이 대신한다
            v.border[2].gameObject.SetActive(!(split && v == a)); // 오른쪽
            v.border[3].gameObject.SetActive(!(split && v == b)); // 왼쪽
            float x = tagRight ? 1f : 0f;
            float sx = tagRight ? -1f : 1f;
            Place(v.tag, new Vector2(x, 1f), new Vector2(sx * (margin.x + borderWidth), -(margin.y + borderWidth)));
            Place(v.badge, new Vector2(x, 1f), new Vector2(sx * (margin.x + borderWidth), -(margin.y + borderWidth + tagHeight + 10f)));
        }

        static void Place(RectTransform rt, Vector2 corner, Vector2 pos)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = corner;
            rt.anchoredPosition = pos;
        }

        void ApplyStatus(View v)
        {
            bool on = v.status != MultiviewStatus.None;
            v.badge.gameObject.SetActive(on);
            v.shade.gameObject.SetActive(v.status == MultiviewStatus.Disconnected);
            if (!on) return;
            v.badgeText.text = v.status == MultiviewStatus.Respawning ? respawningText : disconnectedText;
            FitPill(v.badge, v.badgeText, 40f, 100f);
        }

        void ApplyVisible()
        {
            if (!built) return;
            root.gameObject.SetActive(!hidden);
            hudGroup.alpha = Visible ? 1f : 0f;
        }

        static void Dim(Key k, bool on)
        {
            if (k == null) return;
            float al = on ? 1f : 0.35f;
            var c = k.bg.color; c.a = al; k.bg.color = c;
            k.keyText.alpha = al;
            k.labelText.alpha = al;
        }

        void FitTag(View v) => FitPill(v.tag, v.tagText, 44f, 140f);

        static void FitPill(RectTransform pill, TMP_Text t, float pad, float min)
        {
            t.ForceMeshUpdate();
            pill.sizeDelta = new Vector2(Mathf.Max(min, t.preferredWidth + pad), pill.sizeDelta.y);
        }

        // ---------- 만들기 ----------

        void Build()
        {
            if (built) return;
            built = true;

            var canvas = gameObject.GetComponent<Canvas>();
            if (canvas == null) canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = gameObject.GetComponent<CanvasScaler>();
            if (scaler == null) scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            if (gameObject.GetComponent<GraphicRaycaster>() == null) gameObject.AddComponent<GraphicRaycaster>();

            root = Stretch(NewRect("Root", (RectTransform)transform));
            hud = Stretch(NewRect("Hud", root));
            hudGroup = hud.gameObject.AddComponent<CanvasGroup>();
            hudGroup.blocksRaycasts = false;

            BuildView(a, "ViewA", redColor);
            BuildView(b, "ViewB", blueColor);

            divider = NewRect("Divider", root);
            divider.anchorMin = new Vector2(0.5f, 0f);
            divider.anchorMax = new Vector2(0.5f, 1f);
            divider.sizeDelta = new Vector2(dividerWidth, 0f);
            Img(divider, null, dividerColor);
            divider.SetAsFirstSibling(); // 모드 표시·키 가이드가 구분선 위에 그려지게

            BuildModeTag();
            BuildGuide();
            BuildNextHint();
            BuildMenu();

            a.team = "레드";
            b.team = "블루";
            ApplyStatus(a);
            ApplyStatus(b);
            Layout();
        }

        void BuildView(View v, string n, Color team)
        {
            v.area = Stretch(NewRect(n, hud));

            v.shade = Stretch(NewRect("Disconnected", v.area));
            Img(v.shade, null, new Color(0f, 0f, 0f, 0.55f));
            var shadeText = Text(Stretch(NewRect("Text", v.shade)), disconnectedText, 52f, textColor, true);
            shadeText.alignment = TextAlignmentOptions.Center;

            // 테두리: 아래·위·오른쪽·왼쪽
            for (int i = 0; i < 4; i++)
            {
                var rt = NewRect("Border" + i, v.area);
                bool horiz = i < 2;
                rt.anchorMin = i == 1 ? new Vector2(0f, 1f) : i == 2 ? new Vector2(1f, 0f) : Vector2.zero;
                rt.anchorMax = i == 0 ? new Vector2(1f, 0f) : i == 3 ? new Vector2(0f, 1f) : Vector2.one;
                rt.pivot = new Vector2(i == 2 ? 1f : 0f, i == 1 ? 1f : 0f);
                rt.sizeDelta = horiz ? new Vector2(0f, borderWidth) : new Vector2(borderWidth, 0f);
                rt.anchoredPosition = Vector2.zero;
                v.border[i] = Img(rt, null, team);
            }

            v.tag = NewRect("NameTag", v.area);
            v.tag.sizeDelta = new Vector2(220f, tagHeight);
            Img(v.tag, tagSprite, team);
            v.tagText = Text(Pad(NewRect("Text", v.tag), 22f), "", 28f, textColor, true);

            v.badge = NewRect("StatusBadge", v.area);
            v.badge.sizeDelta = new Vector2(140f, 42f);
            Img(v.badge, pillSprite, pillColor);
            v.badgeText = Text(Pad(NewRect("Text", v.badge), 20f), "", 24f, textColor, false);
        }

        void BuildModeTag()
        {
            var top = NewRect("Top", hud);
            Place(top, new Vector2(0.5f, 1f), new Vector2(0f, -margin.y));
            top.sizeDelta = new Vector2(10f, tagHeight);
            var layout = top.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = layout.childControlHeight = false;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            var fit = top.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

            var spec = NewRect("SpectatingTag", top);
            spec.sizeDelta = new Vector2(150f, tagHeight);
            Img(spec, tagSprite, spectateColor);
            var st = Text(Pad(NewRect("Text", spec), 22f), spectatingText, 28f, textColor, true);
            FitPill(spec, st, 44f, 120f);

            modeTag = NewRect("ModeTag", top);
            modeTag.sizeDelta = new Vector2(200f, tagHeight + 6f);
            Img(modeTag, modeSprite != null ? modeSprite : pillSprite, modeSprite != null ? Color.white : pillColor);
            modeText = Text(Pad(NewRect("Text", modeTag), 30f), splitText, 28f, textColor, true);
            modeText.rectTransform.offsetMin += new Vector2(0f, 6f); // 이름판 아래 꼭지만큼 위로
        }

        void BuildGuide()
        {
            guide = NewRect("KeyGuide", hud);
            Place(guide, new Vector2(0.5f, 0f), new Vector2(0f, margin.y + 10f));
            guide.sizeDelta = new Vector2(10f, 64f);
            Img(guide, pillSprite, pillColor);
            guideGroup = guide.gameObject.AddComponent<CanvasGroup>();
            var layout = guide.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(26, 30, 8, 8);
            layout.spacing = 8f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = layout.childControlHeight = false;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            var fit = guide.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

            keyA = AddKey("1", "A");
            keyB = AddKey("2", "B");
            AddKey("3", "분할");
            AddKey("Tab", "순환");
            AddKey("H", "숨김");
        }

        Key AddKey(string key, string label)
        {
            var k = new Key();
            var cap = NewRect("Key_" + key, guide);
            cap.sizeDelta = new Vector2(key.Length > 1 ? 64f : 46f, 46f);
            k.bg = Img(cap, keySprite, keySprite != null ? Color.white : new Color(1f, 0.93f, 0.8f));
            k.keyText = Text(Stretch(NewRect("Text", cap)), key, key.Length > 1 ? 20f : 24f, keyTextColor, false);
            k.keyText.rectTransform.offsetMin = new Vector2(0f, 4f);
            var lab = NewRect("Label_" + key, guide);
            k.labelText = Text(lab, label, 24f, textColor, false);
            k.labelText.ForceMeshUpdate();
            lab.sizeDelta = new Vector2(k.labelText.preferredWidth + 14f, 46f);
            return k;
        }

        void BuildNextHint()
        {
            nextHint = NewRect("NextKeyHint", hud);
            Place(nextHint, new Vector2(1f, 0f), new Vector2(-(margin.x + borderWidth), margin.y + borderWidth));
            nextHint.sizeDelta = new Vector2(200f, 44f);
            Img(nextHint, pillSprite, pillColor);
            nextHintText = Text(Pad(NewRect("Text", nextHint), 20f), "", 22f, textColor, false);
        }

        void BuildMenu()
        {
            menu = Stretch(NewRect("SpectatorMenu", root));
            var menuCanvas = menu.gameObject.AddComponent<Canvas>();
            menuCanvas.overrideSorting = true;
            menuCanvas.sortingOrder = menuSortingOrder;
            menu.gameObject.AddComponent<GraphicRaycaster>();
            var dim = Img(menu, null, new Color(0f, 0f, 0f, 0.6f));
            dim.raycastTarget = true;

            var win = NewRect("Window", menu);
            win.sizeDelta = new Vector2(620f, 500f);
            var wi = Img(win, panelSprite, panelSprite != null ? Color.white : new Color(0.95f, 0.85f, 0.65f));
            wi.raycastTarget = true;
            if (panelSprite != null) { wi.type = Image.Type.Sliced; wi.pixelsPerUnitMultiplier = 2f; }

            var header = NewRect("Header", win);
            Place(header, new Vector2(0.5f, 1f), new Vector2(0f, 24f));
            header.pivot = new Vector2(0.5f, 1f);
            header.sizeDelta = new Vector2(540f, 110f);
            var hi = Img(header, titleBarSprite, Color.white);
            if (titleBarSprite != null) { hi.type = Image.Type.Sliced; hi.pixelsPerUnitMultiplier = 2.6f; }
            else hi.enabled = false;
            Text(Pad(NewRect("TitleText", header), 40f), "관전 메뉴", 40f, textColor, true);

            var list = NewRect("Buttons", win);
            list.anchorMin = list.anchorMax = new Vector2(0.5f, 0.5f);
            // 버튼 3개(90) + 간격 2개(16) = 302. 제목판 아래 ~ 테두리 안쪽 사이 가운데에 둬서 위·아래 여백을 같게
            list.anchoredPosition = new Vector2(0f, -12f);
            list.sizeDelta = new Vector2(380f, 302f);
            var v = list.gameObject.AddComponent<VerticalLayoutGroup>();
            v.spacing = 16f;
            v.childAlignment = TextAnchor.MiddleCenter;
            v.childControlWidth = v.childControlHeight = false;
            v.childForceExpandWidth = v.childForceExpandHeight = false;

            MenuButton(list, "LeaveButton", "관전 종료", true, () => { CloseMenu(); LeaveRequested?.Invoke(); });
            MenuButton(list, "OptionsButton", "옵션", false, () => { CloseMenu(); OptionsRequested?.Invoke(); });
            MenuButton(list, "CloseButton", "닫기", false, CloseMenu);
            menu.gameObject.SetActive(false);
        }

        void MenuButton(RectTransform parent, string n, string label, bool primary, UnityEngine.Events.UnityAction onClick)
        {
            var rt = NewRect(n, parent);
            rt.sizeDelta = new Vector2(320f, 90f);
            var normal = primary ? primaryButton : secondaryButton;
            var img = Img(rt, normal, normal != null ? Color.white : new Color(0.85f, 0.7f, 0.45f));
            img.raycastTarget = true;
            if (normal != null) { img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = 2f; }
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            if (normal != null)
            {
                btn.transition = Selectable.Transition.SpriteSwap;
                btn.spriteState = new SpriteState
                {
                    highlightedSprite = primary ? primaryHover : secondaryHover,
                    selectedSprite = primary ? primaryHover : secondaryHover,
                    pressedSprite = primary ? primaryPressed : secondaryPressed,
                };
            }
            btn.onClick.AddListener(onClick);
            Text(Pad(NewRect("Label", rt), 10f), label, 34f, primary ? textColor : darkTextColor, primary);
        }

        // ---------- 도우미 ----------

        // 게임 씬에는 EventSystem이 없을 수 있다 (PauseMenu와 같은 방식)
        static void EnsureEventSystem()
        {
            if (!Application.isPlaying || EventSystem.current != null) return;
            new GameObject("EventSystem (MultiviewHUD)", typeof(EventSystem), typeof(InputSystemUIInputModule));
        }

        static RectTransform NewRect(string n, RectTransform parent)
        {
            var go = new GameObject(n, typeof(RectTransform));
            go.layer = parent != null ? parent.gameObject.layer : 5;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        static RectTransform Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        static RectTransform Pad(RectTransform rt, float x)
        {
            Stretch(rt);
            rt.offsetMin = new Vector2(x * 0.5f, 0f);
            rt.offsetMax = new Vector2(-x * 0.5f, 0f);
            return rt;
        }

        static Image Img(RectTransform rt, Sprite s, Color c)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = s;
            img.color = c;
            img.raycastTarget = false;
            if (s != null && s.border != Vector4.zero) img.type = Image.Type.Sliced;
            return img;
        }

        TMP_Text Text(RectTransform rt, string s, float size, Color c, bool outline)
        {
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            if (outline && outlineMaterial != null) t.fontSharedMaterial = outlineMaterial;
            t.text = s;
            t.fontSize = size;
            t.color = c;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            return t;
        }
    }
}
