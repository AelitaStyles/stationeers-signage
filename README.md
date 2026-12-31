# Signage

Stationeers mod adding expanded signs and labels, Console circuitboards, floor/wall tape, phosphor spray paint, picture frames, and wall decals.

## Features

### Signs & Labels
- **Kit (Sign)** (Autolathe) and **Kit (Backlit Sign)** (Electronics Printer): Icon, Navigation, Picture, and double-sided Flag signs, plus Station Signs when [Mon-o-Rail](https://steamcommunity.com/sharedfiles/filedetails/?id=3700849245) is installed, and resizable frameless **Text** (`1x1`/`1x2`/`1x3`), **Icon**, and **Navigation** (icon + text + optional arrow, `1x1`/`1x2`/`1x3`) wall decals in **Kit (Sign)**. Edit with a Labeller. Flag sign front, back, and frame paint independently (aim at the bracket or hold Sprayer MkII's modifier key for the frame).
- Backlit signs draw 5 W with a built-in backup battery.
- **Pipe Labels**, [Cable Labels](https://steamcommunity.com/sharedfiles/filedetails/?id=3842098701), and [Modular Consoles Reloaded](https://steamcommunity.com/sharedfiles/filedetails/?id=3755414853) labels: icons, arrows, tape borders, phosphor glow, and paint.
- **Door Labels & Hazard Tape**: independent front and back text and icons via Labeller. Apply Hazard Tape to doors and hatches for a per-side hazard effect (remove with a Crowbar or the same tape).
- **Tape Borders**: apply Hazard Tape (striped) or Marking Tape (solid) to border any sign or label in its foreground colour. Remove with a Crowbar or the same tape.

### Console Circuitboards (Electronics Printer)
Supports vanilla Consoles, [Large Consoles](https://steamcommunity.com/sharedfiles/filedetails/?id=3408132778), More Large Consoles (1x2 and 2x1), and [Modular Consoles Reloaded](https://steamcommunity.com/sharedfiles/filedetails/?id=3755414853).
- **Sign (Tier 1)**: Pulse, Icon, Text, Banner, and Navigation modes, custom colours, optional animated hazard border, IC10 (`Mode`, `Setting`, `Color`).
- **Picture (Tier 1)**: up to 16 slides from built-in, local, or URL artwork; Crossfade or Cut transitions; Auto/Hold/Shuffle playback; IC10 (`Mode`, `Setting`).
- **Infopoint (Tier 1)**: multi-page Markdown kiosk (split layout on 1x2 consoles), triggered by touch or linked Occupancy Sensor, with IC10 control.
- **Local Map (Tier 2)**: room floor plan for the console's level with door markers, room labels and colours, rotation, and a "You Are Here" pin.
- **Transit Map (Tier 2)** *(requires [Mon-o-Rail](https://steamcommunity.com/sharedfiles/filedetails/?id=3700849245))*: schematic network map (or single-line diagram when one line is selected) with station merging, "You Are Here" marker, line colours, and live trains.
- **Train Timetable (Tier 2)** *(requires [Mon-o-Rail](https://steamcommunity.com/sharedfiles/filedetails/?id=3700849245))*: LED arrival board with line dots, boarding alerts, and live ETAs.

### Tape & Glow Paint
- **Marking, Hazard, and Chevron Tape** (Tool Manufactory): floor/wall straights, corners, junctions, arrows, and ends. Paint a roll to colour strips placed from it.
- **Phosphor Spray Paint** (Tool Manufactory): 6 glow colours (green, aqua, blue, amber, red, white) for signs, labels, and tape. Charges from light and fades in the dark.

### Picture Frames & Decals
- **Kit (Picture Frame)** (Autolathe): picture frames and resizable frameless wall decals with PNG alpha.
- Sources: built-in art (including Mon-o-Rail ads), `My Games/Stationeers/CustomPictures/`, or image URLs. Custom images sync in multiplayer.
- Server upload policy (`Disabled`, `Whitelist`, `Blacklist`) and access lists are managed via config or the `signage` console command.

## Building

Clone [stationeers-uikit](https://github.com/AelitaStyles/stationeers-uikit), `stationeers-prefabkit`, and `stationeers-modkit` alongside this repository (or override via `-p:StationeersUiKitDir=...`, `-p:StationeersPrefabKitDir=...`, `-p:StationeersModKitDir=...`).

```bash
./build.sh
```

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). AI tools are used for C# coding assistance only; design, review, and in-game testing are human-led. No AI-generated art, models, or audio.

## Credits & Icon Licences

- Started from aproposmath's Stationeers example mod template.
- ISO 7010 / 7001 / 3864 pictograms, arrows, and heraldic charges (watchtower, anchor cross): adapted from Public Domain / CC0 Wikimedia Commons SVGs.
- Facility, utility, and geometric faction emblem icons: adapted from [Pictogrammers Material Design Icons](https://pictogrammers.com/library/mdi/) (Apache License 2.0).
- Faction crest icons: adapted from [Game-Icons.net](https://game-icons.net): icons by Lorc and Delapouite (CC BY 3.0), and Holosphere by Lord Berandas (CC0 1.0).
- Vehicles, blast door, monorail, and chemical/alloy icons: original artwork (MIT License).
