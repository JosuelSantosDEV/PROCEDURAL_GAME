using PROCEDURAL_GAME.MobileInput;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PROCEDURAL_GAME.Player
{
    /// <summary>
    /// Lê as Actions do Input System e os controles de toque, e expõe valores simples para o resto do jogo.
    /// Não sabe nada sobre movimento: só responde "o que o jogador está pedindo agora?".
    /// </summary>
    public class PlayerInputReader : MonoBehaviour
    {
        private const string ActionMapName = "Player";

        [Tooltip("Arquivo PlayerInputActions.inputactions (Assets/Project/Input).")]
        [SerializeField] private InputActionAsset inputActions;

        [Tooltip("Controles de toque do Canvas. Opcional: sem ele só funcionam teclado/mouse/gamepad.")]
        [SerializeField] private MobileControls mobileControls;

        private InputActionMap actionMap;
        private InputAction moveAction;
        private InputAction lookAction;
        private InputAction jumpAction;
        private InputAction sprintAction;
        private InputAction toggleCameraAction;
        private InputAction flashlightAction;
        private InputAction weaponAction;
        private PlayerMovement movement;

        /// <summary>Direção desejada (WASD / analógico esquerdo / joystick de tela), cada eixo entre -1 e 1.</summary>
        public Vector2 Move
        {
            get
            {
                Vector2 move = moveAction.ReadValue<Vector2>();
                if (mobileControls == null) return move;

                // Usa a fonte mais "inclinada", para teclado e joystick não se somarem.
                Vector2 touch = mobileControls.Move;
                return touch.sqrMagnitude > move.sqrMagnitude ? touch : move;
            }
        }

        /// <summary>Movimento da câmera (mouse / analógico direito).</summary>
        public Vector2 Look => lookAction.ReadValue<Vector2>();

        /// <summary>Arrasto do dedo neste frame, em pixels. Zero se não houver controles de toque.</summary>
        public Vector2 TouchLook => mobileControls != null ? mobileControls.Look : Vector2.zero;

        /// <summary>
        /// True se o último Look veio de um gamepad. O mouse envia "quanto moveu neste frame" (já é um delta),
        /// já o analógico envia "quão inclinado está" (precisa ser multiplicado por Time.deltaTime).
        /// </summary>
        public bool IsLookFromGamepad => lookAction.activeControl?.device is Gamepad;

        /// <summary>True apenas no frame em que o botão de alternar câmera foi apertado.</summary>
        public bool ToggleCameraPressed => toggleCameraAction.WasPressedThisFrame() || (mobileControls != null && mobileControls.ToggleCameraPressed);

        /// <summary>True apenas no frame em que o botão de pulo foi apertado.</summary>
        public bool JumpPressed => jumpAction.WasPressedThisFrame() || (mobileControls != null && mobileControls.JumpPressed);

        /// <summary>Botão de pulo segurado (debaixo d'água: subir).</summary>
        public bool JumpHeld => jumpAction.IsPressed() || (mobileControls != null && mobileControls.JumpHeld);

        /// <summary>True apenas no frame em que o botão da lanterna foi apertado (F / Y do gamepad / botão Lanterna na tela).</summary>
        public bool FlashlightPressed => (flashlightAction != null && flashlightAction.WasPressedThisFrame()) || (mobileControls != null && mobileControls.FlashlightPressed);

        /// <summary>True apenas no frame em que o botão da arma foi apertado (Q / X do gamepad / botão Arma na tela): saca ou guarda.</summary>
        public bool WeaponPressed => (weaponAction != null && weaponAction.WasPressedThisFrame()) || (mobileControls != null && mobileControls.WeaponPressed);

        /// <summary>Botão Arma da tela: aceso com o machado na mão; apagado enquanto não há arma.</summary>
        public void ShowWeapon(bool armed, bool available)
        {
            if (mobileControls != null) mobileControls.SetWeapon(armed, available);
        }

        /// <summary>Mostra no botão da tela se a lanterna está ligada.</summary>
        public void ShowFlashlight(bool on)
        {
            if (mobileControls != null) mobileControls.SetFlashlight(on);
        }

        /// <summary>True apenas no frame em que o botão de ataque foi apertado (só na tela, por enquanto).</summary>
        public bool AttackPressed => mobileControls != null && mobileControls.AttackPressed;

        /// <summary>Correr: teclado/gamepad enquanto a tecla estiver segurada; na tela, liga/desliga pelo botão.</summary>
        public bool Sprinting => sprintAction.IsPressed() || (mobileControls != null && mobileControls.SprintOn);

        /// <summary>Desliga a corrida do botão de tela (a energia acabou). A corrida não religa sozinha: o jogador decide tocar de novo.</summary>
        public void CancelSprint()
        {
            if (mobileControls != null) mobileControls.SetSprint(false);
        }

        private void Awake()
        {
            if (inputActions == null)
            {
                Debug.LogError($"{nameof(PlayerInputReader)}: 'Input Actions' não foi atribuído no Inspector.", this);
                enabled = false;
                return;
            }

            actionMap = inputActions.FindActionMap(ActionMapName, throwIfNotFound: true);
            moveAction = actionMap.FindAction("Move", throwIfNotFound: true);
            lookAction = actionMap.FindAction("Look", throwIfNotFound: true);
            jumpAction = actionMap.FindAction("Jump", throwIfNotFound: true);
            sprintAction = actionMap.FindAction("Sprint", throwIfNotFound: true);
            toggleCameraAction = actionMap.FindAction("ToggleCamera", throwIfNotFound: true);
            flashlightAction = actionMap.FindAction("Flashlight", throwIfNotFound: false);
            weaponAction = actionMap.FindAction("Weapon", throwIfNotFound: false);
            movement = GetComponent<PlayerMovement>();
        }

        // O botão de pulo da tela muda de nome na água: Mergulhar (apagado onde é raso demais) e Subir.
        private void LateUpdate()
        {
            if (mobileControls == null || movement == null) return;

            switch (movement.JumpRole)
            {
                case JumpButtonRole.Dive:
                    mobileControls.SetJumpButton("Mergulhar", !movement.CanDive);
                    break;
                case JumpButtonRole.Rise:
                    mobileControls.SetJumpButton("Subir", false);
                    break;
                default:
                    mobileControls.SetJumpButton("Pular", false);
                    break;
            }
        }

        // As Actions só enviam valores enquanto o Action Map estiver habilitado.
        private void OnEnable() => actionMap?.Enable();

        private void OnDisable() => actionMap?.Disable();
    }
}
