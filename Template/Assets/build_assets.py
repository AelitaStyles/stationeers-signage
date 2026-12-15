#!/usr/bin/env python3
# Copyright (c) 2026 Aelita Styles
# SPDX-License-Identifier: MIT

"""Unity-free asset builder for Stationeers mods.

Converts:
  - .blend files (under Assets/Source/) and .fbx/.obj files (under Assets/Build/) -> .glb via headless Blender
  - multiple-of-4 .png textures -> vertically flipped DXT1/DXT5 .dds.gz with mipmaps via ImageMagick + gzip
  - .ogg/.mp3 and uncompressed .wav audio -> 4-bit IMA-ADPCM .wav via ffmpeg
"""

from __future__ import annotations

import argparse
import gzip
import os
import shutil
import struct
import subprocess
import sys
import tempfile
from pathlib import Path

BLENDER_EXPORT_SCRIPT = r"""
import os
import sys
import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("Usage: -- <input_path> <output_glb>")

src_path, dst_path = args[0], args[1]
ext = os.path.splitext(src_path)[1].lower()

if ext in (".fbx", ".obj"):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=src_path)
    elif hasattr(bpy.ops.wm, "obj_import"):
        bpy.ops.wm.obj_import(filepath=src_path)
    else:
        bpy.ops.import_scene.obj(filepath=src_path)

props = set(bpy.ops.export_scene.gltf.get_rna_type().properties.keys())
kwargs = {
    "filepath": dst_path,
    "export_format": "GLB",
    "export_yup": True,
    "export_apply": True,
    "export_materials": "EXPORT",
}
for opt, val in (
    ("export_normals", True),
    ("export_tangents", True),
    ("export_texcoords", True),
    ("export_cameras", False),
    ("export_lights", False),
):
    if opt in props:
        kwargs[opt] = val

os.makedirs(os.path.dirname(dst_path), exist_ok=True)
bpy.ops.export_scene.gltf(**kwargs)
"""


def is_ima_adpcm_wav(path: Path) -> bool:
    """Return True if path is already a RIFF/WAVE file encoded as 4-bit IMA-ADPCM (0x0011)."""
    try:
        with path.open("rb") as f:
            header = f.read(64)
        if len(header) < 22 or header[0:4] != b"RIFF" or header[8:12] != b"WAVE":
            return False
        pos = 12
        while pos + 8 <= len(header):
            chunk_id = header[pos : pos + 4]
            chunk_size = struct.unpack_from("<I", header, pos + 4)[0]
            if chunk_id == b"fmt " and pos + 10 <= len(header):
                fmt_tag = struct.unpack_from("<H", header, pos + 8)[0]
                return fmt_tag == 0x0011
            pos += 8 + chunk_size + (chunk_size & 1)
    except OSError:
        return False
    return False


def export_model_to_glb(src: Path, dst: Path, blender_bin: str, helper_script: Path) -> None:
    dst.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(suffix=".glb", delete=False) as tmp:
        tmp_glb = Path(tmp.name)

    try:
        cmd = [blender_bin, "--background"]
        if src.suffix.lower() == ".blend":
            cmd.append(str(src))
        cmd.extend(["--python", str(helper_script), "--", str(src), str(tmp_glb)])
        res = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        if res.returncode != 0 or not tmp_glb.is_file():
            sys.stderr.write(f"Error: Blender export failed for {src} (exit {res.returncode})\n")
            if res.stderr:
                sys.stderr.write(res.stderr[-2000:] + "\n")
            raise SystemExit(1)

        with tmp_glb.open("rb") as raw_in, gzip.open(dst, "wb", compresslevel=9) as gz_out:
            shutil.copyfileobj(raw_in, gz_out)
    finally:
        if tmp_glb.exists():
            tmp_glb.unlink()

    print(f"  [glb.gz] {src.name} -> {dst.name} ({dst.stat().st_size} bytes)")


def compress_png_to_dds_gz(src: Path, dst: Path, magick_bin: str) -> bool:
    """Convert multiple-of-4 PNG to vertically flipped DXT1/DXT5 DDS + gzip. Returns True if converted."""
    ident = subprocess.run(
        [magick_bin, "identify", "-format", "%w %h %[opaque]", str(src)],
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
    )
    if ident.returncode != 0:
        sys.stderr.write(f"Error: magick identify failed for {src}: {ident.stderr}\n")
        raise SystemExit(1)

    parts = ident.stdout.strip().split()
    width, height = int(parts[0]), int(parts[1])
    is_opaque = len(parts) >= 3 and parts[2].lower() == "true"

    if (width % 4) != 0 or (height % 4) != 0:
        return False

    compression = "dxt1" if is_opaque else "dxt5"
    dst.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(suffix=".dds", delete=False) as tmp:
        tmp_dds = Path(tmp.name)

    try:
        res = subprocess.run(
            [
                magick_bin,
                str(src),
                "-flip",
                "-define",
                f"dds:compression={compression}",
                "-define",
                "dds:mipmaps=auto",
                str(tmp_dds),
            ],
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
        )
        if res.returncode != 0 or not tmp_dds.is_file():
            sys.stderr.write(f"Error: magick DDS conversion failed for {src}: {res.stderr}\n")
            raise SystemExit(1)

        with tmp_dds.open("rb") as raw_in, gzip.open(dst, "wb", compresslevel=9) as gz_out:
            shutil.copyfileobj(raw_in, gz_out)
    finally:
        if tmp_dds.exists():
            tmp_dds.unlink()

    print(f"  [dds.gz] {src.name} ({width}x{height}, {compression.upper()}) -> {dst.name} ({dst.stat().st_size} bytes)")
    return True


