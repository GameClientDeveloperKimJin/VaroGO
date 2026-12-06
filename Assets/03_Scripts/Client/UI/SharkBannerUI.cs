using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// 청상아리 첫 진입 경고 배너 (2026-12-03, 아트_UI B안).
    /// 화면 위쪽 16% 가운데에 가로 띠 + 붉은 지느러미 아이콘 + "청상아리의 공격성이 높아졌다" (+ 작은 WARNING).
    /// SharkAttackZone이 내 캐릭터가 처음 출발 섬에 들어올 때 한 번 만들어 Show 한다. 등장·사라짐은 짧은 페이드만 (본 연출은 연출 세션 몫).
    /// </summary>
    public class SharkBannerUI : MonoBehaviour
    {
        [SerializeField] TMP_FontAsset font;
        [SerializeField] Sprite bandSprite, finSprite;
        [SerializeField] bool showWarningLabel = true;
        [SerializeField] string warningText = "WARNING";

        [Header("기준 해상도 1920×1080")]
        [SerializeField] Vector2 bandSize = new Vector2(1250f, 110f);
        [Tooltip("화면 위에서 띠 가운데까지 (화면 높이 비율)")]
        [SerializeField, Range(0f, 0.5f)] float topRatio = 0.16f;
        [SerializeField] float finHeight = 64f;
        [SerializeField] float fontSize = 46f;
        [SerializeField] float warningSize = 18f;
        [SerializeField] int sortingOrder = 60;

        [Header("색")]
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);
        [SerializeField] Color outlineColor = new Color32(70, 40, 18, 255);
        [SerializeField] float outlineWidth = 0.28f;
        [SerializeField] Color warningColor = new Color32(255, 120, 90, 255);

        [Header("등장·사라짐 (임시, 연출 세션이 교체)")]
        [SerializeField, Min(0f)] float fadeIn = 0.25f;
        [SerializeField, Min(0f)] float fadeOut = 0.4f;

        CanvasGroup group;
        TMP_Text label;
        float shownAt = -100f, duration;
        /// <summary>표시 시간(초, 페이드 포함) / 보이기 시작한 시각 / 페이드 시간 (연출용)</summary>
        public float Duration => duration;
        public float ShownAt => shownAt;
        public float FadeIn => fadeIn;
        public float FadeOut => fadeOut;

        public void Show(string text, float seconds)
        {
            Build();
            label.text = text;
            PlaceFin();
            duration = Mathf.Max(0.5f, seconds);
            shownAt = Time.time;
            gameObject.SetActive(true);
            GameAudio.Play2D("ui_s1_shark_banner", 0.8f);
        }

        void Build()
        {
            if (group != null) return;
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            group = gameObject.AddComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;
            group.alpha = 0f;

            var band = new GameObject("Band", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            band.SetParent(transform, false);
            band.anchorMin = band.anchorMax = new Vector2(0.5f, 1f - topRatio);
            band.sizeDelta = bandSize;
            var bandImg = band.GetComponent<Image>();
            bandImg.sprite = bandSprite;
            bandImg.raycastTarget = false;
            if (bandSprite == null) bandImg.color = new Color(0.1f, 0.03f, 0.03f, 0.7f);

            label = MakeText(band, "Text", fontSize, textColor);
            label.rectTransform.anchoredPosition = new Vector2(finHeight * 0.6f, -4f);

            if (finSprite != null)
            {
                var fin = new GameObject("Fin", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
                fin.SetParent(band, false);
                fin.sizeDelta = new Vector2(finHeight, finHeight);
                var img = fin.GetComponent<Image>();
                img.sprite = finSprite; img.preserveAspect = true; img.raycastTarget = false;
                finRect = fin;
            }

            if (showWarningLabel)
            {
                var warn = MakeText(band, "Warning", warningSize, warningColor);
                warn.text = warningText;
                warn.characterSpacing = 18f;
                warn.rectTransform.anchoredPosition = new Vector2(0f, bandSize.y * 0.5f - warningSize * 0.2f);
                warn.outlineWidth = 0.2f;
            }
        }

        RectTransform finRect;

        // 글자 폭에 맞춰 지느러미를 글자 왼쪽에 (글자를 넣은 뒤 계산)
        void PlaceFin()
        {
            if (finRect == null) return;
            label.ForceMeshUpdate();
            float w = label.preferredWidth;
            float textX = finHeight * 0.45f;
            label.rectTransform.anchoredPosition = new Vector2(textX, -4f);
            finRect.anchoredPosition = new Vector2(textX - w * 0.5f - finHeight * 0.65f, -2f);
        }

        TMP_Text MakeText(RectTransform parent, string name, float size, Color color)
        {
            var rt = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.sizeDelta = new Vector2(bandSize.x, bandSize.y);
            var t = rt.GetComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.fontSize = size;
            t.color = color;
            t.alignment = TextAlignmentOptions.Center;
            t.enableWordWrapping = false;
            t.raycastTarget = false;
            t.outlineWidth = outlineWidth;
            t.outlineColor = outlineColor;
            return t;
        }

        void Update()
        {
            if (group == null) return;
            float t = Time.time - shownAt;
            float a = t < fadeIn ? (fadeIn > 0f ? t / fadeIn : 1f)
                    : t < duration - fadeOut ? 1f
                    : Mathf.Clamp01((duration - t) / Mathf.Max(0.01f, fadeOut));
            group.alpha = a;
            if (t >= duration) Destroy(gameObject);
        }
    }
}
