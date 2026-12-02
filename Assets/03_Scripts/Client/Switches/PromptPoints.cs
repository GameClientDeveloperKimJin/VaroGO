using UnityEngine;

namespace VaroGO.Client
{
    // 상호작용 표시(InteractPrompt) 띄울 지점 계산 도우미. 지점 Transform을 비워 둔 오브젝트가 쓴다.
    static class PromptPoints
    {
        // 보이는 모델(렌더러들)의 윗면 가운데. 켜진 렌더러가 없으면 fallback
        public static Vector3 TopOf(Renderer[] renderers, Vector3 fallback)
        {
            if (renderers == null) return fallback;
            bool has = false;
            var b = new Bounds();
            foreach (var r in renderers)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                if (!has) { b = r.bounds; has = true; }
                else b.Encapsulate(r.bounds);
            }
            return has ? new Vector3(b.center.x, b.max.y, b.center.z) : fallback;
        }

        public static Vector3 TopOf(GameObject go, Vector3 fallback) =>
            go != null ? TopOf(go.GetComponentsInChildren<Renderer>(), fallback) : fallback;
    }
}
