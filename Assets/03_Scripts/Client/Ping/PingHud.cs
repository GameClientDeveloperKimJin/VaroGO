using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// 핑 화면 그리기 공용 (2026-11-29 아트 적용). PingSystem 아래 Overlay 캔버스 하나에 원형 메뉴·찍힌 핑을 올린다.
    /// 그림은 로컬 플레이어 PlayerTuning.pingSkin. 없으면 null → 예전 OnGUI로 그린다.
    /// </summary>
    static class PingHud
    {
        public static readonly Color Cream = new Color32(255, 248, 230, 255);
        public static readonly Color StepOutline = new Color32(20, 70, 20, 255);
        public static readonly Color DangerOutline = new Color32(110, 20, 15, 255);
        public static readonly Color StepTint = new Color32(90, 230, 110, 255);
        public static readonly Color DangerTint = new Color32(255, 80, 60, 255);
        public static readonly Color DangerArrowTint = new Color32(255, 90, 70, 255);
        public const float OutlineWidth = 0.3f;

        static Canvas canvas;

        public static PingSkin Skin
        {
            get
            {
                var all = PlayerController.All;
                for (int i = 0; i < all.Count; i++)
                    if (all[i].IsLocal) return all[i].Tuning != null ? all[i].Tuning.pingSkin : null;
                return null;
            }
        }

        public static RectTransform Root(Transform owner)
        {
            if (canvas == null)
            {
                var go = new GameObject("PingHUD", typeof(RectTransform));
                go.transform.SetParent(owner, false);
                canvas = go.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 50; // 일시정지 메뉴(900) 아래
                var scaler = go.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;
            }
            return (RectTransform)canvas.transform;
        }

        // 화면 픽셀 좌표(왼쪽 아래 0) → 캔버스 로컬
        public static Vector2 ToLocal(Vector2 screen)
        {
            var rt = (RectTransform)canvas.transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, screen, null, out Vector2 local);
            return local;
        }

        public static RectTransform New(string name, Transform parent, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size;
            return rt;
        }

        public static Image Img(string name, Transform parent, Sprite sprite, Vector2 size)
        {
            var img = New(name, parent, size).gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
        }

        public static TMP_Text Txt(string name, Transform parent, TMP_FontAsset font, float size, Vector2 box)
        {
            var t = New(name, parent, box).gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.fontSize = size;
            t.color = Cream;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            t.outlineWidth = OutlineWidth;
            return t;
        }

        // 글자 외곽선 색 (바뀔 때만 머티리얼에 쓴다)
        public static void Outline(TMP_Text t, Color c)
        {
            Color32 c32 = c;
            if (!t.outlineColor.Equals(c32)) t.outlineColor = c32;
        }
    }
}
