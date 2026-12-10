using System;
using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    // Stage2 Z7 대피 홈 배치 (2026-12-10 팀 피드백: 홈이 너무 많다, 사용자 결정).
    // 시작부 홈 2곳(L0·R1)은 없앴고, 남은 자리로 두 배치 중 하나만 연다.
    //   배치 1(A) = 왼쪽 L2·L4 + 오른쪽 R4(R3·R5의 가운데)   배치 2(B) = 오른쪽 R3·R5 + 왼쪽 L3(L2·L4의 가운데)
    // 처음 배치는 무작위(온라인은 방장이 정해 공유), 둘 다 기절해 체크포인트로 돌아가면 반대 배치로 바뀐다.
    // 홈마다 묶음(refuge: 바닥·벽·투명 벽·횃불)과 막음 벽(plug)이 있고 둘 중 하나만 켠다. 배치 값은 DebrisCourse의 공유 상태에 있다.
    // 빌더: Stage2Z7Corridor.BuildRefuges
    public class Z7RefugeLayout : MonoBehaviour
    {
        [Serializable]
        public class Entry
        {
            public string id;           // L2, R4 …
            [Tooltip("이 홈이 열리는 배치 (1 = A, 2 = B)")]
            public int layout = 1;
            public GameObject refuge;   // 열렸을 때 켜는 묶음
            public GameObject plug;     // 닫혔을 때 켜는 막음 벽
        }

        [SerializeField] Entry[] entries = Array.Empty<Entry>();
        [Tooltip("이 범위 안에서 둘 다 기절해 돌아갈 때만 배치를 바꾼다 (Z3 화살 기절 등은 제외)")]
        [SerializeField] Bounds area = new Bounds(new Vector3(0f, 20f, 348f), new Vector3(30f, 40f, 80f));

        public static Z7RefugeLayout Instance { get; private set; }
        public int Applied { get; private set; }

        DebrisCourse course;

        void OnEnable()
        {
            Instance = this;
            PlayerController.BothStunnedReset += OnBothStunnedReset;
            Applied = 0;
        }

        void OnDisable()
        {
            PlayerController.BothStunnedReset -= OnBothStunnedReset;
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            var s = State;
            int want = s != null && s.Ready ? s.RefugeLayout : 0;
            if (want != 1 && want != 2) want = 1; // 준비 전 기본 = A
            if (want != Applied) ApplyNow(want);
        }

        IDebrisCourseState State
        {
            get
            {
                if (course == null) course = FindAnyObjectByType<DebrisCourse>();
                return course != null ? course.State : null;
            }
        }

        public void ApplyNow(int layout)
        {
            Applied = layout;
            var opened = new System.Text.StringBuilder();
            foreach (var e in entries)
            {
                if (e == null) continue;
                bool open = e.layout == layout;
                if (open) opened.Append(' ').Append(e.id);
                if (e.refuge != null && e.refuge.activeSelf != open) e.refuge.SetActive(open);
                if (e.plug != null && e.plug.activeSelf == open) e.plug.SetActive(!open);
            }
            if (Application.isPlaying) Debug.Log($"[Z7] 대피 홈 배치 적용 {layout} (열린 홈{opened})");
        }

        /// <summary>지금 열린 홈 (홈 묶음 위치 = 홈 가운데 바닥, z 순)</summary>
        public List<Transform> OpenRefuges()
        {
            var list = new List<Transform>();
            foreach (var e in entries)
                if (e != null && e.refuge != null && e.layout == Applied) list.Add(e.refuge.transform);
            list.Sort((a, b) => a.position.z.CompareTo(b.position.z));
            return list;
        }

        void OnBothStunnedReset(PlayerController who)
        {
            if (who == null || !area.Contains(who.transform.position)) return;
            var s = State;
            if (s == null || !s.Ready) return;
            Debug.Log($"[Z7] 둘 다 기절 → 홈 배치 바꾸기 요청 (지금 {s.RefugeLayout})");
            s.RequestRefugeSwap();
        }
    }
}
