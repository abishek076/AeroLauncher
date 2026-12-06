using SharpDX.XInput;
using System;
using System.Runtime.InteropServices;

namespace MinimalGameLauncher.Services
{
    public enum GamepadAction
    {
        NavigateUp,
        NavigateDown,
        NavigateLeft,
        NavigateRight,
        Confirm,
        Back,
        AddGame,
        EditGame,
        Settings
    }

    public readonly record struct GamepadSnapshot(bool IsConnected, GamepadButtonFlags Buttons);

    public class GamepadService
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        private readonly Func<IntPtr> _getForegroundWindow;
        private readonly Func<GamepadSnapshot> _readGamepadState;

        private IntPtr _windowHandle = IntPtr.Zero;
        private GamepadButtonFlags _previousButtons = GamepadButtonFlags.None;
        private bool _wasBlocked = false;

        public bool IsSuspended { get; private set; }

        public event Action<GamepadAction>? ActionTriggered;

        public GamepadService(
            Func<IntPtr>? getForegroundWindow = null,
            Func<GamepadSnapshot>? readGamepadState = null)
        {
            _getForegroundWindow = getForegroundWindow ?? GetForegroundWindow;
            _readGamepadState = readGamepadState ?? CreateDefaultXInputReader();
        }

        private static Func<GamepadSnapshot> CreateDefaultXInputReader()
        {
            Controller? controller = null;
            return () =>
            {
                controller ??= new Controller(UserIndex.One);
                if (!controller.IsConnected)
                    return new GamepadSnapshot(false, GamepadButtonFlags.None);

                return new GamepadSnapshot(true, controller.GetState().Gamepad.Buttons);
            };
        }

        public void AttachWindow(IntPtr windowHandle)
        {
            _windowHandle = windowHandle;
            SyncState();
        }

        public void Suspend()
        {
            IsSuspended = true;
            _wasBlocked = true;
        }

        public void Resume()
        {
            IsSuspended = false;
            _wasBlocked = true;
            SyncState();
        }

        public void SyncState()
        {
            var snapshot = _readGamepadState();
            _previousButtons = snapshot.IsConnected ? snapshot.Buttons : GamepadButtonFlags.None;
        }

        public void PollOnce()
        {
            var snapshot = _readGamepadState();
            if (!snapshot.IsConnected)
            {
                _previousButtons = GamepadButtonFlags.None;
                return;
            }

            // Layer 1: Hard OS-level foreground check and active-game suspension lock
            if (IsSuspended || _windowHandle == IntPtr.Zero || _getForegroundWindow() != _windowHandle)
            {
                _wasBlocked = true;
                _previousButtons = snapshot.Buttons;
                return;
            }

            // Layer 2: Absorb held buttons on the first tick after regaining focus or resuming
            if (_wasBlocked)
            {
                _wasBlocked = false;
                _previousButtons = snapshot.Buttons;
                return;
            }

            GamepadButtonFlags current = snapshot.Buttons;
            GamepadButtonFlags newlyPressed = current & ~_previousButtons;
            _previousButtons = current;

            if (newlyPressed == GamepadButtonFlags.None)
                return;

            if (newlyPressed.HasFlag(GamepadButtonFlags.Start)) ActionTriggered?.Invoke(GamepadAction.Settings);
            if (newlyPressed.HasFlag(GamepadButtonFlags.B)) ActionTriggered?.Invoke(GamepadAction.Back);
            if (newlyPressed.HasFlag(GamepadButtonFlags.DPadUp)) ActionTriggered?.Invoke(GamepadAction.NavigateUp);
            if (newlyPressed.HasFlag(GamepadButtonFlags.DPadDown)) ActionTriggered?.Invoke(GamepadAction.NavigateDown);
            if (newlyPressed.HasFlag(GamepadButtonFlags.DPadRight)) ActionTriggered?.Invoke(GamepadAction.NavigateRight);
            if (newlyPressed.HasFlag(GamepadButtonFlags.DPadLeft)) ActionTriggered?.Invoke(GamepadAction.NavigateLeft);
            if (newlyPressed.HasFlag(GamepadButtonFlags.A)) ActionTriggered?.Invoke(GamepadAction.Confirm);
            if (newlyPressed.HasFlag(GamepadButtonFlags.Y)) ActionTriggered?.Invoke(GamepadAction.AddGame);
            if (newlyPressed.HasFlag(GamepadButtonFlags.X)) ActionTriggered?.Invoke(GamepadAction.EditGame);
        }
    }
}