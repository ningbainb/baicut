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
create = bind("open_codec", P, I, I, I, I)
close = bind("close", None, P)
begin = bind("begin", I, P)
park = bind("park", I, P)
prefix = bind("prefix", I, P, I)
push = bind("push", I, P, P, I, L, I, L)
ready = bind("ready", I, P, ct.POINTER(L), ct.POINTER(L))
drain = bind("drain", I, P, I)
copy = bind("copy", I, P, P, I, L)
require(abi() == 5, "decoder ABI mismatch")
anchor = bind("anchor", P, P, I, L, I)
saved = bind("saved", I, P, L)
taken = bind("taken", None, P)
patched = "WithoutSkipRuns=True" not in Path(lib._name).with_name("recipe.txt").read_text()


def check(directory, label, width, height, generator, bframes, slices, hevc=False):
    fmt = "hevc" if hevc else "h264"
    file = directory / (label + "." + fmt)
    gop = 70 if label.endswith('-cut') else 35
    params = f"keyint={gop}:min-keyint={gop}:scenecut=0:slices={slices}"
    if hevc:
        params += ":open-gop=0:log-level=error:pools=3:frame-threads=2"
    command("ffmpeg", "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", generator,
            "-frames:v", "70", "-pix_fmt", "yuv420p", "-c:v", "libx265" if hevc else "libx264", "-threads", "4",
            "-preset", "veryfast" if bframes else "ultrafast", "-bf", str(bframes),
            "-x265-params" if hevc else "-x264-params", params, "-f", fmt, str(file))
    reference = command("ffmpeg", "-nostdin", "-v", "error", "-threads", "3", "-i", str(file),
                        "-pix_fmt", "nv12", "-fps_mode", "passthrough", "-hash", "sha256", "-f", "framehash", "-")
    expected = [line.split(",")[-1].strip() for line in reference.decode().splitlines() if not line.startswith("#")]
    index = json.loads(command("ffprobe", "-v", "error", "-show_entries", "packet=pos,size,flags",
                               "-of", "json", str(file)))["packets"]
    raw = file.read_bytes()
    frame = ct.create_string_buffer(width * height * 3 // 2)
    ctx = create(width, height, 6, int(hevc))
    require(ctx and len(expected) == len(index) == 70, label)
    try:
        def submit(n, dependency=False, decoder=ctx, clock=None):
            s = index[n]
            start, size = int(s["pos"]), int(s["size"])
            packet = raw[start:start+size]
            require(push(decoder, packet, size, n*10000 if clock is None else clock, int("K" in s["flags"]) | (2 if dependency else 0), 10000) == 1,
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
            while True:
                pts, length = L(), L()
                status = ready(ctx, ct.byref(pts), ct.byref(length))
                require(status >= 0, f"{label} frame state")
                if not status:
                    break
                require(length.value == 10000, f"{label} sample length")
                verify(decoded, pts.value)
                packet_for_frame.append(pts.value // 10000)
                decoded += 1
                if n >= len(index):
                    break
                status = drain(ctx, 0)
                require(status >= 0, f"{label} receive")
                if not status:
                    break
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
        if label.endswith("-cut") and patched:
            # The first 64 pictures still depend on the true IDR. A caller
            # must never obtain partial pixels, even via ready()/drain().
            require(begin(ctx) and prefix(ctx, 64), "prefix packet order setup")
            require(not push(ctx, raw, 8, 1, 1, 1), "noncontiguous prefix was accepted")
            for count in (64, 70):
                require(begin(ctx) and prefix(ctx, count), "cannot arm the isolated prefix")
                for n in range(count):
                    submit(n, dependency=n != count-1, clock=n)
                require(ready(ctx, ct.byref(L()), ct.byref(L())) < 0 and drain(ctx, 0) < 0,
                        "unverified partial frame exposed")
                require(copy(ctx, frame, len(frame), count-3) == 0, "wrong prefix PTS")
                if count == 64:
                    require(copy(ctx, frame, len(frame), 63) == 0 and not prefix(ctx, 0),
                            "unproven scene cut")
                else:
                    verify(69, 69)
                    require(prefix(ctx, 0) == 64, "expected one complete refresh")
            require(park(ctx), "prefix cleanup")
            for n in range(18):
                submit(n)
            verify(17, 170000)
            print(f"{label}: partial rejection, refresh and ordinary restart correct")
            return
        # Build a reference from normal decode, release the pixel pool,
        # replace only the seed, then compare the newly decoded pictures
        # against the independent FFmpeg frame hashes above.
        if not bframes and slices == 1 and (width|height) % 16 == 0 and patched:
            scanner = create(width, height, 3, int(hevc))
            step = 8 if hevc else 32
            require(scanner, label)
            try:
                require(begin(scanner), label)
                store = anchor(scanner, step, -1, 0)
                require(store, label)
                snapshots = {}
                for n in range(44):
                    if n < 35:
                        submit(n, decoder=scanner, clock=n)
                    else:
                        code = drain(scanner, int(n==35))
                        require(code >= 0, label)
                        if not code:
                            break
                    pts, length = L(), L()
                    state = ready(scanner, ct.byref(pts), ct.byref(length))
                    require(state >= 0, label)
                    if state and pts.value and pts.value % step == 0:
                        size = saved(scanner, pts.value)
                        require(size > 0, f"{label} missing reference")
                        snapshots[pts.value] = ct.string_at(store, size)
                        taken(scanner)
                require(len(snapshots) == 34//step, label)
            finally:
                close(scanner)
            tested = 0
            for point, data in snapshots.items():
                for goal in sorted({point+1, min(point+step, 34)}):
                    require(park(ctx), label)
                    dst = anchor(ctx, 0, point, len(data))
                    require(dst, label)
                    ct.memmove(dst, data, len(data))
                    if hevc:
                        submit(0, clock=point-2)
                        submit(1, clock=point-1)
                        submit(point, clock=point)
                    else:
                        submit(0, clock=point)
                    for n in range(point+1, goal+1):
                        submit(n, clock=n)
                    verify(goal, goal)
                    tested += 1
            print(f"{label}: {tested} restored frames correct")
    finally:
        close(ctx)


with tempfile.TemporaryDirectory(prefix="BaiCut-avc-") as folder:
    root = Path(folder)
    check(root, "screen", 3840, 2160, "color=c=0x203865:s=3840x2160:r=60,drawgrid=w=100:h=100:t=1:c=white@0.4[bg];"
          "testsrc2=s=512x288:r=60[fg];[bg][fg]overlay=x=900+850*sin(t*2.7):y=500+300*cos(t)", 0, 1)
    check(root, "avc-cut", 1280, 720,
          "color=c=0x13253a:s=1280x720:r=60,drawgrid=w=71:h=53:t=2:c=0x646464,"
          "drawbox=c=0xffee28:t=fill:enable='gte(n,64)'", 0, 1)
    check(root, "multiple-slices", 640, 368, "testsrc2=s=640x368:r=60", 0, 4)
    check(root, "padded-height", 960, 540, "testsrc2=s=960x540:r=60", 0, 1)
    check(root, "reordered", 1280, 720, "testsrc2=s=1280x720:r=60", 3, 1)
    # Skip runs next to moving, fractional-pixel and intra edges. Non-CTU
    # aligned height exercises the partial bottom row and reference restores.
    check(root, "hevc-scroll", 1408, 784,
          "color=c=0x51637b:s=1408x784:r=60,drawgrid=w=98:h=61:t=3:c=white@0.6[bg];"
          "testsrc2=s=276x164:r=60[fg];[bg][fg]overlay=x=610+500*sin(t*6):y=310+298*cos(t*5)", 0, 1, True)
    check(root, "hevc-cut", 1280, 720,
          "color=c=0x13253a:s=1280x720:r=60,drawgrid=w=71:h=53:t=2:c=0x646464,"
          "drawbox=c=0xffee28:t=fill:enable='gte(n,64)'", 0, 1, True)
    check(root, "hevc-main", 960, 544, "testsrc2=s=960x544:r=60", 0, 1, True)
    check(root, "hevc-reordered", 1280, 720, "testsrc2=s=1280x720:r=60", 3, 1, True)
