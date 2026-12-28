// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Signage.Signs;
using Stationeers.PrefabKit;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace Signage.Doors;

/// <summary>
/// Rasterises Markdown-lite door labels offscreen using a cached <see cref="TMP_FontAsset"/>
/// built from the door's own <c>conthrax-sb</c> font onto a lit <c>Standard</c> Cutout decal quad
/// parented to each vanilla <see cref="TextMesh"/>.
/// </summary>
internal static class DoorLabelTmpOverlay {
	private const string ChildName = "SignageTmpLabel";

	// Physical label strip dimensions on Composite Door leaves (in metres).
	private const float StripLengthMetres = 1.15f;
	private const float StripWidthMetres = 0.26f;
	private const float SurfaceOffsetMetres = 0.002f;

	// Texture resolution matching the 1.15 : 0.26 (~4.42) aspect ratio (rasterised at 2x supersampling).
	private const int TextureWidth = 1024;
	private const int TextureHeight = 232;

	/// <summary>Renders <paramref name="rawText"/> onto a lit decal quad and clears the legacy <see cref="TextMesh"/>.</summary>
	public static void Show(TextMesh legacyLabel, string rawText) {
		if (GameManager.IsBatchMode || legacyLabel == null) {
			return;
		}

		if (string.IsNullOrWhiteSpace(rawText)) {
			legacyLabel.text = string.Empty;
			Hide(legacyLabel);
			return;
		}

		DoorTextQuad quad = GetOrCreate(legacyLabel);
		if (quad == null) {
			return;
		}

		if (!TryRenderToQuad(legacyLabel, quad, rawText)) {
			// World or font assets are not ready yet (e.g. during initial save load); keep fallback text and retry once ready.
			legacyLabel.text = SignMarkdown.StripToPlainName(rawText, DoorLabelFormatter.MaxCustomNameLength);
			quad.ScheduleRetry(legacyLabel, rawText);
		}
	}

	/// <summary>Hides the lit text quad on <paramref name="legacyLabel"/> and cancels any pending retry.</summary>
	public static void Hide(TextMesh legacyLabel) {
		if (GameManager.IsBatchMode || legacyLabel == null) {
			return;
		}
		Transform child = legacyLabel.transform.Find(ChildName);
		if (child != null) {
			if (child.TryGetComponent(out DoorTextQuad quad)) {
				quad.ClearRetry();
			}
			child.gameObject.SetActive(false);
		}
	}

	/// <summary>Destroys the cached dynamic door TMP font asset and material on plugin teardown or prefab clear.</summary>
	internal static void Shutdown() => DoorLabelFontCache.Shutdown();

	/// <summary>Attempts to rasterise <paramref name="rawText"/> onto <paramref name="quad"/> and hide the legacy mesh.</summary>
	internal static bool TryRenderToQuad(TextMesh legacyLabel, DoorTextQuad quad, string rawText) {
		DoorLabelFontCache.Resolve(legacyLabel.font, out TMP_FontAsset fontAsset, out Material fontMat);
		TextAlignmentOptions alignment = ResolveAlignment(legacyLabel);
		Texture2D supersampled = SignTextRenderer.RenderTextMask(rawText, TextureWidth, TextureHeight, alignment, fontAsset, fontMat);
		if (supersampled == null) {
			quad.gameObject.SetActive(false);
			return false;
		}

		try {
			quad.SetSupersampledMask(supersampled, TextureWidth, TextureHeight);
		} finally {
			Object.Destroy(supersampled);
		}

		legacyLabel.text = string.Empty;
		quad.ClearRetry();
		Color tint = legacyLabel.color;
		quad.Material.color = new Color(tint.r, tint.g, tint.b, 1f);
		quad.gameObject.SetActive(true);
		return true;
	}

	private static DoorTextQuad GetOrCreate(TextMesh legacyLabel) {
		Transform existing = legacyLabel.transform.Find(ChildName);
		if (existing != null && existing.TryGetComponent(out DoorTextQuad found)) {
			return found;
		}

		Material material = PrefabMaterialHelper.CreateCutoutDecalMaterial(
			cutoff: 0.40f,
			glossiness: 0.12f,
			metallic: 0f,
			hideFlags: HideFlags.HideAndDontSave
		);
		if (material == null) {
			return null;
		}

		Mesh mesh = BuildStripMesh(legacyLabel);

		GameObject go = new(ChildName) { layer = legacyLabel.gameObject.layer };
		Transform tf = go.transform;
		tf.SetParent(legacyLabel.transform, worldPositionStays: false);
		tf.localPosition = Vector3.zero;
		tf.localRotation = Quaternion.identity;

		// Undo the legacy TextMesh's tiny lossyScale (0.001) so quad vertices are in metres.
		Vector3 scale = legacyLabel.transform.lossyScale;
		tf.localScale = new Vector3(Inverse(scale.x), Inverse(scale.y), Inverse(scale.z));

		go.AddComponent<MeshFilter>().sharedMesh = mesh;
		MeshRenderer renderer = go.AddComponent<MeshRenderer>();
		renderer.shadowCastingMode = ShadowCastingMode.Off;
		renderer.receiveShadows = true;
		renderer.sharedMaterial = material;

		DoorTextQuad quad = go.AddComponent<DoorTextQuad>();
		quad.Mesh = mesh;
		quad.Material = material;
		quad.Renderer = renderer;
		quad.enabled = false;
		return quad;
	}

