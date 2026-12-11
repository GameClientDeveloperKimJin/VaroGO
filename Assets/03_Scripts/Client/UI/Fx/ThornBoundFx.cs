using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;

namespace VaroGO.Client
{
    // 가시 넝쿨에 묶였을 때 캐릭터 연출 (2026-12-11 KJ, 연출_목록 "가시 묶임 — 몸부림·찔림·풀림 진행").
    // - 찔림: 묶이는 순간 몸이 짧게 붉게 두 번 깜빡 (GimmickFxDirector.OnBound 파편·소리·흔들림은 그대로)
    // - 몸부림: 묶인 동안 보이는 모델만 좌우로 작게 버둥 (CharacterController·NetworkTransform은 안 건드림)
    // - 움찔: 파트너가 A/D를 누를 때마다(RescueProgressCount 증가) 몸이 한 번 크게 들썩 (덩굴 느슨함은 ThornVines)
    // 기절(IsStunned)도 내부적으로 묶임이라 반드시 제외. 각 PC 로컬, 네트워크 추가 없음.
    public class ThornBoundFx : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() => FxAutoAttach.Register<PlayerController, ThornBoundFx>();

        const float WiggleYaw = 7f, WiggleRoll = 5f, WiggleHz = 2.6f;
        const float KickYaw = 14f, KickRoll = 9f, KickTime = 0.35f;
        static readonly Color HurtColor = new Color(1f, 0.18f, 0.15f, 1f);
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int Shade1Id = Shader.PropertyToID("_1st_ShadeColor");
        static readonly int Shade2Id = Shader.PropertyToID("_2nd_ShadeColor");
        static readonly int[] TintIds = { BaseColorId, Shade1Id, Shade2Id };

        PlayerController pc;
        Transform visual;
        Quaternion appliedOffset = Quaternion.identity;
        bool thornBound;
        int lastCount;
        float amp, kick, kickSign = 1f, phase;
        Tween ampTween, kickTween, flashTween;
        MaterialPropertyBlock mpb;
        readonly List<(Renderer r, int index, Color[] baseColors)> tints = new();

        void Awake() => pc = GetComponent<PlayerController>();

        void OnDisable()
        {
            ampTween?.Kill(); kickTween?.Kill(); flashTween?.Kill();
            ClearOffset();
            ClearTint();
            thornBound = false; amp = 0f; kick = 0f;
        }

        void LateUpdate()
        {
            if (pc == null) return;
            bool now = pc.IsBound && !pc.IsStunned && !pc.IsDead;
            if (now && !thornBound) OnThornBound();
            else if (!now && thornBound) OnThornFreed();
            thornBound = now;

            if (now)
            {
                int count = pc.RescueProgressCount;
                if (count > lastCount) Kick();
                lastCount = count;
            }
            ApplyWiggle();
        }

        void OnThornBound()
        {
            lastCount = pc.RescueProgressCount;
            phase = Random.value * 10f;
            ampTween?.Kill();
            ampTween = DOTween.To(() => amp, v => amp = v, 1f, 0.25f).SetEase(Ease.OutQuad).SetLink(gameObject);
            Kick();
            HurtFlash();
        }

        void OnThornFreed()
        {
            ampTween?.Kill();
            ampTween = DOTween.To(() => amp, v => amp = v, 0f, 0.3f).SetEase(Ease.OutQuad).SetLink(gameObject);
        }

        // 누를 때마다 한쪽으로 크게 들썩 → 되돌아옴 (방향은 번갈아)
        void Kick()
        {
            kickSign = -kickSign;
            kickTween?.Kill();
            kick = 1f;
            kickTween = DOTween.To(() => kick, v => kick = v, 0f, KickTime).SetEase(Ease.OutElastic, 1f, 0.35f).SetLink(gameObject);
        }

