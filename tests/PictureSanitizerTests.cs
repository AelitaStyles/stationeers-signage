// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Text;
using Signage.Pictures;
using Xunit;

namespace Signage.Tests;

public sealed class PictureSanitizerTests {
	private static byte[] MakePngHeader(int width, int height) {
		byte[] bytes = new byte[32];
		// PNG signature
		bytes[0] = 0x89;
		bytes[1] = 0x50;
		bytes[2] = 0x4E;
		bytes[3] = 0x47;
		bytes[4] = 0x0D;
		bytes[5] = 0x0A;
		bytes[6] = 0x1A;
		bytes[7] = 0x0A;
		// IHDR chunk length (13) + type
		bytes[11] = 13;
		bytes[12] = (byte)'I';
		bytes[13] = (byte)'H';
		bytes[14] = (byte)'D';
		bytes[15] = (byte)'R';
		// Big-endian width & height
		bytes[16] = (byte)(width >> 24);
		bytes[17] = (byte)(width >> 16);
		bytes[18] = (byte)(width >> 8);
		bytes[19] = (byte)width;
		bytes[20] = (byte)(height >> 24);
		bytes[21] = (byte)(height >> 16);
		bytes[22] = (byte)(height >> 8);
		bytes[23] = (byte)height;
		return bytes;
	}

	private static byte[] MakeJpegHeader(int width, int height, byte sofMarker = 0xC0) {
		// SOI (FF D8) + APP0 (FF E0, len 4) + SOF (FF C0/C2, len 11) + EOI (FF D9)
		return new byte[] {
			0xFF, 0xD8,
			0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00,
			0xFF, sofMarker, 0x00, 0x0B, 0x08,
			(byte)(height >> 8), (byte)height,
			(byte)(width >> 8), (byte)width,
			0x03, 0x01, 0x11, 0x00,
			0xFF, 0xD9
		};
	}

	[Theory]
	[InlineData(0, PictureSourceKind.Builtin)]
	[InlineData(1, PictureSourceKind.CustomBlob)]
	[InlineData(2, PictureSourceKind.ModArtwork)]
	[InlineData(-1, PictureSourceKind.Builtin)]
	[InlineData(3, PictureSourceKind.Builtin)]
	[InlineData(255, PictureSourceKind.Builtin)]
	[InlineData(256, PictureSourceKind.Builtin)]
	[InlineData(int.MinValue, PictureSourceKind.Builtin)]
	[InlineData(int.MaxValue, PictureSourceKind.Builtin)]
	public void SanitizeSourceKind_ClampsInvalidValuesToBuiltin(int raw, PictureSourceKind expected) {
		Assert.Equal(expected, PictureSanitizer.SanitizeSourceKind(raw));
	}

	[Fact]
	public void IsValidHash_AcceptsLowercaseSha256AndRejectsInvalid() {
		Assert.True(PictureSanitizer.IsValidHash("0123456789abcdef" + new string('a', 48)));
		Assert.False(PictureSanitizer.IsValidHash(null));
		Assert.False(PictureSanitizer.IsValidHash(string.Empty));
		Assert.False(PictureSanitizer.IsValidHash(new string('a', 63)));
		Assert.False(PictureSanitizer.IsValidHash(new string('a', 65)));
		Assert.False(PictureSanitizer.IsValidHash(new string('A', 64))); // Uppercase rejected
		Assert.False(PictureSanitizer.IsValidHash(new string('g', 64))); // Non-hex rejected
	}

	[Fact]
	public void ComputeSha256Hex_MatchesStandardVectors() {
		Assert.Equal(
			"e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
			PictureSanitizer.ComputeSha256Hex(Array.Empty<byte>())
		);
		Assert.Equal(
			"ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
			PictureSanitizer.ComputeSha256Hex(Encoding.ASCII.GetBytes("abc"))
		);
	}

