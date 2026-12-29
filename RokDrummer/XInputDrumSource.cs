using System;
using System.Runtime.InteropServices;
using System.Text;
using Vortice.XInput;
using XInput = Vortice.XInput.XInput;
using XBtns = Vortice.XInput.GamepadButtons;

namespace RokDrummer
{
    internal sealed class XInputDrumSource : IDrumInputSource
    {
        private const XBtns PadMask = XBtns.A | XBtns.B | XBtns.X | XBtns.Y |
            XBtns.LeftThumb | XBtns.RightThumb | XBtns.LeftShoulder | XBtns.RightShoulder |
            XBtns.DPadUp | XBtns.DPadDown;

        private const XBtns XboxSnare = XBtns.RightThumb | XBtns.B;
        private const XBtns XboxYellow = XBtns.RightThumb | XBtns.Y;
        private const XBtns XboxBlue = XBtns.RightThumb | XBtns.X;
        private const XBtns XboxGreen = XBtns.RightThumb | XBtns.A;
        private const XBtns XboxOpen = XBtns.DPadUp | XBtns.RightShoulder | XBtns.Y;
        private const XBtns XboxClosed = XboxOpen | XBtns.LeftThumb;
        private const XBtns XboxRide = XBtns.DPadDown | XBtns.RightShoulder | XBtns.X;
        private const XBtns XboxCrash = XBtns.RightShoulder | XBtns.A;

        private const XBtns PS3Snare = XBtns.LeftThumb | XBtns.A;
        private const XBtns PS3Yellow = XBtns.LeftThumb | XBtns.X;
        private const XBtns PS3Blue = XBtns.LeftThumb | XBtns.Y;
        private const XBtns PS3Green = XBtns.LeftThumb | XBtns.B;
        private const XBtns PS3Open = XBtns.DPadUp | XBtns.RightThumb | XBtns.X;
        private const XBtns PS3Closed = PS3Open | XBtns.RightShoulder;
        private const XBtns PS3Ride = XBtns.DPadDown | XBtns.RightThumb | XBtns.Y;
        private const XBtns PS3Crash = XBtns.RightThumb | XBtns.B;

        private readonly int player;
        private readonly DrumControllerProfile profile;
        private Gamepad lastGamepad;

        public XInputDrumSource(int player, DrumControllerProfile profile)
        {
            this.player = player;
            this.profile = profile;
        }

        public string DisplayName => "XInput player " + (player + 1) + " / " +
    (profile == DrumControllerProfile.StageTour ? "Stage Tour" : profile.ToString());
        public bool IsConnected => IsSlotConnected(player);
        public static bool IsSlotConnected(int slot) => XInput.GetCapabilities(slot, DeviceQueryType.Any, out _);

        [DllImport("xinput1_3.dll", EntryPoint = "#103")]
        private static extern void PowerOff(int controller);
        public static void TurnOff(int slot) => PowerOff(slot);

        public bool TryRead(DrumInputFrame frame)
        {
            frame.Clear();
            // Exactly one XInput snapshot; velocity and buttons come from that same report.
            if (!XInput.GetState(player, out var state)) return false;
            lastGamepad = state.Gamepad;
            Decode(lastGamepad, profile, frame);
            return true;
        }

        private static bool Has(XBtns state, XBtns flag) => (state & flag) == flag;

