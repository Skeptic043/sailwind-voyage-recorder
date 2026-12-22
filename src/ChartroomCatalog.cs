using System;
using System.Collections.Generic;
using System.Globalization;

namespace VoyageRecorder
{
    /// <summary>
    /// Vanilla island catalog and Chartroom Voyages site data models (<c>courses.json</c>, <c>worlds.json</c>,
    /// and <c>boards/&lt;course&gt;.json</c>).
    /// </summary>
    internal static class ChartroomCatalog
    {
        public const double NmPerDegree = 140.0;

        internal sealed class IslandSpec
        {
            public readonly string Id;
            public readonly string Name;
            public readonly int? Number;
            public readonly double Lat;
            public readonly double Lon;
            public readonly double ReachDeg;
            public readonly bool Secret;

            public IslandSpec(string id, string name, int? number, double lat, double lon, double reachDeg, bool secret = false)
            {
                Id = id; Name = name; Number = number; Lat = lat; Lon = lon; ReachDeg = reachDeg; Secret = secret;
            }
        }

        internal sealed class SiteWorld
        {
            public string Key;
            public string Name;
            public int Voyages;
            public int Courses;
        }

        internal sealed class SharedVoyageEntry
        {
            public string Id;
            public string Name;
            public string Submitter;
            public double? DistanceNm;
            public double? Hours;
            public string Boat;
        }

        internal sealed class WorldDetail
        {
            public string Key;
            public string Name;
            public string Description;
            public int Voyages;
            public readonly List<string> CourseIds = new List<string>();
            public readonly List<SharedVoyageEntry> VoyageList = new List<SharedVoyageEntry>();
            public readonly List<HeatmapLevel> HeatmapLevels = new List<HeatmapLevel>();
        }

        internal sealed class SiteCourseSummary
        {
            public string Id;
            public string Name;
            public string World;
            public int Runs;
            public bool Spoiler;
        }

        internal sealed class CoursePlace
        {
            public string Name;
            public string IslandId;
            public int? IslandNumber;
            public double Lat;
            public double Lon;
            public double ReachDeg;
            public bool IsIsland;
            public bool Secret;
            public double? RadiusNm;
        }

        internal sealed class BoardRun
        {
            public int Rank;
            public string Submitter;
            public double? GameHours;
            public double? IrlSeconds;
            public string Boat;
            public double? WindKnots;
        }

        internal sealed class HeatmapCell
        {
            public int LatIndex;
            public int LonIndex;
            public int Count;
        }

        internal sealed class HeatmapLevel
        {
            public double CellDegrees;
            public int Max;
            public readonly List<HeatmapCell> Cells = new List<HeatmapCell>();
            public readonly List<HeatmapCell> SpoilerCells = new List<HeatmapCell>();
        }

        internal sealed class CourseBoard
        {
            // The course as the site gives it, so a race being tracked can be kept in the save.
            public Dictionary<string, object> Source;
            public string Id;
            public string Name;
            public string Author;
            public string Description;
            public string World;
            public bool AnyStart;
            public CoursePlace Start;
            public bool FinishAtLastCheckpoint;
            public CoursePlace Finish;
            public bool Ordered; // order == "ordered" (false when "any")
            public string SortBy; // "game" or "irl"
            public string HonourRule;
            public readonly List<CoursePlace> Checkpoints = new List<CoursePlace>();
            public readonly List<BoardRun> Runs = new List<BoardRun>();
            public readonly List<HeatmapLevel> HeatmapLevels = new List<HeatmapLevel>();
        }