def encode_audio_to_ima_wav(src: Path, dst: Path, ffmpeg_bin: str, pcm: bool = False) -> None:
    if not pcm and src.suffix.lower() == ".wav" and src == dst and is_ima_adpcm_wav(src):
        print(f"  [wav] {src.name} (already IMA-ADPCM, skipping)")
        return

    dst.parent.mkdir(parents=True, exist_ok=True)
    tmp_out = dst.with_suffix(".tmp.wav")
    codec = "pcm_s16le" if pcm else "adpcm_ima_wav"
    cmd = [
        ffmpeg_bin,
        "-y",
        "-hide_banner",
        "-loglevel",
        "error",
        "-i",
        str(src),
        "-c:a",
        codec,
        str(tmp_out),
    ]
    res = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    if res.returncode != 0 or not tmp_out.is_file():
        if tmp_out.exists():
            tmp_out.unlink()
        sys.stderr.write(f"Error: ffmpeg failed for {src}: {res.stderr}\n")
        raise SystemExit(1)

    os.replace(tmp_out, dst)
    print(f"  [wav] {src.name} ({codec}) -> {dst.name} ({dst.stat().st_size} bytes)")


def main() -> int:
    parser = argparse.ArgumentParser(description="Build Unity-free embedded assets for a Stationeers mod.")
    parser.add_argument("--source-dir", type=Path, required=True, help="Path to Assets/Source")
    parser.add_argument("--build-dir", type=Path, required=True, help="Path to Assets/Build")
    parser.add_argument("--pcm-audio", action="store_true", help="Encode audio as uncompressed 16-bit PCM instead of IMA-ADPCM")
    parser.add_argument("--keep-raw", action="store_true", help="Keep original .fbx/.obj/.png/.ogg/.mp3 files in Assets/Build after conversion")
    parser.add_argument("--only-source-models", action="store_true", help="Only export .blend files from Assets/Source (skip Assets/Build .fbx/.obj)")
    args = parser.parse_args()

    source_dir: Path = args.source_dir
    build_dir: Path = args.build_dir
    build_dir.mkdir(parents=True, exist_ok=True)

    blend_files = sorted(source_dir.rglob("*.blend")) if source_dir.is_dir() else []
    build_models = [] if args.only_source_models else sorted(
        p for p in build_dir.rglob("*") if p.is_file() and p.suffix.lower() in (".fbx", ".obj")
    )
    png_files = sorted(p for p in build_dir.rglob("*.png") if p.is_file())
    audio_files = sorted(
        p for p in build_dir.rglob("*") if p.is_file() and p.suffix.lower() in (".wav", ".ogg", ".mp3")
    )

    if blend_files or build_models:
        blender_bin = shutil.which("blender")
        if not blender_bin:
            sys.stderr.write("Error: 'blender' not found in PATH (required to export .glb models).\n")
            return 1

        with tempfile.NamedTemporaryFile("w", suffix="_export_glb.py", delete=False) as tf:
            tf.write(BLENDER_EXPORT_SCRIPT)
            helper_script = Path(tf.name)

        try:
            exported_stems: set[str] = set()
            for blend in blend_files:
                rel = blend.relative_to(source_dir).with_suffix(".glb.gz")
                dst = build_dir / rel
                export_model_to_glb(blend, dst, blender_bin, helper_script)
                exported_stems.add(blend.stem.lower())

            for model in build_models:
                if model.stem.lower() in exported_stems:
                    if not args.keep_raw:
                        model.unlink()
                    continue
                dst = model.with_suffix(".glb.gz")
                export_model_to_glb(model, dst, blender_bin, helper_script)
                if not args.keep_raw:
                    model.unlink()
        finally:
            if helper_script.exists():
                helper_script.unlink()

    if png_files:
        magick_bin = shutil.which("magick")
        if not magick_bin:
            sys.stderr.write("Warning: 'magick' not found; leaving .png textures uncompressed.\n")
        else:
            for png in png_files:
                dst = png.with_suffix(".dds.gz")
                if compress_png_to_dds_gz(png, dst, magick_bin) and not args.keep_raw:
                    png.unlink()

    if audio_files:
        ffmpeg_bin = shutil.which("ffmpeg")
        if not ffmpeg_bin:
            sys.stderr.write("Error: 'ffmpeg' not found in PATH (required to encode audio clips).\n")
            return 1

        for audio in audio_files:
            dst = audio.with_suffix(".wav")
            encode_audio_to_ima_wav(audio, dst, ffmpeg_bin, pcm=args.pcm_audio)
            if audio != dst and not args.keep_raw:
                audio.unlink()

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