	private static Mesh BuildStripMesh(TextMesh legacyLabel) {
		bool rightAligned = legacyLabel.anchor is TextAnchor.UpperRight or TextAnchor.MiddleRight or TextAnchor.LowerRight;
		bool leftAligned = legacyLabel.anchor is TextAnchor.UpperLeft or TextAnchor.MiddleLeft or TextAnchor.LowerLeft;

		float x0;
		if (rightAligned) {
			x0 = -StripLengthMetres;
		} else if (leftAligned) {
			x0 = 0f;
		} else {
			x0 = -StripLengthMetres * 0.5f;
		}
		float x1 = x0 + StripLengthMetres;
		float y0 = -StripWidthMetres * 0.5f;
		float y1 = StripWidthMetres * 0.5f;
		float z = -SurfaceOffsetMetres;

		Mesh mesh = new() {
			name = "SignageDoorTextQuad",
			hideFlags = HideFlags.HideAndDontSave,
			vertices = new[] {
				new Vector3(x0, y0, z),
				new Vector3(x0, y1, z),
				new Vector3(x1, y1, z),
				new Vector3(x1, y0, z)
			},
			uv = new[] {
				new Vector2(0f, 0f),
				new Vector2(0f, 1f),
				new Vector2(1f, 1f),
				new Vector2(1f, 0f)
			},
			triangles = new[] { 0, 1, 2, 0, 2, 3 }
		};
		mesh.RecalculateNormals();
		mesh.RecalculateBounds();
		return mesh;
	}

	private static TextAlignmentOptions ResolveAlignment(TextMesh label) => label.alignment switch {
		TextAlignment.Left => TextAlignmentOptions.MidlineLeft,
		TextAlignment.Right => TextAlignmentOptions.MidlineRight,
		_ => TextAlignmentOptions.Center
	};

	private static float Inverse(float value) => Mathf.Abs(value) > 1e-6f ? 1f / value : 1f;
}

/// <summary>Caches the dynamic <see cref="TMP_FontAsset"/> and shadow-free material built from the door's own font.</summary>
internal static class DoorLabelFontCache {
	private static Font _cachedSourceFont;
	private static TMP_FontAsset _cachedDoorFont;
	private static Material _cachedDoorFontMaterial;

	internal static void Resolve(Font sourceFont, out TMP_FontAsset fontAsset, out Material fontMaterial) {
		if (sourceFont == null) {
			fontAsset = null;
			fontMaterial = null;
			return;
		}
		if (_cachedDoorFont == null || _cachedSourceFont != sourceFont) {
			Shutdown();
			_cachedSourceFont = sourceFont;
			_cachedDoorFont = TMP_FontAsset.CreateFontAsset(sourceFont);
			if (_cachedDoorFont != null) {
				_cachedDoorFont.hideFlags = HideFlags.HideAndDontSave;
				_cachedDoorFontMaterial = SignTextRenderer.CreateCleanFontMaterial(_cachedDoorFont);
			}
		}
		fontAsset = _cachedDoorFont;
		fontMaterial = _cachedDoorFontMaterial;
	}

	internal static void Shutdown() {
		if (_cachedDoorFontMaterial != null) {
			Object.Destroy(_cachedDoorFontMaterial);
			_cachedDoorFontMaterial = null;
		}
		if (_cachedDoorFont != null) {
			Object.Destroy(_cachedDoorFont);
			_cachedDoorFont = null;
		}
		_cachedSourceFont = null;
	}
}

/// <summary>Owns the mesh, material, and rasterised mask texture of one door text quad.</summary>
internal sealed class DoorTextQuad : MonoBehaviour {
	/// <summary>Procedural strip quad mesh owned by this overlay.</summary>
	public Mesh Mesh;

	/// <summary>Lit Fade decal material owned by this overlay.</summary>
	public Material Material;

	/// <summary>Mesh renderer displaying the rasterised label quad.</summary>
	public MeshRenderer Renderer;

	private Texture2D _texture;
	private TextMesh _pendingLabel;
	private string _pendingText;

	/// <summary>Arms a deferred render retry for early world-load calls before TMP rendering is ready.</summary>
	internal void ScheduleRetry(TextMesh legacyLabel, string rawText) {
		_pendingLabel = legacyLabel;
		_pendingText = rawText;
		if (Renderer != null) Renderer.enabled = false;
		gameObject.SetActive(true);
		enabled = true;
	}

	/// <summary>Clears any pending deferred render retry and disables per-frame <c>Update</c> polling.</summary>
	internal void ClearRetry() {
		_pendingLabel = null;
		_pendingText = null;
		enabled = false;
	}

	/// <summary>Retries deferred label rasterisation once the world is ready for offscreen TMP rendering.</summary>
	private void Update() {
		if (_pendingLabel == null || string.IsNullOrWhiteSpace(_pendingText)) {
			ClearRetry();
			return;
		}
		if (!SignTextFontResolver.IsWorldReadyForRendering()) {
			return;
		}
		if (!DoorLabelTmpOverlay.TryRenderToQuad(_pendingLabel, this, _pendingText)) {
			ClearRetry();
		}
	}

	/// <summary>Downsamples a supersampled mask via <see cref="PrefabAlphaMaskHelper"/> and binds it.</summary>
	public void SetSupersampledMask(Texture2D supersampled, int dstW, int dstH) =>
		SetTexture(PrefabAlphaMaskHelper.Downsample2x(supersampled, dstW, dstH, "SignageDoorLabelMask"));

	/// <summary>Replaces the current label texture, destroying the previous GPU allocation.</summary>
	public void SetTexture(Texture2D next) {
		if (_texture != null && _texture != next) {
			Destroy(_texture);
		}
		_texture = next;
		if (Material != null) {
			Material.mainTexture = next;
		}
		if (Renderer != null) {
			Renderer.enabled = next != null;
		}
	}

	private void OnDestroy() {
		if (_texture != null) Destroy(_texture);
		if (Mesh != null) Destroy(Mesh);
		if (Material != null) Destroy(Material);
	}
}