	[Fact]
	public void DetectFormat_IdentifiesPngJpegGifAndRejectsOthers() {
		Assert.Equal(DetectedImageFormat.Png, PictureSanitizer.DetectFormat(MakePngHeader(64, 64)));
		Assert.Equal(DetectedImageFormat.Jpeg, PictureSanitizer.DetectFormat(MakeJpegHeader(64, 64)));
		Assert.Equal(DetectedImageFormat.Gif, PictureSanitizer.DetectFormat(Encoding.ASCII.GetBytes("GIF87a1234567890")));
		Assert.Equal(DetectedImageFormat.Gif, PictureSanitizer.DetectFormat(Encoding.ASCII.GetBytes("GIF89a1234567890")));
		Assert.Equal(DetectedImageFormat.WebP, PictureSanitizer.DetectFormat(Encoding.ASCII.GetBytes("RIFF1234WEBP5678")));
		Assert.Equal(DetectedImageFormat.Unknown, PictureSanitizer.DetectFormat(null));
		Assert.Equal(DetectedImageFormat.Unknown, PictureSanitizer.DetectFormat(new byte[11]));
		Assert.Equal(DetectedImageFormat.Unknown, PictureSanitizer.DetectFormat(Encoding.ASCII.GetBytes("BM12345678901234")));
	}

	[Fact]
	public void TryReadHeaderDimensions_ParsesValidPngAndJpeg() {
		byte[] png = MakePngHeader(512, 256);
		Assert.True(PictureSanitizer.TryReadHeaderDimensions(png, out DetectedImageFormat pngFmt, out int pw, out int ph));
		Assert.Equal(DetectedImageFormat.Png, pngFmt);
		Assert.Equal(512, pw);
		Assert.Equal(256, ph);

		byte[] jpegBaseline = MakeJpegHeader(1024, 768, 0xC0);
		Assert.True(PictureSanitizer.TryReadHeaderDimensions(jpegBaseline, out DetectedImageFormat jpgFmt, out int jw, out int jh));
		Assert.Equal(DetectedImageFormat.Jpeg, jpgFmt);
		Assert.Equal(1024, jw);
		Assert.Equal(768, jh);

		byte[] jpegProgressive = MakeJpegHeader(320, 240, 0xC2);
		Assert.True(PictureSanitizer.TryReadHeaderDimensions(jpegProgressive, out DetectedImageFormat progFmt, out int prw, out int prh));
		Assert.Equal(DetectedImageFormat.Jpeg, progFmt);
		Assert.Equal(320, prw);
		Assert.Equal(240, prh);

		byte[] gif = GifDecoderTests.BuildMinimalGif(480, 270);
		Assert.True(PictureSanitizer.TryReadHeaderDimensions(gif, out DetectedImageFormat gifFmt, out int gw, out int gh));
		Assert.Equal(DetectedImageFormat.Gif, gifFmt);
		Assert.Equal(480, gw);
		Assert.Equal(270, gh);
	}

	[Fact]
	public void TryReadHeaderDimensions_RejectsMalformedAndZeroDimensionHeaders() {
		// Truncated PNG (< 24 bytes)
		byte[] shortPng = MakePngHeader(64, 64)[..20];
		Assert.False(PictureSanitizer.TryReadHeaderDimensions(shortPng, out _, out _, out _));

		// Corrupt PNG chunk name
		byte[] badChunkPng = MakePngHeader(64, 64);
		badChunkPng[12] = (byte)'X';
		Assert.False(PictureSanitizer.TryReadHeaderDimensions(badChunkPng, out _, out _, out _));

		// Zero dimensions
		Assert.False(PictureSanitizer.TryReadHeaderDimensions(MakePngHeader(0, 64), out _, out _, out _));
		Assert.False(PictureSanitizer.TryReadHeaderDimensions(MakePngHeader(64, 0), out _, out _, out _));
		Assert.False(PictureSanitizer.TryReadHeaderDimensions(MakeJpegHeader(0, 64), out _, out _, out _));

		// Malformed JPEG segment length exceeding buffer
		byte[] badJpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
		Assert.False(PictureSanitizer.TryReadHeaderDimensions(badJpeg, out _, out _, out _));
	}

