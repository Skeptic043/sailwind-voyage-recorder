using UnityEngine;

namespace VoyageRecorder
{
    public sealed partial class Plugin
    {
        internal enum RecordingArea { Anywhere, AboardOnly, AshoreOnly }

        // Tracks whether the player actually entered sleep, so blocked FallAsleep calls (for example
        // waiting for crew in coop) and LeaveBed's extra WakeUp call do not write repeat or stray events.
        private bool asleep;

        internal bool OnFallAsleep()
        {
            if (!GameState.sleeping || asleep) return false;
            asleep = true;
            return true;
        }

        internal bool OnWakeUp()
        {
            if (!asleep || GameState.sleeping) return false;
            asleep = false;
            return true;
        }

        internal static bool AllowsPosition(RecordingArea area, Transform boat, bool manual = false, bool wakingInTavern = false)
        {
            if (area == RecordingArea.AshoreOnly)
            {
                return boat == null && !GameState.recovering && !PlayerSwimming.swimming && !PlayerSwimming.inShallowWater &&
                    ((!manual && (wakingInTavern || (GameState.sleeping && GameState.sleepingInTavern))) ||
                     Discoveries.IslandUnderfoot() != null);
            }

            // The old aboard-only setting only filtered automatic readings.
            return area != RecordingArea.AboardOnly || manual || boat != null;
        }
    }
}
