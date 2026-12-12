using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// Stage2 Z5 거꾸로 문 미로 안내 (기획 v1.0). 내 캐릭터가 앞마당이나 미로 안에 있을 때만 보인다.
    /// - 위: 팀 열쇠 수. 열린 문 색은 앞의 동그라미 색으로만 보여준다
    /// - 아래: E로 할 수 있는 일 ("[E] 문 열기" / "조사하기" / 문 사이에서 물러나기 …). 못 여는 문(상대 색·열쇠 없음)은 안 뜨고 E를 눌렀을 때 알림만 뜬다. 구출 안내와 같은 알약 판.
    /// - 가운데: 읽기 창. 읽는 물건마다 패널 그림이 다르다 (일기·벽화 = 4×4 지도 + 글, 부엉이 비문, 태양·달 단서판). 치수는 05_Docs/02_아트/Z5_미로_UI패널_규격.md
    /// - 가운데 위: 알림 (함정, 열쇠, 문 전환, 막힘, 새 배치, 봉인) 잠깐. 막힘이면 알림 밑에 "N초 뒤 새 미로"가 함께 떠 있다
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
        [Tooltip("화면 아래에서 E 안내 가운데까지 (px)")]
        [SerializeField] float promptBottom = 300f;
        [Tooltip("화면 위에서 열쇠 판 가운데까지 (px)")]
        [SerializeField] float statusTop = 90f;
        [Tooltip("화면 위에서 알림 가운데까지 (px)")]
        [SerializeField] float noticeTop = 200f;
        [SerializeField] float noticeSeconds = 3f;
        [SerializeField] float readFontSize = 30f;
        [Tooltip("읽기 창 가운데가 화면 가운데에서 위로 올라간 높이 (px)")]
        [SerializeField] float readRaise = 40f;
        [SerializeField] int sortingOrder = 54;

        [Header("패널 그림 (KIMJIN_ArtWork/UI/Maze, 화면 크기의 2배 파일)")]
        [SerializeField] Sprite diaryPanel;
        [SerializeField] Sprite diaryMap;
        [SerializeField] Sprite diaryMark;
        [SerializeField] Sprite muralPanel;
        [SerializeField] Sprite muralMap;
        [SerializeField] Sprite muralMark;
        [SerializeField] Sprite owlPanel;
        [SerializeField] Sprite clueSunPanel;
        [Tooltip("검은 달 단서판: 0 = 흠집 하나, 1 = 흠집 둘")]
        [SerializeField] Sprite[] clueMoonPanels = new Sprite[2];

        [Header("색")]
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);

        // 패널별 글자색 (아트_UI 추천값)
        static readonly Color InkColor = new Color32(62, 36, 18, 255);
        static readonly Color MuralColor = new Color32(232, 240, 250, 255);
        static readonly Color OwlColor = new Color32(245, 235, 212, 255);
        static readonly Color SunColor = new Color32(255, 226, 156, 255);
        static readonly Color MoonColor = new Color32(214, 228, 252, 255);

        RectTransform prompt, status, notice, countdown, reading;
        RectTransform promptKey;
        TMP_Text promptText, statusText, noticeText, countdownText, readBody;
        Image statusDot;
        Image readImage, mapImage, markImage;
        Material outlined; // 어두운 패널용 검은 외곽선 글자
        float noticeUntil;
        // 관전 화면용 사본: watched가 있으면 그 플레이어 시점을 watchedCamera 영역에 그린다
        PlayerController watched;
        Camera watchedCamera;
        readonly System.Collections.Generic.Dictionary<PlayerController, DoorMazeHud> spectatorHuds = new System.Collections.Generic.Dictionary<PlayerController, DoorMazeHud>();
        Canvas rootCanvas;

        void Awake()
        {
            Build();
            prompt.gameObject.SetActive(false);
            status.gameObject.SetActive(false);
            notice.gameObject.SetActive(false);
            reading.gameObject.SetActive(false);
            countdown.gameObject.SetActive(false);
        }

        void OnEnable() { if (maze != null) maze.Notice += ShowNotice; }
        void OnDisable() { if (maze != null) maze.Notice -= ShowNotice; }
        void OnDestroy()
        {
            if (outlined != null) Destroy(outlined);
            foreach (var h in spectatorHuds.Values) if (h != null) Destroy(h.gameObject);
        }

        // 관전자 PC: 원본 화면은 숨기고, 보고 있는 플레이어마다 사본을 하나씩 만든다
        void UpdateSpectatorHuds()
        {
            bool spectator = TeamView.SpectatorView;
            if (rootCanvas.enabled == spectator) rootCanvas.enabled = !spectator;
            if (!spectator && spectatorHuds.Count == 0) return;
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.SpectatorViewed) continue;
                if (spectatorHuds.TryGetValue(p, out var old) && old != null && old.watchedCamera == p.SpectatorCamera) continue;
                if (old != null) Destroy(old.gameObject);
                var copy = Instantiate(gameObject, transform.parent).GetComponent<DoorMazeHud>();
                copy.name = name + " (관전 " + p.Role + ")";
                copy.watched = p;
                copy.watchedCamera = p.SpectatorCamera;
                copy.rootCanvas.enabled = true;
                SpectatorCanvas.Attach(copy.gameObject, p.SpectatorCamera);
                spectatorHuds[p] = copy;
            }
        }

        void ShowNotice(string msg)
        {
            noticeText.text = msg;
            noticeUntil = Time.time + noticeSeconds;
        }

        void LateUpdate()
        {
            bool copy = watchedCamera != null;
            if (copy && (watched == null || !watched.SpectatorViewed)) { Destroy(gameObject); return; }
            if (!copy) UpdateSpectatorHuds();

            var st = maze != null ? maze.State : null;
            var look = new DoorMaze.ViewerLook();
            if (copy && maze != null) look = maze.LookFor(watched);
            else if (maze != null)
                look = new DoorMaze.ViewerLook { inZone = maze.ViewerInZone, inMaze = maze.ViewerInMaze, kind = maze.FocusKind, index = maze.FocusIndex, block = maze.FocusBlock };
            var readingKind = maze != null ? maze.ReadingKind : DoorMaze.Target.None;
            int readingIndex = maze != null ? maze.ReadingIndex : -1;
            if (copy)
            {
                readingKind = watched.MazeReading == 0 ? DoorMaze.Target.None : (DoorMaze.Target)(watched.MazeReading >> 8);
                readingIndex = (watched.MazeReading & 0xff) - 1;
            }
            bool inZone = st != null && st.Ready && look.inZone && maze.View != null;
            var s = inZone ? st.Snap : null;

            // 알림. 막힌 동안에는 "미로 실패!"를 계속 띄우고 바로 밑에 남은 초를 보여준다
            bool stuck = inZone && s.Stuck;
            Show(notice, (!copy || inZone) && (Time.time < noticeUntil || (stuck && noticeText.text.Length > 0)));
            Show(countdown, stuck);
            if (stuck) SetText(countdownText, Mathf.CeilToInt(st.StuckRemaining) + "초 뒤 새 미로");

            // 위: 열쇠·열린 색
            bool showStatus = inZone && (look.inMaze || s.Entered != 0);
            Show(status, showStatus);
            if (showStatus)
            {
                SetText(statusText, "팀 열쇠 " + s.Inventory);
                statusDot.sprite = s.Open == 0 ? redDot : blueDot;
            }

            // 아래: E 안내
            string label = null; bool key = false;
            if (inZone) Label(look.kind, look.index, look.block, readingKind, readingIndex, out label, out key);
            bool on = label != null;
            Show(prompt, on);
            if (on)
            {
                SetText(promptText, label);
                if (promptKey.gameObject.activeSelf != key) promptKey.gameObject.SetActive(key);
            }

            // 가운데: 읽기 창
            bool read = inZone && readingKind != DoorMaze.Target.None;
            Show(reading, read);
            if (read) FillReading(readingKind, readingIndex);
        }

        void Label(DoorMaze.Target kind, int index, DoorMaze.Block block, DoorMaze.Target readingKind, int readingIndex, out string label, out bool key)
        {
            label = null; key = true;
            switch (kind)
            {
                case DoorMaze.Target.EntryPortal:
                    if (block == DoorMaze.Block.OtherPortal) { label = "캐릭터와 맞는 포탈로 이동하세요"; key = false; }
                    else if (block == DoorMaze.Block.Cooldown) { label = "미로가 바뀌는 중이에요"; key = false; }
                    else label = "미로로 들어가기";
                    break;
                case DoorMaze.Target.Key: label = "열쇠 줍기"; break;
                case DoorMaze.Target.Clue: label = readingKind == kind && readingIndex == index ? "닫기" : "조사하기"; break;
                case DoorMaze.Target.Remains: label = readingKind == kind && readingIndex == index ? "닫기" : (index == 0 ? "낡은 지도와 일기 보기" : "낡은 지도와 벽화 보기"); break;
                case DoorMaze.Target.Owl: label = readingKind == kind && readingIndex == index ? "닫기" : "조사하기"; break;
                case DoorMaze.Target.Seal:
                    label = block == DoorMaze.Block.None ? "봉인 풀기" : "조사하기";
                    break;
                case DoorMaze.Target.Door:
                    switch (block)
                    {
                        case DoorMaze.Block.OtherDoor:
                        case DoorMaze.Block.NoKeys: break; // 안내 없음. E를 누르면 알림만 (사용자 결정 2026-12-12)
                        case DoorMaze.Block.Pinch: label = "문 사이에서 한 걸음 물러나 주세요"; key = false; break;
                        case DoorMaze.Block.Cooldown: label = "잠시 뒤에 다시"; key = false; break;
                        default: label = "문 열기"; break;
                    }
                    break;
            }
        }

        void FillReading(DoorMaze.Target kind, int i)
        {
            bool map = kind == DoorMaze.Target.Remains;
            Show(mapImage.rectTransform, map);
            if (map)
            {
                bool diary = i == 0;
                Page(diary ? diaryPanel : muralPanel, new Vector2(900f, 400f), new Rect(365f, 90f, 495f, 220f), diary ? InkColor : MuralColor, !diary, TextAlignmentOptions.Left);
                SetText(readBody, diary ? DoorMaze.DiaryText : DoorMaze.MuralText);
                SetSprite(mapImage, diary ? diaryMap : muralMap);
                SetSprite(markImage, diary ? diaryMark : muralMark);
                // 지도: 바깥 여백 14, 칸 52, 간격 8. 첫 줄 = 북쪽, 첫 칸 = 서쪽
                int room = maze.RemainsRoom(i);
                Show(markImage.rectTransform, room >= 0);
                if (room >= 0) markImage.rectTransform.anchoredPosition = new Vector2(14f + 60f * (room % 4), -(14f + 60f * (room / 4)));
            }
            else if (kind == DoorMaze.Target.Owl)
            {
                Page(owlPanel, new Vector2(900f, 300f), new Rect(270f, 70f, 580f, 160f), OwlColor, true, TextAlignmentOptions.Center);
                SetText(readBody, DoorMazeNorthLandmarks.Hint.Replace(". ", ".\n")); // 문장마다 한 줄
            }
            else
            {
                bool sun = maze.View.ClueIsSun(i);
                int moon = Mathf.Clamp(maze.View.ClueScratches(i) - 1, 0, 1);
                Page(sun ? clueSunPanel : moon < clueMoonPanels.Length ? clueMoonPanels[moon] : null, new Vector2(820f, 220f), new Rect(215f, 40f, 570f, 140f), sun ? SunColor : MoonColor, true, TextAlignmentOptions.Center);
                SetText(readBody, maze.ClueText(i).Replace(", ", "\n").Replace(" — ", "\n")); // 두 줄로 나눈다
            }
        }

        // 읽기 창의 그림·크기·글 자리 (area = 패널 왼쪽 위에서 잰 자리)
        void Page(Sprite sprite, Vector2 size, Rect area, Color color, bool outline, TextAlignmentOptions align)
        {
            SetSprite(readImage, sprite);
            reading.sizeDelta = size;
            var rt = readBody.rectTransform;
            rt.anchoredPosition = new Vector2(area.x, -area.y);
            rt.sizeDelta = area.size;
            readBody.color = color;
            readBody.alignment = align;
            var mat = outline ? outlined : readBody.font.material;
            if (readBody.fontSharedMaterial != mat) readBody.fontSharedMaterial = mat;
        }

        static void Show(RectTransform rt, bool on) { if (rt.gameObject.activeSelf != on) rt.gameObject.SetActive(on); }
        static void SetSprite(Image img, Sprite s) { if (img.sprite != s) img.sprite = s; }
        static void SetText(TMP_Text t, string s) { if (t.text != s) t.text = s; }

        void Build()
        {
            if (font == null) font = TMP_Settings.defaultFontAsset;
            var canvas = GetComponent<Canvas>();
            if (canvas == null) canvas = gameObject.AddComponent<Canvas>();
            rootCanvas = canvas;
            // 관전 사본은 원본이 만든 화면 조각까지 복제된다 → 지우고 새로 만든다
            for (int i = transform.childCount - 1; i >= 0; i--) DestroyImmediate(transform.GetChild(i).gameObject);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = GetComponent<CanvasScaler>();
            if (scaler == null) scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // 아래: E 안내 (구출 안내와 같은 모양)
            prompt = Pill("InteractPrompt", new Vector2(0.5f, 0f), new Vector2(0f, promptBottom));
            promptKey = KeyIcon(prompt);
            promptText = Label(prompt, "문 열기");

            // 위: 열쇠·열린 색
            status = Pill("KeysStatus", new Vector2(0.5f, 1f), new Vector2(0f, -statusTop));
            statusDot = Dot(status, "OpenColor", redDot);
            statusText = Label(status, "팀 열쇠 0");

            // 가운데 위: 알림
            notice = Pill("Notice", new Vector2(0.5f, 1f), new Vector2(0f, -noticeTop));
            noticeText = Label(notice, "");
            countdown = Pill("StuckCountdown", new Vector2(0.5f, 1f), new Vector2(0f, -noticeTop - height - 8f));
            countdownText = Label(countdown, "");

            outlined = new Material(font.material) { name = font.material.name + " (Maze Outline)" };
            outlined.SetColor(ShaderUtilities.ID_OutlineColor, Color.black);
            outlined.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.2f);
            outlined.SetFloat(ShaderUtilities.ID_FaceDilate, 0.2f); // 외곽선이 글자 안쪽을 먹지 않게

            // 가운데: 읽기 창 (일기·벽화·부엉이·단서판). 그림과 글 자리는 Page가 정한다
            reading = Panel("ReadPanel", new Vector2(900f, 400f), readRaise, out readImage);
            readBody = Para(reading, "Body", Vector2.zero, new Vector2(495f, 220f), readFontSize, InkColor, TextAlignmentOptions.Left);
            readBody.lineSpacing = 45f;
            mapImage = Picture("Map", reading, new Vector2(50f, -70f), 260f);
            markImage = Picture("RoomMark", mapImage.rectTransform, Vector2.zero, 52f);

            notice.SetAsLastSibling(); // 알림은 창 위에
            countdown.SetAsLastSibling();
        }

        RectTransform Panel(string n, Vector2 size, float raise, out Image img)
        {
            var rt = NewRect(n, (RectTransform)transform);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, raise);
            rt.sizeDelta = size;
            img = rt.gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            return rt;
        }

        // 왼쪽 위를 기준으로 놓는 정사각 그림
        Image Picture(string n, RectTransform parent, Vector2 pos, float size)
        {
            var rt = NewRect(n, parent);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(size, size);
            var img = rt.gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            return img;
        }

        // 왼쪽 위를 기준으로 놓는 글
        TMP_Text Para(RectTransform parent, string n, Vector2 pos, Vector2 size, float fontSize, Color c, TextAlignmentOptions align)
        {
            var rt = NewRect(n, parent);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var t = Text(rt, "", fontSize, c);
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.richText = true;
            return t;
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
