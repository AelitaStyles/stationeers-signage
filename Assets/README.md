# Assets

- `Assets/Icons/*.png`: 256x256 white-on-transparent sign icons and ISO arrows embedded in `Signage.dll`. Non-arrow PNGs are auto-discovered by `IconRegistry`.
- `Assets/Images/Builtins/`: Built-in pictures (`.png`, `.jpg`, `.jpeg`) embedded in `Signage.dll` and registered in `BuiltinPictureRegistry`.
- `Assets/Images/Templates/`: Layered SVG artwork templates (`template_1x1.svg`, `template_1x2.svg`, `template_2x1.svg`) with cutout guides and safe areas.
- `Assets/Build/`: Runtime assets built by `./build.sh --assets` (`.glb.gz`/`.glb`, `.dds.gz`/`.dds`/`.png`) for Flag Sign, Backlit Sign, and Tape Roll meshes and textures, embedded in `Signage.dll` as `Signage.Assets.<RelativePath>` and loaded via `EmbeddedAssetPack`.
- `Assets/Source/`: Blender source files and casing palette (`colours.png`), gitignored.
