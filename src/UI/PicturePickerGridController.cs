// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using Signage.Core;
using Signage.Pictures;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.UI;

/// <summary>
/// Coordinates the Builtin and Local Files thumbnail grids inside <see cref="PicturePickerUI"/>.
/// </summary>
internal sealed class PicturePickerGridController {
	private readonly PictureBuiltinGrid _builtin;
	private readonly PictureLocalGrid _local;
	private int _thumbnailLoadGeneration;

	public int SelectedBuiltinIndex {
		get => _builtin.SelectedBuiltinIndex;
		set => _builtin.SelectedBuiltinIndex = value;
	}

	public string SelectedModArtworkKey {
		get => _builtin.SelectedModArtworkKey;
		set => _builtin.SelectedModArtworkKey = value;
	}

	public FileInfo SelectedLocalFile => _local.SelectedLocalFile;

	public PicturePickerGridController(Func<IPicturePickerTarget> getTarget, Action onSelectionChanged) {
		Func<int, bool> isStale = gen => gen != _thumbnailLoadGeneration || getTarget() == null;
		_builtin = new PictureBuiltinGrid(getTarget, onSelectionChanged, () => ++_thumbnailLoadGeneration, isStale);
		_local = new PictureLocalGrid(getTarget, onSelectionChanged, () => ++_thumbnailLoadGeneration, isStale);
	}

	/// <summary>Builds the Builtin and mod artwork thumbnail grid pane.</summary>
	public void BuildBuiltinPane(Transform panel) => _builtin.Build(panel);

	/// <summary>Builds the Local Files thumbnail grid pane.</summary>
	public void BuildCustomPane(Transform panel) => _local.Build(panel);

	/// <summary>Toggles visibility of the Builtin and Local Files panes.</summary>
	public void SetPaneVisibility(bool showBuiltin, bool showCustom) {
		_builtin.SetVisible(showBuiltin);
		_local.SetVisible(showCustom);
	}

	/// <summary>Resets grid selections from <paramref name="target"/> when opening the picker.</summary>
	public void ResetForTarget(IPicturePickerTarget target) {
		_builtin.ResetForTarget(target);
		_local.ClearSelection();
	}

	/// <summary>Cancels in-flight thumbnail streaming, clears grid tiles, and releases cached thumbnails.</summary>
	public void Clear() {
		_thumbnailLoadGeneration++;
		_builtin.Clear();
		_local.Clear();
		PicturePickerThumbnails.ReleaseAll();
	}

	/// <summary>Populates the Builtin and mod artwork thumbnail grid for the active target.</summary>
	public void PopulateBuiltinGrid() => _builtin.Populate();

	/// <summary>Updates tile selection borders in the Builtin artwork grid.</summary>
	public void SyncBuiltinTileHighlights() => _builtin.SyncHighlights();

	/// <summary>Scans the CustomPictures folder and streams thumbnails into the Local Files grid.</summary>
	public void PopulateLocalGrid() => _local.Populate();
}

/// <summary>Manages the Builtin and mod artwork thumbnail grid pane.</summary>
internal sealed class PictureBuiltinGrid {
	private readonly Func<IPicturePickerTarget> _getTarget;
	private readonly Action _onSelectionChanged;
	private readonly Func<int> _nextGen;
	private readonly Func<int, bool> _isStale;

	private GameObject _pane;
	private RectTransform _content;
	private readonly List<string> _modArtworkKeys = new();
	private readonly List<Button> _tiles = new();

	public int SelectedBuiltinIndex { get; set; } = -1;
	public string SelectedModArtworkKey { get; set; } = string.Empty;

	public PictureBuiltinGrid(Func<IPicturePickerTarget> getTarget, Action onSelectionChanged, Func<int> nextGen, Func<int, bool> isStale) {
		_getTarget = getTarget;
		_onSelectionChanged = onSelectionChanged;
		_nextGen = nextGen;
		_isStale = isStale;
	}

	/// <summary>Builds the scrollable grid pane inside <paramref name="panel"/>.</summary>
	public void Build(Transform panel) {
		_pane = ModalBuilder.CreateFlexPane(panel, "BuiltinPane");
		var (_, content, _) = ScrollAreaBuilder.Create(
			_pane.transform, 360f, useGrid: true,
			cellSize: new Vector2(PicturePickerThumbnails.TileWidth, PicturePickerThumbnails.TileHeight),
			columns: 3, flexibleHeight: true
		);
		_content = content;
	}

