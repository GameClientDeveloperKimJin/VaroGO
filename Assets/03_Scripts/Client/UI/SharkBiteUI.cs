using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// 청상아리 물림 화면 안내 (2026-12-03, 아트_UI 확정안, KJ 통과). 하단 중앙, 숫자 없음.
    ///   1) 내가 물림: [이빨] "물렸다! 파트너를 기다려" + 줄어드는 게이지 (마지막 1초 붉게)
    ///   2) 파트너가 물림(멀리): [이빨] "파트너가 물렸다!" + 게이지
    ///   3) 파트너 가까이(떼어내기 가능): [E] "떼어내기" + 게이지
    ///   4) 결과 1.2초: 성공 [OK] "떼어냈다!" / 실패 [X] "끌려갔다…"
    /// SharkAttackZone이 로컬 PC에 하나 만들어 Bind 한다. 그림은 구출 UI 재사용 + 이빨 아이콘. 점멸·팝 연출은 연출 세션 몫.
    /// </summary>
    public class SharkBiteUI : MonoBehaviour
    {
        [SerializeField] TMP_FontAsset font;
        [SerializeField] Sprite pillSprite, toothSprite, keySprite, gaugeTrackSprite, gaugeFillSprite, okSprite, failSprite;

        [Header("문구")]
        [SerializeField] string bittenText = "물렸다! 파트너를 기다려";
        [SerializeField] string partnerText = "파트너가 물렸다!";
        [SerializeField] string helpText = "떼어내기";
        [SerializeField] string freedText = "떼어냈다!";
        [SerializeField] string draggedText = "끌려갔다…";

        [Header("배치 (기준 1920×1080)")]
        [SerializeField] float pillCenterFromBottom = 140f;
        [SerializeField] float gaugeBelowPill = 50f;
        [SerializeField] float pillHeight = 56f;
        [SerializeField] float iconSize = 42f;
        [SerializeField] float resultIconSize = 46f;
        [SerializeField] float padLeft = 12f, padRight = 34f, gap = 11f;
        [SerializeField] Vector2 gaugeSize = new Vector2(300f, 26f);
        [SerializeField] float fontSize = 30f, bigFontSize = 32f;
        [SerializeField] float resultTime = 1.2f;
        [SerializeField] int sortingOrder = 55;

        [Header("색")]
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color bittenColor = new Color32(255, 205, 150, 255);
        [SerializeField] Color urgentColor = new Color32(255, 120, 90, 255);
        [SerializeField] Color creamColor = new Color32(255, 248, 230, 255);
        [SerializeField] Color okColor = new Color32(190, 240, 120, 255);
        [SerializeField] Color gaugeColor = new Color32(255, 170, 60, 255);
        [SerializeField] Color gaugeUrgentColor = new Color32(235, 60, 45, 255);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);

        SharkAttackZone zone;
        RectTransform pill, icon, gauge, gaugeFill;
        Image pillImg, iconImg, fillImg;
        TMP_Text label, keyLabel;
        float resultUntil = -1f;
        bool resultOk;

        public void Bind(SharkAttackZone z)
        {
            zone = z;
            Build();
            zone.Freed += OnFreed;
            zone.DraggedDown += OnDragged;
        }

        void OnDestroy()
        {
            if (zone == null) return;
            zone.Freed -= OnFreed;
            zone.DraggedDown -= OnDragged;
        }

        // 내가 물린 사람이거나 그 파트너일 때만 결과를 보여 준다 (2인이라 둘 다 해당)
        void OnFreed(PlayerRole target) { resultOk = true; resultUntil = Time.time + resultTime; }
        void OnDragged(PlayerRole target) { resultOk = false; resultUntil = Time.time + resultTime; }

        void Build()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            pill = NewRect("Pill", transform);
            pill.anchorMin = pill.anchorMax = new Vector2(0.5f, 0f);
            pill.anchoredPosition = new Vector2(0f, pillCenterFromBottom);
            pillImg = pill.gameObject.AddComponent<Image>();
            pillImg.sprite = pillSprite;
            pillImg.type = pillSprite != null && pillSprite.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
            pillImg.color = pillColor;
            pillImg.raycastTarget = false;

            icon = NewRect("Icon", pill);
            icon.anchorMin = icon.anchorMax = new Vector2(0f, 0.5f);
            iconImg = icon.gameObject.AddComponent<Image>();
            iconImg.preserveAspect = true;
            iconImg.raycastTarget = false;
            keyLabel = NewText(icon, "Key", 26f, keyTextColor);
            keyLabel.text = "E";

            label = NewText(pill, "Text", fontSize, creamColor);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            label.rectTransform.pivot = new Vector2(0f, 0.5f);

            // 게이지: 세로 그림을 -90° 눕혀 가로로 (안쪽 기준 아래 = 화면 왼쪽). 채움은 길이를 줄여 왼쪽으로 줄어든다
            gauge = NewRect("Gauge", transform);
            gauge.anchorMin = gauge.anchorMax = new Vector2(0.5f, 0f);
            gauge.anchoredPosition = new Vector2(0f, pillCenterFromBottom - gaugeBelowPill);
            gauge.sizeDelta = new Vector2(gaugeSize.y, gaugeSize.x);
            gauge.localRotation = Quaternion.Euler(0f, 0f, -90f);
            var track = gauge.gameObject.AddComponent<Image>();
            track.sprite = gaugeTrackSprite;
            track.type = gaugeTrackSprite != null && gaugeTrackSprite.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
            track.raycastTarget = false;
            if (gaugeTrackSprite == null) track.color = new Color(0f, 0f, 0f, 0.5f);
            gaugeFill = NewRect("Fill", gauge);
            gaugeFill.anchorMin = new Vector2(0f, 0f);
            gaugeFill.anchorMax = new Vector2(1f, 0f);
            gaugeFill.pivot = new Vector2(0.5f, 0f);
            gaugeFill.offsetMin = new Vector2(3f, 3f);
            gaugeFill.offsetMax = new Vector2(-3f, 3f);
            fillImg = gaugeFill.gameObject.AddComponent<Image>();
            fillImg.sprite = gaugeFillSprite;
            fillImg.type = gaugeFillSprite != null && gaugeFillSprite.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
            fillImg.raycastTarget = false;

            pill.gameObject.SetActive(false);
            gauge.gameObject.SetActive(false);
        }

        static RectTransform NewRect(string name, Transform parent)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            return rt;
        }

        TMP_Text NewText(Transform parent, string name, float size, Color color)
        {
            var rt = NewRect(name, parent);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.fontSize = size;
            t.color = color;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            return t;
        }

        void Update()
        {
            if (zone == null) { Destroy(gameObject); return; }
            bool mine = zone.LocalBitten;
            bool help = zone.LocalCanHelp;
            bool partner = !mine && zone.PartnerBitten;
            bool result = Time.time < resultUntil;

            if (mine || help || partner)
            {
                float remain = zone.BiteRemaining;
                bool urgent = remain <= 1f;
                if (mine) Show(toothSprite, false, bittenText, urgent ? urgentColor : bittenColor, fontSize, iconSize);
                else if (help) Show(keySprite, true, helpText, creamColor, bigFontSize, iconSize);
                else Show(toothSprite, false, partnerText, urgent ? urgentColor : bittenColor, fontSize, iconSize);
                gauge.gameObject.SetActive(true);
                float k = Mathf.Clamp01(remain / Mathf.Max(0.01f, zone.BiteHoldTime));
                gaugeFill.sizeDelta = new Vector2(gaugeFill.sizeDelta.x, (gaugeSize.x - 6f) * k);
                fillImg.color = urgent ? gaugeUrgentColor : gaugeColor;
            }
            else if (result)
            {
                Show(resultOk ? okSprite : failSprite, false, resultOk ? freedText : draggedText, resultOk ? okColor : urgentColor, bigFontSize, resultIconSize);
                gauge.gameObject.SetActive(false);
            }
            else
            {
                pill.gameObject.SetActive(false);
                gauge.gameObject.SetActive(false);
            }
        }

        void Show(Sprite sprite, bool key, string text, Color color, float size, float iconPx)
        {
            pill.gameObject.SetActive(true);
            iconImg.sprite = sprite;
            iconImg.enabled = sprite != null;
            keyLabel.gameObject.SetActive(key);
            icon.sizeDelta = new Vector2(iconPx, iconPx);
            icon.anchoredPosition = new Vector2(padLeft + iconPx * 0.5f, 0f);
            if (label.text != text || !Mathf.Approximately(label.fontSize, size)) { label.text = text; label.fontSize = size; label.ForceMeshUpdate(); }
            label.color = color;
            float w = label.preferredWidth;
            label.rectTransform.sizeDelta = new Vector2(w + 4f, pillHeight);
            label.rectTransform.anchoredPosition = new Vector2(padLeft + iconPx + gap, 0f);
            pill.sizeDelta = new Vector2(padLeft + iconPx + gap + w + padRight, pillHeight);
        }
    }
}
