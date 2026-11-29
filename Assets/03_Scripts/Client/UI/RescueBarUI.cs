using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// 구출 QTE 2안 "양방향 합류 슬라이더" (ui_4.md §3.2). 화면 가운데 아래에 가로 막대.
    /// 왼쪽 끝에서 레드, 오른쪽 끝에서 블루 아이콘이 같은 시간값으로 가운데(맞잡은 손, 초록 구간)를 향해 움직인다.
    /// 둘이 초록 구간 안에서 만날 때 각자 E. 판정은 1안과 같다 (진행 t가 성공 구간 안).
    /// 아이콘 위치: 성공 구간 가운데(Target)에서 정확히 가운데에 닿고, 그 뒤로는 서로 지나친다.
    /// </summary>
    public class RescueBarUI : RescueQteUIBase
    {
        [Header("그림 (비우면 임시 도형)")]
        [Tooltip("가로 막대 바탕 (좌우 9-slice)")]
        [SerializeField] Sprite trackSprite;
        [Tooltip("가운데 초록 성공 구간 (좌우 9-slice)")]
        [SerializeField] Sprite zoneSprite;
        [SerializeField] Sprite handIconSprite;
        [SerializeField] Sprite keySprite;
        [SerializeField] Sprite redIconSprite;
        [SerializeField] Sprite blueIconSprite;
        [SerializeField] Sprite resultOkSprite;
        [SerializeField] Sprite resultFailSprite;
        [SerializeField] Sprite burstSprite;

        [Header("크기·색")]
        [Tooltip("막대 길이 (기준 해상도 1920×1080 px)")]
        [SerializeField] float barWidth = 900f;
        [SerializeField] float barHeight = 34f;
        [Tooltip("화면 아래에서 막대까지 (px)")]
        [SerializeField] float bottomOffset = 230f;
        [SerializeField] float iconSize = 78f;
        [SerializeField] int sortingOrder = 60;
        [SerializeField] Color trackColor = new Color(0.35f, 0.22f, 0.12f, 0.9f);
        [SerializeField] Color zoneColor = new Color(0.35f, 0.9f, 0.35f);
        [SerializeField] Color redColor = new Color(0.92f, 0.3f, 0.25f);
        [SerializeField] Color blueColor = new Color(0.3f, 0.55f, 0.95f);
        [SerializeField] Color pendingColor = new Color(0.55f, 0.55f, 0.55f, 0.8f);
        [SerializeField] Color okColor = new Color(0.35f, 0.9f, 0.35f);
        [SerializeField] Color failColor = new Color(0.95f, 0.25f, 0.2f);

        RectTransform root, zone, redIcon, blueIcon;
        Image trackImg, zoneImg, handImg, keyImg, resultImg, burstImg, redMark, blueMark;
        TMP_Text redLabel, blueLabel, message;
        CanvasGroup group;
        float builtTarget = -1f, builtWindow = -1f;

        void Awake()
        {
            Build();
            root.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            bool on = TryView(out var v);
            if (root.gameObject.activeSelf != on) root.gameObject.SetActive(on);
            if (!on) return;
            Draw(v);
        }

        float Half => barWidth * 0.5f - iconSize * 0.3f;

        void Draw(PlayerController.RescueQteView v)
        {
            if (!Mathf.Approximately(builtTarget, v.Target) || !Mathf.Approximately(builtWindow, v.Window))
            {
                builtTarget = v.Target;
                builtWindow = v.Window;
                // 성공 구간 폭: 아이콘이 가운데 ± (Window/Target) 비율 안에 있을 때
                float w = Mathf.Max(24f, 2f * Half * v.Window / Mathf.Max(0.05f, v.Target) + iconSize * 0.5f);
                zone.sizeDelta = new Vector2(w, barHeight + 14f);
            }

            float t = v.Progress;
            bool waiting = t < 0f;
            bool done = v.Outcome != 0;
            bool inBand = !waiting && Mathf.Abs(t - v.Target) <= v.Window;
            // 가운데에서 떨어진 정도: 시작 1 → Target에서 0 → 그 뒤 음수(지나침)
            float k = 1f - Mathf.Clamp(t, 0f, 1f) / Mathf.Max(0.05f, v.Target);
            if (done) k = 0f;
            redIcon.anchoredPosition = new Vector2(-Half * k, 0f);
            blueIcon.anchoredPosition = new Vector2(Half * k, 0f);

            var zc = zoneSprite != null ? Color.white : zoneColor;
            if (done) zc = v.Outcome == 1 ? (zoneSprite != null ? Color.white : okColor) : failColor;
            else if (inBand) zc = zoneSprite != null ? new Color(1.15f, 1.15f, 1.15f) : Color.Lerp(zoneColor, Color.white, 0.35f);
            zoneImg.color = zc;

            group.alpha = waiting ? Mathf.Clamp01(1f + t * 3f) * 0.6f + 0.4f : 1f;
            if (done) group.alpha = Mathf.Clamp01((0.9f - v.OutcomeAge) / 0.3f);

            // 왼쪽 = 레드(A), 오른쪽 = 블루(B). 결과는 역할로 찾는다
            int redResult = v.MyRole == PlayerRole.B_Blue ? v.PartnerResult : v.MyResult;
            int blueResult = v.MyRole == PlayerRole.B_Blue ? v.MyResult : v.PartnerResult;
            redMark.color = Mark(redResult);
            blueMark.color = Mark(blueResult);
            string me = "나", other = "동료";
            SetLabel(redLabel, v.MyRole == PlayerRole.B_Blue ? other : me);
            SetLabel(blueLabel, v.MyRole == PlayerRole.B_Blue ? me : other);
            // 판정 뒤에는 두 아이콘이 가운데서 겹치므로 이름표를 숨긴다
            if (redLabel.gameObject.activeSelf == done) redLabel.gameObject.SetActive(!done);
            if (blueLabel.gameObject.activeSelf == done) blueLabel.gameObject.SetActive(!done);

            resultImg.gameObject.SetActive(done);
            if (done)
            {
                resultImg.sprite = v.Outcome == 1 ? (resultOkSprite != null ? resultOkSprite : Check()) : (resultFailSprite != null ? resultFailSprite : Cross());
                resultImg.color = (v.Outcome == 1 ? resultOkSprite : resultFailSprite) != null ? Color.white : (v.Outcome == 1 ? okColor : failColor);
            }
            bool burst = done && v.Outcome == 1 && v.OutcomeAge < 0.5f;
            burstImg.gameObject.SetActive(burst);
            if (burst)
            {
                float b = Mathf.Max(0f, v.OutcomeAge) / 0.5f;
                burstImg.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.8f, 1.8f, b);
                var bc = Color.Lerp(Color.white, okColor, 0.4f); bc.a = 1f - b;
                burstImg.color = bc;
            }
            handImg.gameObject.SetActive(!done);
            keyImg.gameObject.SetActive(!done && v.MyResult == 0);

            string text;
            if (done) text = v.Outcome == 1 ? "성공!" : v.Retry ? "한 번 더!" : "놓쳤다…";
            else if (waiting) text = WaitText(v);
            else if (v.MyResult == 1) text = "좋아! 동료 기다리는 중";
            else if (v.MyResult == 2) text = "빗나갔다!";
            else text = "가운데서 만날 때 동시에 E!";
            if (message.text != text) message.text = text;
        }

        Color Mark(int result) => result == 1 ? okColor : result == 2 ? failColor : pendingColor;

        static void SetLabel(TMP_Text t, string s)
        {
            if (t.text != s) t.text = s;
        }

        void Build()
        {
            SetupCanvas(sortingOrder);
            var canvasRect = (RectTransform)transform;
            root = New("Bar", canvasRect, new Vector2(0f, bottomOffset), new Vector2(barWidth, 200f));
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0f);
            group = root.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            var track = New("Track", root, Vector2.zero, new Vector2(barWidth, barHeight));
            trackImg = Img(track, trackSprite != null ? trackSprite : Pill());
            trackImg.type = Image.Type.Sliced;
            trackImg.preserveAspect = false;
            trackImg.color = trackSprite != null ? Color.white : trackColor;

            zone = New("Zone", root, Vector2.zero, new Vector2(120f, barHeight + 14f));
            zoneImg = Img(zone, zoneSprite != null ? zoneSprite : Pill());
            zoneImg.type = Image.Type.Sliced;
            zoneImg.preserveAspect = false;

            var hand = New("HandIcon", root, new Vector2(0f, iconSize * 0.95f), Vector2.one * iconSize * 1.1f);
            handImg = Img(hand, handIconSprite != null ? handIconSprite : RingSprite(0f, 1f));
            if (handIconSprite == null) handImg.color = new Color(0.35f, 0.9f, 0.35f, 0.85f);

            Icon("RedIcon", redIconSprite, redColor, out redIcon, out redMark, out redLabel);
            Icon("BlueIcon", blueIconSprite, blueColor, out blueIcon, out blueMark, out blueLabel);

            var burstRt = New("Burst", root, Vector2.zero, Vector2.one * 160f);
            burstImg = Img(burstRt, burstSprite != null ? burstSprite : RingSprite(0.85f, 1f));
            burstRt.gameObject.SetActive(false);
            var res = New("Result", root, Vector2.zero, Vector2.one * 110f);
            resultImg = Img(res, null);

            var key = New("KeyE", root, new Vector2(barWidth * 0.5f + 60f, 0f), Vector2.one * 64f);
            keyImg = Img(key, keySprite != null ? keySprite : RingSprite(0f, 1f));
            if (keySprite == null) keyImg.color = new Color(1f, 0.95f, 0.8f);
            Txt(key, "E", 38f, new Color32(90, 48, 18, 255));

            var msg = New("Message", root, new Vector2(0f, iconSize * 1.85f), new Vector2(760f, 60f));
            message = Txt(msg, "", 34f, Color.white);
            message.outlineWidth = 0.25f;
            message.outlineColor = new Color32(60, 35, 15, 255);
        }

        void Icon(string n, Sprite art, Color color, out RectTransform icon, out Image mark, out TMP_Text label)
        {
            icon = New(n, root, Vector2.zero, Vector2.one * iconSize);
            mark = Img(icon, RingSprite(0.8f, 1f)); // 결과 테두리 (회색 대기 / 초록 / 빨강)
            var face = New("Face", icon, Vector2.zero, Vector2.one * iconSize * 0.8f);
            var img = Img(face, art != null ? art : RingSprite(0f, 1f));
            img.color = art != null ? Color.white : color;
            var l = New("Label", icon, new Vector2(0f, -iconSize * 0.75f), new Vector2(120f, 34f));
            label = Txt(l, "", 24f, Color.white);
            label.outlineWidth = 0.25f;
            label.outlineColor = new Color32(60, 35, 15, 255);
        }

        // 임시 막대 (둥근 끝, 좌우 9-slice)
        static Sprite pill;
        static Sprite Pill()
        {
            if (pill != null) return pill;
            const int W = 64, H = 32;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[W * H];
            float r = H * 0.5f;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float cx = Mathf.Clamp(x + 0.5f, r, W - r);
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, r));
                    px[y * W + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(r - d) * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply();
            pill = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(16, 0, 16, 0));
            return pill;
        }
    }
}