	[Fact]
	public void ValidateUploadedBlob_AcceptsValidPngAndRejectsTamperedOrOversized() {
		byte[] png = MakePngHeader(256, 256);
		string hash = PictureSanitizer.ComputeSha256Hex(png);

		Assert.True(PictureSanitizer.ValidateUploadedBlob(png, hash, out string error));
		Assert.Null(error);

		// Empty
		Assert.False(PictureSanitizer.ValidateUploadedBlob(Array.Empty<byte>(), hash, out _));
		// Hash mismatch
		Assert.False(PictureSanitizer.ValidateUploadedBlob(png, new string('0', 64), out error));
		Assert.Equal("Hash mismatch.", error);
		// Invalid hash format
		Assert.False(PictureSanitizer.ValidateUploadedBlob(png, "bad-hash", out error));
		Assert.Equal("Invalid image hash.", error);
		// Decompression bomb dimensions exceeding protocol cap
		byte[] bomb = MakePngHeader(4096, 4096);
		string bombHash = PictureSanitizer.ComputeSha256Hex(bomb);
		Assert.False(PictureSanitizer.ValidateUploadedBlob(bomb, bombHash, out _, useProtocolCaps: true));
		// Oversized payload exceeding protocol cap (960 KB)
		byte[] huge = new byte[PictureSanitizer.MaxProtocolUploadBytes + 1];
		Array.Copy(png, huge, png.Length);
		string hugeHash = PictureSanitizer.ComputeSha256Hex(huge);
		Assert.False(PictureSanitizer.ValidateUploadedBlob(huge, hugeHash, out _, useProtocolCaps: true));

		// Valid GIF passes ValidateUploadedBlob
		byte[] validGif = GifDecoderTests.BuildMinimalGif(2, 2);
		string validGifHash = PictureSanitizer.ComputeSha256Hex(validGif);
		Assert.True(PictureSanitizer.ValidateUploadedBlob(validGif, validGifHash, out string gifErr, useProtocolCaps: true));
		Assert.Null(gifErr);

		// Oversized GIF (> MaxGifDimension) is rejected
		byte[] hugeGif = GifDecoderTests.BuildMinimalGif(PictureSanitizer.MaxGifDimension + 1, 2);
		string hugeGifHash = PictureSanitizer.ComputeSha256Hex(hugeGif);
		Assert.False(PictureSanitizer.ValidateUploadedBlob(hugeGif, hugeGifHash, out _, useProtocolCaps: true));
	}

	[Theory]
	[InlineData("https://93.184.216.34/poster.png")]
	[InlineData("http://93.184.216.34:8080/image.jpg")]
	public void TryValidateImportUrl_AcceptsPublicHttpAndHttps(string url) {
		Assert.True(PictureSanitizer.TryValidateImportUrl(url, out Uri uri, out string error));
		Assert.NotNull(uri);
		Assert.Null(error);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData("not-a-url")]
	[InlineData("file:///etc/passwd")]
	[InlineData("ftp://93.184.216.34/pic.png")]
	[InlineData("javascript:alert(1)")]
	[InlineData("http://localhost/pic.png")]
	[InlineData("https://127.0.0.1/pic.png")]
	[InlineData("https://[::1]/pic.png")]
	[InlineData("http://10.0.0.1/pic.png")]
	[InlineData("http://172.16.0.5/pic.png")]
	[InlineData("http://172.31.255.254/pic.png")]
	[InlineData("http://192.168.1.10/pic.png")]
	[InlineData("http://169.254.169.254/latest/meta-data/")]
	[InlineData("http://0.1.2.3/pic.png")]
	[InlineData("http://[fe80::1]/pic.png")]
	[InlineData("http://[fc00::1]/pic.png")]
	[InlineData("http://[fd12:3456::1]/pic.png")]
	[InlineData("http://[::]/pic.png")]
	[InlineData("http://[::ffff:127.0.0.1]/pic.png")]
	[InlineData("http://[::ffff:169.254.169.254]/latest/meta-data/")]
	[InlineData("http://100.64.0.1/pic.png")]
	[InlineData("http://224.0.0.1/pic.png")]
	[InlineData("http://api.localhost/pic.png")]
	[InlineData("http://nas.local/pic.png")]
	[InlineData("http://metadata.internal/pic.png")]
	public void TryValidateImportUrl_RejectsMalformedNonHttpAndPrivateUrls(string url) {
		Assert.False(PictureSanitizer.TryValidateImportUrl(url, out _, out string error));
		Assert.False(string.IsNullOrEmpty(error));
	}
}
