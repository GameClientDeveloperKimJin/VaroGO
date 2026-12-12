using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// 구출 QTE 화면 4종 공통 (ui_4.md). PlayerController가 시안마다 하나씩 만들고 Bind(주인, 시안 번호)를 부른다.
    /// 이번 QTE의 View.Variant가 내 번호일 때만 켜진다. 판정(시간·성공 구간)은 4종 모두 같고 그리는 방식만 다르다.
    /// </summary>
    public abstract class RescueQteUIBase : MonoBehaviour
    {
        [SerializeField] protected TMP_FontAsset font;

        protected PlayerController owner;
        protected int variant = 1;

        public void Bind(PlayerController p, int v)
        {
            owner = p;
            variant = v;
        }

        Camera spectatorCamera; // 관전 화면이면 그 팀 카메라

        public void BindSpectator(Camera cam) => spectatorCamera = cam;

        // 월드 위치를 화면에 옮길 때 쓰는 카메라
        protected Camera ViewCamera => spectatorCamera != null ? spectatorCamera : Camera.main;

        // 화면에서 이 UI가 쓰는 영역 (px). 관전 분할 화면이면 그 카메라 쪽 절반
        protected Rect ViewArea => spectatorCamera != null ? spectatorCamera.pixelRect : new Rect(0f, 0f, Screen.width, Screen.height);

        // 이번 프레임에 보여야 하면 true. 판정 뒤 0.9초까지 결과를 보여 준다
        protected bool TryView(out PlayerController.RescueQteView v)
        {
            v = default;
            bool on = owner != null && (owner.IsLocal || owner.SpectatorViewed) && owner.TryGetRescueQteView(out v) && v.Variant == variant;
            if (on && v.Outcome != 0 && v.OutcomeAge > 0.9f) on = false;
            return on;
        }

        // 손 잡은 직후 문구. 두 번째 기회부터는 남은 기회를 알려 준다
        protected static string WaitText(PlayerController.RescueQteView v)
        {
            if (v.Attempt <= 1) return "손을 잡았다!";
            return v.Attempt >= v.MaxAttempts ? "마지막 기회!" : $"다시! ({v.Attempt}/{v.MaxAttempts})";
        }

        // 화면 Canvas (Overlay, 1920×1080 기준)
        protected Canvas SetupCanvas(int sortingOrder)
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
            return canvas;
        }

        protected static RectTransform New(string n, RectTransform parent, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(n, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        protected static Image Img(RectTransform rt, Sprite s)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = s;
            img.raycastTarget = false;
            img.preserveAspect = true;
            return img;
        }

        protected TMP_Text Txt(RectTransform rt, string text, float size, Color color)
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

        protected static readonly System.Collections.Generic.Dictionary<int, Sprite> cache = new System.Collections.Generic.Dictionary<int, Sprite>();

        // inner/outer: 반지름 비율 (inner 0 = 꽉 찬 원)
        protected static Sprite RingSprite(float inner, float outer)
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

        protected static Sprite check, cross;
        protected static Sprite Check() => check != null ? check : (check = Glyph(true));
        protected static Sprite Cross() => cross != null ? cross : (cross = Glyph(false));

        // 임시 체크(✓) / 엑스(✕) 그림
        protected static Sprite Glyph(bool ok)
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

        protected static float SegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return Vector2.Distance(p, a + ab * t);
        }
    }
}
