using System;
using System.Collections.Generic;

namespace VoyageRecorder
{
    /// <summary>
    /// Tracks an active Chartroom Voyages race in game, detecting start departure, ordered or unordered checkpoints,
    /// and finish so Voyage Recorder can auto-mark <c>race-start</c>, <c>race-checkpoint</c>, and <c>race-finish</c>
    /// and notify the player as they sail.
    /// </summary>
    internal sealed class RaceTracker
    {
        internal enum RaceEventKind
        {
            None,
            Started,
            Checkpoint,
            Finished
        }

        internal struct RaceUpdate
        {
            public RaceEventKind Kind;
            public string MarkerEvent; // "race-start", "race-checkpoint", "race-finish"
            public string Message;
        }

        public ChartroomCatalog.CourseBoard Course { get; private set; }
        public bool Active => Course != null && !Finished;
        public bool Started { get; private set; }
        public bool Finished { get; private set; }
        public double? StartGameHours { get; private set; }
        public double? FinishGameHours { get; private set; }
        public string StartedFrom { get; private set; }

        private bool[] reached;
        private int startIndex = -1;
        private bool wasInsideStart;
        private int lastInsideAnyIndex = -1;

        public void Select(ChartroomCatalog.CourseBoard course)
        {
            Course = course;
            Started = false;
            Finished = false;
            StartGameHours = null;
            FinishGameHours = null;
            StartedFrom = null;
            startIndex = -1;
            wasInsideStart = false;
            lastInsideAnyIndex = -1;
            reached = course != null ? new bool[course.Checkpoints.Count] : null;
        }

        public void Clear() => Select(null);

        /// <summary>The race being tracked and how far along it is, or null when there is none to continue.</summary>
        public string Save(bool recording)
        {
            if (!Active || Course.Source == null) return null;
            var checkpoints = new List<object>();
            foreach (bool done in reached) checkpoints.Add(done);
            return SimpleJson.Stringify(new Dictionary<string, object>
            {
                ["course"] = Course.Source,
                ["started"] = Started,
                ["startHours"] = StartGameHours,
                ["startedFrom"] = StartedFrom,
                ["reached"] = checkpoints,
                ["insideStart"] = wasInsideStart,
                ["insideCheckpoint"] = lastInsideAnyIndex,
                ["recording"] = recording
            });
        }

        /// <summary>Continues a race from <see cref="Save"/>. Returns whether it was being recorded.</summary>
        public bool Restore(string saved)
        {
            Dictionary<string, object> race = SimpleJson.ParseObject(saved);
            Select(ChartroomCatalog.ParseCourseBoard(saved));
            if (Course == null) return false;
            Started = race.Bool("started") ?? false;
            StartGameHours = race.Num("startHours");
            StartedFrom = race.Str("startedFrom");
            wasInsideStart = race.Bool("insideStart") ?? false;
            lastInsideAnyIndex = race.Int("insideCheckpoint") ?? -1;
            List<object> checkpoints = race.Arr("reached");
            for (int i = 0; checkpoints != null && i < reached.Length && i < checkpoints.Count; i++)
                reached[i] = checkpoints[i] is bool done && done;
            return race.Bool("recording") ?? false;
        }

        public int ReachedCount
        {
            get
            {
                if (reached == null) return 0;
                int count = 0;
                for (int i = 0; i < reached.Length; i++) if (reached[i]) count++;
                return count;
            }
        }

        public int TotalCheckpoints => reached?.Length ?? 0;

        public bool IsCheckpointReached(int index) =>
            reached != null && index >= 0 && index < reached.Length && reached[index];

        public string StatusSummary(double? currentGameHours = null)
        {
            if (Course == null) return "No active race";
            if (Finished)
            {
                string elapsed = StartGameHours.HasValue && FinishGameHours.HasValue
                    ? FormatHours(FinishGameHours.Value - StartGameHours.Value)
                    : "";
                return string.IsNullOrEmpty(elapsed)
                    ? "Finished " + Course.Name
                    : "Finished " + Course.Name + " (" + elapsed + ")";
            }
            if (!Started)
            {
                if (Course.AnyStart) return "Ready: sail from any checkpoint";
                return Course.Start != null ? "Ready: sail from " + Course.Start.Name : "Ready to start";
            }
            string time = StartGameHours.HasValue && currentGameHours.HasValue
                ? " · " + FormatHours(Math.Max(0, currentGameHours.Value - StartGameHours.Value))
                : "";
            return string.Format("Racing: {0}/{1} checkpoints{2}", ReachedCount, TotalCheckpoints, time);
        }

