# Signage

A Stationeers mod that expands signs and labels, and adds Console circuitboards, floor/wall tape, glow-in-the-dark spray paint, picture frames, and wall decals.

## Features

### Signs & Labels
- **Kit (Sign)** (Autolathe) and **Kit (Backlit Sign)** (Electronics Printer): adds Icon, Navigation, Picture, and double-sided Flag signs, plus Station Signs when [Mon-o-Rail](https://steamcommunity.com/sharedfiles/filedetails/?id=3700849245) is installed.
- Backlit signs draw 5 W and include a small backup battery.
- **Pipe Labels**, [Cable Labels](https://steamcommunity.com/sharedfiles/filedetails/?id=3842098701), and [Modular Consoles Reloaded](https://steamcommunity.com/sharedfiles/filedetails/?id=3755414853) labels support icons, directional arrows, tape borders, phosphor glow, and painting.
- **Tape Borders**: apply Hazard Tape (striped) or Marking Tape (solid) to any sign or label to border it in its foreground colour. Remove with a Crowbar or the same tape.
- Use a **Labeller** to edit signs and labels.

### Console Circuitboards (Electronics Printer)
Works on vanilla Consoles, [Large Consoles](https://steamcommunity.com/sharedfiles/filedetails/?id=3408132778), and [Modular Consoles Reloaded](https://steamcommunity.com/sharedfiles/filedetails/?id=3755414853).
- **Sign (Tier 1)**: icon and text display with custom colours, optional animated hazard border, and IC10 control (`Mode`, `Setting`, `Color`).
- **Infopoint (Tier 1)**: multi-page Markdown kiosk that opens when tapped or triggered by a linked Occupancy Sensor, with IC10 control.
- **Local Map (Tier 2)**: blueprint floor plan of connected rooms on the console's level, with door markers, room naming and colours, rotation, and a "You Are Here" pin.
- **Transit Map (Tier 2)** *(optional, requires [Mon-o-Rail](https://steamcommunity.com/sharedfiles/filedetails/?id=3700849245))*: schematic network map with station merging, line colours, and live train markers.
- **Train Timetable (Tier 2)** *(optional, requires [Mon-o-Rail](https://steamcommunity.com/sharedfiles/filedetails/?id=3700849245))*: amber LED arrival board with line dots, boarding alerts, and live ETAs.

### Tape & Glow Paint
- **Marking, Hazard, and Chevron Tape** (Tool Manufactory): floor and wall tape in straights, corners, junctions, arrows, and ends. Paint a roll to colour strips placed from it.
- **Phosphor Spray Paint** (Tool Manufactory): 6 glow-in-the-dark colours (green, aqua, blue, amber, red, white) for signs, labels, and tape. Charges from light and fades in the dark.

### Picture Frames & Decals
- **Kit (Picture Frame)** (Autolathe): picture frames and resizable frameless wall decals with PNG transparency.
- Supports built-in art (including Mon-o-Rail ads when installed), local files in `My Games/Stationeers/CustomPictures/`, or image URLs. Custom images sync in multiplayer.

## Building

Requires [stationeers-uikit](https://github.com/AelitaStyles/stationeers-uikit) cloned alongside this repository (or passed via `-p:StationeersUiKitDir=...`).

```bash
./deploy.sh
```

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). AI tools are used for C# coding assistance only; design, review, and in-game testing are human-led. No AI-generated art, models, or audio.

## Credits & Icon Licences

- Started from aproposmath's Stationeers example mod template.
- ISO 7010 / 7001 / 3864 pictograms and arrows: adapted from Public Domain / CC0 Wikimedia Commons SVGs.
- Facility and utility icons: adapted from [Pictogrammers Material Design Icons](https://pictogrammers.com/library/mdi/) (Apache License 2.0).
- Vehicles, blast door, monorail, and chemical/alloy icons: original artwork (MIT License).
