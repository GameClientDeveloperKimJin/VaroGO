using UnityEngine;
using UnityEngine.InputSystem;

namespace VaroGO.Client
{
    // 입력은 Update에서 읽어 버퍼에 저장하고, PlayerController.Simulate()에서 소비한다.
    // 온라인에서는 Simulate가 Fusion 틱에서 호출되므로 한 번 눌리는 입력은 플래그로 버퍼링한다.
    public class PlayerInputReader : MonoBehaviour
    {
        [SerializeField] InputActionAsset actions;

        InputActionMap map;
        InputAction move, look, jump, interact, push, fastTravel, ping, prone, drop;
        bool jumpPressed, interactPressed, pushPressed, pronePressed, dropPressed;

        // C2-03: 파트너 끊김 화면 등 UI가 떠 있으면 true. 입력을 모두 무시하고 커서를 풀어 둔다
        public static bool Blocked;
        // C2-08: 빠른 이동 메뉴가 열려 있으면 true. Blocked와 같은 효과 (끊김 화면과 따로 켜고 끈다)
        public static bool MenuOpen;
        // 보이스: ESC 일시정지 메뉴가 열려 있으면 true. 게임은 멈추지 않고 내 입력만 막는다
        public static bool PauseOpen;
        // 핑: 원형 메뉴가 열려 있으면 true. 이동은 그대로 두고 카메라 회전만 멈춘다 (마우스 이동은 PingLook으로 메뉴 선택에 쓴다)
        public static bool PingWheelOpen;

        // 핑 키를 누르고 있는지 (입력이 잠겨 있으면 false)
        public bool PingHeld { get; private set; }
        // 핑 메뉴 선택용 시점 입력. Look과 같은 값이지만 메뉴가 열려 있어도 0이 되지 않는다
        public Vector2 PingLook { get; private set; }

        // C2-08: 빠른 이동 키를 이번 프레임에 눌렀는지. 메뉴가 열고 닫으므로 입력이 잠겨 있어도 읽는다
        public bool FastTravelPressed { get; private set; }

        // P18: 밀기 키를 누르고 있는지 (물건 밀기). 입력이 잠겨 있으면 false
        public bool PushHeld { get; private set; }
        // 던지기 파워 충전: 상호작용 키를 누르고 있는지. 입력이 잠겨 있으면 false
        public bool InteractHeld { get; private set; }
        // 엎드리기 키를 누르고 있는지. 입력이 잠겨 있으면 false
        public bool ProneHeld { get; private set; }

        public Vector2 Move { get; private set; }
        public Vector2 Look { get; private set; }
        // true면 Look은 이번 프레임 마우스 이동량(픽셀), false면 스틱 기울기(-1~1)
        public bool LookIsPointer { get; private set; }

        void Awake()
        {
            // 플레이어가 둘이어도 서로의 Enable/Disable에 영향받지 않도록 복제해서 쓴다
            map = Instantiate(actions).FindActionMap("Player", true);
            move = map.FindAction("Move", true);
            look = map.FindAction("Look", true);
            jump = map.FindAction("Jump", true);
            interact = map.FindAction("Interact", true);
            push = map.FindAction("Push", false); // C2-09
            fastTravel = map.FindAction("FastTravel", false); // C2-08
            ping = map.FindAction("Ping", false);
            prone = map.FindAction("Prone", false);
            drop = map.FindAction("Drop", false); // 든 돌 내려놓기 (G / 패드 Y)
            GameSettings.ApplyBindings(map); // 옵션 창에서 바꾼 조작키
            GameSettings.BindingsChanged += OnBindingsChanged;
        }

        void OnDestroy() => GameSettings.BindingsChanged -= OnBindingsChanged;

        void OnBindingsChanged()
        {
            bool on = map.enabled;
            if (on) map.Disable();
            GameSettings.ApplyBindings(map);
            if (on) map.Enable();
        }

        void OnEnable()
        {
            map.Enable();
            Cursor.lockState = CursorLockMode.Locked;
#if UNITY_EDITOR
            // Device Simulator를 한 번 쓰면 Game 뷰로 바꿔도 마우스 장치가 꺼진 채 남는다
            if (Mouse.current != null && !Mouse.current.enabled)
            {
                Debug.LogWarning("[PlayerInputReader] 마우스 장치가 꺼져 있어서 다시 켭니다. Device Simulator 탭을 닫아주세요.");
                InputSystem.EnableDevice(Mouse.current);
            }
#endif
        }

