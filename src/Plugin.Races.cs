using System;
using System.Collections;
using System.IO;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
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
                "Optional override for the built-in GitHub App Client ID (Device Flow, scoped to Chartroom Voyages issues only). Leave blank to use the default.");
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

        internal void CloseVoyageBoardFromEscape() => boardUI?.CloseFromEscape();

        // Escape closes the Chartroom Voyages board without opening Sailwind's pause menu, matching native menus.
        [HarmonyPatch(typeof(StartMenu), "LateUpdate")]
        private static class VoyageBoardEscapePatch
        {
            private static bool Prefix()
            {
                if (instance == null || !instance.IsVoyageBoardOpen) return true;
                if (!Input.GetKeyDown(KeyCode.Escape) && !Input.GetKeyDown(KeyCode.F10) && !Input.GetKeyDown(KeyCode.JoystickButton6)) return true;
                instance.CloseVoyageBoardFromEscape();
                return false;
            }
        }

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

        // Kept in the save's mod data, so a race goes back to where it was whenever that save is loaded.
        private const string RaceKey = Id + ".race";

        [HarmonyPatch(typeof(SaveLoadManager), nameof(SaveLoadManager.SaveModData))]
        private static class SaveRacePatch
        {
            private static void Postfix()
            {
                if (instance == null || GameState.modData == null) return;
                // Just after loading, recording is still waiting for the player to be in the game.
                string race = instance.ActiveRace.Save(instance.recording || instance.startWhenPlaying != null);
                if (race != null) GameState.modData[RaceKey] = race;
                else GameState.modData.Remove(RaceKey);
            }
        }

        // Returns whether the save was recording a race, which then goes on being recorded.
        private bool ContinueSavedRace()
        {
            if (GameState.modData == null || !GameState.modData.TryGetValue(RaceKey, out string race)) return false;
            try
            {
                return ActiveRace.Restore(race);
            }
            catch (Exception exception)
            {
                LogOnce("Voyage Recorder could not continue the saved race: " + exception);
                return false;
            }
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

        private readonly LogCache currentLog = new LogCache();
        private readonly LogCache currentSidecar = new LogCache();

        /// <summary>
        /// Loads and merges the current slot's JSONL log (plus hidden Navigator fixes sidecar if present).
        /// </summary>
        internal VoyageExport.ParsedLog LoadCurrentLog()
        {
            string logPath = CurrentLogPath();
            string sidecarPath = CurrentSidecarTrackPath();
            bool hasPrimary = File.Exists(logPath);
            bool hasSidecar = File.Exists(sidecarPath);
            if (!hasPrimary && !hasSidecar)
                throw new InvalidOperationException("No recording file exists for this save slot yet.");

            var parsed = hasPrimary ? currentLog.Read(logPath) : new VoyageExport.ParsedLog();
            if (hasSidecar)
            {
                var sidecar = currentSidecar.Read(sidecarPath);
                parsed = VoyageExport.MergeSidecarLog(parsed, sidecar);
            }
            if (parsed.Points.Count < 2)
                throw new InvalidOperationException("Need at least two recorded positions to export a voyage.");
            return parsed;
        }

        /// <summary>
        /// Exports a chosen index range of the loaded log to a Chartroom-compatible <c>.voyage.json</c> file on disk.
        /// </summary>
        internal VoyageExport.ExportResult ExportVoyageRange(VoyageExport.ParsedLog log, int fromIndex, int toIndex, string name, bool isRace, out string savedPath)
        {
            var exported = VoyageExport.BuildVoyageJson(log, Version, raceStretchOnly: false, name: name ?? "", includeMarks: true,
                fromIndex: fromIndex, toIndex: toIndex, includePlugins: isRace, includeUtc: isRace);
            string logPath = CurrentLogPath();
            string exportsDir = Path.Combine(Path.GetDirectoryName(logPath) ?? ".", "exports");
            Directory.CreateDirectory(exportsDir);
            string safeName = SanitizeFileName(string.IsNullOrWhiteSpace(name) ? (isRace ? "race" : "voyage") : name);
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            savedPath = Path.Combine(exportsDir, safeName + "-" + stamp + ".voyage.json");
            File.WriteAllText(savedPath, exported.Json, Encoding.UTF8);
            return exported;
        }

        internal string SaveCourseDraft(string courseId, string courseJson)
        {
            string logPath = CurrentLogPath();
            string exportsDir = Path.Combine(Path.GetDirectoryName(logPath) ?? ".", "exports");
            Directory.CreateDirectory(exportsDir);
            string safeName = SanitizeFileName(string.IsNullOrWhiteSpace(courseId) ? "race" : courseId);
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            string path = Path.Combine(exportsDir, safeName + "-" + stamp + ".course.json");
            File.WriteAllText(path, courseJson, Encoding.UTF8);
            return path;
        }

        internal System.Collections.Generic.HashSet<int> VisitedIslandNumbers()
        {
            var visited = new System.Collections.Generic.HashSet<int>();
            try
            {
                string logPath = CurrentLogPath();
                if (File.Exists(logPath))
                {
                    var parsed = currentLog.Read(logPath);
                    foreach (int isl in parsed.VisitedIslands) visited.Add(isl);
                }
            }
            catch { /* ignore read errors */ }
            try
            {
                if (atPort != null)
                {
                    int moored = Discoveries.IslandOf(atPort);
                    if (moored >= 0) visited.Add(moored);
                }
                var underfoot = Discoveries.IslandUnderfoot();
                if (underfoot != null && underfoot.islandIndex >= 0) visited.Add(underfoot.islandIndex);
            }
            catch { /* ignore runtime lookup errors */ }
            return visited;
        }

        internal System.Collections.Generic.List<ChartPreview.WorldIsland> CurrentWorldIslands(bool onlyVisited = true)
        {
            var result = new System.Collections.Generic.List<ChartPreview.WorldIsland>();
            if (Refs.islands == null || FloatingOriginManager.instance == null) return result;
            bool isVanilla = string.Equals(CurrentWorldKey(), "vanilla", StringComparison.OrdinalIgnoreCase);
            var visited = (!isVanilla && onlyVisited) ? VisitedIslandNumbers() : null;
            var specByNum = new System.Collections.Generic.Dictionary<int, ChartroomCatalog.IslandSpec>();
            foreach (var isl in ChartroomCatalog.VanillaIslands)
                if (isl.Number.HasValue) specByNum[isl.Number.Value] = isl;
            for (int i = 0; i < Refs.islands.Length; i++)
            {
                Transform t = Refs.islands[i];
                if (t == null) continue;
                if (visited != null && !visited.Contains(i)) continue;
                Vector3 globe = FloatingOriginManager.instance.GetGlobeCoords(t);
                specByNum.TryGetValue(i, out var spec);
                result.Add(new ChartPreview.WorldIsland
                {
                    IslandNumber = i,
                    Lat = globe.z,
                    Lon = globe.x,
                    ReachDeg = spec != null ? spec.ReachDeg : 0.06,
                    Secret = spec != null && spec.Secret
                });
            }
            return result;
        }

        internal System.Collections.Generic.List<VoyageExport.CourseStopInput> AvailableRaceStops(bool onlyVisited = true)
        {
            var stops = new System.Collections.Generic.List<VoyageExport.CourseStopInput>();
            string worldKey = CurrentWorldKey();
            if (string.Equals(worldKey, "vanilla", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var isl in ChartroomCatalog.VanillaIslands)
                {
                    if (!isl.Number.HasValue) continue;
                    stops.Add(new VoyageExport.CourseStopInput
                    {
                        IslandId = isl.Id,
                        Name = isl.Name,
                        Lat = isl.Lat,
                        Lon = isl.Lon,
                        Secret = isl.Secret
                    });
                }
            }
            else if (Port.ports != null && FloatingOriginManager.instance != null)
            {
                var visited = onlyVisited ? VisitedIslandNumbers() : null;
                var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Port port in Port.ports)
                {
                    if (port == null || !port.isActiveAndEnabled) continue;
                    if (visited != null)
                    {
                        int islandNum = Discoveries.IslandOf(port);
                        if (islandNum < 0 || !visited.Contains(islandNum)) continue;
                    }
                    string portName = port.GetPortName();
                    if (string.IsNullOrWhiteSpace(portName) || !seen.Add(portName)) continue;
                    Vector3 globe = FloatingOriginManager.instance.GetGlobeCoords(port.transform);
                    stops.Add(new VoyageExport.CourseStopInput
                    {
                        Name = portName.Trim(),
                        Lat = globe.z,
                        Lon = globe.x,
                        Secret = false
                    });
                }
            }
            stops.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return stops;
        }

        /// <summary>
        /// Exports the current slot's JSONL log to a Chartroom-compatible <c>.voyage.json</c> file on disk
        /// under the Voyage Recorder exports folder and returns its export payload and file path.
        /// </summary>
        internal VoyageExport.ExportResult ExportCurrentVoyage(bool raceStretchOnly, string name, out string savedPath)
        {
            var parsed = LoadCurrentLog();
            var exported = VoyageExport.BuildVoyageJson(parsed, Version, raceStretchOnly, name: name ?? "", includeMarks: true,
                includePlugins: raceStretchOnly, includeUtc: raceStretchOnly);

            string logPath = CurrentLogPath();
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