        public static readonly IslandSpec[] VanillaIslands =
        {
            new IslandSpec("aestrin/aestra_abbey", "Aestra Abbey", 34, 40.3689, 0.3523, 0.0715),
            new IslandSpec("aestrin/bone_isle", "Bone Isle", 36, 41.339, -0.2335, 0.0465, true),
            new IslandSpec("aestrin/eastwind", "Eastwind", 19, 40.9156, 0.217, 0.0449),
            new IslandSpec("aestrin/fey_valley", "Fey Valley", 35, 40.7211, 0.7411, 0.066),
            new IslandSpec("aestrin/firefly_grotto", "Firefly Grotto", 33, 40.5688, 0.7823, 0.1207),
            new IslandSpec("aestrin/fort_aestrin", "Fort Aestrin", 15, 40.3291, 0.6278, 0.0602),
            new IslandSpec("aestrin/mount_malefic", "Mount Malefic", 17, 39.8983, 1.1941, 0.0844),
            new IslandSpec("aestrin/oracle", "Oracle", 23, 40.4624, 0.2369, 0.032),
            new IslandSpec("aestrin/rock_of_despair", "Rock of Despair", 30, 35.5599, 4.5413, 0.0265, true),
            new IslandSpec("aestrin/siren_song", "Siren Song", 21, 40.7526, 0.5757, 0.06),
            new IslandSpec("aestrin/sunspire", "Sunspire", 16, 40.2403, 0.8915, 0.0896),
            new IslandSpec("alankh/albacore_town", "Albacore Town", 4, 30.8126, -4.4929, 0.0414),
            new IslandSpec("alankh/alchemists_island", "Alchemist's Island", 7, 30.6642, -4.8522, 0.0646),
            new IslandSpec("alankh/alankh_academy", "Al'Ankh Academy", 8, 31.5229, -5.3688, 0.0235),
            new IslandSpec("alankh/alnilem", "Al'Nilem", 2, 31.2386, -5.441, 0.0362),
            new IslandSpec("alankh/eleann_island", "Eleann Island", 32, 32.7719, -6.4592, 0.0317, true),
            new IslandSpec("alankh/gold_rock_city", "Gold Rock City", 1, 31.1055, -4.8672, 0.1009),
            new IslandSpec("alankh/isle_of_clear_mind", "Isle of Clear Mind", 5, 31.0706, -5.3561, 0.0301),
            new IslandSpec("alankh/lions_fang", "Lion's Fang", 6, 30.7682, -5.171, 0.0282),
            new IslandSpec("alankh/mirage_mountain", "Mirage Mountain", 41, 33.0605, -4.5127, 0.0715),
            new IslandSpec("alankh/neverdin", "Neverdin", 3, 30.8845, -5.4316, 0.0422),
            new IslandSpec("alankh/oasis", "Oasis", 20, 32.7484, -5.0826, 0.0557),
            new IslandSpec("alankh/old_ankh_town", "Old Ankh Town", 40, 30.7451, -5.0212, 0.0485),
            new IslandSpec("alankh/saffron", "Saffron", 42, 34.0846, -4.199, 0.033, true),
            new IslandSpec("chronos/chronos", "Chronos", 25, 38.4165, 22.4305, 0.0758, true),
            new IslandSpec("emerald/crab_beach", "Crab Beach", 11, 31.6953, 4.9215, 0.0731),
            new IslandSpec("emerald/dead_cove", "Dead Cove", 37, 31.5424, 4.2817, 0.038),
            new IslandSpec("emerald/dragon_cliffs", "Dragon Cliffs", 9, 31.3294, 4.782, 0.1254),
            new IslandSpec("emerald/new_port", "New Port", 12, 32.0911, 4.7137, 0.0766),
            new IslandSpec("emerald/pondering_peak", "Pondering Peak", 39, 31.3288, 5.0254, 0.0383),
            new IslandSpec("emerald/sage_hills", "Sage Hills", 13, 30.8922, 4.5061, 0.0518),
            new IslandSpec("emerald/sanctuary", "Sanctuary", 10, 31.8726, 5.1259, 0.0321),
            new IslandSpec("emerald/serpent_isle", "Serpent Isle", 22, 31.7331, 4.3868, 0.0958),
            new IslandSpec("emerald/turtle_island", "Turtle Island", 38, 31.433, 5.2606, 0.0297),
            new IslandSpec("firefish/fire_fish_islands", "Fire Fish Islands", null, 28.1501, 3.0152, 0.2525),
            new IslandSpec("firefish/fire_fish_islands/west_islet", "Lagoon West Islet", null, 28.2418, 2.8234, 0.0906),
            new IslandSpec("firefish/fire_fish_islands/north_sandbar", "Lagoon North Sandbar", 31, 28.2644, 2.988, 0.1405),
            new IslandSpec("firefish/fire_fish_islands/south_spike_east", "Lagoon South Spike East", null, 28.0291, 2.9874, 0.0299),
            new IslandSpec("firefish/fire_fish_islands/south_spike_west", "Lagoon South Spike West", null, 28.0295, 2.959, 0.034),
            new IslandSpec("firefish/fire_fish_islands/south_island", "Lagoon South Island", null, 28.0351, 3.0806, 0.1137),
            new IslandSpec("firefish/fire_fish_islands/southeast_island", "Lagoon Southeast Island", null, 28.0971, 3.1267, 0.0808),
            new IslandSpec("firefish/fire_fish_islands/central_island", "Lagoon Central Island", null, 28.1805, 3.0797, 0.0959),
            new IslandSpec("firefish/fire_fish_islands/east_island", "Lagoon East Island", null, 28.1852, 3.1996, 0.0682),
            new IslandSpec("firefish/fire_fish_islands/east_islet", "Lagoon East Islet", null, 28.1889, 3.1574, 0.0455),
            new IslandSpec("firefish/fire_fish_town", "Fire Fish Town", 26, 28.142, 3.1639, 0.0504),
            new IslandSpec("firefish/kicia_bay", "Kicia Bay", 27, 28.1058, 2.9434, 0.1103),
            new IslandSpec("firefish/onna", "On'na", 29, 28.2959, 2.8358, 0.0529),
            new IslandSpec("firefish/senna", "Sen'na", 28, 28.1906, 2.78, 0.0972),
            new IslandSpec("bay/happy_bay", "Happy Bay", 18, 35.3492, 3.5763, 0.0635)
        };

