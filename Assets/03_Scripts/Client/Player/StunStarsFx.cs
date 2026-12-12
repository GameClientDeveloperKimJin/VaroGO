using UnityEngine;

namespace VaroGO.Client
{
    // 기절 중 머리 위에서 도는 별 (FX_StunStars 프리팹). 별·반짝이·광채 판이 카메라를 보며 머리 둘레를 돈다.
    // 켜고 끄기와 높이는 PlayerController.Stun이 정한다. 여기서는 모양만 움직인다 (각 PC 로컬).
    // 부모가 기절 이펙트를 통째로 돌리므로 자식은 월드 좌표로 놓는다.
    [DefaultExecutionOrder(1000)] // 카메라가 움직인 뒤
    public class StunStarsFx : MonoBehaviour
    {
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        [SerializeField] Renderer[] stars;
        [SerializeField] Renderer[] sparkles;
        [SerializeField] Renderer glow;

        [Header("별")]
        [Tooltip("별 크기 (m)")]
        [SerializeField] float starSize = 0.27f;
        [Tooltip("머리 둘레를 도는 원의 반지름 (m)")]
        [SerializeField] float radius = 0.38f;
        [Tooltip("도는 속도 (도/초)")]
        [SerializeField] float orbitSpeed = 150f;
        [Tooltip("위아래 통통 폭 (m)")]
        [SerializeField] float bobHeight = 0.025f;
        [Tooltip("좌우 까딱 각도 (도)")]
        [SerializeField] float tiltAngle = 18f;
        [Tooltip("통통·까딱 빠르기 (초당 횟수)")]
        [SerializeField] float bobFrequency = 0.83f;
        [Tooltip("머리 뒤로 간 별의 밝기 (1 = 그대로)")]
        [SerializeField] float backBrightness = 0.82f;

        [Header("반짝이")]
        [Tooltip("반짝이 크기 최소·최대 (m)")]
        [SerializeField] Vector2 sparkleSize = new Vector2(0.08f, 0.15f);
        [SerializeField] float sparkleFrequency = 1.25f;
        [Tooltip("별 원보다 얼마나 위에 있나 (m)")]
        [SerializeField] float sparkleHeight = 0.03f;

        [Header("광채")]
        [SerializeField] Vector2 glowSize = new Vector2(1.1f, 0.55f);
        [Tooltip("불투명도 최소·최대")]
        [SerializeField] Vector2 glowAlpha = new Vector2(0.18f, 0.27f);
        [SerializeField] float glowFrequency = 0.4f;

        MaterialPropertyBlock block;
        Camera cam;

        void LateUpdate()
        {
            if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;
            if (cam == null) return;

            float time = Time.time;
            var center = transform.position;
            var face = cam.transform.rotation;
            var away = Vector3.ProjectOnPlane(center - cam.transform.position, Vector3.up).normalized;

            for (int i = 0; i < stars.Length; i++)
            {
                float offset = (float)i / stars.Length;
                var dir = Quaternion.Euler(0f, time * orbitSpeed + offset * 360f, 0f) * Vector3.forward;
                float wave = Mathf.Sin((time * bobFrequency + offset) * Mathf.PI * 2f);
                Place(stars[i], center + dir * radius + Vector3.up * (wave * bobHeight),
                    face * Quaternion.Euler(0f, 0f, wave * tiltAngle), new Vector2(starSize, starSize));
                float back = Vector3.Dot(dir, away) * 0.5f + 0.5f; // 0 = 카메라 쪽, 1 = 머리 뒤
                float b = Mathf.Lerp(1f, backBrightness, back);
                Tint(stars[i], new Color(b, b, b, 1f));
            }

            for (int i = 0; i < sparkles.Length; i++)
            {
                float offset = (float)i / sparkles.Length;
                var dir = Quaternion.Euler(0f, time * orbitSpeed + offset * 360f + 60f, 0f) * Vector3.forward;
                float size = Mathf.Lerp(sparkleSize.x, sparkleSize.y, Pulse(time * sparkleFrequency + offset));
                Place(sparkles[i], center + dir * radius + Vector3.up * sparkleHeight, face, new Vector2(size, size));
            }

            if (glow != null)
            {
                Place(glow, center, face, glowSize);
                Tint(glow, new Color(1f, 1f, 1f, Mathf.Lerp(glowAlpha.x, glowAlpha.y, Pulse(time * glowFrequency))));
            }
        }

        static float Pulse(float cycles) => Mathf.Sin(cycles * Mathf.PI * 2f) * 0.5f + 0.5f;

        static void Place(Renderer r, Vector3 position, Quaternion rotation, Vector2 size)
        {
            r.transform.SetPositionAndRotation(position, rotation);
            r.transform.localScale = new Vector3(size.x, size.y, 1f);
        }

        void Tint(Renderer r, Color color)
        {
            if (block == null) block = new MaterialPropertyBlock();
            block.SetColor(BaseColor, color);
            r.SetPropertyBlock(block);
        }
    }
}
