using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // P18: 돌멩이에 맞으면 드러나는 숨겨진 발판. 반투명으로 나타나 서서히 불투명해지고, 일정 시간 뒤 사라진다.
    // 켜짐/꺼짐은 같은 GameObject의 LocalSwitchState(온라인: NetSwitchState)에 맡긴다 → 두 PC가 같은 상태.
    // 보이는 시간 = LocalSwitchState의 autoOffSeconds (0이면 한 번 드러나면 계속 보임).
    // 재질은 투명(Transparent) URP 재질이어야 서서히 나타난다 (예: 04_Resources/Material/Client/Level/RevealablePlatform_Transparent)
    [RequireComponent(typeof(LocalSwitchState))]
    public class RevealablePlatform : MonoBehaviour
    {
        [Tooltip("숨어 있을 때 투명도. 0 = 완전히 안 보임, 0.1 = 아주 희미하게 힌트")]
        [SerializeField, Range(0f, 1f)] float hiddenAlpha = 0f;
        [Header("힌트 (한 사람에게만 희미하게, 협동)")]
        [Tooltip("숨어 있을 때 이 역할의 화면에만 희미하게 보인다 → 그 사람이 파트너에게 위치를 알려 주고, 파트너가 돌을 던진다. None = 힌트 없음")]
        [SerializeField] PlayerRole hintRole = PlayerRole.B_Blue;
        [Tooltip("힌트 투명도 (힌트 역할 화면에서 숨어 있을 때)")]
        [SerializeField, Range(0f, 1f)] float hintAlpha = 0.18f;
        [Tooltip("힌트가 천천히 숨 쉬듯 깜빡이는 폭 (0 = 고정)")]
        [SerializeField, Range(0f, 1f)] float hintPulse = 0.35f;

        /// <summary>숨어 있을 때 힌트를 보는 역할 (UI·연출용)</summary>
        public PlayerRole HintRole => hintRole;
        /// <summary>이 PC 화면에서 지금 힌트가 보이는가</summary>
        public bool HintVisibleToLocal => hintRole != PlayerRole.None && (SwitchStates.LocalRole == hintRole || MagicVisibility.DebugShowAll || (hintRenderers != null && TeamView.SpectatorView)) && !(State != null && State.IsOn);

        /// <summary>힌트 그래픽이 들어갈 레이어 (힌트 복제 메시가 없으면 -1). 힌트 반짝이 이펙트도 이 레이어로</summary>
        public int HintLayer => hintRenderers != null ? TeamView.LayerFor(hintRole) : -1;

        // 숨어 있을 때 이 PC에서 쓸 투명도: 힌트 역할이면 희미하게(천천히 깜빡임), 아니면 hiddenAlpha
        // 레이어 방식(멀티뷰): 원본은 역할과 상관없이 hiddenAlpha, 힌트는 힌트 역할 레이어의 복제 메시(hintRenderers)가 따로 그린다
        float HiddenAlphaNow
        {
            get
            {
                if (hintRenderers != null) return hiddenAlpha;
                if (hintRole == PlayerRole.None || !(SwitchStates.LocalRole == hintRole || MagicVisibility.DebugShowAll)) return hiddenAlpha;
                return Mathf.Max(hiddenAlpha, HintPulseAlpha);
            }
        }

        float HintPulseAlpha => hintAlpha * (1f - hintPulse * (0.5f + 0.5f * Mathf.Sin(Time.time * 2.2f + transform.position.x)));

        Renderer[] hintRenderers; // 힌트 전용 복제 메시 (VisRed/VisBlue). null이면 예전 방식
        float hintShown = -1f;
        [Tooltip("맞은 순간 투명도 (반투명)")]
        [SerializeField, Range(0f, 1f)] float revealAlpha = 0.35f;
        [Tooltip("반투명 → 불투명까지 걸리는 시간 (초)")]
        [SerializeField] float fadeInTime = 0.6f;
        [Tooltip("사라질 때 걸리는 시간 (초). 보이는 시간이 끝나기 이 시간 전부터 흐려진다")]
        [SerializeField] float fadeOutTime = 0.8f;
        [Tooltip("켜면 숨어 있어도 밟을 수 있다 (보이지 않는 발판). 끄면 드러났을 때만 밟힌다")]
        [SerializeField] bool solidWhenHidden = false;
        [Header("밟고 있는 동안 유지 (2026-12-07 KJ)")]
        [Tooltip("(보이는 시간이 있는 발판만) 켜면 드러난 발판 위에 누구든 서 있는 동안은 시간이 지나도 사라지지 않고, 서 있던 사람이 모두 내려오면 바로 사라진다. 아무도 안 밟은 발판은 원래 시간대로 사라진다")]
        [SerializeField] bool holdWhileStood = true;
        [Tooltip("발판 윗면에서 이 높이(m)까지는 '위에 있음'으로 본다 (제자리 점프 중에도 유지)")]
        [SerializeField, Min(0.5f)] float standHeight = 3f;
        [Tooltip("돌을 발판 위에 놓아 두면 사람이 없어도 계속 보인다 (돌을 집어 들면 꺼짐, 2026-12-11)")]
        [SerializeField] bool stoneHolds = true;
        [Tooltip("돌 중심이 발판 윗면에서 이 높이(m) 안이면 '놓여 있음'")]
        [SerializeField, Min(0.2f)] float stoneHeight = 1f;
        [Tooltip("서 있는 동안 켜짐 시간을 다시 채우는 간격 (초). 보이는 시간보다 짧아야 한다")]
        [SerializeField, Min(0.1f)] float refreshInterval = 0.5f;
        [Tooltip("발판을 벗어나고 이 시간(초) 뒤에 사라진다 (가장자리에서 흔들릴 때 깜빡임 방지)")]
        [SerializeField, Min(0f)] float leaveGrace = 0.15f;
        [Tooltip("모양을 그리는 렌더러. 비우면 자식 전체")]
        [SerializeField] Renderer[] renderers;
        [Tooltip("밟는 콜라이더. 비우면 자식 전체 (트리거 제외)")]
        [SerializeField] Collider[] colliders;

        const float SolidAlpha = 0.3f; // 꺼진 뒤 사라지는 중에도 이 투명도보다 진하면 밟힌다

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        ISwitchState state;
        ISwitchDetails details;
        bool subscribed;
        MaterialPropertyBlock mpb;
        Color[] baseColors;
        float alpha = -1f;
        bool solid = true;
        float offSince;
        float offAlpha;
        bool localWasOn;
        float lastRefresh = float.NegativeInfinity;
        float leftAt = -1f;

        public bool Revealed => State != null && State.IsOn;

        ISwitchState State
        {
            get
            {
                if (state == null)
                {
                    state = SwitchStates.Resolve(gameObject, null, this);
                    details = state as ISwitchDetails;
                    if (state != null && !subscribed)
                    {
                        state.Changed += OnChanged;
                        subscribed = true;
                    }
                }
                return state;
            }
        }

        void Awake()
        {
            if (renderers == null || renderers.Length == 0) renderers = GetComponentsInChildren<Renderer>(true);
            if (colliders == null || colliders.Length == 0)
            {
                var found = GetComponentsInChildren<Collider>(true);
                var list = new System.Collections.Generic.List<Collider>();
                foreach (var c in found) if (!c.isTrigger) list.Add(c);
                colliders = list.ToArray();
            }
            mpb = new MaterialPropertyBlock();
            baseColors = new Color[renderers.Length];
            for (int i = 0; i < renderers.Length; i++)
            {
                var m = renderers[i] != null ? renderers[i].sharedMaterial : null;
                baseColors[i] = m == null ? Color.white : m.HasProperty(BaseColorId) ? m.GetColor(BaseColorId) : m.HasProperty(ColorId) ? m.GetColor(ColorId) : Color.white;
            }
            SetupHintLayer();
        }

        // 힌트(숨은 발판이 한쪽 팀에게만 희미하게 보임)를 힌트 역할 레이어의 복제 메시로 분리한다.
        // 하나라도 복제 못 하면(MeshRenderer가 아님) 전부 예전 방식으로 둔다
        void SetupHintLayer()
        {
            int layer = TeamView.LayerFor(hintRole);
            if (layer < 0 || renderers.Length == 0) return;
            foreach (var r in renderers) if (r != null && (!(r is MeshRenderer) || r.GetComponent<MeshFilter>() == null)) return;
            var list = new System.Collections.Generic.List<Renderer>();
            foreach (var r in renderers)
            {
                if (r == null) { list.Add(null); continue; }
                var copy = TeamView.MakeProxy(r, layer, "(Hint)", disableSource: false);
                copy.enabled = false;
                list.Add(copy);
            }
            hintRenderers = list.ToArray();
        }

        void SetHintAlpha(float a)
        {
            if (hintRenderers == null || Mathf.Abs(a - hintShown) < 0.002f) return;
            hintShown = a;
            ApplyAlpha(hintRenderers, a);
        }

        void OnEnable() => GameServices.Registered += ResetState;

        void OnDisable()
        {
            GameServices.Registered -= ResetState;
            ResetState();
        }

        void ResetState()
        {
            if (state != null && subscribed) state.Changed -= OnChanged;
            state = null;
            details = null;
            subscribed = false;
        }

        // 돌멩이가 맞으면 권한 PC에서 호출. 이미 보이는 중이면 시간이 다시 채워진다
        public void Reveal(PlayerRole by) => State?.RequestSet(true, by);

        void OnChanged(bool on)
        {
            if (!on)
            {
                offSince = Time.time;
                offAlpha = Mathf.Max(alpha, 0f);
            }
        }

        void Update()
        {
            var s = State;
            float hidden = HiddenAlphaNow;
            float target;
            if (s != null && s.IsOn)
            {
                float elapsed = details != null ? (float)(SwitchStates.Now - details.LastOnTime) : fadeInTime;
                target = Mathf.Lerp(revealAlpha, 1f, fadeInTime > 0f ? Mathf.Clamp01(elapsed / fadeInTime) : 1f);
                target = Mathf.Max(target, Mathf.Min(1f, alpha + (fadeInTime > 0f ? Time.deltaTime * (1f - revealAlpha) / fadeInTime : 1f))); // 켜짐 시간을 다시 채워도(밟고 있는 동안) 나타나는 연출이 처음부터 되풀이되며 깜빡이지 않게
                float duration = details != null ? details.AutoOffSeconds : 0f;
                if (duration > 0f && fadeOutTime > 0f)
                {
                    float remaining = duration - elapsed;
                    if (remaining < fadeOutTime) target = Mathf.Min(target, Mathf.Lerp(hidden, 1f, Mathf.Clamp01(remaining / fadeOutTime)));
                }
            }
            else
            {
                // 시간이 다 되기 전에 꺼진 경우(구역 리셋 등)도 부드럽게 사라진다
                float k = fadeOutTime > 0f ? Mathf.Clamp01((Time.time - offSince) / fadeOutTime) : 1f;
                target = alpha < 0f ? hidden : Mathf.Lerp(offAlpha, hidden, k);
                if (alpha >= 0f && alpha <= hidden + 0.05f) target = hidden; // 힌트 깜빡임은 바로 따라감
            }
            SetAlpha(target);
            // 힌트 복제 메시: 숨어 있고 본 발판이 거의 안 보일 때만 (드러나는 동안 겹쳐 그려지지 않게)
            if (hintRenderers != null)
                SetHintAlpha(s != null && s.IsOn ? 0f : Mathf.Max(0f, HintPulseAlpha - Mathf.Max(alpha, 0f)));
            // 눈에 보이는 동안은 밟힌다: 꺼진 뒤 흐려지는 동안에도 또렷이 보이면 통과시키지 않는다 (2026-12-13 KJ)
            bool stillVisible = alpha > Mathf.Max(SolidAlpha, hidden + 0.05f);
            SetSolid(solidWhenHidden || (s != null && s.IsOn) || stillVisible);
            if (holdWhileStood) UpdateHold(s);
        }

        // 내 캐릭터가 위에 있으면 켜짐 시간을 계속 채우고, 내려오면(다른 사람도 없을 때) 끈다.
        // 각 PC는 자기 캐릭터만 보고한다 → 켜짐/꺼짐은 상태(NetSwitchState)로 두 PC가 같다
        void UpdateHold(ISwitchState s)
        {
            // 시간 제한이 있는 발판만 (보이는 시간 0 = 계속 보이는 발판, 돌 붙는 발판 등은 건드리지 않음)
            if (s == null || !s.IsOn || details == null || details.AutoOffSeconds <= 0f) { localWasOn = false; leftAt = -1f; return; }
            PlayerController local = null;
            foreach (var p in PlayerController.All) if (p != null && p.IsLocal) { local = p; break; }
            if (local == null) return;

            // 내 캐릭터가 서 있거나, 내 PC가 물리를 맡은 돌이 위에 놓여 있으면 켜짐 시간을 채운다 (2026-12-11 KJ)
            if ((!local.IsDead && Stands(local)) || StoneRests(true))
            {
                localWasOn = true;
                leftAt = -1f;
                if (Time.time - lastRefresh >= refreshInterval)
                {
                    lastRefresh = Time.time;
                    s.RequestSet(true, SwitchStates.LocalRole);
                }
                return;
            }
            if (!localWasOn) return;
            if (leftAt < 0f) leftAt = Time.time;
            if (Time.time - leftAt < leaveGrace) return;
            localWasOn = false;
            leftAt = -1f;
            lastRefresh = float.NegativeInfinity;
            foreach (var p in PlayerController.All)
                if (p != null && p != local && !p.IsDead && Stands(p)) return; // 파트너가 아직 위에 있다 → 유지 (파트너 PC가 계속 채운다)
            if (StoneRests(false)) return; // 돌이 아직 놓여 있다 → 유지 (돌을 맡은 PC가 계속 채운다)
            s.RequestSet(false, SwitchStates.LocalRole);
        }

        // 손에 들리지 않은 돌이 발판 윗면에 놓여 있는가. mineOnly = 내 PC가 물리를 맡은 돌만 (두 PC가 겹쳐 보고하지 않게)
        bool StoneRests(bool mineOnly)
        {
            if (!stoneHolds) return false;
            foreach (var item in CarryItem.All)
            {
                if (!(item is ThrowableStone) || item.Holder != PlayerRole.None) continue;
                if (mineOnly && !item.HasAuthority) continue;
                if (OnTop(item.transform.position, stoneHeight)) return true;
            }
            return false;
        }

        bool Stands(PlayerController p) => p != null && OnTop(p.transform.position, standHeight);

        bool OnTop(Vector3 pos, float height)
        {
            if (colliders == null || colliders.Length == 0) return false;
            bool any = false;
            Bounds b = default;
            foreach (var c in colliders)
            {
                if (c == null) continue;
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }
            if (!any) return false;
            const float edge = 0.3f;
            return pos.x >= b.min.x - edge && pos.x <= b.max.x + edge && pos.z >= b.min.z - edge && pos.z <= b.max.z + edge
                && pos.y >= b.max.y - 0.5f && pos.y <= b.max.y + height;
        }

        void SetAlpha(float a)
        {
            if (Mathf.Abs(a - alpha) < 0.002f) return;
            alpha = a;
            ApplyAlpha(renderers, a);
        }

        void ApplyAlpha(Renderer[] list, float a)
        {
            for (int i = 0; i < list.Length; i++)
            {
                var r = list[i];
                if (r == null) continue;
                bool show = a > 0.01f;
                if (r.enabled != show) r.enabled = show;
                if (!show) continue;
                Color c = baseColors[i];
                c.a *= a;
                r.GetPropertyBlock(mpb);
                mpb.SetColor(BaseColorId, c);
                mpb.SetColor(ColorId, c);
                r.SetPropertyBlock(mpb);
            }
        }

        // 숨어 있으면 트리거로 바꿔 돌멩이 판정은 남기고 사람은 통과시킨다
        void SetSolid(bool value)
        {
            if (solid == value) return;
            solid = value;
            foreach (var c in colliders)
                if (c != null) c.isTrigger = !value;
        }
    }
}