	/// <summary>Shows or hides the Builtin artwork pane.</summary>
	public void SetVisible(bool visible) {
		if (_pane != null) _pane.SetActive(visible);
	}

	/// <summary>Initialises selected builtin index and mod artwork key from <paramref name="target"/>.</summary>
	public void ResetForTarget(IPicturePickerTarget target) {
		SelectedBuiltinIndex = target.GetCurrentBuiltinIndex();
		SelectedModArtworkKey = target.GetCurrentModArtworkKey() ?? string.Empty;
	}

	/// <summary>Clears tile widgets and resets builtin selection state.</summary>
	public void Clear() {
		SelectedBuiltinIndex = -1;
		SelectedModArtworkKey = string.Empty;
		if (_content != null) UiPrimitives.ClearChildren(_content);
		_tiles.Clear();
		_modArtworkKeys.Clear();
	}

	/// <summary>Builds vanilla and mod artwork tiles and streams uncached thumbnails across frames.</summary>
	public void Populate() {
		int gen = _nextGen();
		UiPrimitives.ClearChildren(_content);
		_tiles.Clear();
		_modArtworkKeys.Clear();

		IPicturePickerTarget target = _getTarget();
		IReadOnlyList<byte[]> pictures = target?.GetBuiltinPictures();
		int count = pictures != null ? pictures.Count : 0;
		string groupKey = target?.BuiltinGroupKey ?? "Default";
		IReadOnlyList<string> modKeys = BuiltinPictureRegistry.GetAllModArtworkKeys();
		var pending = new List<(int idx, string modKey, string key, RawImage img)>(count + modKeys.Count);

		AddVanillaTiles(count, groupKey, pending);
		AddModArtworkTiles(modKeys, pending);

		if (pending.Count > 0) StreamThumbnailsAsync(gen, pending).Forget();
	}

	/// <summary>Updates tile selection highlights to match the current builtin or mod artwork choice.</summary>
	public void SyncHighlights() {
		int vanillaCount = _tiles.Count - _modArtworkKeys.Count;
		for (int i = 0; i < _tiles.Count; i++) {
			bool selected = i < vanillaCount
				? (i == SelectedBuiltinIndex && string.IsNullOrEmpty(SelectedModArtworkKey))
				: string.Equals(SelectedModArtworkKey, _modArtworkKeys[i - vanillaCount], StringComparison.Ordinal);
			TileBuilder.SetSelected(_tiles[i], selected);
		}
	}

	private void AddVanillaTiles(int count, string groupKey, List<(int idx, string modKey, string key, RawImage img)> pending) {
		for (int i = 0; i < count; i++) {
			int idx = i;
			string cacheKey = $"builtin_{groupKey}_{idx}";
			Texture2D initial = PicturePickerThumbnails.GetCachedOrPlaceholder(cacheKey);

			var (tile, raw) = TileBuilder.CreatePicture(_content, initial, PicturePickerThumbnails.TileAspect, () => {
				SelectedBuiltinIndex = idx;
				SelectedModArtworkKey = string.Empty;
				SyncHighlights();
				_onSelectionChanged();
			});
			_tiles.Add(tile);
			TileBuilder.SetSelected(tile, SelectedBuiltinIndex == idx && string.IsNullOrEmpty(SelectedModArtworkKey));
			if (initial == PictureCache.GetPlaceholderTexture()) pending.Add((idx, null, cacheKey, raw));
		}
	}

	private void AddModArtworkTiles(IReadOnlyList<string> modKeys, List<(int idx, string modKey, string key, RawImage img)> pending) {
		for (int m = 0; m < modKeys.Count; m++) {
			string modKey = modKeys[m];
			_modArtworkKeys.Add(modKey);
			string cacheKey = $"modart_{modKey}";
			Texture2D initial = PicturePickerThumbnails.GetCachedOrPlaceholder(cacheKey);

			var (tile, raw) = TileBuilder.CreatePicture(_content, initial, PicturePickerThumbnails.TileAspect, () => {
				SelectedBuiltinIndex = -1;
				SelectedModArtworkKey = modKey;
				SyncHighlights();
				_onSelectionChanged();
			});
			_tiles.Add(tile);
			TileBuilder.SetSelected(tile, string.Equals(SelectedModArtworkKey, modKey, StringComparison.Ordinal));
			if (initial == PictureCache.GetPlaceholderTexture()) pending.Add((-1, modKey, cacheKey, raw));
		}
	}

