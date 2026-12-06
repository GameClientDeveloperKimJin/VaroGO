using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// 비행 도착 타이틀 (2026-12-04, 아트_UI B안): "STAGE 2" / "새로운 땅에 도착했어요" / 하단 "N초 뒤 스테이지 2로".
    /// FlightHUD가 Awake에서 Create로 만든다 (Assets/Resources/UI_FlightArrivalTitle.prefab, 없으면 만들지 않아 예전 OnGUI 문구가 나온다).
    /// 표시 조건·페이드는 예전 OnGUI와 같다: Arrived 단계에서 arrivalTitleTime 동안 제목, 중간부터 다음 씬 안내.
    /// 비행 코스 상태는 읽기만 한다.
    /// </summary>
    public class FlightArrivalTitleUI : MonoBehaviour
    {
        const string PrefabName = "UI_FlightArrivalTitle";

        [SerializeField] TMP_FontAsset font;
        [Tooltip("제목용 재질 (M_FlightArrivalTitle: 금색 Glow·외곽선·Underlay)")]
        [SerializeField] Material titleMaterial;
        [Tooltip("부제용 재질 (M_FlightArrivalSub: 갈색 외곽선). 비우면 기본 재질 + 코드 외곽선")]
        [SerializeField] Material subMaterial;
        [Tooltip("하단 안내용 재질 (M_FlightArrivalHint)")]
        [SerializeField] Material hintMaterial;

        [Header("문구")]
        [SerializeField] int stageNumber = 2;
        [SerializeField] string subtitle = "새로운 땅에 도착했어요";
        [SerializeField] string countdownFormat = "{0}초 뒤 스테이지 {1}로";
        [SerializeField] string loadingFormat = "스테이지 {0}로 이동 중…";

        [Header("크기·위치 (기준 1920×1080, 위에서 y px)")]
        [SerializeField] float titleSize = 150f, titleY = 320f;
        [SerializeField] float subSize = 54f, subY = 470f;
        [SerializeField] float hintSize = 30f, hintY = 900f;
        [SerializeField] int sortingOrder = 57;

        [Header("색")]
        [SerializeField] Color titleTop = new Color32(255, 244, 190, 255);
        [SerializeField] Color titleBottom = new Color32(240, 170, 50, 255);
        [SerializeField] Color outline = new Color32(90, 46, 20, 255);
        [SerializeField] Color subColor = new Color32(255, 248, 230, 255);
        [SerializeField] Color hintColor = new Color32(255, 225, 170, 255);
        [SerializeField, Range(0f, 1f)] float titleOutlineWidth = 0.3f, subOutlineWidth = 0.2f, hintOutlineWidth = 0.14f;

        FlightCourse course;
        float titleTime = 4f;
        CanvasGroup titleGroup, subGroup, hintGroup;
        TMP_Text titleText, subText, hintText;
        string shownHint;

        /// <summary>프리팹이 없으면 null. 호출한 쪽은 null이면 예전 OnGUI 문구를 쓴다.</summary>
        public static FlightArrivalTitleUI Create(FlightCourse course, float arrivalTitleTime)
        {
            var prefab = Resources.Load<GameObject>(PrefabName);
            if (prefab == null) return null;
            var go = Instantiate(prefab);
            go.name = PrefabName;
            var ui = go.GetComponent<FlightArrivalTitleUI>();
            if (ui == null) { Destroy(go); return null; }
            ui.course = course;
            ui.titleTime = arrivalTitleTime;
            return ui;
        }

        void Awake() => Build();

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

            titleText = MakeText("Title", titleSize, titleY, out titleGroup);
            titleText.text = "STAGE " + stageNumber;
            titleText.enableVertexGradient = true;
            titleText.colorGradient = new VertexGradient(titleTop, titleTop, titleBottom, titleBottom);
            titleText.color = Color.white;
            if (titleMaterial != null) titleText.fontSharedMaterial = titleMaterial;
            else { titleText.outlineColor = outline; titleText.outlineWidth = titleOutlineWidth; }

            subText = MakeText("Subtitle", subSize, subY, out subGroup);
            subText.text = subtitle;
            subText.color = subColor;
            if (subMaterial != null) subText.fontSharedMaterial = subMaterial;
            else { subText.outlineColor = outline; subText.outlineWidth = subOutlineWidth; }

            hintText = MakeText("Hint", hintSize, hintY, out hintGroup);
            hintText.color = hintColor;
            if (hintMaterial != null) hintText.fontSharedMaterial = hintMaterial;
            else { hintText.outlineColor = outline; hintText.outlineWidth = hintOutlineWidth; }

            titleGroup.alpha = subGroup.alpha = hintGroup.alpha = 0f;
        }

        TMP_Text MakeText(string name, float size, float yFromTop, out CanvasGroup group)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
            var rt = (RectTransform)go.transform;
            rt.SetParent(transform, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(1500f, size * 1.4f);
            rt.anchoredPosition = new Vector2(0f, -yFromTop);
            group = go.GetComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
            var t = go.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.fontSize = size;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            return t;
        }

        void Update()
        {
            if (course == null) { SetAlpha(0f, 0f); return; }
            var phase = course.Phase;
            if (phase != FlightPhase.Arrived) { SetAlpha(0f, 0f); return; }
            float t = course.PhaseTime;

            float a = t < titleTime ? Mathf.Clamp01(t * 2f) * Mathf.Clamp01((titleTime - t) * 2f) : 0f;
            float h = 0f;
            if (course.HasNextScene && t > titleTime * 0.5f)
            {
                h = 1f;
                string msg = course.LoadingNext
                    ? string.Format(loadingFormat, stageNumber)
                    : string.Format(countdownFormat, Mathf.CeilToInt(Mathf.Max(0f, course.NextSceneDelay - t)), stageNumber);
                if (msg != shownHint) { shownHint = msg; hintText.text = msg; }
            }
            SetAlpha(a, h);
        }

        void SetAlpha(float titleAlpha, float hintAlpha)
        {
            titleGroup.alpha = titleAlpha;
            subGroup.alpha = titleAlpha;
            hintGroup.alpha = hintAlpha;
        }
    }
}
