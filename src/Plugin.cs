using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace VoyageRecorder
{
    [BepInPlugin(Id, "Voyage Recorder", Version)]
    // Loaded first when installed, so the navigator can be followed and Climate's settings followed from the start.
    [BepInDependency(VirtualCrewId, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.raddude.climate", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.johngilb.blackbox", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        public const string Id = "com.skeptic043.sailwind.voyagerecorder";
        public const string Version = "0.5.6";

        private static Plugin instance;
        private static ManualLogSource log;

        private ConfigEntry<KeyboardShortcut> recordKey;
        private ConfigEntry<KeyboardShortcut> locationKey;
        private ConfigEntry<KeyboardShortcut> markerKey;
        private ConfigEntry<int> interval;
        private ConfigEntry<bool> startOnLoad;
        private ConfigEntry<bool> loadMessage;
        private ConfigEntry<bool> sleepReadings;
        private ConfigEntry<bool> duringSleep;
        private ConfigEntry<RecordingArea> recordingArea;
        private ConfigEntry<bool> recordBoat;
        private ConfigEntry<bool> recordCourse;
        private ConfigEntry<bool> recordWind;
        private ConfigEntry<bool> recordHull;
        private ConfigEntry<bool> recordPorts;
        private ConfigEntry<bool> recordPortBoats;
        private ConfigEntry<bool> recordPurchasedBoats;
        private ConfigEntry<bool> recordLandfalls;
        private ConfigEntry<bool> recordMissions;
        private ConfigEntry<bool> portlessHints;
        private ConfigEntry<bool> secretHints;
        private ConfigEntry<bool> navigatorFixes;
        private ConfigEntry<bool> showDot;
        private ConfigEntry<DotCorner> dotCorner;
        private ConfigEntry<DotSize> dotSize;
        private ConfigEntry<bool> hideVoyagesBoards;

        private bool recording;
        // A session line goes before the first reading after each load or new game.
        private bool sessionPending = true;
        private bool sidecarSessionPending = true;
        private Coroutine timer;
        private Coroutine landfallTimer;
        private Coroutine startWhenPlaying;
        private readonly IslandLandfalls landfalls = new IslandLandfalls();
        // Made the first time it is shown.
        private RecordingDot dot;
        private bool writeFailed;
        // The note box while it's open.
        private NoteBox noteBox;
        // The marker menu while it's open.
        private MarkerMenu markerMenu;
        // The latest recorded location or race marker this session, which the marker menu can undo.
        // Where the position before it was written, so undoing it doesn't hold back the next timed reading.
        private (string Id, string Label, Vector3? Before)? lastMark;
        // Where the last position was written this session; a timed reading closer than StillMetres to it is skipped.
        private Vector3? lastWritten;
        // Missions already written this session; Chartroom skips repeats across sessions itself.
        // Missions by origin and destination: a port's board makes new missions each visit, all with the same hint.
        private readonly HashSet<string> writtenMissions = new HashSet<string>();
        private static readonly HashSet<string> logged = new HashSet<string>();

        // Under a sixth of a chart mile, so a skipped reading changes nothing on the chart.
        private const float StillMetres = 10f;
        private const float LandfallIntervalSeconds = 3f;

        private void RegisterBlackBox()
        {
            var box = BlackBoxReports.BlackBoxClient.Register(Id);
            box.IncludeConfig(Config, "Chartroom Voyages.GitHub OAuth Client ID");
            box.AddSummary(() =>
                "version " + Version +
                ", slot: " + SaveSlots.currentSlot +
                ", recording: " + recording +
                ", atPort: " + (atPort != null ? atPort.GetPortName() : "none") +
                ", portBoats: " + (recordPortBoats != null && recordPortBoats.Value) +
                ", purchasedBoats: " + (recordPurchasedBoats != null && recordPurchasedBoats.Value) +
                ", navigatorFixes: " + (navigatorFixes != null && navigatorFixes.Value) +
                ", writeFailed: " + writeFailed);
            box.AddFile("state.txt", () =>
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("Voyage Recorder " + Version);
                sb.AppendLine("Slot: " + SaveSlots.currentSlot);
                sb.AppendLine("Recording: " + recording);
                sb.AppendLine("WriteFailed: " + writeFailed);
                sb.AppendLine("SessionPending: " + sessionPending);
                sb.AppendLine("AtPort: " + (atPort != null ? atPort.GetPortName() : "none"));
                sb.AppendLine("RecordPorts: " + (recordPorts != null && recordPorts.Value));
                sb.AppendLine("RecordPortBoats: " + (recordPortBoats != null && recordPortBoats.Value));
                sb.AppendLine("RecordPurchasedBoats: " + (recordPurchasedBoats != null && recordPurchasedBoats.Value));
                sb.AppendLine("RecordLandfalls: " + (recordLandfalls != null && recordLandfalls.Value));
                sb.AppendLine("NavigatorFixes: " + (navigatorFixes != null && navigatorFixes.Value));
                sb.AppendLine("GitHubSignedIn: " + (SiteClient != null && SiteClient.IsSignedIn));
                return sb.ToString();
            }, inSessions: true);
        }

        private void Awake()
        {
            instance = this;
            log = Logger;
            recordKey = Config.Bind("Controls", "Record key", new KeyboardShortcut(KeyCode.J),
                "Press to start or stop recording.");
            locationKey = Config.Bind("Controls", "Location key", new KeyboardShortcut(KeyCode.V),
                "Press to record your location once, whether or not you're recording.");
            markerKey = Config.Bind("Controls", "Marker menu key", new KeyboardShortcut(KeyCode.V, KeyCode.LeftShift),
                "Press to mark a race start, checkpoint or finish, write a note about where you are, or undo your last mark, whether or not you're recording.");
            // Configuration Manager lists a section's settings by Order, highest first.
            interval = Config.Bind("Recording", "Interval", 60, new ConfigDescription(
                "Seconds between readings while recording, in game time.",
                new AcceptableValueRange<int>(10, 600), new ConfigurationManagerAttributes { Order = 7 }));
            startOnLoad = Config.Bind("Recording", "Start recording on load", false, new ConfigDescription(
                "Start recording by itself when you load a save or start a new game, once you're in the game.", null,
                new ConfigurationManagerAttributes { Order = 6 }));
            loadMessage = Config.Bind("Recording", "Recording message on load", true, new ConfigDescription(
                "Show the Recording message when Start recording on load starts recording.", null,
                new ConfigurationManagerAttributes { Order = 5 }));
            recordingArea = BindRecordingArea(Config);
            navigatorFixes = Config.Bind("Recording", "Navigator fixes", false, new ConfigDescription(
                "Record your Virtual Crew navigator's position readings and dead reckoning, with how far off they could be, instead of automatic position readings. Manual locations, race markers, notes, ports and landfalls are still recorded. Needs Virtual Crew 0.4.1 or newer.",
                null, new ConfigurationManagerAttributes { Order = 3 }));
            sleepReadings = Config.Bind("Recording", "Sleep and wake readings", true, new ConfigDescription(
                "Take a reading when you fall asleep and when you wake up.", null, new ConfigurationManagerAttributes { Order = 2 }));
            duringSleep = Config.Bind("Recording", "Record during sleep", false, new ConfigDescription(
                "Keep taking readings while you sleep.", null, new ConfigurationManagerAttributes { Order = 1 }));
            recordBoat = Config.Bind("Details", "Boat", true, "Record which boat you are aboard.");
            recordCourse = Config.Bind("Details", "Course and speed", true, "Record the boat's course and speed.");
            recordWind = Config.Bind("Details", "Wind", true, "Record the wind's direction and strength.");
            recordHull = Config.Bind("Details", "Hull damage", true, "Record the hull damage of the boat you're aboard, in percent.");
            recordPorts = Config.Bind("Details", "Port visits", true, "Record port arrivals when you tie your boat to a dock cleat, and departures after leaving.");
            recordPortBoats = Config.Bind("Details", "Boats at ports and landfalls", true,
                "Record boats moored or held at a port when you dock, and at an island when you make landfall. Excludes your current boat and companion tenders.");
            recordPurchasedBoats = Config.Bind("Details", "Include purchased boats", true,
                "Include already-purchased boats when detecting boats at ports and landfalls. Turn off to record only boats for sale.");
            recordLandfalls = Config.Bind("Details", "Island landfalls", true,
                "Record when you step ashore while recording or use the Location key on an island.");
            recordMissions = Config.Bind("Details", "Missions", true,
                "Record the missions you see in your mission book or on a port's mission board, with the heading or coordinates Scrambled Seas shows, so Chartroom can draw search areas. Needs Scrambled Seas giving a destination hint.");
            portlessHints = Config.Bind("Details", "Island hints at capitals", false,
                "When the mission board at Gold Rock City, Fort Aestrin or Dragon Cliffs shows, or your mission book shows a mission from one, record a hint toward each island in that region without a port, so Chartroom can draw search areas for them. Hints follow Scrambled Seas' destination hint when it gives one.");
            secretHints = Config.Bind("Details", "Secret island hints", false, "Show secret islands as search area hints.");
            showDot = Config.Bind("Recording dot", "Show", false, new ConfigDescription(
                "Show a flashing red dot in a corner of the screen while recording.", null, new ConfigurationManagerAttributes { Order = 3 }));
            dotCorner = Config.Bind("Recording dot", "Corner", DotCorner.TopRight, new ConfigDescription(
                "The corner the dot sits in.", null, new ConfigurationManagerAttributes { Order = 2 }));
            dotSize = Config.Bind("Recording dot", "Size", DotSize.Small, new ConfigDescription(
                "How big the dot is.", null, new ConfigurationManagerAttributes { Order = 1 }));
            hideVoyagesBoards = Config.Bind("Display", "Hide Chartroom Voyages boards", false,
                "Hides the in-world Chartroom Voyages notice boards at Gold Rock City, Fort Aestrin, and Dragon Cliffs.");
            CapitalBoards.SetVisible(!hideVoyagesBoards.Value);
            hideVoyagesBoards.SettingChanged += (_, __) => CapitalBoards.SetVisible(!hideVoyagesBoards.Value);
            recordKey.SettingChanged += (_, __) => KeysChanged();
            locationKey.SettingChanged += (_, __) => KeysChanged();
            markerKey.SettingChanged += (_, __) => KeysChanged();
            showDot.SettingChanged += (_, __) => UpdateDot();
            dotCorner.SettingChanged += (_, __) => UpdateDot();
            dotSize.SettingChanged += (_, __) => UpdateDot();
            interval.SettingChanged += (_, __) => StartTimer();
            duringSleep.SettingChanged += (_, __) => { if (GameState.sleeping) StartTimer(); };
            recordLandfalls.SettingChanged += (_, __) =>
            {
                StopLandfallTimer();
                landfalls.Rebaseline();
                StartLandfallTimer();
            };

            try
            {
                Discoveries.OnClimateChanged(ClimateChanged);
            }
            catch (Exception exception)
            {
                LogOnce("Voyage Recorder could not follow Climate's settings: " + exception);
            }

            FollowNavigator();

            InitVoyageBoard(Config);
            RegisterBlackBox();

            new Harmony(Id).PatchAll(typeof(Plugin).Assembly);
            Logger.LogInfo("Voyage Recorder loaded.");
        }

        private static ConfigEntry<RecordingArea> BindRecordingArea(ConfigFile config)
        {
            bool onlyAboard = config.Bind("Recording", "Only while aboard", false,
                new ConfigDescription("Used to choose the initial Recording area when upgrading.", null,
                    new ConfigurationManagerAttributes { Browsable = false })).Value;
            return config.Bind("Recording", "Recording area", onlyAboard ? RecordingArea.AboardOnly : RecordingArea.Anywhere, new ConfigDescription(
                "Anywhere records in all locations. AboardOnly limits automatic readings to boats. AshoreOnly limits automatic readings, marks and notes to dry island ground, including docks.",
                null, new ConfigurationManagerAttributes { Order = 4 }));
        }

        // The one per-frame cost: a single any-key query. The two keys are checked only after it.
        private void Update()
        {
            if (!Input.anyKeyDown) return;
            bool record = Pressed(recordKey.Value);
            bool location = Pressed(locationKey.Value);
            bool marker = Pressed(markerKey.Value);
            // The marker menu's key is usually the location key with a modifier, which also matches the location key.
            if (marker) location = false;
            // While the note box, marker menu or parchment board is open, keys are typing or choosing, not commands.
            if ((!record && !location && !marker) || noteBox != null || markerMenu != null || IsVoyageBoardOpen || !GameState.playing || GameState.inCursorMenu) return;
            if (record)
            {
                if (recording) StopRecording();
                else StartRecording();
            }
            if (location) RecordLocation();
            if (marker) OpenMarkerMenu();
        }

        private RecorderKeys Keys => new RecorderKeys
        {
            Record = recordKey.Value.ToString(), Location = locationKey.Value.ToString(), Marker = markerKey.Value.ToString()
        };

        // A key changed in Configuration Manager reaches Chartroom's keybinding overlay on the next line it reads.
        // Outside a session, the next session line carries the new keys anyway.
        private void KeysChanged()
        {
            if (sessionPending || !CanRead) return;
            try
            {
                Write(LogFormat.KeysChanged(Keys), GameState.day, Sun.sun.globalTime);
            }
            catch (Exception exception)
            {
                ReadingFailed(exception);
            }
        }

        // Like a key change: a Climate setting changed during a session reaches Chartroom on the next line it reads.
        private void ClimateChanged()
        {
            if (sessionPending || !CanRead) return;
            try
            {
                ClimateInfo climate = Discoveries.Climate();
                if (climate != null) Write(LogFormat.ClimateChanged(climate), GameState.day, Sun.sun.globalTime);
            }
            catch (Exception exception)
            {
                ReadingFailed(exception);
            }
        }

        private static bool Pressed(KeyboardShortcut key)
        {
            if (key.MainKey == KeyCode.None || !Input.GetKeyDown(key.MainKey)) return false;
            foreach (KeyCode modifier in key.Modifiers)
                if (!Input.GetKey(modifier)) return false;
            return true;
        }

        // One position on request, recording or not.
        private void RecordLocation()
        {
            if (!CanRead) return;
            try
            {
                Transform boat = GameState.currentBoat;
                if (!AllowManualPosition(boat)) return;
                WriteMark("mark", "Location", boat, PlayerGlobe());
                Notify("Location recorded");
                if (recordLandfalls.Value) ReadLandfall(manual: true);
            }
            catch (Exception exception)
            {
                ReadingFailed(exception);
            }
        }

        // A race marker is a recorded location with its own event, written whether or not you're recording.
        private void OpenMarkerMenu()
        {
            if (!CanRead || markerMenu != null) return;
            markerMenu = MarkerMenu.Open(this, lastMark?.Label.ToLowerInvariant(), choice =>
            {
                markerMenu = null;
                if (choice == "board")
                {
                    OpenVoyageBoard();
                    return;
                }
                if (choice == "note")
                {
                    OpenNote();
                    return;
                }
                if (!CanRead) return;
                try
                {
                    if (choice == "undo")
                    {
                        if (lastMark == null) return;
                        Write(LogFormat.Undo(lastMark.Value.Id), GameState.day, Sun.sun.globalTime);
                        Notify(lastMark.Value.Label + " removed");
                        lastWritten = lastMark.Value.Before;
                        lastMark = null;
                        return;
                    }
                    foreach (var option in MarkerMenu.Choices)
                    {
                        if (option.Event != choice) continue;
                        Transform boat = GameState.currentBoat;
                        if (!AllowManualPosition(boat)) return;
                        WriteMark(choice, option.Label, boat, PlayerGlobe());
                        Notify(option.Label + " recorded");
                    }
                }
                catch (Exception exception)
                {
                    ReadingFailed(exception);
                }
            });
        }

        // The note keeps the reading from when the box opened, the place it's about, and is written on Save.
        private void OpenNote()
        {
            if (!CanRead || noteBox != null) return;
            try
            {
                Transform boat = GameState.currentBoat;
                if (!AllowManualPosition(boat)) return;
                Reading reading = TakeReading(null, boat, PlayerGlobe());
                noteBox = NoteBox.Open(this, text => WriteNote(reading, text));
            }
            catch (Exception exception)
            {
                ReadingFailed(exception);
            }
        }

        // False when the note couldn't be written, so the box stays open with the text still in it.
        private bool WriteNote(Reading reading, string text)
        {
            try
            {
                string id = Guid.NewGuid().ToString("N").Substring(0, 12);
                Write(LogFormat.Note(reading, id, text), reading.Day, reading.Hour);
                Notify("Note saved");
                return true;
            }
            catch (Exception exception)
            {
                ReadingFailed(exception);
                return false;
            }
        }

        private void StartRecording(bool notify = true)
        {
            CancelStartWhenPlaying();
            // Leaving while recording was off isn't seen; forget that port rather than time its departure now.
            // Still there, it stays the port you're at, so restarting doesn't record a second arrival.
            if (HasLeftPort()) atPort = null;
            recording = true;
            Record("start");
            StartTimer();
            StartLandfallTimer();
            UpdateDot();
            if (notify) Notify("Recording");
        }

        private void StopRecording()
        {
            CancelStartWhenPlaying();
            Record("stop");
            recording = false;
            StopTimer();
            StopLandfallTimer();
            landfalls.Rebaseline();
            UpdateDot();
            Notify("Stopped recording");
        }

        // Restarts timed readings when they are wanted: while recording, and while awake unless the player
        // wants them through the night.
        private void StartTimer()
        {
            StopTimer();
            if (!recording || (GameState.sleeping && !duringSleep.Value)) return;
            timer = StartCoroutine(Readings(interval.Value));
        }

        private void StopTimer()
        {
            if (timer != null) StopCoroutine(timer);
            timer = null;
        }

        // Unity schedules the wait itself in scaled time, so no code of ours runs between readings
        // and a paused game (time scale 0) never wakes it.
        private IEnumerator Readings(int seconds)
        {
            var wait = new WaitForSeconds(seconds);
            while (true)
            {
                yield return wait;
                Record(null);
            }
        }

        private void StartLandfallTimer()
        {
            if (recording && recordLandfalls.Value && !GameState.sleeping && landfallTimer == null)
                landfallTimer = StartCoroutine(ReadLandfalls());
        }

        private void StopLandfallTimer()
        {
            if (landfallTimer != null) StopCoroutine(landfallTimer);
            landfallTimer = null;
            landfalls.ClearPending();
        }

        private IEnumerator ReadLandfalls()
        {
            var wait = new WaitForSeconds(LandfallIntervalSeconds);
            while (true)
            {
                ReadLandfall();
                yield return wait;
            }
        }

        private void ReadLandfall(bool manual = false)
        {
            if (!CanRead || GameState.justStarted || GameState.recovering)
            {
                landfalls.Reset();
                return;
            }
            if (GameState.sleeping) return;

            try
            {
                IslandHorizon island = Discoveries.ConfirmLandfall(landfalls, manual);
                if (island == null) return;

                LandfallVisit visit = Discoveries.Landfall(island, GameState.day, Sun.sun.globalTime, PlayerGlobe());
                if (recordPortBoats.Value && island.islandIndex > 0)
                    visit.Boats = Discoveries.BoatsAt(null, island.islandIndex, recordPurchasedBoats.Value);
                Write(LogFormat.Landfall(visit), visit.Day, visit.Hour);
                landfalls.Recorded(island.GetInstanceID(), visit.Lon, visit.Lat);
            }
            catch (Exception exception)
            {
                ReadingFailed(exception);
            }
        }

        // After a load or new game, recording starts once the player is in the game: past the loading screen and
        // the press-F screen, and after the game's first moments. Checked twice a second until then, in real time
        // because the game may be paused while loading.
        private void StartRecordingWhenPlaying(bool continueRace = false)
        {
            if (!startOnLoad.Value && !continueRace) return;
            startWhenPlaying = StartCoroutine(WaitUntilPlaying(continueRace));
        }

        // The player starting or stopping recording themselves wins over starting it by itself.
        private void CancelStartWhenPlaying()
        {
            if (startWhenPlaying != null) StopCoroutine(startWhenPlaying);
            startWhenPlaying = null;
        }

        private IEnumerator WaitUntilPlaying(bool continueRace)
        {
            var wait = new WaitForSecondsRealtime(0.5f);
            while (!GameState.playing || GameState.currentlyLoading || GameState.justStarted) yield return wait;
            startWhenPlaying = null;
            // Turning the setting off meanwhile wins.
            if (!recording && (startOnLoad.Value || continueRace)) StartRecording(loadMessage.Value && !ActiveRace.Active);
            if (ActiveRace.Active) Notify("Tracking race: " + ActiveRace.Course.Name);
        }

        private void UpdateDot()
        {
            if (recording && showDot.Value) (dot ??= new RecordingDot(this)).Show(dotCorner.Value, dotSize.Value);
            else dot?.Hide();
        }

        internal static void Notify(string text)
        {
            VoyageNotification.Show(text);
        }

        internal static void LogInfo(string message) => log?.LogInfo(message);

        private static bool CanRead => GameState.playing && !GameState.currentlyLoading;

        private bool AllowManualPosition(Transform boat)
        {
            if (AllowsPosition(recordingArea.Value, boat, manual: true)) return true;
            Notify("Only available ashore");
            return false;
        }

        // A reading while recording: timed (no event name) or for an event, plus an approximate port departure.
        private void Record(string eventName, bool wakingInTavern = false)
        {
            if (!recording || !CanRead) return;
            try
            {
                Transform boat = GameState.currentBoat;
                Vector3 globe = PlayerGlobe();
                if (AllowsPosition(recordingArea.Value, boat, wakingInTavern: wakingInTavern))
                {
                    // Timed readings while standing still add nothing. Events can mark the same position again.
                    bool still = eventName == null && lastWritten.HasValue && GlobeMetres(lastWritten.Value, globe) < StillMetres;
                    if (!still)
                    {
                        if (NavigatorReplacesPositions) WriteSidecarPosition(eventName, boat, globe);
                        else WritePosition(eventName, boat, globe);
                    }
                }
                CheckActiveRace(globe);
                if (recordPorts.Value) RecordPortDeparture();
            }
            catch (Exception exception)
            {
                ReadingFailed(exception);
            }
        }

        private void ReadingFailed(Exception exception)
        {
            if (!writeFailed) log.LogError("Voyage Recorder could not take a reading: " + exception);
            writeFailed = true;
        }

        private static Vector3 PlayerGlobe() => FloatingOriginManager.instance.GetGlobeCoords(Refs.observerMirror.transform);

        // Ground distance between two globe positions: 9000 m to a degree, x east and z north.
        private static float GlobeMetres(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude * 9000f;

        // currentBoat is the boat's model; its parent is the boat itself, with the rigidbody.
        internal static Transform BoatRoot(Transform boat) => boat.parent != null ? boat.parent : boat;

        // Speed over ground as the game's speedometer shows it.
        private static double Knots(Vector3 velocity) => new Vector2(velocity.x, velocity.z).magnitude * LogFormat.KnotsPerMetrePerSecond;

        // A recorded location or race marker, with an id so the marker menu can undo the latest one.
        private void WriteMark(string eventName, string label, Transform boat, Vector3 globe)
        {
            Reading reading = TakeReading(eventName, boat, globe);
            reading.Id = Guid.NewGuid().ToString("N").Substring(0, 12);
            Vector3? before = lastWritten;
            Write(LogFormat.Position(reading), reading.Day, reading.Hour);
            lastWritten = globe;
            lastMark = (reading.Id, label, before);
        }

        private void WritePosition(string eventName, Transform boat, Vector3 globe)
        {
            Reading reading = TakeReading(eventName, boat, globe);
            Write(LogFormat.Position(reading), reading.Day, reading.Hour);
            lastWritten = globe;
        }

        // Hidden sidecar track written when Navigator fixes is on, so Chartroom stays spoiler-free while
        // Chartroom Voyages exports and race submissions still have an accurate route.
        private void WriteSidecarPosition(string eventName, Transform boat, Vector3 globe, bool withId = false)
        {
            Reading reading = TakeReading(eventName, boat, globe);
            if (withId) reading.Id = Guid.NewGuid().ToString("N").Substring(0, 12);
            WriteSidecar(LogFormat.Position(reading), reading.Day, reading.Hour);
            lastWritten = globe;
        }

        private Reading TakeReading(string eventName, Transform boat, Vector3 globe)
        {
            var reading = new Reading
            {
                Day = GameState.day,
                Hour = Sun.sun.globalTime,
                Lat = globe.z,
                Lon = globe.x,
                Event = eventName,
            };
            if (boat != null)
            {
                Transform root = BoatRoot(boat);
                if (recordBoat.Value) reading.Boat = LogFormat.BoatName(root.name);
                Rigidbody body = root.GetComponent<Rigidbody>();
                if (recordCourse.Value && body != null)
                {
                    Vector3 velocity = body.velocity;
                    double knots = Knots(velocity);
                    reading.Knots = knots;
                    // A boat at rest has no course.
                    if (knots >= 0.1) reading.Course = LogFormat.Bearing(velocity.x, velocity.z);
                }
                BoatDamage damage = root.GetComponent<BoatDamage>();
                if (recordHull.Value && damage != null) reading.Hull = Mathf.RoundToInt(damage.hullDamage * 100f);
            }
            if (recordWind.Value)
            {
                // currentWind is the air's velocity, so it points downwind; the wind comes from the opposite way.
                Vector3 wind = Wind.currentWind;
                reading.WindKnots = Knots(wind);
                reading.WindSpeed = LogFormat.AnemometerScale(new Vector2(wind.x, wind.z).magnitude, Discoveries.WindicatorsKnots);
                reading.WindFrom = LogFormat.Bearing(-wind.x, -wind.z);
            }
            return reading;
        }

        // Only when a mission list shows, in the mission book or on a port's board: each origin and destination
        // once a session, as its mission screen describes it. Recording needn't be on: Chartroom reads the whole
        // log when it starts following.
        private void RecordMissions(Mission[] missions)
        {
            try
            {
                if (!GameState.playing || missions == null) return;
                int day = GameState.day;
                double hour = Sun.sun.globalTime;
                // Hints have their own failure handling, so a failed hint never costs the missions.
                try
                {
                    var origins = new List<Port>();
                    foreach (Mission mission in missions)
                        if (mission?.originPort != null && !origins.Contains(mission.originPort)) origins.Add(mission.originPort);
                    WriteCapitalHints(origins, day, hour);
                }
                catch (Exception exception)
                {
                    LogOnce("Voyage Recorder could not record island hints: " + exception);
                }
                if (!recordMissions.Value) return;
                int written = 0;
                foreach (Mission mission in missions)
                {
                    if (mission?.originPort == null || mission.destinationPort == null) continue;
                    string key = mission.originPort.portIndex + ">" + mission.destinationPort.portIndex;
                    if (writtenMissions.Contains(key)) continue;
                    // Without a hint nothing is written, so a hint turned on later is still recorded.
                    MissionHint? hint = Discoveries.Hint(mission, day, hour);
                    if (!hint.HasValue) continue;
                    Write(LogFormat.Mission(hint.Value), day, hour);
                    writtenMissions.Add(key);
                    written++;
                }
                if (written > 0) log.LogInfo($"Voyage Recorder noted {written} mission{(written == 1 ? "" : "s")}.");
            }
            catch (Exception exception)
            {
                LogOnce("Voyage Recorder could not record missions: " + exception);
            }
        }

        internal static void LogOnce(string message)
        {
            if (logged.Add(message)) log?.LogWarning(message);
        }

        internal static string CurrentLogPath() =>
            Path.Combine(Path.Combine(Application.persistentDataPath, "Voyage Recorder"), "slot" + SaveSlots.currentSlot + ".jsonl");

        internal static string CurrentSidecarTrackPath() =>
            Path.Combine(Path.Combine(Application.persistentDataPath, "Voyage Recorder"), "slot" + SaveSlots.currentSlot + ".track.jsonl");

        private void WriteSidecar(string line, int day, double hour)
        {
            string path = CurrentSidecarTrackPath();
            string folder = Path.GetDirectoryName(path);
            string text = "";
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(folder);
                text += LogFormat.Header(Version, SaveSlots.currentSlot);
            }
            if (sidecarSessionPending) text += LogFormat.Session(day, hour, GameId, Optional(Discoveries.World, "the world"), Optional(Discoveries.Plugins, "the loaded mods"), Keys,
                Optional(Discoveries.Climate, "Climate's settings"), Optional(Discoveries.TerraIncognita, "Terra Incognita's islands"), Discoveries.ClockPercent());
            text += line;
            File.AppendAllText(path, text);
            sidecarSessionPending = false;
        }

        private void Write(string line, int day, double hour)
        {
            string path = CurrentLogPath();
            string folder = Path.GetDirectoryName(path);
            string text = "";
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(folder);
                text += LogFormat.Header(Version, SaveSlots.currentSlot);
            }
            if (sessionPending) text += LogFormat.Session(day, hour, GameId, Optional(Discoveries.World, "the world"), Optional(Discoveries.Plugins, "the loaded mods"), Keys,
                Optional(Discoveries.Climate, "Climate's settings"), Optional(Discoveries.TerraIncognita, "Terra Incognita's islands"), Discoveries.ClockPercent());
            text += line;
            // Opened, appended and closed each time, so Chartroom can read while the game writes.
            File.AppendAllText(path, text);
            sessionPending = false;
            writeFailed = false;
        }

        // A session detail that can't be read is left out of the session line, and the line is still written.
        private static T Optional<T>(Func<T> read, string what) where T : class
        {
            try
            {
                return read();
            }
            catch (Exception exception)
            {
                LogOnce($"Voyage Recorder could not read {what}: {exception}");
                return null;
            }
        }

        // Recording is off after every load and new game, and the next reading starts a new session.
        private static void ResetForNewSession()
        {
            if (instance == null) return;
            instance.EnsureCapitalBoardsWhenPlaying();
            instance.recording = false;
            instance.CancelStartWhenPlaying();
            instance.StopTimer();
            instance.StopLandfallTimer();
            instance.landfalls.Reset();
            instance.UpdateDot();
            instance.sessionPending = true;
            instance.sidecarSessionPending = true;
            instance.lastWritten = null;
            instance.atPort = null;
            instance.asleep = false;
            if (instance.noteBox != null) instance.noteBox.Close();
            instance.noteBox = null;
            if (instance.markerMenu != null) instance.markerMenu.Close();
            instance.markerMenu = null;
            if (instance.boardUI != null) instance.boardUI.Close();
            instance.ActiveRace.Clear();
            instance.currentLog.Clear();
            instance.currentSidecar.Clear();
            instance.lastMark = null;
            instance.writtenMissions.Clear();
        }

        [HarmonyPatch(typeof(PickupableBoatMooringRope), nameof(PickupableBoatMooringRope.MoorTo))]
        private static class DockMooringPatch
        {
            private static void Postfix(PickupableBoatMooringRope __instance, GPButtonDockMooring mooring)
            {
                if (instance != null) instance.RecordMooring(__instance, mooring);
            }
        }

        // Every mission list goes through DisplayMissions: the mission book's accepted missions, and each page of a
        // port's mission board.
        [HarmonyPatch(typeof(MissionListUI), nameof(MissionListUI.DisplayMissions))]
        private static class MissionListPatch
        {
            private static void Postfix(Mission[] missions)
            {
                if (instance != null) instance.RecordMissions(missions);
            }
        }

        // Which game a session belongs to, kept in the save's mod data so it survives saving and loading. A new
        // game gets a new one; so does a save made before Voyage Recorder kept one, from its next save on.
        private static string GameId => GameState.modData != null && GameState.modData.TryGetValue(Id, out string game) ? game : null;

        private static void NewGameId()
        {
            if (GameState.modData != null) GameState.modData[Id] = Guid.NewGuid().ToString("N").Substring(0, 12);
        }

        [HarmonyPatch(typeof(SaveLoadManager), nameof(SaveLoadManager.LoadGame))]
        private static class LoadGamePatch
        {
            private static void Prefix() => ResetForNewSession();

            // LoadGame puts the save's mod data in place before it returns.
            private static void Postfix()
            {
                if (GameId == null) NewGameId();
                if (instance != null) instance.StartRecordingWhenPlaying(instance.ContinueSavedRace());
            }
        }

        [HarmonyPatch(typeof(StartMenu), "StartNewGame")]
        private static class NewGamePatch
        {
            private static void Prefix()
            {
                ResetForNewSession();
                NewGameId();
                // Mod data isn't cleared for a new game, so the last save's race must not carry over.
                GameState.modData?.Remove(RaceKey);
                instance?.StartRecordingWhenPlaying();
            }
        }

        [HarmonyPatch(typeof(Sleep), nameof(Sleep.FallAsleep))]
        private static class FallAsleepPatch
        {
            private static void Postfix()
            {
                if (instance == null) return;
                if (GameState.recovering) instance.landfalls.Reset();
                if (!instance.OnFallAsleep() || !instance.recording) return;
                instance.StopLandfallTimer();
                if (instance.sleepReadings.Value) instance.Record("sleep");
                if (!instance.duringSleep.Value) instance.StopTimer();
                // Sleep speeds up time, which the dot's flashing is timed by.
                instance.UpdateDot();
            }
        }

        [HarmonyPatch(typeof(Sleep), nameof(Sleep.WakeUp))]
        private static class WakeUpPatch
        {
            // WakeUp clears the tavern flag before the controller has refreshed ground contact.
            private static void Prefix(out bool __state) => __state = GameState.sleepingInTavern;

            private static void Postfix(bool __state)
            {
                if (instance == null || !instance.OnWakeUp() || !instance.recording) return;
                if (instance.sleepReadings.Value) instance.Record("wake", wakingInTavern: __state);
                if (!instance.duringSleep.Value) instance.StartTimer();
                instance.StartLandfallTimer();
                instance.UpdateDot();
            }
        }
    }
}
