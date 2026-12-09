using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z8 마법의 돌 (사용자 결정 2026-12-02: 둘 다 도착 → 마법의 돌 연출 → 기존 임시 CLEAR 화면. 엔딩 씬은 나중에 연결).
    // 골 상태(GoalZone + LocalGoalState/NetGoalState)의 ChapterCleared를 받으면 모든 PC에서
    //   두 사람 조작 잠금 → (선돌이 있으면) 선돌이 차례로 켜지며 돌로 빛줄기 → 돌이 떠오르며 돌고 빛남 → 끝나면 ClearUI를 켠다
    //   (ClearUI는 켜질 때 이미 클리어면 바로 표시). 사용자 결정 2026-12-09: CLEAR 뒤에도 조작 잠금을 풀지 않는다.
    // 엔딩 씬이 정해지면 nextScenePath에 넣고 StageExit을 연결한다 (지금은 비워 둔다).
    public class MagicStoneFinale : MonoBehaviour
    {
        [Tooltip("골 상태 오브젝트 (Goal_Net)")]
        [SerializeField] GameObject goalObject;
        [Tooltip("마법의 돌")]
        [SerializeField] Transform stone;
        [Tooltip("돌 빛 (없으면 생략)")]
        [SerializeField] Light stoneLight;
        [Tooltip("연출이 끝나면 켤 CLEAR 화면 (처음엔 꺼 둔다)")]
        [SerializeField] ClearUI clearUI;
        [Tooltip("둘레 선돌 (있으면 돌이 떠오르기 전에 차례로 켜진다. 없으면 생략)")]
        [SerializeField] SanctumStones stones;
        [Tooltip("떠오르는 높이 (m)")]
        [SerializeField] float riseHeight = 2f;
        [Tooltip("떠오르는 시간 (초)")]
        [SerializeField] float riseSeconds = 2.5f;
        [Tooltip("다 떠오른 뒤 CLEAR까지 (초)")]
        [SerializeField] float holdSeconds = 1f;
        [Tooltip("빛 세기 배수 (끝)")]
        [SerializeField] float lightBoost = 3f;
        [Tooltip("평소 천천히 도는 빠르기 (도/초)")]
        [SerializeField] float idleSpin = 20f;
        [Tooltip("연출 중 도는 빠르기 (도/초)")]
        [SerializeField] float finaleSpin = 240f;
        [Tooltip("엔딩 씬 (정해지면 넣는다)")]
        [SerializeField] string nextScenePath = "";

        IGoalState goal;
        Vector3 home;
        Vector3 riseFrom;
        bool rising;
        Vector3 baseScale;
        float baseLight;
        float startedAt = -1f;
        bool clearShown;

        public string NextScenePath => nextScenePath;
        /// <summary>두 사람 도착 → 연출이 시작됨 (마지막 곡용)</summary>
        public bool Started => startedAt >= 0f;
        public GameObject GoalObjectForDebug => goalObject;

        void Awake()
        {
            goal = SwitchStates.ResolveGoal(goalObject, null, this);
            if (stone != null)
            {
                stone.gameObject.SetActive(true);
                home = stone.position;
                baseScale = stone.localScale;
            }
            if (stoneLight != null) baseLight = stoneLight.intensity;
            if (clearUI != null) clearUI.enabled = false;
        }

        void OnEnable()
        {
            if (goal == null) return;
            goal.ChapterCleared += OnCleared;
            if (goal.IsCleared) OnCleared();
        }

        void OnDisable()
        {
            if (goal != null) goal.ChapterCleared -= OnCleared;
        }

        void OnCleared()
        {
            if (startedAt >= 0f) return;
            startedAt = Time.time;
            GameAudio.Play2D("sfx_s2_finale_activate", 0.9f);
            GameAudio.Play2D("sfx_s2_finale_gem_charge", 0.8f);
            Debug.Log("[Z8] 두 사람 발판 도착 → 선돌·마법의 돌 연출");
        }

        void Update()
        {
            if (stone == null) return;
            if (startedAt < 0f)
            {
                stone.position = home + Vector3.up * (Mathf.Sin(Time.time * 1.2f) * 0.15f);
                stone.Rotate(0f, idleSpin * Time.deltaTime, 0f, Space.World);
                return;
            }
            // 클리어 순간부터 계속 잠근다 (잠그는 쪽이 매 프레임 정한다 — PlayerController.InputLocked 규칙)
            foreach (var p in PlayerController.All) if (p != null && p.IsLocal) p.InputLocked = true;

            float all = Time.time - startedAt;
            float t = all;
            if (stones != null)
            {
                stones.Evaluate(all);
                t = all - stones.Duration; // 선돌이 다 켜진 뒤부터 돌 연출
            }
            if (t < 0f)
            {
                stone.position = home + Vector3.up * (Mathf.Sin(Time.time * 1.2f) * 0.15f);
                stone.Rotate(0f, idleSpin * Time.deltaTime, 0f, Space.World);
                return;
            }
            if (!rising) { rising = true; riseFrom = stone.position; }
            float k = Mathf.Clamp01(t / riseSeconds);
            float ease = k * k * (3f - 2f * k);
            stone.position = Vector3.Lerp(riseFrom, home + Vector3.up * riseHeight, ease);
            stone.Rotate(0f, Mathf.Lerp(idleSpin, finaleSpin, ease) * Time.deltaTime, 0f, Space.World);
            stone.localScale = baseScale * (1f + 0.15f * ease + 0.05f * Mathf.Sin(t * 12f) * ease);
            if (stoneLight != null) stoneLight.intensity = baseLight * Mathf.Lerp(1f, lightBoost, ease);

            if (!clearShown && t >= riseSeconds + holdSeconds)
            {
                clearShown = true;
                if (clearUI != null) clearUI.enabled = true;
                Debug.Log("[Z8] CLEAR");
            }
        }
    }
}
