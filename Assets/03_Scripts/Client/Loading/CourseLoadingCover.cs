using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VaroGO.Net;

namespace VaroGO.Client.Loading
{
    /// <summary>
    /// 스테이지(PlayScene_Stage*) 씬이 열리면 화면 전체를 덮고, 두 PC가 모두 준비되면 같이 걷는다 (2026-12-04).
    /// 준비 = ① Addressable 배경 로더 완료 ② 내 플레이어 생성 ③ 프레임 시간이 안정 (연속 N프레임이 기준 이하).
    /// 내 준비가 끝나면 NetSession.RequestCourseReady를 보내고, 모두 준비(AllCourseReady)면 페이드로 걷는다.
    /// 로비에서 Stage1을 새로 시작할 때는 로딩이 끝난 뒤 인트로 영상(CutsceneVideo)을 틀고, 다 보거나 건너뛴 다음에 준비를 보낸다 (2026-12-12).
    /// 이 동안 PlayerInputReader.Blocked로 입력을 막는다. 상한(maxWait)이 지나면 무조건 걷는다 (화면이 영원히 가려지지 않게).
    /// 씬 파일은 건드리지 않는다: 씬이 로드되면 코드가 스스로 만든다.
    /// 모양: Assets/Resources/CourseLoadingCover.prefab 이 있으면 그걸 쓴다 (루트에 Canvas + CanvasGroup). 없으면 검은 화면 + "로딩 중..." 기본 모양.
    /// 진행도 %(자식 Percent): 배경 50 + 내 플레이어 20 + 프레임 안정 20 + 파트너 10. 파일 용량이 아니라 단계 기준이며 뒤로 가지 않는다 (2026-12-07).
    /// </summary>
    public class CourseLoadingCover : MonoBehaviour
    {
        const string ScenePrefix = "PlayScene_Stage";
        const string PrefabName = "CourseLoadingCover";
        const string IntroScene = "PlayScene_Stage1";
        const string LobbySceneName = "LobbyScene";
        const float IntroPartnerWait = 60f; // 상대가 영상을 끝까지 보는 동안 기다리는 상한(초)
        static bool fromLobby;
        bool playIntro;
        bool spectator, joinChecked; // 관전자: 내 캐릭터가 없고, 준비를 보내지 않는다
        CutsceneVideo intro;
        float timeoutFrom;

        [Header("준비 조건")]
        [Tooltip("프레임 시간이 이 값(초) 이하인 프레임이 연속으로 쌓여야 안정으로 본다 (0.04 = 25fps)")]
        public float stableFrameTime = 0.034f;
        [Tooltip("안정으로 보려면 연속으로 필요한 프레임 수")]
        public int stableFrames = 60;
        [Tooltip("최소 덮는 시간(초). 씬이 열린 직후 첫 끊김을 확실히 가린다")]
        public float minShow = 1.0f;
        [Tooltip("이 시간(초)이 지나면 준비가 안 돼도 걷는다")]
        public float maxWait = 25f;
        [Tooltip("모두 준비된 뒤 한 번 더 기다리는 시간(초)")]
        public float holdAfterReady = 0.15f;
        public float fadeOut = 0.5f;

        [Header("모양 (프리팹 연결, 비우면 이름으로 찾는다: Label / SubLabel / SpinnerArc / Percent)")]
        [SerializeField] TMP_Text mainLabel;
        [SerializeField] TMP_Text subLabel;
        [Tooltip("진행도 % 글자")]
        [SerializeField] TMP_Text percentLabel;
        [Tooltip("% 숫자가 따라 올라가는 속도 (1 = 1초에 100%)")]
        [SerializeField] float percentSpeed = 0.8f;
        [Tooltip("돌릴 호 이미지 (Z축 시계 방향)")]
        [SerializeField] RectTransform spinner;
        [SerializeField] float spinSecondsPerTurn = 1f;
        [SerializeField] Color outlineColor = new Color32(70, 40, 18, 255);
        [SerializeField, Range(0f, 1f)] float mainOutline = 0.22f, subOutline = 0.18f;
        [SerializeField] string loadingText = "로딩 중...";
        [SerializeField] string waitingText = "파트너를 기다리는 중...";

