using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// 관전 화면용 UI 캔버스를 한 팀 카메라 영역에만 그린다 (분할 화면이면 그 절반). 그 카메라가 꺼지면 같이 숨는다.
    /// </summary>
    public class SpectatorCanvas : MonoBehaviour
    {
        Camera cam;
        Canvas canvas;

        public static void Attach(GameObject go, Camera cam)
        {
            var c = go.GetComponent<Canvas>();
            if (c == null || cam == null) return;
            c.renderMode = RenderMode.ScreenSpaceCamera;
            c.worldCamera = cam;
            c.planeDistance = cam.nearClipPlane + 0.05f; // 벽·지형에 가려지지 않게 카메라 바로 앞
            var s = go.AddComponent<SpectatorCanvas>();
            s.cam = cam;
            s.canvas = c;
        }

        void LateUpdate()
        {
            if (canvas != null) canvas.enabled = cam != null && cam.enabled;
        }
    }
}
