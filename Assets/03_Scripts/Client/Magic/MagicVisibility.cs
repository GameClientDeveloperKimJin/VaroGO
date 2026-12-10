using System;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // 마법 오브젝트에 붙인다. 내 역할에 따라 보이는 것만 바꾸고, 충돌은 항상 그대로 둔다 (GDD 6.3).
    //            A_Red   B_Blue
    //   Common   보임    보임
    //   Red      보임    안 보임
    //   Blue     안 보임 보임
    public class MagicVisibility : MonoBehaviour
    {
        [SerializeField] MagicType type;

        // F3 디버그: 역할과 상관없이 모든 마법 오브젝트를 보여준다 (레벨 제작용)
        static bool debugShowAll;
        static event Action DebugShowAllChanged;
        public static bool DebugShowAll
        {
            get => debugShowAll;
            set
            {
                if (debugShowAll == value) return;
                debugShowAll = value;
                DebugShowAllChanged?.Invoke();
            }
        }

        Renderer[] renderers;
        Light[] lights;
        IRoleProvider subscribedRole;

        public MagicType Type => type;

        // 디버그 표시와 상관없이, 로컬 역할 기준으로 보이는 오브젝트인가 (C-07 투명 충돌 판정용)
        // 역할이 아직 등록되지 않았으면 None과 같이 Common만 보인다 (계약 §3.1)
        public bool IsVisibleToLocal => IsVisibleTo(SwitchStates.LocalRole);

        public bool IsVisibleTo(PlayerRole role)
        {
            switch (type)
            {
                case MagicType.Red: return role == PlayerRole.A_Red;
                case MagicType.Blue: return role == PlayerRole.B_Blue;
                default: return true;
            }
        }

        // 레이어 방식(2026-12-11 멀티뷰): 팀 전용 그래픽을 VisRed/VisBlue 레이어에 두고 카메라 마스크로 가린다 (TeamView).
        // 콜라이더가 같이 붙은 렌더러는 레이어를 못 바꾸므로 자식 복제 메시로 옮긴다. 레이어를 못 쓰는 렌더러(스킨 메시+콜라이더 등)만 예전처럼 켜고 끈다
        bool layerMode;
        GameObject[] layerObjects;   // VisRed/VisBlue로 옮긴 오브젝트 (Flash 동안 원래 레이어로 되돌림)
        int[] originalLayers;
        Renderer[] legacyRenderers;  // 예전 방식으로 켜고 끄는 것

        void Awake()
        {
            // 파티클도 ParticleSystemRenderer라서 Renderer에 포함된다
            renderers = GetComponentsInChildren<Renderer>(true);
            lights = GetComponentsInChildren<Light>(true);
            SetupLayers();
        }

        void SetupLayers()
        {
            int layer = TeamView.LayerFor(type);
            if (layer < 0) { legacyRenderers = renderers; return; } // Common이거나 레이어 미등록
            layerMode = true;
            var objs = new System.Collections.Generic.List<GameObject>();
            var origs = new System.Collections.Generic.List<int>();
            var legacy = new System.Collections.Generic.List<Renderer>();
            foreach (var r in renderers)
            {
                if (r == null) continue;
                var go = r.gameObject;
                int orig = go.layer;
                if (!TeamView.HasPhysics(go))
                {
                    if (objs.Contains(go)) continue;
                    r.enabled = true;
                    objs.Add(go); origs.Add(orig);
                    continue;
                }
                var proxy = TeamView.MakeProxy(r, layer); // 콜라이더 오브젝트는 레이어 유지, 그림만 자식으로
                if (proxy != null) { proxy.enabled = true; objs.Add(proxy.gameObject); origs.Add(orig); }
                else legacy.Add(r);
            }
            layerObjects = objs.ToArray();
            originalLayers = origs.ToArray();
            foreach (var go in layerObjects) go.layer = layer;
            legacyRenderers = legacy.ToArray();
        }

        void OnEnable()
        {
            GameServices.Registered += OnRegistered;
            DebugShowAllChanged += Refresh;
            SubscribeRole();
            Refresh();
        }

        void OnDisable()
        {
            GameServices.Registered -= OnRegistered;
            DebugShowAllChanged -= Refresh;
            if (subscribedRole != null) subscribedRole.LocalRoleChanged -= OnRoleChanged;
            subscribedRole = null;
        }

        void OnRegistered()
        {
            SubscribeRole();
            Refresh();
        }

        void SubscribeRole()
        {
            if (subscribedRole != null) subscribedRole.LocalRoleChanged -= OnRoleChanged;
            subscribedRole = GameServices.Role;
            if (subscribedRole != null) subscribedRole.LocalRoleChanged += OnRoleChanged;
        }

        void OnRoleChanged(PlayerRole role) => Refresh();

        // 안 보이는 물체에 맞았을 때 맞은 사람에게 잠깐 보여 준다 (Stage2 평가 2회차: 맞은 원인이 화면에 보이게)
        float flashUntil;
        public void Flash(float seconds)
        {
            if (IsVisibleToLocal) return;
            flashUntil = Mathf.Max(flashUntil, Time.time + seconds);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Vis] {(transform.parent ? transform.parent.name : name)} 잠깐 보임 {seconds:F1}s (내 역할 {SwitchStates.LocalRole})");
#endif
            Refresh();
        }

        void Update()
        {
            if (flashUntil > 0f && Time.time >= flashUntil) { flashUntil = 0f; Refresh(); }
        }

        void Refresh()
        {
            if (renderers == null) return;
            bool flashing = Time.time < flashUntil;
            bool visible = debugShowAll || IsVisibleToLocal || flashing;
            if (layerMode)
            {
                // 보일지는 카메라 마스크가 정한다. Flash 동안만 원래 레이어로 돌려 이 PC의 모든 화면에 보이게 한다
                int layer = TeamView.LayerFor(type);
                for (int i = 0; i < layerObjects.Length; i++)
                    if (layerObjects[i] != null) layerObjects[i].layer = flashing ? originalLayers[i] : layer;
            }
            foreach (var r in legacyRenderers) if (r != null) r.enabled = visible;
            // 빛은 레이어로 못 가린다 → 로컬 역할 기준 유지. 관전 화면에서는 켜 둔다(두 화면 중 한쪽엔 보여야 하므로)
            bool lightOn = visible || TeamView.SpectatorView;
            foreach (var l in lights) l.enabled = lightOn;
        }

        /// <summary>이 발판 위 이펙트(착지 먼지·밟기 효과)를 이 PC에서 띄울지. 관전 화면이면 띄우고 ApplyFxLayer로 팀 화면에만 보이게 한다</summary>
        public bool FxVisibleHere => debugShowAll || IsVisibleToLocal || (layerMode && TeamView.SpectatorView);

        /// <summary>띄운 이펙트를 이 발판과 같은 팀 레이어로 (공용 발판이면 그대로)</summary>
        public void ApplyFxLayer(GameObject fx)
        {
            if (layerMode && fx != null) TeamView.SetLayerRecursive(fx, TeamView.LayerFor(type));
        }

        /// <summary>관전 멀티뷰가 켜지고 꺼질 때 빛을 다시 맞춘다</summary>
        public static void RefreshAll()
        {
            foreach (var v in FindObjectsByType<MagicVisibility>(FindObjectsSortMode.None)) v.Refresh();
        }

        // Scene 뷰에서는 역할과 상관없이 위치가 보이도록 type 색 와이어 박스를 그린다
        void OnDrawGizmos()
        {
            if (!TryGetBounds(out Bounds bounds)) return;
            Gizmos.color = type == MagicType.Red ? new Color(1f, 0.25f, 0.25f)
                         : type == MagicType.Blue ? new Color(0.3f, 0.5f, 1f)
                         : new Color(0.8f, 0.8f, 0.8f);
            Gizmos.DrawWireCube(bounds.center, bounds.size);
        }

        bool TryGetBounds(out Bounds bounds)
        {
            bounds = default;
            bool found = false;
            foreach (var c in GetComponentsInChildren<Collider>())
            {
                if (!found) { bounds = c.bounds; found = true; }
                else bounds.Encapsulate(c.bounds);
            }
            if (found) return true;
            foreach (var r in GetComponentsInChildren<Renderer>())
            {
                if (!found) { bounds = r.bounds; found = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return found;
        }
    }
}