        CanvasGroup group;
        float startAt, readyAt = -1f;
        int stableCount;
        bool sentReady, blockedByUs;
        float progressTarget, progressShown;
        int percentDrawn = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == LobbySceneName) fromLobby = true;
            if (!scene.name.StartsWith(ScenePrefix)) return;
            if (FindFirstObjectByType<CourseLoadingCover>() != null) return;
            var cover = Create();
            // 인트로는 로비에서 들어온 Stage1 첫 진입에만 (관전자도 같이 본다)
            var net = NetBootstrap.Instance;
            cover.spectator = net != null && net.IsLocalSpectator;
            cover.playIntro = fromLobby && scene.name == IntroScene;
            fromLobby = false;
        }

        static CourseLoadingCover Create()
        {
            GameObject go;
            var prefab = Resources.Load<GameObject>(PrefabName);
            if (prefab != null) go = Instantiate(prefab);
            else go = BuildDefault();
            go.name = "CourseLoadingCover";
            var cover = go.GetComponent<CourseLoadingCover>();
            return cover != null ? cover : go.AddComponent<CourseLoadingCover>();
        }

        static GameObject BuildDefault()
        {
            var go = new GameObject("CourseLoadingCover", typeof(RectTransform));
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5000;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<CanvasGroup>();
            var bg = new GameObject("Bg", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(go.transform, false);
            var rt = (RectTransform)bg.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
            var img = bg.GetComponent<Image>();
            img.color = new Color(0.05f, 0.07f, 0.06f, 1f);
            img.raycastTarget = true;
            var tgo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            tgo.transform.SetParent(go.transform, false);
            var t = tgo.GetComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) t.font = TMP_Settings.defaultFontAsset;
            t.text = "로딩 중...";
            t.fontSize = 48;
            t.alignment = TextAlignmentOptions.Center;
            t.color = new Color(1f, 0.97f, 0.9f, 1f);
            t.raycastTarget = false;
            var trt = (RectTransform)tgo.transform;
            trt.anchorMin = trt.anchorMax = new Vector2(0.5f, 0.5f);
            trt.sizeDelta = new Vector2(800f, 120f);
            var p = Instantiate(tgo, go.transform);
            p.name = "Percent";
            ((RectTransform)p.transform).anchoredPosition = new Vector2(0f, -90f);
            return go;
        }

        void Awake()
        {
            group = GetComponent<CanvasGroup>();
            if (group == null) group = gameObject.AddComponent<CanvasGroup>();
            group.alpha = 1f;
            group.blocksRaycasts = true;
            if (mainLabel == null) mainLabel = FindChildComp<TMP_Text>("Label");
            if (subLabel == null) subLabel = FindChildComp<TMP_Text>("SubLabel");
            if (spinner == null) spinner = FindChildComp<RectTransform>("SpinnerArc");
            if (percentLabel == null) percentLabel = FindChildComp<TMP_Text>("Percent");
            if (mainLabel != null) { mainLabel.text = loadingText; mainLabel.outlineColor = outlineColor; mainLabel.outlineWidth = mainOutline; }
            if (subLabel != null) { subLabel.text = string.Empty; subLabel.outlineColor = outlineColor; subLabel.outlineWidth = subOutline; }
            if (percentLabel != null) { percentLabel.outlineColor = outlineColor; percentLabel.outlineWidth = mainOutline; DrawPercent(); }
            startAt = timeoutFrom = Time.unscaledTime;
            SetBlocked(true);
        }

        void OnDestroy() => SetBlocked(false);

        T FindChildComp<T>(string childName) where T : Component
        {
            var t = transform.Find(childName);
            if (t == null)
                foreach (var c in GetComponentsInChildren<Transform>(true)) if (c.name == childName) { t = c; break; }
            return t != null ? t.GetComponent<T>() : null;
        }

        void SetBlocked(bool on)
        {
            if (on) { if (!PlayerInputReader.Blocked) { PlayerInputReader.Blocked = true; blockedByUs = true; } }
            else if (blockedByUs) { PlayerInputReader.Blocked = false; blockedByUs = false; }
        }

        bool LoadersDone(out float progress)
        {
            var loaders = FindObjectsByType<AddressablePrefabLoader>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            bool done = true;
            float sum = 0f;
            foreach (var l in loaders)
            {
                if (!l.IsDone) done = false;
                sum += l.Progress;
            }
            progress = loaders.Length > 0 ? sum / loaders.Length : 1f;
            return done;
        }

        void DrawPercent()
        {
            if (percentLabel == null) return;
            int value = Mathf.FloorToInt(progressShown * 100f + 0.001f);
            if (value == percentDrawn) return;
            percentDrawn = value;
            percentLabel.text = value + "%";
        }

        bool LocalPlayerReady()
        {
            // 네트워크 없이 스테이지만 직접 돌릴 때(오프라인)도 로컬 플레이어가 생기면 통과
            foreach (var p in PlayerController.All)
                if (p != null && p.IsLocal) return true;
            return false;
        }

        void Update()
        {
            float now = Time.unscaledTime;
            float elapsed = now - startAt;
            if (spinner != null && spinSecondsPerTurn > 0f)
                spinner.localRotation = Quaternion.Euler(0f, 0f, -360f * ((now - startAt) / spinSecondsPerTurn % 1f));

            if (readyAt < 0f)
            {
                // 프레임 안정 카운트: 느린 프레임이 나오면 처음부터
                if (Time.unscaledDeltaTime <= stableFrameTime) stableCount++; else stableCount = 0;

                bool loaded = LoadersDone(out float loadProgress);
                bool player = spectator || LocalPlayerReady();

                // 게임 중에 들어온 관전자(두 플레이어가 이미 시작함)는 인트로를 건너뛴다
                if (spectator && !joinChecked && NetSession.Instance != null)
                {
                    joinChecked = true;
                    if (NetSession.Instance.AllCourseReady) playIntro = false;
                }
                bool mine = elapsed >= minShow && loaded && player && stableCount >= stableFrames;
                bool timeout = now - timeoutFrom > (playIntro && sentReady ? IntroPartnerWait : maxWait);

                // 로딩이 끝나면 인트로 → 다 보거나 건너뛴 뒤에 준비를 보낸다 (상대도 영상이 끝날 때까지 같이 기다린다)
                if (playIntro && !sentReady && (mine || timeout || !ReferenceEquals(intro, null)))
                {
                    if (ReferenceEquals(intro, null)) intro = CutsceneVideo.Play(CutsceneVideo.Opening, mainLabel != null ? mainLabel.font : null);
                    if (!intro.Done) return;
                    mine = true;
                    timeoutFrom = now;
                }
                var session = NetSession.Instance;

                if ((mine || timeout) && !sentReady)
                {
                    sentReady = true;
                    if (!spectator) session?.RequestCourseReady();
                }
                if (sentReady)
                {
                    bool all = session == null || session.AllCourseReady;
                    if (subLabel != null) subLabel.text = all ? string.Empty : waitingText;
                    else if (mainLabel != null && !all) mainLabel.text = waitingText;
                    if (all || timeout) readyAt = now + holdAfterReady;
                }

                // 100%는 걷기가 정해진 뒤에만. 끊긴 프레임에서 숫자가 건너뛰지 않게 dt를 제한한다
                float stable = stableFrames > 0 ? Mathf.Clamp01((float)stableCount / stableFrames) : 1f;
                float step = loadProgress * 0.5f + (player ? 0.2f : 0f) + stable * 0.2f;
                progressTarget = Mathf.Max(progressTarget, sentReady ? 0.9f : Mathf.Min(step, 0.89f));
                progressShown = readyAt >= 0f ? 1f
                    : Mathf.MoveTowards(progressShown, progressTarget, percentSpeed * Mathf.Min(Time.unscaledDeltaTime, 0.05f));
                DrawPercent();
                return;
            }

            if (now < readyAt) return;
            float t = fadeOut > 0f ? (now - readyAt) / fadeOut : 1f;
            group.alpha = 1f - Mathf.Clamp01(t);
            if (t < 0.4f) return;
            SetBlocked(false); // 완전히 걷히기 전에 입력을 풀어 첫 조작이 막히지 않게
            group.blocksRaycasts = false;
            if (t < 1f) return;
            Destroy(gameObject);
        }
    }
}
