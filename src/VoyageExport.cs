using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace VoyageRecorder
{
    /// <summary>
    /// Reads a Voyage Recorder JSONL file and exports a Chartroom-compatible <c>sailwind-voyage</c> v1 JSON file,
    /// plus world keys and Chartroom Voyages issue bodies / fallback URLs.
    /// </summary>
    internal static class VoyageExport
    {
        public const string VoyageFormat = "sailwind-voyage";
        public const int VoyageVersion = 1;
        public const string RepoOwner = "Skeptic043";
        public const string RepoName = "sailwind-chartroom-voyages";
        public const string SiteBaseUrl = "https://skeptic043.github.io/sailwind-chartroom-voyages/";
        // GitHub rejects issue bodies over 65,536 characters; keep a comfortable margin for headers/markdown.
        public const int MaxInlineIssueBytes = 60000;

        private static readonly string[] WorldSettingKeys =
        {
            "seed", "islandSpread", "minArchipelagoSeparation", "minIslandSeparation",
            "lonMin", "lonMax", "latMin", "latMax", "borderExpander", "scrambler"
        };

        internal sealed class ParsedPoint
        {
            public string Id;
            public double T;
            public double? Utc;
            public double Lat;
            public double Lon;
            public double? Knots;
            public double? Course;
            public double? WindFrom;
            public double? WindKnots;
            public double? WindSpeed;
            public string Boat;
            public int? Hull;
            public string Event;
            public bool NewSession;
        }

        internal sealed class ParsedVisit
        {
            public string Kind; // "arrive" or "depart"
            public string Port;
            public int Island;
            public double T;
            public double? Utc;
        }

        internal sealed class ParsedLog
        {
            public string GameId = "";
            public Dictionary<string, object> World;
            public List<object> Plugins;
            // The latest game's Terra Incognita islands, as the session line gives them.
            public Dictionary<string, object> TerraIncognita;
            public readonly List<ParsedPoint> Points = new List<ParsedPoint>();
            public readonly List<ParsedVisit> Visits = new List<ParsedVisit>();
            public readonly HashSet<int> VisitedIslands = new HashSet<int>();

            public ParsedLog Copy()
            {
                var copy = new ParsedLog { GameId = GameId, World = World, Plugins = Plugins, TerraIncognita = TerraIncognita };
                copy.Points.AddRange(Points);
                copy.Visits.AddRange(Visits);
                copy.VisitedIslands.UnionWith(VisitedIslands);
                return copy;
            }
        }

        internal sealed class ExportResult
        {
            public string Json;
            public string WorldKey;
            public Dictionary<string, object> World;
            public int PointCount;
            public double StartT;
            public double EndT;
            public double DistanceNm;
            public string Boat;
            public bool HasRaceMarkers;
        }

        internal sealed class TrackAnchor
        {
            public int PointIndex;
            public double T;
            public string Label;
        }

        internal sealed class RaceCheckResult
        {
            public bool Valid;
            public string Summary;
        }

        internal sealed class CourseStopInput
        {
            public string IslandId;
            public string Name;
            public double Lat;
            public double Lon;
            public bool Secret;
        }

        /// <summary>
        /// Parses a Voyage Recorder JSONL string and returns the latest game's points, port visits, world, and plugins.
        /// Undone marks/race markers are excluded, matching Chartroom's log reader.
        /// </summary>
        public static ParsedLog ParseJsonl(string jsonl)
        {
            var parser = new LogParser();
            parser.Append(jsonl);
            return parser.Log;
        }

        /// <summary>Reads a log in one or more runs of whole lines.</summary>
        internal sealed class LogParser
        {
            public readonly ParsedLog Log = new ParsedLog();
            private string currentGame;
            private bool nextNewSession;
            private bool started;

            /// <summary>False, having read nothing, when these lines undo a mark and earlier lines were already read.</summary>
            public bool Append(string jsonl)
            {
                if (string.IsNullOrEmpty(jsonl)) return true;
                ParsedLog result = Log;
                var undone = new HashSet<string>(StringComparer.Ordinal);
                var rawLines = jsonl.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

                // First pass: collect undone mark ids so they can be skipped cleanly.
                var parsed = new List<Dictionary<string, object>>(rawLines.Length);
                foreach (string raw in rawLines)
                {
                    Dictionary<string, object> obj;
                    try { obj = SimpleJson.ParseObject(raw); }
                    catch { continue; }
                    if (obj == null) continue;
                    string type = obj.Str("type");
                    if (type == "undo")
                    {
                        string id = obj.Str("id");
                        if (!string.IsNullOrEmpty(id)) undone.Add(id);
                        continue;
                    }
                    parsed.Add(obj);
                }
                if (started && undone.Count > 0) return false;
                started = true;

                foreach (var obj in parsed)
                {
                    string type = obj.Str("type");
                    if (type == "session")
                    {
                        string game = obj.Str("game", "");
                        if (!string.IsNullOrEmpty(game) && !string.IsNullOrEmpty(currentGame) && game != currentGame)
                        {
                            result.Points.Clear();
                            result.Visits.Clear();
                            result.VisitedIslands.Clear();
                            result.TerraIncognita = null;
                        }
                        if (!string.IsNullOrEmpty(game))
                        {
                            currentGame = game;
                            result.GameId = game;
                        }
                        var world = obj.Obj("world");
                        if (world != null) result.World = world;
                        var plugins = obj.Arr("plugins");
                        if (plugins != null) result.Plugins = plugins;
                        var terra = obj.Obj("terraIncognita");
                        if (terra != null) result.TerraIncognita = terra;
                        nextNewSession = result.Points.Count > 0;
                        continue;
                    }

                    if (type == "position")
                    {
                        string id = obj.Str("id");
                        if (!string.IsNullOrEmpty(id) && undone.Contains(id)) continue;
                        int? day = obj.Int("day");
                        double? hour = obj.Num("hour");
                        double? lat = obj.Num("lat");
                        double? lon = obj.Num("lon");
                        if (!day.HasValue || !hour.HasValue || !lat.HasValue || !lon.HasValue) continue;
                        var point = new ParsedPoint
                        {
                            Id = id,
                            T = day.Value * 24.0 + hour.Value,
                            Utc = obj.Num("utc"),
                            Lat = lat.Value,
                            Lon = lon.Value,
                            Knots = obj.Num("knots"),
                            Course = obj.Num("course"),
                            WindFrom = obj.Num("windFrom"),
                            WindKnots = obj.Num("windKnots"),
                            WindSpeed = obj.Num("windSpeed"),
                            Boat = obj.Str("boat"),
                            Hull = obj.Int("hull"),
                            Event = obj.Str("event"),
                            NewSession = nextNewSession
                        };
                        nextNewSession = false;
                        result.Points.Add(point);
                        continue;
                    }

                    if (type == "port" || type == "depart")
                    {
                        int? day = obj.Int("day");
                        double? hour = obj.Num("hour");
                        string port = obj.Str("port");
                        if (!day.HasValue || !hour.HasValue || string.IsNullOrEmpty(port)) continue;
                        int islandNum = obj.Int("island") ?? -1;
                        if (islandNum >= 0) result.VisitedIslands.Add(islandNum);
                        result.Visits.Add(new ParsedVisit
                        {
                            Kind = type == "depart" ? "depart" : "arrive",
                            Port = port,
                            Island = islandNum,
                            T = day.Value * 24.0 + hour.Value,
                            Utc = obj.Num("utc")
                        });
                        continue;
                    }

                    if (type == "landfall")
                    {
                        int? islandNum = obj.Int("island");
                        if (islandNum.HasValue && islandNum.Value >= 0) result.VisitedIslands.Add(islandNum.Value);
                    }
                }

                return true;
            }
        }

        /// <summary>
        /// Merges a hidden <c>Navigator fixes</c> sidecar track into the primary parsed log when both belong to
        /// the same game, combining timed positions, race markers, and port visits in chronological order.
        /// </summary>
        public static ParsedLog MergeSidecarLog(ParsedLog primary, ParsedLog sidecar)
        {
            if (sidecar == null || (sidecar.Points.Count == 0 && sidecar.Visits.Count == 0))
                return primary ?? new ParsedLog();
            if (primary == null || (primary.Points.Count == 0 && primary.Visits.Count == 0 && string.IsNullOrEmpty(primary.GameId)))
                return sidecar;
            if (!string.IsNullOrEmpty(primary.GameId) && !string.IsNullOrEmpty(sidecar.GameId) &&
                !string.Equals(primary.GameId, sidecar.GameId, StringComparison.Ordinal))
                return primary;

            var merged = new ParsedLog
            {
                GameId = !string.IsNullOrEmpty(primary.GameId) ? primary.GameId : sidecar.GameId,
                World = primary.World ?? sidecar.World,
                Plugins = primary.Plugins ?? sidecar.Plugins,
                TerraIncognita = primary.TerraIncognita ?? sidecar.TerraIncognita
            };

            var combinedPoints = new List<ParsedPoint>(primary.Points.Count + sidecar.Points.Count);
            combinedPoints.AddRange(primary.Points);
            combinedPoints.AddRange(sidecar.Points);
            combinedPoints.Sort((a, b) => a.T.CompareTo(b.T));
            for (int i = 0; i < combinedPoints.Count; i++)
            {
                if (merged.Points.Count > 0 && Math.Abs(combinedPoints[i].T - merged.Points[merged.Points.Count - 1].T) < 1e-5
                    && string.Equals(combinedPoints[i].Event, merged.Points[merged.Points.Count - 1].Event, StringComparison.Ordinal))
                    continue;
                merged.Points.Add(combinedPoints[i]);
            }

            merged.Visits.AddRange(primary.Visits);
            merged.Visits.AddRange(sidecar.Visits);
            merged.Visits.Sort((a, b) => a.T.CompareTo(b.T));
            foreach (int isl in primary.VisitedIslands) merged.VisitedIslands.Add(isl);
            foreach (int isl in sidecar.VisitedIslands) merged.VisitedIslands.Add(isl);
            return merged;
        }

        /// <summary>
        /// Builds a <c>sailwind-voyage</c> v1 JSON export from the parsed log. When <paramref name="raceStretchOnly"/>
        /// is true and a <c>race-start</c> exists, exports from the last <c>race-start</c> through the last
        /// <c>race-finish</c> after it (or through the end of the log if no finish was marked).
        /// </summary>
        public static ExportResult BuildVoyageJson(
            ParsedLog log,
            string recorderVersion,
            bool raceStretchOnly,
            string name = "",
            string note = "",
            bool includeMarks = false,
            DateTime? exportedUtc = null,
            int? fromIndex = null,
            int? toIndex = null,
            bool includePlugins = false,
            bool includeUtc = false)
        {
            if (log == null || log.Points.Count < 2)
                throw new InvalidOperationException("Need at least two recorded positions to export a voyage.");

            int from = 0;
            int to = log.Points.Count - 1;
            bool hasRaceMarkers = false;

            if (fromIndex.HasValue || toIndex.HasValue)
            {
                from = Math.Max(0, Math.Min(log.Points.Count - 1, fromIndex ?? 0));
                to = Math.Max(from, Math.Min(log.Points.Count - 1, toIndex ?? (log.Points.Count - 1)));
                for (int i = from; i <= to; i++)
                {
                    if (log.Points[i].Event == "race-start" || log.Points[i].Event == "race-finish")
                    {
                        hasRaceMarkers = true;
                        break;
                    }
                }
            }
            else if (raceStretchOnly)
            {
                int lastStart = -1;
                for (int i = log.Points.Count - 1; i >= 0; i--)
                {
                    if (log.Points[i].Event == "race-start") { lastStart = i; break; }
                }
                if (lastStart >= 0)
                {
                    hasRaceMarkers = true;
                    from = lastStart;
                    int finish = -1;
                    for (int i = lastStart + 1; i < log.Points.Count; i++)
                    {
                        if (log.Points[i].Event == "race-finish") finish = i;
                    }
                    if (finish > lastStart) to = finish;
                }
            }

            var chosen = new List<ParsedPoint>(to - from + 1);
            bool pendingBreak = false;
            for (int i = from; i <= to; i++)
            {
                ParsedPoint p = log.Points[i];
                if (!includeMarks && p.Event == "mark")
                {
                    pendingBreak |= p.NewSession;
                    continue;
                }
                chosen.Add(pendingBreak && !p.NewSession ? CloneWithSessionBreak(p) : p);
                pendingBreak = false;
            }
            if (chosen.Count < 2)
                throw new InvalidOperationException("The selected stretch has fewer than two positions.");

            double startT = chosen[0].T;
            double endT = chosen[chosen.Count - 1].T;
            Dictionary<string, object> world = log.World ?? new Dictionary<string, object> { ["kind"] = "unknown" };

            var file = new Dictionary<string, object>
            {
                ["format"] = VoyageFormat,
                ["version"] = VoyageVersion,
                ["exported"] = (exportedUtc ?? DateTime.UtcNow).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
                ["chartroom"] = "voyage-recorder-" + (recorderVersion ?? ""),
                ["name"] = TrimMax(name, 80),
                ["note"] = TrimMax(note, 500),
                ["world"] = world,
                ["game"] = HashGameId(log.GameId)
            };

            if (includePlugins && log.Plugins != null) file["plugins"] = log.Plugins;
            // The game's Terra Incognita islands travel with the voyage, so a chart comparing it can draw them.
            if (log.TerraIncognita != null) file["terraIncognita"] = log.TerraIncognita;

            // When real-time race timing is needed, shift utc to elapsed seconds from 0 so wall-clock times never leave.
            double? baseUtc = null;
            if (includeUtc)
            {
                for (int i = 0; i < chosen.Count; i++)
                {
                    if (chosen[i].Utc.HasValue && (!baseUtc.HasValue || chosen[i].Utc.Value < baseUtc.Value))
                        baseUtc = chosen[i].Utc.Value;
                }
                foreach (ParsedVisit v in log.Visits)
                {
                    if (v.T < startT || v.T > endT) continue;
                    if (v.Utc.HasValue && (!baseUtc.HasValue || v.Utc.Value < baseUtc.Value))
                        baseUtc = v.Utc.Value;
                }
            }

            var exportedPoints = new List<object>(chosen.Count);
            for (int i = 0; i < chosen.Count; i++)
            {
                ParsedPoint p = chosen[i];
                var pt = new Dictionary<string, object>
                {
                    ["t"] = Round(p.T, 4),
                    ["lat"] = Round(p.Lat, 7),
                    ["lon"] = Round(p.Lon, 7)
                };
                if (includeUtc && baseUtc.HasValue && p.Utc.HasValue)
                    pt["utc"] = Round(Math.Max(0.0, p.Utc.Value - baseUtc.Value), 3);
                if (p.Knots.HasValue) pt["knots"] = Round(p.Knots.Value, 1);
                if (p.Course.HasValue) pt["course"] = Round(p.Course.Value, 1);
                if (p.WindFrom.HasValue) pt["windFrom"] = Round(p.WindFrom.Value, 1);
                if (p.WindKnots.HasValue) pt["windKnots"] = Round(p.WindKnots.Value, 1);
                if (p.WindSpeed.HasValue) pt["windSpeed"] = Round(p.WindSpeed.Value, 1);
                if (!string.IsNullOrEmpty(p.Boat)) pt["boat"] = p.Boat;
                if (p.Hull.HasValue) pt["hull"] = p.Hull.Value;
                if (!string.IsNullOrEmpty(p.Event)) pt["event"] = p.Event;
                if (i > 0 && p.NewSession) pt["newSession"] = true;
                exportedPoints.Add(pt);
            }
            file["points"] = exportedPoints;

            var visits = new List<object>();
            foreach (ParsedVisit v in log.Visits)
            {
                if (v.T < startT || v.T > endT) continue;
                var visitObj = new Dictionary<string, object>
                {
                    ["kind"] = v.Kind,
                    ["port"] = v.Port,
                    ["island"] = v.Island,
                    ["t"] = Round(v.T, 4)
                };
                if (includeUtc && baseUtc.HasValue && v.Utc.HasValue)
                    visitObj["utc"] = Round(Math.Max(0.0, v.Utc.Value - baseUtc.Value), 3);
                visits.Add(visitObj);
            }
            file["visits"] = visits;

            double distanceNm = 0.0;
            string boat = "";
            for (int i = 0; i < chosen.Count; i++)
            {
                if (string.IsNullOrEmpty(boat) && !string.IsNullOrEmpty(chosen[i].Boat)) boat = chosen[i].Boat;
                if (i > 0 && !chosen[i].NewSession)
                {
                    double dLat = chosen[i].Lat - chosen[i - 1].Lat;
                    double dLon = chosen[i].Lon - chosen[i - 1].Lon;
                    double deg = Math.Sqrt(dLat * dLat + dLon * dLon);
                    if (deg < 5.0) distanceNm += deg * ChartroomCatalog.NmPerDegree;
                }
            }

            return new ExportResult
            {
                Json = SimpleJson.Stringify(file),
                WorldKey = WorldKey(world),
                World = world,
                PointCount = chosen.Count,
                StartT = startT,
                EndT = endT,
                DistanceNm = Math.Round(distanceNm, 1),
                Boat = boat,
                HasRaceMarkers = hasRaceMarkers
            };
        }

        /// <summary>
        /// One-way hash of the game id: first 16 lowercase hex digits of SHA-256 of <c>sailwind-voyage:&lt;game&gt;</c>.
        /// Matches Chartroom's <c>hashGameId</c> in <c>src/voyages.mjs</c>.
        /// </summary>
        public static string HashGameId(string game)
        {
            if (string.IsNullOrEmpty(game)) return "";
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes("sailwind-voyage:" + game));
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        /// <summary>
        /// World key matching Chartroom Voyages' <c>lib/world-key.mjs</c>: <c>"vanilla"</c>, <c>"ss-&lt;16hex&gt;"</c>, or null.
        /// </summary>
        public static string WorldKey(Dictionary<string, object> world)
        {
            if (world == null) return null;
            string kind = world.Str("kind");
            if (kind == "vanilla") return "vanilla";
            if (kind != "scrambled") return null;

            int? lonMin = world.Int("lonMin"), lonMax = world.Int("lonMax");
            int? latMin = world.Int("latMin"), latMax = world.Int("latMax");
            if (!lonMin.HasValue || !lonMax.HasValue || !latMin.HasValue || !latMax.HasValue) return null;
            if (lonMin.Value >= lonMax.Value || latMin.Value >= latMax.Value) return null;

            var parts = new string[WorldSettingKeys.Length];
            for (int i = 0; i < WorldSettingKeys.Length; i++)
            {
                int? val = world.Int(WorldSettingKeys[i]);
                if (!val.HasValue) return null;
                parts[i] = WorldSettingKeys[i] + "=" + val.Value.ToString(CultureInfo.InvariantCulture);
            }
            return "ss-" + Fnv1a64Hex(string.Join("&", parts));
        }

        public static string WorldKey(WorldInfo world)
        {
            if (world == null) return null;
            if (!world.Scrambled) return "vanilla";
            if (world.LonMin >= world.LonMax || world.LatMin >= world.LatMax) return null;
            string text = string.Format(CultureInfo.InvariantCulture,
                "seed={0}&islandSpread={1}&minArchipelagoSeparation={2}&minIslandSeparation={3}&lonMin={4}&lonMax={5}&latMin={6}&latMax={7}&borderExpander={8}&scrambler={9}",
                world.Seed, world.IslandSpread, world.MinArchipelagoSeparation, world.MinIslandSeparation,
                world.LonMin, world.LonMax, world.LatMin, world.LatMax, world.BorderExpander, world.Scrambler);
            return "ss-" + Fnv1a64Hex(text);
        }

        /// <summary>Formats an <c>enter-race</c> GitHub Issue body matching <c>submit.mjs</c>'s <c>formFields</c>.</summary>
        public static string EnterRaceIssueBody(string courseId, string voyageJson, bool includeInHeatmap = true) =>
            "Submission: enter-race\n\n### Course id\n\n" + courseId + "\n\n### Run file\n\n```json\n" + voyageJson + "\n```\n\n### Heatmap\n\n" +
            (includeInHeatmap ? "- [X] Also count this run towards the world's heatmap\n" : "- [ ] Also count this run towards the world's heatmap\n");

        /// <summary>Formats a <c>share-voyage</c> GitHub Issue body matching <c>submit.mjs</c>'s <c>formFields</c>.</summary>
        public static string ShareVoyageIssueBody(string voyageJson) =>
            "Submission: share-voyage\n\n### Route file\n\n```json\n" + voyageJson + "\n```\n\n### World (for older recordings)\n\nFrom the route file (default)\n\n### Scrambled Seas world (optional)\n\n_No response_\n";

        /// <summary>
        /// Formats a <c>feature-world</c> GitHub Issue body matching <c>submit.mjs</c>'s <c>worldFromXml</c> so an
        /// unpublished Scrambled Seas world gets the player's chosen name before its voyage is published.
        /// </summary>
        public static Dictionary<string, object> WorldToDictionary(WorldInfo world)
        {
            if (world == null || !world.Scrambled)
                return new Dictionary<string, object> { ["kind"] = "vanilla" };
            return new Dictionary<string, object>
            {
                ["kind"] = "scrambled",
                ["seed"] = world.Seed,
                ["islandSpread"] = world.IslandSpread,
                ["minArchipelagoSeparation"] = world.MinArchipelagoSeparation,
                ["minIslandSeparation"] = world.MinIslandSeparation,
                ["lonMin"] = world.LonMin,
                ["lonMax"] = world.LonMax,
                ["latMin"] = world.LatMin,
                ["latMax"] = world.LatMax,
                ["borderExpander"] = world.BorderExpander,
                ["scrambler"] = world.Scrambler
            };
        }

        public static string FeatureWorldIssueBody(string worldName, Dictionary<string, object> world, string description = "")
        {
            if (world == null || world.Str("kind") != "scrambled") return null;
            int? seed = world.Int("seed"), spread = world.Int("islandSpread"), arch = world.Int("minArchipelagoSeparation"),
                isl = world.Int("minIslandSeparation"), lonMin = world.Int("lonMin"), lonMax = world.Int("lonMax"),
                latMin = world.Int("latMin"), latMax = world.Int("latMax"), border = world.Int("borderExpander"),
                ver = world.Int("scrambler");
            if (!seed.HasValue || !spread.HasValue || !arch.HasValue || !isl.HasValue || !lonMin.HasValue ||
                !lonMax.HasValue || !latMin.HasValue || !latMax.HasValue || !border.HasValue || !ver.HasValue)
                return null;
            string xml = string.Format(CultureInfo.InvariantCulture,
                "<ScrambledSeasSaveContainer><worldScramblerSeed>{0}</worldScramblerSeed><islandSpread>{1}</islandSpread><minArchipelagoSeparation>{2}</minArchipelagoSeparation><minIslandSeparation>{3}</minIslandSeparation><worldLonMin>{4}</worldLonMin><worldLonMax>{5}</worldLonMax><worldLatMin>{6}</worldLatMin><worldLatMax>{7}</worldLatMax><borderExpander>{8}</borderExpander><version>{9}</version></ScrambledSeasSaveContainer>",
                seed.Value, spread.Value, arch.Value, isl.Value, lonMin.Value, lonMax.Value, latMin.Value, latMax.Value, border.Value, ver.Value);
            string desc = string.IsNullOrWhiteSpace(description) ? "_No response_" : description.Trim();
            return "Submission: feature-world\n\n### Name\n\n" + TrimMax(worldName, 80) + "\n\n### Description\n\n" + desc + "\n\n### World\n\n```xml\n" + xml + "\n```\n";
        }

        public static string EnterRaceFormUrl(string courseId) =>
            "https://github.com/" + RepoOwner + "/" + RepoName + "/issues/new?template=enter-race.yml&course=" + Uri.EscapeDataString(courseId ?? "");

        public static string ShareVoyageFormUrl() =>
            "https://github.com/" + RepoOwner + "/" + RepoName + "/issues/new?template=share-voyage.yml";

        public static string CreateCourseIssueBody(string courseJson) =>
            "Submission: create-course\n\n### Race\n\n```json\n" + courseJson + "\n```\n";

        public static string CreateCourseFormUrl() =>
            "https://github.com/" + RepoOwner + "/" + RepoName + "/issues/new?template=create-course.yml";

        /// <summary>
        /// Builds selectable boundary anchors (start, port visits, race markers, day changes, and latest position)
        /// so players can choose a specific stretch of their voyage in-game.
        /// </summary>
        public static List<TrackAnchor> BuildTrackAnchors(ParsedLog log)
        {
            var anchors = new List<TrackAnchor>();
            if (log == null || log.Points.Count == 0) return anchors;

            var byIndex = new Dictionary<int, TrackAnchor>();
            void AddOrPrefer(int idx, string label, bool overwrite)
            {
                if (idx < 0 || idx >= log.Points.Count) return;
                if (!byIndex.TryGetValue(idx, out var existing) || overwrite)
                {
                    byIndex[idx] = new TrackAnchor { PointIndex = idx, T = log.Points[idx].T, Label = label };
                }
            }

            string DayPrefix(double t) => "D" + ((int)Math.Floor(t / 24.0)).ToString(CultureInfo.InvariantCulture);

            AddOrPrefer(0, DayPrefix(log.Points[0].T) + " · Start", overwrite: false);

            int lastDay = (int)Math.Floor(log.Points[0].T / 24.0);
            int markNum = 0;
            for (int i = 1; i < log.Points.Count - 1; i++)
            {
                ParsedPoint p = log.Points[i];
                int day = (int)Math.Floor(p.T / 24.0);
                if (p.Event == "race-start") AddOrPrefer(i, DayPrefix(p.T) + " · Race start", overwrite: true);
                else if (p.Event == "race-finish") AddOrPrefer(i, DayPrefix(p.T) + " · Race finish", overwrite: true);
                else if (p.Event == "mark") { markNum++; AddOrPrefer(i, DayPrefix(p.T) + " · Mark #" + markNum, overwrite: true); }
                else if (day != lastDay) AddOrPrefer(i, DayPrefix(p.T) + " · Day " + day, overwrite: false);
                lastDay = day;
            }

            foreach (ParsedVisit v in log.Visits)
            {
                int nearest = NearestPointIndex(log.Points, v.T);
                if (nearest < 0) continue;
                string verb = v.Kind == "depart" ? "Left " : "At ";
                AddOrPrefer(nearest, DayPrefix(v.T) + " · " + verb + v.Port, overwrite: true);
            }

            int lastIdx = log.Points.Count - 1;
            AddOrPrefer(lastIdx, DayPrefix(log.Points[lastIdx].T) + " · Latest", overwrite: false);

            // If a short same-day recording has no intermediate ports/marks, expose points so From/To can still step.
            if (byIndex.Count <= 2 && log.Points.Count > 2)
            {
                int step = Math.Max(1, log.Points.Count / 10);
                for (int i = step; i < log.Points.Count - 1; i += step)
                    AddOrPrefer(i, DayPrefix(log.Points[i].T) + " · Point " + (i + 1), overwrite: false);
            }

            anchors.AddRange(byIndex.Values);
            anchors.Sort((a, b) => a.PointIndex.CompareTo(b.PointIndex));
            return anchors;
        }

        /// <summary>
        /// Picks the best default stretch for a race submission: explicit <c>race-start</c>/<c>race-finish</c>
        /// markers first, otherwise the latest stretch matching the course's start and finish places, or full log.
        /// </summary>
        public static bool FindRaceRange(ParsedLog log, ChartroomCatalog.CourseBoard course, out int fromIndex, out int toIndex)
        {
            fromIndex = 0;
            toIndex = log != null && log.Points.Count > 0 ? log.Points.Count - 1 : 0;
            if (log == null || log.Points.Count < 2) return false;

            int lastStart = -1;
            for (int i = log.Points.Count - 1; i >= 0; i--)
            {
                if (log.Points[i].Event == "race-start") { lastStart = i; break; }
            }
            if (lastStart >= 0)
            {
                int finish = -1;
                for (int i = lastStart + 1; i < log.Points.Count; i++)
                {
                    if (log.Points[i].Event == "race-finish") finish = i;
                }
                fromIndex = lastStart;
                toIndex = finish > lastStart ? finish : log.Points.Count - 1;
                return true;
            }

            if (course == null) return false;
            var startPlace = course.AnyStart ? null : course.Start;
            var finishPlace = course.FinishAtLastCheckpoint && course.Checkpoints.Count > 0
                ? course.Checkpoints[course.Checkpoints.Count - 1]
                : course.Finish;

            int bestFinish = -1;
            if (finishPlace != null)
            {
                for (int i = log.Points.Count - 1; i >= 1; i--)
                {
                    if (PointAtPlace(log.Points[i], finishPlace, log.Visits)) { bestFinish = i; break; }
                }
            }
            if (bestFinish > 0 && startPlace != null)
            {
                for (int i = bestFinish - 1; i >= 0; i--)
                {
                    if (PointAtPlace(log.Points[i], startPlace, log.Visits))
                    {
                        fromIndex = i;
                        toIndex = bestFinish;
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Checks whether the selected track stretch visits the course's start, checkpoints, and finish.
        /// </summary>
        public static RaceCheckResult ValidateRaceRun(ParsedLog log, ChartroomCatalog.CourseBoard course, int fromIndex, int toIndex)
        {
            if (log == null || course == null || log.Points.Count < 2 || fromIndex < 0 || toIndex <= fromIndex || toIndex >= log.Points.Count)
                return new RaceCheckResult { Valid = false, Summary = "Need at least two positions in the selected stretch." };

            int cursor = fromIndex;
            if (!course.AnyStart && course.Start != null)
            {
                int hit = FindPlaceHit(log, course.Start, fromIndex, toIndex);
                if (hit < 0)
                    return new RaceCheckResult { Valid = false, Summary = "Stretch does not reach start (" + course.Start.Name + ")." };
                cursor = hit;
            }

            int totalCp = course.Checkpoints.Count;
            if (course.Ordered)
            {
                for (int c = 0; c < totalCp; c++)
                {
                    var cp = course.Checkpoints[c];
                    int hit = FindPlaceHit(log, cp, cursor, toIndex);
                    if (hit < 0)
                        return new RaceCheckResult { Valid = false, Summary = "Missing checkpoint " + (c + 1) + "/" + totalCp + ": " + cp.Name };
                    cursor = hit;
                }
            }
            else
            {
                int latestCp = cursor;
                for (int c = 0; c < totalCp; c++)
                {
                    var cp = course.Checkpoints[c];
                    int hit = FindPlaceHit(log, cp, cursor, toIndex);
                    if (hit < 0)
                        return new RaceCheckResult { Valid = false, Summary = "Missing checkpoint: " + cp.Name };
                    if (hit > latestCp) latestCp = hit;
                }
                cursor = latestCp;
            }

            if (!course.FinishAtLastCheckpoint && course.Finish != null)
            {
                int hit = FindPlaceHit(log, course.Finish, cursor, toIndex);
                if (hit < 0)
                    return new RaceCheckResult { Valid = false, Summary = "Stretch does not reach finish (" + course.Finish.Name + ")." };
            }

            return new RaceCheckResult
            {
                Valid = true,
                Summary = totalCp > 0
                    ? ("Valid run (" + totalCp + "/" + totalCp + " checkpoints reached)")
                    : "Valid run (start and finish reached)"
            };
        }

        /// <summary>
        /// Extracts an ordered list of race stops from the log's port visits and manual marks, skipping
        /// consecutive duplicate ports so players can turn a sailed route into a race in-game.
        /// </summary>
        public static List<CourseStopInput> ExtractWaypointsFromLog(ParsedLog log)
        {
            var stops = new List<CourseStopInput>();
            if (log == null || log.Points.Count == 0) return stops;

            bool isVanilla = string.Equals(WorldKey(log.World), "vanilla", StringComparison.OrdinalIgnoreCase);
            var events = new List<Tuple<double, CourseStopInput>>();

            foreach (var v in log.Visits)
            {
                if (v.Kind != "arrive") continue;
                ChartroomCatalog.IslandSpec vanillaSpec = null;
                if (isVanilla && v.Island >= 0)
                {
                    foreach (var isl in ChartroomCatalog.VanillaIslands)
                        if (isl.Number.HasValue && isl.Number.Value == v.Island) { vanillaSpec = isl; break; }
                }
                int idx = NearestPointIndex(log.Points, v.T);
                double lat = vanillaSpec != null ? vanillaSpec.Lat : (idx >= 0 ? log.Points[idx].Lat : 0);
                double lon = vanillaSpec != null ? vanillaSpec.Lon : (idx >= 0 ? log.Points[idx].Lon : 0);
                events.Add(Tuple.Create(v.T, new CourseStopInput
                {
                    IslandId = vanillaSpec?.Id,
                    Name = vanillaSpec != null ? vanillaSpec.Name : v.Port,
                    Lat = lat,
                    Lon = lon,
                    Secret = vanillaSpec != null && vanillaSpec.Secret
                }));
            }

            int markNum = 0;
            foreach (var p in log.Points)
            {
                if (p.Event != "mark" && p.Event != "race-start" && p.Event != "race-checkpoint" && p.Event != "race-finish") continue;
                markNum++;
                events.Add(Tuple.Create(p.T, new CourseStopInput
                {
                    Name = "Waypoint " + markNum,
                    Lat = p.Lat,
                    Lon = p.Lon,
                    Secret = false
                }));
            }

            events.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            foreach (var pair in events)
            {
                var stop = pair.Item2;
                if (stops.Count > 0 && string.Equals(stops[stops.Count - 1].Name, stop.Name, StringComparison.OrdinalIgnoreCase))
                    continue;
                stops.Add(stop);
                if (stops.Count >= 12) break;
            }
            return stops;
        }

        /// <summary>
        /// Builds a Chartroom Voyages <c>create-course</c> JSON definition for a simple port-to-port race.
        /// Vanilla worlds reference islands by id; Scrambled Seas worlds use 3 nm marks at each island's coordinates.
        /// </summary>
        public static string BuildSimpleCourseJson(
            string courseName,
            string worldKey,
            string author,
            IList<CourseStopInput> stops,
            bool ordered,
            string description,
            out string courseId)
        {
            string cleanName = TrimMax(courseName, 80);
            if (string.IsNullOrEmpty(cleanName)) throw new InvalidOperationException("Enter a race name first.");
            if (stops == null || stops.Count < 2) throw new InvalidOperationException("Add at least a start and finish port.");
            if (string.IsNullOrEmpty(worldKey)) throw new InvalidOperationException("Could not determine the current world.");

            courseId = SlugifyCourseId(cleanName);
            bool vanilla = string.Equals(worldKey, "vanilla", StringComparison.OrdinalIgnoreCase);

            Dictionary<string, object> MakeTarget(CourseStopInput stop)
            {
                if (vanilla && !string.IsNullOrEmpty(stop.IslandId))
                    return new Dictionary<string, object> { ["island"] = stop.IslandId };
                return new Dictionary<string, object>
                {
                    ["name"] = TrimMax(string.IsNullOrEmpty(stop.Name) ? "Mark" : stop.Name, 60),
                    ["lat"] = Round(stop.Lat, 4),
                    ["lon"] = Round(stop.Lon, 4),
                    ["radiusNm"] = 3.0
                };
            }

            var checkpoints = new List<object>();
            bool spoiler = false;
            for (int i = 0; i < stops.Count; i++)
            {
                if (stops[i].Secret) spoiler = true;
                if (i >= 1) checkpoints.Add(MakeTarget(stops[i]));
            }

            var course = new Dictionary<string, object>
            {
                ["id"] = courseId,
                ["version"] = 1,
                ["name"] = cleanName,
                ["author"] = TrimMax(author ?? "", 60),
                ["description"] = TrimMax(description ?? "", 1000),
                ["world"] = worldKey,
                ["start"] = MakeTarget(stops[0]),
                ["checkpoints"] = checkpoints,
                ["order"] = ordered ? "fixed" : "any",
                ["finish"] = new Dictionary<string, object> { ["lastCheckpoint"] = true },
                ["spoiler"] = spoiler,
                ["rules"] = new Dictionary<string, object>
                {
                    ["sortBy"] = "game",
                    ["mods"] = new Dictionary<string, object> { ["mode"] = "any", ["plugins"] = new List<object>() },
                    ["boats"] = null,
                    ["oneBoat"] = false,
                    ["maxHull"] = null,
                    ["honour"] = ""
                }
            };
            return SimpleJson.Stringify(course);
        }

        private static string SlugifyCourseId(string name)
        {
            var sb = new StringBuilder(name.Length);
            bool prevDash = true;
            foreach (char ch in name.ToLowerInvariant())
            {
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                    prevDash = false;
                }
                else if (!prevDash)
                {
                    sb.Append('-');
                    prevDash = true;
                }
                if (sb.Length >= 56) break;
            }
            string slug = sb.ToString().Trim('-');
            return string.IsNullOrEmpty(slug) ? "custom-race" : slug;
        }

        private static int NearestPointIndex(List<ParsedPoint> points, double t)
        {
            if (points == null || points.Count == 0) return -1;
            int best = 0;
            double bestDiff = Math.Abs(points[0].T - t);
            for (int i = 1; i < points.Count; i++)
            {
                double diff = Math.Abs(points[i].T - t);
                if (diff < bestDiff) { bestDiff = diff; best = i; }
            }
            return best;
        }

        private static int FindPlaceHit(ParsedLog log, ChartroomCatalog.CoursePlace place, int fromIndex, int toIndex)
        {
            for (int i = fromIndex; i <= toIndex; i++)
            {
                if (PointAtPlace(log.Points[i], place, log.Visits)) return i;
            }
            return -1;
        }

        private static bool PointAtPlace(ParsedPoint point, ChartroomCatalog.CoursePlace place, List<ParsedVisit> visits)
        {
            if (place == null) return false;
            if (place.IsIsland && place.IslandNumber.HasValue && visits != null)
            {
                foreach (var v in visits)
                {
                    if (v.Island == place.IslandNumber.Value && Math.Abs(v.T - point.T) <= 0.35)
                        return true;
                }
            }
            double dLat = point.Lat - place.Lat;
            double dLon = point.Lon - place.Lon;
            double deg = Math.Sqrt(dLat * dLat + dLon * dLon);
            double limitDeg = place.IsIsland
                ? Math.Max(place.ReachDeg, 0.05)
                : ((place.RadiusNm ?? 3.0) / ChartroomCatalog.NmPerDegree);
            return deg <= limitDeg;
        }

        public static string CoursePageUrl(string courseId) =>
            SiteBaseUrl + "#course/" + Uri.EscapeDataString(courseId ?? "");

        public static string WorldPageUrl(string worldKey) =>
            SiteBaseUrl + "#world/" + Uri.EscapeDataString(worldKey ?? "vanilla");

        private static string Fnv1a64Hex(string text)
        {
            ulong hash = 0xcbf29ce484222325UL;
            foreach (byte b in Encoding.UTF8.GetBytes(text))
            {
                hash ^= b;
                hash *= 0x100000001b3UL;
            }
            return hash.ToString("x16", CultureInfo.InvariantCulture);
        }

        private static ParsedPoint CloneWithSessionBreak(ParsedPoint p) => new ParsedPoint
        {
            Id = p.Id, T = p.T, Utc = p.Utc, Lat = p.Lat, Lon = p.Lon,
            Knots = p.Knots, Course = p.Course, WindFrom = p.WindFrom, WindKnots = p.WindKnots, WindSpeed = p.WindSpeed,
            Boat = p.Boat, Hull = p.Hull, Event = p.Event, NewSession = true
        };

        private static double Round(double value, int decimals)
        {
            double rounded = Math.Round(value, decimals);
            return rounded == 0 ? 0 : rounded;
        }

        private static string TrimMax(string value, int max)
        {
            string trimmed = (value ?? "").Trim();
            return trimmed.Length <= max ? trimmed : trimmed.Substring(0, max);
        }
    }
}
