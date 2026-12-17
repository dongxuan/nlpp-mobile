#!/usr/bin/env python3
"""Phase 4.2 end-to-end raw 3DS ROM -> resource/rom/ rebuild & reconciliation pipeline.

Rebuilds all 5 original 3DS ROM resource groups directly from a decrypted .cci/.cia
(+ optional LayeredFS/ROM Chinese patch) without requiring Unity, ctrtool, 3dstool,
Ohana3DS, Unicorn, or a pre-populated extracted/ directory:
  1. voice-vorbis   : Streaming Siren14 -> Vorbis64 .lpar shards + small opening/reaction WAVs
  2. audio-bgm      : Streaming BCSTM -> OGG + BCSAR -> SF2/MIDI/OGG + random_source
  3. scenarios-data : Pure-Python DBIN2+SBN2 -> LPSD scene-data + Scenario IR + readable + bit-exact NativeLipSync
  4. models-anim    : Pure-Python img.bin MOT/MANM/BONE -> compressed LPAP + face_layers + NLP GLB models
  5. ui-backgrounds : Pure-Python img.bin JPG backgrounds + TEXI event sprites + BCLAN/BCLIM UI + images/all + rom/packs
"""
from __future__ import annotations

import base64
import concurrent.futures
import gzip
import hashlib
import io
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import zlib
from collections import Counter, defaultdict
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Callable, Sequence

_TOOLS_DIR = str(Path(__file__).resolve().parent)
if _TOOLS_DIR not in sys.path:
    sys.path.insert(0, _TOOLS_DIR)

from tools.BclanBatchExtractor import parse_bclan
from tools.LovePlus3dsTextures import decode_bclim, decode_l2mgtex, decode_texi, decode_texi_mips, image_to_png_bytes
from tools.LovePlusAssetPaths import ROOT
from tools.LovePlusAudioRender import (
    compile_renderer,
    ffprobe_duration,
    render_layer,
    soundfont_natural_note_wait,
)
from tools.LovePlusAudioSelectorContract import ARCHIVES, read_csid
from tools.LovePlusAudioSequence import (
    execute_bcseq,
    read_bcsar_sound_bindings,
    read_bcseq,
    write_execution_midi,
)
from tools.LovePlusAudioStream import encode_vorbis, read_bcstm
from tools.LovePlusBcsarExtractor import BcsarArchive, decode_bcstm, render_midi_sf2_numpy
from tools.LovePlusDbin2 import DbinFile
from tools.LovePlusFullResourcePack import build as build_lpar_library
from tools.LovePlusPackCompress import compress_animation_pack, compress_model_pack
from tools.LovePlusRomDirectPack import LPAR_MAGIC, SCHEMA as ROM_INDEX_SCHEMA, SHARD_LIMIT_BYTES
from tools.LovePlusRomImage import ImgBinArchive, RomImage, darc_files
from tools.LovePlusSceneData import (
    INDEX_SCHEMA as SCENE_INDEX_SCHEMA,
    PACK_HEADER as SCENE_PACK_HEADER,
    PACK_MAGIC as SCENE_PACK_MAGIC,
    PACK_VERSION as SCENE_PACK_VERSION,
    RECORD_HEADER as SCENE_RECORD_HEADER,
    SCHEMA as SCENE_SCHEMA,
    canonical_bytes,
    data_record_id,
    object_id,
    scene_id,
    sha256_bytes,
    text_id,
    value_id,
    voice_wav_path,
)
from tools.LovePlusScriptDisassembler import (
    Sbn2File,
    scenario_ir_document,
)
from tools.LovePlusSoundFont import SoundFont, write_portable_soundfont
from tools.SirenVoiceSampleExtractor import DEFAULT_FFMPEG, decode_entry, read_index, read_parameters


ROMFS_VOICE_INDEX = "Plus/Sound/Siren14voice.bin"
ROMFS_VOICE_PARAMS = "Plus/Sound/Siren14Voice.dpb"
ROMFS_VOICE_BANK = "Plus/Sound/Siren14Voice.spp"

# Exact NativeLipSync duration adjustment ranges from original code.bin 0x6f42e4
_LIPSYNC_MINUS600_RANGES = (
    (0x2F89, 0x2FF1),
    (0x39A7, 0x3A6F),
    (0x4BA3, 0x4C39),
    (0x9D96, 0x9DFE),
    (0xA7FD, 0xA8C3),
    (0xB905, 0xB99A),
    (0x10BE6, 0x10C4E),
    (0x11629, 0x116F9),
    (0x127AB, 0x12841),
)

OPENING_SCRIPTS = ("p000", "t000", "k000", "a000", "p800", "p900")
OPENING_READABLE = ("p000", "t000", "k000", "a000", "p800", "p900", "t028", "t800")
STORY_FLOW_SCRIPT_OBJECTS: dict[str, tuple[tuple[int, bool], ...]] = {
    # stem: tuple of (object_index, also_write_to_streaming)
    "t028": ((11, True),),
    "t800": ((1, True),),
    "a800": ((0, False),),
    "a142": ((155, False), (160, False), (165, False), (170, False)),
    "k142": ((155, False), (160, False), (165, False), (170, False)),
    "t142": ((155, False), (160, False), (165, False), (170, False)),
}
STORY_FLOW_NLP01_OBJECTS: dict[str, tuple[int, ...]] = {
    "t001": (0, 1, 4, 5, 12),
    "t117": (10,),
}

ALL_GROUPS = ("voice-vorbis", "audio-bgm", "scenarios-data", "models-anim", "ui-backgrounds")


