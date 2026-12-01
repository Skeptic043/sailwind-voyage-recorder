using System;
using BepInEx.Bootstrap;
using BepInEx.Configuration;

namespace VoyageRecorder
{
    internal static partial class Discoveries
    {
        /// <summary>
        /// Climate's settings that shape its seasonal winds, read from its config by section and key, so Chartroom
        /// can draw the same winds. Null without Climate.
        /// </summary>
        public static ClimateInfo Climate()
        {
            ConfigFile config = ClimateConfig(out string version);
            if (config == null) return null;
            var climate = new ClimateInfo
            {
                Version = version,
                YearLength = ConfigSetting("Settings", "Days In A Year", config) as int?,
                CustomWinds = ConfigSetting("Settings", "Enable Custom Winds", config) as bool?,
                MaxWindSpeed = ConfigSetting("Wind Settings", "Maximum Trade Wind Speed", config) as int?
            };
            if (climate.YearLength == null || climate.CustomWinds == null || climate.MaxWindSpeed == null)
                Plugin.LogOnce("Voyage Recorder could not read all of Climate's wind settings, so recordings leave the missing ones out.");
            return climate;
        }

        /// <summary>Calls back when one of Climate's wind settings changes, if Climate is installed.</summary>
        public static void OnClimateChanged(Action changed)
        {
            ConfigFile config = ClimateConfig(out _);
            if (config == null) return;
            config.SettingChanged += (_, args) =>
            {
                string key = args?.ChangedSetting?.Definition?.Key;
                if (key == "Days In A Year" || key == "Enable Custom Winds" || key == "Maximum Trade Wind Speed") changed();
            };
        }

        private const string ClimateId = "com.raddude.climate";

        /// <summary>Whether Windicators' Knots Conversion is on, read from its config each time, so a change applies at once.</summary>
        public static bool WindicatorsKnots =>
            Chainloader.PluginInfos.TryGetValue("com.nandbrew.Windicators", out var info) && info.Instance != null
            && ConfigSetting("Settings", "Knots Conversion", info.Instance.Config) is bool on && on;

        private static ConfigFile ClimateConfig(out string version)
        {
            version = null;
            if (!Chainloader.PluginInfos.TryGetValue(ClimateId, out var info) || info.Instance == null) return null;
            version = info.Metadata.Version?.ToString();
            return info.Instance.Config;
        }

        private static object ConfigSetting(string section, string key, ConfigFile config)
        {
            var definition = new ConfigDefinition(section, key);
            return config.ContainsKey(definition) ? config[definition].BoxedValue : null;
        }
    }
}
