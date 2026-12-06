using System.Collections.Generic;
using DG.Tweening;
using Unity.Cinemachine;
using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// 구출 상태 카메라 줌인 (연출 세션, 2026-12-06). 각 PC 로컬, timeScale 무관, 카메라 회전 입력은 그대로.
    /// 내 캐릭터가 구출을 기다리는 동안(가시나무에 묶임 = PlayerController.IsBound, 상어에 물림 = SharkAttackZone.LocalBitten)
    /// 내 화면만 FOV를 좁혀 캐릭터 쪽으로 당긴다. 파트너 화면은 그대로(구하러 움직여야 하므로).
    /// 풀리면(구출·사망·리스폰·끌려 들어감) 원래 FOV로 돌아온다.
    /// 플레이어 궤도 카메라(CameraRig, PlayerCameraController)에 실행 중 자동으로 붙는다.
    /// </summary>
    [DisallowMultipleComponent]
    public class RescueZoomFx : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() => FxAutoAttach.Register<PlayerCameraController, RescueZoomFx>();

        const float ZoomAmount = 0.22f;   // FOV를 22% 좁힘
        const float InTime = 0.35f, OutTime = 0.5f;
        const float ZoneRescan = 1f;

        CinemachineCamera vcam;
        float baseFov, k;
        bool zoomed, applied;
        Tween tween;
        readonly List<SharkAttackZone> sharks = new();
        float nextScan;

        void Awake() => vcam = GetComponent<CinemachineCamera>();

        void OnDisable()
        {
            tween?.Kill();
            if (vcam != null && applied) { var lens = vcam.Lens; lens.FieldOfView = baseFov; vcam.Lens = lens; }
            k = 0f; zoomed = false; applied = false;
        }

        void LateUpdate()
        {
            if (vcam == null) return;

            bool want = NeedsRescue();
            if (want != zoomed)
            {
                zoomed = want;
                tween?.Kill();
                tween = DOTween.To(() => k, v => k = v, want ? 1f : 0f, want ? InTime : OutTime)
                    .SetEase(want ? Ease.OutCubic : Ease.InOutSine).SetUpdate(true).SetLink(gameObject);
            }

            var lens = vcam.Lens;
            if (k <= 0f)
            {
                // 줌이 막 끝난 프레임: 원래 FOV로 정확히 되돌림
                if (applied) { lens.FieldOfView = baseFov; vcam.Lens = lens; applied = false; }
                baseFov = lens.FieldOfView; // 줌 아닐 때 기준값을 계속 갱신 (다른 곳에서 바꿔도 따라감)
                return;
            }
            lens.FieldOfView = baseFov * (1f - ZoomAmount * k);
            vcam.Lens = lens;
            applied = true;
        }

        bool NeedsRescue()
        {
            var all = PlayerController.All;
            for (int i = 0; i < all.Count; i++)
                if (all[i] != null && all[i].IsLocal && all[i].IsBound) return true;

            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + ZoneRescan;
                sharks.Clear();
                sharks.AddRange(FindObjectsByType<SharkAttackZone>(FindObjectsSortMode.None));
            }
            for (int i = 0; i < sharks.Count; i++)
                if (sharks[i] != null && sharks[i].isActiveAndEnabled && sharks[i].LocalBitten) return true;
            return false;
        }
    }
}