        // ---------- 몸부림 (보이는 모델만) ----------
        void ApplyWiggle()
        {
            var v = Visual();
            if (v == null) return;
            // 지난 프레임에 더한 만큼 빼고 새로 더한다 → 다른 연출이 모델을 돌려도 섞인다
            v.localRotation = v.localRotation * Quaternion.Inverse(appliedOffset);
            appliedOffset = Quaternion.identity;
            if (amp <= 0.001f && Mathf.Abs(kick) <= 0.001f) return;

            phase += Time.deltaTime * WiggleHz * Mathf.PI * 2f;
            // 일정한 흔들림 대신 버둥거림: 두 주기를 섞고 가끔 세게
            float s = Mathf.Sin(phase) * 0.7f + Mathf.Sin(phase * 1.73f + 1.1f) * 0.3f;
            float burst = 0.75f + 0.25f * Mathf.Sin(phase * 0.37f);
            float yaw = (WiggleYaw * s * burst) * amp + KickYaw * kick * kickSign;
            float roll = (WiggleRoll * Mathf.Sin(phase * 1.31f + 0.6f) * burst) * amp + KickRoll * kick * kickSign;
            appliedOffset = Quaternion.Euler(0f, yaw, roll);
            v.localRotation = v.localRotation * appliedOffset;
        }

        void ClearOffset()
        {
            if (visual != null) visual.localRotation = visual.localRotation * Quaternion.Inverse(appliedOffset);
            appliedOffset = Quaternion.identity;
        }

        Transform Visual()
        {
            // 모델 교체(PlayerModelSwap) 대비: 꺼졌거나 바뀌면 다시 찾는다
            if (visual != null && visual.gameObject.activeInHierarchy) return visual;
            if (visual != null) ClearOffset();
            var anim = pc.GetComponentInChildren<Animator>(false);
            visual = anim != null && anim.transform != transform ? anim.transform : null;
            appliedOffset = Quaternion.identity;
            return visual;
        }

        // ---------- 찔림: 붉게 두 번 깜빡 ----------
        void HurtFlash()
        {
            CollectTints();
            if (tints.Count == 0) return;
            flashTween?.Kill();
            float k = 0f;
            var seq = DOTween.Sequence().SetLink(gameObject);
            seq.Append(DOTween.To(() => k, x => { k = x; SetTint(k); }, 0.85f, 0.05f));
            seq.Append(DOTween.To(() => k, x => { k = x; SetTint(k); }, 0.15f, 0.12f));
            seq.Append(DOTween.To(() => k, x => { k = x; SetTint(k); }, 0.65f, 0.05f));
            seq.Append(DOTween.To(() => k, x => { k = x; SetTint(k); }, 0f, 0.3f).SetEase(Ease.OutQuad));
            seq.OnComplete(ClearTint).OnKill(ClearTint);
            flashTween = seq;
        }

        void CollectTints()
        {
            tints.Clear();
            var v = Visual();
            var root = v != null ? v : transform;
            foreach (var r in root.GetComponentsInChildren<Renderer>(false))
            {
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null) continue;
                    var cols = new Color[TintIds.Length];
                    bool any = false;
                    for (int j = 0; j < TintIds.Length; j++)
                    {
                        if (m.HasProperty(TintIds[j])) { cols[j] = m.GetColor(TintIds[j]); any = true; }
                        else cols[j] = new Color(-1f, 0f, 0f, 0f); // 없음 표시
                    }
                    if (any) tints.Add((r, i, cols));
                }
            }
        }

        void SetTint(float k)
        {
            mpb ??= new MaterialPropertyBlock();
            foreach (var (r, index, cols) in tints)
            {
                if (r == null) continue;
                r.GetPropertyBlock(mpb, index);
                for (int j = 0; j < TintIds.Length; j++)
                {
                    if (cols[j].r < 0f) continue;
                    var c = Color.Lerp(cols[j], HurtColor, k); c.a = cols[j].a;
                    mpb.SetColor(TintIds[j], c);
                }
                r.SetPropertyBlock(mpb, index);
            }
        }

        void ClearTint()
        {
            foreach (var (r, index, _) in tints)
                if (r != null) r.SetPropertyBlock(null, index);
            tints.Clear();
        }
    }
}
