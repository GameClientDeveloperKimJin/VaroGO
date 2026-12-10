using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// 팀별로 다르게 보이는 물체를 레이어로 가린다 (멀티뷰·관전 개발 문서 11~12장).
    /// 레드에게만 보이는 그래픽 = VisRed 레이어, 블루에게만 = VisBlue. 각 카메라의 cullingMask가 상대 팀 레이어를 뺀다.
    /// → 관전자처럼 한 PC가 레드·블루 화면을 동시에 그려도 각 화면이 그 팀 기준으로 보인다.
    /// 콜라이더가 있는 오브젝트는 레이어를 바꾸지 않는다(물리 충돌 매트릭스 보호). 그 렌더러는 자식 복제 메시(MakeProxy)로 옮긴다.
    /// 레이어가 프로젝트에 없으면 Available = false → MagicVisibility 등은 예전 방식(Renderer.enabled)으로 돌아간다.
    /// </summary>
    public static class TeamView
    {
        public const string RedLayerName = "VisRed";
        public const string BlueLayerName = "VisBlue";

        static int red = int.MinValue, blue = int.MinValue;
        public static int RedLayer { get { if (red == int.MinValue) red = LayerMask.NameToLayer(RedLayerName); return red; } }
        public static int BlueLayer { get { if (blue == int.MinValue) blue = LayerMask.NameToLayer(BlueLayerName); return blue; } }
        public static bool Available => RedLayer >= 0 && BlueLayer >= 0;

        /// <summary>관전 멀티뷰가 켜져 있으면 true. 그동안 로컬 카메라 마스크 자동 적용(LocalCameraMask)은 쉰다.</summary>
        public static bool SpectatorView { get; set; }

        /// <summary>이 카메라들은 LocalCameraMask가 건드리지 않는다 (관전 리그 카메라 등 자기 마스크를 직접 정하는 카메라)</summary>
        public static readonly HashSet<Camera> ManualCameras = new HashSet<Camera>();

        /// <summary>role 시점 카메라의 cullingMask. None(역할 미정)은 공통만 보인다 — 예전 MagicVisibility와 같은 규칙. F3 디버그면 둘 다 보인다.</summary>
        public static int MaskFor(PlayerRole role, int baseMask)
        {
            if (!Available) return baseMask;
            int r = 1 << RedLayer, b = 1 << BlueLayer;
            int mask = baseMask | r | b;
            if (MagicVisibility.DebugShowAll) return mask;
            if (role != PlayerRole.A_Red) mask &= ~r;
            if (role != PlayerRole.B_Blue) mask &= ~b;
            return mask;
        }

        /// <summary>MagicType에 맞는 레이어. Common이면 -1 (레이어를 바꾸지 않음).</summary>
        public static int LayerFor(MagicType type)
        {
            switch (type)
            {
                case MagicType.Red: return RedLayer;
                case MagicType.Blue: return BlueLayer;
                default: return -1;
            }
        }

        public static int LayerFor(PlayerRole role)
            => role == PlayerRole.A_Red ? RedLayer : role == PlayerRole.B_Blue ? BlueLayer : -1;

        public static void SetLayerRecursive(GameObject go, int layer)
        {
            if (go == null || layer < 0) return;
            go.layer = layer;
            foreach (Transform t in go.transform) SetLayerRecursive(t.gameObject, layer);
        }

        /// <summary>
        /// 원본 렌더러를 그대로 그리는 자식 오브젝트(콜라이더 없음)를 만든다. 원본은 끈다.
        /// MeshRenderer + MeshFilter만 지원. 못 만들면 null (호출부는 예전 방식으로 둔다).
        /// </summary>
        public static MeshRenderer MakeProxy(Renderer src, int layer, string suffix = "(Vis)", bool disableSource = true)
        {
            if (!(src is MeshRenderer mr)) return null;
            var mf = src.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return null;

            var go = new GameObject(src.gameObject.name + " " + suffix);
            go.layer = layer;
            var t = go.transform;
            t.SetParent(src.transform, false); // 원본과 같은 자리·크기 (움직임도 같이 따라감)
            go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            var copy = go.AddComponent<MeshRenderer>();
            copy.sharedMaterials = mr.sharedMaterials;
            copy.shadowCastingMode = mr.shadowCastingMode;
            copy.receiveShadows = mr.receiveShadows;
            copy.lightProbeUsage = mr.lightProbeUsage;
            copy.reflectionProbeUsage = mr.reflectionProbeUsage;
            copy.probeAnchor = mr.probeAnchor;
            copy.renderingLayerMask = mr.renderingLayerMask;
            copy.sortingLayerID = mr.sortingLayerID;
            copy.sortingOrder = mr.sortingOrder;
            copy.motionVectorGenerationMode = mr.motionVectorGenerationMode;
            copy.allowOcclusionWhenDynamic = mr.allowOcclusionWhenDynamic;
            if (mr.HasPropertyBlock())
            {
                var mpb = new MaterialPropertyBlock();
                mr.GetPropertyBlock(mpb);
                copy.SetPropertyBlock(mpb);
            }
            copy.enabled = mr.enabled;
            if (disableSource) mr.enabled = false;
            return copy;
        }

        /// <summary>이 렌더러가 있는 오브젝트에 콜라이더(CharacterController 포함)가 붙어 있는가 → 레이어를 바꾸면 안 된다</summary>
        public static bool HasPhysics(GameObject go) => go.GetComponent<Collider>() != null || go.GetComponent<Rigidbody>() != null;
    }

    /// <summary>
    /// 플레이어 PC의 화면 카메라에 내 팀 마스크를 매 프레임 맞춘다. 씬 카메라를 따로 설정하지 않아도 된다
    /// (Main Camera, 탑뷰 카메라, 비행 카메라 등 켜져 있는 모든 카메라). 관전 멀티뷰 중에는 쉬고, 리그 카메라는 자기가 정한다.
    /// </summary>
    public class LocalCameraMask : MonoBehaviour
    {
        static Camera[] buffer = new Camera[16];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (!TeamView.Available) return;
            var go = new GameObject("TeamView (LocalCameraMask)");
            go.hideFlags = HideFlags.HideInHierarchy;
            DontDestroyOnLoad(go);
            go.AddComponent<LocalCameraMask>();
        }

        // 카메라가 그리기 전에 맞춘다 (Cinemachine·컷신이 카메라를 켜고 끄는 건 LateUpdate까지)
        void LateUpdate()
        {
            if (TeamView.SpectatorView) return;
            int n = Camera.allCamerasCount;
            if (n > buffer.Length) buffer = new Camera[n * 2];
            n = Camera.GetAllCameras(buffer);
            var role = SwitchStates.LocalRole;
            for (int i = 0; i < n; i++)
            {
                var c = buffer[i];
                buffer[i] = null;
                if (c == null || TeamView.ManualCameras.Contains(c)) continue;
                if ((c.cullingMask & 1) == 0) continue; // Default를 안 그리는 카메라(UI 전용 등)는 월드 카메라가 아니다
                int want = TeamView.MaskFor(role, c.cullingMask);
                if (c.cullingMask != want) c.cullingMask = want;
            }
        }
    }
}
