using System.Collections;
using DG.Tweening;
using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// 로비 대기실 무대의 빈자리 포탈 연출. Slot_P1/Slot_P2 루트에 붙인다.
    /// - 대기 중: 포탈이 잔잔하게 돈다 (FX_Idle)
    /// - 입장 (2026-12-11 KJ "빨려 들어오는 느낌"): 포탈이 열리며 소용돌이가 빨라지고 입자가 가운데로 빨려 듦(모으기)
    ///   → 번쩍 + 짧은 카메라 흔들림 → 캐릭터가 소용돌이 가운데서 돌며 작게→크게 튀어나옴 → 착지 먼지·눌렸다 펴짐 → 포탈이 접히며 반짝 닫힘
    /// - 퇴장: 포탈이 열리고 소용돌이가 빨라짐 → 캐릭터가 살짝 웅크렸다 돌며 가운데로 빨려 들어감 → 번쩍 → 포탈 닫힘. 다시 대기 상태
    /// 사람 유무는 서버 RoomStageView가 Occupied/Empty를 켜고 끄는 것을 보고 판단한다(서버 코드 수정 없음). 각 PC 로컬 재생.
    /// Occupied가 꺼지면 캐릭터도 같이 꺼지므로, 퇴장 연출 동안만 CharacterAnchor를 슬롯 루트로 잠깐 옮긴다.
    /// 연출 도중 Occupied가 다시 바뀌면 중단하고 원위치(ResetAnchor) 후 새 연출을 시작한다.
    /// </summary>
    public class RoomStagePortal : MonoBehaviour
    {
        [SerializeField] GameObject occupied;
        [SerializeField] Transform characterAnchor;
        [Tooltip("LobbyPortal 프리팹 인스턴스 (Empty 밖, 슬롯 바로 아래)")]
        [SerializeField] Transform portal;

        [Header("연출")]
        [Tooltip("캐릭터가 나오기 시작하는 위치 (슬롯 기준, 포탈 면)")]
        [SerializeField] Vector3 portalLocalPos = new(0f, 0f, -0.9f);
        [Tooltip("소용돌이 가운데 높이 (포탈 면 기준, 캐릭터가 여기서 튀어나오고 여기로 빨려 듦)")]
        [SerializeField] float portalCenterHeight = 1.1f;
        [Tooltip("입장: 소용돌이가 빨라지며 입자를 모으는 시간")]
        [SerializeField] float enterChargeSeconds = 0.38f;
        [Tooltip("입장: 캐릭터가 튀어나와 자리에 닿기까지")]
        [SerializeField] float enterPopSeconds = 0.95f;
        [Tooltip("입장: 소용돌이 안쪽에서 처음 보일 때 크기 (원래 크기 대비)")]
        [SerializeField] float enterStartScale = 0.06f;
        [Tooltip("포탈 중심에서 앞쪽 소용돌이 면까지 거리 (m). 소용돌이가 거의 불투명이라 캐릭터는 이 면 바로 앞에서 작게 시작해야 보인다")]
        [SerializeField] float swirlFaceOffset = 0.38f;
        [Tooltip("퇴장: 캐릭터가 빨려 들어가는 시간")]
        [SerializeField] float leaveSuckSeconds = 0.55f;
        [SerializeField] float portalScaleSeconds = 0.25f;
        [Tooltip("입장 번쩍임 때 소용돌이·마법진 밝기 (기본 1)")]
        [SerializeField] float flashIntensity = 3f;
        [SerializeField] float flashSeconds = 0.3f;
        [Tooltip("모을 때 소용돌이 회전 배수")]
        [SerializeField] float chargeSpin = 7f;
        [Tooltip("번쩍일 때 카메라 흔들림 세기 (m, 0이면 끔)")]
        [SerializeField] float cameraShake = 0.06f;
        [Tooltip("입장·퇴장 때 포탈을 캐릭터 자리 뒤로 옮겨 연다 (대기 포탈은 자리 앞이라, 그대로 두면 캐릭터가 포탈 뒤에 가려진다)")]
        [SerializeField] bool portalBehindOnTransition = true;

        static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        static readonly int TimeOverrideId = Shader.PropertyToID("_TimeOverride");

        ParticleSystem fxIdle, fxFlash, fxSuck, dust, sparkle;
        Renderer[] glowRenderers, spinRenderers;
        float[] baseIntensity;
        MaterialPropertyBlock block;
        Light portalLight;
        float portalLightBase;

        Vector3 anchorLocalPos, anchorLocalScale;
        Quaternion anchorLocalRot;
        Vector3 portalScale;
        bool wasOccupied;
        Coroutine running;
        Tween shakeTween;

        // 소용돌이 회전: 셰이더 시간을 직접 굴려서 속도를 바꿔도 튀지 않게
        float swirlTime, spinMul = 1f;

        Vector3 PortalCenter => portal.localPosition + Vector3.up * portalCenterHeight;

        // 캐릭터 자리를 사이에 두고 대기 포탈 반대편 (같은 거리)
        Vector3 BehindPos
        {
            get
            {
                if (!portalBehindOnTransition) return portalLocalPos;
                var d = anchorLocalPos - portalLocalPos; d.y = 0f;
                return new Vector3(anchorLocalPos.x + d.x, portalLocalPos.y, anchorLocalPos.z + d.z);
            }
        }

        float PortalScale01 => portal.gameObject.activeSelf ? portal.localScale.x / Mathf.Max(0.0001f, portalScale.x) : 0f;

        // 떠 있는 포탈을 톡 접어 숨긴 뒤 새 자리로 옮긴다
        IEnumerator MovePortal(Vector3 to)
        {
            if ((portal.localPosition - to).sqrMagnitude < 0.0001f) yield break;
            float s0 = PortalScale01;
            if (s0 > 0.01f)
            {
                const float dur = 0.14f;
                for (float t = 0; t < dur; t += Time.deltaTime)
                {
                    SetPortalScale(s0 * (1f - InBack(t / dur, 1.2f)));
                    yield return null;
                }
            }
            ShowPortal(true, 0f);
            portal.localPosition = to;
        }

        IEnumerator OpenPortal(float dur, float overshoot)
        {
            ShowPortal(true, PortalScale01);
            float s0 = PortalScale01;
            if (s0 >= 0.99f) yield break;
            for (float t = 0; t < dur; t += Time.deltaTime)
            {
                SetPortalScale(Mathf.LerpUnclamped(s0, 1f, OutBack(t / dur, overshoot)));
                yield return null;
            }
            SetPortalScale(1f);
        }

        void Awake()
        {
            anchorLocalPos = characterAnchor.localPosition;
            anchorLocalRot = characterAnchor.localRotation;
            anchorLocalScale = characterAnchor.localScale;
            portal.localPosition = portalLocalPos;
            portalScale = portal.localScale;

            fxIdle = FindFx("FX_Idle");
            fxFlash = FindFx("FX_Flash");
            fxSuck = FindFx("FX_Suck");

            var front = portal.Find("Arch/Swirl_Front");
            var back = portal.Find("Arch/Swirl_Back");
            var circle = portal.Find("MagicCircle");
            Renderer R(Transform t) => t != null ? t.GetComponent<Renderer>() : null;
            glowRenderers = new[] { R(front), R(circle) };
            spinRenderers = new[] { R(front), R(back), R(circle) };
            baseIntensity = new float[glowRenderers.Length];
            for (int i = 0; i < glowRenderers.Length; i++)
            {
                var r = glowRenderers[i];
                baseIntensity[i] = r != null && r.sharedMaterial != null && r.sharedMaterial.HasProperty(IntensityId) ? r.sharedMaterial.GetFloat(IntensityId) : 1f;
            }
            block = new MaterialPropertyBlock();
            var lt = portal.Find("PortalLight");
            portalLight = lt != null ? lt.GetComponent<Light>() : null;
            if (portalLight != null) portalLightBase = portalLight.intensity;

            swirlTime = Time.time;
            wasOccupied = occupied.activeSelf;
            ShowPortal(!wasOccupied, 1f);
        }

        void OnDisable()
        {
            StopAllCoroutines(); running = null;
            KillShake();
            ResetAnchor();
            if (portal != null) portal.localPosition = portalLocalPos;
        }

        ParticleSystem FindFx(string name)
        {
            var t = portal.Find(name);
            return t != null ? t.GetComponent<ParticleSystem>() : null;
        }

        // RoomStageView(Update)가 Occupied를 바꾼 뒤에 본다
        void LateUpdate()
        {
            if (portal.gameObject.activeInHierarchy)
            {
                swirlTime += Time.deltaTime * spinMul;
                SetSpinTime(swirlTime);
            }

            bool now = occupied.activeSelf;
            if (now == wasOccupied) return;
            wasOccupied = now;
            // 번쩍임 등 곁가지 코루틴까지 같이 멈춘다
            if (running != null) { StopAllCoroutines(); KillShake(); ResetAnchor(); }
            running = StartCoroutine(now ? Enter() : Leave());
        }

        // ---------- 입장 ----------
        IEnumerator Enter()
        {
            // 캐릭터는 튀어나올 때까지 숨김
            characterAnchor.localScale = Vector3.one * 0.0001f;

            // 0) 대기 포탈을 접고 캐릭터 자리 뒤에서 톡 열림 (캐릭터가 카메라 쪽으로 튀어나오게)
            yield return MovePortal(BehindPos);
            yield return OpenPortal(portalScaleSeconds * 0.8f, 1.8f);

            // 1) 모으기: 소용돌이 가속·확대, 입자가 가운데로 빨려 듦
            SystemAudio.Once("sfx_lob_portal_open", 0.8f, 0.5f);
            if (fxSuck != null) fxSuck.Play(true);
            for (float t = 0; t < enterChargeSeconds; t += Time.deltaTime)
            {
                float k = Mathf.Clamp01(t / enterChargeSeconds);
                float e = k * k;
                spinMul = Mathf.Lerp(1f, chargeSpin, e);
                SetPortalScale(1f + 0.14f * e + 0.02f * Mathf.Sin(t * 60f) * k);
                SetIntensity(0.45f * e);
                SetLight(1f + 1.5f * e);
                yield return null;
            }

            // 2) 번쩍 + 짧은 카메라 흔들림
            SystemAudio.Once("sfx_lob_partner_join", 0.9f, 0.5f);
            if (fxFlash != null) fxFlash.Play(true);
            Shake();
            StartCoroutine(Flash());

            // 3) 소용돌이 안쪽 깊은 곳에 아주 작게 보임 → 빨려 드는 듯 돌며 점점 커지고 → 포탈 면을 지나 제자리로 (2026-12-11 KJ)
            //    앞 40%는 포탈 안에서 거의 제자리로 커지기만, 뒤 60%에 앞으로 나와 자리에 닿는다. 크기는 끝에 살짝 넘쳤다 돌아옴
            Vector3 away = BehindPos - anchorLocalPos; away.y = 0f;
            away = away.sqrMagnitude > 0.0001f ? away.normalized : Vector3.zero;
            Vector3 from = PortalCenter - away * (swirlFaceOffset + 0.04f);  // 소용돌이 면 바로 앞 = 안쪽 깊은 곳처럼 보임
            Vector3 face = PortalCenter - away * (swirlFaceOffset + 0.3f);
            float spinTotal = 900f;
            for (float t = 0; t < enterPopSeconds; t += Time.deltaTime)
            {
                float k = Mathf.Clamp01(t / enterPopSeconds);
                Vector3 p;
                if (k < 0.4f)
                {
                    float u = k / 0.4f;
                    p = Vector3.Lerp(from, face, u * u);
                }
                else
                {
                    float u = (k - 0.4f) / 0.6f;
                    float move = 1f - (1f - u) * (1f - u) * (1f - u); // OutCubic
                    p = Vector3.Lerp(face, anchorLocalPos, move);
                    p.y += Mathf.Sin(u * Mathf.PI) * 0.3f;            // 작은 포물선
                }
                characterAnchor.localPosition = p;
                // 작게 → 크게: 처음엔 천천히(안쪽에서 작게 보이는 시간), 나올 때 확 커지고 끝에 살짝 넘침
                float g = k < 0.4f ? Mathf.Lerp(enterStartScale, 0.35f, (k / 0.4f) * (k / 0.4f))
                                   : Mathf.LerpUnclamped(0.35f, 1f, OutBack((k - 0.4f) / 0.6f, 1.7f));
                characterAnchor.localScale = anchorLocalScale * Mathf.Max(0.0001f, g);
                // 빨려 드는 듯한 회전: 처음 빠르게, 자리에 가까울수록 느려져 정면에서 멈춤
                float spinLeft = (1f - k) * (1f - k);
                characterAnchor.localRotation = anchorLocalRot * Quaternion.Euler(0f, spinTotal * spinLeft, 0f);
                spinMul = Mathf.Lerp(chargeSpin, 2.5f, k);
                SetPortalScale(1.14f - 0.1f * k);
                yield return null;
            }
            characterAnchor.localPosition = anchorLocalPos;
            characterAnchor.localRotation = anchorLocalRot;

            // 4) 착지: 먼지 + 눌렸다 펴짐 (그 사이 포탈 닫기 시작)
            Dust(anchorLocalPos);
            const float land = 0.32f;
            for (float t = 0; t < land; t += Time.deltaTime)
            {
                float k = Mathf.Clamp01(t / land);
                // 눌림(0.78) → 늘어남(1.08) → 제자리, 점점 잦아듦
                float sq = Mathf.Sin(k * Mathf.PI * 2.2f) * (1f - k) * -0.22f;
                characterAnchor.localScale = Vector3.Scale(anchorLocalScale, new Vector3(1f - sq * 0.7f, 1f + sq, 1f - sq * 0.7f));
                yield return null;
            }
            ResetAnchor();
            yield return ClosePortal(0f);
            running = null;
        }

        // 5) 포탈이 살짝 부풀었다가 안으로 접히며 반짝 팡 닫힘
        IEnumerator ClosePortal(float delay)
        {
            if (delay > 0f) yield return new WaitForSeconds(delay);
            float s0 = portal.localScale.x / Mathf.Max(0.0001f, portalScale.x);
            const float swell = 0.08f;
            for (float t = 0; t < swell; t += Time.deltaTime)
            {
                SetPortalScale(Mathf.Lerp(s0, 1.12f, t / swell));
                yield return null;
            }
            float dur = portalScaleSeconds;
            for (float t = 0; t < dur; t += Time.deltaTime)
            {
                float k = Mathf.Clamp01(t / dur);
                SetPortalScale(1.12f * (1f - InBack(k, 1.6f)));
                spinMul = Mathf.Lerp(2.5f, 9f, k);
                SetIntensity(0.6f * k);
                yield return null;
            }
            Sparkle(PortalCenter);
            spinMul = 1f;
            SetIntensity(0f);
            SetLight(1f);
            ShowPortal(false, 0f);
            portal.localPosition = portalLocalPos;
        }

        // ---------- 퇴장 ----------
        IEnumerator Leave()
        {
            // Occupied가 꺼져도 캐릭터가 보이도록 연출 동안만 슬롯 루트로 옮긴다
            characterAnchor.SetParent(transform, true);
            SystemAudio.Once("sfx_lob_partner_leave", 0.9f, 0.5f);
            ShowPortal(true, 0f);
            portal.localPosition = BehindPos;
            for (float t = 0; t < portalScaleSeconds; t += Time.deltaTime)
            {
                float k = Mathf.Clamp01(t / portalScaleSeconds);
                SetPortalScale(OutBack(k, 1.8f));
                spinMul = Mathf.Lerp(1f, chargeSpin * 0.6f, k);
                yield return null;
            }
            SetPortalScale(1f);
            if (fxSuck != null) fxSuck.Play(true);

            Vector3 start = characterAnchor.localPosition;
            Vector3 startScale = characterAnchor.localScale;
            Quaternion startRot = characterAnchor.localRotation;

            // 웅크림 (빨려 가기 전 버팀)
            const float brace = 0.12f;
            for (float t = 0; t < brace; t += Time.deltaTime)
            {
                float k = Mathf.Sin(Mathf.Clamp01(t / brace) * Mathf.PI * 0.5f);
                characterAnchor.localScale = Vector3.Scale(startScale, new Vector3(1f + 0.12f * k, 1f - 0.16f * k, 1f + 0.12f * k));
                yield return null;
            }

            // 돌며 소용돌이 가운데로 빨려 들어감 (늘어났다가 작아짐)
            Vector3 to = PortalCenter;
            float angle = 0f;
            for (float t = 0; t < leaveSuckSeconds; t += Time.deltaTime)
            {
                float k = Mathf.Clamp01(t / leaveSuckSeconds);
                float e = k * k * k;
                characterAnchor.localPosition = Vector3.Lerp(start, to, e) + Vector3.up * Mathf.Sin(k * Mathf.PI) * 0.15f;
                float shrink = 1f - InBack(k, 1.4f);
                float stretch = 1f + 0.35f * Mathf.Sin(k * Mathf.PI);
                characterAnchor.localScale = Vector3.Scale(startScale, new Vector3(1f / stretch, stretch, 1f / stretch)) * Mathf.Max(0.0001f, shrink);
                angle += Mathf.Lerp(180f, 1300f, k) * Time.deltaTime;
                characterAnchor.localRotation = startRot * Quaternion.Euler(0f, angle, 0f);
                spinMul = Mathf.Lerp(chargeSpin * 0.6f, chargeSpin * 1.4f, k);
                SetIntensity(0.5f * k);
                SetLight(1f + 1.2f * k);
                yield return null;
            }
            characterAnchor.localScale = Vector3.one * 0.0001f;

            // 삼킴 번쩍 → 닫힘
            if (fxFlash != null) fxFlash.Play(true);
            Shake(0.6f);
            Sparkle(PortalCenter);
            StartCoroutine(Flash());
            ResetAnchor();
            // 빈자리 대기 포탈로 돌아감: 뒤 포탈은 접히고, 원래 자리(앞)에서 다시 열려 잔잔하게
            yield return new WaitForSeconds(0.15f);
            yield return MovePortal(portalLocalPos);
            spinMul = 1f;
            yield return OpenPortal(portalScaleSeconds, 1.4f);
            running = null;
        }

        IEnumerator Flash()
        {
            for (float t = 0; t < flashSeconds; t += Time.deltaTime)
            {
                // 빠르게 최대 → 천천히 0
                float k = Mathf.Clamp01(t / flashSeconds);
                float v = k < 0.2f ? k / 0.2f : 1f - (k - 0.2f) / 0.8f;
                SetIntensity(v);
                SetLight(1f + 3f * v);
                yield return null;
            }
            SetIntensity(0f);
            SetLight(1f);
        }

        void Shake(float mul = 1f)
        {
            if (cameraShake <= 0f) return;
            var cam = Camera.main;
            if (cam == null) return;
            KillShake();
            shakeTween = cam.transform.DOShakePosition(0.22f, cameraShake * mul, 30, 90f, false, true).SetLink(cam.gameObject);
        }

        void KillShake()
        {
            // 흔들다 끊어도 카메라가 원래 자리로 돌아오게 끝까지 감는다
            if (shakeTween != null && shakeTween.IsActive()) shakeTween.Complete();
            shakeTween = null;
        }

        void SetIntensity(float boost01)
        {
            for (int i = 0; i < glowRenderers.Length; i++)
            {
                var r = glowRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(block);
                block.SetFloat(IntensityId, Mathf.Lerp(baseIntensity[i], flashIntensity, boost01));
                r.SetPropertyBlock(block);
            }
        }

        void SetSpinTime(float t)
        {
            foreach (var r in spinRenderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(block);
                block.SetFloat(TimeOverrideId, t);
                r.SetPropertyBlock(block);
            }
        }

        void SetLight(float mul)
        {
            if (portalLight != null) portalLight.intensity = portalLightBase * mul;
        }

        // 캐릭터를 Occupied 아래 원래 자리로 되돌린다
        void ResetAnchor()
        {
            if (characterAnchor.parent != occupied.transform) characterAnchor.SetParent(occupied.transform, false);
            characterAnchor.localPosition = anchorLocalPos;
            characterAnchor.localRotation = anchorLocalRot;
            characterAnchor.localScale = anchorLocalScale;
            spinMul = 1f;
            SetIntensity(0f);
            SetLight(1f);
        }

        void ShowPortal(bool on, float scale01)
        {
            if (portal.gameObject.activeSelf != on) portal.gameObject.SetActive(on);
            if (!on) return;
            SetPortalScale(scale01);
            if (fxIdle != null && !fxIdle.isPlaying) fxIdle.Play(true);
        }

        void SetPortalScale(float k) => portal.localScale = portalScale * Mathf.Max(0.0001f, k);

        static float OutBack(float x, float s)
        {
            x = Mathf.Clamp01(x) - 1f;
            return x * x * ((s + 1f) * x + s) + 1f;
        }

        static float InBack(float x, float s)
        {
            x = Mathf.Clamp01(x);
            return x * x * ((s + 1f) * x - s);
        }

        // ---------- 착지 먼지 · 닫힐 때 반짝 (코드로 만든 작은 파티클) ----------
        void Dust(Vector3 localPos)
        {
            dust ??= MakePs("PortalLandDust (fx)", false, new Color(0.85f, 0.82f, 0.75f, 0.55f));
            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            Vector3 c = transform.TransformPoint(localPos) + Vector3.up * 0.05f;
            for (int i = 0; i < 14; i++)
            {
                float a = i / 14f * Mathf.PI * 2f + Random.Range(-0.2f, 0.2f);
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                ep.position = c + d * 0.25f;
                ep.velocity = d * Random.Range(1.2f, 2.2f) + Vector3.up * Random.Range(0.2f, 0.6f);
                ep.startSize = Random.Range(0.25f, 0.45f);
                ep.startLifetime = Random.Range(0.45f, 0.7f);
                dust.Emit(ep, 1);
            }
        }

        void Sparkle(Vector3 localPos)
        {
            sparkle ??= MakePs("PortalCloseSparkle (fx)", true, new Color(0.7f, 1f, 1f, 1f));
            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            Vector3 c = transform.TransformPoint(localPos);
            for (int i = 0; i < 18; i++)
            {
                ep.position = c;
                ep.velocity = Random.onUnitSphere * Random.Range(1.5f, 3.2f);
                ep.startSize = Random.Range(0.06f, 0.14f);
                ep.startLifetime = Random.Range(0.3f, 0.55f);
                sparkle.Emit(ep, 1);
            }
            ep.velocity = Vector3.zero;
            ep.startSize = 1.1f; ep.startLifetime = 0.22f;
            sparkle.Emit(ep, 1); // 가운데 팡
        }

        ParticleSystem MakePs(string name, bool additive, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var p = go.AddComponent<ParticleSystem>();
            p.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = p.main;
            main.playOnAwake = false; main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f; main.maxParticles = 200;
            main.startColor = color;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            var em = p.emission; em.enabled = false;
            var sh = p.shape; sh.enabled = false;
            var lv = p.limitVelocityOverLifetime; lv.enabled = true; lv.limit = 0f; lv.dampen = additive ? 0.08f : 0.12f;
            var sz = p.sizeOverLifetime; sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, additive
                ? new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f))
                : new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(0.3f, 1f), new Keyframe(1f, 1.3f)));
            var col = p.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.4f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.sharedMaterial = SoftMat(additive);
            p.Play();
            return p;
        }

        static Texture2D softTex;
        static Material SoftMat(bool additive)
        {
            if (softTex == null)
            {
                const int n = 64;
                softTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "PortalSoft (runtime)" };
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                        float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                        softTex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                    }
                softTex.Apply();
            }
            var m = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")) { name = additive ? "PortalSparkle (runtime)" : "PortalDust (runtime)" };
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", additive ? 2f : 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            m.SetTexture("_BaseMap", softTex);
            return m;
        }
    }
}
