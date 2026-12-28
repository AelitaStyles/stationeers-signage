# Signage Agent Notes

## Build & Deploy
- Imports ../stationeers-uikit/StationeersUiKit.props; reusable UI belongs in ../stationeers-uikit, Signage-specific code in src/.
- Build: dotnet build Signage.csproj -c Release --no-restore (VersionGenerator stamps VersionInfo.g.cs from git describe --tags --dirty --always).
- Deploy: build.sh replaces Signage.dll via .tmp + mv -f (avoids Mono mmap corruption). Assets/Build/ (.glb.gz/.glb, .dds.gz/.dds/.png, .wav) embeds as Signage.Assets.<RelativePath> and loads via EmbeddedAssetPack; delete loose Assets/.

## Optional Mod Compat
- Zero third-party compile-time refs or BepInDependency; keep all reflection in src/Compat/ via AccessTools.TypeByName.
- `EmbeddedLabelPersistence` persists label state inside each label's `ThingSaveData.States` as a hidden `Signage.Label.v1:<base64 SignSaveData XML>` entry (shared by `ModularConsoleCompat` and `LabelSurfaceRegistry`). The old `signage_modular_labels.xml` sidecar is a legacy fallback: read on load, deleted after the first save embeds its data.
- `ModularConsoleCompat`, `CableLabelsCompat`: use `AccessTools.DeclaredMethod` for mod-unique methods; guard inherited `Thing`/`Structure`/`Device` hooks with `IsModularLabel` / `IsCableLabel` so unrelated Things and MP join streams are untouched.
- `LabelSurfaceRegistry.InstallPendingPatches` installs Harmony patches for any third-party `SignageApi.RegisterLabelStructure` calls made before `SignagePlugin.Awake()`.

## Circuitboards & Thread Safety
- All 6 boards (`Sign`, `Picture`, `Infopoint`, `LocalMap`, `TransitMap`, `TrainTimetable`) clone `CircuitboardGasDisplay` (`GasDisplay : Circuitboard`). `CircuitboardPatches` suppresses `GasDisplay` update/link/error methods and blocks `Circuitboard.IsEnslaveable`.
- `GasDisplay.OnThreadUpdate`, IC10 hooks (`Console.CanLogicRead`/`GetLogicValue`, `Device.CanLogicWrite`/`SetLogicValue`), and `OccupancySensor.SetMotherboards` can run off-main-thread. Never call `GetComponent` there; use `CircuitboardBase.TryGetForMotherboard` (`ConcurrentDictionary` populated in `OnCircuitboardAwake` before `IsBatchMode` return, removed in `OnDestroy`) and `CircuitboardBase.ClampLogicToInt` for `double` conversions.
- IC10/sensor callbacks set `volatile` fields/flags only; defer UI, `Time.unscaledTime`, and `BroadcastConfig()` to `Update()` before `IsScreenVisibleToPlayer()` so dedicated servers sync.
- `PictureStreamManager` owns the single `PictureCache.OnBlobAvailable` subscription and streams custom blobs within 30 m for `PictureFrameController`, `SignController`, and `PictureCircuitboard`.

## Mon-O-Rail
- TrainRouteManager.Routes builds after DeserializeSave; TransitMapCircuitboard and TrainTimetableCircuitboard hydrate lazily on first visible poll and in OnModeChanged.
- TrainDock stays static; read consist position from TrainDock.TrainWorldPosition (fallback transform.position if zero).
- Match timetable arrivals via TrainDock.IsTargetingJunction, IsParkedAtJunction, IsIdle, and Device.GetLogicValue((LogicType)224) for ETA. Guard cached junctions with MonorailTopologyReader.IsJunctionAlive (Unity lifetime + Thing.BeingDestroyed).

## Local Map
- Use Grid3 integer lattice via new WorldGrid(pos).Value (1 BigGrid = 20 units, half = 10); never float / 2f rounding.
- Check doors on wall faces (cx + dx*10, cy and cy +/- 10) and grid centres (cx, cy and cy +/- 10, ThingTransform.forward aligned with edge).

