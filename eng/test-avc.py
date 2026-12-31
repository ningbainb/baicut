"""Compare the optional Windows AVC module against standard FFmpeg, byte for byte.

Only uses generated material. No installed codecs or individual input files are changed.
Run after eng/build-avc.ps1. Python 3, ffmpeg and ffprobe must be on PATH.
"""
import ctypes as ct
import hashlib
import json
from pathlib import Path
import subprocess
import tempfile


def command(*args):
    return subprocess.run(args, stdout=subprocess.PIPE, check=True).stdout


def require(test, label):
    if not test:
        raise RuntimeError(label)


lib = ct.CDLL(str(Path(__file__).resolve().parents[1] / "artifacts/native/avc/win-x64/BaiCut.Avc.dll"))
I, P, L = ct.c_int, ct.c_void_p, ct.c_longlong


def bind(name, result, *argtypes):
    fn = getattr(lib, "bc_avc_" + name)
    fn.restype = result
    fn.argtypes = argtypes
    return fn


abi = bind("abi", I)
create = bind("open", P, I, I, I)
close = bind("close", None, P)
begin = bind("begin", I, P)
park = bind("park", I, P)
push = bind("push", I, P, P, I, L, I, L)
ready = bind("ready", I, P, ct.POINTER(L), ct.POINTER(L))
drain = bind("drain", I, P, I)
copy = bind("copy", I, P, P, I, L)
require(abi() == 4, "decoder ABI mismatch")


def check(directory, label, width, height, generator, bframes, slices):
    file = directory / (label + ".h264")
    command("ffmpeg", "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", generator,
            "-frames:v", "70", "-pix_fmt", "yuv420p", "-c:v", "libx264", "-threads", "4",
            "-preset", "veryfast" if bframes else "ultrafast", "-bf", str(bframes),
            "-x264-params", f"keyint=35:min-keyint=35:scenecut=0:slices={slices}", "-f", "h264", str(file))
    reference = command("ffmpeg", "-nostdin", "-v", "error", "-threads", "3", "-i", str(file),
                        "-pix_fmt", "nv12", "-fps_mode", "passthrough", "-hash", "sha256", "-f", "framehash", "-")
    expected = [line.split(",")[-1].strip() for line in reference.decode().splitlines() if not line.startswith("#")]
    index = json.loads(command("ffprobe", "-v", "error", "-show_entries", "packet=pos,size,flags",
                               "-of", "json", str(file)))["packets"]
    raw = file.read_bytes()
    frame = ct.create_string_buffer(width * height * 3 // 2)
    ctx = create(width, height, 6)
    require(ctx and len(expected) == len(index) == 70, label)
    try:
        def submit(n, dependency=False):
            s = index[n]
            start, size = int(s["pos"]), int(s["size"])
            packet = raw[start:start+size]
            require(push(ctx, packet, size, n*10000, int("K" in s["flags"]) | (2 if dependency else 0), 10000) == 1,
                    f"{label} packet {n}")

        def verify(position, pts):
            require(copy(ctx, frame, len(frame), pts) == 1, f"{label} PTS {pts}")
            require(hashlib.sha256(frame).hexdigest() == expected[position],
                    f"{label} different pixels at frame {position}")

        # The background index uses presentation order, including reordering
        # and the delayed drain. The final synchronous copy checks the PTS.
        require(begin(ctx), label)
        packet_for_frame = []
        decoded = 0
        for n in range(len(index)+16):
            if n < len(index):
                submit(n)
            else:
                status = drain(ctx, int(n == len(index)))
                require(status >= 0, f"{label} drain")
                if not status:
                    break
            pts, length = L(), L()
            status = ready(ctx, ct.byref(pts), ct.byref(length))
            require(status >= 0, f"{label} frame state")
            if status:
                require(length.value == 10000, f"{label} sample length")
                verify(decoded, pts.value)
                packet_for_frame.append(pts.value // 10000)
                decoded += 1
        require(decoded == len(index), f"{label} incomplete")
        # A dependency may precede the goal in decode order but follow it
        # in presentation order. Exercise reference and disposable B frames.
        for position in (58, 1, 34, 69, 0, 27, 2, 3):
            # Drop all pooled picture storage at non-keyframe boundaries.
            if position in (58, 34, 3):
                require(park(ctx), label)
            last = packet_for_frame[position]
            first = max(n for n in range(last + 1) if "K" in index[n]["flags"])
            require(begin(ctx), label)
            for n in range(first, last+1):
                submit(n, dependency=n != last)
            verify(position, last*10000)
        print(f"{label}: {decoded} sequential frames correct, 8 exact seeks correct")
    finally:
        close(ctx)


with tempfile.TemporaryDirectory(prefix="BaiCut-avc-") as folder:
    root = Path(folder)
    check(root, "screen", 3840, 2160, "color=c=0x203865:s=3840x2160:r=60,drawgrid=w=100:h=100:t=1:c=white@0.4[bg];"
          "testsrc2=s=512x288:r=60[fg];[bg][fg]overlay=x=900+850*sin(t*2.7):y=500+300*cos(t)", 0, 1)
    check(root, "multiple-slices", 640, 368, "testsrc2=s=640x368:r=60", 0, 4)
    check(root, "padded-height", 960, 540, "testsrc2=s=960x540:r=60", 0, 1)
    check(root, "reordered", 1280, 720, "testsrc2=s=1280x720:r=60", 3, 1)
