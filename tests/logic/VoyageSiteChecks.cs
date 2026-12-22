using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace VoyageRecorder
{
    internal static class VoyageSiteChecks
    {
        public static void Check(Action<bool, string> check)
        {
            // 1. World key matches ChartroomVoyages/lib/world-key.mjs
            check(VoyageExport.WorldKey(new WorldInfo { Scrambled = false }) == "vanilla", "vanilla world key");
            string scrambledKey = VoyageExport.WorldKey(new WorldInfo
            {
                Scrambled = true, Seed = 42, IslandSpread = 10000, MinArchipelagoSeparation = 30000, MinIslandSeparation = 2000,
                LonMin = -12, LonMax = 32, LatMin = 26, LatMax = 46, BorderExpander = 1, Scrambler = 60
            });
            check(scrambledKey != null && scrambledKey.StartsWith("ss-") && scrambledKey.Length == 19,
                "scrambled world key format is ss-<16 hex>");

            // 2. Game id hash matches Chartroom's salted SHA-256 (first 16 hex chars)
            string gameHash = VoyageExport.HashGameId("test-game-123");
            check(gameHash.Length == 16 && gameHash == VoyageExport.HashGameId("test-game-123"), "game id hash is stable 16-hex");
            check(VoyageExport.HashGameId("") == "", "empty game id hashes to empty");

            // 3. JSONL -> .voyage.json export with undo handling and race stretch slicing
            string jsonl = string.Join("\n", new[]
            {
                LogFormat.Header("0.3.7", 1),
                LogFormat.Session(1, 6.0, "game-a", new WorldInfo { Scrambled = false },
                    new[] { new LoadedPlugin { Guid = "com.skeptic043.sailwind.voyagerecorder", Name = "Voyage Recorder", Version = "0.3.7" } }),
                LogFormat.Position(new Reading { Day = 1, Hour = 6.0, Lat = 31.1, Lon = -4.8, Boat = "dhow medium" }),
                LogFormat.Position(new Reading { Id = "deadbeef1234", Day = 1, Hour = 6.5, Lat = 31.2, Lon = -4.7, Event = "race-start", Boat = "dhow medium" }),
                LogFormat.Undo("deadbeef1234"),
                LogFormat.Position(new Reading { Id = "111122223333", Day = 1, Hour = 7.0, Lat = 31.1055, Lon = -4.8672, Event = "race-start", Boat = "dhow medium", WindFrom = 90, WindKnots = 12.5 }),
                LogFormat.Position(new Reading { Day = 1, Hour = 8.0, Lat = 31.2, Lon = -5.1, Boat = "dhow medium", Knots = 6.2 }),
                LogFormat.Port(new PortVisit { Day = 1, Hour = 9.0, Port = "Al'Nilem", Island = 2, Lat = 31.2386, Lon = -5.441, PortLat = 31.2386, PortLon = -5.441 }),
                LogFormat.Position(new Reading { Id = "444455556666", Day = 1, Hour = 9.0, Lat = 31.2386, Lon = -5.441, Event = "race-finish", Boat = "dhow medium" }),
                LogFormat.Position(new Reading { Day = 1, Hour = 10.0, Lat = 31.3, Lon = -5.5, Boat = "dhow medium" })
            });

            var parsed = VoyageExport.ParseJsonl(jsonl);
            check(parsed.Points.Count == 5, "parsed log skips undone race-start and keeps 5 positions");
            check(parsed.Visits.Count == 1, "parsed log keeps port visit");

            var raceExport = VoyageExport.BuildVoyageJson(parsed, "0.3.7", raceStretchOnly: true, name: "Sprint", includePlugins: true, includeUtc: true);
            check(raceExport.HasRaceMarkers && raceExport.PointCount == 3, "race stretch slices from active race-start to race-finish");
            check(raceExport.WorldKey == "vanilla", "exported race carries vanilla world key");

            var doc = JsonDocument.Parse(raceExport.Json).RootElement;
            check(doc.GetProperty("format").GetString() == "sailwind-voyage" && doc.GetProperty("version").GetInt32() == 1,
                "exported voyage has sailwind-voyage v1 header");
            check(doc.GetProperty("points").GetArrayLength() == 3, "exported voyage json has 3 points");
            check(doc.GetProperty("points")[0].GetProperty("utc").GetDouble() == 0.0, "race export shifts utc to start at 0");
            check(doc.TryGetProperty("plugins", out _), "race export includes plugins");
            check(doc.GetProperty("visits").GetArrayLength() == 1, "exported voyage json includes in-range port visit");
            check(doc.GetProperty("game").GetString() == VoyageExport.HashGameId("game-a"), "exported voyage hashes game id");

            var plainExport = VoyageExport.BuildVoyageJson(parsed, "0.3.7", raceStretchOnly: false, name: "Cruise");
            var plainDoc = JsonDocument.Parse(plainExport.Json).RootElement;
            check(!plainDoc.TryGetProperty("plugins", out _), "plain voyage export omits plugins");
            check(!plainDoc.GetProperty("points")[0].TryGetProperty("utc", out _), "plain voyage export omits wall-clock utc");

            string terraSession = "{\"type\":\"session\",\"day\":1,\"hour\":6,\"game\":\"game-t\",\"world\":{\"kind\":\"vanilla\"},\"terraIncognita\":{\"seed\":7,\"islands\":[{\"id\":\"terra incognita Atoll (route) #1\",\"prefab\":\"atoll_17\",\"yaw\":0,\"lat\":30,\"lon\":-2}]}}\n";
            string terraPoints = "{\"type\":\"position\",\"day\":1,\"hour\":6,\"lat\":30,\"lon\":-2}\n{\"type\":\"position\",\"day\":1,\"hour\":7,\"lat\":30.1,\"lon\":-2}\n";
            var terraDoc = JsonDocument.Parse(VoyageExport.BuildVoyageJson(VoyageExport.ParseJsonl(terraSession + terraPoints), "0.4.6", raceStretchOnly: false).Json).RootElement;
            check(terraDoc.GetProperty("terraIncognita").GetProperty("seed").GetInt32() == 7 &&
                terraDoc.GetProperty("terraIncognita").GetProperty("islands")[0].GetProperty("prefab").GetString() == "atoll_17",
                "an exported voyage carries its game's Terra Incognita islands");
            string nextGame = "{\"type\":\"session\",\"day\":1,\"hour\":6,\"game\":\"game-u\",\"world\":{\"kind\":\"vanilla\"}}\n";
            var nextDoc = JsonDocument.Parse(VoyageExport.BuildVoyageJson(VoyageExport.ParseJsonl(terraSession + terraPoints + nextGame + terraPoints), "0.4.6", raceStretchOnly: false).Json).RootElement;
            check(!nextDoc.TryGetProperty("terraIncognita", out _), "a later game without Terra Incognita doesn't carry an earlier game's islands");

            var fixesOnly = VoyageExport.ParseJsonl("{\"type\":\"session\",\"day\":1,\"hour\":6,\"game\":\"game-t\"}\n" + terraPoints);
            check(VoyageExport.MergeSidecarLog(VoyageExport.ParseJsonl(terraSession), fixesOnly).TerraIncognita != null,
                "merging the Navigator fixes track keeps the Terra Incognita islands");

            // A log read as it grows gives the same as reading it whole.
            string growing = System.IO.Path.GetTempFileName();
            try
            {
                var cache = new LogCache();
                string mark = "{\"type\":\"position\",\"day\":1,\"hour\":8,\"lat\":30.2,\"lon\":-2,\"event\":\"mark\",\"id\":\"m1\"}\n";
                string whole = "";
                foreach (string added in new[] { terraSession + terraPoints, mark, "", nextGame.Replace("game-u", "game-t") + terraPoints, "{\"type\":\"undo\",\"id\":\"m1\"}\n",
                    "{\"type\":\"position\",\"day\":2,\"ho", "ur\":7,\"lat\":31,\"lon\":-2}\n", mark.Replace("m1", "m2").TrimEnd('\n'), "\n" + terraPoints, nextGame + terraPoints })
                {
                    System.IO.File.AppendAllText(growing, added);
                    whole += added;
                    check(Same(cache.Read(growing), VoyageExport.ParseJsonl(whole)), "a growing log reads the same as the whole log");
                }
                cache.Read(growing).Points.Clear();
                check(Same(cache.Read(growing), VoyageExport.ParseJsonl(whole)), "changing a log that was read doesn't change the next read");
                System.IO.File.WriteAllText(growing, terraSession + terraPoints);
                check(Same(cache.Read(growing), VoyageExport.ParseJsonl(terraSession + terraPoints)), "a log that was cut down is read again");
            }
            finally { System.IO.File.Delete(growing); }

            foreach (string number in new[] { "0", "-0", "-0.5", "7", "31.1055", "-4.8672001", "0.1", "0.000123", "123456789012345", "1234567890.12345", "12345678901.123456", "1234567890123456789", "1e3", "-2.5E-3", "0.30000000000000004" })
                check(BitConverter.DoubleToInt64Bits((double)SimpleJson.Parse(number)) == BitConverter.DoubleToInt64Bits(double.Parse(number, System.Globalization.CultureInfo.InvariantCulture)),
                    "JSON number " + number + " reads exactly");
            check((string)SimpleJson.Parse("\"plain \u00e9\"") == "plain \u00e9" && (string)SimpleJson.Parse("\"a\\\"b\\n\\u0041\"") == "a\"b\nA" && (string)SimpleJson.Parse("\"\"") == "",
                "JSON strings read with and without escapes");

            // 4. Issue body formatting matches submit.mjs expectations (including top-line Submission header)
            string issueBody = VoyageExport.EnterRaceIssueBody("alankh-tour", raceExport.Json, true);
            check(issueBody.StartsWith("Submission: enter-race\n\n", StringComparison.Ordinal) &&
                issueBody.Contains("### Course id\n\nalankh-tour") && issueBody.Contains("### Run file\n\n```json\n"),
                "enter-race issue body has top-line header and GitHub form field structure");
            check(VoyageExport.ShareVoyageIssueBody(plainExport.Json).StartsWith("Submission: share-voyage\n\n", StringComparison.Ordinal),
                "share-voyage issue body has top-line header");
            check(VoyageExport.CreateCourseIssueBody("{}").StartsWith("Submission: create-course\n\n", StringComparison.Ordinal),
                "create-course issue body has top-line header");

            // 5. Course board parsing & RaceTracker (ordered + unordered)
            string boardJson = "{\"course\":{\"id\":\"test-tour\",\"name\":\"Test Tour\",\"author\":\"Skeptic043\",\"world\":\"vanilla\",\"start\":{\"island\":\"alankh/gold_rock_city\"},\"checkpoints\":[{\"island\":\"alankh/alnilem\"},{\"name\":\"Mid Buoy\",\"lat\":31.0,\"lon\":-5.0,\"radiusNm\":5}],\"order\":\"ordered\",\"finish\":{\"island\":\"alankh/gold_rock_city\"},\"rules\":{\"sortBy\":\"game\"}},\"runs\":[{\"rank\":1,\"submitter\":\"Alice\",\"gameHours\":4.5,\"boat\":\"Dhow\"}],\"heatmap\":{\"levels\":[{\"cellDegrees\":0.2,\"max\":3,\"cells\":{\"155,-25\":2,\"156,-27\":3}}]}}";
            var board = ChartroomCatalog.ParseCourseBoard(boardJson);
            check(board != null && board.Name == "Test Tour" && board.Checkpoints.Count == 2 && board.Runs.Count == 1 && board.HeatmapLevels.Count == 1,
                "course board parses course, checkpoints, runs, and heatmap");

            var tracker = new RaceTracker();
            tracker.Select(board);
            // Inside Gold Rock City, then leave -> starts race
            var u1 = tracker.Update(31.1055, -4.8672, 10.0);
            check(u1.Kind == RaceTracker.RaceEventKind.None && !tracker.Started, "standing inside start does not start race yet");
            var u2 = tracker.Update(31.25, -4.8672, 10.5);
            check(u2.Kind == RaceTracker.RaceEventKind.Started && u2.MarkerEvent == "race-start" && tracker.Started,
                "leaving start island auto-triggers race-start");
            // Quitting and loading the save goes on from here; the original tracker carries on below.
            var loaded = new RaceTracker();
            check(loaded.Restore(tracker.Save(recording: true)) && loaded.Active && loaded.Started && loaded.StartGameHours == 10.5 && loaded.Course.Name == "Test Tour",
                "a started race continues from the save");
            loaded.Update(31.2386, -5.441, 12.0, arrivedIsland: 2);
            var loadedAgain = new RaceTracker();
            check(!loadedAgain.Restore(loaded.Save(recording: false)) && loadedAgain.ReachedCount == 1 && loadedAgain.IsCheckpointReached(0),
                "a saved race keeps its checkpoints, and that it wasn't being recorded");
            loadedAgain.Update(31.01, -5.0, 13.0);
            check(loadedAgain.Update(31.1055, -4.8672, 14.5, arrivedIsland: 1).Kind == RaceTracker.RaceEventKind.Finished && loadedAgain.Save(recording: true) == null,
                "a continued race finishes, and a finished one isn't saved");
            var waiting = new RaceTracker();
            waiting.Select(board);
            waiting.Update(31.1055, -4.8672, 10.0);
            var waitingLoaded = new RaceTracker();
            waitingLoaded.Restore(waiting.Save(recording: true));
            check(waitingLoaded.Update(31.25, -4.8672, 10.5).Kind == RaceTracker.RaceEventKind.Started, "a race saved at its start begins when the player leaves");
            // Out-of-order buoy does not trigger checkpoint 2 before checkpoint 1
            var uOutOfOrder = tracker.Update(31.0, -5.0, 11.0);
            check(uOutOfOrder.Kind == RaceTracker.RaceEventKind.None, "ordered race ignores second checkpoint before first");
            // Port arrival at Al'Nilem (island 2) triggers checkpoint 1
            var u3 = tracker.Update(31.2386, -5.441, 12.0, arrivedIsland: 2);
            check(u3.Kind == RaceTracker.RaceEventKind.Checkpoint && u3.MarkerEvent == "race-checkpoint" && tracker.ReachedCount == 1,
                "arriving at checkpoint 1 triggers race-checkpoint");
            // Passing within Mid Buoy triggers checkpoint 2
            var u4 = tracker.Update(31.01, -5.0, 13.0);
            check(u4.Kind == RaceTracker.RaceEventKind.Checkpoint && tracker.ReachedCount == 2,
                "entering open-water buoy triggers checkpoint 2");
            // Returning to Gold Rock City finishes race
            var u5 = tracker.Update(31.1055, -4.8672, 14.5, arrivedIsland: 1);
            check(u5.Kind == RaceTracker.RaceEventKind.Finished && u5.MarkerEvent == "race-finish" && tracker.Finished,
                "returning to finish island triggers race-finish");

            // 6. ChartPreview renders non-empty parchment + heatmap + markers image
            byte[] rgba = ChartPreview.RenderCourse(board, 256, 160, playerLat: 31.15, playerLon: -5.0);
            check(rgba.Length == 256 * 160 * 4, "chart preview produces exact RGBA32 byte buffer");
            bool hasNonBackground = false;
            for (int i = 0; i < rgba.Length; i += 4)
            {
                if (rgba[i] != 232 || rgba[i + 1] != 219 || rgba[i + 2] != 192) { hasNonBackground = true; break; }
            }
            check(hasNonBackground, "chart preview draws islands, heatmap, and route onto parchment");

            // 7. World detail parsing & world heatmap preview
            string worldJson = "{\"key\":\"vanilla\",\"name\":\"Vanilla Sailwind\",\"voyages\":1,\"courses\":[\"aestrin-tour\"],\"heatmap\":{\"levels\":[{\"cellDegrees\":0.2,\"max\":2,\"cells\":{\"155,-24\":2}}]},\"voyageList\":[{\"id\":\"7\",\"name\":\"Test Trip\",\"submitter\":\"Alice\",\"distanceNm\":120.5,\"hours\":14.2,\"boats\":[\"Dhow\"]}]}";
            var worldDetail = ChartroomCatalog.ParseWorldDetail(worldJson);
            check(worldDetail != null && worldDetail.VoyageList.Count == 1 && worldDetail.VoyageList[0].Name == "Test Trip" && worldDetail.HeatmapLevels.Count == 1,
                "world detail parses shared routes and heatmap");
            byte[] worldRgba = ChartPreview.RenderWorld(worldDetail, 160, 110);
            check(worldRgba.Length == 160 * 110 * 4 && raceExport.DistanceNm > 0, "world preview renders and export computes distanceNm");

            // 8. NameFilter allows normal profanity & innocent words ("digger"), blocks slurs/hate phrases
            check(NameFilter.IsAllowed("Gold Digger", out _), "NameFilter allows 'Gold Digger' (no naive substring false positive)");
            check(NameFilter.IsAllowed("Fuck this headwind shit", out _), "NameFilter allows ordinary profanity");
            check(NameFilter.IsAllowed("Test Voyage", out _), "NameFilter allows normal voyage names");
            check(!NameFilter.IsAllowed("bad faggot name", out _), "NameFilter blocks slurs");
            check(!NameFilter.IsAllowed("n1gg3r", out _), "NameFilter blocks leetspeak slurs");
            check(!NameFilter.IsAllowed("heil hitler", out _), "NameFilter blocks hate phrases");

            // 9. FeatureWorldIssueBody formats valid ScrambledSeasSaveContainer XML
            var ssWorld = new System.Collections.Generic.Dictionary<string, object>
            {
                ["kind"] = "scrambled", ["seed"] = -12345.0, ["islandSpread"] = 10000.0,
                ["minArchipelagoSeparation"] = 30000.0, ["minIslandSeparation"] = 2000.0,
                ["lonMin"] = -12.0, ["lonMax"] = 32.0, ["latMin"] = 26.0, ["latMax"] = 46.0,
                ["borderExpander"] = 1.0, ["scrambler"] = 60.0
            };
            string featureBody = VoyageExport.FeatureWorldIssueBody("My Cool Sea", ssWorld);
            check(featureBody != null && featureBody.Contains("### Name\n\nMy Cool Sea") && featureBody.Contains("<worldScramblerSeed>-12345</worldScramblerSeed>"),
                "FeatureWorldIssueBody produces valid worldFromXml payload");

            // 10. SkyTimeLabel classifies rough time from sun height & overcast conditions
            check(LogFormat.SkyTimeLabel(50, 12.1, false) == "around noon", "high sun reads around noon");
            check(LogFormat.SkyTimeLabel(22, 9.5, false) == "around morning", "mid rising sun reads around morning");
            check(LogFormat.SkyTimeLabel(6, 17.5, false) == "around evening", "low setting sun reads around evening");
            check(LogFormat.SkyTimeLabel(25, 10.0, true) == "sometime during day", "overcast day reads sometime during day");
            check(LogFormat.SkyTimeLabel(-15, 2.0, false) == "around night", "sun below horizon reads around night");
            check(LogFormat.SkyTimeLabel(-15, 2.0, true) == "sometime during night", "overcast night reads sometime during night");

            // 11. BuildVoyageJson with includeMarks: true preserves manual mark points and boat name
            string markLog = string.Join("\n", new[]
            {
                "{\"type\":\"session\",\"game\":\"g-marks\",\"world\":{\"kind\":\"vanilla\"}}",
                "{\"type\":\"position\",\"day\":1,\"hour\":8.0,\"lat\":31.0,\"lon\":-5.0}",
                "{\"type\":\"position\",\"day\":1,\"hour\":9.0,\"lat\":31.2,\"lon\":-4.8,\"boat\":\"dhow large\",\"event\":\"mark\"}",
                "{\"type\":\"position\",\"day\":1,\"hour\":10.0,\"lat\":31.4,\"lon\":-4.6,\"boat\":\"dhow large\",\"event\":\"mark\"}"
            });
            var parsedMarks = VoyageExport.ParseJsonl(markLog);
            var exportedMarks = VoyageExport.BuildVoyageJson(parsedMarks, "0.4.1", raceStretchOnly: false, name: "Marked Trip", includeMarks: true);
            check(exportedMarks.PointCount == 3 && exportedMarks.Boat == "dhow large",
                "includeMarks: true keeps manual marks and picks up boat name");

            // 12. MergeSidecarLog merges hidden Navigator fixes track for same game and ignores different game
            string navPrimary = string.Join("\n", new[]
            {
                "{\"type\":\"session\",\"game\":\"g-nav\",\"world\":{\"kind\":\"vanilla\"}}",
                "{\"type\":\"port\",\"day\":1,\"hour\":8.0,\"port\":\"Gold Rock City\",\"island\":3}"
            });
            string navSidecar = string.Join("\n", new[]
            {
                "{\"type\":\"session\",\"game\":\"g-nav\",\"world\":{\"kind\":\"vanilla\"}}",
                "{\"type\":\"position\",\"day\":1,\"hour\":8.0,\"lat\":31.1,\"lon\":-5.0,\"boat\":\"Dhow\",\"event\":\"race-start\"}",
                "{\"type\":\"position\",\"day\":1,\"hour\":9.0,\"lat\":31.3,\"lon\":-4.7,\"boat\":\"Dhow\"}",
                "{\"type\":\"position\",\"day\":1,\"hour\":10.0,\"lat\":31.5,\"lon\":-4.4,\"boat\":\"Dhow\",\"event\":\"race-finish\"}"
            });
            string otherSidecar = "{\"type\":\"session\",\"game\":\"g-other\",\"world\":{\"kind\":\"vanilla\"}}\n{\"type\":\"position\",\"day\":1,\"hour\":8.0,\"lat\":31.0,\"lon\":-5.0}";
            var mergedNav = VoyageExport.MergeSidecarLog(VoyageExport.ParseJsonl(navPrimary), VoyageExport.ParseJsonl(navSidecar));
            var exportedNav = VoyageExport.BuildVoyageJson(mergedNav, "0.4.4", raceStretchOnly: true, name: "Nav Race", includeMarks: true);
            check(exportedNav.PointCount == 3 && exportedNav.Boat == "Dhow" && exportedNav.HasRaceMarkers && mergedNav.Visits.Count == 1,
                "MergeSidecarLog merges hidden track, race markers, and primary port visits");
            var ignoredNav = VoyageExport.MergeSidecarLog(VoyageExport.ParseJsonl(navPrimary), VoyageExport.ParseJsonl(otherSidecar));
            check(ignoredNav.Points.Count == 0, "MergeSidecarLog ignores sidecar from a different game");

            // 13. Heatmap spoilerCells parse separately and are hidden until showSpoilers is true
            string spoilerWorldJson = "{\"key\":\"ss-test\",\"name\":\"Spoiler Sea\",\"voyages\":1,\"courses\":[],\"heatmap\":{\"levels\":[{\"cellDegrees\":0.2,\"max\":1,\"cells\":{\"155,-24\":1},\"spoilerCells\":{\"165,-24\":1}}]},\"voyageList\":[]}";
            var spoilerWorld = ChartroomCatalog.ParseWorldDetail(spoilerWorldJson);
            check(spoilerWorld != null && spoilerWorld.HeatmapLevels.Count == 1 && spoilerWorld.HeatmapLevels[0].Cells.Count == 1 && spoilerWorld.HeatmapLevels[0].SpoilerCells.Count == 1,
                "world detail parses normal cells and spoilerCells separately");
            byte[] noSpoilerImg = ChartPreview.RenderWorld(spoilerWorld, 120, 80, showSpoilers: false);
            byte[] withSpoilerImg = ChartPreview.RenderWorld(spoilerWorld, 120, 80, showSpoilers: true);
            bool imgsDiffer = false;
            for (int i = 0; i < noSpoilerImg.Length; i++) if (noSpoilerImg[i] != withSpoilerImg[i]) { imgsDiffer = true; break; }
            check(imgsDiffer, "RenderWorld changes output when showSpoilers toggles spoilerCells on");

            // 14. Track anchors, explicit range export, race validation, and simple port-to-port race creation
            string multiLegLog = string.Join("\n", new[]
            {
                "{\"type\":\"session\",\"game\":\"g-range\",\"world\":{\"kind\":\"vanilla\"}}",
                "{\"type\":\"position\",\"day\":1,\"hour\":6.0,\"lat\":31.1055,\"lon\":-4.8672,\"boat\":\"Dhow\"}",
                "{\"type\":\"port\",\"day\":1,\"hour\":6.0,\"port\":\"Gold Rock City\",\"island\":1}",
                "{\"type\":\"position\",\"day\":1,\"hour\":12.0,\"lat\":31.5,\"lon\":-4.9,\"boat\":\"Dhow\"}",
                "{\"type\":\"position\",\"day\":2,\"hour\":6.0,\"lat\":32.7484,\"lon\":-5.0826,\"boat\":\"Dhow\"}",
                "{\"type\":\"port\",\"day\":2,\"hour\":6.0,\"port\":\"Oasis\",\"island\":20}",
                "{\"type\":\"position\",\"day\":3,\"hour\":6.0,\"lat\":31.1055,\"lon\":-4.8672,\"boat\":\"Dhow\"}"
            });
            var rangeLog = VoyageExport.ParseJsonl(multiLegLog);
            var anchors = VoyageExport.BuildTrackAnchors(rangeLog);
            check(anchors.Count >= 3 && anchors[0].PointIndex == 0 && anchors[anchors.Count - 1].PointIndex == 3,
                "BuildTrackAnchors includes start, port visits, and latest");
            var sliced = VoyageExport.BuildVoyageJson(rangeLog, "0.4.6", raceStretchOnly: false, name: "Leg 1", fromIndex: 0, toIndex: 2);
            check(sliced.PointCount == 3 && Math.Abs(sliced.EndT - 54.0) < 0.01,
                "BuildVoyageJson slices to explicit fromIndex/toIndex");

            var simpleCourse = new ChartroomCatalog.CourseBoard
            {
                Id = "grc-oasis",
                Name = "GRC to Oasis",
                World = "vanilla",
                Ordered = true,
                Start = new ChartroomCatalog.CoursePlace { Name = "Gold Rock City", IslandNumber = 1, Lat = 31.1055, Lon = -4.8672, ReachDeg = 0.1, IsIsland = true },
                FinishAtLastCheckpoint = true
            };
            simpleCourse.Checkpoints.Add(new ChartroomCatalog.CoursePlace { Name = "Oasis", IslandNumber = 20, Lat = 32.7484, Lon = -5.0826, ReachDeg = 0.06, IsIsland = true });
            bool foundRange = VoyageExport.FindRaceRange(rangeLog, simpleCourse, out int rf, out int rt);
            var validCheck = VoyageExport.ValidateRaceRun(rangeLog, simpleCourse, rf, rt);
            check(foundRange && rf == 0 && rt == 2 && validCheck.Valid,
                "FindRaceRange and ValidateRaceRun locate and validate matching port-to-port race leg");
            var invalidCheck = VoyageExport.ValidateRaceRun(rangeLog, simpleCourse, 0, 1);
            check(!invalidCheck.Valid, "ValidateRaceRun flags missing checkpoint when stretch ends early");

            var stops = new List<VoyageExport.CourseStopInput>
            {
                new VoyageExport.CourseStopInput { IslandId = "alankh/gold_rock_city", Name = "Gold Rock City", Lat = 31.1055, Lon = -4.8672 },
                new VoyageExport.CourseStopInput { IslandId = "alankh/oasis", Name = "Oasis", Lat = 32.7484, Lon = -5.0826 }
            };
            string vanillaCourseJson = VoyageExport.BuildSimpleCourseJson("GRC to Oasis!", "vanilla", "Skeptic043", stops, ordered: true, description: "", out string vanillaId);
            check(vanillaId == "grc-to-oasis" && vanillaCourseJson.Contains("\"island\":\"alankh/gold_rock_city\"") && vanillaCourseJson.Contains("\"lastCheckpoint\":true"),
                "BuildSimpleCourseJson emits valid vanilla island course JSON");
            string ssCourseJson = VoyageExport.BuildSimpleCourseJson("Scrambled Sprint", "ss-0123456789abcdef", "Skeptic043", stops, ordered: false, description: "", out string ssId);
            check(ssId == "scrambled-sprint" && ssCourseJson.Contains("\"radiusNm\":3") && !ssCourseJson.Contains("\"island\":"),
                "BuildSimpleCourseJson uses 3 nm marks for Scrambled Seas worlds");

            var extracted = VoyageExport.ExtractWaypointsFromLog(rangeLog);
            check(extracted.Count == 2 && extracted[0].Name == "Gold Rock City" && extracted[1].Name == "Oasis",
                "ExtractWaypointsFromLog pulls unique port visits and marks in chronological order");
            byte[] selImg = ChartPreview.RenderTrackSelection(rangeLog, 0, 2, 120, 80);
            var ssIslands = new List<ChartPreview.WorldIsland>
            {
                new ChartPreview.WorldIsland { IslandNumber = 1, Lat = 31.1055, Lon = -4.8672, ReachDeg = 0.1, Secret = false }
            };
            byte[] draftImg = ChartPreview.RenderDraftCourse(extracted, "ss-0123456789abcdef", ordered: true, playerLat: 31.5, playerLon: -4.9, width: 120, height: 80, worldIslands: ssIslands);
            check(rangeLog.VisitedIslands.Contains(1) && rangeLog.VisitedIslands.Contains(20),
                "ParseJsonl tracks visited island numbers from port visits");
            check(selImg.Length == 120 * 80 * 4 && draftImg.Length == 120 * 80 * 4,
                "RenderTrackSelection and RenderDraftCourse render valid RGBA32 previews with coastline polygons");
        }

        private static bool Same(VoyageExport.ParsedLog a, VoyageExport.ParsedLog b)
        {
            var options = new JsonSerializerOptions { IncludeFields = true };
            return JsonSerializer.Serialize(a, options) == JsonSerializer.Serialize(b, options);
        }
    }
}
