using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VaroGO.Shared;

namespace VaroGO.Client.UI
{
    /// <summary>
    /// C2-11: 파트너가 화면 밖이면 화면 가장자리에 파트너 쪽을 가리키는 화살표와 거리(m)를 띄운다.
    /// 파트너가 카메라 뒤에 있으면 화면 투영이 뒤집히므로 방향을 반대로 돌린다. 화면 안이면 숨긴다.
    /// 씬에 따로 놓지 않는다. 게임 시작 시 스스로 하나 만들어 씬이 바뀌어도 유지한다.
    /// 그레이박스용 OnGUI 표시. UI 아트가 들어오면 교체한다.
    /// </summary>
    public class PartnerIndicator : MonoBehaviour
    {
        const float EdgeMargin = 48f;     // 화면 가장자리에서 띄우는 거리 (px)
        const float ArrowSize = 36f;
        const float HeadHeight = 1.2f;    // 파트너 발밑 대신 몸 가운데를 가리킨다
        const float ViewportPadding = 0.02f; // 화면 끝에 살짝 걸친 정도는 "화면 안"으로 본다

        const string PrefabName = "UI_PartnerIndicator"; // Assets/Resources/UI_PartnerIndicator.prefab (아트가 들어간 uGUI 판). 없으면 예전 OnGUI 그레이박스

        static Texture2D arrowTex;

        [Header("uGUI 아트 (프리팹에서 연결)")]
        [SerializeField] TMP_FontAsset font;
        [SerializeField] Sprite arrowSprite;
        [SerializeField] Sprite pillSprite;
        [Header("크기 (기준 해상도 1920×1080)")]
        [SerializeField] float arrowSize = 72f;
        [SerializeField] float edgeMarginUi = 62f;
        [Tooltip("화살표 중심에서 거리 알약까지, 화면 안쪽으로")]
        [SerializeField] float pillInward = 62f;
        [SerializeField] float pillHeight = 40f;
        [SerializeField] float pillPad = 34f;
        [SerializeField] int sortingOrder = 56;
        [SerializeField] Color textColor = new Color32(255, 248, 230, 255);
        [SerializeField] Color outlineColor = new Color32(70, 40, 18, 255);

        Canvas canvas;
        RectTransform arrowRt, pillRt;
        Image arrowImg;
        TMP_Text distText;
        int shownDist = -1;

        bool visible;
        Vector2 guiPos;   // GUI 좌표 (왼쪽 위 0,0)
        float angle;      // 0 = 위쪽, 시계 방향
        float distance;
        Color color;
        Vector2 screenPos; // 화면 좌표 (왼쪽 아래 0,0) — uGUI용
        float margin;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (FindFirstObjectByType<PartnerIndicator>() != null) return;
            GameObject go;
            var prefab = Resources.Load<GameObject>(PrefabName);
            if (prefab != null) go = Instantiate(prefab);
            else { go = new GameObject("PartnerIndicator"); go.AddComponent<PartnerIndicator>(); }
            go.name = "PartnerIndicator";
            DontDestroyOnLoad(go);
        }

        void Awake()
        {
            if (arrowSprite != null) BuildUi();
        }

        void BuildUi()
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

            arrowRt = NewRect("Arrow", (RectTransform)transform);
            arrowRt.anchorMin = arrowRt.anchorMax = Vector2.zero;
            arrowRt.sizeDelta = new Vector2(arrowSize, arrowSize);
            arrowImg = arrowRt.gameObject.AddComponent<Image>();
            arrowImg.sprite = arrowSprite;
            arrowImg.raycastTarget = false;

