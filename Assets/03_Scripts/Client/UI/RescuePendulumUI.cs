using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// 구출 QTE 3안 "반원형 진자 게이지" (ui_4.md §3.3). 화면 가운데 아래에 반원(180°) 계기판.
    /// 바늘이 왼쪽 끝(90°)에서 오른쪽으로 쓸고 지나가며, 맨 위 초록 성공 구간을 지날 때 각자 E. 판정은 1·2안과 같다 (진행 t가 성공 구간 안).
    /// 바늘 각도: 성공 구간 가운데(Target)에서 정확히 맨 위(0°). 한 번만 쓸고 지나간다(왕복 없음, 판정이 한 번이라).
    /// 아래 양쪽에 레드(왼쪽)·블루(오른쪽) 점 = 각자 입력 결과 (회색 대기 / 초록 / 빨강).
    /// </summary>
    public class RescuePendulumUI : RescueQteUIBase
    {
        [Header("그림 (비우면 임시 도형)")]
        [Tooltip("반원 계기판 바탕. 꽉 찬 고리 그림을 위쪽 반만 채워 쓴다 (Filled Radial360 반 바퀴)")]
        [SerializeField] Sprite dialSprite;
        [Tooltip("초록 성공 구간. 꽉 찬 고리 그림 (구간 각도만큼 채워 쓴다, Filled Radial360)")]
        [SerializeField] Sprite zoneSprite;
        [Tooltip("실패 때 바꿔 끼우는 빨간 구간 (zoneSprite와 같은 크기·두께). 비우면 흐리게만")]
        [SerializeField] Sprite zoneFailSprite;
        [Tooltip("바늘. 아래쪽 가운데가 회전축")]
        [SerializeField] Sprite needleSprite;
        [Tooltip("바늘 축 (가운데 동그라미)")]
        [SerializeField] Sprite hubSprite;
        [SerializeField] Sprite handIconSprite;
        [SerializeField] Sprite keySprite;
        [SerializeField] Sprite redIconSprite;
        [SerializeField] Sprite blueIconSprite;
        [SerializeField] Sprite resultOkSprite;
        [SerializeField] Sprite resultFailSprite;
        [SerializeField] Sprite burstSprite;
        [Tooltip("안내 글자·나/동료 이름표 재질 (로비 팝업 제목과 같은 갈색 외곽선). 비우면 코드 외곽선")]
        [SerializeField] Material textMaterial;
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);

        [Header("크기·색")]
        [Tooltip("계기판 반지름 (기준 해상도 1920×1080 px)")]
        [SerializeField] float radius = 210f;
        [Tooltip("고리 두께 비율 (0~1, 반지름 대비)")]
        [Range(0.1f, 0.5f)] [SerializeField] float ringThickness = 0.24f;
        [Tooltip("화면 아래에서 바늘 축까지 (px)")]
        [SerializeField] float bottomOffset = 150f;
        [SerializeField] float iconSize = 70f;
        [SerializeField] int sortingOrder = 60;
        [SerializeField] Color dialColor = new Color(0.35f, 0.22f, 0.12f, 0.9f);
        [SerializeField] Color zoneColor = new Color(0.35f, 0.9f, 0.35f);
        [SerializeField] Color needleColor = new Color(1f, 0.95f, 0.8f);
        [SerializeField] Color needleHitColor = new Color(0.55f, 1f, 0.55f);
        [SerializeField] Color redColor = new Color(0.92f, 0.3f, 0.25f);
        [SerializeField] Color blueColor = new Color(0.3f, 0.55f, 0.95f);
        [SerializeField] Color pendingColor = new Color(0.55f, 0.55f, 0.55f, 0.8f);
        [SerializeField] Color okColor = new Color(0.35f, 0.9f, 0.35f);
        [SerializeField] Color failColor = new Color(0.95f, 0.25f, 0.2f);

        RectTransform root, zone, needle;
        Image dialImg, zoneImg, needleImg, hubImg, handImg, keyImg, resultImg, burstImg, redMark, blueMark;
        TMP_Text redLabel, blueLabel, message;
        CanvasGroup group;
        float builtTarget = -1f, builtWindow = -1f;
        Sprite zoneBase;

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

        // 진행 t → 바늘 각도 (Z 회전, +90 왼쪽 끝 / 0 맨 위 / -90 오른쪽 끝)
        static float Angle(float t, float target) =>
            Mathf.Clamp(90f * (1f - Mathf.Clamp01(t) / Mathf.Max(0.05f, target)), -90f, 90f);

        void Draw(PlayerController.RescueQteView v)
        {
            if (!Mathf.Approximately(builtTarget, v.Target) || !Mathf.Approximately(builtWindow, v.Window))
            {
                builtTarget = v.Target;
                builtWindow = v.Window;
                // 성공 구간 반각 = 바늘이 Target ± Window 동안 움직이는 각도
                float half = Mathf.Clamp(90f * v.Window / Mathf.Max(0.05f, v.Target), 3f, 80f);
                zoneImg.fillAmount = half * 2f / 360f;
                zone.localEulerAngles = new Vector3(0f, 0f, half);
            }

            float t = v.Progress;
            bool waiting = t < 0f;
            bool done = v.Outcome != 0;
            bool inBand = !waiting && Mathf.Abs(t - v.Target) <= v.Window;

            // 판정 뒤에는 바늘을 맨 위에 세운다 (성공) / 그 자리에서 멈춘다 (실패)
            if (!done || v.Outcome == 1) needle.localEulerAngles = new Vector3(0f, 0f, done ? 0f : Angle(waiting ? 0f : t, v.Target));
            needleImg.color = needleSprite != null ? (inBand ? needleHitColor : Color.white) : (inBand ? needleHitColor : needleColor);

            var zc = zoneSprite != null ? Color.white : zoneColor;
            // 실패: 빨간 구간 그림으로 바꿔 끼운다 (원색 그대로). 그림이 없으면 아트는 흐리게, 임시 도형은 빨강
            bool failArt = done && v.Outcome == 2 && zoneFailSprite != null;
            var wantZone = failArt ? zoneFailSprite : zoneBase;
            if (zoneImg.sprite != wantZone) zoneImg.sprite = wantZone;
            if (done) zc = v.Outcome == 1 ? (zoneSprite != null ? Color.white : okColor)
                : failArt ? Color.white : (zoneSprite != null ? new Color(1f, 1f, 1f, 0.3f) : failColor);
            else if (inBand) zc = zoneSprite != null ? new Color(1.15f, 1.15f, 1.15f) : Color.Lerp(zoneColor, Color.white, 0.35f);
            zoneImg.color = zc;

            group.alpha = waiting ? Mathf.Clamp01(1f + t * 3f) * 0.6f + 0.4f : 1f;
            if (done) group.alpha = Mathf.Clamp01((0.9f - v.OutcomeAge) / 0.3f);

            // 왼쪽 = 레드(A), 오른쪽 = 블루(B). 결과는 역할로 찾는다
            bool iAmBlue = v.MyRole == PlayerRole.B_Blue;
            redMark.color = Mark(iAmBlue ? v.PartnerResult : v.MyResult);
            blueMark.color = Mark(iAmBlue ? v.MyResult : v.PartnerResult);
            SetLabel(redLabel, iAmBlue ? "동료" : "나");
            SetLabel(blueLabel, iAmBlue ? "나" : "동료");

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
            else text = "바늘이 초록을 지날 때 E!";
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
            // root 가운데 = 바늘 축
            root = New("Pendulum", canvasRect, new Vector2(0f, bottomOffset), new Vector2(radius * 2f, radius * 2f));
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0f);
            group = root.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            float inner = 1f - ringThickness;
            var dial = New("Dial", root, Vector2.zero, Vector2.one * radius * 2f);
            dialImg = Img(dial, dialSprite != null ? dialSprite : RingSprite(inner, 1f));
            dialImg.preserveAspect = false;
            dialImg.type = Image.Type.Filled;
            dialImg.fillMethod = Image.FillMethod.Radial360;
            dialImg.fillOrigin = (int)Image.Origin360.Left; // 왼쪽에서 시계 방향으로 반 바퀴 = 위쪽 반원
            dialImg.fillClockwise = true;
            dialImg.fillAmount = 0.5f;
            dialImg.color = dialSprite != null ? Color.white : dialColor;

            // 성공 구간: 맨 위에서 시계 방향으로 채우고, 반각만큼 반시계로 돌려 가운데를 맞춘다 (Draw에서)
            zone = New("Zone", root, Vector2.zero, Vector2.one * radius * 2.08f);
            zoneImg = Img(zone, zoneSprite != null ? zoneSprite : RingSprite(inner - 0.04f, 1f));
            zoneBase = zoneImg.sprite;
            zoneImg.preserveAspect = false;
            zoneImg.type = Image.Type.Filled;
            zoneImg.fillMethod = Image.FillMethod.Radial360;
            zoneImg.fillOrigin = (int)Image.Origin360.Top;
            zoneImg.fillClockwise = true;

            var hand = New("HandIcon", root, new Vector2(0f, radius + iconSize * 0.75f), Vector2.one * iconSize * 1.1f);
            handImg = Img(hand, handIconSprite != null ? handIconSprite : RingSprite(0f, 1f));
            if (handIconSprite == null) handImg.color = new Color(0.35f, 0.9f, 0.35f, 0.85f);

            float needleH = radius * 0.92f;
            // 아트 바늘: 그림 비율대로 폭, 회전축 = 스프라이트 Pivot (예: 아래 가운데에서 32px 위)
            float needleW = needleSprite != null ? needleH * needleSprite.rect.width / Mathf.Max(1f, needleSprite.rect.height) : 22f;
            needle = New("Needle", root, Vector2.zero, new Vector2(needleW, needleH));
            needle.pivot = needleSprite != null
                ? new Vector2(needleSprite.pivot.x / needleSprite.rect.width, needleSprite.pivot.y / needleSprite.rect.height)
                : new Vector2(0.5f, 0f);
            needle.anchoredPosition = Vector2.zero;
            needleImg = Img(needle, needleSprite != null ? needleSprite : NeedleTmp());
            needleImg.preserveAspect = false;

            var hub = New("Hub", root, Vector2.zero, Vector2.one * 46f);
            hubImg = Img(hub, hubSprite != null ? hubSprite : RingSprite(0f, 1f));
            hubImg.color = hubSprite != null ? Color.white : new Color32(90, 48, 18, 255);

            Icon("RedIcon", redIconSprite, redColor, new Vector2(-radius - iconSize * 0.2f, -iconSize * 0.45f), out redMark, out redLabel);
            Icon("BlueIcon", blueIconSprite, blueColor, new Vector2(radius + iconSize * 0.2f, -iconSize * 0.45f), out blueMark, out blueLabel);

            var burstRt = New("Burst", root, new Vector2(0f, radius * 0.45f), Vector2.one * 170f);
            burstImg = Img(burstRt, burstSprite != null ? burstSprite : RingSprite(0.85f, 1f));
            burstRt.gameObject.SetActive(false);
            var res = New("Result", root, new Vector2(0f, radius * 0.45f), Vector2.one * 110f);
            resultImg = Img(res, null);

            var key = New("KeyE", root, new Vector2(radius + iconSize * 1.3f, radius * 0.35f), Vector2.one * 64f);
            keyImg = Img(key, keySprite != null ? keySprite : RingSprite(0f, 1f));
            if (keySprite == null) keyImg.color = new Color(1f, 0.95f, 0.8f);
            Txt(key, "E", 38f, new Color32(90, 48, 18, 255));

            var msg = New("Message", root, new Vector2(0f, radius + iconSize * 1.65f), new Vector2(760f, 60f));
            message = Txt(msg, "", 34f, textColor);
            StyleText(message);
        }

        void Icon(string n, Sprite art, Color color, Vector2 pos, out Image mark, out TMP_Text label)
        {
            var icon = New(n, root, pos, Vector2.one * iconSize);
            mark = Img(icon, RingSprite(0.8f, 1f)); // 결과 테두리 (회색 대기 / 초록 / 빨강)
            var face = New("Face", icon, Vector2.zero, Vector2.one * iconSize * 0.8f);
            var img = Img(face, art != null ? art : RingSprite(0f, 1f));
            img.color = art != null ? Color.white : color;
            var l = New("Label", icon, new Vector2(0f, -iconSize * 0.75f), new Vector2(120f, 34f));
            label = Txt(l, "", 24f, textColor);
            StyleText(label);
        }

        void StyleText(TMP_Text t)
        {
            if (textMaterial != null) { t.fontSharedMaterial = textMaterial; return; }
            t.outlineWidth = 0.25f;
            t.outlineColor = new Color32(90, 48, 18, 255);
        }

        // 임시 바늘 (아래 넓고 위로 뾰족, 흰색)
        static Sprite needleTmp;
        static Sprite NeedleTmp()
        {
            if (needleTmp != null) return needleTmp;
            const int W = 32, H = 256;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "RescueNeedle_tmp" };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float k = y / (float)(H - 1);
                float halfW = Mathf.Lerp(W * 0.42f, 1.5f, k);
                for (int x = 0; x < W; x++)
                {
                    float d = Mathf.Abs(x + 0.5f - W * 0.5f);
                    px[y * W + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(halfW - d) * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply();
            needleTmp = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0f), 100f);
            return needleTmp;
        }
    }
}
