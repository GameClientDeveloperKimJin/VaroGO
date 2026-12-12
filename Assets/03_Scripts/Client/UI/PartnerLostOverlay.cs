using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using VaroGO.Shared;

namespace VaroGO.Client.UI
{
    /// <summary>
    /// C2-03: 세션이 PartnerLost면 "파트너 재접속 대기 중 (n초)" + 나가기 버튼을 덮어 보여준다.
    /// 보이는 동안 플레이어 입력을 잠근다 (PlayerInputReader.Blocked).
    /// 씬에 따로 놓지 않는다. 게임 시작 시 스스로 하나 만들어 씬이 바뀌어도 유지한다.
    /// 모양: 처음엔 회색 상자. 로컬 플레이어가 생기면 PlayerTuning.partnerLostSkin(로비 세트)을 ApplySkin으로 입힌다 (2026-11-30).
    /// </summary>
    public class PartnerLostOverlay : MonoBehaviour
    {
        const string Title = "파트너 재접속 대기 중";

        static PartnerLostOverlay instance;
        static PartnerLostSkin pendingSkin;

        GameObject root;
        Text messageText;
        TMP_Text skinSeconds; // 로비 세트: 초는 따로 한 줄
        PartnerLostSkin skin;
        float shownSeconds = -1f;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // 서버 끊김 처리(S2-04) 전 확인용: Shift+F9로 끊김 상태를 흉내 낸다
        bool fakeLost;
        float fakeLostTime;
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var go = new GameObject("PartnerLostOverlay");
            DontDestroyOnLoad(go);
            go.AddComponent<PartnerLostOverlay>();
        }

        void Awake()
        {
            instance = this;
            Build();
            if (pendingSkin != null) ApplySkin(pendingSkin);
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
            PlayerInputReader.Blocked = false;
        }

        /// <summary>로비 세트 그림을 입힌다 (같은 스킨이면 아무것도 안 한다). 로컬 플레이어가 부른다</summary>
        public static void ApplySkin(PartnerLostSkin s)
        {
            if (s == null) return;
            pendingSkin = s;
            if (instance == null || instance.skin == s) return;
            instance.skin = s;
            bool on = instance.root != null && instance.root.activeSelf;
            if (instance.root != null) Destroy(instance.root);
            instance.BuildSkinned(s);
            instance.root.SetActive(on);
            instance.shownSeconds = -1f;
        }

        void Update()
        {
            var session = GameServices.Session;
            bool lost = session != null && session.Phase == SessionPhase.PartnerLost;
            float seconds = lost ? session.PartnerLostSeconds : 0f;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.f9Key.wasPressedThisFrame && keyboard.shiftKey.isPressed) // Shift+F9 (F9 단독은 Z5 단서 기록, 2026-12-06)
            {
                fakeLost = !fakeLost;
                fakeLostTime = Time.unscaledTime;
            }
            if (fakeLost && !lost)
            {
                lost = true;
                seconds = Time.unscaledTime - fakeLostTime;
            }
#endif
            if (root.activeSelf != lost)
            {
                root.SetActive(lost);
                SystemAudio.Once(lost ? "ui_com_partner_lost" : "ui_com_partner_back", 0.9f);
                PlayerInputReader.Blocked = lost;
            }
            if (!lost) return;
            EnsureEventSystem(); // 떠 있는 동안 씬이 바뀌어도 버튼이 눌리게 (없을 때만 만든다)

            // 초가 바뀔 때만 글자를 다시 쓴다
            float whole = Mathf.Floor(seconds);
            if (whole == shownSeconds) return;
            shownSeconds = whole;
            if (skinSeconds != null) skinSeconds.text = $"{whole:0}초";
            else messageText.text = $"{Title} ({whole:0}초)";
        }

        void Leave()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            fakeLost = false;
