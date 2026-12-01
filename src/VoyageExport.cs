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
            public readonly List<ParsedPoint> Points = new List<ParsedPoint>();
            public readonly List<ParsedVisit> Visits = new List<ParsedVisit>();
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

        /// <summary>
        /// Parses a Voyage Recorder JSONL string and returns the latest game's points, port visits, world, and plugins.
        /// Undone marks/race markers are excluded, matching Chartroom's log reader.
        /// </summary>
        public static ParsedLog ParseJsonl(string jsonl)
        {
            var result = new ParsedLog();
            if (string.IsNullOrEmpty(jsonl)) return result;

            string currentGame = null;
            bool nextNewSession = false;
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
                    result.Visits.Add(new ParsedVisit
                    {
                        Kind = type == "depart" ? "depart" : "arrive",
                        Port = port,
                        Island = obj.Int("island") ?? -1,
                        T = day.Value * 24.0 + hour.Value,
                        Utc = obj.Num("utc")
                    });
                }
            }

            return result;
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
                Plugins = primary.Plugins ?? sidecar.Plugins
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
            DateTime? exportedUtc = null)
        {
            if (log == null || log.Points.Count < 2)
                throw new InvalidOperationException("Need at least two recorded positions to export a voyage.");

            int from = 0;
            int to = log.Points.Count - 1;
            bool hasRaceMarkers = false;

            if (raceStretchOnly)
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

            if (log.Plugins != null) file["plugins"] = log.Plugins;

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
                if (p.Utc.HasValue) pt["utc"] = Round(p.Utc.Value, 3);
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
                if (v.Utc.HasValue) visitObj["utc"] = Round(v.Utc.Value, 3);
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
            "### Course id\n\n" + courseId + "\n\n### Run file\n\n```json\n" + voyageJson + "\n```\n\n### Heatmap\n\n" +
            (includeInHeatmap ? "- [X] Also count this run towards the world's heatmap\n" : "- [ ] Also count this run towards the world's heatmap\n");

        /// <summary>Formats a <c>share-voyage</c> GitHub Issue body matching <c>submit.mjs</c>'s <c>formFields</c>.</summary>
        public static string ShareVoyageIssueBody(string voyageJson) =>
            "### Route file\n\n```json\n" + voyageJson + "\n```\n\n### World (for older recordings)\n\nFrom the route file (default)\n\n### Scrambled Seas world (optional)\n\n_No response_\n";

        /// <summary>
        /// Formats a <c>feature-world</c> GitHub Issue body matching <c>submit.mjs</c>'s <c>worldFromXml</c> so an
        /// unpublished Scrambled Seas world gets the player's chosen name before its voyage is published.
        /// </summary>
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
            return "### Name\n\n" + TrimMax(worldName, 80) + "\n\n### Description\n\n" + desc + "\n\n### World\n\n```xml\n" + xml + "\n```\n";
        }

        public static string EnterRaceFormUrl(string courseId) =>
            "https://github.com/" + RepoOwner + "/" + RepoName + "/issues/new?template=enter-race.yml&course=" + Uri.EscapeDataString(courseId ?? "");

        public static string ShareVoyageFormUrl() =>
            "https://github.com/" + RepoOwner + "/" + RepoName + "/issues/new?template=share-voyage.yml";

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
