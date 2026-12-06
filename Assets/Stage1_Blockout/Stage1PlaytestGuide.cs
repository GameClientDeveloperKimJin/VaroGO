using UnityEngine;
using UnityEngine.InputSystem;
using VaroGO.Client;
using VaroGO.Shared;

namespace HiddenPath.Stage1
{
    // Scene-local onboarding for the offline level-design course.
    public sealed class Stage1PlaytestGuide : MonoBehaviour
    {
        public Transform player;
        public Transform revealConsole;
        public RevealablePlatform[] hiddenPlatforms;
        public LocalGoalState goal;
        [Tooltip("수정에서 이 거리(m) 안이면 E로 숨겨진 발판을 드러낸다")]
        public float revealRange = 4.5f;
        [Tooltip("구역 안내가 '08 가시 협곡'으로 바뀌는 x 위치 (구역을 옮긴 씬에서만 바꾼다)")]
        public float Zone7StartX = 212f;
        [Tooltip("구역 안내가 '09 숲의 문'으로 바뀌는 x 위치")]
        public float Zone8StartX = 248f;
        bool revealed;

        bool NearConsole => player != null && revealConsole != null &&
                            Vector3.Distance(player.position, revealConsole.position) < revealRange;

        void Update()
        {
            if (NearConsole && Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame)
            {
                foreach (var platform in hiddenPlatforms)
                    if (platform != null) platform.Reveal(SwitchStates.LocalRole);
                revealed = true;
            }
        }

        // 개발용 화면 안내(구역 이름·조작 설명·F5/F6 힌트) OnGUI는 제거함. 씬·빌더 참조 유지를 위해 컴포넌트만 남긴다.
    }
}
