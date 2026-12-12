using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using UnityEngine.Video;

namespace VaroGO.Client.Loading
{
    /// <summary>
    /// 화면 전체 영상 재생 (2026-12-12 KJ): 인트로(로비 → Stage1 로딩 뒤), 엔딩(Stage2 마지막 발판 뒤).
    /// 건너뛰기: 오른쪽 아래 버튼 클릭 또는 Space(패드 A) 길게 누르기. 각자 따로 건너뛰고, 상대는 로딩 화면이 기다려 준다.
    /// 영상 파일은 StreamingAssets에 둔다. 트는 동안 게임 소리는 멈춘다. 재생에 실패하면 바로 끝난다.
    /// </summary>
    public class CutsceneVideo : MonoBehaviour
    {
        public const string Opening = "HiddenPath_Opening.mp4", Ending = "HiddenPath_Ending.mp4";
        const float HoldToSkip = 0.8f;
        const float PrepareLimit = 8f;

        public bool Done { get; private set; }

        VideoPlayer video;
        RenderTexture texture;
        RawImage screen;
        Image holdFill;
        float startAt, held;
        string fileName;
        bool keepBlack;   // 끝난 뒤 검은 화면을 남긴다 (씬이 바뀔 때까지 게임 화면·소리가 다시 나오지 않게)
        float fadeIn;
        CanvasGroup group;
        GameObject skipButton;
        TextMeshProUGUI waitLabel;
        CursorLockMode previousLock;
        bool previousCursorVisible;

        public static CutsceneVideo Play(string file, TMP_FontAsset font, bool keepBlack = false, float fadeIn = 0f)
        {
            var go = new GameObject("CutsceneVideo");
            var cut = go.AddComponent<CutsceneVideo>();
            cut.fileName = file;
            cut.keepBlack = keepBlack;
            cut.fadeIn = fadeIn;
            cut.Build(font);
            return cut;
        }

        /// <summary>검은 화면 가운데 안내 (keepBlack으로 끝난 뒤)</summary>
        public void ShowWaiting(string text)
        {
            if (waitLabel != null) waitLabel.text = text;
        }

        void Build(TMP_FontAsset font)
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 6000; // 로딩 화면 위
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            gameObject.AddComponent<GraphicRaycaster>();
            group = gameObject.AddComponent<CanvasGroup>();
            group.alpha = fadeIn > 0f ? 0f : 1f;

            var back = Child<Image>("Back", transform);
            back.color = Color.black;
            Stretch(back.rectTransform);

            screen = Child<RawImage>("Screen", transform);
            screen.color = Color.black;
            Stretch(screen.rectTransform);
            var fit = screen.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fit.aspectRatio = 16f / 9f;

            waitLabel = Child<TextMeshProUGUI>("Waiting", transform);
            if (font != null) waitLabel.font = font;
            waitLabel.text = string.Empty;
            waitLabel.fontSize = 36f;
            waitLabel.alignment = TextAlignmentOptions.Center;
            waitLabel.raycastTarget = false;
            Stretch(waitLabel.rectTransform);

            var buttonImage = Child<Image>("SkipButton", transform);
            skipButton = buttonImage.gameObject;
            buttonImage.color = new Color(0f, 0f, 0f, 0.55f);
            var rt = buttonImage.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 0f);
            rt.sizeDelta = new Vector2(360f, 76f);
            rt.anchoredPosition = new Vector2(-48f, 48f);
            buttonImage.gameObject.AddComponent<Button>().onClick.AddListener(Finish);

            holdFill = Child<Image>("HoldFill", buttonImage.transform);
            holdFill.color = new Color(1f, 1f, 1f, 0.3f);
            holdFill.raycastTarget = false;
            holdFill.rectTransform.anchorMin = Vector2.zero;
            holdFill.rectTransform.anchorMax = new Vector2(0f, 1f);
            holdFill.rectTransform.offsetMin = holdFill.rectTransform.offsetMax = Vector2.zero;

