using System;
using System.Collections;
using System.IO;
using System.Text;
using BepInEx.Configuration;
using UnityEngine;

namespace VoyageRecorder
{
    public sealed partial class Plugin
    {
        internal ChartroomClient SiteClient { get; private set; }
        internal RaceTracker ActiveRace { get; } = new RaceTracker();
        private VoyageBoardUI boardUI;
        private ConfigEntry<string> githubClientId;

        internal static bool CanOpenBoardFromWorld() =>
            instance != null && !instance.IsVoyageBoardOpen && (instance.boardUI == null || instance.boardUI.CanReopenFromWorld);

        internal static void OpenBoardFromWorld() => instance?.OpenVoyageBoard(resumePinned: true);

        private void InitVoyageBoard(ConfigFile config)
        {
            SiteClient = new ChartroomClient();
            githubClientId = config.Bind("Chartroom Voyages", "GitHub OAuth Client ID", "",
                "Optional override for the built-in GitHub OAuth App Client ID (Device Flow). Leave blank to use the default.");
        }

        private Coroutine spawnBoardsRoutine;

        internal void EnsureCapitalBoardsWhenPlaying()
        {
            if (spawnBoardsRoutine != null) StopCoroutine(spawnBoardsRoutine);
            spawnBoardsRoutine = StartCoroutine(SpawnBoardsOncePlaying());
        }

        private IEnumerator SpawnBoardsOncePlaying()
        {
            var wait = new WaitForSecondsRealtime(0.5f);
            while (!GameState.playing || GameState.currentlyLoading || GameState.justStarted) yield return wait;
            spawnBoardsRoutine = null;
            CapitalBoards.EnsureAllSpawned();
        }

        internal string CurrentWorldFriendlyName()
        {
            try
            {
                WorldInfo world = Discoveries.World();
                if (world == null || !world.Scrambled) return "Vanilla Sailwind";
                return "Scrambled Seas seed " + world.Seed;
            }
            catch
            {
                return "Vanilla Sailwind";
            }
        }

        internal int? CurrentWorldSeed()
        {
            try
            {
                WorldInfo world = Discoveries.World();
                return world != null && world.Scrambled ? world.Seed : (int?)null;
            }
            catch { return null; }
        }

        partial void OnPortEvent(int island, bool arrived)
        {
            if (!ActiveRace.Active || !CanRead) return;
            Vector3 globe = PlayerGlobe();
            CheckActiveRace(globe, arrived ? island : (int?)null, arrived ? (int?)null : island);
        }

        internal string EffectiveGitHubClientId =>
            !string.IsNullOrWhiteSpace(githubClientId?.Value) ? githubClientId.Value.Trim() : ChartroomClient.DefaultGitHubClientId;

        internal void OpenVoyageBoard(bool resumePinned = false)
        {
            if (!CanRead) return;
            if (boardUI == null)
            {
                var go = new GameObject("Voyage Recorder board UI");
                go.transform.SetParent(transform, false);
                boardUI = go.AddComponent<VoyageBoardUI>();
                boardUI.Init(this);
            }
            boardUI.Open(resumePinned);
        }

        internal bool IsVoyageBoardOpen => boardUI != null && boardUI.IsOpen;

        internal string CurrentWorldKey()
        {
            try
            {
                WorldInfo world = Discoveries.World();
                return VoyageExport.WorldKey(world) ?? "vanilla";
            }
            catch
            {
                return "vanilla";
            }
        }

        internal Vector3? CurrentPlayerGlobe()
        {
            if (!CanRead) return null;
            try { return PlayerGlobe(); }
            catch { return null; }
        }

        internal double CurrentGameHours => CanRead ? GameState.day * 24.0 + Sun.sun.globalTime : 0.0;

        /// <summary>
        /// Selects a course for active in-game race tracking. Starts recording if it isn't already on, so the
        /// entire race track is captured cleanly.
        /// </summary>
        internal void StartTrackingRace(ChartroomCatalog.CourseBoard course)
        {
            if (course == null) return;
            ActiveRace.Select(course);
            if (!recording && CanRead) StartRecording();
            // Seed current position immediately so standing at the start port registers as inside start.
            if (CanRead)
            {
                Vector3 globe = PlayerGlobe();
                ActiveRace.Update(globe.z, globe.x, CurrentGameHours);
            }
            Notify("Tracking race: " + course.Name);
        }

