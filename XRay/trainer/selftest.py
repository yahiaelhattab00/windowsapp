"""Makes a small fake dataset (bright 'crowns' at the bottom = upper jaw, at the top = lower) to check the trainer runs end to end."""
import csv, os, random, sys
from PIL import Image, ImageDraw
out = sys.argv[1]; os.makedirs(os.path.join(out, "images"), exist_ok=True)
random.seed(3)
with open(os.path.join(out, "labels.csv"), "w", newline="") as f:
    w = csv.writer(f); w.writerow(["file", "group", "jaw", "side", "pos"])
    for i in range(90):
        jaw = random.choice(["Upper", "Lower"]); side = random.choice(["Right", "Left"]); pos = random.randint(1, 8)
        im = Image.new("L", (230, 320), 40); d = ImageDraw.Draw(im)
        y = 240 if jaw == "Upper" else 20
        x = 20 if side == "Right" else 130
        d.rectangle([x, y, x + 80, y + 60], fill=230)
        d.rectangle([100, 120, 130, 200], fill=60 + pos * 20)
        name = "x%03d.jpg" % i; im.save(os.path.join(out, "images", name), quality=92)
        w.writerow([name, "p%d" % (i // 3), jaw, side, pos])
print("fake dataset ready")
