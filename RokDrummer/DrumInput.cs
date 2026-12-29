using System;

namespace RokDrummer
{
    // Stable logical pad indexes used by the sample bank and drum display.
    internal enum DrumPad
    {
        Snare, Flam, TomYellow, TomBlue, TomGreen, HiHatOpen, HiHatClosed,
        Ride, Crash, KickPedal, HiHatPedal, Count
    }

    [Flags]
    internal enum DrumNavigation
    {
        None = 0, PreviousKit = 1, NextKit = 2, VolumeUp = 4, VolumeDown = 8, PlayPause = 16
    }

    internal enum DrumControllerProfile
    {
        RockBand1, RockBand2, RockBand4, PS3EKit, PS3GH5Kit, PS4RB4, StageTour
    }

    // Reusable, transport-independent poll result. Explicit strikes allow event-driven
    // hardware to report a retrigger even if a pad is still held from its previous hit.
    internal sealed class DrumInputFrame
    {
        public const int PadCount = (int)DrumPad.Count;
        private readonly int[] velocities = new int[PadCount];
        public int HeldPads { get; private set; }
        public int StrikePads { get; private set; }
        public DrumNavigation NavigationHeld { get; set; }
        public DrumNavigation NavigationAllowed { get; set; }

        public static int Bit(DrumPad pad) => 1 << (int)pad;
        public int Velocity(int pad) => velocities[pad];

        public void Clear()
        {
            HeldPads = StrikePads = 0;
            NavigationHeld = NavigationAllowed = DrumNavigation.None;
            // Velocities are only read for pads present in either bitmask.
        }

        public void Hold(DrumPad pad, int velocity)
        {
            HeldPads |= Bit(pad);
            velocities[(int)pad] = Math.Max(0, Math.Min(127, velocity));
        }

        public void Strike(DrumPad pad, int velocity)
        {
            StrikePads |= Bit(pad);
            velocities[(int)pad] = Math.Max(0, Math.Min(127, velocity));
        }

        public void ForceClosedHiHat()
        {
            int open = Bit(DrumPad.HiHatOpen);
            int closed = Bit(DrumPad.HiHatClosed);
            if (((HeldPads | StrikePads) & open) == 0) return;
            int velocity = velocities[(int)DrumPad.HiHatOpen];
            if (((HeldPads | StrikePads) & closed) != 0)
                velocity = Math.Max(velocity, velocities[(int)DrumPad.HiHatClosed]);
            if ((HeldPads & open) != 0) HeldPads = (HeldPads & ~open) | closed;
            if ((StrikePads & open) != 0) StrikePads = (StrikePads & ~open) | closed;
            velocities[(int)DrumPad.HiHatClosed] = velocity;
        }
    }

    internal interface IDrumInputSource : IDisposable
    {
        string DisplayName { get; }
        bool IsConnected { get; }
        // Fill the frame with the current held state and any newly received strikes.
        // Return false only when disconnected. No new reports is not a disconnection.
        bool TryRead(DrumInputFrame frame);
        bool HasDiagnosticActivity { get; }
        string GetDiagnosticText(DrumInputFrame frame);
    }

    internal struct DrumInputChanges
    {
        public int Hits;
        public int Releases;
        public DrumNavigation Navigation;
    }

    internal sealed class DrumInputTracker
    {
        private int previousPads;
        private DrumNavigation previousNavigation;

        public DrumInputChanges Advance(DrumInputFrame frame)
        {
            int active = frame.HeldPads | frame.StrikePads;
            var changes = new DrumInputChanges
            {
                Hits = (active & ~previousPads) | frame.StrikePads,
                Releases = previousPads & ~active,
                Navigation = frame.NavigationHeld & ~previousNavigation & frame.NavigationAllowed
            };
            previousPads = active;
            previousNavigation = frame.NavigationHeld;
            return changes;
        }

        public int Reset()
        {
            int releases = previousPads;
            previousPads = 0;
            previousNavigation = DrumNavigation.None;
            return releases;
        }
    }
}

