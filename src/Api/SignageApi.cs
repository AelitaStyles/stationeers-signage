// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Signage.Compat;
using Signage.Icons;
using Signage.Pictures;
using UnityEngine;

namespace Signage.Api;

/// <summary>
/// Stable public extension facade for third-party mods integrating with Signage.
/// All method signatures use standard BCL and Unity types so external mods can either reference
/// <c>Signage.dll</c> directly or invoke these methods via reflection with no hard dependency.
/// </summary>
public static class SignageApi {
	/// <summary>Monotonically increasing API version for reflection callers checking capability level.</summary>
	public const int ApiVersion = 1;

	/// <summary>
	/// Registers a custom monochrome icon from PNG bytes under a namespaced key (e.g. <c>"mymod:reactor"</c>).
	/// Keys using the reserved <c>"signage:"</c> prefix are rejected. Safe to call on headless servers.
	/// </summary>
	public static bool RegisterIcon(string key, byte[] pngBytes, string displayLabel, string searchText = null) =>
		IconRegistry.RegisterCustomIcon(key, pngBytes, displayLabel, searchText);

	/// <summary>
	/// Registers a custom monochrome icon from an existing <see cref="Texture2D"/> under a namespaced key.
	/// </summary>
	public static bool RegisterIcon(string key, Texture2D texture, string displayLabel, string searchText = null) =>
		IconRegistry.RegisterCustomIcon(key, texture, displayLabel, searchText);

	/// <summary>Returns <c>true</c> if an icon with <paramref name="key"/> is currently registered.</summary>
	public static bool HasIcon(string key) => IconRegistry.HasIcon(key);

	/// <summary>Returns all currently registered icon keys (built-in and custom).</summary>
	public static IReadOnlyList<string> GetAllIconKeys() => IconRegistry.GetAllIconKeys();

	/// <summary>
	/// Registers a keyed artwork image (PNG or JPEG bytes) under a namespaced key (e.g. <c>"mymod:poster"</c>)
	/// for Picture Frames, Picture Decals, and Picture Signs. Keyed artwork is unaffected by mod load order.
	/// </summary>
	public static bool RegisterArtwork(string key, byte[] imageBytes) =>
		BuiltinPictureRegistry.RegisterModArtwork(key, imageBytes);

	/// <summary>Returns <c>true</c> if a mod artwork entry with <paramref name="key"/> is registered.</summary>
	public static bool HasArtwork(string key) => BuiltinPictureRegistry.HasModArtwork(key);

	/// <summary>
	/// Opts a custom <c>Structure</c> type into Signage's strip-label rendering, picker UI, embedded
	/// <c>world.xml</c> save persistence, and multiplayer join synchronisation.
	/// </summary>
	public static bool RegisterLabelStructure(
		Type structureType,
		Func<Component, MeshRenderer> getRenderer,
		Func<Component, int> getMaterialIndex,
		Func<Component, float> getAspect = null
	) => LabelSurfaceRegistry.Register(structureType, getRenderer, getMaterialIndex, getAspect);
}