	private async UniTaskVoid StreamThumbnailsAsync(int gen, List<(int idx, string modKey, string key, RawImage img)> pending) {
		foreach (var item in pending) {
			if (_isStale(gen)) return;
			byte[] bytes = ResolveBytes(item.idx, item.modKey);
			if (bytes.Length == 0) continue;

			PicturePickerThumbnails.ApplyToTile(item.img, PicturePickerThumbnails.GetOrDecode(item.key, bytes));
			await UniTask.Yield();
		}
	}

	private byte[] ResolveBytes(int idx, string modKey) {
		if (!string.IsNullOrEmpty(modKey)) {
			return BuiltinPictureRegistry.TryGetModArtworkBytes(modKey, out byte[] modBytes) ? modBytes : Array.Empty<byte>();
		}
		IReadOnlyList<byte[]> pictures = _getTarget()?.GetBuiltinPictures();
		if (pictures == null || idx < 0 || idx >= pictures.Count) return Array.Empty<byte>();
		return pictures[idx] ?? Array.Empty<byte>();
	}
}

/// <summary>Manages the Local Files thumbnail grid pane.</summary>
internal sealed class PictureLocalGrid {
	private readonly Func<IPicturePickerTarget> _getTarget;
	private readonly Action _onSelectionChanged;
	private readonly Func<int> _nextGen;
	private readonly Func<int, bool> _isStale;

	private GameObject _pane;
	private TextMeshProUGUI _folderHeader;
	private RectTransform _content;
	private TextMeshProUGUI _emptyOverlay;
	private readonly List<(FileInfo file, Button tile)> _tiles = new();

	public FileInfo SelectedLocalFile { get; private set; }

	public PictureLocalGrid(Func<IPicturePickerTarget> getTarget, Action onSelectionChanged, Func<int> nextGen, Func<int, bool> isStale) {
		_getTarget = getTarget;
		_onSelectionChanged = onSelectionChanged;
		_nextGen = nextGen;
		_isStale = isStale;
	}

	/// <summary>Builds the Local Files header, refresh button, and scrollable thumbnail grid.</summary>
	public void Build(Transform panel) =>
		PictureLocalThumbnailStreamer.BuildPane(panel, Populate, out _pane, out _folderHeader, out _content, out _emptyOverlay);

	/// <summary>Shows or hides the Local Files pane.</summary>
	public void SetVisible(bool visible) {
		if (_pane != null) _pane.SetActive(visible);
	}

	/// <summary>Clears the currently selected local image file.</summary>
	public void ClearSelection() => SelectedLocalFile = null;

	/// <summary>Clears all local file tiles and resets selection state.</summary>
	public void Clear() {
		SelectedLocalFile = null;
		if (_content != null) UiPrimitives.ClearChildren(_content);
		_tiles.Clear();
	}

	/// <summary>Lists local artwork files and streams their thumbnails asynchronously onto grid tiles.</summary>
	public void Populate() {
		int gen = _nextGen();
		UiPrimitives.ClearChildren(_content);
		_tiles.Clear();

		_folderHeader.text = SignageConfig.CustomPicturesFolder.Value;
		IPicturePickerTarget target = _getTarget();
		List<FileInfo> files = PictureCache.ListUserArtworkFiles(includeGifs: target != null && target.AllowAnimatedImages);
		_emptyOverlay.gameObject.SetActive(files.Count == 0);
		if (files.Count == 0) {
			SelectedLocalFile = null;
			_onSelectionChanged();
			return;
		}

		var pending = new List<(FileInfo file, string key, RawImage img)>(files.Count);
		foreach (FileInfo file in files) AddFileTile(file, pending);
		if (pending.Count > 0) PictureLocalThumbnailStreamer.StreamAsync(gen, pending, _isStale).Forget();
		_onSelectionChanged();
	}

