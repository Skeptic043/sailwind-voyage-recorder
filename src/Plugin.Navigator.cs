using System;
using System.Runtime.CompilerServices;
using BepInEx.Bootstrap;

namespace VoyageRecorder
{
    public sealed partial class Plugin
    {
        private const string VirtualCrewId = "com.zorkinian.virtualcrew";

        // The navigator's readings reach us: Virtual Crew is installed and new enough.
        private bool navigatorLinked;

        private static bool VirtualCrewInstalled =>
            Chainloader.PluginInfos.TryGetValue(VirtualCrewId, out var info) && info.Instance != null;

        private void FollowNavigator()
        {
            if (!VirtualCrewInstalled) return;
            try
            {
                navigatorLinked = ConnectNavigator();
            }
            catch (Exception exception)
            {
                // Virtual Crew before 0.4.0 has no API at all.
                log.LogInfo("Virtual Crew's navigator could not be followed: " + exception.Message);
            }
            WarnOutdatedVirtualCrew();
            navigatorFixes.SettingChanged += (_, __) => WarnOutdatedVirtualCrew();
        }

        // Apart from FollowNavigator, so a missing Virtual Crew type fails inside its try.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool ConnectNavigator() => new CrewNavigatorLink(RecordNavigatorFix, RecordReckoning).Connect();

        private void WarnOutdatedVirtualCrew()
        {
            if (navigatorFixes.Value && !navigatorLinked)
                LogOnce("Navigator fixes needs Virtual Crew 0.4.1 or newer. Until it is updated, no fixes are recorded and your real positions stay off the live chart.");
        }

        // With Navigator fixes on and Virtual Crew installed, the navigator's fixes stand in for your automatic
        // positions, so the chart shows what the navigator found unless you manually mark a location. An outdated
        // Virtual Crew counts too, so it never puts your real positions on the chart.
        // Manual marks, notes, ports and landfalls are still written.
        private bool NavigatorReplacesPositions => navigatorFixes.Value && VirtualCrewInstalled;

        // The fix with the boat, course, speed and wind when it was taken, but not where you really are.
        private void RecordNavigatorFix(NavigatorFix fix)
        {
            if (!recording || !navigatorFixes.Value || !CanRead) return;
            try
            {
                fix.Details = TakeReading(null, GameState.currentBoat, PlayerGlobe());
                fix.Day = fix.Details.Day;
                fix.Hour = fix.Details.Hour;
                fix.Sky = ReadSkyTime(fix.Hour);
                Write(LogFormat.Fix(fix), fix.Day, fix.Hour);
            }
            catch (Exception exception)
            {
                ReadingFailed(exception);
            }
        }

        // The run the navigator just reckoned from a chip log reading, as they reckoned it.
        private void RecordReckoning(ReckoningLeg leg)
        {
            if (!recording || !navigatorFixes.Value || !CanRead) return;
            try
            {
                leg.Day = GameState.day;
                leg.Hour = Sun.sun.globalTime;
                Write(LogFormat.Reckoning(leg), leg.Day, leg.Hour);
            }
            catch (Exception exception)
            {
                ReadingFailed(exception);
            }
        }

        private static string ReadSkyTime(double hour)
        {
            try
            {
                UnityEngine.Light sunLight = UnityEngine.RenderSettings.sun;
                UnityEngine.Transform sunTransform = sunLight != null ? sunLight.transform : Sun.sun?.transform;
                if (sunTransform == null) return null;
                double elevDeg = Math.Asin(Math.Max(-1.0, Math.Min(1.0, -sunTransform.forward.y))) * 180.0 / Math.PI;
                bool overcast = UnityEngine.RenderSettings.fogDensity > 0.0025f
                    || (sunLight != null && elevDeg > 5.0 && sunLight.intensity < 0.25f);
                return LogFormat.SkyTimeLabel(elevDeg, hour, overcast);
            }
            catch { return null; }
        }
    }
}
