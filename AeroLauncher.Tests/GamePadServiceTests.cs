using MinimalGameLauncher.Services;
using SharpDX.XInput;
using System;
using System.Collections.Generic;
using Xunit;

namespace AeroLauncher.Tests
{
    public class GamepadServiceTests
    {
        private static readonly IntPtr LauncherHandle = new(1001);
        private static readonly IntPtr RunningGameHandle = new(2002);

        [Fact]
        public void PollOnce_WhenAnotherWindowIsInForeground_IgnoresAllButtons()
        {
            IntPtr activeWindow = RunningGameHandle;
            GamepadButtonFlags currentButtons = GamepadButtonFlags.A;

            var service = new GamepadService(
                getForegroundWindow: () => activeWindow,
                readGamepadState: () => new GamepadSnapshot(true, currentButtons));
            service.AttachWindow(LauncherHandle);

            var firedActions = new List<GamepadAction>();
            service.ActionTriggered += firedActions.Add;

            service.PollOnce();

            Assert.Empty(firedActions);
        }

        [Fact]
        public void PollOnce_WhenReturningFromGameWhileHoldingA_DoesNotTriggerConfirmUntilReleased()
        {
            IntPtr activeWindow = RunningGameHandle;
            GamepadButtonFlags currentButtons = GamepadButtonFlags.A;

            var service = new GamepadService(
                getForegroundWindow: () => activeWindow,
                readGamepadState: () => new GamepadSnapshot(true, currentButtons));
            service.AttachWindow(LauncherHandle);

            var firedActions = new List<GamepadAction>();
            service.ActionTriggered += firedActions.Add;

            // Tick while game is in front and A is held
            service.PollOnce();

            // Game exits; Aero Launcher becomes foreground while A is STILL held
            activeWindow = LauncherHandle;
            service.PollOnce();
            service.PollOnce();
            Assert.Empty(firedActions);

            // User releases A, then deliberately presses A inside Aero Launcher
            currentButtons = GamepadButtonFlags.None;
            service.PollOnce();

            currentButtons = GamepadButtonFlags.A;
            service.PollOnce();

            Assert.Single(firedActions);
            Assert.Equal(GamepadAction.Confirm, firedActions[0]);
        }

        [Fact]
        public void PollOnce_WhenSuspended_IgnoresInputEvenIfLauncherIsForeground()
        {
            GamepadButtonFlags currentButtons = GamepadButtonFlags.None;

            var service = new GamepadService(
                getForegroundWindow: () => LauncherHandle,
                readGamepadState: () => new GamepadSnapshot(true, currentButtons));
            service.AttachWindow(LauncherHandle);
            service.Suspend();

            var firedActions = new List<GamepadAction>();
            service.ActionTriggered += firedActions.Add;

            currentButtons = GamepadButtonFlags.A;
            service.PollOnce();

            Assert.Empty(firedActions);
        }

        [Fact]
        public void PollOnce_WhenForegroundAndButtonHeldAcrossTicks_FiresOnlyOncePerPress()
        {
            GamepadButtonFlags currentButtons = GamepadButtonFlags.None;

            var service = new GamepadService(
                getForegroundWindow: () => LauncherHandle,
                readGamepadState: () => new GamepadSnapshot(true, currentButtons));
            service.AttachWindow(LauncherHandle);

            var firedActions = new List<GamepadAction>();
            service.ActionTriggered += firedActions.Add;

            currentButtons = GamepadButtonFlags.DPadRight;
            service.PollOnce();
            service.PollOnce(); // Still held

            Assert.Single(firedActions);
            Assert.Equal(GamepadAction.NavigateRight, firedActions[0]);
        }
    }
}