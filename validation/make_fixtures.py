"""Rebuild original media and SHA-256 manifest with Pillow and ffmpeg on Windows."""
import hashlib
import json
import math
import os
from pathlib import Path
from random import Random
import subprocess
import zipfile

from PIL import Image, ImageDraw, ImageFont


root = Path(__file__).resolve().parent
out = root / "files"
out.mkdir(exist_ok=True)
photo = out / "HarmonyWin-01-Photo.jpg"
movie = out / "HarmonyWin-02-Video.mp4"
archive = out / "HarmonyWin-03-128MiB.zip"
width, height = 1920, 1080
bold = "C:/Windows/Fonts/arialbd.ttf"
regular = "C:/Windows/Fonts/arial.ttf"


def blend(a, b, t):
    return tuple(round(aa + t * (bb - aa)) for aa, bb in zip(a, b))


def landscape():
    im = Image.new("RGB", (width, height))
    pen = ImageDraw.Draw(im)
    for y in range(691):
        color = blend((145, 197, 191), (255, 234, 182), min(1, y / 405))
        if y > 405:
            color = blend((255, 234, 182), (252, 138, 90), (y - 405) / 285)
        pen.line((0, y, width, y), color)
    pen.ellipse((1160,324,1420,584), fill="#fff7c6")
    rng = Random(41)
    for y, amp, freq, phase, color in [
        (528, 111, 0.0062, 3.3, "#e29777"), (531, 103, 0.004, 0.7, "#b88270"),
        (573, 97, 0.006, 1.7, "#697975"), (620, 89, 0.0058, 1.1, "#39696a"),
        (655, 70, 0.005, 2.9, "#175862")]:
        points = []
        for x in range(-5, width+6, 5):
            line = y + amp * (.78 * math.sin(freq * x + phase) + .21 * math.sin(freq * 3 * x)
                              + .1 * math.cos(freq * 8 * x + phase)) + rng.uniform(-1.8, 1.8)
            points.append((x, line))
        pen.polygon(points + [(width, 790), (0, 790)], fill=color)
    for y in range(690, height):
        pen.line((0, y, width, y), blend((93, 164, 156), (5, 49, 63), ((y-690)/390)**.7))
    for _ in range(950):
        x = rng.randrange(width)
        y = rng.randrange(690, height)
        col = blend(im.getpixel((x,y)), (191, 240, 203), rng.random()*.27)
        pen.line((x, y, x+rng.randint(4,54),y), fill=col, width=rng.randint(1,3))
    pen.text((88, 70), "HARMONYWIN", font=ImageFont.truetype(bold, 42), fill="#123e4f")
    pen.text((88, 130), "TRANSFER TEST     /     LAKE AT DUSK", font=ImageFont.truetype(regular, 21), fill="#123e4f")
    return im


def frame(bg, index=None):
    im = bg.copy()
    pen = ImageDraw.Draw(im)
    t = index / 125 if index is not None else .68
    for j in range(87):
        x = 1290 + 103 * math.sin(j*8.1 + t*.9) + 13*math.cos(j*5 + t*20)
        y = 691 + j*2.7
        a = (1-j/90) * (60+21*math.cos(j*3 + t*20))
        pen.line((x-a, y, x+a, y), blend((255,220,147), (24,80,89), j/90), width=3)
    for j in range(6):
        x = 460 + t*320 + j*54
        y = 277 + 68*math.cos(j*.84) - 68*t
        dy = 8 * math.sin(24*t+j)
        pen.line((x-14,y-dy, x-6,y-3, x,y+2, x+6,y-3, x+14,y-dy), "#264c52", 3)
    x = int(412+454*t)
    y = 821 + int(1.5*math.sin(t*22))
    pen.line((x-256,y+17,x+54,y+16), "#b8dbbf", width=2)
    pen.polygon([(x-103,y),(x+122,y-9),(x+85,y+13),(x-89,y+13)], "#122f3d")
    pen.line((x,y-250,x,y), "#13363c", 4)
    pen.polygon([(x+6,y-235),(x+109,y-19),(x+6,y-15)], "#fff7d5")
    pen.polygon([(x-6,y-202),(x-93,y-14),(x-6,y-16)], "#ff9d67")
    pen.polygon([(x,y-251),(x-46,y-240),(x,y-231)], "#fb6441")
    label = "01   /   JPEG    1920 x 1080" if index is None else f"02   /   MP4    1280 x 720     +{index/25:04.2f} s"
    pen.text((88, 971), label, font=ImageFont.truetype(bold, 29), fill="#ffefcd")
    for j, color in enumerate(["#ffd598","#ff875c","#fff6d1","#8ed6bf","#419091"]):
        left = 1608 + j*46
        pen.rectangle((left, 972, left+38, 1000), color)
    return im


def generate():
    base = landscape()
    frame(base).save(photo, quality=97, subsampling=0)
    with subprocess.Popen([
        "ffmpeg", "-v", "error", "-y", "-f", "rawvideo", "-pixel_format", "rgb24",
        "-video_size", "1280x720", "-framerate", "25", "-i", "-", "-an",
        "-c:v", "libx264", "-crf", "16", "-pix_fmt", "yuv420p", "-movflags", "+faststart", str(movie)
    ], stdin=subprocess.PIPE) as process:
        for i in range(125):
            process.stdin.write(frame(base,i).resize((1280,720), Image.Resampling.BILINEAR).tobytes())
        process.stdin.close()
        if process.wait() != 0:
            raise RuntimeError("ffmpeg encoding failed")
    size = 128 * 1024 ** 2
    name = "random-data.bin"
    if not archive.exists():
        # Local header, central directory and end record, no compression or ZIP64.
        remaining = size - 30 - len(name) - 46 - len(name) - 22
        with zipfile.ZipFile(archive, "x", compression=zipfile.ZIP_STORED) as z, z.open(name,"w") as dest:
            while remaining:
                n = min(1024**2,remaining)
                dest.write(os.urandom(n))
                remaining -= n
    with zipfile.ZipFile(archive) as z:
        assert z.testzip() is None and archive.stat().st_size == size
    manifest = []
    for file in [photo, movie, archive]:
        with file.open("rb") as f:
            digest = hashlib.file_digest(f, "sha256").hexdigest().upper()
        manifest.append({"Name": file.name, "Bytes": file.stat().st_size, "SHA256": digest})
    (root / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf8")


if __name__ == "__main__":
    generate()
