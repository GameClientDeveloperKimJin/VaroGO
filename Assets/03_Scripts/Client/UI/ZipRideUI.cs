using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// 줄 활강 2인 협동 주행 화면 (2026-12-02). 내가 타고 있고(LocalRiding) 출발~피격 단계(Sliding/Damaged)일 때만 뜬다.
    ///   · 흔들기 판 (두 사람 모두, 2026-12-04 규칙 변경, 조타수·W/S 판은 폐지): [A] 흔들림 게이지 [D] — 같은 방향 A/D 길게 눌러 밧줄 흔들기.
    ///     게이지 = Swing01 (피할 수 있는 선 눈금 DodgeThreshold, 딱따구리 방향 쪽 칸 강조), 글자는 키의 A·D뿐 (제목·두 사람 방향 줄은 KJ 지시로 없앰)
    ///   · 체력 하트 (피격 순간 흔들림 + 붉은 테두리 번쩍)
    ///   · 딱따구리 경고: 예고 = 숨은 자리 쪽 "!" (화면 밖이면 가장자리 + 화살표), 임박 = 월드 링. 머리에 붙으면 링 안에 남은 초(5→1). 안내 문장은 없음
    ///   · 피하거나 털어내면 글자 없이 PopShown만 알림 (연출이 판을 통 튕김)
    /// 그림은 임시: 하트는 코드로 만든 도형, 키·알약·링은 구출/상호작용 그림 재사용. 전용 그림이 오면 교체.
    /// PlayerController가 로컬 플레이어마다 하나 만든다 (PlayerTuning.zipRideUi). 연출(톡 튀는 모션)은 연출 세션 몫.
    /// </summary>
    public class ZipRideUI : MonoBehaviour
    {
        [SerializeField] TMP_FontAsset font;
        [SerializeField] Sprite pillSprite, keySprite, ringSprite, dotSprite, arrowSprite;

        [Header("기준 해상도 1920×1080")]
        [SerializeField] float pillHeight = 56f;
        [SerializeField] float panelBottom = 60f;
        [SerializeField] float bigKey = 84f;
        [SerializeField] float gaugeWidth = 340f, gaugeHeight = 30f;
        [SerializeField] float heartSize = 52f, heartGap = 8f, heartTop = 60f;
        [SerializeField] float markerSize = 88f;
        [Tooltip("딱따구리 표시 크기 배율 (두 사람 모두)")]
        [SerializeField] float hazardMarkScale = 1.4f;
        [Header("딱따구리가 머리에 붙은 뒤 남은 초 (3,2,1) — Play 중에도 바로 반영")]
        [Tooltip("숫자 글자 크기")]
        [SerializeField, Min(1f)] float peckCountFontSize = 20f;
        [Tooltip("숫자를 감싸는 원(패널) 지름 (px)")]
        [SerializeField, Min(1f)] float peckRingSize = 53f;
        [Tooltip("원(패널) 보이기")]
        [SerializeField] bool peckRingVisible = true;
        [Tooltip("표시 위치: 딱따구리 자리에서 아래로 (m). 새 발밑과 머리 사이")]
        [SerializeField] float peckCountDrop = 0.18f;
        [SerializeField] float edgeMargin = 90f;
        [Tooltip("머리에 붙은 뒤 남은 초 글자 크기 / 테두리색")]
        [SerializeField] float countSize = 34f; // 머리에 붙은 뒤 숫자는 Peck Count Font Size를 쓴다
        [SerializeField] Color countOutline = new Color32(70, 25, 15, 255);
        [Tooltip("누를 수 없는 A/D 키 색 (글자는 이 투명도)")]
        [SerializeField] Color lockedKeyColor = new Color(0.5f, 0.5f, 0.5f, 0.35f);
        [SerializeField] int sortingOrder = 53;

        [Header("색")]
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);
        [SerializeField] Color heartFull = new Color32(235, 72, 72, 255);
        [SerializeField] Color heartEmpty = new Color32(60, 40, 40, 170);
        [SerializeField] Color dangerColor = new Color32(255, 110, 90, 255);
        [SerializeField] Color goodColor = new Color32(150, 235, 130, 255);

        PlayerController owner;
        Canvas canvas;
        RectTransform swingPanel, heartRoot, gaugeMarker, zoneL, zoneR;
        Image zoneLImg, zoneRImg, markerImg;
        Image keyA, keyD, flash;
        readonly List<Image> hearts = new List<Image>();
        readonly List<HazardMark> hazards = new List<HazardMark>();
        readonly Dictionary<ZipRope, Action<int>[]> subs = new Dictionary<ZipRope, Action<int>[]>();
        static Sprite heartSprite;

        int lastHealth = -1;
        float shakeStart = -10f, flashStart = -10f;

        class HazardMark
        {
            public RectTransform world, warn, warnArrow;
            public Image ringBg, ringFill;
            public float maxT;
            public TMP_Text count;
            public int drawn;
            public ZipHazardPhase lastPhase;
        }


        public void Bind(PlayerController p) => owner = p;

        // 연출 세션용 읽기 전용 공개 값 (위치는 매 프레임 덮어씀 → 크기·알파만 건드릴 것)
        public RectTransform SwingPanel => swingPanel;       // A/D 키 + 흔들림 게이지 (두 사람 모두)
        public RectTransform HeartRoot => heartRoot;
        /// <summary>딱따구리를 피했거나 털어낸 순간 (흔들기 판 RectTransform). 글자 팝은 없음.</summary>
        public event Action<RectTransform> PopShown;

        void Awake() => Build();

        void OnDisable()
        {
            foreach (var kv in subs)
                if (kv.Key != null) { kv.Key.Repelled -= kv.Value[0]; kv.Key.Dodged -= kv.Value[1]; }
            subs.Clear();
        }

        void LateUpdate()
        {
            ZipRope z = null;
            foreach (var r in ZipRope.All)
            {
                if (r == null || !r.isActiveAndEnabled) continue;
                Subscribe(r);
                var ph = r.Phase;
                if (z == null && r.LocalRiding && (ph == ZipPhase.Sliding || ph == ZipPhase.Damaged)) z = r;
            }
            bool free = owner != null && owner.IsLocal && !PlayerInputReader.MenuOpen && !PlayerInputReader.PauseOpen;
            bool on = z != null && free;

            // 체력이 2 이상일 때만 하트 (기본 1 = 한 번 갉아먹히면 추락이라 하트가 의미 없음)
            heartRoot.gameObject.SetActive(on && z.MaxHealth >= 2);
            if (on) { UpdatePanels(z); UpdateHearts(z); }
            else
            {
                lastHealth = -1;
                swingPanel.gameObject.SetActive(false);
            }
            UpdateHazards(on ? z : null);
            UpdateFlash();
        }

        // ---------- 이벤트 (성공 알림) ----------

        void Subscribe(ZipRope r)
        {
            if (subs.ContainsKey(r)) return;
            Action<int> success = i => { if (r.LocalRiding) PopShown?.Invoke(swingPanel); };
            r.Repelled += success;
            r.Dodged += success;
            subs[r] = new[] { success, success };
        }

        // ---------- 배지 · 체력 ----------

        // 흔들기 판 (두 사람 모두, 가운데 아래)
        void UpdatePanels(ZipRope z)
        {
            var role = z.LocalRole;
            swingPanel.gameObject.SetActive(true);
            swingPanel.anchoredPosition = new Vector2(0f, panelBottom);

            // 딱따구리가 오는 동안 흔들 쪽 칸 강조 (붙은 뒤에는 두 사람 모두에게 털어낼 쪽). 안내 문장은 KJ 지시로 없앰 (2026-12-07)
            bool needL = false, needR = false;
            for (int i = 0; i < z.HazardCount; i++)
            {
                var ph = z.GetHazard(i, out _, out _);
                if (ph == ZipHazardPhase.Gnawing)
                {
                    int shake = z.ShakeSide(i); // 0 = 아무 쪽 (플레이어를 노리지 않는 설정)
                    if (shake <= 0) needL = true;
                    if (shake >= 0) needR = true;
                }
                else if (ph == ZipHazardPhase.Warning || ph == ZipHazardPhase.Active)
                {
                    // 파트너를 노리면 방향은 안 보여 준다 (Only Target Sees Direction) — 파트너 화살표를 보고 따라 누르기
                    var target = z.HazardTarget(i);
                    if (target != PlayerRole.None && target != role && z.OnlyTargetSeesDirection) continue;
                    int side = z.DodgeSide(i);
                    if (side <= 0) needL = true;
                    if (side >= 0) needR = true;
                }
            }

            // 게이지: 가운데 0, 양쪽 DodgeThreshold 바깥이 "피할 수 있는 칸"
            float thr = Mathf.Clamp(z.DodgeThreshold, 0.05f, 0.95f);
            float edgeL = (1f - thr) * 0.5f, edgeR = (1f + thr) * 0.5f;
            zoneL.anchorMax = new Vector2(edgeL, 1f);
            zoneR.anchorMin = new Vector2(edgeR, 0f);
            float sw = z.Swing01;
            float mx = Mathf.Clamp01(0.5f + sw * 0.5f);
            gaugeMarker.anchorMin = new Vector2(mx, 0f);
            gaugeMarker.anchorMax = new Vector2(mx, 1f);
            bool inL = sw <= -thr, inR = sw >= thr;
            float pulse = 0.35f + 0.2f * Mathf.Sin(Time.time * 10f);
            zoneLImg.color = needL ? (inL ? new Color(goodColor.r, goodColor.g, goodColor.b, 0.7f) : new Color(dangerColor.r, dangerColor.g, dangerColor.b, pulse + 0.1f)) : new Color(1f, 1f, 1f, 0.12f);
            zoneRImg.color = needR ? (inR ? new Color(goodColor.r, goodColor.g, goodColor.b, 0.7f) : new Color(dangerColor.r, dangerColor.g, dangerColor.b, pulse + 0.1f)) : new Color(1f, 1f, 1f, 0.12f);
            markerImg.color = (needL && inL) || (needR && inR) ? goodColor : Color.white;

            // A/D 키: 내가 누르는 쪽 강조
            int myLean = z.LeanOf(role);
            // 못 누르는 키는 흐리게: 내 역할에 없는 쪽(2인: 빨강 A, 파랑 D만) / 딱따구리가 나를 노리는 동안은 둘 다
            bool pecked = z.IsPecked(role);
            ShowKey(keyA, pecked || !z.AllowedKey(role, -1), myLean < 0);
            ShowKey(keyD, pecked || !z.AllowedKey(role, 1), myLean > 0);
        }

        void ShowKey(Image key, bool locked, bool active)
        {
            Strength(key, !locked && active);
            if (locked) key.color = lockedKeyColor;
            var label = key.GetComponentInChildren<TMP_Text>();
            if (label != null) label.alpha = locked ? lockedKeyColor.a : 1f; // 글자도 같이 흐리게
        }

        static void Strength(Image key, bool active)
        {
            key.rectTransform.localScale = Vector3.one * (active ? 1.22f : 1f);
            key.color = active ? Color.white : new Color(1f, 1f, 1f, 0.6f);
        }

        void UpdateHearts(ZipRope z)
        {
            int max = z.MaxHealth, hp = z.Health;
            while (hearts.Count < max) hearts.Add(NewHeart(hearts.Count));
            float total = max * heartSize + (max - 1) * heartGap;
            for (int i = 0; i < hearts.Count; i++)
            {
                bool used = i < max;
                if (hearts[i].gameObject.activeSelf != used) hearts[i].gameObject.SetActive(used);
                if (!used) continue;
                hearts[i].rectTransform.anchoredPosition = new Vector2(-total * 0.5f + heartSize * 0.5f + i * (heartSize + heartGap), 0f);
                hearts[i].color = i < hp ? heartFull : heartEmpty;
            }
            if (lastHealth >= 0 && hp < lastHealth) { shakeStart = Time.time; flashStart = Time.time; }
            lastHealth = hp;
            float age = Time.time - shakeStart;
            float shake = age < 0.4f ? Mathf.Sin(age * 70f) * 14f * (1f - age / 0.4f) : 0f;
            heartRoot.anchoredPosition = new Vector2(shake, -heartTop);
        }

        void UpdateFlash()
        {
            float age = Time.time - flashStart;
            float a = age < 0.5f ? 0.38f * (1f - age / 0.5f) : 0f;
            if (flash.color.a != a) flash.color = new Color(0.9f, 0.1f, 0.08f, a);
            if (flash.gameObject.activeSelf != (a > 0f)) flash.gameObject.SetActive(a > 0f);
        }

        // ---------- 딱따구리 ----------

        void UpdateHazards(ZipRope z)
        {
            var cam = Camera.main;
            int count = z != null && cam != null ? Mathf.Min(z.HazardCount, ZipHazard.Max) : 0;
            float s = Scale;
            float scale = hazardMarkScale;
            for (int i = 0; i < Mathf.Max(count, hazards.Count); i++)
            {
                if (i >= hazards.Count) hazards.Add(NewHazard());
                var h = hazards[i];
                var ph = ZipHazardPhase.None;
                Vector3 pos = default;
                float tti = 0f;
                if (i < count) ph = z.GetHazard(i, out pos, out tti);
                bool warn = ph == ZipHazardPhase.Warning, active = ph == ZipHazardPhase.Active, gnaw = ph == ZipHazardPhase.Gnawing;
                if (active)
                {
                    if (h.lastPhase != ZipHazardPhase.Active || tti > h.maxT) h.maxT = Mathf.Max(tti, 0.1f);
                }
                h.lastPhase = ph;

                bool worldOn = false;
                if (active || gnaw)
                {
                    // 머리에 붙은 뒤: 링·남은 초를 새 발밑과 머리 사이에 (새를 가리지 않게, 2026-12-11 KJ)
                    bool onHead = gnaw && z.HazardTarget(i) != PlayerRole.None;
                    if (onHead) pos = z.PerchPositionOf(i) + Vector3.down * peckCountDrop;
                    // 머리 위 카운트는 크기를 따로 (Inspector에서 조절), 그 밖엔 기본 표시
                    h.world.sizeDelta = Vector2.one * (onHead ? peckRingSize : markerSize);
                    h.count.fontSize = onHead ? peckCountFontSize : countSize;
                    h.ringBg.enabled = h.ringFill.enabled = !onHead || peckRingVisible;
                    var sp = cam.WorldToScreenPoint(pos);
                    if (sp.z > 0f)
                    {
                        worldOn = true;
                        var at = new Vector2(sp.x / s, sp.y / s);
                        h.world.localScale = Vector3.one * (gnaw && z.HazardTarget(i) != PlayerRole.None ? 1f : scale);
                        if (active)
                        {
                            // 날아오는 중: 내려앉기까지 줄어드는 링
                            h.world.anchoredPosition = at;
                            h.ringFill.fillAmount = Mathf.Clamp01(tti / h.maxT);
                            h.ringFill.color = dangerColor;
                        }
                        else
                        {
                            // 갉아먹는 중: 끊어짐 게이지가 차오를수록 빨강·떨림
                            float g = Mathf.Clamp01(z.GetGnaw01(i));
                            h.world.anchoredPosition = at + new Vector2(Mathf.Sin(Time.time * 60f) * 7f * g, Mathf.Cos(Time.time * 53f) * 4f * g);
                            h.ringFill.fillAmount = g;
                            h.ringFill.color = Color.Lerp(new Color32(255, 200, 70, 255), new Color32(235, 40, 40, 255), g);
                        }
                    }
                }
                h.world.gameObject.SetActive(worldOn);

                // 머리에 붙은 뒤 남은 초
                int count5 = worldOn && gnaw && z.HazardTarget(i) != PlayerRole.None ? Mathf.CeilToInt(tti) : 0;
                if (count5 != h.drawn)
                {
                    h.drawn = count5;
                    h.count.text = count5 > 0 ? count5.ToString() : string.Empty;
                }

                bool warnOn = false;
                if (warn)
                {
                    var sp = cam.WorldToScreenPoint(pos);
                    var center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
                    var p2 = new Vector2(sp.x, sp.y);
                    if (sp.z < 0f) p2 = center - (p2 - center); // 뒤에 있으면 반대편으로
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
                    warnOn = true;
                    h.warn.anchoredPosition = new Vector2(p2.x / s, p2.y / s);
                    h.warn.localScale = Vector3.one * scale;
                    h.warnArrow.gameObject.SetActive(!inside);
                    if (!inside) h.warnArrow.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f);
                }
                h.warn.gameObject.SetActive(warnOn);
            }
        }

        HazardMark NewHazard()
        {
            var h = new HazardMark();

            // 임박: 월드 링 (+ 머리에 붙으면 남은 초)
            h.world = NewRect("HazardActive", (RectTransform)transform);
            h.world.anchorMin = h.world.anchorMax = Vector2.zero;
            h.world.sizeDelta = new Vector2(markerSize, markerSize);
            var bg = NewRect("RingBg", h.world);
            Stretch(bg);
            h.ringBg = Img(bg, ringSprite);
            h.ringBg.color = new Color(dangerColor.r, dangerColor.g, dangerColor.b, 0.3f);
            var fill = NewRect("RingFill", h.world);
            Stretch(fill);
            h.ringFill = Img(fill, ringSprite);
            h.ringFill.color = dangerColor;
            h.ringFill.type = Image.Type.Filled;
            h.ringFill.fillMethod = Image.FillMethod.Radial360;
            h.ringFill.fillOrigin = (int)Image.Origin360.Top;
            h.ringFill.fillClockwise = false;
            var num = NewRect("Count", h.world);
            Stretch(num);
            h.count = Text(num, "", countSize, textColor);
            h.count.fontStyle = FontStyles.Bold;
            h.count.outlineColor = countOutline;
            h.count.outlineWidth = 0.25f;
            h.world.gameObject.SetActive(false);

            // 예고: "!" 동그라미 (+ 가장자리일 때 방향 화살표)
            h.warn = NewRect("HazardWarn", (RectTransform)transform);
            h.warn.anchorMin = h.warn.anchorMax = Vector2.zero;
            h.warn.sizeDelta = new Vector2(64f, 64f);
            var dot = NewRect("Dot", h.warn);
            Stretch(dot);
            var dimg = Img(dot, dotSprite);
            dimg.color = new Color(1f, 0.55f, 0.2f, 0.95f);
            var ex = NewRect("Mark", h.warn);
            Stretch(ex);
            Text(ex, "!", 40f, textColor).fontStyle = FontStyles.Bold;
            // 가장자리일 때 방향 화살표: 빈 회전 축을 돌리고, 그 안 바깥쪽에 화살표를 둔다
            h.warnArrow = NewRect("ArrowAxis", h.warn);
            h.warnArrow.sizeDelta = Vector2.zero;
            var arrow = NewRect("Arrow", h.warnArrow);
            arrow.sizeDelta = new Vector2(34f, 34f);
            arrow.anchoredPosition = new Vector2(0f, 52f);
            arrow.localRotation = Quaternion.Euler(0f, 0f, 180f); // 원본은 아래 화살표 → 바깥(위)을 가리키게
            Img(arrow, arrowSprite).color = new Color(1f, 0.55f, 0.2f, 0.95f);
            h.warn.gameObject.SetActive(false);
            return h;
        }

        // ---------- 만들기 ----------

        float Scale => canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;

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

            // 피격 붉은 테두리 번쩍 (임시: 화면 전체 옅은 붉은 판)
            var fl = NewRect("HitFlash", (RectTransform)transform);
            Stretch(fl);
            flash = fl.gameObject.AddComponent<Image>();
            flash.color = new Color(0.9f, 0.1f, 0.08f, 0f);
            flash.raycastTarget = false;
            fl.gameObject.SetActive(false);

            // 체력 하트
            heartRoot = NewRect("Hearts", (RectTransform)transform);
            heartRoot.anchorMin = heartRoot.anchorMax = new Vector2(0.5f, 1f);
            heartRoot.pivot = new Vector2(0.5f, 1f);
            heartRoot.anchoredPosition = new Vector2(0f, -heartTop);
            heartRoot.sizeDelta = Vector2.zero;
            heartRoot.gameObject.SetActive(false);

            BuildBadge();
        }

        Image NewHeart(int i)
        {
            if (heartSprite == null) heartSprite = MakeHeart();
            var rt = NewRect("Heart" + i, heartRoot);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(heartSize, heartSize);
            return Img(rt, heartSprite);
        }

        // 흔들기 판: 큰 A·D + 흔들림 게이지 (조타수 판은 2026-12-04 조타수 폐지로 삭제)
        void BuildBadge()
        {
            // 흔들기 판 (두 사람 모두): [A] 게이지 [D]
            swingPanel = Panel("SwingPanel", out var swingBody);
            var swingRow = Row("Gauge", swingBody);
            keyA = BigKey(swingRow, "A", 0f);
            var gauge = NewRect("SwingGauge", swingRow);
            var gle = gauge.gameObject.AddComponent<LayoutElement>();
            gle.preferredWidth = gaugeWidth;
            gle.preferredHeight = gaugeHeight;
            var gbg = gauge.gameObject.AddComponent<Image>();
            gbg.color = new Color(0f, 0f, 0f, 0.5f);
            gbg.raycastTarget = false;
            zoneL = NewRect("ZoneL", gauge);
            zoneL.anchorMin = Vector2.zero; zoneL.anchorMax = new Vector2(0.2f, 1f);
            zoneL.offsetMin = new Vector2(3f, 3f); zoneL.offsetMax = new Vector2(0f, -3f);
            zoneLImg = zoneL.gameObject.AddComponent<Image>();
            zoneLImg.raycastTarget = false;
            zoneR = NewRect("ZoneR", gauge);
            zoneR.anchorMin = new Vector2(0.8f, 0f); zoneR.anchorMax = Vector2.one;
            zoneR.offsetMin = new Vector2(0f, 3f); zoneR.offsetMax = new Vector2(-3f, -3f);
            zoneRImg = zoneR.gameObject.AddComponent<Image>();
            zoneRImg.raycastTarget = false;
            var center = NewRect("Center", gauge);
            center.anchorMin = new Vector2(0.5f, 0f); center.anchorMax = new Vector2(0.5f, 1f);
            center.sizeDelta = new Vector2(3f, -6f);
            var cimg = center.gameObject.AddComponent<Image>();
            cimg.color = new Color(1f, 1f, 1f, 0.35f);
            cimg.raycastTarget = false;
            gaugeMarker = NewRect("Marker", gauge);
            gaugeMarker.anchorMin = new Vector2(0.5f, 0f); gaugeMarker.anchorMax = new Vector2(0.5f, 1f);
            gaugeMarker.sizeDelta = new Vector2(14f, 8f);
            markerImg = gaugeMarker.gameObject.AddComponent<Image>();
            markerImg.raycastTarget = false;
            keyD = BigKey(swingRow, "D", 0f);
        }

        // 알약 바탕 판: 내용을 세로로. 크기는 내용에 맞춰 자동
        RectTransform Panel(string n, out RectTransform body)
        {
            var rt = NewRect(n, (RectTransform)transform);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, panelBottom);
            rt.sizeDelta = new Vector2(200f, 100f);
            var pill = rt.gameObject.AddComponent<Image>();
            pill.sprite = pillSprite;
            pill.type = Image.Type.Sliced;
            pill.color = pillColor;
            pill.raycastTarget = false;
            // 판이 알약보다 높아서 모서리를 작게 (배율 2배)
            if (pillSprite != null) pill.pixelsPerUnitMultiplier = Mathf.Max(0.01f, pillSprite.rect.height / (pillHeight * 0.5f));
            var col = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            col.padding = new RectOffset(40, 40, 22, 22);
            col.spacing = 10f;
            col.childAlignment = TextAnchor.UpperCenter;
            col.childControlWidth = col.childControlHeight = true;
            col.childForceExpandWidth = col.childForceExpandHeight = false;
            var fit = rt.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            body = rt;
            rt.gameObject.SetActive(false);
            return rt;
        }

        RectTransform Row(string n, RectTransform parent)
        {
            var rt = NewRect(n, parent);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 12f;
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = h.childForceExpandHeight = false;
            return rt;
        }

        static void Spacer(RectTransform parent, float w)
        {
            var rt = NewRect("Spacer", parent);
            rt.gameObject.AddComponent<LayoutElement>().preferredWidth = w;
        }

        Image BigKey(RectTransform parent, string letter, float width)
        {
            var rt = NewRect("Key" + letter, parent);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = width > 0f ? width : bigKey;
            le.preferredHeight = bigKey;
            var img = Img(rt, keySprite);
            img.preserveAspect = false;
            var t = NewRect("Text", rt);
            Stretch(t);
            Text(t, letter, Mathf.Round(bigKey * (letter.Length > 1 ? 0.38f : 0.6f)), keyTextColor);
            return img;
        }

        TMP_Text BigLabel(RectTransform parent, string text)
        {
            var rt = NewRect("Label", parent);
            rt.gameObject.AddComponent<LayoutElement>().preferredHeight = bigKey;
            return Text(rt, text, 38f, textColor);
        }

        // 하트 도형 (임시 그림) — 3×3 슈퍼샘플로 가장자리를 부드럽게
        static Sprite MakeHeart()
        {
            const int N = 96;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int hit = 0;
                    for (int sy = 0; sy < 3; sy++)
                        for (int sx = 0; sx < 3; sx++)
                        {
                            float fx = ((x + (sx + 0.5f) / 3f) / N * 2f - 1f) * 1.25f;
                            float fy = ((y + (sy + 0.5f) / 3f) / N * 2f - 1f) * 1.25f + 0.1f;
                            float a = fx * fx + fy * fy - 1f;
                            if (a * a * a - fx * fx * fy * fy * fy <= 0f) hit++;
                        }
                    px[y * N + x] = new Color32(255, 255, 255, (byte)(hit * 255 / 9));
                }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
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
