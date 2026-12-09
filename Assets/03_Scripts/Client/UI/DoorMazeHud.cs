using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// Stage2 Z5 거꾸로 문 미로 안내 (기획 v1.0). 내 캐릭터가 앞마당이나 미로 안에 있을 때만 보인다.
    /// - 위: 팀 열쇠 수 + 지금 열린 문 색 (+ 막힘이면 새 배치까지 남은 초)
    /// - 아래: E로 할 수 있는 일 ("[E] 문 열기 · 열쇠 1개" / 열쇠 없음 / 문 사이에서 물러나기 …). 구출 안내와 같은 알약 판.
    /// - 가운데: 단서판·시작 방 지도(4×4 칸에 이 지도의 위치만)·일기/해독 벽화 읽기 창
    /// - F9: 팀이 읽은 단서 기록 (기획서 F9, 사용자 결정 2026-12-06)
    /// - 가운데 위: 알림 (함정, 열쇠, 문 전환, 막힘, 새 배치, 봉인) 잠깐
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
        [SerializeField] Vector2 readSize = new Vector2(760f, 360f);
        [SerializeField] int sortingOrder = 54;

        [Header("색")]
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color panelColor = new Color32(24, 18, 12, 225);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);
        [SerializeField] Color titleColor = new Color32(255, 214, 120, 255);
        [SerializeField] Color dimColor = new Color32(170, 160, 150, 255);
        [SerializeField] Color cellColor = new Color32(90, 78, 60, 255);
        [SerializeField] Color cellMarkColor = new Color32(255, 196, 70, 255);

        RectTransform prompt, status, notice, reading, notebook;
        RectTransform promptKey, mapGrid;
        TMP_Text promptText, statusText, noticeText, readTitle, readBody, noteBody;
        Image statusDot;
        readonly Image[] cells = new Image[16];
        float noticeUntil;
        bool notebookOn;

        void Awake()
        {
            Build();
            prompt.gameObject.SetActive(false);
            status.gameObject.SetActive(false);
            notice.gameObject.SetActive(false);
            reading.gameObject.SetActive(false);
            notebook.gameObject.SetActive(false);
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

            var st = maze != null ? maze.State : null;
            bool inZone = st != null && st.Ready && maze.ViewerInZone && maze.View != null;
            var s = inZone ? st.Snap : null;

            // 위: 열쇠·열린 색
            bool showStatus = inZone && (maze.ViewerInMaze || s.Entered != 0);
            Show(status, showStatus);
            if (showStatus)
            {
                string line = "팀 열쇠 " + s.Inventory + " · " + (s.Open == 0 ? "빨강 문 열림" : "파랑 문 열림");
                float left = st.StuckRemaining;
                if (s.Stuck) line += " · 막힘! " + Mathf.CeilToInt(left) + "초 뒤 새 미로";
                SetText(statusText, line);
                statusDot.sprite = s.Open == 0 ? redDot : blueDot;
            }

            // 아래: E 안내
            string label = null; bool key = false;
            if (inZone) Label(maze.FocusKind, maze.FocusIndex, maze.FocusBlock, out label, out key);
            bool on = label != null;
            Show(prompt, on);
            if (on)
            {
                SetText(promptText, label);
                if (promptKey.gameObject.activeSelf != key) promptKey.gameObject.SetActive(key);
            }

            // 가운데: 읽기 창
            bool read = inZone && maze.ReadingKind != DoorMaze.Target.None;
            Show(reading, read);
            if (read) FillReading();

            // F9 단서 기록
            var kb = Keyboard.current;
            if (inZone && kb != null && kb.f9Key.wasPressedThisFrame && !kb.shiftKey.isPressed) notebookOn = !notebookOn;
            bool note = inZone && notebookOn && !read;
            Show(notebook, note);
            if (note) FillNotebook(s);
        }

        void Label(DoorMaze.Target kind, int index, DoorMaze.Block block, out string label, out bool key)
        {
            label = null; key = true;
            switch (kind)
            {
                case DoorMaze.Target.EntryPortal:
                    if (block == DoorMaze.Block.OtherPortal) { label = (index == 0 ? "레드" : "블루") + " 포털이에요 · 자기 색 포털로"; key = false; }
                    else if (block == DoorMaze.Block.Cooldown) { label = "미로가 바뀌는 중이에요"; key = false; }
                    else label = "미로로 들어가기";
                    break;
                case DoorMaze.Target.Key: label = "열쇠 줍기 (팀 공용)"; break;
                case DoorMaze.Target.Clue: label = maze.ReadingKind == kind && maze.ReadingIndex == index ? "단서 닫기" : "단서 읽기"; break;
                case DoorMaze.Target.Remains: label = maze.ReadingKind == kind && maze.ReadingIndex == index ? "닫기" : (index == 0 ? "낡은 지도와 일기 보기" : "낡은 지도와 벽화 보기"); break;
                case DoorMaze.Target.Seal:
                    label = block == DoorMaze.Block.None ? "봉인 풀기" : "봉인 조사하기";
                    break;
                case DoorMaze.Target.Door:
                    switch (block)
                    {
                        case DoorMaze.Block.NoKeys: label = "열쇠가 없어요 · 방을 탐색하세요"; key = false; break;
                        case DoorMaze.Block.Pinch: label = "문 사이에서 한 걸음 물러나 주세요"; key = false; break;
                        case DoorMaze.Block.Cooldown: label = "잠시 뒤에 다시"; key = false; break;
                        default: label = "문 열기 · 열쇠 1개 (모든 문이 바뀌어요)"; break;
                    }
                    break;
            }
        }

        void FillReading()
        {
            int i = maze.ReadingIndex;
            bool clue = maze.ReadingKind == DoorMaze.Target.Clue;
            mapGrid.gameObject.SetActive(!clue);
            if (clue)
            {
                SetText(readTitle, maze.ClueTitle(i));
                SetText(readBody, maze.ClueText(i));
            }
            else
            {
                SetText(readTitle, i == 0 ? "낡은 지도 · 일기" : "낡은 지도 · 해독 벽화");
                SetText(readBody, "북 ↑ · 서 ←   ◆ = 이 지도가 놓인 방\n\n" + (i == 0 ? "일기: “" + DoorMaze.DiaryText + "”" : "벽화: " + DoorMaze.MuralText)
                    + (string.IsNullOrEmpty(maze.orientationHint) ? "" : "\n\n" + maze.orientationHint));
                int room = maze.RemainsRoom(i);
                for (int c = 0; c < 16; c++) cells[c].color = c == room ? cellMarkColor : cellColor;
            }
        }

        void FillNotebook(DoorMazeSnap s)
        {
            var sb = new StringBuilder();
            int count = maze.View.ClueRooms.Length;
            for (int n = 0; n < count; n++)
                if ((s.Clues & (1 << n)) != 0) sb.Append("<color=#FFD678>").Append(maze.ClueTitle(n)).Append("</color>  ").Append(maze.ClueText(n)).Append('\n');
            if (sb.Length == 0) sb.Append("<color=#AAA096>아직 읽은 단서가 없어요. 벽의 태양·달 판에서 E를 누르세요.</color>");
            sb.Append("\n<size=80%><color=#AAA096>F9 닫기</color></size>");
            SetText(noteBody, sb.ToString());
        }

        static void Show(RectTransform rt, bool on) { if (rt.gameObject.activeSelf != on) rt.gameObject.SetActive(on); }
        static void SetText(TMP_Text t, string s) { if (t.text != s) t.text = s; }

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

            // 가운데: 읽기 창 (단서·지도)
            reading = Panel("ReadPanel", readSize);
            readTitle = Para(reading, "Title", new Vector2(0f, -28f), new Vector2(readSize.x - 60f, 50f), 34f, titleColor, TextAlignmentOptions.Center);
            readBody = Para(reading, "Body", new Vector2(110f, -90f), new Vector2(readSize.x - 300f, readSize.y - 120f), 26f, textColor, TextAlignmentOptions.TopLeft);
            mapGrid = NewRect("MapGrid", reading);
            mapGrid.anchorMin = mapGrid.anchorMax = new Vector2(0f, 1f);
            mapGrid.pivot = new Vector2(0f, 1f);
            mapGrid.anchoredPosition = new Vector2(36f, -96f);
            mapGrid.sizeDelta = new Vector2(176f, 176f);
            var grid = mapGrid.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(40f, 40f);
            grid.spacing = new Vector2(5f, 5f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 4;
            for (int c = 0; c < 16; c++)
            {
                var cell = NewRect("Cell_" + c, mapGrid);
                cells[c] = cell.gameObject.AddComponent<Image>();
                cells[c].raycastTarget = false;
            }

            // F9 단서 기록
            notebook = Panel("CluesNotebook", new Vector2(900f, 420f));
            Para(notebook, "Title", new Vector2(0f, -26f), new Vector2(840f, 50f), 32f, titleColor, TextAlignmentOptions.Center).text = "수집한 단서 (팀 공용)";
            noteBody = Para(notebook, "Body", new Vector2(0f, -86f), new Vector2(840f, 320f), 25f, textColor, TextAlignmentOptions.TopLeft);
        }

        RectTransform Panel(string n, Vector2 size)
        {
            var rt = NewRect(n, (RectTransform)transform);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, 40f);
            rt.sizeDelta = size;
            var img = rt.gameObject.AddComponent<Image>();
            img.color = panelColor;
            img.raycastTarget = false;
            return rt;
        }

        TMP_Text Para(RectTransform parent, string n, Vector2 pos, Vector2 size, float fontSize, Color c, TextAlignmentOptions align)
        {
            var rt = NewRect(n, parent);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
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