            pillRt = NewRect("DistPill", (RectTransform)transform);
            pillRt.anchorMin = pillRt.anchorMax = Vector2.zero;
            pillRt.sizeDelta = new Vector2(100f, pillHeight);
            var pill = pillRt.gameObject.AddComponent<Image>();
            pill.sprite = pillSprite;
            pill.type = Image.Type.Sliced;
            pill.raycastTarget = false;
            if (pillSprite != null) pill.pixelsPerUnitMultiplier = Mathf.Max(0.01f, pillSprite.rect.height / pillHeight);
            var row = pillRt.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(Mathf.RoundToInt(pillPad * 0.5f), Mathf.RoundToInt(pillPad * 0.5f), 0, 0);
            row.childAlignment = TextAnchor.MiddleCenter;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            pillRt.gameObject.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            var tr = NewRect("Text", pillRt);
            tr.gameObject.AddComponent<LayoutElement>().preferredHeight = pillHeight;
            distText = tr.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) distText.font = font;
            distText.fontSize = 26f;
            distText.color = textColor;
            distText.alignment = TextAlignmentOptions.Center;
            distText.textWrappingMode = TextWrappingModes.NoWrap;
            distText.raycastTarget = false;
            distText.outlineColor = outlineColor;
            distText.outlineWidth = 0.2f;
            arrowRt.gameObject.SetActive(false);
            pillRt.gameObject.SetActive(false);
        }

        static RectTransform NewRect(string n, RectTransform parent)
        {
            var go = new GameObject(n, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        void ApplyUi()
        {
            bool on = visible;
            if (arrowRt.gameObject.activeSelf != on) arrowRt.gameObject.SetActive(on);
            if (pillRt.gameObject.activeSelf != on) pillRt.gameObject.SetActive(on);
            if (!on) return;
            float s = canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
            arrowRt.anchoredPosition = screenPos / s;
            arrowRt.localRotation = Quaternion.Euler(0f, 0f, -angle); // angle: 위쪽 0, 시계 방향
            arrowImg.color = color;
            // 위(angle 0)를 가리키면 중심은 아래(0,-1)
            Vector2 toCenter = new Vector2(-Mathf.Sin(angle * Mathf.Deg2Rad), -Mathf.Cos(angle * Mathf.Deg2Rad));
            var pp = screenPos / s + toCenter * pillInward;
            // 모서리에서도 알약이 화면 밖으로 잘리지 않게 화면 안으로 가둔다
            float hw = pillRt.rect.width * 0.5f + 6f, hh = pillRt.rect.height * 0.5f + 6f;
            pp.x = Mathf.Clamp(pp.x, hw, Screen.width / s - hw);
            pp.y = Mathf.Clamp(pp.y, hh, Screen.height / s - hh);
            pillRt.anchoredPosition = pp;
            int d = Mathf.RoundToInt(distance);
            if (d != shownDist) { shownDist = d; distText.text = d + "m"; }
        }

        void LateUpdate()
        {
            Compute();
            if (arrowImg != null) ApplyUi();
        }

        void Compute()
        {
            visible = false;
            var cam = Camera.main;
            PlayerController local = null, partner = null;
            var all = PlayerController.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].IsLocal) { if (local == null) local = all[i]; }
                else if (partner == null) partner = all[i];
            }
            if (cam == null || local == null || partner == null) return;

            Vector3 target = partner.transform.position + Vector3.up * HeadHeight;
            Vector3 vp = cam.WorldToViewportPoint(target);
            bool behind = vp.z < 0f;
            if (!behind && vp.x >= -ViewportPadding && vp.x <= 1f + ViewportPadding
                        && vp.y >= -ViewportPadding && vp.y <= 1f + ViewportPadding)
                return; // 화면 안 → 숨김

            // 화면 가운데 기준 방향 (위쪽이 +y). 카메라 뒤면 투영이 뒤집혀 있으니 반대로
            Vector2 dir = new Vector2(vp.x - 0.5f, vp.y - 0.5f);
            if (behind) dir = -dir;
            if (dir.sqrMagnitude < 0.0001f) dir = Vector2.down; // 정확히 뒤 → 아래쪽에 표시
            dir.Normalize();

            // 화면 직사각형 가장자리까지 늘린다
            float m = arrowImg != null && canvas != null ? edgeMarginUi * Mathf.Max(0.01f, canvas.scaleFactor) : EdgeMargin;
            float halfW = Screen.width * 0.5f - m;
            float halfH = Screen.height * 0.5f - m;
            float k = Mathf.Min(Mathf.Abs(dir.x) > 0.0001f ? halfW / Mathf.Abs(dir.x) : float.MaxValue,
                                Mathf.Abs(dir.y) > 0.0001f ? halfH / Mathf.Abs(dir.y) : float.MaxValue);
            Vector2 screen = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f) + dir * k;

            screenPos = screen;
            guiPos = new Vector2(screen.x, Screen.height - screen.y);
            angle = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
            distance = Vector3.Distance(local.transform.position, partner.transform.position);
            var localRole = SwitchStates.LocalRole;
            // 파트너 역할 색 (역할 미정이면 노랑)
            color = localRole == PlayerRole.A_Red ? new Color32(70, 140, 240, 255)
                  : localRole == PlayerRole.B_Blue ? new Color32(235, 80, 70, 255)
                  : new Color(0.95f, 0.85f, 0.3f);
            visible = true;
        }

        void OnGUI()
        {
            if (arrowImg != null) return; // uGUI 판이 그린다
            if (!visible || Event.current.type != EventType.Repaint) return;
            if (arrowTex == null) arrowTex = MakeArrow(64);

            var prevColor = GUI.color;
            var prevMatrix = GUI.matrix;
            GUI.color = color;
            GUIUtility.RotateAroundPivot(angle, guiPos);
            GUI.DrawTexture(new Rect(guiPos.x - ArrowSize * 0.5f, guiPos.y - ArrowSize * 0.5f, ArrowSize, ArrowSize), arrowTex);
            GUI.matrix = prevMatrix;

            // 거리는 화살표보다 화면 안쪽에 쓴다
            Vector2 inward = new Vector2(-Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * (ArrowSize * 0.9f);
            var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 18, fontStyle = FontStyle.Bold };
            style.normal.textColor = color;
            GUI.Label(new Rect(guiPos.x + inward.x - 40f, guiPos.y + inward.y - 12f, 80f, 24f), $"{distance:0}m", style);
            GUI.color = prevColor;
        }

        // 위를 가리키는 흰 삼각형
        static Texture2D MakeArrow(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "PartnerArrow", filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                // 텍스처 y는 아래가 0. 위쪽 끝이 뾰족하다
                float t = (float)y / (size - 1);
                float halfWidth = (1f - t) * 0.5f * size;
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Abs(x + 0.5f - size * 0.5f);
                    float a = Mathf.Clamp01(halfWidth - dx + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }
    }
}