        private static readonly Dictionary<string, IslandSpec> ById = BuildIslandIndex();

        private static Dictionary<string, IslandSpec> BuildIslandIndex()
        {
            var map = new Dictionary<string, IslandSpec>(StringComparer.OrdinalIgnoreCase);
            foreach (IslandSpec island in VanillaIslands) map[island.Id] = island;
            return map;
        }

        public static IslandSpec IslandById(string id) =>
            !string.IsNullOrEmpty(id) && ById.TryGetValue(id, out IslandSpec island) ? island : null;

        public static List<SiteWorld> ParseWorlds(string json)
        {
            var result = new List<SiteWorld>();
            List<object> list = SimpleJson.ParseArray(json);
            if (list == null) return result;
            foreach (object entry in list)
            {
                var obj = entry as Dictionary<string, object>;
                if (obj == null) continue;
                string key = obj.Str("key");
                if (string.IsNullOrEmpty(key)) continue;
                var coursesArr = obj.Arr("courses");
                result.Add(new SiteWorld
                {
                    Key = key,
                    Name = obj.Str("name", key),
                    Voyages = obj.Int("voyages") ?? 0,
                    Courses = coursesArr?.Count ?? 0
                });
            }
            return result;
        }

        public static WorldDetail ParseWorldDetail(string json)
        {
            Dictionary<string, object> root = SimpleJson.ParseObject(json);
            if (root == null) return null;
            string key = root.Str("key");
            if (string.IsNullOrEmpty(key)) return null;

            var detail = new WorldDetail
            {
                Key = key,
                Name = root.Str("name", key),
                Description = root.Str("description", ""),
                Voyages = root.Int("voyages") ?? 0
            };

            List<object> courses = root.Arr("courses");
            if (courses != null)
                foreach (object item in courses)
                    if (item is string s && !string.IsNullOrEmpty(s)) detail.CourseIds.Add(s);

            List<object> list = root.Arr("voyageList");
            if (list != null)
            {
                foreach (object item in list)
                {
                    var obj = item as Dictionary<string, object>;
                    if (obj == null) continue;
                    string boat = "";
                    var boats = obj.Arr("boats");
                    if (boats != null && boats.Count > 0 && boats[0] is string b) boat = b;
                    detail.VoyageList.Add(new SharedVoyageEntry
                    {
                        Id = obj.Str("id", ""),
                        Name = obj.Str("name", "Voyage"),
                        Submitter = obj.Str("submitter", "unknown"),
                        DistanceNm = obj.Num("distanceNm"),
                        Hours = obj.Num("hours"),
                        Boat = boat
                    });
                }
            }

            ParseHeatmap(root.Obj("heatmap"), detail.HeatmapLevels);
            return detail;
        }

        private static void ParseHeatmap(Dictionary<string, object> heatmap, List<HeatmapLevel> target)
        {
            List<object> levels = heatmap?.Arr("levels");
            if (levels == null) return;
            foreach (object item in levels)
            {
                var lvl = item as Dictionary<string, object>;
                double? cellDeg = lvl?.Num("cellDegrees");
                Dictionary<string, object> cells = lvl?.Obj("cells");
                if (!cellDeg.HasValue || cellDeg.Value <= 0 || cells == null) continue;
                var level = new HeatmapLevel { CellDegrees = cellDeg.Value, Max = Math.Max(1, lvl.Int("max") ?? 1) };
                ParseCellDict(cells, level.Cells);
                ParseCellDict(lvl?.Obj("spoilerCells"), level.SpoilerCells);
                target.Add(level);
            }
        }

