using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace DailyKartCup.Kart
{
    /// <summary>
    /// Reads keyboard / gamepad every frame and turns it into a KartInputFrame.
    ///
    /// Controls:
    ///   W / Up arrow / right trigger   throttle
    ///   S / Down arrow / left trigger  brake / reverse
    ///   A D / arrows / left stick      steer
    ///   Space / Shift / A button        drift (hold while steering, release for a boost)
    ///   R / Select (View) button        restart
    ///   G                               show / hide ghosts
    ///   F1                              debug overlay
    ///
    /// Works with Unity's new Input System if it is installed, otherwise falls
    /// back to the old Input Manager, so the project runs either way.
    /// </summary>
    public class KartInput : MonoBehaviour
    {
        public KartInputFrame Current { get; private set; }

        /// <summary>True on the frame the restart key was pressed.</summary>
        public bool RestartPressed { get; private set; }
        public bool ToggleGhostsPressed { get; private set; }
        public bool ToggleDebugPressed { get; private set; }

        /// <summary>Set by the UI while a text box has focus, so typing "r" in your name doesn't restart.</summary>
        public static bool TypingInUi { get; set; }

        void Update()
        {
            float throttle = 0f, steer = 0f;
            bool drift = false, restart = false, ghosts = false, debug = false;

#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) throttle += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) throttle -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) steer += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) steer -= 1f;
                drift |= kb.spaceKey.isPressed || kb.leftShiftKey.isPressed;
                restart |= kb.rKey.wasPressedThisFrame;
                ghosts |= kb.gKey.wasPressedThisFrame;
                debug |= kb.f1Key.wasPressedThisFrame;
            }

            var pad = Gamepad.current;
            if (pad != null)
            {
                throttle += pad.rightTrigger.ReadValue() - pad.leftTrigger.ReadValue();
                steer += pad.leftStick.x.ReadValue();
                drift |= pad.buttonSouth.isPressed || pad.rightShoulder.isPressed;
                restart |= pad.selectButton.wasPressedThisFrame;
            }
#else
            throttle = Input.GetAxisRaw("Vertical");
            steer = Input.GetAxisRaw("Horizontal");
            drift = Input.GetKey(KeyCode.Space) || Input.GetKey(KeyCode.LeftShift);
            restart = Input.GetKeyDown(KeyCode.R);
            ghosts = Input.GetKeyDown(KeyCode.G);
            debug = Input.GetKeyDown(KeyCode.F1);
#endif

            if (TypingInUi)
            {
                throttle = steer = 0f;
                drift = restart = ghosts = debug = false;
            }

            Current = new KartInputFrame
            {
                Throttle = Mathf.Clamp(throttle, -1f, 1f),
                Steer = Mathf.Clamp(steer, -1f, 1f),
                Drift = drift,
            };
            RestartPressed = restart;
            ToggleGhostsPressed = ghosts;
            ToggleDebugPressed = debug;
        }
    }
}