## Rendering, Input & Persistence
- PixelDrawing.Fill preserves alpha; BlendPixel uses Porter-Duff; EraseDisc punches transparent holes. Map textures clear to Color.clear so ScreenTheme.LcdBlack shows without sRGB/Linear seams.
- ToolInteractionPatches.LabellerRenamePrefix checks HasAuthority and GameManager.IsBatchMode; all non-picture signs and fixed-aspect decals (`Sign 1x1`/`1x2`, `Flag Sign 1x1`/`1x2`, `Decal 1x1`/`1x2`/`1x3`, `Station Sign`, strip labels) open `SignPickerUI` (Markdown-lite, optional icon/arrow/badge), persist raw Markdown in `SignSaveData.FrontText` / `SignConfigMessage` (512 chars), and write a 32-char stripped summary (`SignMarkdown.StripToPlainName`) to `CustomName`. `SignSaveMigrationPatches` (`XmlSaveLoad.Load` Prefix) silently upgrades retired `StructureSign*Icon*`, `StructureTextDecal`, `StructureIconDecal`, and `StructureIconArrowDecal` prefabs on save load.
- Composite Door labels (`DoorLabelTmpOverlay`, `DoorLabelFormatter`, `DoorSideLabels`, `DoorLabelUI`) rasterise per-side Markdown offscreen with a dynamic `conthrax-sb` `TMP_FontAsset` onto lit `Standard` Fade quads parented to `DoorLabel1`/`DoorLabel2`; front and back text persist in v2 length-prefixed `DoorLabelState` (v1 backwards-compatible, `SignageJoinStateSerializer.WireVersion = 5`) while `Door.CustomName` stores a 32-char stripped summary.
- Keep v1.0.0 save/palette compat (SignSaveData, TransitPalette.MigrateLegacyIndex). Validate int enum bounds (0..255) before byte cast.
- Flag sign independent front/back/frame painting (`SignPaintHandler`) stores `FrameColorIndex` and `Back*` paint channels in `SignSaveData`/`SignConfigMessage` (`-2` = inherit front); bracket aim (SP/host) or `SprayerMkIICompat.IsSinglePaintModifierHeld` targets the frame.
- Door Hazard Tape (`DoorHazardOverlay`, `DoorHazardPatches`, `DoorHazardMessage`) attaches flush leaf-parented quads (`DoorHazardFront`/`DoorHazardBack`) on Composite (`InteriorDoor1`), Cozy Living Windowless (`InteriorDoor2`), Airlock, AirlockWide, BlastDoor, and AirlockGate, persisted via `ThingStatePersistence` (`Signage.DoorHazard:`) and synced in `SignageJoinStateSerializer` (`WireVersion = 2`).
- CircuitboardConfigMessage caps Payload at 128 KB; server uses DeserializeClientPayload and echoes to sender if authoritative state differs. MaxUploadBytes capped at 960 KB (LaunchPadBooster 1 MB buffer).
- Server-authoritative MP messages: `SignConfigMessage` applies client edits via `SignSerialization.ApplyClientMessage` (preserving spray/phosphor/frame/border state, locking each decal prefab's fixed aspect ratio, and allowing unchanged existing custom-blob faces on Flag Picture Signs), `PictureSetMessage` clamps `BuiltinIndex` and forces `DecalScale = 1f` on non-decals, `DoorLabelsMessage` echoes back on sanitisation, and `PictureBlobFetchRpc` enforces a pruned 60/min per-client rate limit with session-checked thread-pool disk reads.
- Shared texture/material helpers live directly in `Stationeers.PrefabKit` (`PrefabTextureHelper`, `PrefabRegistryHelper`, `PrefabMaterialHelper`).
- Fully qualify UnityEngine.UI.Mask (collides with Assets.Scripts.Mask).