        /// <summary>
        /// Evaluates the player's current position (and optional port arrival/departure island number) against the
        /// active course. Returns a <see cref="RaceUpdate"/> when a race milestone occurs.
        /// </summary>
        public RaceUpdate Update(double lat, double lon, double gameHours, int? arrivedIsland = null, int? departedIsland = null)
        {
            if (Course == null || Finished) return default;

            if (!Started)
            {
                return CheckStart(lat, lon, gameHours, arrivedIsland, departedIsland);
            }

            // Checkpoints
            if (Course.Ordered)
            {
                int next = FirstUnreached();
                if (next >= 0 && IsReached(Course.Checkpoints[next], lat, lon, arrivedIsland))
                {
                    reached[next] = true;
                    return CompleteCheckpoint(Course.Checkpoints[next], gameHours);
                }
            }
            else
            {
                for (int i = 0; i < Course.Checkpoints.Count; i++)
                {
                    if (reached[i]) continue;
                    if (IsReached(Course.Checkpoints[i], lat, lon, arrivedIsland))
                    {
                        reached[i] = true;
                        return CompleteCheckpoint(Course.Checkpoints[i], gameHours);
                    }
                }
            }

            // Dedicated finish place once all checkpoints are reached.
            if (!Course.FinishAtLastCheckpoint && Course.Finish != null && FirstUnreached() < 0)
            {
                if (IsReached(Course.Finish, lat, lon, arrivedIsland))
                {
                    Finished = true;
                    FinishGameHours = gameHours;
                    return new RaceUpdate
                    {
                        Kind = RaceEventKind.Finished,
                        MarkerEvent = "race-finish",
                        Message = "Race finished: " + Course.Name
                    };
                }
            }

            return default;
        }

        private RaceUpdate CheckStart(double lat, double lon, double gameHours, int? arrivedIsland, int? departedIsland)
        {
            if (Course.AnyStart)
            {
                // Leaving a checkpoint after being inside it (or departing its port) starts the run.
                for (int i = 0; i < Course.Checkpoints.Count; i++)
                {
                    var cp = Course.Checkpoints[i];
                    if (departedIsland.HasValue && cp.IslandNumber.HasValue && cp.IslandNumber.Value == departedIsland.Value)
                        return BeginRace(i, cp.Name, gameHours);
                    if (IsInside(cp, lat, lon))
                    {
                        lastInsideAnyIndex = i;
                        return default;
                    }
                }
                if (lastInsideAnyIndex >= 0 && lastInsideAnyIndex < Course.Checkpoints.Count)
                {
                    int idx = lastInsideAnyIndex;
                    lastInsideAnyIndex = -1;
                    return BeginRace(idx, Course.Checkpoints[idx].Name, gameHours);
                }
                return default;
            }

            if (Course.Start == null) return default;
            if (departedIsland.HasValue && Course.Start.IslandNumber.HasValue && Course.Start.IslandNumber.Value == departedIsland.Value)
                return BeginRace(-1, Course.Start.Name, gameHours);

            bool inside = IsInside(Course.Start, lat, lon) || (arrivedIsland.HasValue && Course.Start.IslandNumber == arrivedIsland);
            if (inside)
            {
                wasInsideStart = true;
                return default;
            }
            if (wasInsideStart)
            {
                wasInsideStart = false;
                return BeginRace(-1, Course.Start.Name, gameHours);
            }
            return default;
        }

        private RaceUpdate BeginRace(int checkpointStartIndex, string placeName, double gameHours)
        {
            Started = true;
            StartGameHours = gameHours;
            StartedFrom = placeName;
            startIndex = checkpointStartIndex;
            if (checkpointStartIndex >= 0 && checkpointStartIndex < reached.Length)
                reached[checkpointStartIndex] = true;
            return new RaceUpdate
            {
                Kind = RaceEventKind.Started,
                MarkerEvent = "race-start",
                Message = "Race started: " + Course.Name + " (" + placeName + ")"
            };
        }

        private RaceUpdate CompleteCheckpoint(ChartroomCatalog.CoursePlace place, double gameHours)
        {
            int done = ReachedCount;
            int total = TotalCheckpoints;
            if (Course.FinishAtLastCheckpoint && done >= total)
            {
                Finished = true;
                FinishGameHours = gameHours;
                return new RaceUpdate
                {
                    Kind = RaceEventKind.Finished,
                    MarkerEvent = "race-finish",
                    Message = "Race finished at " + place.Name + "!"
                };
            }
            return new RaceUpdate
            {
                Kind = RaceEventKind.Checkpoint,
                MarkerEvent = "race-checkpoint",
                Message = string.Format("Checkpoint {0}/{1}: {2}", done, total, place.Name)
            };
        }

        private int FirstUnreached()
        {
            for (int i = 0; i < reached.Length; i++) if (!reached[i]) return i;
            return -1;
        }

        private static bool IsReached(ChartroomCatalog.CoursePlace place, double lat, double lon, int? arrivedIsland)
        {
            if (place.IsIsland && arrivedIsland.HasValue && place.IslandNumber.HasValue && place.IslandNumber.Value == arrivedIsland.Value)
                return true;
            return IsInside(place, lat, lon);
        }

        private static bool IsInside(ChartroomCatalog.CoursePlace place, double lat, double lon)
        {
            double dLat = lat - place.Lat;
            double dLon = lon - place.Lon;
            return dLat * dLat + dLon * dLon <= place.ReachDeg * place.ReachDeg;
        }

        public static string FormatHours(double hours)
        {
            int totalMinutes = (int)Math.Round(Math.Max(0, hours) * 60.0);
            int days = totalMinutes / (24 * 60);
            int remHours = (totalMinutes / 60) % 24;
            int mins = totalMinutes % 60;
            if (days > 0) return string.Format("{0}d {1}h {2:00}m", days, remHours, mins);
            return string.Format("{0}h {1:00}m", remHours, mins);
        }
    }
}
