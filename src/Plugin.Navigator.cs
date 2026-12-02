using System;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;

namespace VoyageRecorder
{
    public sealed partial class Plugin
    {
        private const string VirtualCrewId = "com.zorkinian.virtualcrew";

        /// <summary>
        /// Virtual Crew's navigator readings. Every finished reading goes through its public
        /// VirtualCrewManager.RecordNavigationResult; the patch is skipped without Virtual Crew.
        /// </summary>
        [HarmonyPatch]
        private static class NavigatorReadingPatch
        {
            // Whether Virtual Crew's readings reach Voyage Recorder: only then can they stand in for your position.
            internal static bool Hooked => target != null;
            private static MethodBase target;
            private static PropertyInfo method, isFailure, hasLat, lat, hasLon, lon, navigator, intelligence, crewName;

            private static bool Prepare()
            {
                if (target != null) return true;
                if (!Chainloader.PluginInfos.TryGetValue(VirtualCrewId, out var info) || info.Instance == null) return false;
                return Bind(info.Instance.GetType().Assembly) != null;
            }

            // The method to patch in Virtual Crew's assembly, or null without the parts fixes need. The binding check
            // calls this directly with Virtual Crew's DLL.
            internal static MethodBase Bind(Assembly virtualCrew)
            {
                Type manager = virtualCrew.GetType("SailwindVirtualCrew.VirtualCrewManager");
                Type result = virtualCrew.GetType("SailwindVirtualCrew.NavigationResult");
                MethodInfo record = manager?.GetMethod("RecordNavigationResult", BindingFlags.Public | BindingFlags.Instance, null, new[] { result }, null);
                navigator = manager?.GetProperty("Navigator", BindingFlags.Public | BindingFlags.Instance);
                intelligence = navigator?.PropertyType.GetProperty("Intelligence", BindingFlags.Public | BindingFlags.Instance);
                // Optional: the fix still records without the navigator's name.
                crewName = navigator?.PropertyType.GetProperty("Name", BindingFlags.Public | BindingFlags.Instance);
                PropertyInfo Read(string name) => result?.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                method = Read("Method");
                isFailure = Read("IsFailure");
                hasLat = Read("HasLatitude");
                lat = Read("Latitude");
                hasLon = Read("HasLongitude");
                lon = Read("Longitude");
                if (record == null || intelligence == null || method == null || isFailure == null
                    || hasLat == null || lat == null || hasLon == null || lon == null)
                {
                    LogOnce("Virtual Crew was found, but not the parts navigator fixes need, so they aren't recorded.");
                    return null;
                }
                return target = record;
            }

            private static MethodBase TargetMethod() => target;

            private static void Postfix(object __instance, object __0)
            {
                if (instance == null || __0 == null) return;
                try
                {
                    if ((bool)isFailure.GetValue(__0, null)) return;
                    double? fixLat = (bool)hasLat.GetValue(__0, null) ? LogFormat.QuarterDegree(Convert.ToDouble(lat.GetValue(__0, null))) : (double?)null;
                    double? fixLon = (bool)hasLon.GetValue(__0, null) ? LogFormat.QuarterDegree(Convert.ToDouble(lon.GetValue(__0, null))) : (double?)null;
                    if (fixLat == null && fixLon == null) return;
                    // Virtual Crew uses the crewman who started the reading; the navigator now is almost always the same
                    // one. Like Virtual Crew, take Intelligence 3 if there's none.
                    object crewman = navigator.GetValue(__instance, null);
                    int smarts = crewman != null ? (int)intelligence.GetValue(crewman, null) : 3;
                    string name = crewman != null ? crewName?.GetValue(crewman, null) as string : null;
                    instance.RecordNavigatorFix(LogFormat.ToolName(method.GetValue(__0, null)?.ToString()), fixLat, fixLon, LogFormat.NavigatorError(smarts), name);
                }
                catch (Exception exception)
                {
                    LogOnce("Voyage Recorder could not record a navigator fix: " + exception);
                }
            }
        }

        // With Navigator fixes on and Virtual Crew's readings reaching us, the navigator's fixes stand in for your
        // automatic positions, so the chart shows what the navigator found unless you manually mark a location.
        // Manual marks, notes, ports and landfalls are still written.
        private bool NavigatorReplacesPositions => navigatorFixes.Value && NavigatorReadingPatch.Hooked;

        // The fix with the boat, course, speed and wind when it was taken, but not where you really are.
        private void RecordNavigatorFix(string tool, double? lat, double? lon, double error, string navigatorName)
        {
            if (!recording || !navigatorFixes.Value || !CanRead) return;
            try
            {
                Reading details = TakeReading(null, GameState.currentBoat, PlayerGlobe());
                string sky = ReadSkyTime(details.Hour);
                var fix = new NavigatorFix { Day = details.Day, Hour = details.Hour, Tool = tool, Lat = lat, Lon = lon, Error = error, Navigator = navigatorName, Sky = sky, Details = details };
                Write(LogFormat.Fix(fix), fix.Day, fix.Hour);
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
