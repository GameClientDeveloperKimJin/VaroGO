using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client
{
    /// <summary>
    /// 가시 넝쿨에 묶였을 때 안내 (2026-11-30, 예전 "묶였어요! ... (0/10)" 대체). 구출 안내(UI_RescuePrompt)와 같은 알약.
    ///   묶인 사람 화면:    [가시] 동료를 기다려요   (기절이면 아이콘 [별], 연타 점 없음)
    ///   구하러 온 사람 화면: [가시] 가시 풀기 [A] ⇄ [D]   (묶인 동료 가까이 갔을 때, 풀리면 숨김)
    /// 숫자(0/10)는 보여주지 않는다. PlayerController가 로컬 플레이어마다 하나 만든다 (PlayerTuning.thornPromptUi).
    /// </summary>
    public class ThornRescuePromptUI : MonoBehaviour
    {
        [SerializeField] TMP_FontAsset font;
        [SerializeField] Sprite pillSprite;
        [SerializeField] Sprite iconSprite;
        [Tooltip("기절(불화살·롤러)했을 때 아이콘. 비우면 가시 아이콘")]
        [SerializeField] Sprite stunIconSprite;
        [SerializeField] Sprite keySprite;
        [SerializeField] string boundLabel = "동료를 기다려요";
        [SerializeField] string rescuerLabel = "가시 풀기";
        [Tooltip("A와 D 사이 기호. 글꼴에 없으면 ↔ 로 바꾼다")]
        [SerializeField] string swapSymbol = "⇄";

        [Header("크기 (기준 해상도 1920×1080)")]
        [SerializeField] float height = 56f;
        [SerializeField] float iconSize = 50f;
        [Tooltip("화면 아래에서 판 가운데까지 (px)")]
        [SerializeField] float bottomOffset = 300f;
        [SerializeField] float padLeft = 8f, padRight = 34f, spacing = 12f;
        [SerializeField] int sortingOrder = 55;

        [Header("연타 표시 (2026-12-04): 필요한 횟수만큼 점, 누를 때마다 채워지고 키가 튄다")]
        [SerializeField] float pipSize = 20f, pipGap = 9f;
        [Tooltip("알약 아래쪽 간격 (px)")]
        [SerializeField] float pipBelow = 30f;
        [SerializeField] float pressPulse = 0.35f, pressPulseTime = 0.16f;
        [SerializeField] float pillPunch = 0.07f;
        [Tooltip("묶인 사람 화면에서 동료가 한 번 풀 때마다 알약이 좌우로 흔들리는 크기 (px)")]
        [SerializeField] float boundShake = 7f;
        [SerializeField] int maxPips = 20;

        [Header("색")]
        [SerializeField] Color pillColor = new Color32(20, 14, 8, 150);
        [SerializeField] Color keyTextColor = new Color32(95, 55, 25, 255);
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);
        [SerializeField] Color pipOn = new Color32(255, 205, 90, 255);
        [SerializeField] Color pipOff = new Color32(20, 14, 8, 170);
        [SerializeField] Color keyHit = new Color32(255, 236, 150, 255);

        PlayerController owner;
        RectTransform root, pipRoot;
        TMP_Text label;
        Image iconImg;
        bool stunShown; // 기절 안내 중 (풀린 뒤 남겨 두는 동안에도 유지)
        GameObject[] rescuerParts;
        Image keyAImg, keyDImg;
        readonly System.Collections.Generic.List<Image> pips = new System.Collections.Generic.List<Image>();
        static Sprite dotSprite;
        int shownMode = -1;
        int lastSerial, lastCount;
        float pressAt = -10f;
        int pressSide;      // -1 A, +1 D, 0 = 묶인 쪽(흔들림)
        int popIndex = -1;

        public void Bind(PlayerController p) => owner = p;

        void Awake()
        {
            Build();
            root.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            int mode = owner != null ? owner.ThornPromptMode : 0;
            if (mode != 0 && mode != shownMode)
            {
                shownMode = mode;
                label.text = mode == 1 ? boundLabel : rescuerLabel;
                foreach (var g in rescuerParts) g.SetActive(mode == 2);
                lastSerial = owner.RescuePressSerial;
                lastCount = owner.RescueProgressCount;
                pressAt = -10f;
            }
            if (mode != 0)
            {
                stunShown = mode == 1 && owner.IsStunned;
                var icon = stunShown && stunIconSprite != null ? stunIconSprite : iconSprite;
                if (iconImg.sprite != icon) iconImg.sprite = icon;
            }
            // 풀리는 순간: 점이 전부 찬 모습을 lingerTime 동안 남겨 마지막 팝이 보이게 한다
            if (mode == 0 && shownMode > 0 && lingerUntil < 0f)
            {
                lingerUntil = Time.unscaledTime + lingerTime;
                lingering = true;
                pressAt = Time.unscaledTime;
                pressSide = 0;
                popIndex = Mathf.Clamp(owner != null ? owner.RescuePressesNeeded : 10, 1, maxPips) - 1;
            }
            if (lingering)
            {
                if (Time.unscaledTime < lingerUntil) mode = shownMode;
                else { lingering = false; lingerUntil = -1f; shownMode = -1; }
            }
            else if (mode != 0) lingerUntil = -1f;
            bool on = mode != 0;
            if (root.gameObject.activeSelf != on) root.gameObject.SetActive(on);
            pipRoot.gameObject.SetActive(on && !stunShown && !(owner != null && owner.SpectatorViewed)); // 기절은 연타가 아니라 파트너가 E로 깨운다 → 점 숨김
            if (on) UpdateMash(mode);
        }

        [Tooltip("풀린 뒤 알약·점을 남겨 두는 시간(초)")]
        [SerializeField] float lingerTime = 0.4f;
        bool lingering;
        float lingerUntil = -1f;

        void UpdateMash(int mode)
        {
            int needed = owner.RescuePressesNeeded;
            int n = Mathf.Clamp(needed, 1, maxPips);
            EnsurePips(n);
            int count = lingering ? needed : Mathf.Clamp(owner.RescueProgressCount, 0, needed);
            int filled = Mathf.Clamp(Mathf.FloorToInt((float)count / needed * n + 0.0001f), 0, n);
            for (int i = 0; i < n; i++) pips[i].color = i < filled ? pipOn : pipOff;

            // 누른 순간 (연출 세션 2026-12-04: DOTween 펀치로 교체 — 매 프레임 크기를 쓰지 않는다)
            bool pressed = false;
            if (mode == 2)
            {
                int serial = owner.RescuePressSerial;
                if (serial != lastSerial)
                {
                    lastSerial = serial;
                    pressAt = Time.unscaledTime;
                    pressSide = owner.RescueLastSign;
                    popIndex = filled - 1;
                    pressed = true;
                }
            }
            else if (count > lastCount)
            {
                pressAt = Time.unscaledTime;
                pressSide = 0;
                popIndex = filled - 1;
                pressed = true;
            }
            lastCount = count;
            if (count < needed) mashDone = false;

            // 마지막 점은 누름이 없어도(풀림 뒤 linger 시작) 한 번 터뜨린다
            bool finish = count >= needed && !mashDone;
            if (pressed) PressMotion(count, needed, n);
            if (finish) FinishMotion(n);
        }

        void PressMotion(int count, int needed, int n)
        {
            float progress = (float)count / Mathf.Max(1, needed);

            // 눌린 키: 톡 튀고 노랗게 번쩍
            if (pressSide != 0)
            {
                var key = pressSide < 0 ? keyAImg : keyDImg;
                var kt = key.rectTransform;
                kt.DOKill(true);
                kt.localScale = Vector3.one;
                kt.DOPunchScale(Vector3.one * pressPulse, pressPulseTime + 0.06f, 6, 0.5f).SetUpdate(true).SetLink(kt.gameObject);
                key.DOKill(true);
                key.color = keyHit;
                key.DOColor(Color.white, pressPulseTime + 0.05f).SetUpdate(true).SetLink(key.gameObject);
            }

            // 알약: 구하는 쪽은 펀치, 묶인 쪽은 좌우로 덜컥
            root.DOKill(true);
            root.localScale = Vector3.one;
            root.anchoredPosition = new Vector2(0f, bottomOffset);
            if (pressSide != 0)
                root.DOPunchScale(Vector3.one * pillPunch, 0.18f, 5, 0.6f).SetUpdate(true).SetLink(root.gameObject);
            else
                root.DOShakeAnchorPos(0.22f, new Vector2(boundShake, 0f), 22, 0f, false, true).SetUpdate(true).SetLink(root.gameObject)
                    .OnKill(() => { if (root != null) root.anchoredPosition = new Vector2(0f, bottomOffset); });

            // 새로 채워진 점: 크게 톡
            if (popIndex >= 0 && popIndex < n)
            {
                var pt = pips[popIndex].rectTransform;
                pt.DOKill(true);
                pt.localScale = Vector3.one;
                pt.DOPunchScale(Vector3.one * 0.8f, 0.28f, 6, 0.5f).SetUpdate(true).SetLink(pt.gameObject);
            }

            // 소리: 채울수록 음이 올라감. 구하는 쪽만 패드 미세 진동
            GameAudio.Play2D("sfx_s1_thorn_struggle", pressSide != 0 ? 0.7f : 0.4f, 1f + 0.2f * progress, TempSfx.Click);
            if (pressSide != 0) Rumble(0.12f, 0.22f, 0.06f);
        }

        // 마지막 점: 점 전체가 차례로 튀고 알약 크게 팝
        void FinishMotion(int n)
        {
            {
                mashDone = true;
                for (int i = 0; i < n; i++)
                {
                    var pt = pips[i].rectTransform;
                    pt.DOKill(true);
                    pt.localScale = Vector3.one;
                    pt.DOPunchScale(Vector3.one * 0.6f, 0.35f, 5, 0.5f).SetDelay(i * 0.025f).SetUpdate(true).SetLink(pt.gameObject);
                }
                root.DOKill(true);
                root.localScale = Vector3.one;
                root.DOPunchScale(Vector3.one * 0.2f, 0.35f, 6, 0.5f).SetUpdate(true).SetLink(root.gameObject);
                MashSfx(TempSfx.Chime, 0.6f, 1f);
                if (shownMode == 2) Rumble(0.35f, 0.5f, 0.15f);
            }
        }

        // 연타 효과음 (2D, 로컬)
        AudioSource mashAudio;
        bool mashDone;

        void MashSfx(AudioClip clip, float volume, float pitch)
        {
            if (clip == null) return;
            if (mashAudio == null)
            {
                mashAudio = gameObject.AddComponent<AudioSource>();
                mashAudio.playOnAwake = false;
                mashAudio.spatialBlend = 0f;
            }
            mashAudio.pitch = pitch;
            mashAudio.PlayOneShot(clip, volume);
        }

        // 패드가 있으면 아주 짧게 진동 (각 PC 로컬)
        static void Rumble(float low, float high, float time)
        {
            var pad = UnityEngine.InputSystem.Gamepad.current;
            if (pad == null) return;
            pad.SetMotorSpeeds(low, high);
            DOVirtual.DelayedCall(time, () => { if (pad != null) pad.SetMotorSpeeds(0f, 0f); }, true);
        }

        void EnsurePips(int n)
        {
            while (pips.Count < n)
            {
                var rt = NewRect("Pip" + pips.Count, pipRoot);
                rt.sizeDelta = new Vector2(pipSize, pipSize);
                var img = rt.gameObject.AddComponent<Image>();
                img.sprite = DotSprite();
                img.raycastTarget = false;
                pips.Add(img);
            }
            for (int i = 0; i < pips.Count; i++)
            {
                bool use = i < n;
                if (pips[i].gameObject.activeSelf != use) pips[i].gameObject.SetActive(use);
                if (use)
                    pips[i].rectTransform.anchoredPosition = new Vector2((i - (n - 1) * 0.5f) * (pipSize + pipGap), 0f);
            }
        }

        static Sprite DotSprite()
        {
            if (dotSprite != null) return dotSprite;
            const int size = 48;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "PipDot", filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
            var px = new Color32[size * size];
            float c = (size - 1) * 0.5f, r = size * 0.5f - 1f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    float a = Mathf.Clamp01(r - d + 0.5f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            tex.SetPixels32(px);
            tex.Apply();
            dotSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            dotSprite.hideFlags = HideFlags.DontSave;
            return dotSprite;
        }

        void Build()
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

            root = NewRect("Pill", (RectTransform)transform);
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0f);
            root.pivot = new Vector2(0.5f, 0.5f);
            root.anchoredPosition = new Vector2(0f, bottomOffset);
            root.sizeDelta = new Vector2(200f, height);
            var pill = root.gameObject.AddComponent<Image>();
            pill.sprite = pillSprite;
            pill.type = Image.Type.Sliced;
            pill.color = pillColor;
            pill.raycastTarget = false;
            if (pillSprite != null) pill.pixelsPerUnitMultiplier = Mathf.Max(0.01f, pillSprite.rect.height / height);
            var row = root.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(Mathf.RoundToInt(padLeft), Mathf.RoundToInt(padRight), 0, 0);
            row.spacing = spacing;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            root.gameObject.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

            var icon = NewRect("ThornIcon", root);
            Size(icon, iconSize, iconSize);
            Img(icon, iconSprite);
            iconImg = icon.GetComponent<Image>();

            var labelRt = NewRect("Label", root);
            label = Text(labelRt, boundLabel, Mathf.Round(height * 0.52f), textColor);
            labelRt.gameObject.AddComponent<LayoutElement>().preferredHeight = height;

            float keySize = Mathf.Round(height * 0.76f);
            var keyA = Key("KeyA", "A", keySize);
            var swap = NewRect("Swap", root);
            string sym = swapSymbol;
            if (font != null && !string.IsNullOrEmpty(sym) && !font.HasCharacter(sym[0], true, true)) sym = "↔";
            Text(swap, sym, Mathf.Round(height * 0.4f), textColor);
            swap.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
            var keyD = Key("KeyD", "D", keySize);
            rescuerParts = new[] { keyA.gameObject, swap.gameObject, keyD.gameObject };
            keyAImg = keyA.GetComponent<Image>();
            keyDImg = keyD.GetComponent<Image>();

            // 연타 진행 점: 알약 아래 가운데 (알약과 따로 둔다 — 알약은 레이아웃이 가로로 늘어남)
            pipRoot = NewRect("Pips", (RectTransform)transform);
            pipRoot.anchorMin = pipRoot.anchorMax = new Vector2(0.5f, 0f);
            pipRoot.pivot = new Vector2(0.5f, 0.5f);
            pipRoot.anchoredPosition = new Vector2(0f, bottomOffset - height * 0.5f - pipBelow);
            pipRoot.sizeDelta = Vector2.zero;
            pipRoot.gameObject.SetActive(false);
        }

        RectTransform Key(string n, string letter, float size)
        {
            var key = NewRect(n, root);
            Size(key, size, size);
            Img(key, keySprite);
            var t = NewRect("Text", key);
            t.anchorMin = Vector2.zero;
            t.anchorMax = Vector2.one;
            t.offsetMin = t.offsetMax = Vector2.zero;
            Text(t, letter, Mathf.Round(size * 0.6f), keyTextColor);
            return key;
        }

        static void Size(RectTransform rt, float w, float h)
        {
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = w;
            le.preferredHeight = h;
        }

        static RectTransform NewRect(string n, RectTransform parent)
        {
            var go = new GameObject(n, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        static void Img(RectTransform rt, Sprite s)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = s;
            img.preserveAspect = true;
            img.raycastTarget = false;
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
