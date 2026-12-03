"""
Builds the files the Ethel task page serves, into PandaHunt/TaskAssets/web-1/ (run from the repo root:
python Tasks/Ethel/make-assets.py). Needs Pillow.

The cat is NOT served as a GIF: a GIF loops on its own clock, so the speech bubble could never be timed to the moment
the face shows. Instead the 96 frames become one sprite sheet (12 columns x 8 rows) that CSS plays at the GIF's speed,
and the bubble is animated by the very same CSS clock (see Components/Pages/Tasks/Ethel.razor.css).
The frames are reordered to START where the face turns to the camera (original frame 84), so in every loop the face is
visible during the first FACE_FRAMES frames. Change FRAME if the picture should be bigger or smaller.
"""
import shutil
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parent
DATA = ROOT / "data"
OUT = ROOT.parent.parent / "PandaHunt" / "TaskAssets" / "web-1"
FRAME = 300          # px per frame in the sheet
COLS, ROWS = 12, 8   # 96 frames
FIRST = 84           # original frame where the face starts to show

OUT.mkdir(parents=True, exist_ok=True)

gif = Image.open(DATA / "spinning-ethel.gif")
assert gif.n_frames == COLS * ROWS, gif.n_frames
frames = []
for i in range(gif.n_frames):
    gif.seek(i)
    frames.append(gif.convert("RGB").resize((FRAME, FRAME), Image.LANCZOS))

sheet = Image.new("RGB", (COLS * FRAME, ROWS * FRAME))
for n in range(len(frames)):
    frame = frames[(FIRST + n) % len(frames)]
    sheet.paste(frame, ((n % COLS) * FRAME, (n // COLS) * FRAME))
sheet.save(OUT / "p2-cat.webp", "WEBP", quality=82, method=6)

shutil.copyfile(DATA / "ethel.jpg", OUT / "p1.jpg")
shutil.copyfile(DATA / "spectro-ethel.png", OUT / "p3.png")
shutil.copyfile(DATA / "oiiaoiia-unsuspicious.mp3", OUT / "p3.mp3")

for f in sorted(OUT.iterdir()):
    print(f.name, round(f.stat().st_size / 1024), "kB")
