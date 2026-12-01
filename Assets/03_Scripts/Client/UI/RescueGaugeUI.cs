using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// 구출 QTE 4안 "세로 게이지" (ui_4.md §3.4). 화면 가운데 팝업 없이 두 캐릭터 바로 옆에 세로 게이지가 하나씩 붙는다.
    /// 게이지가 아래에서 위로 차오르고, 위쪽 초록 성공 구간에 닿았을 때 각자 E를 눌러 내 게이지를 멈춘다. 판정은 1~3안과 같다 (진행 t가 성공 구간 안).
    /// 차오름 = 진행 t 그대로 (0 바닥 → 1 꼭대기), 성공 구간 = Target ± Window.
    /// 위치: 캐릭터 몸 가운데를 화면 좌표로 바꿔 카메라 쪽 옆에 붙인다 (월드 캔버스 대신 화면 투영 → 늘 카메라를 보고 거리와 상관없이 같은 크기).
    /// 상대 게이지는 상대 결과가 도착한 순간 높이에서 멈춘다.
    /// </summary>
    public class RescueGaugeUI : RescueQteUIBase
    {
        [Header("그림 (비우면 임시 도형)")]
        [Tooltip("세로 게이지 바탕 (위아래 9-slice)")]
        [SerializeField] Sprite trackSprite;
        [Tooltip("차오르는 채움 (흰색, 팀 색을 곱한다. 위아래 9-slice 아님 — Filled Vertical)")]
        [SerializeField] Sprite fillSprite;
        [Tooltip("초록 성공 구간 (위아래 9-slice)")]
        [SerializeField] Sprite zoneSprite;
        [Tooltip("실패 때 바꿔 끼우는 빨간 구간 (비우면 빨강 곱하기)")]
        [SerializeField] Sprite zoneFailSprite;
        [Tooltip("멈춘 높이 표시 / 지금 높이 표시 (가로 눈금)")]
        [SerializeField] Sprite markerSprite;
        [SerializeField] Sprite keySprite;
        [SerializeField] Sprite redIconSprite;
        [SerializeField] Sprite blueIconSprite;
        [SerializeField] Sprite resultOkSprite;
        [SerializeField] Sprite resultFailSprite;
        [SerializeField] Sprite burstSprite;
        [Tooltip("안내 글자·이름표 재질 (갈색 외곽선). 비우면 코드 외곽선")]
        [SerializeField] Material textMaterial;
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);

        [Header("크기·색 (기준 해상도 1920×1080)")]
        [SerializeField] float gaugeWidth = 34f;
        [SerializeField] float gaugeHeight = 230f;
        [Tooltip("캐릭터 몸 가운데에서 옆으로 (px, 카메라 기준 오른쪽 +)")]
        [SerializeField] float sideOffset = 95f;
        [SerializeField] float iconSize = 54f;
        [SerializeField] int sortingOrder = 60;
        [SerializeField] Color trackColor = new Color(0.2f, 0.13f, 0.07f, 0.85f);
        [SerializeField] Color zoneColor = new Color(0.35f, 0.9f, 0.35f);
        [SerializeField] Color redColor = new Color(0.92f, 0.3f, 0.25f);
        [SerializeField] Color blueColor = new Color(0.3f, 0.55f, 0.95f);
        [SerializeField] Color pendingColor = new Color(0.55f, 0.55f, 0.55f, 0.8f);
        [SerializeField] Color okColor = new Color(0.35f, 0.9f, 0.35f);
        [SerializeField] Color failColor = new Color(0.95f, 0.25f, 0.2f);

        class Gauge
        {
            public RectTransform root, zone, marker;
            public Image track, fill, zoneImg, markerImg, mark, face, result, burst;
            public TMP_Text label;
            public float frozenT = -1f; // 멈춘 진행값 (상대: 결과가 도착한 순간)
            public int lastResult;
        }

        RectTransform canvasRect;
        /// <summary>테스트 캡처용. 비우면 Camera.main</summary>
        [System.NonSerialized] public Camera cameraOverride;
        Canvas canvas;
        Gauge mine, partner;
        Image keyImg;
        TMP_Text message;
        RectTransform messageRt;
        CanvasGroup group;
        Sprite zoneBase;
        float builtTarget = -1f, builtWindow = -1f;
        int seenSeqKey = int.MinValue;

        void Awake()
        {
            Build();
            group.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            bool on = TryView(out var v);
            if (group.gameObject.activeSelf != on) group.gameObject.SetActive(on);
            if (!on) return;
            Draw(v);
        }

        void Draw(PlayerController.RescueQteView v)
        {
            if (!Mathf.Approximately(builtTarget, v.Target) || !Mathf.Approximately(builtWindow, v.Window))
            {
                builtTarget = v.Target;
                builtWindow = v.Window;
                float lo = Mathf.Clamp01(v.Target - v.Window), hi = Mathf.Clamp01(v.Target + v.Window);
                foreach (var g in new[] { mine, partner })
                {
                    g.zone.anchorMin = new Vector2(0f, lo);
                    g.zone.anchorMax = new Vector2(1f, hi);
                    g.zone.offsetMin = new Vector2(-6f, 0f);
                    g.zone.offsetMax = new Vector2(6f, 0f);
                }
            }

            // 새 기회(다시!)가 시작되면 멈춘 높이를 지운다
            int key = v.Attempt * 10 + (v.Outcome != 0 ? 1 : 0);
            if (v.Progress < 0f && key != seenSeqKey) { mine.frozenT = partner.frozenT = -1f; mine.lastResult = partner.lastResult = 0; }
            seenSeqKey = key;

            float t = v.Progress;
            bool waiting = t < 0f;
            bool done = v.Outcome != 0;
            float live = Mathf.Clamp01(waiting ? 0f : t);

            // 위치: 각 캐릭터 옆
            var cam = cameraOverride != null ? cameraOverride : Camera.main;
            Place(mine, cam, v.MyPos, v.PartnerPos);
            Place(partner, cam, v.PartnerPos, v.MyPos);

            // 높이: 내 것은 누른 순간, 상대 것은 결과가 도착한 순간에 멈춘다
            if (v.MyResult != 0 && mine.frozenT < 0f) mine.frozenT = v.MyPressT >= 0f ? v.MyPressT : live;
            if (v.PartnerResult != 0 && partner.lastResult == 0) partner.frozenT = live;
            partner.lastResult = v.PartnerResult;
            mine.lastResult = v.MyResult;

            DrawGauge(mine, v, v.MyRole, v.MyResult, live, done);
            DrawGauge(partner, v, v.PartnerRole, v.PartnerResult, live, done);
            SetLabel(mine.label, "나");
            SetLabel(partner.label, "동료");

            keyImg.gameObject.SetActive(!done && v.MyResult == 0);
            keyImg.rectTransform.anchoredPosition = mine.root.anchoredPosition + new Vector2(0f, gaugeHeight * 0.5f + iconSize * 0.95f + 34f);
            var mp = mine.root.anchoredPosition + new Vector2(0f, gaugeHeight * 0.5f + iconSize * 0.95f + 92f);
            float hx = canvasRect.rect.width * 0.5f - messageRt.sizeDelta.x * 0.5f;
            mp.x = Mathf.Clamp(mp.x, -hx, hx);
            messageRt.anchoredPosition = mp;

            group.alpha = waiting ? Mathf.Clamp01(1f + t * 3f) * 0.6f + 0.4f : 1f;
            if (done) group.alpha = Mathf.Clamp01((0.9f - v.OutcomeAge) / 0.3f);

            string text;
            if (done) text = v.Outcome == 1 ? "성공!" : v.Retry ? "한 번 더!" : "놓쳤다…";
            else if (waiting) text = WaitText(v);
            else if (v.MyResult == 1) text = "좋아! 동료 기다리는 중";
            else if (v.MyResult == 2) text = "빗나갔다!";
            else text = "초록에 닿으면 E!";
            if (message.text != text) message.text = text;
        }

        void Place(Gauge g, Camera cam, Vector3 body, Vector3 other)
        {
            Vector2 screen = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            float side = 1f;
            if (cam != null)
            {
                Vector3 sp = cam.WorldToScreenPoint(body);
                if (sp.z > 0f) screen = sp;
                // 두 캐릭터가 겹치지 않게 서로 바깥쪽에 붙인다
                Vector3 op = cam.WorldToScreenPoint(other);
                side = op.z > 0f && op.x > sp.x ? -1f : 1f;
            }
            var uiCam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screen, uiCam, out Vector2 local);
            local.x += side * sideOffset;
            // 화면 밖으로 나가지 않게
            Vector2 half = canvasRect.rect.size * 0.5f;
            float mx = gaugeWidth + 40f, myTop = gaugeHeight * 0.5f + iconSize + 140f, myBot = gaugeHeight * 0.5f + iconSize * 1.1f + 60f;
            local.x = Mathf.Clamp(local.x, -half.x + mx, half.x - mx);
            local.y = Mathf.Clamp(local.y, -half.y + myBot, half.y - myTop);
            g.root.anchoredPosition = local;
        }

        void DrawGauge(Gauge g, PlayerController.RescueQteView v, PlayerRole role, int result, float live, bool done)
        {
            bool blue = role == PlayerRole.B_Blue;
            float h = g.frozenT >= 0f ? Mathf.Clamp01(g.frozenT) : live;
            if (done && g.frozenT < 0f) h = live;
            g.fill.fillAmount = h;
            var team = blue ? blueColor : redColor;
            g.fill.color = result == 2 ? Color.Lerp(team, new Color(0.3f, 0.3f, 0.3f, team.a), 0.5f) : team; // 결과는 아이콘 테두리·체크로 보인다
            g.face.sprite = blue ? (blueIconSprite != null ? blueIconSprite : g.face.sprite) : (redIconSprite != null ? redIconSprite : g.face.sprite);
            if ((blue ? blueIconSprite : redIconSprite) == null) g.face.color = team;
            g.mark.color = result == 1 ? okColor : result == 2 ? failColor : pendingColor;

            g.marker.anchorMin = g.marker.anchorMax = new Vector2(0.5f, h);
            g.marker.anchoredPosition = Vector2.zero;
            g.markerImg.color = result == 1 ? okColor : result == 2 ? failColor : Color.white;

            bool inBand = Mathf.Abs(h - v.Target) <= v.Window && v.Progress >= 0f;
            bool fail = result == 2 || (done && v.Outcome == 2 && result != 1);
            var want = fail && zoneFailSprite != null ? zoneFailSprite : zoneBase;
            if (g.zoneImg.sprite != want) g.zoneImg.sprite = want;
            var zc = zoneSprite != null ? Color.white : zoneColor;
            if (fail) zc = zoneFailSprite != null ? Color.white : failColor;
            else if (result == 1) zc = zoneSprite != null ? Color.white : okColor;
            else if (inBand) zc = zoneSprite != null ? new Color(1.15f, 1.15f, 1.15f) : Color.Lerp(zoneColor, Color.white, 0.35f);
            g.zoneImg.color = zc;

            g.result.gameObject.SetActive(result != 0);
            if (result != 0)
            {
                g.result.sprite = result == 1 ? (resultOkSprite != null ? resultOkSprite : Check()) : (resultFailSprite != null ? resultFailSprite : Cross());
                g.result.color = (result == 1 ? resultOkSprite : resultFailSprite) != null ? Color.white : (result == 1 ? okColor : failColor);
            }
            bool burst = done && v.Outcome == 1 && v.OutcomeAge < 0.5f;
            g.burst.gameObject.SetActive(burst);
            if (burst)
            {
                float b = Mathf.Max(0f, v.OutcomeAge) / 0.5f;
                g.burst.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.8f, 1.8f, b);
                var bc = Color.Lerp(Color.white, okColor, 0.4f); bc.a = 1f - b;
                g.burst.color = bc;
            }
        }

        static void SetLabel(TMP_Text t, string s)
        {
            if (t.text != s) t.text = s;
        }

        void StyleText(TMP_Text t)
        {
            if (textMaterial != null) { t.fontSharedMaterial = textMaterial; return; }
            t.outlineWidth = 0.25f;
            t.outlineColor = new Color32(90, 48, 18, 255);
        }

        void Build()
        {
            canvas = SetupCanvas(sortingOrder);
            canvasRect = (RectTransform)transform;
            var all = New("Gauges", canvasRect, Vector2.zero, Vector2.zero);
            all.anchorMin = Vector2.zero;
            all.anchorMax = Vector2.one;
            group = all.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            mine = MakeGauge("MyGauge", all);
            partner = MakeGauge("PartnerGauge", all);

            var key = New("KeyE", all, Vector2.zero, Vector2.one * 56f);
            keyImg = Img(key, keySprite != null ? keySprite : RingSprite(0f, 1f));
            if (keySprite == null) keyImg.color = new Color(1f, 0.95f, 0.8f);
            Txt(key, "E", 34f, new Color32(90, 48, 18, 255));

            messageRt = New("Message", all, Vector2.zero, new Vector2(560f, 50f));
            message = Txt(messageRt, "", 30f, textColor);
            StyleText(message);
        }

        Gauge MakeGauge(string n, RectTransform parent)
        {
            var g = new Gauge();
            // 아트 막대는 그림 비율 그대로 (가늘게 누르면 둥근 끝이 찌그러진다). 채움은 막대 안쪽 홈에 맞춰 그려져 있어 같은 칸에 겹친다
            if (trackSprite != null) gaugeWidth = Mathf.Round(gaugeHeight * trackSprite.rect.width / Mathf.Max(1f, trackSprite.rect.height));
            g.root = New(n, parent, Vector2.zero, new Vector2(gaugeWidth, gaugeHeight));

            var track = New("Track", g.root, Vector2.zero, Vector2.zero);
            Stretch(track);
            g.track = Img(track, trackSprite != null ? trackSprite : VPill());
            g.track.type = Image.Type.Sliced;
            g.track.preserveAspect = false;
            g.track.color = trackSprite != null ? Color.white : trackColor;
            if (trackSprite != null) g.track.pixelsPerUnitMultiplier = trackSprite.rect.height / gaugeHeight;

            g.zone = New("Zone", g.root, Vector2.zero, Vector2.zero);
            g.zoneImg = Img(g.zone, zoneSprite); // 임시: 그림 없으면 네모
            zoneBase = g.zoneImg.sprite;
            if (zoneSprite != null) g.zoneImg.type = Image.Type.Sliced;
            g.zoneImg.preserveAspect = false;
            // 초록 구간은 채움 뒤에 깔고 좌우로 조금 넓게 → 채움이 들어가도 테두리가 보인다
            if (zoneSprite == null) g.zoneImg.color = zoneColor;

            var fill = New("Fill", g.root, Vector2.zero, Vector2.zero);
            Stretch(fill, fillSprite != null ? 0f : 5f);
            g.fill = Img(fill, fillSprite != null ? fillSprite : VPill());
            g.fill.preserveAspect = false;
            g.fill.type = Image.Type.Filled;
            g.fill.fillMethod = Image.FillMethod.Vertical;
            g.fill.fillOrigin = (int)Image.OriginVertical.Bottom;

            var markerSize = markerSprite != null
                ? new Vector2(gaugeWidth * 1.15f, gaugeWidth * 1.15f * markerSprite.rect.height / Mathf.Max(1f, markerSprite.rect.width))
                : new Vector2(gaugeWidth + 18f, 8f);
            g.marker = New("Marker", g.root, Vector2.zero, markerSize);
            g.markerImg = Img(g.marker, markerSprite != null ? markerSprite : VPill());
            g.markerImg.preserveAspect = false;
            if (markerSprite == null) g.markerImg.type = Image.Type.Sliced;

            var icon = New("Icon", g.root, new Vector2(0f, -gaugeHeight * 0.5f - iconSize * 0.6f), Vector2.one * iconSize);
            g.mark = Img(icon, RingSprite(0.8f, 1f));
            var face = New("Face", icon, Vector2.zero, Vector2.one * iconSize * 0.8f);
            g.face = Img(face, RingSprite(0f, 1f));
            var l = New("Label", icon, new Vector2(0f, -iconSize * 0.8f), new Vector2(120f, 30f));
            g.label = Txt(l, "", 22f, textColor);
            StyleText(g.label);

            var res = New("Result", g.root, new Vector2(0f, gaugeHeight * 0.5f + iconSize * 0.55f), Vector2.one * iconSize * 1.2f);
            g.result = Img(res, null);
            res.gameObject.SetActive(false);
            var burst = New("Burst", g.root, new Vector2(0f, gaugeHeight * 0.5f + iconSize * 0.55f), Vector2.one * iconSize * 2f);
            g.burst = Img(burst, burstSprite != null ? burstSprite : RingSprite(0.85f, 1f));
            burst.gameObject.SetActive(false);
            return g;
        }

        static void Stretch(RectTransform rt, float inset = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(inset, inset);
            rt.offsetMax = new Vector2(-inset, -inset);
        }

        // 임시 세로 막대 (둥근 끝, 위아래 9-slice)
        static Sprite vpill;
        static Sprite VPill()
        {
            if (vpill != null) return vpill;
            const int W = 32, H = 64;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "RescueGauge_tmp" };
            var px = new Color32[W * H];
            float r = W * 0.5f;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float cy = Mathf.Clamp(y + 0.5f, r, H - r);
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, cy));
                    px[y * W + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(r - d) * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply();
            vpill = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(0, 16, 0, 16));
            return vpill;
        }
    }
}
