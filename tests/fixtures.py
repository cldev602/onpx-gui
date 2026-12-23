# SPDX-License-Identifier: BSD-3-Clause
"""Generate small local fixtures with Pillow. Run from the project root."""
from pathlib import Path
from PIL import Image
import imagecodecs
import numpy as np
import subprocess

out = Path("build/fixtures")
out.mkdir(exist_ok=True,parents=True)
im = Image.new("RGBA", (360,240))
im.putdata([((x * 7) % 256, (y * 5) % 256, (x ^ y) % 256, 0 if x % 15 == 0 else (x + y) % 256)
            for y in range(240) for x in range(360)])
im.save(out / "photo.png")
exif = Image.Exif()
exif[274] = 6
im.convert("RGB").save(out / "travel.jpg", exif=exif)
(out / "rgba16.png").write_bytes(imagecodecs.png_encode(np.asarray(im, dtype=np.uint16) * 257))
im.save(out / "photo.webp", quality=85)
im.save(out / "sunset.avif", speed=10)
im.save(out / "alpha.webp", lossless=True, exact=True)
subprocess.run(["build/gpu/engine/onpx.exe","encode",out / "photo.png",out / "demo.tmp","--standard"],check=True)
(out / "demo.tmp").replace(out / "demo.onpx")
(out / "bad.onpx").write_bytes((out / "demo.onpx").read_bytes()[:22])