        internal void StopTrackingRace()
        {
            if (ActiveRace.Course == null) return;
            string name = ActiveRace.Course.Name;
            ActiveRace.Clear();
            Notify("Stopped tracking " + name);
        }

        /// <summary>
        /// Called on each recorded position and port arrival/departure to evaluate active race checkpoints and
        /// automatically write <c>race-start</c>, <c>race-checkpoint</c>, and <c>race-finish</c> markers.
        /// </summary>
        private void CheckActiveRace(Vector3 globe, int? arrivedIsland = null, int? departedIsland = null)
        {
            if (!ActiveRace.Active || !CanRead) return;
            var update = ActiveRace.Update(globe.z, globe.x, CurrentGameHours, arrivedIsland, departedIsland);
            if (update.Kind == RaceTracker.RaceEventKind.None) return;

            try
            {
                if (!string.IsNullOrEmpty(update.MarkerEvent))
                {
                    if (NavigatorReplacesPositions) WriteSidecarPosition(update.MarkerEvent, GameState.currentBoat, globe, withId: true);
                    else WriteMark(update.MarkerEvent, update.MarkerEvent.Replace('-', ' '), GameState.currentBoat, globe);
                }
                Notify(update.Message);
            }
            catch (Exception exception)
            {
                ReadingFailed(exception);
            }
        }

        /// <summary>
        /// Exports the current slot's JSONL log to a Chartroom-compatible <c>.voyage.json</c> file on disk
        /// under the Voyage Recorder exports folder and returns its export payload and file path.
        /// </summary>
        internal VoyageExport.ExportResult ExportCurrentVoyage(bool raceStretchOnly, string name, out string savedPath)
        {
            savedPath = null;
            string logPath = CurrentLogPath();
            string sidecarPath = CurrentSidecarTrackPath();
            bool hasPrimary = File.Exists(logPath);
            bool hasSidecar = File.Exists(sidecarPath);
            if (!hasPrimary && !hasSidecar)
                throw new InvalidOperationException("No recording file exists for this save slot yet.");

            var parsed = hasPrimary ? VoyageExport.ParseJsonl(File.ReadAllText(logPath, Encoding.UTF8)) : new VoyageExport.ParsedLog();
            if (hasSidecar)
            {
                var sidecar = VoyageExport.ParseJsonl(File.ReadAllText(sidecarPath, Encoding.UTF8));
                parsed = VoyageExport.MergeSidecarLog(parsed, sidecar);
            }
            var exported = VoyageExport.BuildVoyageJson(parsed, Version, raceStretchOnly, name: name ?? "", includeMarks: true);

            string exportsDir = Path.Combine(Path.GetDirectoryName(logPath) ?? ".", "exports");
            Directory.CreateDirectory(exportsDir);
            string safeName = SanitizeFileName(string.IsNullOrWhiteSpace(name) ? (raceStretchOnly ? "race" : "voyage") : name);
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            savedPath = Path.Combine(exportsDir, safeName + "-" + stamp + ".voyage.json");
            File.WriteAllText(savedPath, exported.Json, Encoding.UTF8);
            return exported;
        }

        internal void OpenBrowserFallback(string formUrl, string savedFilePath)
        {
            try { Application.OpenURL(formUrl); }
            catch (Exception ex) { Logger.LogWarning("Could not open browser URL: " + ex.Message); }
            try
            {
                string folder = Path.GetDirectoryName(savedFilePath);
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                    System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + savedFilePath + "\"");
            }
            catch { /* non-fatal */ }
        }

        private static string SanitizeFileName(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(char.ToLowerInvariant(c));
                else if (c == ' ') sb.Append('-');
            }
            return sb.Length > 0 ? sb.ToString() : "voyage";
        }
    }
}