	private void AddFileTile(FileInfo file, List<(FileInfo file, string key, RawImage img)> pending) {
		FileInfo captured = file;
		string cacheKey = $"file_{captured.FullName}_{captured.LastWriteTimeUtc.Ticks}";
		Texture2D initial = PicturePickerThumbnails.GetCachedOrPlaceholder(cacheKey);

		var (tile, raw) = TileBuilder.CreatePicture(_content, initial, PicturePickerThumbnails.TileAspect, () => {
			SelectedLocalFile = captured;
			SyncHighlights();
			_onSelectionChanged();
		});
		PicturePickerThumbnails.AttachFormatBadgeIfNeeded(tile.transform, captured.Extension);
		_tiles.Add((captured, tile));
		bool selected = SelectedLocalFile != null && string.Equals(SelectedLocalFile.FullName, captured.FullName, StringComparison.OrdinalIgnoreCase);
		TileBuilder.SetSelected(tile, selected);
		if (initial == PictureCache.GetPlaceholderTexture()) pending.Add((captured, cacheKey, raw));
	}

	private void SyncHighlights() {
		for (int i = 0; i < _tiles.Count; i++) {
			bool selected = SelectedLocalFile != null
				&& string.Equals(_tiles[i].file.FullName, SelectedLocalFile.FullName, StringComparison.OrdinalIgnoreCase);
			TileBuilder.SetSelected(_tiles[i].tile, selected);
		}
	}
}

/// <summary>Streams local custom picture thumbnails off the thread pool onto picker tiles.</summary>
internal static class PictureLocalThumbnailStreamer {
	/// <summary>Constructs the Local Files pane layout with folder header, refresh button, and grid scroll view.</summary>
	internal static void BuildPane(
		Transform panel,
		Action onRefresh,
		out GameObject pane,
		out TextMeshProUGUI folderHeader,
		out RectTransform content,
		out TextMeshProUGUI emptyOverlay
	) {
		pane = ModalBuilder.CreateFlexPane(panel, "CustomPane");
		GameObject headerRow = ModalBuilder.CreateRow(pane.transform, "LocalHeader", 26f, 8f);
		folderHeader = ModalBuilder.CreateSectionHeader(headerRow.transform, "CustomPictures");
		folderHeader.overflowMode = TextOverflowModes.Ellipsis;
		folderHeader.enableWordWrapping = false;
		folderHeader.gameObject.GetComponent<LayoutElement>().flexibleWidth = 1f;
		ButtonBuilder.Create(headerRow.transform, "Refresh", onRefresh, height: 24f, width: 88f);

		var (_, scrollContent, viewport) = ScrollAreaBuilder.Create(
			pane.transform, 326f, useGrid: true,
			cellSize: new Vector2(PicturePickerThumbnails.TileWidth, PicturePickerThumbnails.TileHeight),
			columns: 3, flexibleHeight: true
		);
		content = scrollContent;
		emptyOverlay = ModalBuilder.CreateOverlayLabel(viewport, "No images found.", paddingX: 24f, paddingY: 16f);
		emptyOverlay.gameObject.SetActive(false);
	}

	/// <summary>Reads and decodes pending local artwork thumbnails off the thread pool and binds them on the main thread.</summary>
	internal static async UniTaskVoid StreamAsync(int gen, List<(FileInfo file, string key, RawImage img)> pending, Func<int, bool> isStale) {
		foreach (var item in pending) {
			if (isStale(gen)) return;
			var payload = await UniTask.RunOnThreadPool(() => PicturePickerThumbnails.ReadLocalOnThreadPool(item.file));
			await UniTask.SwitchToMainThread();
			if (isStale(gen)) return;
			ApplyPayload(item.key, item.img, payload);
			await UniTask.Yield();
		}
	}

	private static void ApplyPayload(string key, RawImage img, PicturePickerThumbnails.LocalThumbnailPayload payload) {
		if (payload.RawRgba != null && payload.Width > 0 && payload.Height > 0) {
			PicturePickerThumbnails.ApplyToTile(img, PicturePickerThumbnails.GetOrCreateRaw(key, payload.Width, payload.Height, payload.RawRgba));
		} else if (payload.EncodedBytes != null) {
			PicturePickerThumbnails.ApplyToTile(img, PicturePickerThumbnails.GetOrDecode(key, payload.EncodedBytes));
		}
	}
}
