using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// 구출 QTE 1안 "맞잡은 원형 링" (ui_4.md §3.1). 로컬 플레이어가 PlayerController.TryGetRescueQteView로 주는 값만 그린다.
    /// 맞잡은 손 위치를 화면 좌표로 따라가며, 바깥 링이 줄어들어 초록 구간과 겹칠 때 E.
    /// 아래 점 두 개 = 나·동료 입력 결과 (회색 대기 / 초록 성공 / 빨강 실패).
    /// 그림이 비어 있으면 코드로 만든 임시 원을 쓴다 (아트 리소스 오면 프리팹에 끼우기만 하면 된다).
    /// </summary>
    public class RescueRingUI : MonoBehaviour
    {
        [Header("그림 (비우면 임시 원)")]
        [SerializeField] Sprite targetRingSprite;
        [SerializeField] Sprite shrinkRingSprite;
        [SerializeField] Sprite handIconSprite;
        [SerializeField] Sprite keySprite;
        [SerializeField] Sprite redDotSprite;
        [SerializeField] Sprite blueDotSprite;
        [SerializeField] Sprite resultOkSprite;
        [SerializeField] Sprite resultFailSprite;
        [Tooltip("성공 순간 퍼지는 링 (흰색, 색 곱하기)")]
        [SerializeField] Sprite burstSprite;
        [SerializeField] TMP_FontAsset font;

        [Header("크기·색")]
        [Tooltip("성공 구간 가운데 링 지름 (기준 해상도 1920×1080 px)")]
        [SerializeField] float ringSize = 220f;
        [Tooltip("다 줄어들었을 때 링 크기 (성공 구간 대비)")]
        [SerializeField] float ringMinScale = 0.35f;
        [Tooltip("손 아이콘 크기 (성공 구간 링 대비). 아트 손 그림은 세로로 길어 0.6 안팎")]
        [SerializeField] float handScale = 0.6f;
        [SerializeField] int sortingOrder = 60;
        [SerializeField] Color targetColor = new Color(0.35f, 0.9f, 0.35f);
        [SerializeField] Color shrinkColor = new Color(1f, 0.97f, 0.85f);
        [SerializeField] Color shrinkHitColor = new Color(0.75f, 1f, 0.55f);
        [SerializeField] Color redColor = new Color(0.92f, 0.3f, 0.25f);
        [SerializeField] Color blueColor = new Color(0.3f, 0.55f, 0.95f);
        [SerializeField] Color pendingColor = new Color(0.55f, 0.55f, 0.55f, 0.8f);
        [SerializeField] Color okColor = new Color(0.35f, 0.9f, 0.35f);
        [SerializeField] Color failColor = new Color(0.95f, 0.25f, 0.2f);

        PlayerController owner;
        Canvas canvas;
        RectTransform canvasRect, root, target, shrink;
        Image targetImg, shrinkImg, handImg, keyImg, resultImg, burstImg;
        Image myDot, partnerDot, myMark, partnerMark;
        TMP_Text myLabel, partnerLabel, message, keyLabel;
        CanvasGroup group;
        float bandInner, bandOuter; // 성공 구간 링 크기 (ringSize 대비)
        float builtTarget = -1f, builtWindow = -1f;

        public void Bind(PlayerController p) => owner = p;

        void Awake()
        {
            Build();
            root.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            PlayerController.RescueQteView v = default;
            bool on = owner != null && owner.IsLocal && owner.TryGetRescueQteView(out v);
            if (on && v.Outcome != 0 && v.OutcomeAge > 0.9f) on = false;
            if (root.gameObject.activeSelf != on) root.gameObject.SetActive(on);
            if (!on) return;
            Draw(v);
        }

        // ---------- 그리기 ----------

        // 링 크기: 진행 t에서 Scale(t). 성공 구간 가운데(Target)에서 1
        float Scale(float t, float tTarget)
        {
            float max = (1f - ringMinScale * tTarget) / Mathf.Max(0.05f, 1f - tTarget);
            return Mathf.Lerp(max, ringMinScale, Mathf.Clamp01(t));
        }

        void Draw(PlayerController.RescueQteView v)
        {
            if (!Mathf.Approximately(builtTarget, v.Target) || !Mathf.Approximately(builtWindow, v.Window)) Layout(v.Target, v.Window);

            // 위치: 맞잡은 손. 카메라 뒤·화면 밖이면 화면 안쪽으로
            var cam = Camera.main;
            Vector2 screen = new Vector2(Screen.width * 0.5f, Screen.height * 0.45f);
            if (cam != null)
            {
                Vector3 sp = cam.WorldToScreenPoint(v.Anchor);
                if (sp.z > 0f) screen = sp;
                float m = ringSize * 0.7f * canvas.scaleFactor;
                screen.x = Mathf.Clamp(screen.x, m, Screen.width - m);
                screen.y = Mathf.Clamp(screen.y, m, Screen.height - m);
            }
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screen, null, out Vector2 local);
            root.anchoredPosition = local;

            float t = v.Progress;
            bool waiting = t < 0f;
            float s = Scale(waiting ? 0f : t, v.Target);
            bool inBand = !waiting && Mathf.Abs(t - v.Target) <= v.Window;
            bool done = v.Outcome != 0;
            shrink.gameObject.SetActive(!done && t <= 1.05f);
            shrink.localScale = Vector3.one * s;
            shrinkImg.color = inBand ? shrinkHitColor : shrinkColor;
            // 아트 링은 이미 초록이라 흰색 기준으로 곱한다
            Color baseC = targetRingSprite != null ? Color.white : targetColor;
            var c = baseC;
            if (done) c = v.Outcome == 1 ? (targetRingSprite != null ? Color.white : okColor) : failColor;
            else if (inBand) c = targetRingSprite != null ? new Color(1.15f, 1.15f, 1.15f) : Color.Lerp(targetColor, Color.white, 0.35f);
            targetImg.color = c;
            // 준비 중에는 링이 살짝 나타난다
            group.alpha = waiting ? Mathf.Clamp01(1f + t * 3f) * 0.6f + 0.4f : 1f;
            if (done) group.alpha = Mathf.Clamp01((0.9f - v.OutcomeAge) / 0.3f);

            SetDot(myDot, myMark, myLabel, v.MyRole, v.MyResult, true);
            SetDot(partnerDot, partnerMark, partnerLabel, v.PartnerRole, v.PartnerResult, false);

            resultImg.gameObject.SetActive(done);
            if (done)
            {
                resultImg.sprite = v.Outcome == 1 ? (resultOkSprite != null ? resultOkSprite : Check()) : (resultFailSprite != null ? resultFailSprite : Cross());
                resultImg.color = resultOkSprite != null || resultFailSprite != null ? Color.white : (v.Outcome == 1 ? okColor : failColor);
            }
            // 성공 버스트: 0.5초 동안 커지며 사라짐
            bool burst = done && v.Outcome == 1 && v.OutcomeAge < 0.5f;
            burstImg.gameObject.SetActive(burst);
            if (burst)
            {
                float k = v.OutcomeAge / 0.5f;
                burstImg.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.8f, 1.8f, k);
                var bc = Color.Lerp(Color.white, okColor, 0.4f); bc.a = 1f - k;
                burstImg.color = bc;
            }
            handImg.gameObject.SetActive(!done);
            keyImg.gameObject.SetActive(!done && v.MyResult == 0);

            string text;
            if (done) text = v.Outcome == 1 ? "성공!" : "놓쳤다…";
            else if (waiting) text = v.IAmHanger ? "손을 잡았다!" : "손을 잡았다!";
            else if (v.MyResult == 1) text = "좋아! 동료 기다리는 중";
            else if (v.MyResult == 2) text = "빗나갔다!";
            else text = "링이 초록에 겹칠 때 E!";
            if (message.text != text) message.text = text;
        }

        void SetDot(Image dot, Image mark, TMP_Text label, PlayerRole role, int result, bool me)
        {
            var art = role == PlayerRole.B_Blue ? blueDotSprite : role == PlayerRole.A_Red ? redDotSprite : (redDotSprite != null ? redDotSprite : null);
            if (art != null)
            {
                if (dot.sprite != art) dot.sprite = art;
                dot.color = role == PlayerRole.None ? pendingColor : Color.white;
            }
            else dot.color = role == PlayerRole.B_Blue ? blueColor : role == PlayerRole.A_Red ? redColor : pendingColor;
            mark.color = result == 1 ? okColor : result == 2 ? failColor : pendingColor;
            string l = me ? "나" : "동료";
            if (label.text != l) label.text = l;
        }

        // ---------- 만들기 ----------

        void Layout(float tTarget, float window)
        {
            builtTarget = tTarget;
            builtWindow = window;
            bandOuter = Scale(tTarget - window, tTarget);
            bandInner = Scale(tTarget + window, tTarget);
            if (targetRingSprite != null)
            {
                // 그림의 도넛이 성공 구간을 덮도록: 바깥 = bandOuter
                targetImg.sprite = targetRingSprite;
                target.sizeDelta = Vector2.one * ringSize * bandOuter;
            }
            else
            {
                targetImg.sprite = RingSprite(bandInner / bandOuter, 1f);
                target.sizeDelta = Vector2.one * ringSize * bandOuter;
            }
        }

        void Build()
        {
            if (font == null) font = TMP_Settings.defaultFontAsset;
            canvas = gameObject.GetComponent<Canvas>();
            if (canvas == null) canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = gameObject.GetComponent<CanvasScaler>();
            if (scaler == null) scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasRect = (RectTransform)transform;

            root = New("Ring", canvasRect, Vector2.zero, Vector2.one * ringSize);
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            group = root.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            target = New("TargetRing", root, Vector2.zero, Vector2.one * ringSize);
            targetImg = Img(target, null);
            shrink = New("ShrinkRing", root, Vector2.zero, Vector2.one * ringSize);
            shrinkImg = Img(shrink, shrinkRingSprite != null ? shrinkRingSprite : RingSprite(0.9f, 1f));

            var hand = New("HandIcon", root, Vector2.zero, Vector2.one * ringSize * handScale); // 아트: 손 그림이 세로로 길어 링의 60% 안팎
            handImg = Img(hand, handIconSprite != null ? handIconSprite : RingSprite(0f, 1f));
            if (handIconSprite == null) handImg.color = new Color(0.35f, 0.9f, 0.35f, 0.85f);

            var key = New("KeyE", root, new Vector2(ringSize * 0.62f, ringSize * 0.32f), Vector2.one * 64f);
            keyImg = Img(key, keySprite != null ? keySprite : RingSprite(0f, 1f));
            if (keySprite == null) keyImg.color = new Color(1f, 0.95f, 0.8f);
            keyLabel = Txt(key, "E", 38f, new Color32(90, 48, 18, 255)); // 아트: 키캡은 글자 없음, E는 진갈색 TMP

            var burstRt = New("Burst", root, Vector2.zero, Vector2.one * ringSize);
            burstImg = Img(burstRt, burstSprite != null ? burstSprite : RingSprite(0.85f, 1f));
            burstRt.gameObject.SetActive(false);
            var res = New("Result", root, Vector2.zero, Vector2.one * ringSize * 0.6f);
            resultImg = Img(res, null);

            // 나 / 동료 점
            Dot(root, new Vector2(-46f, -ringSize * 0.5f - 64f), out myDot, out myMark, out myLabel);
            Dot(root, new Vector2(46f, -ringSize * 0.5f - 64f), out partnerDot, out partnerMark, out partnerLabel);

            var msg = New("Message", root, new Vector2(0f, ringSize * 0.5f + 44f), new Vector2(620f, 60f));
            message = Txt(msg, "", 34f, Color.white);
            message.outlineWidth = 0.25f;
            message.outlineColor = new Color32(60, 35, 15, 255);
        }

        void Dot(RectTransform parent, Vector2 pos, out Image dot, out Image mark, out TMP_Text label)
        {
            var m = New("Mark", parent, pos, Vector2.one * 58f);
            mark = Img(m, RingSprite(0.72f, 1f));
            var d = New("Dot", m, Vector2.zero, Vector2.one * 42f);
            dot = Img(d, redDotSprite != null ? redDotSprite : RingSprite(0f, 1f));
            var l = New("Label", m, new Vector2(0f, -44f), new Vector2(120f, 34f));
            label = Txt(l, "", 24f, Color.white);
            label.outlineWidth = 0.25f;
            label.outlineColor = new Color32(60, 35, 15, 255);
        }

        static RectTransform New(string n, RectTransform parent, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(n, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        static Image Img(RectTransform rt, Sprite s)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = s;
            img.raycastTarget = false;
            img.preserveAspect = true;
            return img;
        }

        TMP_Text Txt(RectTransform rt, string text, float size, Color color)
        {
            // 그림(Image)이 이미 있으면 글자는 자식에 (Graphic은 오브젝트당 하나)
            if (rt.GetComponent<Graphic>() != null)
            {
                rt = New("Text", rt, Vector2.zero, Vector2.zero);
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
            }
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = TextAlignmentOptions.Center;
            t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            return t;
        }

        // ---------- 임시 그림 (아트 오기 전) ----------

        static readonly System.Collections.Generic.Dictionary<int, Sprite> cache = new System.Collections.Generic.Dictionary<int, Sprite>();

        // inner/outer: 반지름 비율 (inner 0 = 꽉 찬 원)
        static Sprite RingSprite(float inner, float outer)
        {
            int key = Mathf.RoundToInt(inner * 1000f) * 10000 + Mathf.RoundToInt(outer * 1000f);
            if (cache.TryGetValue(key, out var s) && s != null) return s;
            const int N = 256;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "RescueRing_tmp" };
            var px = new Color32[N * N];
            float half = N * 0.5f, ro = half * outer, ri = half * inner;
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(half, half));
                    float a = Mathf.Clamp01(ro - d) * (inner <= 0f ? 1f : Mathf.Clamp01(d - ri));
                    px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply();
            s = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
            cache[key] = s;
            return s;
        }

        static Sprite check, cross;
        static Sprite Check() => check != null ? check : (check = Glyph(true));
        static Sprite Cross() => cross != null ? cross : (cross = Glyph(false));

        // 임시 체크(✓) / 엑스(✕) 그림
        static Sprite Glyph(bool ok)
        {
            const int N = 128;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[N * N];
            Vector2 a0, a1, b0, b1;
            if (ok) { a0 = new Vector2(22, 66); a1 = new Vector2(52, 34); b0 = a1; b1 = new Vector2(106, 96); }
            else { a0 = new Vector2(28, 28); a1 = new Vector2(100, 100); b0 = new Vector2(28, 100); b1 = new Vector2(100, 28); }
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    float d = Mathf.Min(SegDist(p, a0, a1), SegDist(p, b0, b1));
                    float a = Mathf.Clamp01(11f - d);
                    px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        }

        static float SegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return Vector2.Distance(p, a + ab * t);
        }
    }
}
