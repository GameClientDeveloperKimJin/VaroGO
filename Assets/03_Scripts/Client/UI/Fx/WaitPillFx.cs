using DG.Tweening;
using TMPro;
using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// 파트너 대기 알약 연출 (연출 세션, 2026-12-07). 줄 활강·비행 포탈 공용 (ZipRopeUI.WaitPill).
    ///  - 켜질 때: 작게·투명하게 시작해 톡 튀며 등장
    ///  - 켜져 있는 동안: 은은한 맥박 (크기·밝기)
    ///  - 글자가 바뀔 때 (1/2 → 2/2 등): 살짝 한 번 더 튐
    /// 위치·글자는 ZipRopeUI가 정하므로 이쪽은 크기(localScale)·알파(CanvasGroup)만 건드린다. 로컬 연출, timeScale 무관.
    /// ZipRopeUI에 실행 중 자동으로 붙는다.
    /// </summary>
    [DisallowMultipleComponent]
    public class WaitPillFx : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() => FxAutoAttach.Register<ZipRopeUI, WaitPillFx>();

        const float PopFrom = 0.6f, PopTime = 0.3f, FadeTime = 0.15f;
        const float PulseScale = 0.035f, PulseAlpha = 0.12f, PulseHz = 0.9f;
        const float BumpScale = 0.12f, BumpTime = 0.25f;

        ZipRopeUI ui;
        RectTransform pill;
        CanvasGroup group;
        TMP_Text label;
        string lastText;
        bool wasOn;
        float pop = 1f, fade = 1f, bump;
        float shownAt;
        Sequence seq;
        Tween bumpTween;

        void Awake() => ui = GetComponent<ZipRopeUI>();

        void OnDisable()
        {
            seq?.Kill(); bumpTween?.Kill();
            pop = 1f; fade = 1f; bump = 0f; wasOn = false;
            if (pill != null) pill.localScale = Vector3.one;
            if (group != null) group.alpha = 1f;
        }

        void LateUpdate()
        {
            if (ui == null) return;
            if (pill == null)
            {
                pill = ui.WaitPill;
                if (pill == null) return;
                group = pill.GetComponent<CanvasGroup>();
                if (group == null) group = pill.gameObject.AddComponent<CanvasGroup>();
                group.blocksRaycasts = false; group.interactable = false;
                label = pill.GetComponentInChildren<TMP_Text>(true);
            }

            bool on = pill.gameObject.activeInHierarchy;
            if (on && !wasOn)
            {
                // 등장: 톡 튀며
                seq?.Kill(); bumpTween?.Kill();
                pop = PopFrom; fade = 0f; bump = 0f;
                shownAt = Time.unscaledTime;
                seq = DOTween.Sequence().SetUpdate(true).SetLink(gameObject)
                    .Join(DOTween.To(() => pop, v => pop = v, 1f, PopTime).SetEase(Ease.OutBack, 2.4f))
                    .Join(DOTween.To(() => fade, v => fade = v, 1f, FadeTime).SetEase(Ease.OutQuad));
                lastText = label != null ? label.text : null;
            }
            wasOn = on;
            if (!on) return;

            // 인원 숫자가 바뀌면 한 번 더 톡
            if (label != null && label.text != lastText)
            {
                lastText = label.text;
                bumpTween?.Kill();
                bump = 1f;
                bumpTween = DOTween.To(() => bump, v => bump = v, 0f, BumpTime).SetEase(Ease.OutQuad).SetUpdate(true).SetLink(gameObject);
            }

            // 맥박은 등장 직후 0에서 시작하도록 등장 시각 기준
            float w = 0.5f - 0.5f * Mathf.Cos((Time.unscaledTime - shownAt) * PulseHz * Mathf.PI * 2f);
            float scale = pop * (1f + PulseScale * w) * (1f + BumpScale * Mathf.Sin(bump * Mathf.PI));
            pill.localScale = new Vector3(scale, scale, 1f);
            group.alpha = fade * (1f - PulseAlpha * w);
        }
    }
}