            var label = Child<TextMeshProUGUI>("Label", buttonImage.transform);
            if (font != null) label.font = font;
            label.text = "건너뛰기  (Space 길게)";
            label.fontSize = 28f;
            label.alignment = TextAlignmentOptions.Center;
            label.color = Color.white;
            label.raycastTarget = false;
            Stretch(label.rectTransform);

            if (EventSystem.current == null)
                new GameObject("EventSystem (intro)", typeof(EventSystem), typeof(InputSystemUIInputModule)).transform.SetParent(transform, false);

            previousLock = Cursor.lockState;
            previousCursorVisible = Cursor.visible;
            AudioListener.pause = true; // 스테이지 배경음·효과음 멈춤 (영상 소리만 예외)
            startAt = Time.unscaledTime;

            string path = Path.Combine(Application.streamingAssetsPath, fileName);
            if (!File.Exists(path)) { Debug.LogWarning($"[Video] 영상 없음: {path}"); Finish(); return; }

            var audio = gameObject.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.ignoreListenerPause = true;
            audio.volume = GameSettings.BgmVolume01;

            texture = new RenderTexture(1920, 1080, 0);
            video = gameObject.AddComponent<VideoPlayer>();
            video.playOnAwake = false;
            video.source = VideoSource.Url;
            video.url = path;
            video.renderMode = VideoRenderMode.RenderTexture;
            video.targetTexture = texture;
            video.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            video.audioOutputMode = VideoAudioOutputMode.AudioSource;
            video.controlledAudioTrackCount = 1;
            video.EnableAudioTrack(0, true);
            video.SetTargetAudioSource(0, audio);
            video.prepareCompleted += v =>
            {
                screen.texture = texture;
                screen.color = Color.white;
                if (fadeIn <= 0f) v.Play(); // 페이드가 있으면 다 어두워진 뒤에 튼다
            };
            video.loopPointReached += _ => Finish();
            video.errorReceived += (_, message) => { Debug.LogWarning($"[Video] 재생 실패: {message}"); Finish(); };
            video.Prepare();
        }

        static T Child<T>(string name, Transform parent) where T : Component
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.AddComponent<T>();
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        void Update()
        {
            if (Done) return;
            if (group.alpha < 1f)
            {
                group.alpha = Mathf.Clamp01((Time.unscaledTime - startAt) / fadeIn);
                return;
            }
            if (video != null && video.isPrepared && !video.isPlaying && screen.color == Color.white && video.time <= 0d) video.Play();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (video != null && !video.isPrepared && Time.unscaledTime - startAt > PrepareLimit) { Finish(); return; }

            var keyboard = Keyboard.current;
            var pad = Gamepad.current;
            bool holding = (keyboard != null && keyboard.spaceKey.isPressed) || (pad != null && pad.buttonSouth.isPressed);
            held = holding ? held + Time.unscaledDeltaTime : 0f;
            holdFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(held / HoldToSkip), 1f);
            if (held >= HoldToSkip) Finish();
        }

        void Finish()
        {
            if (Done) return;
            Done = true;
            if (!keepBlack)
            {
                Restore();
                Destroy(gameObject);
                return;
            }
            group.alpha = 1f;
            if (video != null) video.Stop();
            screen.enabled = false;
            skipButton.SetActive(false);
        }

        void Restore()
        {
            AudioListener.pause = false;
            Cursor.lockState = previousLock;
            Cursor.visible = previousCursorVisible;
        }

        void OnDestroy()
        {
            if (!Done || keepBlack) Restore(); // 영상 도중 씬이 바뀌었거나, 검은 화면을 남겨 둔 경우
            if (keepBlack)
            {
                // 엔딩 뒤에는 타이틀(메뉴)로 간다. 게임 중의 커서 잠금을 되살리면 타이틀에서 입력이 안 된다
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            if (texture != null) texture.Release();
        }
    }
}
