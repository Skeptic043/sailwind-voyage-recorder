# Changelog

## 0.3.6

### Added
- `Navigator fixes` records your [Virtual Crew](https://github.com/JohnGilb/SailwindVirtualCrew) navigator's position readings. The readings show a rough area based on what your navigator found taking their stats into account, and also display the navigator's name and the wind at the time of the reading. Enabling this setting disables standard auto and manual recordings while aboard, and is off by default (Thank you StormCleric on Discord for the suggestion)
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
