using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VaroGO.Client.UI
{
    /// <summary>
    /// 청상아리 물림 안내(SharkBiteUI) 연출. UI_SharkBite 프리팹 루트에 붙인다. 로컬 연출, timeScale 무관.
    ///  - 안내가 처음 뜰 때: 알약이 톡 튀어나옴
    ///  - 마지막 1초: 글자·게이지 붉게 점멸 + 알약 맥박
    ///  - 결과: "떼어냈다!" 통 튀어나옴 + 아이콘 회전 펀치 / "끌려갔다…" 좌우로 흔들리며 등장
    /// SharkBiteUI가 만든 자식(Pill, Pill/Icon, Pill/Text, Gauge, Gauge/Fill)을 이름으로 찾고,
    /// SharkBiteUI가 매 프레임 쓰는 값 위에 LateUpdate로 크기·알파만 덧씌운다.
    /// </summary>
    public class SharkBiteUIFx : MonoBehaviour
    {
        [SerializeField] float urgentSeconds = 1f;
        [SerializeField] float blinkHz = 6f;
        [Range(0f, 1f)]
        [SerializeField] float blinkMinAlpha = 0.25f;
        [SerializeField] float urgentPulse = 0.06f;

        [Header("등장")]
        [SerializeField] float popFrom = 0.7f;
        [SerializeField] float popTime = 0.25f;

        RectTransform pill, icon, gauge;
        TMP_Text label;
        Image fill;
        bool pillWasOn, resultWasOn;
        Tween pop, iconTween, shake;
        float popScale = 1f;

        void LateUpdate()
        {
            if (pill == null && !Find()) return;

            bool pillOn = pill.gameObject.activeSelf;
            bool gaugeOn = gauge != null && gauge.gameObject.activeSelf;
            bool resultOn = pillOn && !gaugeOn;

            if (pillOn && !pillWasOn) Pop(popFrom);
            if (resultOn && !resultWasOn) Result();
            pillWasOn = pillOn;
            resultWasOn = resultOn;
            if (!pillOn) return;

            // 마지막 1초 점멸: 지금 관련된 상어 구역에서 남은 시간을 읽는다
            float remain = gaugeOn ? Remaining() : 99f;
            bool urgent = gaugeOn && remain <= urgentSeconds;
            float scale = popScale;
            if (urgent)
            {
                float b = 0.5f + 0.5f * Mathf.Cos(Time.unscaledTime * blinkHz * Mathf.PI * 2f);
                float a = Mathf.Lerp(blinkMinAlpha, 1f, b);
                if (label != null) { var c = label.color; c.a = a; label.color = c; }
                if (fill != null) { var c = fill.color; c.a = a; fill.color = c; }
                scale *= 1f + urgentPulse * b;
            }
            pill.localScale = Vector3.one * scale;
        }

        bool Find()
        {
            pill = transform.Find("Pill") as RectTransform;
            if (pill == null) return false;
            icon = pill.Find("Icon") as RectTransform;
            label = pill.Find("Text") != null ? pill.Find("Text").GetComponent<TMP_Text>() : null;
            gauge = transform.Find("Gauge") as RectTransform;
            var f = gauge != null ? gauge.Find("Fill") : null;
            fill = f != null ? f.GetComponent<Image>() : null;
            return true;
        }

        float Remaining()
        {
            foreach (var z in FindObjectsByType<SharkAttackZone>(FindObjectsSortMode.None))
                if (z.LocalBitten || z.PartnerBitten || z.LocalCanHelp) return z.BiteRemaining;
            return 99f;
        }

        void Pop(float from)
        {
            pop?.Kill();
            popScale = from;
            pop = DOTween.To(() => popScale, v => popScale = v, 1f, popTime).SetEase(Ease.OutBack, 2f).SetUpdate(true).SetLink(gameObject);
        }

        void Result()
        {
            bool ok = Ok();
            Pop(ok ? 0.5f : 0.85f);
            iconTween?.Kill();
            shake?.Kill();
            if (icon != null)
            {
                icon.localRotation = Quaternion.identity;
                icon.localScale = Vector3.one;
                iconTween = ok
                    ? icon.DOPunchRotation(new Vector3(0f, 0f, 25f), 0.45f, 8, 0.6f).SetUpdate(true).SetLink(gameObject)
                    : icon.DOPunchScale(Vector3.one * 0.3f, 0.35f, 6, 0.5f).SetUpdate(true).SetLink(gameObject);
            }
            if (!ok)
            {
                var basePos = pill.anchoredPosition;
                shake = pill.DOShakeAnchorPos(0.4f, new Vector2(14f, 0f), 18, 0f, false, true).SetUpdate(true).SetLink(gameObject)
                    .OnKill(() => { if (pill != null) pill.anchoredPosition = basePos; });
            }
        }

        // 결과 문구 색으로 성공/실패 구분 (SharkBiteUI okColor=초록 계열, 실패=붉은 계열)
        bool Ok() => label != null && label.color.g > label.color.r;
    }
}
