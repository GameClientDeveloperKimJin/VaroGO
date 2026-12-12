using UnityEngine;
using UnityEngine.SceneManagement;
using VaroGO.Client.Loading;
using VaroGO.Net;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z8 마법의 돌. 2026-12-12 KJ: 두 사람이 발판을 밟으면 → 어두워지며 엔딩 영상 → 타이틀 씬. CLEAR 화면은 없앴다.
    // (선돌·돌 상승 연출은 엔딩 영상과 같은 장면이라 게임 안에서는 재생하지 않는다)
    // 영상은 각자 건너뛸 수 있고, 온라인은 둘 다 끝날 때까지 검은 화면에서 기다렸다가 같이 나간다
    // (NetSession의 코스 준비 표시를 다시 쓴다: 방장이 비우고, 영상이 끝난 PC가 준비를 보낸다).
    public class MagicStoneFinale : MonoBehaviour
    {
        const float DelaySeconds = 0.6f, FadeSeconds = 1f;
        const float PartnerWaitSeconds = 60f;
        const string TitleScene = "TitleScene";

        [Tooltip("골 상태 오브젝트 (Goal_Net)")]
        [SerializeField] GameObject goalObject;
        [Tooltip("마법의 돌")]
        [SerializeField] Transform stone;
        [Tooltip("예전 CLEAR 화면. 더는 켜지 않는다")]
        [SerializeField] ClearUI clearUI;
        [Tooltip("평소 천천히 도는 빠르기 (도/초)")]
        [SerializeField] float idleSpin = 20f;

        // 게임 안 상승 연출용 값. 지금은 안 쓰지만 씬 값과 에디터 설치 메뉴(Stage2GimmickSetup)가 참조해 남겨 둔다
#pragma warning disable 0414
        [SerializeField, HideInInspector] Light stoneLight;
        [SerializeField, HideInInspector] SanctumStones stones;
        [SerializeField, HideInInspector] float riseHeight = 2f, riseSeconds = 2.5f, holdSeconds = 1f, lightBoost = 3f, finaleSpin = 240f;
        [SerializeField, HideInInspector] string nextScenePath = "";
#pragma warning restore 0414

        IGoalState goal;
        Vector3 home;
        float startedAt = -1f, videoDoneAt = -1f;
        CutsceneVideo ending;
        bool videoStarted, left;

        /// <summary>두 사람 도착 → 엔딩이 시작됨</summary>
        public bool Started => startedAt >= 0f;
        public GameObject GoalObjectForDebug => goalObject;

        void Awake()
        {
            goal = SwitchStates.ResolveGoal(goalObject, null, this);
            if (stone != null)
            {
                stone.gameObject.SetActive(true);
                home = stone.position;
            }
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
            startedAt = Time.unscaledTime;
            if (GameServices.IsOnline && NetSession.Instance != null) NetSession.Instance.ResetCourseReady(); // 방장만 실제로 비운다
            GameAudio.Play2D("sfx_s2_finale_activate", 0.9f);
            GameAudio.Play2D("ui_com_stage_clear", 0.7f);
            Debug.Log("[Z8] 두 사람 발판 도착 → 엔딩 영상");
        }

        void Update()
        {
            if (stone != null)
            {
                stone.position = home + Vector3.up * (Mathf.Sin(Time.time * 1.2f) * 0.15f);
                stone.Rotate(0f, idleSpin * Time.deltaTime, 0f, Space.World);
            }
            if (startedAt < 0f || left) return;

            // 클리어 순간부터 계속 잠근다 (잠그는 쪽이 매 프레임 정한다 — PlayerController.InputLocked 규칙)
            foreach (var p in PlayerController.All) if (p != null && p.IsLocal) p.InputLocked = true;

            if (!videoStarted)
            {
                if (Time.unscaledTime - startedAt < DelaySeconds) return;
                videoStarted = true;
                ending = CutsceneVideo.Play(CutsceneVideo.Ending, PingHud.Skin != null ? PingHud.Skin.font : null, true, FadeSeconds);
            }
            if (ending != null && !ending.Done) return;

            var session = NetSession.Instance;
            bool online = GameServices.IsOnline && session != null;
            if (videoDoneAt < 0f)
            {
                videoDoneAt = Time.unscaledTime;
                if (online) session.RequestCourseReady();
            }
            if (online && !session.AllCourseReady && Time.unscaledTime - videoDoneAt < PartnerWaitSeconds)
            {
                if (ending != null) ending.ShowWaiting("파트너를 기다리는 중...");
                return;
            }

            left = true;
            var net = NetBootstrap.Instance;
            if (net != null) net.ExitToTitle();
            else SceneManager.LoadScene(TitleScene);
        }
    }
}