        void OnDisable()
        {
            map.Disable();
            Move = Look = PingLook = Vector2.zero;
            PingHeld = PushHeld = InteractHeld = ProneHeld = false;
            jumpPressed = interactPressed = pushPressed = pronePressed = dropPressed = false;
        }

        // 한 에디터 2인 테스트(DuoPlaytest) 전용: 켜면 키보드·패드를 읽지 않고 SetDebugInput 값만 쓴다
        [System.NonSerialized] public bool DebugDriven;

        public void DebugDrop() => dropPressed = true; // 테스트용: 놓기 키를 누른 것처럼

        public void SetDebugInput(Vector2 moveValue, bool jumpNow, bool interactNow, bool interactHeld, bool pushNow, bool pushHeld)
        {
            Move = Vector2.ClampMagnitude(moveValue, 1f);
            if (jumpNow) jumpPressed = true;
            if (interactNow) interactPressed = true;
            if (pushNow) pushPressed = true;
            InteractHeld = interactHeld;
            PushHeld = pushHeld;
        }

        public void SetDebugProne(bool held)
        {
            if (held && !ProneHeld) pronePressed = true;
            ProneHeld = held;
        }

        void Update()
        {
            if (DebugDriven)
            {
                FastTravelPressed = false;
                Look = PingLook = Vector2.zero;
                PingHeld = false;
                return;
            }
            FastTravelPressed = fastTravel != null && fastTravel.WasPressedThisFrame();
            if (Blocked || MenuOpen || PauseOpen)
            {
                Move = Look = PingLook = Vector2.zero;
                PingHeld = PushHeld = InteractHeld = ProneHeld = false;
                jumpPressed = interactPressed = pushPressed = pronePressed = dropPressed = false;
                Cursor.lockState = CursorLockMode.None;
                return;
            }
            Move = Vector2.ClampMagnitude(move.ReadValue<Vector2>(), 1f);
            Look = look.ReadValue<Vector2>();
            LookIsPointer = look.activeControl != null && look.activeControl.device is Pointer;
            // 커서가 풀려 있으면 마우스로 카메라를 돌리지 않는다
            if (LookIsPointer && Cursor.lockState != CursorLockMode.Locked) Look = Vector2.zero;
            PingHeld = ping != null && ping.IsPressed();
            PingLook = Look;
            if (PingWheelOpen) Look = Vector2.zero;
            if (jump.WasPressedThisFrame()) jumpPressed = true;
            if (interact.WasPressedThisFrame()) interactPressed = true;
            if (push != null && push.WasPressedThisFrame()) pushPressed = true;
            PushHeld = push != null && push.IsPressed();
            InteractHeld = interact.IsPressed();
            if (prone != null && prone.WasPressedThisFrame()) pronePressed = true;
            if (drop != null && drop.WasPressedThisFrame()) dropPressed = true;
            ProneHeld = prone != null && prone.IsPressed();

            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
                Cursor.lockState = CursorLockMode.None;
            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
                Cursor.lockState = CursorLockMode.Locked;
        }

        public bool ConsumeJump()
        {
            bool pressed = jumpPressed;
            jumpPressed = false;
            return pressed;
        }

        public bool ConsumeInteract()
        {
            bool pressed = interactPressed;
            interactPressed = false;
            return pressed;
        }

        /// <summary>든 돌 내려놓기 키(Drop)를 눌렀는지 (한 번 읽으면 비움)</summary>
        public bool ConsumeDrop()
        {
            bool pressed = dropPressed;
            dropPressed = false;
            return pressed;
        }

        /// <summary>안내 문구용: 지금 바인딩된 놓기 키 이름 (기본 G)</summary>
        public string DropKeyName
        {
            get
            {
                if (drop == null) return "G";
                string s = drop.GetBindingDisplayString(InputBinding.DisplayStringOptions.DontIncludeInteractions);
                int bar = s.IndexOf('|'); if (bar > 0) s = s.Substring(0, bar).Trim();
                return string.IsNullOrEmpty(s) ? "G" : s;
            }
        }

        public bool ConsumeProne()
        {
            bool pressed = pronePressed;
            pronePressed = false;
            return pressed;
        }

        public bool ConsumePush()
        {
            bool pressed = pushPressed;
            pushPressed = false;
            return pressed;
        }
    }
}
