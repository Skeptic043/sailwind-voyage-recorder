# Changelog

## 0.5.6

### New
- Port visits and landfalls record the other boats there for Chartroom to mark. Turn it off with `Boats at ports and landfalls`, or leave out boats already bought with `Include purchased boats`
- `Navigator fixes` records the combined position from [Virtual Crew](https://github.com/JohnGilb/SailwindVirtualCrew) 0.4.2's sight sessions, and instruments added by other mods
- [Black Box](https://github.com/JohnGilb/SailwindBlackBox) problem reports include Voyage Recorder's settings and recording state

## 0.5.3

### New
- `Navigator fixes` also records your navigator's dead reckoning for Chartroom to draw the track your navigator swears you're on

### Changed
- `Navigator fixes` now needs Virtual Crew 0.4.1 or newer (thank you to Zorkinian on Discord for the [Crew API](https://github.com/JohnGilb/SailwindVirtualCrew))

## 0.5.2

### Changed
- The Chartroom Voyages board opens and updates faster with long recordings

### Fixed
- Fixed a race you're tracking ending when you quit the game. It is now kept in your save and continues when you load it
- Fixed published voyages missing Terra Incognita islands when `Navigator fixes` is on

## 0.5.1

### New
- Recordings note the game clock speed so Chartroom places missions correctly with the [TimeScale](https://github.com/NANDbrew/TimeScale) mod (thank you Dixit on Discord for the report)

## 0.5.0

### Changed
- In-game GitHub sign-in now uses a scoped GitHub App that can only open and view issues on [Chartroom Voyages](https://github.com/Skeptic043/sailwind-chartroom-voyages) instead of requesting broad repository access
- Plain voyage uploads now omit real-world timestamps and loaded mod lists, while race entries shift real-world timestamps to elapsed seconds starting at zero

## 0.4.9

### New
- Added the `Hide Chartroom Voyages boards` setting under `Display` to hide the in-world notice boards at Gold Rock City, Fort Aestrin, and Dragon Cliffs (thanks Vivi001 on Discord for the suggestion)

## 0.4.8

### Fixed
- `Navigator fixes` now work with [Virtual Crew](https://github.com/JohnGilb/SailwindVirtualCrew) 0.3+, including Navigator name and their Claimed Intelligence (thanks StormCleric on Discord for the report)

## 0.4.7

### New
- Added the `Recording message on load` setting, which hides the pop-up message informing you recording has started when you load a save
- Recordings now include Scrambled Seas and Terra Incognita island placement information so [Sailwind Chartroom](https://github.com/Skeptic043/sailwind-chartroom) can place them correctly
- Voyages you publish from the harbor board contain Terra Incognita island placements (when present)

## 0.4.5

### New
- Track range selectors (`From` / `To`) and a live map preview with the travel line on the in-game [Chartroom Voyages](https://skeptic043.github.io/sailwind-chartroom-voyages/) `Publish Current Voyage` and race submission screens
- Automatic race leg detection and local checkpoint validation before submitting a race run from the harbor board
- `Create Simple Race` page on the harbor board with a live map preview, port picker, `Use Track Waypoints` to build a race from recorded port visits or manual Location marks, and automatic world publishing for new Scrambled Seas worlds
- Unified coastline outlines across all harbor board maps, showing only islands you have visited in Scrambled Seas unless `Show Spoilers` is turned on

### Changed
- Manual Location marks, race markers, and notes now remain enabled when `Navigator fixes` is turned on rather than being disabled (thanks StormCleric on Discord for the suggestion)

### Fixed
- Pressing `Escape` in the harbor board menu now closes it directly instead of opening Sailwind's pause menu

## 0.4.0

### Added
- In-game [Chartroom Voyages](https://skeptic043.github.io/sailwind-chartroom-voyages/) notice boards at Gold Rock City, Fort Aestrin, and Dragon Cliffs (and from the `Shift + V` menu) for browsing races, leaderboards, and shared worlds, tracking race checkpoints as you sail, and publishing routes, worlds, and race runs
- `Show Spoilers` toggle on course and world detail screens (off by default) to hide secret islands, secret checkpoints, and heatmap legs to or from secret islands
- Hidden extra recorded track when `Navigator fixes` is enabled so publishing voyages and submitting race runs on Chartroom Voyages still work without spoiling your live chart in [Sailwind Chartroom](https://github.com/Skeptic043/sailwind-chartroom)
- Navigator fixes record rough or exact time of day from the actual sun height and overcast conditions so [Sailwind Chartroom](https://github.com/Skeptic043/sailwind-chartroom) can show rough times (thanks StormCleric on Discord for the suggestion)

## 0.3.6

### Added
- `Navigator fixes` records your [Virtual Crew](https://github.com/JohnGilb/SailwindVirtualCrew) navigator's position readings. The readings show a rough area based on what your navigator found taking their stats into account, and also display the navigator's name and the wind at the time of the reading. Enabling this setting disables standard auto and manual recordings while aboard, and is off by default (thank you StormCleric on Discord for the suggestion)
- With [Climate](https://github.com/bryon82/SailwindClimate) installed, recordings include its year length and wind settings, so Chartroom can draw its seasonal winds
- Wind speed is recorded on the same scale as the [Windicators](https://github.com/NANDbrew/Windicators) anemometer, following its `Knots Conversion` setting

## 0.3.1

### Fixed
- Sleep readings no longer spam while waiting in bed in [coop](https://github.com/DiamondMiner99/sailwind-coop)
- Leaving bed no longer writes a duplicate wake reading or a wake reading when you never fell asleep

## 0.3.0

### Added
- The `Start recording on load` starts recording automatically when you load a save or start a new game. Off by default
- `Island hints at capitals` records a search area hint toward each island without a port normally in the region when you open the mission board at Gold Rock City, Fort Aestrin or Dragon Cliffs. Off by default. Thank you to hydro on Discord for the suggestion
- `Secret island hints` shows secret islands as search area hints. Off by default

### Fixed
- Fire Fish Lagoon islands now count as a landfall when you come within about 60 metres of them, and include their normal surrounding islands. Thank you to @silvan78 for the report

## 0.2.9

### Added
- `Recording area` replaces `Only while aboard` and offers three options: `AshoreOnly`, `AboardOnly`, and `Anywhere`.

## 0.2.8

### Added
- While recording, Voyage Recorder logs landfalls when you step onto dry island ground. With `Island landfalls` enabled, press the Location key (`V` by default) while ashore to record a landfall
- Recordings of the exact variant and orientation of a Terra Incognita landfall. These details let [Sailwind Chartroom 0.9.26](https://github.com/Skeptic043/sailwind-chartroom/releases/latest) place the matching outline

### Changed
- Port arrivals are now recorded when you tie your boat to a dock cleat instead of when you enter the port's area

### Fixed
- Scrambled Seas islands that are placed close together now use the correct name if both are automatically registered at the same time. Previously, both would incorrectly have the same name

## 0.2.2

### Added
- Press `Shift + V` to mark a race start, checkpoint or finish, write a note about where you are, or undo your last mark
- Every port visit is now recorded, including returns to ports already visited, along with the rough time you leave
- Recordings now include real time, the world you are sailing in (vanilla or your Scrambled Seas world), and the loaded mods for comparing and sharing voyages in Sailwind Chartroom

## 0.1.9

### Added
- Recordings note which game they belong to, so Sailwind Chartroom keeps a new game in the same save slot apart from the old one

## 0.1.8

### Initial Release
- Press `J` to record your voyage for Sailwind Chartroom to follow live. Records once every 60 seconds of game time by default, adjustable in the config
- Press `V` to record your location once
- Keybinds are adjustable in the config
- An optional flashing red dot shows you're recording, in the corner and size of your choice
- Trackable items (toggleable in the config) include: current boat, the boat's course and speed, wind direction and strength, hull damage, ports you visit for Chartroom to mark automatically, and missions for Chartroom to draw `Search area` markers automatically
- Recordings are saved in `%USERPROFILE%\AppData\LocalLow\Raw Lion Workshop\Sailwind\Voyage Recorder` on Windows, or in the same folder inside your CrossOver, Whisky or other compatibility layer's bottle on Mac. Sailwind Chartroom detects them automatically for live tracking
