// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts;
using Signage.Icons;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Doors;

/// <summary>
/// Draws an icon on a door side in place of its text label. The icon is a quad parented to the
/// label mesh, so it follows the door and is hidden with the label when the door stops rendering.
/// It stands upright on the door face, unlike the text, which is rotated 90 degrees.
/// </summary>
internal static class DoorLabelIcon {
	private const string QuadName = "SignageIcon";
	private const float SizeMetres = 0.36f;
	private const float BottomMarginMetres = 0.06f;
	private const float InwardOffsetMetres = 0.05f;
	private const float SurfaceOffsetMetres = 0.003f;

	/// <summary>Shows <paramref name="iconKey"/> beside <paramref name="label"/>, or hides the icon if empty.</summary>
	public static void Show(TextMesh label, string iconKey) {
		if (GameManager.IsBatchMode || label == null) {
			return;
		}
		Texture2D mask = string.IsNullOrEmpty(iconKey) ? null : DoorLabelIconMaskCache.GetMask(iconKey);
		if (mask == null) {
			Hide(label);
			return;
		}

		DoorIconQuad quad = GetOrCreate(label);
		if (quad == null) {
			return;
		}
		quad.Material.mainTexture = mask;
		Color tint = label.color;
		quad.Material.color = new Color(tint.r, tint.g, tint.b, 1f);
		quad.gameObject.SetActive(true);
	}

	/// <summary>Hides the icon beside <paramref name="label"/>, if any.</summary>
	public static void Hide(TextMesh label) {
		if (GameManager.IsBatchMode || label == null) {
			return;
		}
		Transform child = label.transform.Find(QuadName);
		if (child != null) {
			child.gameObject.SetActive(false);
		}
	}

	/// <summary>Destroys cached icon textures on plugin teardown.</summary>
	internal static void Shutdown() => DoorLabelIconMaskCache.Shutdown();

	private static DoorIconQuad GetOrCreate(TextMesh label) {
		Transform existing = label.transform.Find(QuadName);
		if (existing != null && existing.TryGetComponent(out DoorIconQuad found)) {
			return found;
		}

		Transform door = label.transform.parent;
		if (door == null) {
			return null;
		}

		Material material = PrefabMaterialHelper.CreateCutoutDecalMaterial(hideFlags: HideFlags.HideAndDontSave);
		if (material == null) {
			return null;
		}

		// The side the label faces: its position along the door's depth axis says which face it is on.
		bool facesPositiveZ = label.transform.localPosition.z >= 0f;
		Vector3 anchor = label.transform.localPosition;
		float half = SizeMetres * 0.5f;
		float inward = Mathf.Abs(anchor.x) > 0.01f ? -Mathf.Sign(anchor.x) * InwardOffsetMetres : 0f;
		Vector3 centre = new(
			anchor.x + inward,
			anchor.y + BottomMarginMetres + half,
			anchor.z + (facesPositiveZ ? SurfaceOffsetMetres : -SurfaceOffsetMetres)
		);

		// The viewer's right is -X when looking at the +Z face and +X when looking at the -Z face.
		float rightSign = facesPositiveZ ? -1f : 1f;
		Vector3 right = new(rightSign * half, 0f, 0f);
		Vector3 up = new(0f, half, 0f);

		Mesh mesh = new() {
			name = "SignageDoorIconQuad",
			hideFlags = HideFlags.HideAndDontSave,
			vertices = new[] { centre - right - up, centre - right + up, centre + right + up, centre + right - up },
			uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) },
			triangles = new[] { 0, 1, 2, 0, 2, 3 }
		};
		mesh.RecalculateNormals();
		mesh.RecalculateBounds();

		GameObject go = new(QuadName);
		go.layer = label.gameObject.layer;
		go.transform.SetParent(label.transform, worldPositionStays: false);
		// Vertices are in the door's space. Undo the label's position, rotation and scale to put them back there.
		go.transform.rotation = door.rotation;
		Vector3 scale = label.transform.lossyScale;
		go.transform.localScale = new Vector3(Inverse(scale.x), Inverse(scale.y), Inverse(scale.z));
		go.transform.position = door.position;

		go.AddComponent<MeshFilter>().sharedMesh = mesh;
		MeshRenderer renderer = go.AddComponent<MeshRenderer>();
		renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
		renderer.receiveShadows = true;

		DoorIconQuad quad = go.AddComponent<DoorIconQuad>();
		quad.Mesh = mesh;
		quad.Material = material;
		renderer.sharedMaterial = quad.Material;
		return quad;
	}

	private static float Inverse(float value) => Mathf.Abs(value) > 1e-6f ? 1f / value : 1f;
}

/// <summary>Owns the mesh and material of one door icon quad so they are destroyed with it.</summary>
internal sealed class DoorIconQuad : MonoBehaviour {
	public Mesh Mesh;
	public Material Material;

	private void OnDestroy() {
		if (Mesh != null) Destroy(Mesh);
		if (Material != null) Destroy(Material);
	}
}

/// <summary>Caches white-alpha icon mask textures used by <see cref="DoorLabelIcon"/>.</summary>
internal static class DoorLabelIconMaskCache {
	private static readonly Dictionary<string, Texture2D> MaskTextures = new(System.StringComparer.Ordinal);

	/// <summary>Returns a cached white-alpha icon mask texture for <paramref name="iconKey"/>.</summary>
	internal static Texture2D GetMask(string iconKey) {
		if (MaskTextures.TryGetValue(iconKey, out Texture2D cached) && cached != null) {
			return cached;
		}
		Texture2D source = IconRegistry.GetIconTexture(iconKey);
		if (source == null) {
			return null;
		}

		Color32[] pixels = source.GetPixels32();
		for (int i = 0; i < pixels.Length; i++) {
			pixels[i] = new Color32(255, 255, 255, pixels[i].a);
		}
		Texture2D mask = new(source.width, source.height, TextureFormat.RGBA32, mipChain: true) {
			name = $"SignageDoorIcon_{iconKey}",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear,
			hideFlags = HideFlags.HideAndDontSave
		};
		mask.SetPixels32(pixels);
		mask.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		MaskTextures[iconKey] = mask;
		return mask;
	}

	/// <summary>Destroys all cached door icon mask textures on plugin teardown.</summary>
	internal static void Shutdown() => PrefabCacheCleanup.DestroyAndClear(MaskTextures);
}
