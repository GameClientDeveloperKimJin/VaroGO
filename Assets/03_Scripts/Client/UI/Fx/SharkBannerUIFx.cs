using UnityEngine;

namespace VaroGO.Client.UI
{
    /// <summary>
    /// 청상아리 첫 진입 배너(SharkBannerUI) 연출. UI_SharkBanner 프리팹 루트에 붙인다. 로컬 연출, timeScale 무관.
    ///  - 등장: 띠가 가운데에서 좌우로 펼쳐짐(가로 0→1, 살짝 지나쳤다 자리잡음), 글자는 띠가 다 펼쳐질 즈음 나타남
    ///  - 유지: 띠가 아주 살짝 흔들림, 지느러미가 심장 박동처럼 맥박
    ///  - 사라짐: SharkBannerUI의 페이드 그대로 + 띠가 위아래로 살짝 접힘
    /// SharkBannerUI가 매 프레임 알파를 쓰므로, 이쪽은 LateUpdate에서 크기·위치만 덧씌운다. 시간은 Time.time 기준(SharkBannerUI와 같음).
    /// </summary>
    public class SharkBannerUIFx : MonoBehaviour
    {
        [SerializeField] float openTime = 0.35f;
        [SerializeField] float textDelay = 0.2f;
        [Tooltip("유지 중 흔들림 (px, 회전 도)")]
        [SerializeField] float shakePx = 2.5f;
        [SerializeField] float shakeDeg = 0.6f;
        [Tooltip("지느러미 맥박: 크기 폭, 초당 박동 수")]
        [SerializeField] float finPulse = 0.18f;
        [SerializeField] float finBeatsPerSec = 1.6f;
        [Tooltip("사라질 때 위아래로 접히는 시간 (SharkBannerUI fadeOut과 비슷하게)")]
        [SerializeField] float closeTime = 0.4f;

        RectTransform band, fin, text, warn;
        Vector2 bandPos;
        float shownAt = -1f;
        float duration = 3f;
        SharkBannerUI ui;

        void Awake() => ui = GetComponent<SharkBannerUI>();

        void LateUpdate()
        {
            if (band == null)
            {
                band = transform.Find("Band") as RectTransform;
                if (band == null) return;
                fin = band.Find("Fin") as RectTransform;
                text = band.Find("Text") as RectTransform;
                warn = band.Find("Warning") as RectTransform;
                bandPos = band.anchoredPosition;
            }
            if (ui != null) { shownAt = ui.ShownAt; duration = Mathf.Max(0.5f, ui.Duration); }
            else if (shownAt < 0f) shownAt = Time.time;

            float t = Time.time - shownAt;
            float open = Mathf.Clamp01(t / openTime);
            float sx = OutBack(open);
            float close = Mathf.Clamp01((t - (duration - closeTime)) / closeTime);
            float sy = 1f - close * close;
            band.localScale = new Vector3(sx, Mathf.Max(0.01f, sy), 1f);

            float tt = Mathf.Clamp01((t - textDelay) / 0.2f);
            float textScale = tt < 1f ? Mathf.Lerp(1.25f, 1f, tt) : 1f;
            // 띠 가로 크기에 끌려가지 않게 글자는 가로를 되돌린다 (등장 중 찌그러짐 방지)
            float inv = sx > 0.05f ? 1f / sx : 0f;
            if (text != null) text.localScale = new Vector3(inv * textScale * tt, textScale * tt, 1f);
            if (warn != null) warn.localScale = new Vector3(inv * tt, tt, 1f);

            if (open >= 1f && close <= 0f)
            {
                float n = Time.time * 9f;
                band.anchoredPosition = bandPos + new Vector2(Mathf.PerlinNoise(n, 0.3f) - 0.5f, Mathf.PerlinNoise(0.7f, n) - 0.5f) * (2f * shakePx);
                band.localRotation = Quaternion.Euler(0f, 0f, (Mathf.PerlinNoise(n * 0.5f, 5f) - 0.5f) * 2f * shakeDeg);
            }
            else
            {
                band.anchoredPosition = bandPos;
                band.localRotation = Quaternion.identity;
            }

            if (fin != null)
            {
                // 두 번 뛰는 심장 박동 (쿵-쿵 쉼)
                float beat = Mathf.Repeat(Time.time * finBeatsPerSec, 1f);
                float k = Mathf.Exp(-Mathf.Pow((beat - 0.08f) * 18f, 2f)) + 0.6f * Mathf.Exp(-Mathf.Pow((beat - 0.28f) * 18f, 2f));
                fin.localScale = new Vector3(inv, 1f, 1f) * (tt * (1f + finPulse * k));
            }
        }

        static float OutBack(float x)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
        }
    }
}
