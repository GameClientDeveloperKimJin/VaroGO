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
    ///   · 역할 배지 + 조작 안내: 조타수 [W] 부스트 [S] 브레이크 (지금 Throttle 키 강조) / 방어수 [E][Space] 쳐내기 (쿨타임 어둡게 차오름)
    ///   · 체력 하트 (피격 순간 흔들림 + 붉은 테두리 번쩍)
    ///   · 딱따구리 경고: 예고 = 숨은 자리 쪽 "!" (화면 밖이면 가장자리 + 화살표), 임박 = 월드 링 (숫자 없음) (방어수는 더 크게)
    ///   · "격퇴!" 팝 ("쾅!"·"추락!" 문구는 KJ 지시로 없앰)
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
        [Tooltip("조타수·방어수를 한 화면에 같이 보일 때(오프라인 혼자) 두 판의 가운데 간격 절반")]
        [SerializeField] float panelSplit = 300f;
        [SerializeField] float bigKey = 84f;
        [SerializeField] float heartSize = 52f, heartGap = 8f, heartTop = 60f;
        [SerializeField] float markerSize = 88f;
        [Tooltip("방어수에게는 딱따구리 표시를 이 배율로 아주 크게")]
        [SerializeField] float defenderMarkScale = 1.7f;
        [Tooltip("조타수만일 때는 딱따구리 표시를 작게")]
        [SerializeField] float driverMarkScale = 0.65f;
        [SerializeField] string driverWarnText = "딱따구리 출현! 방어수에게 알려요";
        [SerializeField] string driverGnawText = "밧줄이 갉아먹히는 중!";
        [SerializeField] float edgeMargin = 90f;
        [SerializeField] int sortingOrder = 53;

        [Header("색")]
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);
        [SerializeField] Color roleColor = new Color32(255, 214, 120, 255);
        [SerializeField] Color heartFull = new Color32(235, 72, 72, 255);
        [SerializeField] Color heartEmpty = new Color32(60, 40, 40, 170);
        [SerializeField] Color dangerColor = new Color32(255, 110, 90, 255);

        PlayerController owner;
        Canvas canvas;
        RectTransform driverPanel, defenderPanel, heartRoot, speedFill;
        TMP_Text driverHint;
        Image speedFillImg;
        Image keyW, keyS, keyE, cooldownOverlay, flash;
        readonly List<Image> hearts = new List<Image>();
        readonly List<HazardMark> hazards = new List<HazardMark>();
        readonly List<Pop> pops = new List<Pop>();
        readonly Dictionary<ZipRope, Action<int>[]> subs = new Dictionary<ZipRope, Action<int>[]>();
        static Sprite heartSprite;

        int lastHealth = -1;
        float shakeStart = -10f, flashStart = -10f;

        class HazardMark
        {
            public RectTransform world, warn, warnArrow;
            public Image ringBg, ringFill;
            public float maxT;
            public ZipHazardPhase lastPhase;
        }

        class Pop { public RectTransform rt; public TMP_Text text; public Vector3 world; public float start = -10f; }

        public void Bind(PlayerController p) => owner = p;

        // 연출 세션용 읽기 전용 공개 값 (위치는 매 프레임 덮어씀 → 크기·알파만 건드릴 것)
        public RectTransform DriverPanel => driverPanel;     // W/S 키 + 속도 바
        public RectTransform DefenderPanel => defenderPanel; // E/Space + 쿨다운
        public RectTransform HeartRoot => heartRoot;
        /// <summary>"격퇴!" 팝이 뜬 순간 (팝 RectTransform). 팝 자체 크기·알파 모션은 이 파일이 이미 매 프레임 쓴다.</summary>
        public event Action<RectTransform> PopShown;

        void Awake() => Build();

        void OnDisable()
        {
            foreach (var kv in subs)
                if (kv.Key != null) { kv.Key.Repelled -= kv.Value[0]; }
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
                driverPanel.gameObject.SetActive(false);
                defenderPanel.gameObject.SetActive(false);
                driverHint.gameObject.SetActive(false);
            }
            UpdateHazards(on ? z : null);
            UpdateFlash();
            UpdatePops(free);
        }

        // ---------- 이벤트 (팝) ----------

        void Subscribe(ZipRope r)
        {
            if (subs.ContainsKey(r)) return;
            Action<int> rep = i => PopAtHazard(r, i, "격퇴!", new Color32(150, 235, 130, 255));
            r.Repelled += rep;
            subs[r] = new[] { rep };
        }

        void PopAtHazard(ZipRope r, int i, string text, Color c)
        {
            if (!r.LocalRiding) return;
            r.GetHazard(i, out var pos, out _);
            var p = GetPop();
            p.world = pos;
            p.start = Time.time;
            p.text.text = text;
            p.text.color = c;
            p.rt.gameObject.SetActive(true);
            PopShown?.Invoke(p.rt);
        }

        Pop GetPop()
        {
            foreach (var p in pops) if (Time.time - p.start > 1f) return p;
            var rt = NewRect("Pop", (RectTransform)transform);
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.sizeDelta = new Vector2(300f, 90f);
            var np = new Pop { rt = rt, text = Text(rt, "", 64f, textColor) };
            np.text.fontStyle = FontStyles.Bold;
            rt.gameObject.SetActive(false);
            pops.Add(np);
            return np;
        }

        void UpdatePops(bool free)
        {
            var cam = Camera.main;
            float s = Scale;
            foreach (var p in pops)
            {
                float age = Time.time - p.start;
                if (age > 1f || !free || cam == null) { if (p.rt.gameObject.activeSelf) p.rt.gameObject.SetActive(false); continue; }
                var sp = cam.WorldToScreenPoint(p.world);
                if (sp.z <= 0f) { p.rt.gameObject.SetActive(false); continue; }
                p.rt.anchoredPosition = new Vector2(sp.x / s, sp.y / s + 40f + age * 70f);
                float pop = age < 0.12f ? Mathf.Lerp(0.5f, 1.25f, age / 0.12f) : Mathf.Lerp(1.25f, 1f, Mathf.Clamp01((age - 0.12f) / 0.15f));
                p.rt.localScale = Vector3.one * pop;
                var c = p.text.color;
                c.a = age < 0.6f ? 1f : Mathf.Clamp01(1f - (age - 0.6f) / 0.4f);
                p.text.color = c;
            }
        }

        // ---------- 배지 · 체력 ----------

        // 조타수 판 / 방어수 판을 역할에 맞는 것만 보인다. 오프라인 혼자(둘 다)면 좌우로 나란히
        void UpdatePanels(ZipRope z)
        {
            var role = z.LocalRole;
            bool drv = z.IsDriver(role), def = z.IsDefender(role);
            driverPanel.gameObject.SetActive(drv);
            defenderPanel.gameObject.SetActive(def);
            driverPanel.anchoredPosition = new Vector2(def ? -panelSplit : 0f, panelBottom);
            defenderPanel.anchoredPosition = new Vector2(drv ? panelSplit : 0f, panelBottom);
            if (drv)
            {
                int t = z.Throttle;
                Strength(keyW, t > 0);
                Strength(keyS, t < 0);
                float sp = z.Speed01;
                speedFill.anchorMax = new Vector2(Mathf.Clamp01(sp), 1f);
                speedFillImg.color = Color.Lerp(new Color32(255, 240, 200, 255), new Color32(255, 140, 50, 255), sp);
            }
            if (def) cooldownOverlay.fillAmount = z.RepelCooldown01;

            // 조타수만일 때: 딱따구리 안내 한 줄 (출현 = 방어수에게 알리기, 갉아먹는 중 = 작게)
            bool hint = false, gnawing = false;
            if (drv && !def)
                for (int i = 0; i < z.HazardCount; i++)
                {
                    var ph = z.GetHazard(i, out _, out _);
                    if (ph == ZipHazardPhase.Gnawing) { hint = true; gnawing = true; break; }
                    if (ph == ZipHazardPhase.Warning || ph == ZipHazardPhase.Active) hint = true;
                }
            if (hint)
            {
                string t = gnawing ? driverGnawText : driverWarnText;
                if (driverHint.text != t) driverHint.text = t;
                driverHint.fontSize = gnawing ? 30f : 38f;
            }
            driverHint.gameObject.SetActive(hint);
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
            bool defender = z != null && z.IsDefender(z.LocalRole);
            // 방어수는 아주 크게, 조타수만이면 작게
            float scale = defender ? defenderMarkScale : driverMarkScale;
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
                    var sp = cam.WorldToScreenPoint(pos);
                    if (sp.z > 0f)
                    {
                        worldOn = true;
                        var at = new Vector2(sp.x / s, sp.y / s);
                        h.world.localScale = Vector3.one * scale;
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

            // 임박: 월드 링 (숫자 없음)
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

        // 조타수 판: 역할 이름 + 큰 W 부스트·S 브레이크 + 속도 게이지. 방어수 판: 역할 이름 + 큰 E·Space 쳐내기(쿨타임)
        // 그림이 아직 없어 역할 아이콘(핸들·방패)은 비워 둠 — 오면 RoleName 옆에 붙인다
        void BuildBadge()
        {
            // 조타수
            driverPanel = Panel("DriverPanel", "조타수", out var driverBody);
            var driverKeys = Row("Keys", driverBody);
            keyW = BigKey(driverKeys, "W", 0f);
            BigLabel(driverKeys, "부스트");
            Spacer(driverKeys, 20f);
            keyS = BigKey(driverKeys, "S", 0f);
            BigLabel(driverKeys, "브레이크");
            // 속도 게이지 (왼쪽부터 차오름, 빠를수록 주황)
            var bar = NewRect("SpeedBar", driverBody);
            var barLe = bar.gameObject.AddComponent<LayoutElement>();
            barLe.preferredWidth = 400f;
            barLe.preferredHeight = 20f;
            barLe.minHeight = 20f;
            var barBg = bar.gameObject.AddComponent<Image>();
            barBg.color = new Color(0f, 0f, 0f, 0.45f);
            barBg.raycastTarget = false;
            speedFill = NewRect("Fill", bar);
            speedFill.anchorMin = Vector2.zero;
            speedFill.anchorMax = new Vector2(0f, 1f);
            speedFill.offsetMin = new Vector2(3f, 3f);
            speedFill.offsetMax = new Vector2(-3f, -3f);
            speedFillImg = speedFill.gameObject.AddComponent<Image>();
            speedFillImg.raycastTarget = false;

            // 방어수
            defenderPanel = Panel("DefenderPanel", "방어수", out var defBody);
            var defKeys = Row("Keys", defBody);
            keyE = BigKey(defKeys, "E", 0f);
            BigKey(defKeys, "Space", bigKey * 1.9f);
            BigLabel(defKeys, "쳐내기");
            // 쿨타임: E 키 위에 어두운 부채꼴이 차 있다가 줄어든다
            var cd = NewRect("Cooldown", keyE.rectTransform);
            Stretch(cd);
            cooldownOverlay = cd.gameObject.AddComponent<Image>();
            cooldownOverlay.sprite = keySprite;
            cooldownOverlay.color = new Color(0f, 0f, 0f, 0.6f);
            cooldownOverlay.type = Image.Type.Filled;
            cooldownOverlay.fillMethod = Image.FillMethod.Radial360;
            cooldownOverlay.fillOrigin = (int)Image.Origin360.Top;
            cooldownOverlay.fillAmount = 0f;
            cooldownOverlay.raycastTarget = false;

            // 조타수 안내 한 줄 (딱따구리가 올 때)
            var hint = NewRect("DriverHint", (RectTransform)transform);
            hint.anchorMin = hint.anchorMax = new Vector2(0.5f, 0f);
            hint.pivot = new Vector2(0.5f, 0f);
            hint.anchoredPosition = new Vector2(0f, panelBottom + 250f);
            hint.sizeDelta = new Vector2(900f, 60f);
            driverHint = Text(hint, driverWarnText, 38f, dangerColor);
            driverHint.fontStyle = FontStyles.Bold;
            hint.gameObject.SetActive(false);
        }

        // 알약 바탕 판: 위에 역할 이름, 아래에 내용(세로). 크기는 내용에 맞춰 자동
        RectTransform Panel(string n, string role, out RectTransform body)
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
            col.padding = new RectOffset(40, 40, 18, 22);
            col.spacing = 10f;
            col.childAlignment = TextAnchor.UpperCenter;
            col.childControlWidth = col.childControlHeight = true;
            col.childForceExpandWidth = col.childForceExpandHeight = false;
            var fit = rt.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var name = NewRect("RoleName", rt);
            name.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;
            var t = Text(name, role, 36f, roleColor);
            t.fontStyle = FontStyles.Bold;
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