        private static void ParseCellDict(Dictionary<string, object> cells, List<HeatmapCell> target)
        {
            if (cells == null) return;
            foreach (var pair in cells)
            {
                int comma = pair.Key.IndexOf(',');
                if (comma <= 0 || comma >= pair.Key.Length - 1) continue;
                if (!int.TryParse(pair.Key.Substring(0, comma), NumberStyles.Integer, CultureInfo.InvariantCulture, out int latIdx)) continue;
                if (!int.TryParse(pair.Key.Substring(comma + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int lonIdx)) continue;
                int count = pair.Value is double d ? (int)Math.Round(d) : 1;
                if (count > 0) target.Add(new HeatmapCell { LatIndex = latIdx, LonIndex = lonIdx, Count = count });
            }
        }

        public static List<SiteCourseSummary> ParseCourses(string json)
        {
            var result = new List<SiteCourseSummary>();
            List<object> list = SimpleJson.ParseArray(json);
            if (list == null) return result;
            foreach (object entry in list)
            {
                var obj = entry as Dictionary<string, object>;
                if (obj == null) continue;
                string id = obj.Str("id");
                if (string.IsNullOrEmpty(id)) continue;
                result.Add(new SiteCourseSummary
                {
                    Id = id,
                    Name = obj.Str("name", id),
                    World = obj.Str("world", "vanilla"),
                    Runs = obj.Int("runs") ?? 0,
                    Spoiler = obj.Bool("spoiler") ?? false
                });
            }
            return result;
        }

        public static CourseBoard ParseCourseBoard(string json)
        {
            Dictionary<string, object> root = SimpleJson.ParseObject(json);
            Dictionary<string, object> course = root?.Obj("course");
            if (course == null) return null;

            var board = new CourseBoard
            {
                Source = course,
                Id = course.Str("id", ""),
                Name = course.Str("name", ""),
                Author = course.Str("author", ""),
                Description = course.Str("description", ""),
                World = course.Str("world", "vanilla"),
                Ordered = !string.Equals(course.Str("order", "ordered"), "any", StringComparison.OrdinalIgnoreCase)
            };

            Dictionary<string, object> rules = course.Obj("rules");
            board.SortBy = rules?.Str("sortBy", "game") ?? "game";
            board.HonourRule = rules?.Str("honour", "") ?? "";

            Dictionary<string, object> startObj = course.Obj("start");
            if (startObj != null)
            {
                if (startObj.Bool("any") == true) board.AnyStart = true;
                else board.Start = ParsePlace(startObj);
            }

            List<object> checkpoints = course.Arr("checkpoints");
            if (checkpoints != null)
            {
                foreach (object item in checkpoints)
                {
                    CoursePlace place = ParsePlace(item as Dictionary<string, object>);
                    if (place != null) board.Checkpoints.Add(place);
                }
            }

            Dictionary<string, object> finishObj = course.Obj("finish");
            if (finishObj != null)
            {
                if (finishObj.Bool("lastCheckpoint") == true) board.FinishAtLastCheckpoint = true;
                else board.Finish = ParsePlace(finishObj);
            }

            List<object> runs = root.Arr("runs");
            if (runs != null)
            {
                foreach (object item in runs)
                {
                    var obj = item as Dictionary<string, object>;
                    if (obj == null) continue;
                    board.Runs.Add(new BoardRun
                    {
                        Rank = obj.Int("rank") ?? (board.Runs.Count + 1),
                        Submitter = obj.Str("submitter", "unknown"),
                        GameHours = obj.Num("gameHours"),
                        IrlSeconds = obj.Num("irlSeconds"),
                        Boat = obj.Str("boat", ""),
                        WindKnots = obj.Num("windKnots")
                    });
                }
            }

            ParseHeatmap(root.Obj("heatmap"), board.HeatmapLevels);

            return board;
        }

        private static CoursePlace ParsePlace(Dictionary<string, object> obj)
        {
            if (obj == null) return null;
            string islandId = obj.Str("island");
            if (!string.IsNullOrEmpty(islandId))
            {
                IslandSpec spec = IslandById(islandId);
                if (spec != null)
                {
                    return new CoursePlace
                    {
                        Name = spec.Name,
                        IslandId = spec.Id,
                        IslandNumber = spec.Number,
                        Lat = spec.Lat,
                        Lon = spec.Lon,
                        ReachDeg = spec.ReachDeg,
                        IsIsland = true,
                        Secret = spec.Secret
                    };
                }
            }
            double? lat = obj.Num("lat");
            double? lon = obj.Num("lon");
            if (!lat.HasValue || !lon.HasValue) return null;
            double radiusNm = obj.Num("radiusNm") ?? 2.0;
            return new CoursePlace
            {
                Name = obj.Str("name", "Mark"),
                Lat = lat.Value,
                Lon = lon.Value,
                ReachDeg = radiusNm / NmPerDegree,
                IsIsland = false,
                RadiusNm = radiusNm
            };
        }
    }
}
