using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // P19 전망대 수정구. 가까이 가서 E(상호작용)를 누르면 조력자를 불러 비행 보너스를 시작한다.
    // 코스에 골이 연결돼 있으면 골 CLEAR 전에는 보이지 않는다 (CLEAR 순간 반짝이며 나타남).
    // 자식 Orb(빛나는 구슬)는 대기 중에 천천히 맥박치고, 부른 뒤에는 꺼진다.
    public class CrystalBall : MonoBehaviour
    {
        [SerializeField] FlightCourse course;
        [Tooltip("상호작용 거리 (m)")]
        [SerializeField, Min(0.5f)] float range = 2.5f;
        [SerializeField] Transform orb;
        [Tooltip("상호작용 표시(링+E)를 띄울 지점. 비우면 구슬(Orb)")]
        [SerializeField] Transform promptPoint;
        [Tooltip("표시에 붙일 동작 문구. 비우면 링+화살표+E 키만")]
        [SerializeField] string promptLabel = "수정구 만지기";

        PlayerController subscribed;
        Vector3 orbBaseScale = Vector3.one;
        Renderer orbRenderer;
        Color baseColor = new Color(0.55f, 0.85f, 1f);
        Renderer[] renderers;
        Collider[] colliders;
        bool shown = true;

        void Awake()
        {
            if (course == null) course = FindAnyObjectByType<FlightCourse>();
            if (orb == null) orb = transform.Find("Orb");
            renderers = GetComponentsInChildren<Renderer>(true);
            colliders = GetComponentsInChildren<Collider>(true);
            if (orb != null)
            {
                orbBaseScale = orb.localScale;
                orbRenderer = orb.GetComponent<Renderer>();
                if (orbRenderer != null && orbRenderer.sharedMaterial != null && orbRenderer.sharedMaterial.HasProperty("_BaseColor"))
                    baseColor = orbRenderer.sharedMaterial.GetColor("_BaseColor");
            }
        }

        void OnDisable() => Subscribe(null);

        bool Waiting => course != null && course.State != null && course.Phase == FlightPhase.Idle && course.Unlocked;

        void Update()
        {
            // 골 CLEAR 전에는 숨김 (비행이 끝난 뒤에도 Idle이 아니면 보이기만 하고 꺼진 색)
            bool show = course == null || course.Unlocked;
            if (show != shown)
            {
                shown = show;
                foreach (var r in renderers) if (r != null) r.enabled = show;
                foreach (var c in colliders) if (c != null) c.enabled = show;
                if (show && orb != null) FlightFx.Burst(orb.position, new Color(0.6f, 0.9f, 1f), 5f, 0.9f);
            }

            PlayerController near = null;
            if (Waiting)
                foreach (var p in PlayerController.All)
                    if (p != null && p.IsLocal && (p.transform.position - transform.position).sqrMagnitude < range * range) { near = p; break; }
            Subscribe(near);
            Vector3 point = promptPoint != null ? promptPoint.position : orb != null ? orb.position : transform.position + Vector3.up;
            if (near != null) InteractPrompt.Show(near, point, promptLabel);
            else if (Waiting) InteractPrompt.Hint(point); // 먼 표시: 부를 수 있을 때만

            if (orb == null) return;
            float glow = Waiting ? 1f + 0.1f * Mathf.Sin(Time.time * 3f) * (near != null ? 2f : 1f) : 0.85f;
            orb.localScale = orbBaseScale * glow;
            if (orbRenderer != null)
            {
                var c = Waiting ? baseColor * (near != null ? 1.6f : 1.1f) : baseColor * 0.35f;
                orbRenderer.material.SetColor("_BaseColor", c);
                if (orbRenderer.material.HasProperty("_EmissionColor")) orbRenderer.material.SetColor("_EmissionColor", c * 1.5f);
            }
        }

        void Subscribe(PlayerController player)
        {
            if (subscribed == player) return;
            if (subscribed != null) subscribed.Interacted -= OnInteract;
            subscribed = player;
            if (subscribed != null) subscribed.Interacted += OnInteract;
        }

        void OnInteract()
        {
            if (!Waiting) return;
            course.RequestSummon();
            if (orb != null) FlightFx.Burst(orb.position, new Color(0.6f, 0.9f, 1f), 4f, 0.7f);
            AudioSource.PlayClipAtPoint(TempSfx.Chime, Camera.main != null ? Camera.main.transform.position : transform.position, 0.8f);
        }

        // 상호작용 표시 UI가 없을 때만 그레이박스 글자
        void OnGUI()
        {
            if (subscribed == null || InteractPrompt.HasUi) return;
            var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 20 };
            GUI.Label(new Rect(0, Screen.height * 0.65f, Screen.width, 30), "E: 수정구 만지기", style);
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(transform.position, range);
        }
    }
}
