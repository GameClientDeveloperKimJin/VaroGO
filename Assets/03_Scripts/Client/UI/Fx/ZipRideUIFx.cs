using DG.Tweening;
using UnityEngine;

namespace VaroGO.Client.UI
{
    /// <summary>
    /// 줄 활강 주행 UI(ZipRideUI) 연출. UI_ZipRide 프리팹 루트에 붙인다. 로컬 연출, timeScale 무관.
    ///  - 흔들기 패널이 켜질 때 톡 튀어나옴
    ///  - "피했다!"·"털어냄" 팝이 뜰 때(PopShown) 흔들기 패널이 통 튐 = 두 사람이 잘 흔들었다는 칭찬 (팝 자체는 ZipRideUI가 움직이므로 건드리지 않음)
    ///    (2026-12-04 규칙 변경: 방어수 E 쳐내기 → 두 사람 A/D 흔들기. 흔들기 소리·카메라는 GimmickFxDirector)
    ///  - 맞았을 때(HitFlash 켜짐) 하트가 흔들리고 흔들기 패널이 움찔 (조타수 폐지 2026-12-04)
    /// ZipRideUI가 패널 위치를 매 프레임 쓰므로 크기·회전만 건드린다.
    /// </summary>
    [RequireComponent(typeof(ZipRideUI))]
    public class ZipRideUIFx : MonoBehaviour
    {
        [SerializeField] float panelPopFrom = 0.7f;
        [SerializeField] float panelPopTime = 0.25f;
        [Tooltip("피했다·털어냄 팝 때 흔들기 패널이 튀는 크기 (이름은 예전 그대로 — 바꾸면 저장값이 사라짐)")]
        [SerializeField] float repelPunch = 0.15f;
        [SerializeField] float hitShakeDeg = 14f;
        [SerializeField] float hitTime = 0.4f;

        ZipRideUI ui;
        Transform hitFlash;
        bool swingWas, hitWas;

        void Awake() => ui = GetComponent<ZipRideUI>();

        void OnEnable()
        {
            if (ui != null) ui.PopShown += OnPop;
        }

        void OnDisable()
        {
            if (ui != null) ui.PopShown -= OnPop;
            Reset(ui != null ? ui.SwingPanel : null);
            Reset(ui != null ? ui.HeartRoot : null);
        }

        static void Reset(Transform t)
        {
            if (t == null) return;
            DOTween.Kill(t);
            t.localScale = Vector3.one;
            t.localRotation = Quaternion.identity;
        }

        void OnPop(RectTransform _)
        {
            Punch(ui.SwingPanel, repelPunch);
        }

        void LateUpdate()
        {
            if (ui == null) return;
            Appear(ui.SwingPanel, ref swingWas);

            if (hitFlash == null) hitFlash = transform.Find("HitFlash");
            bool hit = hitFlash != null && hitFlash.gameObject.activeInHierarchy;
            if (hit && !hitWas) OnHit();
            hitWas = hit;
        }

        void Appear(RectTransform panel, ref bool was)
        {
            if (panel == null) return;
            bool on = panel.gameObject.activeInHierarchy;
            if (on && !was)
            {
                DOTween.Kill(panel);
                panel.localScale = Vector3.one * panelPopFrom;
                panel.DOScale(1f, panelPopTime).SetEase(Ease.OutBack, 2f).SetUpdate(true).SetLink(panel.gameObject).SetTarget(panel);
            }
            was = on;
        }

        void OnHit()
        {
            var hearts = ui.HeartRoot;
            if (hearts != null && hearts.gameObject.activeInHierarchy)
            {
                DOTween.Kill(hearts);
                hearts.localRotation = Quaternion.identity;
                hearts.localScale = Vector3.one;
                hearts.DOShakeRotation(hitTime, new Vector3(0f, 0f, hitShakeDeg), 20, 0f).SetUpdate(true).SetLink(hearts.gameObject).SetTarget(hearts)
                    .OnKill(() => { if (hearts != null) hearts.localRotation = Quaternion.identity; });
                hearts.DOPunchScale(Vector3.one * 0.2f, hitTime, 8, 0.6f).SetUpdate(true).SetLink(hearts.gameObject).SetTarget(hearts);
            }
            Punch(ui.SwingPanel, -0.08f);
        }

        static void Punch(RectTransform t, float amount)
        {
            if (t == null || !t.gameObject.activeInHierarchy) return;
            DOTween.Kill(t);
            t.localScale = Vector3.one;
            t.DOPunchScale(Vector3.one * amount, 0.3f, 6, 0.6f).SetUpdate(true).SetLink(t.gameObject).SetTarget(t)
                .OnKill(() => { if (t != null) t.localScale = Vector3.one; });
        }
    }
}
