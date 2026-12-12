using UnityEngine;

namespace VaroGO.Client.Rendering
{
    // 에디터 Scene 뷰에서만 보이고, Play·빌드에서는 그려지지 않게 하는 표시용.
    // 같은 오브젝트의 Renderer를 forceRenderingOff로 끈다. 오브젝트·충돌체·스크립트는 그대로 살아 있다.
    // (다른 스크립트가 renderer.enabled를 켜도 forceRenderingOff가 우선이라 계속 안 보인다)
    [DisallowMultipleComponent]
    public class SceneViewOnlyRenderer : MonoBehaviour
    {
        void Awake()
        {
            if (!Application.isPlaying) return;
            foreach (var r in GetComponents<Renderer>()) r.forceRenderingOff = true;
        }
    }
}
