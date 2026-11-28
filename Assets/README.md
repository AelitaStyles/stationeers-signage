# Assets

- `Assets/Icons/*.png` — 256×256 pure-white-on-transparent monochrome sign icons and ISO directional arrows embedded into `Signage.dll`.
- `Assets/signage.assets` — Compiled Unity AssetBundle containing custom Flag Sign, Backlit Sign, and Tape Roll 3D models. Embedded into `Signage.dll` at build time and deployed alongside the mod by `deploy.sh`.
- `Assets/Source/` — Blender source files and casing palette texture (`colours.png`) excluded from source control via `.gitignore`.
