// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Creates room text labels and the animated "You Are Here" pin overlay on top of the
/// <see cref="LocalMapCircuitboard"/> blueprint texture.
/// </summary>
internal static class LocalMapOverlay {
	/// <summary>Creates a centred room name label at normalised map coordinates.</summary>
	public static void CreateRoomLabel(RectTransform container, string text, float normX, float normY, Color color) {
		if (container == null || string.IsNullOrWhiteSpace(text)) return;
		TextMeshProUGUI lbl = UiPrimitives.CreateLabel(container, text, 13f, color, FontStyles.Bold);
		lbl.alignment = TextAlignmentOptions.Center;
		lbl.enableWordWrapping = true;
		lbl.overflowMode = TextOverflowModes.Ellipsis;
		lbl.raycastTarget = false;
		RectTransform rt = lbl.rectTransform;
		rt.anchorMin = new Vector2(normX, normY);
		rt.anchorMax = new Vector2(normX, normY);
		rt.pivot = new Vector2(0.5f, 0.5f);
		rt.anchoredPosition = Vector2.zero;
		rt.sizeDelta = new Vector2(110f, 34f);
	}

	/// <summary>Creates the "You Are Here" pin, sonar ring, and inward callout tag, returning the animated ring image.</summary>
	public static Image CreateYouAreHereMarker(RectTransform container, float normX, float normY) {
		if (container == null) return null;

		GameObject anchor = UiPrimitives.CreateChild(container, "YouAreHere", typeof(RectTransform));
		RectTransform anchorRt = anchor.GetComponent<RectTransform>();
		anchorRt.anchorMin = new Vector2(normX, normY);
		anchorRt.anchorMax = new Vector2(normX, normY);
		anchorRt.pivot = new Vector2(0.5f, 0.5f);
		anchorRt.anchoredPosition = Vector2.zero;
		anchorRt.sizeDelta = new Vector2(14f, 14f);

		Image ping = CreateMarkerCircle(anchor.transform, "Ping", 14f, ScreenAssets.CircleRing, new Color(1f, 1f, 1f, 0.5f));
		CreateMarkerCircle(anchor.transform, "Dot", 10f, ScreenAssets.CircleFill, Color.white);
		CreateCalloutTag(anchor.transform, normX);
		return ping;
	}

	/// <summary>Updates the expanding sonar ring scale and alpha for the current frame.</summary>
	public static void AnimatePing(Image ping) {
		if (ping == null) return;
		const float cycleSeconds = 2.6f;
		float t = (Time.unscaledTime % cycleSeconds) / cycleSeconds;
		float eased = 1f - (1f - t) * (1f - t);
		float scale = Mathf.Lerp(1.0f, 2.3f, eased);
		float alpha = (1f - t) * (1f - t) * 0.55f;
		ping.rectTransform.localScale = new Vector3(scale, scale, 1f);
		ping.color = new Color(1f, 1f, 1f, alpha);
	}

	private static Image CreateMarkerCircle(Transform parent, string name, float size, Sprite sprite, Color color) {
		GameObject go = UiPrimitives.CreateChild(parent, name, typeof(RectTransform), typeof(Image));
		RectTransform rt = go.GetComponent<RectTransform>();
		rt.anchorMin = new Vector2(0.5f, 0.5f);
		rt.anchorMax = new Vector2(0.5f, 0.5f);
		rt.pivot = new Vector2(0.5f, 0.5f);
		rt.anchoredPosition = Vector2.zero;
		rt.sizeDelta = new Vector2(size, size);
		Image img = go.GetComponent<Image>();
		img.sprite = sprite;
		img.color = color;
		img.raycastTarget = false;
		return img;
	}

	private static void CreateCalloutTag(Transform anchor, float normX) {
		bool placeRight = normX <= 0.55f;
		TextMeshProUGUI tag = UiPrimitives.CreateLabel(anchor, "YOU ARE HERE", 10f, Color.white, FontStyles.Bold);
		tag.alignment = placeRight ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight;
		tag.characterSpacing = 0.8f;
		tag.enableWordWrapping = false;
		tag.raycastTarget = false;
		RectTransform tagRt = tag.rectTransform;
		tagRt.anchorMin = new Vector2(placeRight ? 1f : 0f, 0.5f);
		tagRt.anchorMax = new Vector2(placeRight ? 1f : 0f, 0.5f);
		tagRt.pivot = new Vector2(placeRight ? 0f : 1f, 0.5f);
		tagRt.anchoredPosition = new Vector2(placeRight ? 7f : -7f, 0f);
		tagRt.sizeDelta = new Vector2(96f, 16f);

		Shadow dropShadow = tag.gameObject.AddComponent<Shadow>();
		dropShadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
		dropShadow.effectDistance = new Vector2(1f, -1f);
	}
}