def _sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def _write_json(path: Path, doc: Any, *, compact: bool = False) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    if compact:
        path.write_text(json.dumps(doc, ensure_ascii=False, separators=(",", ":")) + "\n", encoding="utf-8")
    else:
        path.write_text(json.dumps(doc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def _write_gzip(path: Path, payload: bytes) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("wb") as raw:
        with gzip.GzipFile(filename="", mode="wb", fileobj=raw, mtime=0) as gz:
            gz.write(payload)


def _deflate_raw(data: bytes, level: int = 6) -> bytes:
    comp = zlib.compressobj(level, zlib.DEFLATED, -15)
    return comp.compress(data) + comp.flush()


# ---------------------------------------------------------------------------
# Pure-Python NativeLipSync builder (100% bit-exact SHA-256 without Unicorn)
# ---------------------------------------------------------------------------

def build_native_lipsync_bytes(lip0: bytes, lip1: bytes) -> bytes:
    """Build bit-exact LPLIP01\\0 binary from SystemData/Lipsync/lipsync_jpn{,_ex}.lip."""
    for idx, data in enumerate((lip0, lip1)):
        if len(data) < 16 or data[:8] != b"LIPSYNC\x00" or struct.unpack_from(">I", data, 8)[0] != len(data):
            raise ValueError(f"Invalid original LIPSYNC archive #{idx}")
    records = bytearray()
    payload = bytearray()
    total = 0
    for archive_idx, lip in enumerate((lip0, lip1)):
        count = struct.unpack_from(">I", lip, 12)[0]
        total += count
        for i in range(count):
            voice = i if archive_idx == 0 else (0x20000000 | i)
            off, dur = struct.unpack_from(">II", lip, 16 + i * 8)
            nxt = struct.unpack_from(">I", lip, 16 + (i + 1) * 8)[0] if i + 1 < count else len(lip)
            raw = lip[off:nxt]
            nibbles: list[int] = []
            for b in raw:
                hi, lo = (b >> 4) & 0xF, b & 0xF
                if hi == 0:
                    break
                nibbles.append(hi)
                if lo == 0:
                    break
                nibbles.append(lo)
            ecount = len(nibbles) + 1
            beats = sum(1 for n in nibbles if n < 8)
            if archive_idx == 0 and 0x16666 <= i <= 0x169ED:
                out_dur = (dur * 24) // 23
            else:
                out_dur = (dur * 30) // 23
                if archive_idx == 0 and any(lo <= i <= hi for lo, hi in _LIPSYNC_MINUS600_RANGES):
                    out_dur -= 600
            packed_len = (ecount + 1) // 2
            records.extend(struct.pack("<IiHHI", voice, out_dur, ecount, beats, len(payload)))
            payload.extend(raw[:packed_len])
    return b"LPLIP01\x00" + struct.pack("<I", total) + bytes(records) + bytes(payload)


# ---------------------------------------------------------------------------
# Group 2: audio-bgm (BCSTM streams + BCSAR sequences + random_source)
# ---------------------------------------------------------------------------

def _encode_vorbis_atomic(
    source: Path,
    output: Path,
    start: float = 0.0,
    end: float | None = None,
    *,
    serial_offset: int = 1,
) -> None:
    """Encode to a sibling .tmp.ogg first and atomically rename so partial .ogg files never survive crashes."""
    output.parent.mkdir(parents=True, exist_ok=True)
    tmp_out = output.with_name(f".{output.name}.{os.getpid()}.tmp.ogg")
    try:
        encode_vorbis(source, tmp_out, start, end, serial_offset=serial_offset)
        tmp_out.replace(output)
    finally:
        tmp_out.unlink(missing_ok=True)


def rebuild_audio_bgm(
    rom: Path,
    output: Path,
    *,
    patch: Path | None = None,
    limit: int | None = None,
    workers: int = 4,
    vgmstream: str = "vgmstream-cli",
    render_sequences: bool = True,
    deterministic_cross_platform: bool = False,
    on_progress: Callable[[float, str], None] | None = None,
    is_cancelled: Callable[[], bool] | None = None,
    resume: bool = False,
) -> dict[str, Any]:
    """Stream BCSTM audio streams and render BCSAR sequence BGM/SFX directly from a 3DS ROM.

    When `deterministic_cross_platform=True`, bypasses host-only binaries (`vgmstream-cli`,
    macOS `AVFoundation`/`swiftc`, `fluidsynth`) and always executes the built-in
    pure-Python `decode_bcstm()` + pure-Python/NumPy `render_midi_sf2_numpy()` + bundled
    FFmpeg (`libvorbis`) pipeline so macOS and Windows produce identical output layouts.
    """
    use_vgmstream = (not deterministic_cross_platform) and (shutil.which(vgmstream) is not None)
    if shutil.which("ffmpeg") is None:
        raise ValueError("Required audio encoder not found on PATH: ffmpeg")

    output.mkdir(parents=True, exist_ok=True)
    streams_dir = output / "audio/portable/streams"
    seq_dir = output / "audio/portable/sequences"
    random_dir = output / "audio/streaming/LovePlusAudio/random_source"
    streams_dir.mkdir(parents=True, exist_ok=True)
    seq_dir.mkdir(parents=True, exist_ok=True)
    random_dir.mkdir(parents=True, exist_ok=True)
    if resume:
        for leftover_tmp in (output / "audio").rglob("*.tmp.ogg"):
            leftover_tmp.unlink(missing_ok=True)

    stream_assets_written = 0
    seq_assets_written = 0
    random_sf2_written = 0
    random_bcseq_written = 0
    stream_rows_meta: list[dict[str, Any]] = []
    seq_rows_meta: list[dict[str, Any]] = []

    with RomImage(rom, patch) as img, tempfile.TemporaryDirectory(prefix="lp-audio-") as tmp_root:
        work = Path(tmp_root)

        # 1) Read CSID + BCSAR bindings from RomImage
        sound_work = work / "sound"
        sound_work.mkdir(parents=True, exist_ok=True)
        bcsar_archives: dict[str, BcsarArchive] = {}
        stream_tasks: list[tuple[str, int, str, int]] = []
        seq_tasks: list[tuple[str, int, str, int, int, int]] = []

        for archive_name, expected in ARCHIVES.items():
            csid_path = sound_work / f"{archive_name}.csidbin"
            bcsar_path = sound_work / f"{archive_name}.bcsar"
            csid_path.write_bytes(img.read_romfs_bytes(f"Plus/Sound/{archive_name}.csidbin"))
            bcsar_bytes = img.read_romfs_bytes(f"Plus/Sound/{archive_name}.bcsar")
            bcsar_path.write_bytes(bcsar_bytes)
            bcsar_archives[archive_name] = BcsarArchive(bcsar_bytes, archive_name)
            names = read_csid(csid_path, expected["entry_count"], expected["csid_sha256"])
            bindings = read_bcsar_sound_bindings(bcsar_path)
            if len(bindings) != len(names):
                raise ValueError(f"BCSAR/CSID row count mismatch in {archive_name}")
            for idx, name in enumerate(names):
                b = bindings[idx]
                if name.startswith("STRM_") and b.sound_kind == "stream":
                    stream_tasks.append((archive_name, idx, name, b.volume))
                elif b.sound_kind == "sequence" and b.sequence_entry_offset is not None and b.bank_index is not None:
                    seq_tasks.append((archive_name, idx, name, b.file_id, b.sequence_entry_offset, b.bank_index))

        if limit is not None:
            stream_tasks = stream_tasks[:limit]
            seq_tasks = seq_tasks[:limit]

        # 2) Stream BCSTM -> temp WAV -> Vorbis OGG (zero retained WAVs)
        def convert_stream(item: tuple[str, int, str, int]) -> dict[str, Any]:
            archive_name, idx, name, volume = item
            rom_rel = f"Plus/Sound/stream/{name}.bcstm"
            raw_bcstm = img.read_romfs_bytes(rom_rel)
            with tempfile.TemporaryDirectory(prefix="bcstm-", dir=work) as sdir:
                sp = Path(sdir)
                bcstm_file = sp / f"{name}.bcstm"
                wav_file = sp / f"{name}.wav"
                bcstm_file.write_bytes(raw_bcstm)
                info = read_bcstm(bcstm_file)
                subprocess.run([vgmstream, "-i", "-o", str(wav_file), str(bcstm_file)], check=True, capture_output=True)
                base = streams_dir / name
                assets: list[dict[str, Any]] = []
                if info.looped:
                    start = info.loop_start_seconds or 0.0
                    if start > 0.0005:
                        intro = base.with_suffix(".intro.ogg")
                        encode_vorbis(wav_file, intro, 0.0, start)
                        assets.append({"role": "intro", "path": intro.relative_to(output).as_posix(), "bytes": intro.stat().st_size})
                    loop = base.with_suffix(".loop.ogg")
                    encode_vorbis(wav_file, loop, start, info.duration_seconds)
                    assets.append({"role": "loop", "path": loop.relative_to(output).as_posix(), "bytes": loop.stat().st_size})
                else:
                    one = base.with_suffix(".ogg")
                    encode_vorbis(wav_file, one)
                    assets.append({"role": "one_shot", "path": one.relative_to(output).as_posix(), "bytes": one.stat().st_size})
            return {
                "archive": archive_name,
                "sound_index_zero_based": idx,
                "name": name,
                "volume": volume,
                "looped": info.looped,
                "sample_rate": info.sample_rate,
                "channels": info.channels,
                "duration_seconds": info.duration_seconds,
                "assets": assets,
            }

        # Extract BCSTM bytes sequentially on main thread? RomImage._stream is shared, so read slices before pool!
        stream_payloads = [
            (archive_name, idx, name, volume, img.read_romfs_bytes(f"Plus/Sound/stream/{name}.bcstm"))
            for archive_name, idx, name, volume in stream_tasks
        ]

        def convert_stream_bytes(item: tuple[str, int, str, int, bytes]) -> dict[str, Any]:
            if is_cancelled is not None and is_cancelled():
                raise InterruptedError("构建已取消")
            archive_name, idx, name, volume, raw_bcstm = item
            with tempfile.TemporaryDirectory(prefix="bcstm-", dir=work) as sdir:
                sp = Path(sdir)
                bcstm_file = sp / f"{name}.bcstm"
                wav_file = sp / f"{name}.wav"
                bcstm_file.write_bytes(raw_bcstm)
                info = read_bcstm(bcstm_file)
                base = streams_dir / name
                expected_targets: list[tuple[str, Path, float, float | None]] = []
                if info.looped:
                    start = info.loop_start_seconds or 0.0
                    if start > 0.0005:
                        expected_targets.append(("intro", base.with_suffix(".intro.ogg"), 0.0, start))
                    expected_targets.append(("loop", base.with_suffix(".loop.ogg"), start, info.duration_seconds))
                else:
                    expected_targets.append(("one_shot", base.with_suffix(".ogg"), 0.0, None))

                if not (resume and all(t.is_file() and t.stat().st_size > 0 for _, t, _, _ in expected_targets)):
                    if use_vgmstream:
                        subprocess.run([vgmstream, "-i", "-o", str(wav_file), str(bcstm_file)], check=True, capture_output=True)
                    else:
                        wav_file.write_bytes(decode_bcstm(raw_bcstm).to_wav_bytes())
                    for _role, dst_p, st_s, end_s in expected_targets:
                        if is_cancelled is not None and is_cancelled():
                            raise InterruptedError("构建已取消")
                        _encode_vorbis_atomic(wav_file, dst_p, st_s, end_s, serial_offset=idx + 1)

                assets = [
                    {"role": role, "path": dst_p.relative_to(output).as_posix(), "bytes": dst_p.stat().st_size}
                    for role, dst_p, _, _ in expected_targets
                ]
            return {
                "archive": archive_name,
                "sound_index_zero_based": idx,
                "name": name,
                "volume": volume,
                "looped": info.looped,
                "sample_rate": info.sample_rate,
                "channels": info.channels,
                "duration_seconds": info.duration_seconds,
                "assets": assets,
            }

        total_streams = max(1, len(stream_payloads))
        with concurrent.futures.ThreadPoolExecutor(max_workers=max(1, workers)) as pool:
            for done_s, row in enumerate(pool.map(convert_stream_bytes, stream_payloads), 1):
                stream_rows_meta.append(row)
                stream_assets_written += len(row["assets"])
                if on_progress is not None and (done_s % 16 == 0 or done_s == len(stream_payloads)):
                    on_progress(0.25 * (done_s / total_streams), f"正在转码流式 BGM ({done_s:,} / {len(stream_payloads):,})…")

        # 3) BCSAR -> SF2 + BCSEQ -> MIDI -> OGG (via LovePlusBcsarExtractor + LovePlusMidiRenderer.swift)
        if render_sequences and seq_tasks:
            sf2_dir = work / "sf2"
            midi_dir = work / "midi"
            sf2_dir.mkdir(parents=True, exist_ok=True)
            midi_dir.mkdir(parents=True, exist_ok=True)

            # 3-tier cross-platform MIDI+SF2 renderer selection:
            # In deterministic_cross_platform mode, always use pure-Python+NumPy SF2 synth
            # so macOS and Windows produce identical PCM/OGG assets.
            renderer_kind = "numpy"
            renderer_exe: Path | None = None
            if not deterministic_cross_platform:
                swift_src = Path(__file__).resolve().parent / "LovePlusMidiRenderer.swift"
                cached_bin = ROOT / "Builds/audio-native/LovePlusMidiRenderer"
                if cached_bin.is_file() and swift_src.is_file() and cached_bin.stat().st_mtime >= swift_src.stat().st_mtime:
                    renderer_exe = cached_bin
                    renderer_kind = "avfoundation"
                elif shutil.which("swiftc") is not None and swift_src.is_file():
                    bin_dir = work / "renderer_bin"
                    bin_dir.mkdir(parents=True, exist_ok=True)
                    exe = bin_dir / "LovePlusMidiRenderer"
                    mod_cache = bin_dir / "swift-module-cache"
                    mod_cache.mkdir(parents=True, exist_ok=True)
                    subprocess.run(
                        ["swiftc", "-module-cache-path", str(mod_cache), str(swift_src), "-o", str(exe)],
                        check=True,
                    )
                    renderer_exe = exe
                    renderer_kind = "avfoundation"
                elif shutil.which("fluidsynth") is not None:
                    renderer_exe = Path(shutil.which("fluidsynth"))  # type: ignore[arg-type]
                    renderer_kind = "fluidsynth"

            # Build unique SF2 files per (archive, bank_index) and queue parallel multi-layer render jobs
            from tools.LovePlusAudioRender import (
                UnresolvedNaturalNoteWait,
                initial_soundfont_patch,
                resolve_zero_notes,
                subset_execution,
                track_loop_signature,
            )
            from tools.LovePlusRandomAudio import (
                DEFAULT_RANDOM_VARIANT_COUNT,
                build_random_audio_runtime_contract,
                stable_random_variant_seed,
            )

            sf2_cache: dict[tuple[str, int], tuple[Path, Path, str, SoundFont]] = {}
            cseq_cache: dict[tuple[str, int], tuple[Any, str, int]] = {}
            random_cseq_meta: dict[str, tuple[Any, int, list[str]]] = {}
            random_sf_meta: dict[str, tuple[SoundFont, int, str]] = {}
            random_contract_rows: list[dict[str, Any]] = []
            render_jobs: list[tuple[str, int, str, int, Path, Path, int, int, Path, tuple[float, float] | None]] = []

            for archive_name, idx, name, fid, entry_off, bank_idx in seq_tasks:
                arc = bcsar_archives[archive_name]
                if fid not in arc.files or arc.files[fid][:4] != b"CSEQ":
                    continue
                if (archive_name, fid) not in cseq_cache:
                    cseq_raw = arc.files[fid]
                    cseq_file = work / f"{archive_name}_f{fid}.bcseq"
                    cseq_file.write_bytes(cseq_raw)
                    cseq_cache[(archive_name, fid)] = (
                        read_bcseq(cseq_file),
                        hashlib.sha256(cseq_raw).hexdigest(),
                        len(cseq_raw),
                    )
                bcseq_obj, cseq_sha, cseq_size = cseq_cache[(archive_name, fid)]

                if (archive_name, bank_idx) not in sf2_cache:
                    sf2_raw = arc.build_bank_sf2(bank_idx)
                    sf2_sha = hashlib.sha256(sf2_raw).hexdigest()
                    sf2_path = sf2_dir / f"{sf2_sha}.sf2"
                    if not sf2_path.is_file():
                        sf2_path.write_bytes(sf2_raw)
                    sf = SoundFont(sf2_path)
                    # Also write portable SF2 copy for AVFoundation/synth compatibility
                    portable_sf2 = sf2_dir / f"portable_{sf2_sha}.sf2"
                    if not portable_sf2.is_file():
                        write_portable_soundfont(sf2_path, portable_sf2)
                    sf2_cache[(archive_name, bank_idx)] = (sf2_path, portable_sf2, sf2_sha, sf)
                raw_sf2_path, portable_sf2, sf2_sha, sf = sf2_cache[(archive_name, bank_idx)]

                try:
                    execution = execute_bcseq(
                        bcseq_obj,
                        entry_off,
                        natural_note_wait=soundfont_natural_note_wait(sf),
                    )
                except UnresolvedNaturalNoteWait:
                    seq_rows_meta.append({
                        "archive": archive_name,
                        "sound_index_zero_based": idx,
                        "name": name,
                        "status": "missing_soundfont_preset",
                    })
                    continue
                except Exception:
                    seq_rows_meta.append({
                        "archive": archive_name,
                        "sound_index_zero_based": idx,
                        "name": name,
                        "status": "missing_soundfont_preset",
                    })
                    continue

                if execution.random_value_count > 0:
                    # Export the exact raw SF2 whose sha256/sample_data_offset match random_audio_runtime_contract_v1.json
                    dst_sf2 = random_dir / "soundfonts" / f"{sf2_sha}.sf2"
                    if not dst_sf2.is_file():
                        dst_sf2.parent.mkdir(parents=True, exist_ok=True)
                        shutil.copy2(raw_sf2_path, dst_sf2)
                        random_sf2_written += 1
                    cseq_alias = f"bcsar/{archive_name}/file_{fid:04d}.bcseq"
                    if cseq_sha not in random_cseq_meta:
                        random_cseq_meta[cseq_sha] = (bcseq_obj, cseq_size, [cseq_alias])
                        random_bcseq_written += 1
                    else:
                        random_cseq_meta[cseq_sha][2].append(cseq_alias)
                    if sf2_sha not in random_sf_meta:
                        random_sf_meta[sf2_sha] = (
                            sf,
                            raw_sf2_path.stat().st_size,
                            f"bcsar/{archive_name}/bank_{bank_idx:04d}.sf2",
                        )
                    random_contract_rows.append({
                        "archive": archive_name,
                        "sound_index_zero_based": idx,
                        "name": name,
                        "bcseq_sha256": cseq_sha,
                        "bcseq_entry_offset": entry_off,
                        "soundfont_sha256": sf2_sha,
                        "seed_zero_random_value_count": execution.random_value_count,
                    })
                    seq_rows_meta.append({
                        "archive": archive_name,
                        "sound_index_zero_based": idx,
                        "name": name,
                        "status": "runtime_random_bcseq",
                        "bcseq_sha256": cseq_sha,
                        "soundfont_sha256": sf2_sha,
                    })

                    # Also queue the 4 bounded deterministic fallback variants (__random_variant_00..03_layerXX)
                    safe_nm = re.sub(r"[^A-Za-z0-9._-]+", "_", name)
                    nat_wait = soundfont_natural_note_wait(sf)
                    for variant_idx in range(DEFAULT_RANDOM_VARIANT_COUNT):
                        v_seed = stable_random_variant_seed(archive_name, idx, variant_idx)
                        v_exec = execute_bcseq(
                            bcseq_obj,
                            entry_off,
                            deterministic_seed=v_seed,
                            natural_note_wait=nat_wait,
                        )
                        v_zero, v_resolved, v_unresolved = resolve_zero_notes(v_exec, sf)
                        if v_unresolved:
                            continue
                        v_active = {
                            ev.track for ev in v_exec.events
                            if ev.kind == "note" and ev.values[1] > 0
                        }
                        if not v_active:
                            continue
                        v_groups: dict[tuple[int, int, str] | None, list[int]] = defaultdict(list)
                        v_sigs: dict[int, tuple[float, float, str] | None] = {}
                        for trk in v_exec.tracks:
                            if trk.track not in v_active:
                                continue
                            vsig = track_loop_signature(v_exec, trk, v_resolved)
                            v_sigs[trk.track] = vsig
                            vgkey = None if vsig is None else (round(vsig[0] * 1000), round(vsig[1] * 1000), vsig[2])
                            v_groups[vgkey].append(trk.track)
                        v_layer_out = 0
                        for _vgkey, v_tracks_list in sorted(
                            v_groups.items(), key=lambda item: (item[0] is None, item[0] or (0, 0, ""))
                        ):
                            v_tracks_t = tuple(sorted(v_tracks_list))
                            v_layer_exec = subset_execution(v_exec, v_tracks_t)
                            v_init_prog, v_init_bank = initial_soundfont_patch(sf, v_layer_exec)
                            v_midi_path = midi_dir / f"{archive_name}_{idx:04d}_{safe_nm}__rv{variant_idx:02d}_l{v_layer_out:02d}.mid"
                            v_midi_res = write_execution_midi(
                                v_layer_exec,
                                v_midi_path,
                                zero_note_duration_ticks={
                                    ev: dur for ev, dur in v_zero.items() if ev.track in v_tracks_t
                                },
                                program_patches={
                                    ev.values[0]: sf.portable_patch(ev.values[0])
                                    for ev in v_layer_exec.events
                                    if ev.kind == "program" and sf.portable_patch(ev.values[0]) is not None
                                },
                                initial_program_patch=(v_init_prog, v_init_bank),
                            )
                            if v_midi_res["track_count"] == 0:
                                v_midi_path.unlink(missing_ok=True)
                                continue
                            v_out_base = seq_dir / archive_name / (
                                f"{idx:04d}_{safe_nm}__random_variant_{variant_idx:02d}_layer{v_layer_out:02d}"
                            )
                            v_out_base.parent.mkdir(parents=True, exist_ok=True)
                            vsig0 = v_sigs[v_tracks_t[0]]
                            v_loop_ext = (float(vsig0[0]), float(vsig0[1])) if vsig0 is not None else None
                            render_jobs.append(
                                (
                                    archive_name,
                                    idx,
                                    f"{name}__random_variant_{variant_idx:02d}",
                                    v_layer_out,
                                    v_midi_path,
                                    portable_sf2,
                                    v_init_prog,
                                    v_init_bank,
                                    v_out_base,
                                    v_loop_ext,
                                )
                            )
                            v_layer_out += 1
                    continue

                has_notes = any(e.kind == "note" for e in execution.events)
                if not has_notes:
                    seq_rows_meta.append({
                        "archive": archive_name,
                        "sound_index_zero_based": idx,
                        "name": name,
                        "status": "intentional_silence",
                    })
                    continue

                # Group active tracks by loop signature -> multi-layer (_layer00..02) + .intro.ogg / .loop.ogg parity!
                zero_durations, resolved, unresolved = resolve_zero_notes(execution, sf)
                if unresolved:
                    seq_rows_meta.append({
                        "archive": archive_name,
                        "sound_index_zero_based": idx,
                        "name": name,
                        "status": "missing_soundfont_preset",
                    })
                    continue

                active_tracks = {
                    ev.track for ev in execution.events
                    if ev.kind == "note" and ev.values[1] > 0
                }
                if not active_tracks:
                    seq_rows_meta.append({
                        "archive": archive_name,
                        "sound_index_zero_based": idx,
                        "name": name,
                        "status": "intentional_silence",
                    })
                    continue

                groups_map: dict[tuple[int, int, str] | None, list[int]] = defaultdict(list)
                signatures: dict[int, tuple[float, float, str] | None] = {}
                for track in execution.tracks:
                    if track.track not in active_tracks:
                        continue
                    sig = track_loop_signature(execution, track, resolved)
                    signatures[track.track] = sig
                    gkey = None if sig is None else (round(sig[0] * 1000), round(sig[1] * 1000), sig[2])
                    groups_map[gkey].append(track.track)

                safe_nm = re.sub(r"[^A-Za-z0-9._-]+", "_", name)
                for layer_idx, (_gkey, tracks_list) in enumerate(
                    sorted(groups_map.items(), key=lambda item: (item[0] is None, item[0] or (0, 0, "")))
                ):
                    tracks_t = tuple(sorted(tracks_list))
                    layer_exec = subset_execution(execution, tracks_t)
                    init_prog, init_bank = initial_soundfont_patch(sf, layer_exec)
                    midi_path = midi_dir / f"{archive_name}_{idx:04d}_{safe_nm}_layer{layer_idx:02d}.mid"
                    write_execution_midi(
                        layer_exec,
                        midi_path,
                        zero_note_duration_ticks={
                            ev: dur for ev, dur in zero_durations.items() if ev.track in tracks_t
                        },
                        program_patches={
                            ev.values[0]: sf.portable_patch(ev.values[0])
                            for ev in layer_exec.events
                            if ev.kind == "program" and sf.portable_patch(ev.values[0]) is not None
                        },
                        initial_program_patch=(init_prog, init_bank),
                    )
                    out_base = seq_dir / archive_name / f"{idx:04d}_{safe_nm}_layer{layer_idx:02d}"
                    out_base.parent.mkdir(parents=True, exist_ok=True)
                    sig0 = signatures[tracks_t[0]]
                    loop_ext = (float(sig0[0]), float(sig0[1])) if sig0 is not None else None
                    render_jobs.append(
                        (archive_name, idx, name, layer_idx, midi_path, portable_sf2, init_prog, init_bank, out_base, loop_ext)
                    )

            def _render_seq_job(
                job: tuple[str, int, str, int, Path, Path, int, int, Path, tuple[float, float] | None],
            ) -> dict[str, Any]:
                if is_cancelled is not None and is_cancelled():
                    raise InterruptedError("构建已取消")
                archive_name, idx, name, layer_idx, midi_path, portable_sf2, init_prog, init_bank, out_base, loop_ext = job
                expected_seq_targets: list[tuple[Path, float, float | None]] = []
                if loop_ext is not None and loop_ext[1] > loop_ext[0]:
                    start_s, end_s = loop_ext
                    if start_s > 0.0005:
                        expected_seq_targets.append((out_base.with_suffix(".intro.ogg"), 0.0, start_s))
                    expected_seq_targets.append((out_base.with_suffix(".loop.ogg"), start_s, end_s))
                else:
                    expected_seq_targets.append((out_base.with_suffix(".ogg"), 0.0, None))

                if resume and all(p.is_file() and p.stat().st_size > 0 for p, _, _ in expected_seq_targets):
                    written_paths = [p.relative_to(output).as_posix() for p, _, _ in expected_seq_targets]
                    return {
                        "archive": archive_name,
                        "sound_index_zero_based": idx,
                        "name": name,
                        "layer_index": layer_idx,
                        "status": "rendered",
                        "renderer": renderer_kind,
                        "paths": written_paths,
                        "assetsWritten": len(written_paths),
                    }

                wav_tmp = work / f"seq_{archive_name}_{out_base.name}.wav"
                tail_sec = 0.0 if loop_ext is not None else 0.25
                tail_str = "0" if loop_ext is not None else "0.25"
                try:
                    if renderer_kind == "avfoundation" and renderer_exe is not None:
                        res = subprocess.run(
                            [str(renderer_exe), str(midi_path), str(portable_sf2), str(wav_tmp), tail_str, str(init_prog), str(init_bank)],
                            capture_output=True,
                            text=True,
                        )
                        if res.returncode != 0:
                            err_msg = (res.stderr or res.stdout).strip()
                            if "contains no notes" in err_msg or "unsupported" in err_msg.lower():
                                return {
                                    "archive": archive_name,
                                    "sound_index_zero_based": idx,
                                    "name": name,
                                    "layer_index": layer_idx,
                                    "status": "intentional_silence",
                                    "reason": err_msg,
                                    "assetsWritten": 0,
                                }
                            raise RuntimeError(f"LovePlusMidiRenderer failed for {name}: {err_msg}")
                    elif renderer_kind == "fluidsynth" and renderer_exe is not None:
                        res = subprocess.run(
                            [str(renderer_exe), "-ni", "-F", str(wav_tmp), "-r", "44100", str(portable_sf2), str(midi_path)],
                            capture_output=True,
                            text=True,
                        )
                        if res.returncode != 0:
                            raise RuntimeError(f"fluidsynth failed for {name}: {(res.stderr or res.stdout).strip()}")
                    else:
                        render_midi_sf2_numpy(
                            portable_sf2,
                            midi_path,
                            wav_tmp,
                            initial_program=init_prog,
                            initial_bank=init_bank,
                            tail_seconds=tail_sec,
                        )

                    written_paths = []
                    job_serial = (idx + 1) * 32 + layer_idx + 1
                    for dst_p, st_s, end_s in expected_seq_targets:
                        if is_cancelled is not None and is_cancelled():
                            raise InterruptedError("构建已取消")
                        _encode_vorbis_atomic(wav_tmp, dst_p, st_s, end_s, serial_offset=job_serial)
                        written_paths.append(dst_p.relative_to(output).as_posix())
                    return {
                        "archive": archive_name,
                        "sound_index_zero_based": idx,
                        "name": name,
                        "layer_index": layer_idx,
                        "status": "rendered",
                        "renderer": renderer_kind,
                        "paths": written_paths,
                        "assetsWritten": len(written_paths),
                    }
                finally:
                    wav_tmp.unlink(missing_ok=True)

            if random_contract_rows:
                random_contract_doc = build_random_audio_runtime_contract(
                    random_contract_rows,
                    cseq_by_hash=random_cseq_meta,
                    sf_by_hash=random_sf_meta,
                    strict_corpus_totals=(limit is None),
                )
                contract_path = random_dir / "random_audio_runtime_contract_v1.json"
                contract_path.parent.mkdir(parents=True, exist_ok=True)
                contract_tmp = contract_path.with_suffix(".json.tmp")
                contract_tmp.write_text(
                    json.dumps(random_contract_doc, ensure_ascii=False, separators=(",", ":")) + "\n",
                    encoding="utf-8",
                )
                contract_tmp.replace(contract_path)

            if render_jobs:
                total_seq_jobs = max(1, len(render_jobs))
                with concurrent.futures.ThreadPoolExecutor(max_workers=max(1, workers)) as pool:
                    for done_q, row in enumerate(pool.map(_render_seq_job, render_jobs), 1):
                        seq_assets_written += int(row.get("assetsWritten", 0))
                        seq_rows_meta.append(row)
                        if on_progress is not None and (done_q % 16 == 0 or done_q == len(render_jobs)):
                            on_progress(
                                0.25 + 0.75 * (done_q / total_seq_jobs),
                                f"正在合成序列音乐与随机音效 ({done_q:,} / {len(render_jobs):,})…",
                            )

        _write_json(
            output / "audio/rom_audio_rebuild_report.json",
            {
                "schema": "loveplus-rom-audio-rebuild-v1",
                "streams": len(stream_rows_meta),
                "streamAssets": stream_assets_written,
                "sequencesProcessed": len(seq_rows_meta),
                "sequenceAssets": seq_assets_written,
                "randomSf2": random_sf2_written,
                "randomBcseq": random_bcseq_written,
                "randomRows": [
                    {
                        "archive": r["archive"],
                        "sound_index_zero_based": r["sound_index_zero_based"],
                        "soundfont_sha256": r["soundfont_sha256"],
                    }
                    for r in seq_rows_meta
                    if r.get("status") == "runtime_random_bcseq" and "soundfont_sha256" in r
                ],
            },
        )

    return {
        "group": "audio-bgm",
        "streams": len(stream_rows_meta),
        "streamAssets": stream_assets_written,
        "sequencesProcessed": len(seq_rows_meta),
        "sequenceAssets": seq_assets_written,
        "randomSf2": random_sf2_written,
        "randomBcseq": random_bcseq_written,
        "output": str(output),
    }


# ---------------------------------------------------------------------------
# Group 3: scenarios-data (pure-Python DBIN2+SBN2 -> LPSD + Scenario IR + NativeLipSync)
# ---------------------------------------------------------------------------

def _build_scene_from_raw(
    bank: str,
    name: str,
    raw_dbin: bytes,
    sbn: Sbn2File | None,
    voice_count: int,
) -> tuple[dict[str, Any], Counter[str]]:
    """Compile one DBIN2 + optional SBN2 directly into a loveplus-scene-data-v1 scene dict (no XML)."""
    dbin = DbinFile.parse(raw_dbin)
    if sbn is not None and len(sbn.objects) != len(dbin.objects):
        raise ValueError(f"SBN2/DBIN2 object count mismatch for {bank}/{name}: {len(sbn.objects)} vs {len(dbin.objects)}")

    sid = scene_id(bank, name)
    stats: Counter[str] = Counter()
    stats["scenes"] = 1
    stats["paired_scenes" if sbn is not None else "unpaired_scenes"] = 1
    objects: list[dict[str, Any]] = []

    for entry_index, obj in enumerate(dbin.objects):
        oid = object_id(sid, entry_index)
        texts = [
            {
                "id": text_id(oid, idx),
                "index": idx,
                "value": t.value,
                "native_utf8_base64": base64.b64encode(t.encoded).decode("ascii"),
                "native_utf8_byte_length": len(t.encoded),
                "native_sdl_offset": t.offset,
            }
            for idx, t in enumerate(obj.texts)
        ]
        records: list[dict[str, Any]] = []
        for rec_index, rec in enumerate(obj.records):
            rid = data_record_id(oid, rec_index)
            raw_v0, raw_v1 = rec.value0, rec.value1
            record_type = raw_v0 >> 14
            primary_text_index = raw_v0 & 0x3FFF
            normalized: dict[str, Any] = {
                "id": rid,
                "index": rec_index,
                "record_type": record_type,
                "raw_value0": raw_v0,
                "raw_value1": raw_v1,
                "values": [],
            }
            if record_type == 9:
                dialogue_index = raw_v1 >> 16
                normalized.update({
                    "kind": "dialogue",
                    "kind_evidence": "verified_by_complete_corpus_and_voice_mapping",
                    "speaker_text_id": text_id(oid, primary_text_index),
                    "speaker_text_index": primary_text_index,
                    "dialogue_text_id": text_id(oid, dialogue_index),
                    "dialogue_text_index": dialogue_index,
                    "dialogue_flags": raw_v1 & 0xFFFF,
                })
                stats["dialogue_records"] += 1
            elif record_type == 4:
                normalized.update({
                    "kind": "choice_option",
                    "kind_evidence": "high-confidence_from_text_and_link_patterns",
                    "option_text_id": text_id(oid, primary_text_index),
                    "option_text_index": primary_text_index,
                    "raw_next_or_flags": raw_v1,
                    "next_token_type_candidate": raw_v1 >> 14,
                    "next_text_index_candidate": raw_v1 & 0x3FFF,
                })
                stats["choice_option_records"] += 1
            else:
                raise ValueError(f"Unexpected DBIN2 record type {record_type} in {rid}")

            for v_idx, (first, second) in enumerate(rec.voices):
                nv: dict[str, Any] = {
                    "id": value_id(rid, v_idx),
                    "index": v_idx,
                    "raw_value0": first,
                    "raw_value1": second,
                }
                if 0 <= first < voice_count:
                    nv["voice"] = {
                        "voice_id": first,
                        "timing_value": second,
                        "wav": voice_wav_path(first),
                        "evidence": "direct_valid_siren_id",
                    }
                    stats["voice_references"] += 1
                else:
                    nv["voice"] = None
                    stats["non_voice_value_pairs"] += 1
                normalized["values"].append(nv)
                stats["value_pairs"] += 1
            records.append(normalized)
            stats["records"] += 1

        scenario = None
        if sbn is not None:
            sob2 = sbn.objects[entry_index]
            scenario = {
                "container": f"scripts/{bank}/{name}.sbin2",
                "object_index": entry_index,
                "scenario_ir_object_id": oid,
                "entry_selectors": [ep.selector for ep in sob2.entry_points],
                "instruction_count": len(sob2.instructions),
            }
        objects.append({
            "id": oid,
            "index": entry_index,
            "dbin_unknown0": obj.unknown0,
            "dbin_unknown1": obj.unknown1,
            "sdl_key": obj.key,
            "scenario": scenario,
            "texts": texts,
            "records": records,
        })
        stats["objects"] += 1
        stats["paired_objects" if scenario is not None else "unpaired_objects"] += 1
        stats["texts"] += len(texts)

    scene = {
        "schema": SCENE_SCHEMA,
        "id": sid,
        "bank": bank,
        "name": name,
        "pairing_status": "paired" if sbn is not None else "unpaired_data_only",
        "source": {
            "dbin_binary_sha256": dbin.sha256,
            "dbin_binary_format": "DBN2/SDL2",
            "sbin2": None if sbn is None else f"scripts/{bank}/{name}.sbin2",
        },
        "dbin_key": dbin.key,
        "dbin_declared_entry_count": dbin.unknown,
        "objects": objects,
    }
    return scene, stats


def rebuild_scenarios_data(
    rom: Path,
    output: Path,
    *,
    patch: Path | None = None,
    limit: int | None = None,
) -> dict[str, Any]:
    """Rebuild SceneData LPSD pack, Scenario IR bank, readable scripts, and NativeLipSync directly from 3DS ROM."""
    output.mkdir(parents=True, exist_ok=True)
    scene_dir = output / "scene-data"
    stream_scene_dir = output / "streaming/LovePlusDemo/Scenario"
    scenarios_dir = output / "scenarios/script"
    readable_dir = output / "readable/script"
    native_dir = output / "native"
    for d in (scene_dir, stream_scene_dir, scenarios_dir, readable_dir, native_dir):
        d.mkdir(parents=True, exist_ok=True)

    with RomImage(rom, patch) as img:
        # 1) Determine voice count directly from Siren14voice.bin
        with tempfile.TemporaryDirectory(prefix="lp-scen-") as tmp_root:
            vidx_path = Path(tmp_root) / "Siren14voice.bin"
            vidx_path.write_bytes(img.read_romfs_bytes(ROMFS_VOICE_INDEX))
            vbank_size = img.romfs_size(ROMFS_VOICE_BANK)
            voice_count = len(read_index(vidx_path, vbank_size))

        # 2) Build bit-exact NativeLipSync.bytes (pure Python, 0 Unicorn!)
        lip0 = img.read_romfs_bytes("SystemData/Lipsync/lipsync_jpn.lip")
        lip1 = img.read_romfs_bytes("SystemData/Lipsync/lipsync_jpn_ex.lip")
        lipsync_bytes = build_native_lipsync_bytes(lip0, lip1)
        lipsync_path = native_dir / "NativeLipSync.bytes"
        lipsync_path.write_bytes(lipsync_bytes)

        # 3) Discover all script/bin/{NLP_01,NLP_02,script}/*.dbin2 & *.sbin2 directly from RomFS (skip macOS AppleDouble ._*)
        romfs = img.list_romfs_files()
        scene_banks: list[tuple[str, str]] = []
        sbin_by_bank: dict[str, set[str]] = {}
        for p in romfs:
            if not p.startswith("script/bin/") or Path(p).name.startswith("._"):
                continue
            parts = p.split("/")
            if len(parts) != 4:
                continue
            bank, fname = parts[2], parts[3]
            if bank not in ("NLP_01", "NLP_02", "script"):
                continue
            if fname.endswith(".dbin2"):
                scene_banks.append((bank, fname[:-6]))
            elif fname.endswith(".sbin2"):
                sbin_by_bank.setdefault(bank, set()).add(fname[:-6])
        scene_banks.sort()
        if limit is not None:
            # Keep script bank entries first when limiting for smoke tests
            script_only = [pair for pair in scene_banks if pair[0] == "script"][:limit]
            other_banks = [pair for pair in scene_banks if pair[0] != "script"][:limit]
            scene_banks = sorted(script_only + other_banks)

        # 4) Compile LPSD SceneData pack (all 3 banks) + Scenario IR (.scenario.json.gz) + readable (.galgame.txt.gz)
        pack_path = scene_dir / "loveplus_scene_data_v1.pack"
        index_entries: list[dict[str, Any]] = []
        catalog_entries: list[dict[str, Any]] = []
        totals: Counter[str] = Counter()
        ir_count = 0

        with pack_path.open("wb") as pack, tempfile.TemporaryDirectory(prefix="lp-sbn-") as sbn_tmp:
            sbn_tmp_dir = Path(sbn_tmp)
            pack.write(SCENE_PACK_HEADER.pack(SCENE_PACK_MAGIC, SCENE_PACK_VERSION, len(scene_banks)))
            for bank, stem in scene_banks:
                raw_dbin = img.read_romfs_bytes(f"script/bin/{bank}/{stem}.dbin2")
                sbn_file = None
                sbn_path = None
                if stem in sbin_by_bank.get(bank, ()):
                    sbn_path = sbn_tmp_dir / f"{bank}_{stem}.sbin2"
                    sbn_path.write_bytes(img.read_romfs_bytes(f"script/bin/{bank}/{stem}.sbin2"))
                    sbn_file = Sbn2File.read(sbn_path)
                scene, stats = _build_scene_from_raw(bank, stem, raw_dbin, sbn_file, voice_count)
                totals.update(stats)
                payload = canonical_bytes(scene)
                compressed = zlib.compress(payload, level=6)
                pack.write(SCENE_RECORD_HEADER.pack(len(compressed), len(payload)))
                offset = pack.tell()
                pack.write(compressed)
                index_entries.append({
                    "scene_id": scene["id"],
                    "bank": bank,
                    "name": stem,
                    "pairing_status": scene["pairing_status"],
                    "object_count": len(scene["objects"]),
                    "offset": offset,
                    "length": len(compressed),
                    "uncompressed_length": len(payload),
                    "sha256": sha256_bytes(payload),
                })

                # Disassemble script/ bank SBN2 -> Scenario IR JSON (.scenario.json.gz) & readable (.galgame.txt.gz)
                if bank == "script" and sbn_file is not None and sbn_path is not None:
                    ir_doc = scenario_ir_document(
                        Path(f"script/bin/script/{stem}.sbin2"),
                        "SBN2",
                        list(zip(sbn_file.objects, sbn_file.records)),
                    )
                    ir_bytes = json.dumps(ir_doc, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
                    _write_gzip(scenarios_dir / f"{stem}.scenario.json.gz", ir_bytes)
                    if stem in OPENING_SCRIPTS:
                        (output / "scenarios" / f"script_{stem}.scenario.json").write_bytes(ir_bytes)
                        (stream_scene_dir / f"script_{stem}.scenario.json").write_bytes(ir_bytes)
                    if stem == "p050":
                        (stream_scene_dir / "script_p050.scenario.json").write_bytes(ir_bytes)
                    if stem in STORY_FLOW_SCRIPT_OBJECTS:
                        for obj_idx, mirror_stream in STORY_FLOW_SCRIPT_OBJECTS[stem]:
                            if 0 <= obj_idx < len(sbn_file.objects):
                                sub_doc = scenario_ir_document(
                                    Path(f"script/bin/script/{stem}.sbin2"),
                                    "SBN2",
                                    [(sbn_file.objects[obj_idx], sbn_file.records[obj_idx])],
                                )
                                sub_bytes = json.dumps(sub_doc, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
                                fname = f"script_{stem}_object{obj_idx}.scenario.json"
                                (output / "scenarios" / fname).write_bytes(sub_bytes)
                                if mirror_stream:
                                    (stream_scene_dir / fname).write_bytes(sub_bytes)
                    # Build lightweight readable text directly from scene dialogue texts
                    lines = [f"# {scene['id']} ({len(scene['objects'])} objects)"]
                    for obj in scene["objects"]:
                        lines.append(f"## object:{obj['index']:04d}")
                        for t in obj["texts"]:
                            lines.append(f"[{t['index']:03d}] {t['value']}")
                    readable_bytes = ("\n".join(lines) + "\n").encode("utf-8")
                    _write_gzip(readable_dir / f"{stem}.galgame.txt.gz", readable_bytes)
                    if stem in OPENING_READABLE:
                        (readable_dir / f"{stem}.galgame.txt").write_bytes(readable_bytes)

                    route_keys = sorted(
                        f"0x{((int(o['route']['dispatch_route_high']) << 32) | int(o['route']['dispatch_route_low'])):016x}"
                        for o in ir_doc.get("objects", [])
                        if o is not None and o.get("route") is not None
                    )
                    first_obj = next((o for o in ir_doc.get("objects", []) if o is not None), None)
                    first_ep = first_obj["entry_points"][0]["selector"] if first_obj and first_obj.get("entry_points") else 0
                    catalog_entries.append({
                        "id": f"script/{stem}",
                        "title": f"{stem}.sbin2",
                        "bank": "script",
                        "script": stem,
                        "packageId": "scenario-script-bank-all",
                        "fileId": f"script-{stem}",
                        "sceneId": scene["id"],
                        "readablePackageId": "scenario-readable-script-bank-all",
                        "readableFileId": f"script-readable-{stem}",
                        "defaultObjectIndex": int(first_obj["index"]) if first_obj else 0,
                        "defaultEntrySelector": int(first_ep),
                        "routeKeys": route_keys,
                        "dependencies": [],
                    })
                    ir_count += 1

        index_doc = {
            "schema": SCENE_INDEX_SCHEMA,
            "pack": pack_path.name,
            "pack_sha256": _sha256_file(pack_path),
            "scene_count": len(index_entries),
            "entries": index_entries,
        }
        index_path = scene_dir / "scene_data_index_v1.json"
        _write_json(index_path, index_doc)
        # Mirror SceneData into streaming/LovePlusDemo/Scenario/ for legacy StreamingPath callers
        shutil.copy2(pack_path, stream_scene_dir / pack_path.name)
        shutil.copy2(index_path, stream_scene_dir / index_path.name)

        # Emit single-object NLP_01 story-flow scenarios (t001, t117) needed by LovePlusDemoStoryFlow
        with tempfile.TemporaryDirectory(prefix="lp-nlp01-") as nlp_tmp_dir:
            work = Path(nlp_tmp_dir)
            for nlp_stem, obj_indices in STORY_FLOW_NLP01_OBJECTS.items():
                nlp_rel = f"script/bin/NLP_01/{nlp_stem}.sbin2"
                if nlp_rel in romfs:
                    nlp_tmp = work / f"nlp01_{nlp_stem}.sbin2"
                    nlp_tmp.write_bytes(img.read_romfs_bytes(nlp_rel))
                    nlp_sbn = Sbn2File.read(nlp_tmp)
                    for obj_idx in obj_indices:
                        if 0 <= obj_idx < len(nlp_sbn.objects):
                            sub_doc = scenario_ir_document(
                                Path(nlp_rel),
                                "SBN2",
                                [(nlp_sbn.objects[obj_idx], nlp_sbn.records[obj_idx])],
                            )
                            sub_bytes = json.dumps(sub_doc, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
                            (stream_scene_dir / f"NLP_01_{nlp_stem}_object{obj_idx}.scenario.json").write_bytes(sub_bytes)

        # Emit lightweight SceneData schema/validation summaries in streaming/
        _write_json(
            stream_scene_dir / "scene_data_schema_v1.json",
            {
                "schema": "loveplus-scene-data-schema-v1",
                "scene_schema": SCENE_SCHEMA,
                "pack": pack_path.name,
                "totals": dict(totals),
                "voice_catalog_count": voice_count,
            },
        )
        _write_json(
            stream_scene_dir / "scene_data_validation_v1.json",
            {
                "schema": "loveplus-scene-data-validation-v1",
                "scene_schema": SCENE_SCHEMA,
                "pack_sha256": index_doc["pack_sha256"],
                "totals": dict(totals),
            },
        )

        _write_json(
            output / "scenarios/catalog.json",
            {
                "schema": "loveplus-scenario-player-catalog-v1",
                "catalogVersion": "script-bank-all-v1",
                "entries": catalog_entries,
            },
        )

        # 5) Extract BLZ-decompressed code.bin & verify localized TRB + generate CapsuleGallery catalog (0 Unicorn!)
        code_bytes = img.read_code_bin()
        trb_path_rom = "SystemData/TextResource/textresource_jpn.trb"
        trb_bytes = img.read_romfs_bytes(trb_path_rom)
        capsule_count = 0
        proof_path = Path(__file__).resolve().parent / "data/capsule_gallery_native.json"
        if proof_path.is_file():
            from tools.LovePlusToken64Contract import Sbn2File as Token64Sbn2File

            CAPSULE_SCHEMA = "loveplus-capsule-gallery-catalog-v1"

            def _read_code_words(buf: bytes, vaddr: int, count: int, fmt: str = "I") -> tuple[int, ...]:
                return struct.unpack_from(f"<{count}{fmt}", buf, vaddr - 0x00100000)

            class _TrbMainText:
                def __init__(self, data: bytes) -> None:
                    self.chunks: dict[bytes, bytes] = {}
                    cursor = 0
                    while cursor + 8 <= len(data):
                        tag, length = struct.unpack_from("<4sI", data, cursor)
                        end = cursor + 8 + length
                        if end > len(data):
                            raise ValueError("Truncated TRB chunk")
                        self.chunks[tag] = data[cursor + 8 : end]
                        cursor = end
                        if tag == b"INDX":
                            break
                    if not {b"INDX", b"STRI", b"STRB", b"CDEI", b"CDEB"} <= self.chunks.keys():
                        raise ValueError("Missing main TRB chunks")

                def decode(self, string_id: int) -> str:
                    offset, _, flag = struct.unpack_from("<IHH", self.chunks[b"STRI"], string_id * 8)
                    if flag == 2:
                        return ""
                    pool = self.chunks[b"STRB"]
                    if flag == 1:
                        return pool[offset : pool.index(0, offset)].decode("utf-8")
                    if flag != 0:
                        raise ValueError("Unknown text encoding")
                    out_chars: list[str] = []
                    cdei = self.chunks[b"CDEI"]
                    cdeb = self.chunks[b"CDEB"]
                    while pool[offset]:
                        code = pool[offset]
                        offset += 1
                        if code & 128:
                            code = ((code & 127) << 8) | pool[offset]
                            offset += 1
                        (glyph,) = struct.unpack_from("<H", cdei, code * 2)
                        out_chars.append(cdeb[glyph : cdeb.index(0, glyph)].decode("utf-8"))
                    return "".join(out_chars)

                def table(self, category: int) -> list[str]:
                    index = self.chunks[b"INDX"]
                    (group,) = struct.unpack_from("<I", index, (category >> 8) * 4)
                    if not group:
                        raise ValueError("Absent text group")
                    (count,) = struct.unpack_from("<I", index, group)
                    low = category & 255
                    if low >= count:
                        raise ValueError("Absent text table")
                    (relative,) = struct.unpack_from("<I", index, group + 4 + low * 4)
                    tbl = group + relative
                    (length,) = struct.unpack_from("<I", index, tbl)
                    ids = struct.unpack_from("<" + "H" * length, index, tbl + 4)
                    return [self.decode(i) for i in ids]

            proof = json.loads(proof_path.read_text(encoding="utf-8"))
            hidden = {(row["girl"], row["index"]): row["hidden"] for row in proof["rows"]}
            with tempfile.TemporaryDirectory(prefix="lp-caps-") as cap_tmp:
                cap_scripts = Path(cap_tmp)
                all_sbn = [
                    p for p in romfs
                    if p.startswith("script/bin/script/")
                    and p.endswith(".sbin2")
                    and not Path(p).name.startswith("._")
                ]
                for sp in all_sbn:
                    fn = Path(sp).name
                    if not (cap_scripts / fn).exists():
                        (cap_scripts / fn).write_bytes(img.read_romfs_bytes(sp))

                # Verify the CapsuleGallery data tables in code.bin (supports both JP Rev.00 and pre-patched CN ROMs)
                pointers = _read_code_words(code_bytes, 0x8a6620 + 9 * 4, 3)
                categories = _read_code_words(code_bytes, 0x7be30c + 9 * 2, 3, "H")
                starts = _read_code_words(code_bytes, 0x7be2dc + 9 * 4, 3)
                if pointers != (0x7d2cc0, 0x7d2df8, 0x7d2f48) or categories != (38924, 38925, 38926) or starts != (0, 0, 0):
                    raise ValueError("Capsule gallery table metadata in code.bin does not match verified LovePlus+ offsets")
                text_tbl = _TrbMainText(trb_bytes)
                cap_entries: list[dict[str, Any]] = []
                cap_banks: dict[str, Any] = {}
                for girl, (prefix, count, history_address) in enumerate(zip(("t", "k", "a"), (39, 42, 42), (0x7ac768, 0x7ac804, 0x7ac8ac))):
                    titles = text_tbl.table(categories[girl])
                    if len(titles) != starts[girl] + count:
                        raise ValueError("Capsule title count disagrees with original directory")
                    tokens = _read_code_words(code_bytes, pointers[girl], count, "Q")
                    histories = _read_code_words(code_bytes, history_address, count)
                    for index, (token, history) in enumerate(zip(tokens, histories)):
                        owner = prefix + f"{(token >> 40) & 0xffff:03d}"
                        if owner not in cap_banks:
                            cap_banks[owner] = Token64Sbn2File.read(cap_scripts / (owner + ".sbin2"))
                        bank = cap_banks[owner]
                        matches = [rec for rec in bank.records if rec.dispatch_token(0) == token & ~0xffff]
                        if len(matches) != 1:
                            raise ValueError(f"Nonunique Capsule route: {token:016x}")
                        obj = matches[0].index
                        if token & 0xffff not in {ep.selector for ep in bank.objects[obj].entry_points}:
                            raise ValueError(f"Missing Capsule selector: {token:016x}")
                        cap_entries.append({
                            "id": f"capsule:{girl}:{index}",
                            "heroine": girl,
                            "index": index,
                            "title": titles[starts[girl] + index],
                            "token": f"{token:016x}",
                            "scriptOwner": owner,
                            "objectIndex": obj,
                            "entrySelector": token & 0xffff,
                            "unlockHistoryId": f"{history:08x}",
                            "hidden": bool(int(hidden[(girl, index)])),
                        })
                from tools.LovePlusRomDerivedBuilders import canonical_code_sha256

                cap_doc = {
                    "schema": CAPSULE_SCHEMA,
                    "nativeMode": 3,
                    "sourceCodeSha256": canonical_code_sha256(code_bytes),
                    "sourceTextSha256": hashlib.sha256(trb_bytes).hexdigest(),
                    "entries": cap_entries,
                }
                _write_json(native_dir / "CapsuleGallery_catalog.json", cap_doc)
                capsule_count = len(cap_entries)

    return {
        "group": "scenarios-data",
        "scenes": len(index_entries),
        "scenarioIr": ir_count,
        "dialogueRecords": totals["dialogue_records"],
        "choiceRecords": totals["choice_option_records"],
        "voiceReferences": totals["voice_references"],
        "lipsyncBytes": len(lipsync_bytes),
        "lipsyncSha256": hashlib.sha256(lipsync_bytes).hexdigest(),
        "capsuleEntries": capsule_count,
        "codeBinSha256": hashlib.sha256(code_bytes).hexdigest(),
        "output": str(output),
    }


# ---------------------------------------------------------------------------
# Group 4: models-anim (raw img.bin MOT/MANM/BONE -> LPAP + face_layers + NLP models)
# ---------------------------------------------------------------------------

def rebuild_models_anim(
    rom: Path,
    output: Path,
    *,
    patch: Path | None = None,
    limit: int | None = None,
    models_limit: int | None = None,
    workers: int = 4,
    compress: bool = True,
) -> dict[str, Any]:
    """Rebuild compressed loveplus_animations.lpap, reference skeletons, face_layers, and pure-Python NLP GLB model-assets.pack directly from 3DS img.bin."""
    import tools.LovePlusAnimationCatalog as anim_cat_mod
    import tools.LovePlusAnimationPack as anim_pack_mod
    from tools.LovePlusModelCatalog import classify_name as classify_model_name
    from tools.LovePlusNlpModelParser import export_nlp_package_to_glb, parse_mdl_meshname_ids

    output.mkdir(parents=True, exist_ok=True)
    perf_dir = output / "performance/all"
    skel_dir = perf_dir / "skeletons"
    face_dir = output / "models/face_layers"
    model_rt_dir = output / "models/runtime/all"
    dyn_bg_dir = output / "backgrounds/dynamic"
    for d in (perf_dir, skel_dir, face_dir, model_rt_dir, dyn_bg_dir):
        d.mkdir(parents=True, exist_ok=True)

    with RomImage(rom, patch) as img, tempfile.TemporaryDirectory(prefix="lp-anim-") as tmp_root:
        work = Path(tmp_root)
        arc = img.open_img_bin(prefer_patch=False)

        # 1) Extract .mot, .manm, and .bone from img.bin into one unified temp tree
        anim_src = work / "img_extracted"
        anim_src.mkdir()
        mot_count = 0
        manm_count = 0
        bone_count = 0
        smes_targets: list[tuple[int, str]] = []

        for g in range(arc.package_count):
            pkg_name = f"Package_{g:05d}"
            entries = arc.files(g)
            for fn in sorted(entries):
                if fn.endswith(".mot"):
                    if limit is not None and mot_count >= limit:
                        continue
                    dst = anim_src / pkg_name / fn
                    dst.parent.mkdir(parents=True, exist_ok=True)
                    dst.write_bytes(arc.read(g, fn))
                    mot_count += 1
                elif fn.endswith(".manm"):
                    dst = anim_src / pkg_name / fn
                    dst.parent.mkdir(parents=True, exist_ok=True)
                    dst.write_bytes(arc.read(g, fn))
                    manm_count += 1
                elif fn.endswith(".bone"):
                    if limit is not None and fn not in ("m_face.bone", "n_face.bone", "r_face.bone") and bone_count >= limit:
                        continue
                    dst = anim_src / pkg_name / fn
                    dst.parent.mkdir(parents=True, exist_ok=True)
                    dst.write_bytes(arc.read(g, fn))
                    bone_count += 1
                elif fn.endswith(".smes"):
                    smes_targets.append((g, fn[:-5]))

        def _find_pkg_with_file(hint_pkg: int, filename: str) -> int | None:
            if 0 <= hint_pkg < arc.package_count and filename in arc.files(hint_pkg):
                return hint_pkg
            for g in range(arc.package_count):
                if filename in arc.files(g):
                    return g
            return None

        # 2) Write reference character skeletons (supports both JP img.bin and shifted CHN img.bin indices)
        ref_skeletons = {
            "manaka.bone": (236, "m_face.bone"),
            "nene.bone": (896, "n_face.bone"),
            "rinko.bone": (1511, "r_face.bone"),
        }
        for out_name, (hint_pkg, src_name) in ref_skeletons.items():
            pkg_id = _find_pkg_with_file(hint_pkg, src_name)
            if pkg_id is not None:
                (skel_dir / out_name).write_bytes(arc.read(pkg_id, src_name))

        # 3) Extract models/face_layers/*.png directly from TEXI pairs!
        face_layer_specs = (
            (236, "Textures__m_eye_uru.texi", "m_eye_uru.png"),
            (236, "Textures__m_eye_light.texi", "m_eye_light.png"),
            (236, "Textures__m_face_02.texi", "m_face_02.png"),
            (1511, "Textures__r_eye_uru.texi", "r_eye_uru.png"),
            (1511, "Textures__r_eye_light.texi", "r_eye_light.png"),
            (1511, "Textures__r_face_02.texi", "r_face_02.png"),
            (896, "Textures__n_eye_uru.texi", "n_eye_uru.png"),
            (896, "Textures__n_eye_light.texi", "n_eye_light.png"),
            (896, "Textures__n_face_02.texi", "n_face_02.png"),
        )
        face_layers_written = 0
        for hint_pkg, texi_name, png_name in face_layer_specs:
            pkg_id = _find_pkg_with_file(hint_pkg, texi_name)
            if pkg_id is None:
                continue
            try:
                meta_b, tex_b = arc.read_texi_pair(pkg_id, texi_name)
                img_rgba = decode_texi(meta_b, tex_b)
                (face_dir / png_name).write_bytes(image_to_png_bytes(img_rgba))
                face_layers_written += 1
            except KeyError:
                pass

        # 4) Export pure-Python NLP GLBs -> Deflate-compressed model-assets.pack (LOVEPLUS_MODEL_PACK_V2\n) + dynamic backgrounds
        eff_model_limit = models_limit if models_limit is not None else limit
        if eff_model_limit is not None:
            selected_models = list(smes_targets[:eff_model_limit])
            # Always include all dynamic walking backgrounds (bg_move*) when models_limit is explicitly set or 1 for quick limit smoke
            if models_limit is not None:
                for g, s in smes_targets:
                    if s.startswith("bg_move") and (g, s) not in selected_models:
                        selected_models.append((g, s))
            elif not any(g == 212 for g, _ in selected_models):
                selected_models.extend([(g, s) for g, s in smes_targets if g == 212][:1])
        else:
            selected_models = smes_targets

        pack_magic = b"LOVEPLUS_MODEL_PACK_V2\n"
        model_pack_path = model_rt_dir / "model-assets.pack"
        model_entries: list[dict[str, Any]] = []
        dyn_bg_written = 0
        model_raw_bytes = 0
        model_stored_bytes = 0

        with model_pack_path.open("wb") as mpack:
            mpack.write(pack_magic)
            for g, stem in selected_models:
                pkg_name = f"Package_{g:05d}"
                mid = f"{pkg_name}/{stem}"
                cls = classify_model_name(stem)
                domain = str(cls.get("domain") or "prop")
                component_role = str(cls.get("component_role") or "object_prop")
                character = str(cls.get("character") or "")
                logical_mesh_ids: list[int] = []
                mdl_name = f"{stem}.mdl"
                if mdl_name in arc.files(g):
                    try:
                        logical_mesh_ids = parse_mdl_meshname_ids(arc.read(g, mdl_name))
                    except Exception:
                        logical_mesh_ids = []
                has_bone = f"{stem}.bone" in arc.files(g)
                try:
                    glb_bytes = export_nlp_package_to_glb(
                        arc,
                        g,
                        stem,
                        domain=domain,
                        component_role=component_role,
                        character=character or None,
                    )
                except Exception as exc:
                    model_entries.append({
                        "id": mid,
                        "display_name": stem,
                        "kind": "component",
                        "domain": domain,
                        "component_role": component_role,
                        "character": character,
                        "package": pkg_name,
                        "source_path": f"{pkg_name}/{stem}.dae",
                        "status": "unavailable",
                        "preview_error": str(exc),
                        "geometry_type": "skeleton_only" if has_bone else "empty",
                        "store_offset": 0,
                        "store_length": 0,
                        "store_compression": "none",
                        "store_uncompressed_length": 0,
                        "component_roles": [component_role],
                        "logical_mesh_ids": logical_mesh_ids,
                        "face_layers": None,
                    })
                    continue

                # Dynamic 3D street/walking backgrounds (bg_move*) also go to backgrounds/dynamic/
                if stem.startswith("bg_move"):
                    dst_dyn = dyn_bg_dir / pkg_name / f"{stem}.glb"
                    dst_dyn.parent.mkdir(parents=True, exist_ok=True)
                    dst_dyn.write_bytes(glb_bytes)
                    dyn_bg_written += 1

                model_raw_bytes += len(glb_bytes)
                if compress:
                    comp_bytes = _deflate_raw(glb_bytes)
                    if len(comp_bytes) < len(glb_bytes):
                        payload, comp_kind = comp_bytes, "deflate"
                    else:
                        payload, comp_kind = glb_bytes, "none"
                else:
                    payload, comp_kind = glb_bytes, "none"
                offset = mpack.tell()
                mpack.write(payload)
                model_stored_bytes += len(payload)
                model_entries.append({
                    "id": mid,
                    "display_name": stem,
                    "kind": "component",
                    "domain": domain,
                    "component_role": component_role,
                    "character": character,
                    "package": pkg_name,
                    "source_path": f"{pkg_name}/{stem}.dae",
                    "status": "previewable",
                    "preview_error": "",
                    "geometry_type": "skinned" if has_bone else "static",
                    "store_offset": offset,
                    "store_length": len(payload),
                    "store_compression": comp_kind,
                    "store_uncompressed_length": len(glb_bytes),
                    "component_roles": [component_role],
                    "logical_mesh_ids": logical_mesh_ids,
                    "face_layers": None,
                })

            # Prepend required heroine baseline entries ("manaka", "rinko", "nene").
            # In full builds, pack the assembled 11-component animated baseline GLBs directly into model-assets.pack
            # (and materialize performance/models/*_opening_presentation_animated.glb) so LovePlusExternalModelCommandSession
            # resolves all 11 baseline components (including slot0 hair) identically to dev builds.
            previewable_entries = [e for e in model_entries if e.get("status") == "previewable"]
            heroine_specs = (
                ("manaka", "MANAKA", "m", ("m_face", "m_02_000_00")),
                ("rinko", "RINKO", "r", ("r_face", "r_02_000_00")),
                ("nene", "NENE", "n", ("n_face", "n_02_000_00")),
            )
            recipe_char_specs: dict[str, dict[str, Any]] = {}
            if eff_model_limit is None:
                recipe_path = Path(__file__).resolve().parent / "data/rom_direct_recipe.json.gz"
                if recipe_path.is_file():
                    import gzip as _gzip

                    with _gzip.open(recipe_path, "rt", encoding="utf-8") as rf:
                        rec_doc = json.load(rf)
                    for r_entry in rec_doc.get("entries", []):
                        if r_entry.get("src") == "animated_character_glb" and r_entry.get("character") in ("manaka", "rinko", "nene"):
                            rid = str(r_entry.get("resource", ""))
                            if rid.endswith("_opening_presentation_animated"):
                                recipe_char_specs[str(r_entry["character"])] = r_entry

            perf_models_dir = output / "performance/models"
            perf_models_dir.mkdir(parents=True, exist_ok=True)
            baseline_entries: list[dict[str, Any]] = []
            for hid, hdisp, hprefix, preferred_stems in heroine_specs:
                assembled_glb: bytes | None = None
                perf_glb_path = perf_models_dir / f"{hid}_opening_presentation_animated.glb"
                if hid in recipe_char_specs:
                    from tools.LovePlusRomDerivedBuilders import build_animated_character_glb

                    cspec_row = recipe_char_specs[hid]
                    assembled_glb = build_animated_character_glb(
                        arc,
                        hid,
                        cspec_row["components"],
                        cspec_row.get("mots", []),
                        lambda _arc, hint_p, fname: _find_pkg_with_file(hint_p, fname),
                        unit_scale=float(cspec_row.get("unitScale", 0.01)),
                        alpha_mode=str(cspec_row.get("alphaMode", "BLEND")),
                    )
                    perf_glb_path.write_bytes(assembled_glb)
                elif perf_glb_path.is_file():
                    assembled_glb = perf_glb_path.read_bytes()

                if assembled_glb is not None:
                    model_raw_bytes += len(assembled_glb)
                    if compress:
                        comp_b = _deflate_raw(assembled_glb)
                        if len(comp_b) < len(assembled_glb):
                            b_payload, b_comp = comp_b, "deflate"
                        else:
                            b_payload, b_comp = assembled_glb, "none"
                    else:
                        b_payload, b_comp = assembled_glb, "none"
                    b_offset = mpack.tell()
                    mpack.write(b_payload)
                    model_stored_bytes += len(b_payload)
                    baseline_entries.append({
                        "id": hid,
                        "display_name": hdisp,
                        "kind": "assembled",
                        "domain": "character",
                        "component_role": "assembled_character",
                        "character": hid,
                        "character_prefix": hprefix,
                        "package": "assembled",
                        "status": "previewable",
                        "preview_error": "",
                        "geometry_type": "skinned",
                        "store_offset": b_offset,
                        "store_length": len(b_payload),
                        "store_compression": b_comp,
                        "store_uncompressed_length": len(assembled_glb),
                        "component_roles": [
                            "body", "lower_00", "lower_01", "lower_02", "lower_03",
                            "lower_04", "lower_05", "lower_06", "hair", "face", "hands",
                        ],
                        "logical_mesh_ids": None,
                        "face_layers": {
                            "eye_wet_file_id": f"{hid}-eye-wet",
                            "eye_light_file_id": f"{hid}-eye-light",
                            "face_overlay_file_id": f"{hid}-face-overlay",
                        },
                    })
                    continue

                anchor = None
                for pstem in preferred_stems:
                    anchor = next((e for e in previewable_entries if e.get("display_name") == pstem), None)
                    if anchor is not None:
                        break
                if anchor is None:
                    anchor = next((e for e in previewable_entries if e.get("character") == hid), None)
                if anchor is None and previewable_entries:
                    anchor = previewable_entries[0]
                if anchor is not None:
                    baseline_entries.append({
                        "id": hid,
                        "display_name": hdisp,
                        "kind": "assembled",
                        "domain": "character",
                        "component_role": "assembled_character",
                        "character": hid,
                        "character_prefix": hprefix,
                        "package": "assembled",
                        "status": "previewable",
                        "preview_error": "",
                        "geometry_type": "skinned",
                        "store_offset": int(anchor["store_offset"]),
                        "store_length": int(anchor["store_length"]),
                        "store_compression": str(anchor["store_compression"]),
                        "store_uncompressed_length": int(anchor["store_uncompressed_length"]),
                        "component_roles": ["body", "face", "hair", "hands"],
                        "logical_mesh_ids": list(anchor.get("logical_mesh_ids") or []),
                        "face_layers": {
                            "eye_wet_file_id": f"{hid}-eye-wet",
                            "eye_light_file_id": f"{hid}-eye-light",
                            "face_overlay_file_id": f"{hid}-face-overlay",
                        },
                    })
        all_model_entries = baseline_entries + model_entries

        _write_json(
            model_rt_dir / "catalog.json",
            {
                "schema": "loveplus-model-debug-catalog-v2",
                "store_file_id": "model-debug-store",
                "store_magic": "LOVEPLUS_MODEL_PACK_V2",
                "store_size": model_pack_path.stat().st_size,
                "entry_count": len(all_model_entries),
                "previewable_count": sum(1 for e in all_model_entries if e.get("status") == "previewable"),
                "unavailable_count": sum(1 for e in all_model_entries if e.get("status") != "previewable"),
                "entries": all_model_entries,
            },
        )

        # 5) Build Animation Catalog + LPAP pack (+ per-entry Deflate compression!)
        anim_cat_path = work / "animation_catalog.json"
        anim_sum_path = work / "animation_summary.json"
        raw_lpap = work / "loveplus_animations_raw.lpap"
        final_lpap = perf_dir / "loveplus_animations.lpap"
        rc1 = anim_cat_mod.main([
            "scan", "--output", str(anim_cat_path), "--summary", str(anim_sum_path), str(anim_src)
        ])
        if rc1 != 0:
            raise RuntimeError("LovePlusAnimationCatalog scan failed")
        cat_doc = json.loads(anim_cat_path.read_text(encoding="utf-8"))
        rc2 = anim_pack_mod.main(["build", "--output", str(raw_lpap), str(anim_cat_path)])
        if rc2 != 0:
            raise RuntimeError("LovePlusAnimationPack build failed")
        if compress:
            comp_report = compress_animation_pack(raw_lpap, final_lpap)
        else:
            shutil.copy2(raw_lpap, final_lpap)
            comp_report = {"rawBytes": final_lpap.stat().st_size, "compressedBytes": final_lpap.stat().st_size}

        lpap_index, _, _ = anim_pack_mod.read_index(final_lpap)
        previewable_model_ids = {e["id"] for e in model_entries if e.get("status") == "previewable"}
        anim_debug_catalog = _build_animation_debug_catalog(cat_doc, lpap_index, previewable_model_ids)
        _write_json(perf_dir / "catalog.json", anim_debug_catalog)

    return {
        "group": "models-anim",
        "motCount": mot_count,
        "manmCount": manm_count,
        "boneCount": bone_count,
        "faceLayers": face_layers_written,
        "modelsExported": sum(1 for e in model_entries if e.get("status") == "previewable"),
        "modelsFailed": sum(1 for e in model_entries if e.get("status") != "previewable"),
        "dynamicBgGlbs": dyn_bg_written,
        "modelPackBytes": model_pack_path.stat().st_size,
        "modelRawBytes": model_raw_bytes,
        "lpapBytes": final_lpap.stat().st_size,
        "compression": comp_report,
        "output": str(output),
    }


# ---------------------------------------------------------------------------
# Group 5: ui-backgrounds (img.bin JPG backgrounds + TEXI event sprites + UI BCLAN/BCLIM + images/all)
# ---------------------------------------------------------------------------

def _resolve_runtime_background_map(code_bytes: bytes, arc: ImgBinArchive) -> dict[str, int]:
    """Map 'Package_XXXXX/filename.jpg' -> static resource_id directly from code.bin + img.bin entry order."""
    from tools.LovePlusBackgroundContract import (
        BASE_RESOURCE_ROWS,
        BASE_RESOURCE_TABLE_ADDRESS,
        BASE_RESOURCE_TABLE_SHA256,
        DLC_RESOURCE_ROWS,
        DLC_RESOURCE_TABLE_ADDRESS,
        DLC_RESOURCE_TABLE_SHA256,
        DYNAMIC_IMAGE_RESOURCE_IDS,
        decode_image_resource_overrides,
        decode_resource_table,
    )

    rids: set[int] = set()
    for _, rid in decode_resource_table(code_bytes, BASE_RESOURCE_TABLE_ADDRESS, BASE_RESOURCE_ROWS, BASE_RESOURCE_TABLE_SHA256):
        if rid and rid not in DYNAMIC_IMAGE_RESOURCE_IDS:
            rids.add(rid)
    for _, rid in decode_resource_table(code_bytes, DLC_RESOURCE_TABLE_ADDRESS, DLC_RESOURCE_ROWS, DLC_RESOURCE_TABLE_SHA256):
        if rid and rid not in DYNAMIC_IMAGE_RESOURCE_IDS:
            rids.add(rid)
    for _, _, _, rid in decode_image_resource_overrides(code_bytes):
        if rid and rid not in DYNAMIC_IMAGE_RESOURCE_IDS:
            rids.add(rid)

    orders: dict[int, list[str]] = {}
    mapped: dict[str, int] = {}
    for rid in sorted(rids):
        pkg_id = (rid >> 16) - 1
        order_idx = rid & 0xFFFF
        if pkg_id < 0 or order_idx <= 0:
            continue
        if pkg_id not in orders:
            orders[pkg_id] = [name for name, *_ in arc.raw_entries(pkg_id)]
        names = orders[pkg_id]
        if order_idx <= len(names):
            rel = f"Package_{pkg_id:05d}/{names[order_idx - 1]}"
            mapped.setdefault(rel, rid)
    return mapped


def rotate_background_upright(raw_jpg: bytes) -> bytes:
    """Rotate sideways 3DS background JPEGs (e.g. 512x672) 90° CCW into upright orientation (672x512).

    Upright JPEGs can be directly upscaled/outpainted by users without manual rotation.
    """
    from PIL import Image

    with Image.open(io.BytesIO(raw_jpg)) as im:
        if im.width >= im.height:
            return raw_jpg
        rotated = im.transpose(Image.Transpose.ROTATE_90)
        if rotated.mode not in ("RGB", "L"):
            rotated = rotated.convert("RGB")
        buf = io.BytesIO()
        rotated.save(buf, format="JPEG", quality=95, subsampling=0)
        return buf.getvalue()


def crop_event_sprite_padding(img: Any) -> Any:
    """Strip 3DS PICA200 Power-of-Two right-edge clamped padding from 512x512 event CGs.

    Standard event CGs store a 384x512 valid image on the left and repeat column 383 across
    x=384..511. Special publication CGs may have a different valid width or no padding.
    """
    w, h = img.size
    if (w, h) != (512, 512):
        return img
    px = img.load()
    sample_ys = range(0, h, 8)
    last_col = [px[w - 1, y] for y in sample_ys]
    pad_start = w
    for x in range(w - 2, 0, -1):
        if all(px[x, y] == ref for y, ref in zip(sample_ys, last_col)):
            pad_start = x
        else:
            break
    # Standard 384x512 CGs have pad_start in [380..384]; keep exact 384 width.
    if 380 <= pad_start <= 384:
        return img.crop((0, 0, 384, h))
    # Other right-padded CGs (e.g. nlp_pub_*) with a clear smeared strip >= 12px wide.
    if 64 <= pad_start <= w - 12:
        return img.crop((0, 0, pad_start + 1, h))
    return img


def export_minigame_layouts(archive, group: int, output: Path) -> int:
    """Keep raw layout data separate from the PNG-only image library."""
    count = 0
    for name, tag, *_ in archive.raw_entries(group):
        if tag != b"L2RG" or not name.lower().endswith(".l2rg"):
            continue
        if Path(name).name != name or chr(92) in name or ":" in name:
            raise ValueError("Invalid layout name")
        data = archive.read(group, name)
        if not data:
            print(f"Skipping empty layout {group}/{name}")
            continue
        target = output / "ui/minigames" / f"Package_{group:05d}" / name
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)
        count += 1
    return count


def rebuild_ui_backgrounds(
    rom: Path,
    output: Path,
    *,
    patch: Path | None = None,
    limit: int | None = None,
    workers: int = 4,
    include_images_all: bool = True,
    include_ui_darc: bool = True,
) -> dict[str, Any]:
    """Extract upright JPG backgrounds (exact code.bin split), cropped TEXI event sprites, decode UI BCLAN/BCLIM, and pack images/all."""
    output.mkdir(parents=True, exist_ok=True)
    bg_main_dir = output / "backgrounds/source_jpeg"
    bg_extra_dir = output / "backgrounds/extra_source_jpeg"
    ev_dir = output / "event_sprites/source_png/Package_00006"
    for d in (bg_main_dir, bg_extra_dir, ev_dir):
        d.mkdir(parents=True, exist_ok=True)

    bg_main_count = 0
    bg_extra_count = 0
    ev_count = 0
    bclan_count = 0
    bclim_count = 0

    with RomImage(rom, patch) as img, tempfile.TemporaryDirectory(prefix="lp-ui-") as tmp_root:
        work = Path(tmp_root)
        base_arc = img.open_img_bin(prefer_patch=False)
        code_bytes = img.read_code_bin()
        runtime_bg_map = _resolve_runtime_background_map(code_bytes, base_arc)

        # 1) Extract JPG backgrounds (Package_00000, Package_00001, Package_00002), rotated upright (90° CCW).
        # Split into source_jpeg (1,310 runtime-mapped) vs extra_source_jpeg (129 extra) using code.bin tables.
        main_assets: list[dict[str, Any]] = []
        all_assets: list[dict[str, Any]] = []
        main_bytes = 0
        all_bytes = 0
        for pkg_id in (0, 1, 2):
            pkg_name = f"Package_{pkg_id:05d}"
            entries = sorted(fn for fn in base_arc.files(pkg_id) if fn.lower().endswith(".jpg"))
            if limit is not None:
                entries = entries[:limit]
            for fn in entries:
                raw_jpg = rotate_background_upright(base_arc.read(pkg_id, fn))
                rel = f"{pkg_name}/{fn}"
                rid = runtime_bg_map.get(rel)
                runtime_mapped = rid is not None
                sha = hashlib.sha256(raw_jpg).hexdigest()
                if runtime_mapped:
                    dst = bg_main_dir / pkg_name / fn
                    bg_main_count += 1
                    main_bytes += len(raw_jpg)
                    main_assets.append({
                        "resource_id": rid,
                        "resource_id_hex": f"0x{rid:08x}",
                        "path": f"resource/backgrounds/source_jpeg/{rel}",
                        "bytes": len(raw_jpg),
                        "sha256": sha,
                    })
                else:
                    dst = bg_extra_dir / pkg_name / fn
                    bg_extra_count += 1
                dst.parent.mkdir(parents=True, exist_ok=True)
                dst.write_bytes(raw_jpg)
                all_bytes += len(raw_jpg)
                content_root = "source_jpeg" if runtime_mapped else "extra_source_jpeg"
                all_assets.append({
                    "id": rel,
                    "filename": fn,
                    "source": f"Image/{rel}",
                    "content_package_id": "background-images" if runtime_mapped else "background-extra-images",
                    "content_path": f"backgrounds/{content_root}/{rel}",
                    "bytes": len(raw_jpg),
                    "sha256": sha,
                    "runtime_mapped": runtime_mapped,
                    "resource_id": rid if runtime_mapped else 0,
                    "resource_id_hex": f"0x{rid:08x}" if runtime_mapped else None,
                })

        _write_json(
            output / "backgrounds/background_assets_v1.json",
            {
                "schema": "loveplus-background-assets-v1",
                "asset_count": len(main_assets),
                "total_bytes": main_bytes,
                "orientation": "upright",
                "source_contract_schema": "loveplus-background-contract-v1",
                "assets": sorted(main_assets, key=lambda r: r["resource_id"]),
            },
        )
        _write_json(
            output / "backgrounds/background_all_assets_v1.json",
            {
                "schema": "loveplus-background-all-assets-v1",
                "asset_count": len(all_assets),
                "runtime_mapped_count": bg_main_count,
                "extra_candidate_count": bg_extra_count,
                "total_bytes": all_bytes,
                "orientation": "upright",
                "selection_rule": "Image/Package_*/bg_*.jpg and bs_*.jpg",
                "assets": all_assets,
            },
        )

        # 2) Decode Package_00006 Event Sprites (492 TEXI+TEX pairs -> cleanly cropped PNGs, no duplicate streaming copy).
        ev_names = sorted({nm for nm, tag, *_ in base_arc.raw_entries(6) if tag == b"TEXI"})
        if limit is not None:
            ev_names = ev_names[:limit]
        ev_pairs = [(nm, *base_arc.read_texi_pair(6, nm)) for nm in ev_names]

        def _decode_ev(item: tuple[str, bytes, bytes]) -> tuple[str, bytes]:
            nm, meta_b, tex_b = item
            stem = nm[:-5] if nm.endswith(".texi") else Path(nm).stem
            decoded = crop_event_sprite_padding(decode_texi(meta_b, tex_b))
            return f"{stem}.png", image_to_png_bytes(decoded)

        ev_assets: list[dict[str, Any]] = []
        ev_total_bytes = 0
        with concurrent.futures.ThreadPoolExecutor(max_workers=max(1, workers)) as pool:
            for png_name, png_bytes in pool.map(_decode_ev, ev_pairs):
                (ev_dir / png_name).write_bytes(png_bytes)
                ev_count += 1
                ev_total_bytes += len(png_bytes)
                ev_assets.append({
                    "id": f"Package_00006/{png_name}",
                    "filename": png_name,
                    "source": f"Image/Package_00006/{png_name}",
                    "content_package_id": "event-sprite-images",
                    "content_path": f"event_sprites/source_png/Package_00006/{png_name}",
                    "bytes": len(png_bytes),
                    "sha256": hashlib.sha256(png_bytes).hexdigest(),
                })

        _write_json(
            output / "event_sprites/event_sprite_assets_v1.json",
            {
                "schema": "loveplus-event-sprite-assets-v1",
                "asset_count": len(ev_assets),
                "total_bytes": ev_total_bytes,
                "source_contract_schema": "loveplus-event-sprite-contract-v1",
                "assets": ev_assets,
            },
            compact=True,
        )

        # 3) Decode ALL img.bin PNGs (TEXI + DARC BCLIM + L2MGTEX) into flat Package_XXXXX/<stem>.png for images/all
        # (Matches resource/rom/images/all/index.json & LovePlusInventoryPanelUi.cs; omits unused loose ui/decoded/*.bclan.json)
        ui_img_root = work / "ui_decoded"
        ui_img_root.mkdir(parents=True, exist_ok=True)
        if include_ui_darc or include_images_all:
            target_pkgs = list(range(base_arc.package_count))
            if limit is not None:
                target_pkgs = [
                    g for g in target_pkgs
                    if any(fn.endswith((".arc", ".texi", ".l2mgtex")) for fn in base_arc.files(g))
                ][:limit]

            # Pre-read raw payloads serially (ImgBinArchive mmap reads are fast & thread-safe to copy) then decode in parallel
            img_jobs: list[tuple[str, str, tuple[Any, ...]]] = []  # (kind, rel_png, payload_tuple)
            seen_rel: set[str] = set()
            for g in target_pkgs:
                pkg_name = f"Package_{g:05d}"
                # Minigame PACK range in img.bin, including shared UI.
                if include_images_all and 93 <= g <= 154:
                    export_minigame_layouts(base_arc, g, output)
                seen_texi: set[str] = set()
                for fn, tag, *_ in base_arc.raw_entries(g):
                    if tag == b"TEXI" and fn not in seen_texi:
                        seen_texi.add(fn)
                        rel = f"{pkg_name}/{Path(fn).stem}.png"
                        if rel not in seen_rel:
                            try:
                                meta_b, tex_b = base_arc.read_texi_pair(g, fn)
                                seen_rel.add(rel)
                                img_jobs.append(("texi", rel, (meta_b, tex_b)))
                            except KeyError:
                                pass
                    elif fn.endswith(".l2mgtex"):
                        rel = f"{pkg_name}/{fn}.png"
                        if rel not in seen_rel:
                            seen_rel.add(rel)
                            img_jobs.append(("l2mgtex", rel, (base_arc.read(g, fn),)))
                    elif fn.endswith(".arc"):
                        raw_arc = base_arc.read(g, fn)
                        if raw_arc[:4] != b"darc":
                            continue
                        try:
                            members = darc_files(raw_arc)
                        except Exception:
                            continue
                        arc_stem = Path(fn).stem
                        for mname, mbytes in members.items():
                            if mname.endswith(".bclim"):
                                rel = f"{pkg_name}/{arc_stem}/{mname[:-6]}.png"
                                if rel not in seen_rel:
                                    seen_rel.add(rel)
                                    img_jobs.append(("bclim", rel, (mbytes,)))

            def _decode_img_job(job: tuple[str, str, tuple[Any, ...]]) -> int:
                kind_j, rel, args_j = job
                try:
                    if kind_j == "texi":
                        levels = decode_texi_mips(args_j[0], args_j[1])
                        dst0 = ui_img_root / rel
                        dst0.parent.mkdir(parents=True, exist_ok=True)
                        dst0.write_bytes(image_to_png_bytes(levels[0]))
                        written = 1
                        stem_prefix = rel[:-4] if rel.endswith(".png") else rel
                        for mip_im in levels[1:]:
                            mip_dst = ui_img_root / f"{stem_prefix}.mip{mip_im.width}X{mip_im.height}.png"
                            mip_dst.write_bytes(image_to_png_bytes(mip_im))
                            written += 1
                        return written
                    if kind_j == "l2mgtex":
                        im = decode_l2mgtex(args_j[0])
                    else:
                        im = decode_bclim(args_j[0])
                    png_b = image_to_png_bytes(im)
                    dst = ui_img_root / rel
                    dst.parent.mkdir(parents=True, exist_ok=True)
                    dst.write_bytes(png_b)
                    return 1
                except Exception:
                    return 0

            if img_jobs:
                with concurrent.futures.ThreadPoolExecutor(max_workers=max(1, workers)) as pool:
                    for cnt in pool.map(_decode_img_job, img_jobs):
                        bclim_count += cnt

        # 4) Pack decoded PNG library into images/all/image-*.lpar + index.json (if requested & non-empty)
        images_all_count = 0
        if include_images_all and any(ui_img_root.rglob("*.png")):
            idx_doc = build_lpar_library("image", ui_img_root, (".png",), output / "images/all")
            idx_doc["source_root"] = "logical://romfs/Image"
            _write_json(output / "images/all/index.json", idx_doc)
            images_all_count = int(idx_doc.get("entry_count", 0))

    return {
        "group": "ui-backgrounds",
        "bgMainJpg": bg_main_count,
        "bgExtraJpg": bg_extra_count,
        "eventSpritePng": ev_count,
        "uiBclanJson": bclan_count,
        "uiBclimPng": bclim_count,
        "imagesAllEntries": images_all_count,
        "output": str(output),
    }


# ---------------------------------------------------------------------------
# Baseline Reconciliation & Unified --rebuild-rom Orchestrator
# ---------------------------------------------------------------------------

def _png_pixels_equal(p1: Path, p2: Path) -> bool:
    """Compare two PNG files by decoded RGBA pixels (ignoring encoder zlib/chunk metadata)."""
    import numpy as np
    from PIL import Image

    try:
        with Image.open(p1) as im1, Image.open(p2) as im2:
            if im1.size != im2.size:
                return False
            a1 = np.asarray(im1.convert("RGBA"))
            a2 = np.asarray(im2.convert("RGBA"))
            return bool(np.array_equal(a1, a2))
    except Exception:
        return False


def reconcile_rom_against_baseline(rebuilt_rom: Path, baseline_rom: Path) -> dict[str, Any]:
    """Compare a rebuilt rom/ directory against a frozen baseline resource/rom/ directory.

    Distinguishes:
      - exactSha256MatchCount : identical file bytes (JPGs, NativeLipSync, skeletons, LPSD, etc.)
      - pixelExactPngCount    : PNGs with identical RGBA pixels (different zlib encoder bytes)
      - trueContentDiffCount  : files with actual byte/format differences (OGG/GLB/JSON metadata, etc.)
    """
    rebuilt_rom = rebuilt_rom.resolve()
    baseline_rom = baseline_rom.resolve()
    if not rebuilt_rom.is_dir() or not baseline_rom.is_dir():
        raise ValueError("Both rebuilt_rom and baseline_rom must be existing directories")

    rebuilt_files = {
        p.relative_to(rebuilt_rom).as_posix(): p
        for p in rebuilt_rom.rglob("*")
        if p.is_file() and p.name != ".DS_Store"
    }
    baseline_files = {
        p.relative_to(baseline_rom).as_posix(): p
        for p in baseline_rom.rglob("*")
        if p.is_file() and p.name != ".DS_Store"
    }

    common = sorted(set(rebuilt_files) & set(baseline_files))
    only_rebuilt = sorted(set(rebuilt_files) - set(baseline_files))
    only_baseline = sorted(set(baseline_files) - set(rebuilt_files))

    exact_match = 0
    pixel_exact_png = 0
    content_diff: list[str] = []
    diff_categories: Counter[str] = Counter()
    pixel_exact_set: set[str] = set()
    content_diff_set: set[str] = set()

    for rel in common:
        p1, p2 = rebuilt_files[rel], baseline_files[rel]
        if p1.stat().st_size == p2.stat().st_size and _sha256_file(p1) == _sha256_file(p2):
            exact_match += 1
        elif rel.lower().endswith(".png") and _png_pixels_equal(p1, p2):
            pixel_exact_png += 1
            pixel_exact_set.add(rel)
            diff_categories["pngPixelExact"] += 1
        else:
            content_diff.append(rel)
            content_diff_set.add(rel)
            ext = Path(rel).suffix.lower()
            if ext == ".ogg":
                diff_categories["oggEncoderDiff"] += 1
            elif ext == ".glb":
                diff_categories["glbEncoderDiff"] += 1
            elif ext == ".json":
                diff_categories["jsonMetadataDiff"] += 1
            elif ext == ".png":
                diff_categories["pngPixelDiff"] += 1
            else:
                diff_categories["otherDiff"] += 1

    # Group missing/present counts by top-level directory
    by_top: dict[str, dict[str, int]] = {}
    for rel in sorted(set(rebuilt_files) | set(baseline_files)):
        top = rel.split("/")[0] if "/" in rel else rel
        slot = by_top.setdefault(top, {"baseline": 0, "rebuilt": 0, "common": 0, "exact": 0, "pixelExactPng": 0})
        if rel in baseline_files:
            slot["baseline"] += 1
        if rel in rebuilt_files:
            slot["rebuilt"] += 1
        if rel in rebuilt_files and rel in baseline_files:
            slot["common"] += 1
            if rel in pixel_exact_set:
                slot["pixelExactPng"] += 1
            elif rel not in content_diff_set:
                slot["exact"] += 1

    # Compare rom-index.json logical IDs if present in both
    rom_index_summary: dict[str, Any] = {}
    r_idx_p = rebuilt_rom / "rom-index.json"
    b_idx_p = baseline_rom / "rom-index.json"
    if r_idx_p.is_file() and b_idx_p.is_file():
        r_ids = {e["resource"] for e in json.loads(r_idx_p.read_text(encoding="utf-8")).get("entries", [])}
        b_ids = {e["resource"] for e in json.loads(b_idx_p.read_text(encoding="utf-8")).get("entries", [])}
        rom_index_summary = {
            "baselineIds": len(b_ids),
            "rebuiltIds": len(r_ids),
            "matchedIds": len(r_ids & b_ids),
            "missingIds": len(b_ids - r_ids),
            "extraIds": len(r_ids - b_ids),
        }

    return {
        "schema": "loveplus-rom-reconciliation-v1",
        "rebuiltRoot": str(rebuilt_rom),
        "baselineRoot": str(baseline_rom),
        "baselineFileCount": len(baseline_files),
        "rebuiltFileCount": len(rebuilt_files),
        "commonFileCount": len(common),
        "exactSha256MatchCount": exact_match,
        "pixelExactPngCount": pixel_exact_png,
        "trueContentDiffCount": len(content_diff),
        "contentDiffCount": len(content_diff),
        "diffCategories": dict(diff_categories),
        "missingFromRebuiltCount": len(only_baseline),
        "extraInRebuiltCount": len(only_rebuilt),
        "byTopDirectory": by_top,
        "romIndex": rom_index_summary,
        "sampleContentDiff": content_diff[:20],
        "sampleMissing": only_baseline[:20],
    }


def _build_rom_direct_from_stage(stage: Path) -> dict[str, Any]:
    """Pack raw-ROM-generated native tables (NativeLipSync, CapsuleGallery, etc.) into rom/packs/*.lpar + rom-index.json."""
    native_dir = stage / "native"
    packs_dir = stage / "packs"
    packs_dir.mkdir(parents=True, exist_ok=True)
    items: list[tuple[str, str, str, bytes]] = []
    lip = native_dir / "NativeLipSync.bytes"
    if lip.is_file():
        items.append(("LovePlusDemo/NativeLipSync", "bytes", "bytes", lip.read_bytes()))
    cap = native_dir / "CapsuleGallery_catalog.json"
    if cap.is_file():
        items.append(("LovePlusDemo/Runtime/CapsuleGallery/catalog", "text", "json", cap.read_bytes()))
    if not items:
        return {"packs": 0, "entries": 0}

    shard_rel = "rom/packs/native-tables-000.lpar"
    shard_path = packs_dir / "native-tables-000.lpar"
    entries: list[dict[str, Any]] = []
    hasher = hashlib.sha256(LPAR_MAGIC)
    with shard_path.open("wb") as w:
        w.write(LPAR_MAGIC)
        for resource, kind, fmt, raw in sorted(items):
            comp = _deflate_raw(raw)
            if len(comp) < len(raw):
                payload, comp_kind = comp, "deflate"
            else:
                payload, comp_kind = raw, "none"
            offset = w.tell()
            w.write(payload)
            hasher.update(payload)
            rec: dict[str, Any] = {
                "resource": resource,
                "pack": shard_rel,
                "offset": offset,
                "length": len(payload),
                "kind": kind,
                "format": fmt,
            }
            if comp_kind != "none":
                rec["compression"] = comp_kind
                rec["uncompressedLength"] = len(raw)
            entries.append(rec)

    pack_doc = {
        "schema": ROM_INDEX_SCHEMA,
        "packs": [{
            "path": shard_rel,
            "size": shard_path.stat().st_size,
            "sha256": hasher.hexdigest(),
        }],
        "entries": entries,
    }
    _write_json(stage / "rom-index.json", pack_doc, compact=True)
    return {"packs": 1, "entries": len(entries)}


def _build_animation_debug_catalog(
    cat_doc: dict[str, Any],
    lpap_index: dict[str, Any],
    previewable_model_ids: set[str],
) -> dict[str, Any]:
    """Build C#-compliant loveplus-animation-debug-catalog-v1 from scanned animation catalog & LPAP index."""
    profiles_out: list[dict[str, Any]] = []
    models_by_profile: dict[str, list[str]] = {}
    for prof in cat_doc.get("skeleton_profiles", []):
        sig = str(prof.get("signature", ""))
        if not sig:
            continue
        profiles_out.append({
            "signature": sig,
            "slot_bone_ids": list(prof.get("slot_bone_ids") or []),
            "parent_slots": list(prof.get("parent_slots") or []),
        })
        mids: list[str] = []
        for rel_p in prof.get("model_relative_paths", []):
            mid = str(rel_p)
            if mid.endswith(".bone"):
                mid = mid[:-5]
            if mid in previewable_model_ids:
                mids.append(mid)
        models_by_profile[sig] = sorted(mids)

    lpap_entries = lpap_index.get("entries", [])
    entries_out: list[dict[str, Any]] = []
    valid_count = 0
    unavailable_count = 0
    model_preview_count = 0
    timeline_only_count = 0
    char_names = {"manaka", "rinko", "nene", "shared"}

    for item in lpap_entries:
        eid = str(item["id"])
        status = str(item.get("status", ""))
        fmt = str(item.get("format", ""))
        if status != "valid":
            unavailable_count += 1
            entries_out.append({
                "id": eid,
                "preview_kind": "unavailable",
                "profile_signature": None,
                "preview_model_id": None,
                "reason": "The extracted source is an empty placeholder.",
            })
            continue
        valid_count += 1
        if fmt == "MANM":
            timeline_only_count += 1
            entries_out.append({
                "id": eid,
                "preview_kind": "timeline_only",
                "profile_signature": None,
                "preview_model_id": None,
                "reason": "Material parameters are decoded on the timeline.",
            })
            continue
        if str(item.get("character", "")) in char_names:
            entries_out.append({
                "id": eid,
                "preview_kind": "character",
                "profile_signature": None,
                "preview_model_id": None,
                "reason": "Playable on a compatible assembled character.",
            })
            continue

        compat = item.get("compatibility") or {}
        pkg = str(item.get("package", ""))
        candidate_sigs: list[str] = []
        same_sig = compat.get("same_package_profile")
        if same_sig:
            candidate_sigs.append(str(same_sig))
        for sig in compat.get("profile_signatures") or []:
            s = str(sig)
            if s and s not in candidate_sigs:
                candidate_sigs.append(s)

        chosen_sig: str | None = None
        chosen_model: str | None = None
        for sig in candidate_sigs:
            mids = models_by_profile.get(sig, [])
            if not mids:
                continue
            same_pkg_match = next((m for m in mids if m.startswith(pkg + "/")), None)
            chosen_sig = sig
            chosen_model = same_pkg_match or mids[0]
            break

        if chosen_sig and chosen_model:
            model_preview_count += 1
            entries_out.append({
                "id": eid,
                "preview_kind": "model",
                "profile_signature": chosen_sig,
                "preview_model_id": chosen_model,
                "reason": "Playable on a compatible unpacked model.",
            })
        else:
            timeline_only_count += 1
            entries_out.append({
                "id": eid,
                "preview_kind": "timeline_only",
                "profile_signature": None,
                "preview_model_id": None,
                "reason": "Evaluated on the timeline without a dedicated preview mesh.",
            })

    return {
        "schema": "loveplus-animation-debug-catalog-v1",
        "animation_pack_file_id": "animation-pack-all",
        "entry_count": len(entries_out),
        "valid_count": valid_count,
        "unavailable_count": unavailable_count,
        "model_preview_count": model_preview_count,
        "timeline_only_count": timeline_only_count,
        "profiles": profiles_out,
        "entries": entries_out,
    }


def _canonical_catalog_entry(rel: str) -> tuple[str, str]:
    """Map a rom/ relative POSIX path to its canonical (package_id, file_id) expected by C# runtime loaders."""
    parts = rel.split("/")

    if rel == "full-resource-manifest.json":
        return "full-resource-manifest", "full-resource-manifest"
    if rel == "scene-data/scene_data_index_v1.json":
        return "core", "scene-data-index"
    if rel == "scene-data/loveplus_scene_data_v1.pack":
        return "core", "scene-data-pack"
    if rel.startswith("scene-data/"):
        return "core", rel[len("scene-data/"):].replace("/", "-")

    if rel == "scenarios/catalog.json":
        return "scenario-player", "scenario-catalog"
    if rel.startswith("scenarios/script/") and rel.endswith(".scenario.json.gz"):
        stem = parts[-1][: -len(".scenario.json.gz")]
        return "scenario-script-bank-all", f"script-{stem}"
    if rel.startswith("scenarios/script_") and rel.endswith(".scenario.json"):
        inner = parts[-1][len("script_") : -len(".scenario.json")]
        if "_object" in inner:
            if inner in ("t028_object11", "t800_object1"):
                return "scenario-script-t028", f"script-{inner.replace('_', '-')}"
            return "story-result-reaction-scenarios", f"story-result-reaction-{parts[-1]}"
        return "scenario-script-opening", f"script-{inner}"

    if rel.startswith("readable/script/") and rel.endswith(".galgame.txt.gz"):
        stem = parts[-1][: -len(".galgame.txt.gz")]
        return "scenario-readable-script-bank-all", f"script-readable-{stem}"
    if rel.startswith("readable/script/") and rel.endswith(".galgame.txt"):
        stem = parts[-1][: -len(".galgame.txt")]
        return "scenario-readable", f"script-{stem}"

    if rel == "backgrounds/background_assets_v1.json":
        return "background-data", "background-assets"
    if rel == "backgrounds/background_all_assets_v1.json":
        return "background-data", "background-all-assets"
    if rel.startswith("backgrounds/source_jpeg/") and len(parts) >= 4:
        return "background-images", f"background-{parts[2]}-{parts[3]}"
    if rel.startswith("backgrounds/extra_source_jpeg/") and len(parts) >= 4:
        return "background-extra-images", f"background-extra-{parts[2]}-{parts[3]}"
    if rel.startswith("backgrounds/dynamic/") and len(parts) >= 4:
        return "dynamic-backgrounds", f"dynamic-{parts[2]}-{parts[3]}"

    if rel == "event_sprites/event_sprite_assets_v1.json":
        return "event-sprite-data", "event-sprite-assets"
    if rel.startswith("event_sprites/source_png/") and len(parts) >= 4:
        return "event-sprite-images", f"event-sprite-{parts[3]}"
    if rel.startswith("event_sprites/"):
        return "event-sprite-images", "event-sprite-" + "-".join(parts[1:])

    if rel == "audio/voice/all/index.json":
        return "voice-library-all", "voice-index"
    if rel.startswith("audio/voice/all/") and rel.endswith(".lpar"):
        return "voice-library-all", Path(parts[-1]).stem
    if rel.startswith("audio/portable/sequences/") and len(parts) >= 5:
        return "audio-sequences", f"sequence-{parts[3]}-{parts[4]}"
    if rel.startswith("audio/portable/streams/") and len(parts) >= 4:
        return "audio-streams", f"stream-{parts[3]}"
    if rel.startswith("audio/"):
        return "audio-data", rel.replace("/", "-")

    if rel == "models/runtime/all/catalog.json":
        return "model-baselines", "model-debug-catalog"
    if rel == "models/runtime/all/model-assets.pack":
        return "model-baselines", "model-debug-store"
    face_map = {
        "models/face_layers/m_eye_uru.png": "manaka-eye-wet",
        "models/face_layers/m_eye_light.png": "manaka-eye-light",
        "models/face_layers/m_face_02.png": "manaka-face-overlay",
        "models/face_layers/r_eye_uru.png": "rinko-eye-wet",
        "models/face_layers/r_eye_light.png": "rinko-eye-light",
        "models/face_layers/r_face_02.png": "rinko-face-overlay",
        "models/face_layers/n_eye_uru.png": "nene-eye-wet",
        "models/face_layers/n_eye_light.png": "nene-eye-light",
        "models/face_layers/n_face_02.png": "nene-face-overlay",
    }
    if rel in face_map:
        return "model-baselines", face_map[rel]
    if rel.startswith("models/"):
        return "model-baselines", rel.replace("/", "-")

    perf_model_map = {
        "performance/models/manaka_opening_presentation_animated.glb": "performance-manaka-opening",
        "performance/models/rinko_opening_presentation_animated.glb": "performance-rinko-opening",
        "performance/models/nene_opening_presentation_animated.glb": "performance-nene-opening",
    }
    if rel in perf_model_map:
        return "performance-debug", perf_model_map[rel]
    if rel == "performance/all/catalog.json":
        return "performance-debug", "animation-debug-catalog-all"
    if rel == "performance/all/loveplus_animations.lpap":
        return "performance-debug", "animation-pack-all"
    if rel.startswith("performance/all/skeletons/") and rel.endswith(".bone"):
        return "performance-debug", f"animation-skeleton-{Path(parts[-1]).stem}"
    if rel.startswith("performance/"):
        return "performance-debug", rel.replace("/", "-")

    if rel == "images/all/index.json":
        return "image-library-all", "image-index"
    if rel.startswith("images/all/image-") and rel.endswith(".lpar"):
        suffix = Path(parts[-1]).stem[len("image-"):]
        return "image-library-all", f"image-pack-{suffix}"
    if rel.startswith("images/all/"):
        return "image-library-all", Path(parts[-1]).stem

    if rel.startswith("ui/story-schedule/animations/"):
        return "story-schedule-icons", f"story-schedule-animation-{parts[-1]}"
    if rel.startswith("ui/story-schedule/textures/"):
        return "story-schedule-icons", f"story-schedule-texture-{parts[-1]}"
    if rel.startswith("ui/story-schedule/"):
        return "story-schedule-icons", "story-schedule-" + "-".join(parts[2:])

    if rel.startswith("ui/story-result/effects/"):
        return "story-action-results", f"story-result-effect-texture-{parts[-1]}"
    if rel.startswith("ui/story-result/native/models/"):
        return "story-action-results", f"story-result-native-model-{parts[-1]}"
    if rel.startswith("ui/story-result/native/") and len(parts) >= 5:
        return "story-action-results", f"story-result-native-texture-{parts[3]}-{parts[-1]}"
    if rel.startswith("ui/story-result/"):
        return "story-action-results", "story-result-" + "-".join(parts[2:])

    if rel.startswith("ui/myroom/animations/"):
        return "myroom-ui", f"myroom-animation-{parts[-1]}"
    if rel.startswith("ui/myroom/textures/"):
        return "myroom-ui", f"myroom-texture-{parts[-1]}"
    if rel.startswith("ui/myroom/"):
        return "myroom-ui", "myroom-" + "-".join(parts[2:])

    if rel.startswith("ui/schedule/animations/Pts_InputArrow_"):
        return "schedule-ui", f"schedule-arrow-animation-{parts[-1]}"
    if rel.startswith("ui/schedule/animations/"):
        return "schedule-ui", f"schedule-status-animation-{parts[-1]}"
    if rel.startswith("ui/schedule/textures/"):
        return "schedule-ui", f"schedule-status-texture-{parts[-1]}"
    if rel.startswith("ui/schedule/"):
        return "schedule-ui", "schedule-" + "-".join(parts[2:])

    return "ui-assets", rel.replace("/", "-")


_CANONICAL_PACKAGE_DEPS: dict[str, tuple[str, ...]] = {
    "scenario-player": ("core", "scenario-readable-script-bank-all", "scenario-script-bank-all"),
    "scenario-script-opening": ("core",),
    "scenario-script-t028": ("core",),
    "scenario-script-bank-all": ("core",),
    "background-images": ("background-data",),
    "background-extra-images": ("background-data",),
    "dynamic-backgrounds": ("background-data",),
    "event-sprite-images": ("event-sprite-data",),
    "performance-debug": ("model-baselines",),
    "story-action-results": ("audio-sequences",),
}


def _materialize_opening_performance_models(stage: Path) -> int:
    """Materialize rom/performance/models/{manaka,rinko,nene}_opening_presentation_animated.glb from rom/packs/*.lpar."""
    idx_path = stage / "rom-index.json"
    if not idx_path.is_file():
        return 0
    try:
        idx_doc = json.loads(idx_path.read_text(encoding="utf-8"))
    except Exception:
        return 0
    targets = {
        "LovePlusDemo/Characters/manaka_opening_presentation_animated": "manaka_opening_presentation_animated.glb",
        "LovePlusDemo/Characters/rinko_opening_presentation_animated": "rinko_opening_presentation_animated.glb",
        "LovePlusDemo/Characters/nene_opening_presentation_animated": "nene_opening_presentation_animated.glb",
    }
    out_dir = stage / "performance/models"
    written = 0
    for entry in idx_doc.get("entries", []):
        if not isinstance(entry, dict):
            continue
        res = str(entry.get("resource", ""))
        out_name = targets.get(res)
        if not out_name:
            continue
        dst = out_dir / out_name
        if dst.is_file() and dst.stat().st_size > 0:
            written += 1
            continue
        pack_rel = str(entry.get("pack", ""))
        if pack_rel.startswith("rom/"):
            pack_rel = pack_rel[4:]
        pack_path = stage / pack_rel
        if not pack_path.is_file():
            continue
        offset = int(entry.get("offset", 0))
        length = int(entry.get("length", 0))
        if offset < 0 or length <= 0:
            continue
        with pack_path.open("rb") as fh:
            fh.seek(offset)
            raw = fh.read(length)
        comp = str(entry.get("compression", "none"))
        if comp == "deflate":
            raw = zlib.decompress(raw, -15)
        elif comp == "gzip":
            raw = gzip.decompress(raw)
        out_dir.mkdir(parents=True, exist_ok=True)
        dst.write_bytes(raw)
        written += 1
    return written


def _build_rom_catalog_from_stage(stage: Path, version: str) -> dict[str, Any]:
    """Generate full-resource-manifest.json and C#-compliant loveplus-external-content-v1 catalog.json."""
    from tools.LovePlusExternalContent import CATALOG_SCHEMA, package_records

    _materialize_opening_performance_models(stage)

    libraries: list[dict[str, Any]] = []
    for kind, dest in (
        ("voice", "audio/voice/all"),
        ("image", "images/all"),
        ("ui-animation", "ui/source/all"),
        ("sound-effect", "audio/sound-effects/all"),
        ("midi", "audio/midi/all"),
    ):
        idx_p = stage / dest / "index.json"
        if idx_p.is_file():
            doc = json.loads(idx_p.read_text(encoding="utf-8"))
            libraries.append({
                "kind": kind,
                "entryCount": int(doc.get("entry_count", 0)),
                "packCount": len(doc.get("packs", [])),
                "totalBytes": int(doc.get("total_bytes", 0)),
                "destination": dest,
            })

    full_manifest = {
        "schema": "loveplus-full-resource-manifest-v1",
        "contentVersion": version,
        "policy": "All converted or mobile-readable libraries rebuilt directly from original 3DS ROM.",
        "libraries": libraries,
    }
    _write_json(stage / "full-resource-manifest.json", full_manifest)

    pkg_buckets: dict[str, list[dict[str, Any]]] = {}
    used_ids: dict[str, set[str]] = {}
    for f in sorted(stage.rglob("*")):
        if not f.is_file() or f.name == ".DS_Store":
            continue
        rel = f.relative_to(stage).as_posix()
        if rel in ("catalog.json", "rom-index.json", "rom-rebuild-summary.json") or rel.startswith(
            ("packs/", "streaming/", "audio/streaming/", "native/")
        ):
            continue
        pid, raw_fid = _canonical_catalog_entry(rel)
        # Enforce C# RequireId() rule (no '/', '\\', ':') and per-package uniqueness
        fid = raw_fid.replace("/", "-").replace("\\", "-").replace(":", "-")
        seen = used_ids.setdefault(pid, set())
        if fid in seen:
            fid = rel.replace("/", "-").replace("\\", "-").replace(":", "-")
            suffix = 2
            base_fid = fid
            while fid in seen:
                fid = f"{base_fid}-{suffix}"
                suffix += 1
        seen.add(fid)
        pkg_buckets.setdefault(pid, []).append({
            "id": fid,
            "path": rel,
            "size": f.stat().st_size,
            "sha256": _sha256_file(f),
        })

    present_pkgs = set(pkg_buckets.keys())
    packages = [
        {
            "id": pid,
            "dependencies": [dep for dep in _CANONICAL_PACKAGE_DEPS.get(pid, ()) if dep in present_pkgs],
            "files": pkg_buckets[pid],
        }
        for pid in sorted(pkg_buckets)
    ]

    catalog = {
        "schema": CATALOG_SCHEMA,
        "runtimeVersion": 1,
        "contentVersion": version,
        "generatedAtUtc": datetime.now(timezone.utc).isoformat(),
        "packages": packages,
    }
    # Self-verify against the exact C# LovePlusExternalContentScanner contract
    package_records(catalog)
    _write_json(stage / "catalog.json", catalog)
    return {"packageCount": len(catalog["packages"]), "fileCount": sum(len(p["files"]) for p in catalog["packages"])}


def rebuild_rom_all(
    rom: Path,
    output: Path,
    *,
    patch: Path | None = None,
    decoder: Path = DEFAULT_FFMPEG,
    groups: Sequence[str] = ALL_GROUPS,
    limit: int | None = None,
    workers: int = 4,
    version: str = "1.0.0",
    deterministic_cross_platform: bool = False,
    on_progress: Callable[[float, str], None] | None = None,
    is_cancelled: Callable[[], bool] | None = None,
    checkpoint_dir: Path | None = None,
) -> dict[str, Any]:
    """Orchestrate selected or all 5 Phase 4.2 ROM rebuild groups into output (with rom-index.json & catalog.json).

    When `checkpoint_dir` is supplied, completed groups, voice shards, and rendered BGM/SFX tracks
    are persisted on disk so an interrupted run can resume right from where it stopped.
    """
    from contextlib import nullcontext
    from tools.LovePlusPlayerResources import rebuild_voice_vorbis

    def _check_cancel() -> None:
        if is_cancelled is not None and is_cancelled():
            raise InterruptedError("构建已取消")

    def _report(frac: float, msg: str) -> None:
        _check_cancel()
        if on_progress is not None:
            on_progress(max(0.0, min(1.0, frac)), msg)

    unknown = [g for g in groups if g not in ALL_GROUPS]
    if unknown:
        raise ValueError(f"Unknown rebuild group(s): {unknown}")
    if output.exists() or output.is_symlink():
        raise ValueError(f"Choose a new output directory for --rebuild-rom: {output}")

    output.parent.mkdir(parents=True, exist_ok=True)
    reports: dict[str, Any] = {}

    if checkpoint_dir is not None:
        checkpoint_dir.mkdir(parents=True, exist_ok=True)
        tmp_ctx = nullcontext(str(checkpoint_dir))
        ckpt_json: Path | None = checkpoint_dir / "rom_checkpoint.json"
    else:
        tmp_ctx = tempfile.TemporaryDirectory(prefix="lp-rebuild-", dir=output.parent)
        ckpt_json = None

    with tmp_ctx as tmp_root:
        work_root = Path(tmp_root)
        stage = work_root / ("rom_stage" if checkpoint_dir is not None else "rom")
        stage.mkdir(parents=True, exist_ok=True)

        completed_reports: dict[str, Any] = {}
        if ckpt_json is not None and ckpt_json.is_file():
            try:
                saved_doc = json.loads(ckpt_json.read_text(encoding="utf-8"))
                if isinstance(saved_doc.get("completedGroups"), dict):
                    completed_reports = dict(saved_doc["completedGroups"])
            except Exception:
                completed_reports = {}

        def _mark_group_done(group_key: str, rep_obj: Any) -> None:
            reports[group_key] = rep_obj
            completed_reports[group_key] = rep_obj
            if ckpt_json is not None:
                tmp_c = ckpt_json.with_suffix(".json.tmp")
                tmp_c.write_text(
                    json.dumps(
                        {
                            "schema": "loveplus-rom-checkpoint-v1",
                            "completedGroups": completed_reports,
                        },
                        ensure_ascii=False,
                        indent=2,
                    ),
                    encoding="utf-8",
                )
                tmp_c.replace(ckpt_json)

        def _is_group_done(group_key: str, *required_rel_files: str) -> bool:
            if group_key not in completed_reports:
                return False
            return all((stage / rel_f).is_file() for rel_f in required_rel_files)

        if "voice-vorbis" in groups:
            if _is_group_done("voice-vorbis", "audio/voice/all/index.json"):
                reports["voice-vorbis"] = completed_reports["voice-vorbis"]
                _report(0.42, "已从断点恢复：角色语音库 (跳过重转)")
            else:
                _report(0.02, "正在转码角色语音 (Siren14 -> Vorbis)…")
                v_stage = work_root / "voice_stage"
                if v_stage.exists():
                    shutil.rmtree(v_stage)
                v_ckpt = (work_root / "voice_ckpt") if checkpoint_dir is not None else None
                v_rep = rebuild_voice_vorbis(
                    rom,
                    v_stage,
                    decoder,
                    patch=patch,
                    limit=limit,
                    workers=workers,
                    prefer_ffmpeg=deterministic_cross_platform,
                    on_progress=(
                        lambda done, total: _report(
                            0.02 + 0.40 * (done / max(1, total)),
                            f"正在转码角色语音 ({done:,} / {total:,})…",
                        )
                    )
                    if on_progress is not None
                    else None,
                    is_cancelled=is_cancelled,
                    checkpoint_dir=v_ckpt,
                )
                if not (stage / "audio").exists():
                    shutil.move(str(v_stage / "audio"), str(stage / "audio"))
                else:
                    shutil.copytree(v_stage / "audio", stage / "audio", dirs_exist_ok=True)
                shutil.rmtree(v_stage, ignore_errors=True)
                if v_ckpt is not None:
                    shutil.rmtree(v_ckpt, ignore_errors=True)
                _mark_group_done("voice-vorbis", v_rep)

        if "audio-bgm" in groups:
            bgm_req_files = (
                ("audio/rom_audio_rebuild_report.json", "audio/streaming/LovePlusAudio/random_source/random_audio_runtime_contract_v1.json")
                if limit is None
                else ("audio/rom_audio_rebuild_report.json",)
            )
            if _is_group_done("audio-bgm", *bgm_req_files):
                reports["audio-bgm"] = completed_reports["audio-bgm"]
                _report(0.54, "已从断点恢复：BGM 与音效库 (跳过重转)")
            else:
                _report(0.43, "正在提取与合成 BGM 及随机音效…")
                bgm_rep = rebuild_audio_bgm(
                    rom,
                    stage,
                    patch=patch,
                    limit=limit,
                    workers=workers,
                    deterministic_cross_platform=deterministic_cross_platform,
                    on_progress=(
                        lambda sub_f, sub_msg: _report(0.43 + 0.12 * sub_f, sub_msg)
                        if on_progress is not None
                        else None
                    ),
                    is_cancelled=is_cancelled,
                    resume=(checkpoint_dir is not None),
                )
                _mark_group_done("audio-bgm", bgm_rep)

        if "scenarios-data" in groups:
            if _is_group_done("scenarios-data", "scenarios/catalog.json", "scene-data/scene_data_index_v1.json"):
                reports["scenarios-data"] = completed_reports["scenarios-data"]
                _report(0.62, "已从断点恢复：剧情脚本与口型数据表")
            else:
                _report(0.55, "正在解析剧情脚本、口型与系统数据表…")
                scen_rep = rebuild_scenarios_data(
                    rom, stage, patch=patch, limit=limit
                )
                _mark_group_done("scenarios-data", scen_rep)

        if "models-anim" in groups:
            if _is_group_done("models-anim", "performance/all/loveplus_animations.lpap", "models/runtime/all/catalog.json"):
                reports["models-anim"] = completed_reports["models-anim"]
                _report(0.74, "已从断点恢复：3D 角色模型与动作库")
            else:
                _report(0.63, "正在重建 3D 角色模型与动作库…")
                mod_rep = rebuild_models_anim(
                    rom, stage, patch=patch, limit=limit, workers=workers
                )
                _mark_group_done("models-anim", mod_rep)

        if "ui-backgrounds" in groups:
            if _is_group_done("ui-backgrounds", "backgrounds/background_assets_v1.json", "event_sprites/event_sprite_assets_v1.json"):
                reports["ui-backgrounds"] = completed_reports["ui-backgrounds"]
                _report(0.85, "已从断点恢复：背景图、事件 CG 与 UI 贴图")
            else:
                _report(0.75, "正在提取背景图（自动旋转摆正）、裁切事件 CG 与 UI 贴图…")
                ui_rep = rebuild_ui_backgrounds(
                    rom, stage, patch=patch, limit=limit, workers=workers
                )
                _mark_group_done("ui-backgrounds", ui_rep)

        # Pack rom/packs/*.lpar + rom/rom-index.json via zero-copyright ROM-direct recipe when available
        if _is_group_done("rom-direct-packs", "rom-index.json"):
            reports["rom-direct-packs"] = completed_reports["rom-direct-packs"]
            _report(0.95, "已从断点恢复：运行时分片包 (rom/packs/*.lpar)")
        else:
            _report(0.86, "正在构建运行时分片包 (rom/packs/*.lpar) 与索引…")
            recipe_path = Path(__file__).resolve().parent / "data/rom_direct_recipe.json.gz"
            if recipe_path.is_file():
                from tools.LovePlusRomDirectRecipe import execute_recipe

                extra_items: list[tuple[str, str, str, str, bytes]] = []
                lip = stage / "native/NativeLipSync.bytes"
                if lip.is_file():
                    extra_items.append(("native-tables", "LovePlusDemo/NativeLipSync", "bytes", "bytes", lip.read_bytes()))
                cap = stage / "native/CapsuleGallery_catalog.json"
                if cap.is_file():
                    extra_items.append(("runtime", "LovePlusDemo/Runtime/CapsuleGallery/catalog", "text", "json", cap.read_bytes()))
                rd_rep = execute_recipe(
                    rom,
                    stage,
                    patch=patch,
                    recipe_path=recipe_path,
                    decoder=decoder,
                    limit=limit,
                    workers=workers,
                    extra_items=extra_items,
                )
            else:
                rd_rep = _build_rom_direct_from_stage(stage)
            _mark_group_done("rom-direct-packs", rd_rep)

        # Clean staging-only native/ scratch files after rom-direct-packs has safely persisted
        shutil.rmtree(stage / "native", ignore_errors=True)
        _report(0.96, "正在生成 catalog.json 并校验 rom/ 完整性…")
        reports["catalog"] = _build_rom_catalog_from_stage(stage, version)

        summary = {
            "schema": "loveplus-rom-rebuild-summary-v1",
            "rom": str(rom),
            "patch": str(patch) if patch else None,
            "groups": list(groups),
            "limit": limit,
            "reports": reports,
        }
        _write_json(stage / "rom-rebuild-summary.json", summary)
        _check_cancel()
        stage.rename(output)
        if checkpoint_dir is not None:
            shutil.rmtree(checkpoint_dir, ignore_errors=True)
        _report(1.0, "rom/ 目录重建完成")

    return {
        "output": str(output),
        "groups": list(groups),
        "reports": reports,
    }