#endif
            GameServices.Session?.Leave();
        }

        // 코스 씬에는 EventSystem이 없을 수 있다. 없으면 버튼이 눌리지 않으므로 만든다.
        // 지금 씬에 귀속(DontDestroyOnLoad 아님): 로비 등 EventSystem이 있는 씬으로 가면 같이 사라져 2개가 되지 않는다 (S-1107-3)
        static void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
            new GameObject("EventSystem (PartnerLostOverlay)", typeof(EventSystem), typeof(InputSystemUIInputModule));
        }

        void Build()
        {
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            root = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.transform.SetParent(transform, false);
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000; // 다른 UI보다 위
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var dim = NewChild("Dim", root.transform);
            Stretch(dim);
            dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);

            var panel = NewChild("Panel", root.transform);
            panel.sizeDelta = new Vector2(720f, 300f);
            panel.gameObject.AddComponent<Image>().color = new Color(0.1f, 0.11f, 0.16f, 0.95f);

            var message = NewChild("Message", panel);
            message.anchorMin = new Vector2(0f, 0.45f);
            message.anchorMax = new Vector2(1f, 1f);
            message.offsetMin = message.offsetMax = Vector2.zero;
            messageText = message.gameObject.AddComponent<Text>();
            messageText.font = font;
            messageText.fontSize = 40;
            messageText.alignment = TextAnchor.MiddleCenter;
            messageText.color = Color.white;
            messageText.text = Title;

            var button = NewChild("LeaveButton", panel);
            button.anchorMin = button.anchorMax = new Vector2(0.5f, 0.25f);
            button.sizeDelta = new Vector2(260f, 72f);
            button.gameObject.AddComponent<Image>().color = new Color(0.75f, 0.3f, 0.3f);
            button.gameObject.AddComponent<Button>().onClick.AddListener(Leave);

            var label = NewChild("Label", button);
            Stretch(label);
            var labelText = label.gameObject.AddComponent<Text>();
            labelText.font = font;
            labelText.fontSize = 32;
            labelText.alignment = TextAnchor.MiddleCenter;
            labelText.color = Color.white;
            labelText.text = "나가기";

            root.SetActive(false);
        }

        // 로비 세트 (일시정지 판과 같은 짜임): 어두운 바탕 + 판 + 제목 띠 "연결 끊김" + 본문 + 초 + [나가기]
        void BuildSkinned(PartnerLostSkin s)
        {
            root = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.transform.SetParent(transform, false);
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var dim = NewChild("Dim", root.transform);
            Stretch(dim);
            dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 140f / 255f);

            var panel = NewChild("Panel", root.transform);
            panel.sizeDelta = new Vector2(640f, 400f);
            Sliced(panel, s.panel, s.panelPpu);

            var header = NewChild("Header", panel);
            header.anchorMin = header.anchorMax = new Vector2(0.5f, 1f);
            header.pivot = new Vector2(0.5f, 1f);
            header.offsetMin = new Vector2(-270f, -110f);
            header.offsetMax = new Vector2(270f, 10f);
            Sliced(header, s.titleBar, s.titleBarPpu);
            var title = NewChild("Title", header);
            Stretch(title);
            title.offsetMin = new Vector2(60f, 8f);
            title.offsetMax = new Vector2(-60f, 0f);
            Tmp(title, "연결 끊김", 40f, s.font, s.titleMaterial, s.titleColor);

            var body = NewChild("Message", panel);
            body.anchoredPosition = new Vector2(0f, 30f);
            body.sizeDelta = new Vector2(560f, 50f);
            Tmp(body, Title, 34f, s.font, null, s.bodyColor);

            var sec = NewChild("Seconds", panel);
            sec.anchoredPosition = new Vector2(0f, -22f);
            sec.sizeDelta = new Vector2(300f, 44f);
            skinSeconds = Tmp(sec, "0초", 30f, s.font, null, s.bodyColor);

            var button = NewChild("LeaveButton", panel);
            button.anchoredPosition = new Vector2(0f, -112f);
            button.sizeDelta = new Vector2(320f, 88f);
            var img = Sliced(button, s.button, s.buttonPpu);
            var b = button.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            if (s.button != null)
            {
                b.transition = Selectable.Transition.SpriteSwap;
                b.spriteState = new SpriteState { highlightedSprite = s.buttonHover, selectedSprite = s.buttonHover, pressedSprite = s.buttonPressed };
            }
            b.onClick.AddListener(Leave);
            var label = NewChild("Label", button);
            Stretch(label);
            label.offsetMin = new Vector2(10f, 4f);
            label.offsetMax = new Vector2(-10f, -4f);
            Tmp(label, "나가기", 34f, s.font, s.buttonTextMaterial, s.buttonTextColor);
        }

        static Image Sliced(RectTransform rt, Sprite sprite, float ppu)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            if (sprite != null)
            {
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = ppu;
            }
            return img;
        }

        static TMP_Text Tmp(RectTransform rt, string text, float size, TMP_FontAsset font, Material mat, Color color)
        {
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            if (mat != null) t.fontSharedMaterial = mat;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            return t;
        }

        static RectTransform NewChild(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }
}