        // Pure decoder, independent of WinForms and physical device availability.
        public static void Decode(Gamepad gamepad, DrumControllerProfile profile, DrumInputFrame frame)
        {
            frame.Clear();
            var buttons = gamepad.Buttons;
            var pad = buttons & PadMask;
            bool rb1 = profile == DrumControllerProfile.RockBand1;
            bool ps3 = profile == DrumControllerProfile.PS3EKit;
            bool gh5 = profile == DrumControllerProfile.PS3GH5Kit;

            var snare = ps3 ? PS3Snare : gh5 ? XBtns.A : rb1 ? XBtns.B : XboxSnare;
            var yellow = rb1 ? XBtns.Y : ps3 ? PS3Yellow : XboxYellow;
            var blue = rb1 ? XBtns.X : gh5 ? XBtns.Y : ps3 ? PS3Blue : XboxBlue;
            var green = rb1 ? XBtns.A : gh5 ? XBtns.B : ps3 ? PS3Green : XboxGreen;
            var open = gh5 && !rb1 ? XBtns.X : ps3 ? PS3Open : XboxOpen;
            var closed = ps3 ? PS3Closed : XboxClosed;
            var ride = ps3 ? PS3Ride : XboxRide;
            var crash = gh5 ? XBtns.RightShoulder : ps3 ? PS3Crash : XboxCrash;
            var pedal = ps3 ? XBtns.RightShoulder : XBtns.LeftThumb;

            // Preserve the legacy GH5 flam combination (Xbox-style), as well as
            // the exact-match behavior of every existing RB/PS3 profile.
            var flam = (ps3 ? PS3Snare : rb1 ? XBtns.B : XboxSnare) |
                       (ps3 ? PS3Yellow : rb1 ? XBtns.Y : XboxYellow);
            int velocity = CalculateVelocity(gamepad);
            if (pad == flam) frame.Hold(DrumPad.Flam, velocity);
            else
            {
                if (pad == snare) frame.Hold(DrumPad.Snare, velocity);
                if (pad == yellow) frame.Hold(DrumPad.TomYellow, velocity);
            }
            if (pad == blue) frame.Hold(DrumPad.TomBlue, velocity);
            if (pad == green) frame.Hold(DrumPad.TomGreen, velocity);
            if (!rb1)
            {
                if (pad == closed) frame.Hold(DrumPad.HiHatClosed, velocity);
                else if (pad == open) frame.Hold(DrumPad.HiHatOpen, velocity);
                if (pad == ride) frame.Hold(DrumPad.Ride, velocity);
                if (pad == crash) frame.Hold(DrumPad.Crash, velocity);
                if (pad == pedal) frame.Hold(DrumPad.HiHatPedal, velocity);
            }
            if (pad == XBtns.LeftShoulder) frame.Hold(DrumPad.KickPedal, velocity);

            DrumNavigation nav = DrumNavigation.None;
            if (Has(buttons, XBtns.DPadLeft)) nav |= DrumNavigation.PreviousKit;
            if (Has(buttons, XBtns.DPadRight)) nav |= DrumNavigation.NextKit;
            if (Has(buttons, XBtns.DPadUp)) nav |= DrumNavigation.VolumeUp;
            if (Has(buttons, XBtns.DPadDown)) nav |= DrumNavigation.VolumeDown;
            if (Has(buttons, XBtns.Start)) nav |= DrumNavigation.PlayPause;
            frame.NavigationHeld = nav;
            // DPad up/down are also part of cymbal combos. Do not change volume
            // when a drummer plays a cymbal or when the combo is released.
            var allowed = nav;
            if ((pad & ~(XBtns.DPadUp | XBtns.DPadDown)) != 0)
                allowed &= ~(DrumNavigation.VolumeUp | DrumNavigation.VolumeDown);
            frame.NavigationAllowed = allowed;
        }

        // Keep the existing velocity response curve for face-button pads;
        // use full velocity for digital pedal/shoulder-only reports.
        public static int CalculateVelocity(Gamepad gamepad)
        {
            var buttons = gamepad.Buttons;
            float raw;
            if (Has(buttons, XBtns.A)) raw = gamepad.RightThumbY + 32768f;
            else if (Has(buttons, XBtns.B)) raw = -gamepad.LeftThumbX + 32768f;
            else if (Has(buttons, XBtns.X)) raw = -gamepad.RightThumbX + 32768f;
            else if (Has(buttons, XBtns.Y)) raw = gamepad.LeftThumbY + 32768f;
            else return buttons == 0 ? 0 : 127;
            return Math.Min(127, (int)(Math.Max(0.15f, raw / 32768f) * 1.30f * 127f));
        }

        public bool HasDiagnosticActivity => lastGamepad.Buttons != 0;

        public string GetDiagnosticText(DrumInputFrame frame)
        {
            var g = lastGamepad;
            var text = new StringBuilder("DEBUG = ").Append(DisplayName)
                .Append(" | Buttons: ").Append(g.Buttons)
                .Append(" | LX/LY: ").Append(g.LeftThumbX).Append('/').Append(g.LeftThumbY)
                .Append(" | RX/RY: ").Append(g.RightThumbX).Append('/').Append(g.RightThumbY)
                .Append(" | LT/RT: ").Append(g.LeftTrigger).Append('/').Append(g.RightTrigger)
                .Append(" | Pads: ");
            int active = frame.HeldPads | frame.StrikePads;
            for (int i = 0; i < DrumInputFrame.PadCount; i++)
                if ((active & (1 << i)) != 0)
                    text.Append((DrumPad)i).Append('=').Append(frame.Velocity(i)).Append(' ');
            if (active == 0) text.Append("None");
            return text.ToString();
        }

        public void Dispose() { } // XInput has no per-device handle to close.
    }
}

