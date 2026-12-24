// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Signage.Circuitboards;
using Signage.Pictures;
using Stationeers.ModKit;
using Xunit;

namespace Signage.Tests;

public sealed class PictureBoardStateTests {
	private const string ValidHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

	[Fact]
	public void ComputeCoverUv_SquareInWideViewport_CropsTopAndBottom() {
		var (x, y, w, h) = PictureBoardState.ComputeCoverUv(viewAspect: 2f, texAspect: 1f);
		Assert.Equal(0f, x, 4);
		Assert.Equal(0.25f, y, 4);
		Assert.Equal(1f, w, 4);
		Assert.Equal(0.5f, h, 4);
	}

	[Fact]
	public void ComputeCoverUv_SquareInTallViewport_CropsLeftAndRight() {
		var (x, y, w, h) = PictureBoardState.ComputeCoverUv(viewAspect: 0.5f, texAspect: 1f);
		Assert.Equal(0.25f, x, 4);
		Assert.Equal(0f, y, 4);
		Assert.Equal(0.5f, w, 4);
		Assert.Equal(1f, h, 4);
	}

	[Fact]
	public void ComputeCoverUv_MatchingAspect_ReturnsFullRect() {
		var (x, y, w, h) = PictureBoardState.ComputeCoverUv(viewAspect: 1.5f, texAspect: 1.5f);
		Assert.Equal(0f, x, 4);
		Assert.Equal(0f, y, 4);
		Assert.Equal(1f, w, 4);
		Assert.Equal(1f, h, 4);
	}

	[Fact]
	public void Payload_RoundTripsAllSlideSourcesAndSettings() {
		List<PictureSlide> original = new() {
			PictureSlide.FromBuiltin(3),
			PictureSlide.FromModArtwork("mymod:retro_poster"),
			PictureSlide.FromCustomBlob(ValidHash)
		};

		string payload = PictureBoardState.SerializePayload(
			original,
			intervalIndex: 4,
			transitionMode: 1,
			playbackMode: 2,
			logicModeOverride: 1,
			logicSlideOverride: 2
		);

		List<PictureSlide> parsed = new();
		int interval = 0;
		int transition = 0;
		int playback = 0;
		int lm = -1;
		int ls = -1;

		Assert.True(PictureBoardState.TryDeserializePayload(payload, parsed, ref interval, ref transition, ref playback, ref lm, ref ls));
		Assert.Equal(4, interval);
		Assert.Equal(1, transition);
		Assert.Equal(2, playback);
		Assert.Equal(1, lm);
		Assert.Equal(2, ls);
		Assert.Equal(original, parsed);
	}

	[Fact]
	public void Payload_RejectsMalformedCustomHashesAndCapsMaxSlides() {
		List<PictureSlide> tooMany = new();
		for (int i = 0; i < PictureBoardState.MaxSlides + 5; i++) {
			tooMany.Add(PictureSlide.FromBuiltin(i));
		}

		string payload = PictureBoardState.SerializePayload(tooMany, 2, 0, 0, -1, -1);
		List<PictureSlide> parsed = new();
		int interval = 0, transition = 0, playback = 0, lm = -1, ls = -1;

		Assert.True(PictureBoardState.TryDeserializePayload(payload, parsed, ref interval, ref transition, ref playback, ref lm, ref ls));
		Assert.Equal(PictureBoardState.MaxSlides, parsed.Count);

		string badCustomPayload = $"PIC1|2|0|0|-1|-1|2|0~1~|1~0~{PayloadEncoding.Encode("not-a-sha256")}";
		Assert.True(PictureBoardState.TryDeserializePayload(badCustomPayload, parsed, ref interval, ref transition, ref playback, ref lm, ref ls));
		Assert.Single(parsed);
		Assert.Equal(PictureSlide.FromBuiltin(1), parsed[0]);
	}

	[Fact]
	public void SlideDisplayLabel_FormatsEachSourceClearly() {
		Assert.Equal("1. Built-in #4", PictureSlide.FromBuiltin(3).GetDisplayLabel(1));
		Assert.Equal("2. retro poster", PictureSlide.FromModArtwork("mymod:retro_poster").GetDisplayLabel(2));
		Assert.Equal("3. Custom (01234567)", PictureSlide.FromCustomBlob(ValidHash).GetDisplayLabel(3));
	}

	[Fact]
	public void Payload_RejectsOutOfByteRangeSourceKind() {
		// 256 would wrap to 0 (Builtin) if cast to byte before bounds checking.
		string badSourcePayload = "PIC1|2|0|0|-1|-1|2|256~1~|0~2~";
		List<PictureSlide> parsed = new();
		int interval = 0, transition = 0, playback = 0, lm = -1, ls = -1;

		Assert.True(PictureBoardState.TryDeserializePayload(badSourcePayload, parsed, ref interval, ref transition, ref playback, ref lm, ref ls));
		Assert.Single(parsed);
		Assert.Equal(PictureSlide.FromBuiltin(2), parsed[0]);
	}

	[Fact]
	public void ComputeCoverUv_NonFiniteAspects_ReturnsFullRect() {
		Assert.Equal((0f, 0f, 1f, 1f), PictureBoardState.ComputeCoverUv(float.PositiveInfinity, 1f));
		Assert.Equal((0f, 0f, 1f, 1f), PictureBoardState.ComputeCoverUv(1f, float.PositiveInfinity));
		Assert.Equal((0f, 0f, 1f, 1f), PictureBoardState.ComputeCoverUv(float.NaN, 1f));
	}

	[Fact]
	public void StripDisallowedNewCustomSlides_PreservesExistingAndStripsDisallowedOrUncachedNew() {
		string existingHash = ValidHash;
		string newCachedHash = new('b', 64);
		string newUncachedHash = new('c', 64);

		List<PictureSlide> existing = new() {
			PictureSlide.FromCustomBlob(existingHash),
			PictureSlide.FromBuiltin(1)
		};
		HashSet<string> existingHashes = PictureBoardState.CollectCustomBlobHashes(existing);

		// Non-uploader editing slideshow: keeps existing admin custom slide + built-in, strips newly injected custom slides.
		List<PictureSlide> fromNonUploader = new() {
			PictureSlide.FromCustomBlob(existingHash),
			PictureSlide.FromBuiltin(2),
			PictureSlide.FromCustomBlob(newCachedHash)
		};
		PictureBoardState.StripDisallowedNewCustomSlides(fromNonUploader, existingHashes, uploadsAllowed: false, hash => hash == newCachedHash);
		Assert.Equal(2, fromNonUploader.Count);
		Assert.Equal(PictureSlide.FromCustomBlob(existingHash), fromNonUploader[0]);
		Assert.Equal(PictureSlide.FromBuiltin(2), fromNonUploader[1]);

		// Allowed uploader: keeps newly cached custom slide, strips uncached spoofed hash.
		List<PictureSlide> fromUploader = new() {
			PictureSlide.FromCustomBlob(existingHash),
			PictureSlide.FromCustomBlob(newCachedHash),
			PictureSlide.FromCustomBlob(newUncachedHash)
		};
		PictureBoardState.StripDisallowedNewCustomSlides(fromUploader, existingHashes, uploadsAllowed: true, hash => hash == newCachedHash);
		Assert.Equal(2, fromUploader.Count);
		Assert.Equal(PictureSlide.FromCustomBlob(existingHash), fromUploader[0]);
		Assert.Equal(PictureSlide.FromCustomBlob(newCachedHash), fromUploader[1]);
	}
}
