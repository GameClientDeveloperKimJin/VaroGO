using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// 낙석 경사로(RockfallZone) 화면 안내 (2026-12-02). 숫자는 쓰지 않는다 (KJ 방침).
    ///   · 막는 중(E 홀드): 하단 중앙 [E] "누르고 있기" + 남은 막기 시간 게이지
    ///   · 돌이 코앞(LocalBraceAvailable): 큰 [E] "버티기!" (맥박)
    ///   · 파트너가 버티는 중(IsBracing): 하단 중앙 위 화살표 + "지금 올라가!"
    ///   · 낙석 예고: 다음 돌이 닿을 자리에 "!" + 줄어드는 링 (화면 밖이면 가장자리 + 방향 화살표)
    ///   · 맞았을 때: 붉은 화면 번쩍
    /// RockfallZone.HasUi를 켜서 구역의 임시 글자(OnGUI)를 끈다. "낙석 막기 (E 홀드)" 안내는 구역이 InteractPrompt로 직접 띄운다.
    /// PlayerController가 로컬 플레이어마다 하나 만든다 (PlayerTuning.rockfallUi). 그림은 기존 것 재사용(임시).
    /// </summary>
    public class RockfallUI : MonoBehaviour
    {
        [SerializeField] TMP_FontAsset font;
        [SerializeField] Sprite pillSprite, keySprite, ringSprite, dotSprite, arrowSprite;
        [SerializeField] string blockText = "누르고 있기";
        [SerializeField] string goText = "지금 올라가!";
        [SerializeField] string braceText = "버티기!";
        [SerializeField] string releaseHint = "E 떼기 / Space = 비키기";
        [SerializeField] string warnText = "곧 밀려남!";
        [SerializeField] string goHoldText = "회피 지점에서 돌 옆을 E로 밀기!";
        [SerializeField] string goWarnText = "빨리 회피 지점으로!";
        [SerializeField] string shoveText = "E로 버티기";

        [Header("기준 해상도 1920×1080")]
        [SerializeField] float pillHeight = 56f;
        [Tooltip("낙석 구간 UI 전체 크기 배율 (1 = 원래, 작을수록 작게)")]
        [Range(0.3f, 1f)] [SerializeField] float uiScale = 0.62f;
        [SerializeField] float panelBottom = 90f;
        [SerializeField] float markerSize = 64f;
        [SerializeField] float edgeMargin = 90f;
        [SerializeField] int sortingOrder = 52;

        [Header("색")]
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);
        [SerializeField] Color goColor = new Color32(150, 235, 130, 255);
        [SerializeField] Color dangerColor = new Color32(255, 110, 90, 255);

        PlayerController owner;
        Canvas canvas;
        RectTransform blockPanel, goPill, bracePill, shovePill, barFill, mark, markArrowAxis;
        Image barFillImg, markRing, flash, partnerFillImg;
        RectTransform partnerBar, partnerFill;
        TMP_Text blockLabel, goLabel;
        Color flashColor = new Color(0.9f, 0.1f, 0.08f, 1f);
        float flashStart = -10f;
        // 게이지를 다 써서(가드 브레이크) 이 돌은 더 못 버틴다 → "E 버티기" 안내를 다시 띄우지 않는다. 안내 조건이 1.5초 이상 꺼지면 다음 돌을 위해 풀림
        bool braceSpent;
        float promptIdleSince = -10f;
        float maxT;
        bool hadTelegraph;
        readonly Dictionary<RockfallZone, Action<PlayerController>[]> subs = new Dictionary<RockfallZone, Action<PlayerController>[]>();

        public void Bind(PlayerController p) => owner = p;

        void OnEnable() => RockfallZone.HasUi = true;

        void OnDisable()
        {
            RockfallZone.HasUi = false;
            foreach (var kv in subs) if (kv.Key != null) { kv.Key.PlayerHit -= kv.Value[0]; kv.Key.GuardBroken -= kv.Value[1]; }
            subs.Clear();
        }

        void Awake() => Build();

        void LateUpdate()
        {
            bool free = owner != null && owner.IsLocal && !owner.IsDead && !PlayerInputReader.MenuOpen && !PlayerInputReader.PauseOpen;
            bool shove = false, blocking = false, partnerBlocking = false, telegraph = false, brace = false, holding = false, warn = false, partnerWarn = false;
            float remaining = 0f, tti = 0f, partnerGauge = 1f;
            Vector3 at = default;
            var partner = owner != null ? owner.Partner : null;
            foreach (var z in RockfallZone.All)
            {
                if (z == null || !z.isActiveAndEnabled) continue;
                Subscribe(z);
                if (!z.Active) continue;
                if (z.LocalBlocking)
                {
                    blocking = true;
                    holding = z.LocalHolding;
                    remaining = holding ? z.HoldGauge01 : z.LocalBlockRemaining01;
                    warn = holding && z.HoldWarning;
                    if (holding && z.HoldGauge01 <= 0.001f) braceSpent = true;
                }
                if (z.LocalBraceAvailable) brace = true;
                if (z.LocalShoveAvailable) shove = true;
                if (partner != null && z.IsBracing(partner.Role))
                {
                    partnerBlocking = true;
                    partnerGauge = z.HoldGauge01;
                    partnerWarn = z.HoldWarning;
                }
                if (!telegraph && z.NextTelegraph(out var a, out var t)) { telegraph = true; at = a; tti = t; }
            }

            // 막는 중
            bool showBlock = free && blocking;
            if (showBlock)
            {
                barFill.anchorMax = new Vector2(Mathf.Clamp01(remaining), 1f);
                // 30% 이하: 빨강 깜빡임 + "곧 밀려남!"
                barFillImg.color = warn
                    ? Color.Lerp(new Color32(255, 70, 60, 255), new Color32(255, 200, 190, 255), 0.5f + 0.5f * Mathf.Sin(Time.time * 18f))
                    : Color.Lerp(dangerColor, goColor, remaining);
                string bt = warn ? warnText : blockText;
                if (blockLabel.text != bt) blockLabel.text = bt;
                blockLabel.color = warn ? dangerColor : textColor;
            }
            blockPanel.gameObject.SetActive(showBlock);
            // 돌이 코앞: 큰 "E 버티기!" (짧은 타이밍 느낌으로 맥박)
            if (brace || shove || blocking) promptIdleSince = -10f;
            else if (promptIdleSince < 0f) promptIdleSince = Time.time;
            if (braceSpent && promptIdleSince >= 0f && Time.time - promptIdleSince > 1.5f) braceSpent = false;
            bool showBrace = free && brace && !blocking && !braceSpent;
            if (showBrace) bracePill.localScale = Vector3.one * uiScale * (1f + 0.07f * Mathf.Sin(Time.time * 16f));
            bracePill.gameObject.SetActive(showBrace);
            // 돌이 옆에: 화면 가운데 "지금! E로 밀기!" 강조
            bool showShove = free && shove && !braceSpent;
            if (showShove) shovePill.localScale = Vector3.one * uiScale * (1f + 0.07f * Mathf.Sin(Time.time * 16f));
            shovePill.gameObject.SetActive(showShove);
            bool showGo = free && partnerBlocking && !blocking;
            goPill.gameObject.SetActive(showGo);
            partnerBar.gameObject.SetActive(showGo);
            if (showGo)
            {
                string gt = partnerWarn ? goWarnText : goHoldText;
                if (goLabel.text != gt) goLabel.text = gt;
                goLabel.color = partnerWarn ? dangerColor : goColor;
                partnerFill.anchorMax = new Vector2(Mathf.Clamp01(partnerGauge), 1f);
                partnerFillImg.color = partnerWarn
                    ? Color.Lerp(new Color32(255, 70, 60, 255), new Color32(255, 200, 190, 255), 0.5f + 0.5f * Mathf.Sin(Time.time * 18f))
                    : goColor;
            }

            // 예고
            UpdateTelegraph(free && telegraph && !blocking, at, tti);

            // 피격 번쩍
            float age = Time.time - flashStart;
            float al = age < 0.45f ? 0.35f * (1f - age / 0.45f) : 0f;
            flash.color = new Color(flashColor.r, flashColor.g, flashColor.b, al);
            if (flash.gameObject.activeSelf != (al > 0f)) flash.gameObject.SetActive(al > 0f);
        }

        void Subscribe(RockfallZone z)
        {
            if (subs.ContainsKey(z)) return;
            Action<PlayerController> h = p => { if (p == owner) { flashStart = Time.time; flashColor = new Color(0.9f, 0.1f, 0.08f, 1f); } };
            // 가드 브레이크(게이지 0): 짧게 밝은 주황 번쩍
            Action<PlayerController> gb = p => { if (p == owner) { flashStart = Time.time; flashColor = new Color(1f, 0.6f, 0.15f, 1f); braceSpent = true; } };
            z.PlayerHit += h;
            z.GuardBroken += gb;
            subs[z] = new[] { h, gb };
        }

        void UpdateTelegraph(bool on, Vector3 at, float tti)
        {
            var cam = Camera.main;
            if (!on || cam == null) { hadTelegraph = false; if (mark.gameObject.activeSelf) mark.gameObject.SetActive(false); return; }
            if (!hadTelegraph || tti > maxT) maxT = Mathf.Max(tti, 0.1f);
            hadTelegraph = true;
            float s = canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
            var sp = cam.WorldToScreenPoint(at);
            var center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            var p2 = new Vector2(sp.x, sp.y);
            if (sp.z < 0f) p2 = center - (p2 - center);
            var dir = p2 - center;
            if (dir.sqrMagnitude < 1f) dir = Vector2.up;
            float m = edgeMargin * s;
            bool inside = sp.z > 0f && p2.x > m && p2.x < Screen.width - m && p2.y > m && p2.y < Screen.height - m;
            if (!inside)
            {
                float kx = dir.x != 0f ? (Screen.width * 0.5f - m) / Mathf.Abs(dir.x) : float.MaxValue;
                float ky = dir.y != 0f ? (Screen.height * 0.5f - m) / Mathf.Abs(dir.y) : float.MaxValue;
                p2 = center + dir * Mathf.Min(kx, ky);
            }
            mark.anchoredPosition = new Vector2(p2.x / s, p2.y / s);
            markRing.fillAmount = Mathf.Clamp01(tti / maxT);
            markArrowAxis.gameObject.SetActive(!inside);
            if (!inside) markArrowAxis.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f);
            if (!mark.gameObject.activeSelf) mark.gameObject.SetActive(true);
        }

        // ---------- 만들기 ----------

        void Build()
        {
            if (font == null) font = TMP_Settings.defaultFontAsset;
            canvas = GetComponent<Canvas>();
            if (canvas == null) canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = GetComponent<CanvasScaler>();
            if (scaler == null) scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var fl = NewRect("HitFlash", (RectTransform)transform);
            Stretch(fl);
            flash = fl.gameObject.AddComponent<Image>();
            flash.color = new Color(0.9f, 0.1f, 0.08f, 0f);
            flash.raycastTarget = false;
            fl.gameObject.SetActive(false);

            BuildBlockPanel();
            BuildGoPill();
            BuildBracePill();
            BuildShove();
            BuildMark();

            // 전체 크기 (맥박 있는 알약은 LateUpdate에서 곱함)
            foreach (var r in new[] { blockPanel, goPill, partnerBar, mark })
                r.localScale = Vector3.one * uiScale;
        }

        void BuildBlockPanel()
        {
            blockPanel = Pill("BlockPanel", true);
            var col = blockPanel.gameObject.AddComponent<VerticalLayoutGroup>();
            col.padding = new RectOffset(34, 34, 12, 16);
            col.spacing = 8f;
            col.childAlignment = TextAnchor.UpperCenter;
            col.childControlWidth = col.childControlHeight = true;
            col.childForceExpandWidth = col.childForceExpandHeight = false;

            var row = NewRect("Row", blockPanel);
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 12f;
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = h.childForceExpandHeight = false;
            Key(row, "E");
            var lbl = NewRect("Label", row);
            lbl.gameObject.AddComponent<LayoutElement>().preferredHeight = pillHeight * 0.8f;
            blockLabel = Text(lbl, blockText, Mathf.Round(pillHeight * 0.52f), textColor);

            var bar = NewRect("Bar", blockPanel);
            var le = bar.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = 360f;
            le.preferredHeight = le.minHeight = 18f;
            var bg = bar.gameObject.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.45f);
            bg.raycastTarget = false;
            barFill = NewRect("Fill", bar);
            barFill.anchorMin = Vector2.zero;
            barFill.anchorMax = new Vector2(1f, 1f);
            barFill.offsetMin = new Vector2(3f, 3f);
            barFill.offsetMax = new Vector2(-3f, -3f);
            barFillImg = barFill.gameObject.AddComponent<Image>();
            barFillImg.raycastTarget = false;
            // 비키기 안내 작은 줄
            var sub = NewRect("ReleaseHint", blockPanel);
            sub.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f;
            Text(sub, releaseHint, 22f, new Color32(255, 248, 230, 190));
            blockPanel.gameObject.SetActive(false);
        }

        void BuildGoPill()
        {
            goPill = Pill("GoPill", false);
            var row = goPill.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(24, 34, 0, 0);
            row.spacing = 12f;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            var ar = NewRect("Arrow", goPill);
            var le = ar.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = le.preferredHeight = 34f;
            var img = Img(ar, arrowSprite);
            img.color = goColor;
            ar.localRotation = Quaternion.Euler(0f, 0f, 180f); // 원본은 아래 화살표 → 위로
            var lbl = NewRect("Label", goPill);
            lbl.gameObject.AddComponent<LayoutElement>().preferredHeight = pillHeight;
            goLabel = Text(lbl, goText, Mathf.Round(pillHeight * 0.52f), goColor);
            goLabel.fontStyle = FontStyles.Bold;
            goPill.gameObject.SetActive(false);

            // 파트너 게이지 (작게, 알약 아래)
            partnerBar = NewRect("PartnerBar", (RectTransform)transform);
            partnerBar.anchorMin = partnerBar.anchorMax = new Vector2(0.5f, 0f);
            partnerBar.pivot = new Vector2(0.5f, 0f);
            partnerBar.anchoredPosition = new Vector2(0f, panelBottom - 26f);
            partnerBar.sizeDelta = new Vector2(240f, 14f);
            var pbg = partnerBar.gameObject.AddComponent<Image>();
            pbg.color = new Color(0f, 0f, 0f, 0.45f);
            pbg.raycastTarget = false;
            partnerFill = NewRect("Fill", partnerBar);
            partnerFill.anchorMin = Vector2.zero;
            partnerFill.anchorMax = Vector2.one;
            partnerFill.offsetMin = new Vector2(2f, 2f);
            partnerFill.offsetMax = new Vector2(-2f, -2f);
            partnerFillImg = partnerFill.gameObject.AddComponent<Image>();
            partnerFillImg.raycastTarget = false;
            partnerBar.gameObject.SetActive(false);
        }

        void BuildBracePill()
        {
            bracePill = Pill("BracePill", false);
            bracePill.anchoredPosition = new Vector2(0f, panelBottom + 130f);
            bracePill.sizeDelta = new Vector2(200f, 104f);
            var row = bracePill.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(26, 44, 0, 0);
            row.spacing = 18f;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            var kr = NewRect("KeyE", bracePill);
            var le = kr.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = le.preferredHeight = 76f;
            Img(kr, keySprite);
            var t = NewRect("Text", kr);
            Stretch(t);
            Text(t, "E", 46f, keyTextColor);
            var lbl = NewRect("Label", bracePill);
            lbl.gameObject.AddComponent<LayoutElement>().preferredHeight = 104f;
            Text(lbl, braceText, 64f, dangerColor).fontStyle = FontStyles.Bold;
            bracePill.gameObject.SetActive(false);
        }

        void BuildShove()
        {
            shovePill = Pill("ShovePill", false);
            shovePill.anchorMin = shovePill.anchorMax = new Vector2(0.5f, 0.5f);
            shovePill.pivot = new Vector2(0.5f, 0.5f);
            shovePill.anchoredPosition = new Vector2(0f, 150f);
            shovePill.sizeDelta = new Vector2(200f, 104f);
            var row = shovePill.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(26, 44, 0, 0);
            row.spacing = 18f;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            var kr = NewRect("KeyE", shovePill);
            var le = kr.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = le.preferredHeight = 76f;
            Img(kr, keySprite);
            var t = NewRect("Text", kr);
            Stretch(t);
            Text(t, "E", 46f, keyTextColor);
            var lbl = NewRect("Label", shovePill);
            lbl.gameObject.AddComponent<LayoutElement>().preferredHeight = 104f;
            Text(lbl, shoveText, 60f, goColor).fontStyle = FontStyles.Bold;
            shovePill.gameObject.SetActive(false);
        }

        void BuildMark()
        {
            mark = NewRect("Telegraph", (RectTransform)transform);
            mark.anchorMin = mark.anchorMax = Vector2.zero;
            mark.sizeDelta = new Vector2(markerSize, markerSize);
            var dot = NewRect("Dot", mark);
            Stretch(dot);
            Img(dot, dotSprite).color = new Color(1f, 0.55f, 0.2f, 0.95f);
            var ringRt = NewRect("Ring", mark);
            ringRt.anchorMin = Vector2.zero;
            ringRt.anchorMax = Vector2.one;
            ringRt.offsetMin = new Vector2(-10f, -10f);
            ringRt.offsetMax = new Vector2(10f, 10f);
            markRing = Img(ringRt, ringSprite);
            markRing.color = dangerColor;
            markRing.type = Image.Type.Filled;
            markRing.fillMethod = Image.FillMethod.Radial360;
            markRing.fillOrigin = (int)Image.Origin360.Top;
            markRing.fillClockwise = false;
            var ex = NewRect("Mark", mark);
            Stretch(ex);
            Text(ex, "!", 42f, textColor).fontStyle = FontStyles.Bold;
            markArrowAxis = NewRect("ArrowAxis", mark);
            markArrowAxis.sizeDelta = Vector2.zero;
            var arrow = NewRect("Arrow", markArrowAxis);
            arrow.sizeDelta = new Vector2(34f, 34f);
            arrow.anchoredPosition = new Vector2(0f, markerSize * 0.5f + 28f);
            arrow.localRotation = Quaternion.Euler(0f, 0f, 180f);
            Img(arrow, arrowSprite).color = new Color(1f, 0.55f, 0.2f, 0.95f);
            mark.gameObject.SetActive(false);
        }

        RectTransform Pill(string n, bool tall)
        {
            var rt = NewRect(n, (RectTransform)transform);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, panelBottom);
            rt.sizeDelta = new Vector2(200f, pillHeight);
            var pill = rt.gameObject.AddComponent<Image>();
            pill.sprite = pillSprite;
            pill.type = Image.Type.Sliced;
            pill.color = pillColor;
            pill.raycastTarget = false;
            if (pillSprite != null)
                pill.pixelsPerUnitMultiplier = Mathf.Max(0.01f, pillSprite.rect.height / (tall ? pillHeight * 0.5f : pillHeight));
            var fit = rt.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fit.verticalFit = tall ? ContentSizeFitter.FitMode.PreferredSize : ContentSizeFitter.FitMode.Unconstrained;
            return rt;
        }

        void Key(RectTransform parent, string letter)
        {
            float k = Mathf.Round(pillHeight * 0.76f);
            var rt = NewRect("Key" + letter, parent);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = le.preferredHeight = k;
            Img(rt, keySprite);
            var t = NewRect("Text", rt);
            Stretch(t);
            Text(t, letter, Mathf.Round(k * 0.6f), keyTextColor);
        }

        static RectTransform NewRect(string n, RectTransform parent)
        {
            var go = new GameObject(n, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        static Image Img(RectTransform rt, Sprite s)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = s;
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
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
