"""Hataba's study session: trains his "trained eye" that finds caries, periapical lesions, bone loss and more.

It gathers outlined X-rays from:
  1. Dr. Elhattab's own lessons (teach pen, G, in Elhattab X-Ray; More > Save Hataba's lessons) - always.
  2. DENTEX (panoramic X-rays with caries, deep caries, periapical lesions and impacted teeth boxed by
     dentists). Licence CC BY-NC-SA 4.0: non-commercial use only. Off unless you turn it on.
  3. Anything you put in  My Drive/Hataba/study/extra  : zips or folders in COCO (json) or YOLO (data.yaml)
     format, for example a Roboflow export. Check each one's licence yourself.

It trains a small YOLO detector on Google's free GPU, exports it to ONNX and puts it in
My Drive/Hataba/findings, where the app picks it up by itself. Its marks are hints for the dentist to check,
never a diagnosis.

Run it from Hataba_Study.ipynb, or:  python study.py --hataba /content/drive/MyDrive/Hataba [--dentex] [--dry]
"""
import argparse, datetime, glob, json, os, random, re, shutil, sys, time, zipfile

CLASSES = ["Caries", "Periapical lesion", "Bone loss", "Calculus", "Root filling", "Crown or filling", "Implant",
           "Impacted tooth", "Root fracture", "Resorption"]

# words other datasets use -> Hataba's class (checked in this order, so "root filling" wins over "filling")
SYNONYMS = [
    (("root canal", "root filling", "root-filling", "rct", "endodontic", "gutta", "obturation"), "Root filling"),
    (("periapical", "apical periodontitis", "apical lesion", "granuloma", "radicular cyst", "abscess", "pai"), "Periapical lesion"),
    (("caries", "carious", "cavity", "decay"), "Caries"),
    (("bone loss", "bone level", "bone-loss", "periodontitis", "furcation"), "Bone loss"),
    (("calculus", "tartar"), "Calculus"),
    (("implant",), "Implant"),
    (("impacted", "unerupted", "embedded tooth"), "Impacted tooth"),
    (("fracture", "crack"), "Root fracture"),
    (("resorption",), "Resorption"),
    (("crown", "filling", "restoration", "amalgam", "composite", "bridge", "inlay", "onlay", "post"), "Crown or filling"),
]

IMG_EXT = (".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff")


def class_of(name, keep_own=False):
    n = " " + re.sub(r"[_\-]+", " ", str(name)).strip().lower() + " "
    for c in CLASSES:
        if n.strip() == c.lower():
            return c
    for words, c in SYNONYMS:
        for w in words:
            if (" " + w + " ") in n or (len(w) > 4 and w in n):
                return c
    if keep_own and n.strip() and n.strip() != "other":
        return str(name).strip()
    return None


# ---------------------------------------------------------------- one picture with its boxes
class Item:
    def __init__(self, path, boxes, group, source, crop=None):
        self.path = path          # picture file
        self.boxes = boxes        # [(class name, x0, y0, x1, y1)] in picture pixels
        self.group = group        # pictures from one X-ray stay in the same split
        self.source = source
        self.crop = crop          # (x0, y0, x1, y1) to cut out first, or None


def poly_to_box(vals):
    xs, ys = vals[0::2], vals[1::2]
    return min(xs), min(ys), max(xs), max(ys)


def read_yaml_names(path):
    try:
        import yaml
        d = yaml.safe_load(open(path, encoding="utf-8"))
        names = d.get("names", [])
        return {int(k): str(v) for k, v in names.items()} if isinstance(names, dict) else dict(enumerate(map(str, names)))
    except ImportError:
        names, inside = {}, False
        for line in open(path, encoding="utf-8"):
            if line.strip().startswith("names:"):
                inside = True
                rest = line.split(":", 1)[1].strip()
                if rest.startswith("["):
                    return dict(enumerate(s.strip().strip("'\"") for s in rest.strip("[]").split(",")))
                continue
            m = re.match(r"\s+(\d+)\s*:\s*(.+)", line)
            if inside and m:
                names[int(m.group(1))] = m.group(2).strip().strip("'\"")
            elif inside and line.strip() and not line.startswith(" "):
                inside = False
        return names


def image_size(path):
    from PIL import Image
    with Image.open(path) as im:
        return im.size


def from_yolo(root, source, keep_own=False):
    """A YOLO dataset (data.yaml + images/ + labels/, boxes or polygons)."""
    items = []
    yamls = glob.glob(os.path.join(root, "**", "data.yaml"), recursive=True)
    if not yamls:
        return items
    names = read_yaml_names(yamls[0])
    base = os.path.dirname(yamls[0])
    for lab in glob.glob(os.path.join(base, "**", "labels", "**", "*.txt"), recursive=True):
        stem = os.path.splitext(os.path.basename(lab))[0]
        img_dir = os.path.dirname(lab).replace(os.sep + "labels", os.sep + "images")
        img = next((os.path.join(img_dir, stem + e) for e in IMG_EXT if os.path.exists(os.path.join(img_dir, stem + e))), None)
        if img is None:
            continue
        W, H = image_size(img)
        boxes = []
        for line in open(lab, encoding="utf-8"):
            p = line.split()
            if len(p) < 5:
                continue
            k = int(float(p[0]))
            if k not in names:
                continue
            c = class_of(names[k], keep_own)
            if c is None:
                continue
            v = [float(x) for x in p[1:]]
            if len(v) == 4:
                cx, cy, w, h = v
                x0, y0, x1, y1 = cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2
            else:
                x0, y0, x1, y1 = poly_to_box(v)
            boxes.append((c, x0 * W, y0 * H, x1 * W, y1 * H))
        items.append(Item(img, boxes, source + ":" + stem, source))
    return items


def coco_category_names(d):
    """DENTEX keeps the diagnosis in categories_3 / category_id_3; ordinary COCO in categories / category_id."""
    if "categories_3" in d:
        return {c["id"]: c["name"] for c in d["categories_3"]}, "category_id_3"
    return {c["id"]: c["name"] for c in d.get("categories", [])}, "category_id"


def from_coco(root, source, tile_panoramas=True):
    items = []
    files = {}
    for f in glob.glob(os.path.join(root, "**", "*"), recursive=True):
        if f.lower().endswith(IMG_EXT):
            files.setdefault(os.path.basename(f), f)
    for js in glob.glob(os.path.join(root, "**", "*.json"), recursive=True):
        try:
            d = json.load(open(js, encoding="utf-8"))
        except Exception:
            continue
        if not isinstance(d, dict) or "images" not in d or "annotations" not in d:
            continue
        cats, key = coco_category_names(d)
        if not any(class_of(n) for n in cats.values()):
            continue
        by_img = {}
        for a in d["annotations"]:
            c = class_of(cats.get(a.get(key), ""))
            if c is None or "bbox" not in a:
                continue
            x, y, w, h = a["bbox"]
            if w <= 1 or h <= 1:
                continue
            by_img.setdefault(a["image_id"], []).append((c, x, y, x + w, y + h))
        for im in d["images"]:
            path = files.get(os.path.basename(im.get("file_name", "")))
            if path is None:
                continue
            boxes = by_img.get(im["id"], [])
            W, H = im.get("width") or 0, im.get("height") or 0
            if not W or not H:
                W, H = image_size(path)
            group = source + ":" + os.path.basename(path)
            if tile_panoramas and W > 1.6 * H:
                items.extend(tiles(path, boxes, W, H, group, source))
            else:
                items.append(Item(path, boxes, group, source))
    return items


def tiles(path, boxes, W, H, group, source):
    """A panorama cut into periapical-sized pieces around each finding, plus one empty piece to learn 'nothing here'."""
    out, rnd = [], random.Random(group)
    side_min = 0.32 * H
    for (c, x0, y0, x1, y1) in boxes:
        side = max(side_min, 2.4 * max(x1 - x0, y1 - y0))
        cw, ch = side * 0.8, side          # a periapical is taller than wide
        cx, cy = (x0 + x1) / 2 + rnd.uniform(-0.15, 0.15) * cw, (y0 + y1) / 2 + rnd.uniform(-0.15, 0.15) * ch
        X0, Y0 = max(0, min(W - cw, cx - cw / 2)), max(0, min(H - ch, cy - ch / 2))
        crop = (X0, Y0, X0 + cw, Y0 + ch)
        out.append(Item(path, inside(boxes, crop), group, source, crop))
    for _ in range(1):
        cw, ch = side_min * 0.8, side_min
        X0, Y0 = rnd.uniform(0.15 * W, 0.85 * W - cw), rnd.uniform(0.15 * H, 0.85 * H - ch)
        crop = (X0, Y0, X0 + cw, Y0 + ch)
        b = inside(boxes, crop)
        if not b:
            out.append(Item(path, b, group, source, crop))
    return out


def inside(boxes, crop):
    X0, Y0, X1, Y1 = crop
    res = []
    for (c, x0, y0, x1, y1) in boxes:
        a = max(1e-6, (x1 - x0) * (y1 - y0))
        ix0, iy0, ix1, iy1 = max(x0, X0), max(y0, Y0), min(x1, X1), min(y1, Y1)
        if ix1 <= ix0 or iy1 <= iy0:
            continue
        if (ix1 - ix0) * (iy1 - iy0) / a < 0.5:
            continue
        res.append((c, ix0 - X0, iy0 - Y0, ix1 - X0, iy1 - Y0))
    return res


# ---------------------------------------------------------------- the sources
def lessons(hataba):
    d = os.path.join(hataba, "lessons")
    if not os.path.exists(os.path.join(d, "data.yaml")):
        print("  No lessons folder yet (in the app: draw with the teach pen G, then More > Save Hataba's lessons).")
        return []
    items = from_yolo(d, "lessons", keep_own=True)
    print("  Your lessons:", len(items), "X-rays,", sum(len(i.boxes) for i in items), "outlines")
    return items


def dentex(work, token=None):
    print("  DENTEX (CC BY-NC-SA 4.0, non-commercial use only)...")
    try:
        from huggingface_hub import HfApi, hf_hub_download, snapshot_download
    except ImportError:
        os.system(sys.executable + " -m pip -q install huggingface_hub")
        from huggingface_hub import HfApi, hf_hub_download, snapshot_download
    repo = "ibrahimhamamci/DENTEX"
    root = os.path.join(work, "dentex")
    if os.path.isdir(root) and from_coco(root, "dentex", tile_panoramas=False):
        print("  DENTEX already downloaded in this session.")
    else:
        try:
            files = HfApi().list_repo_files(repo, repo_type="dataset", token=token)
        except Exception as e:
            print("  Could not open DENTEX on Hugging Face:", e)
            print("  If its page asks you to accept terms, accept them yourself there and paste a Hugging Face token (HF_TOKEN).")
            return []

        def labelled_train(f):
            l = f.lower()
            return "train" in l and not any(w in l for w in ("unlabel", "test", "valid"))

        zips = [f for f in files if labelled_train(f) and l_ends(f, ".zip")]
        os.makedirs(root, exist_ok=True)
        hf = os.path.join(work, "hf")
        if zips:
            print("  Downloading:", ", ".join(zips), "(several GB, once per session)")
            for f in zips + [f for f in files if labelled_train(f) and l_ends(f, ".json")]:
                p = hf_hub_download(repo, f, repo_type="dataset", token=token, local_dir=hf)
                if p.lower().endswith(".zip"):
                    with zipfile.ZipFile(p) as z:
                        names = z.namelist()
                        keep = [n for n in names if "disease" in n.lower()] or names   # only the fully labelled part
                        for n in keep:
                            z.extract(n, root)
                    os.remove(p)   # keep Colab's disk free
                else:
                    shutil.copy(p, root)
        else:
            # loose files: take the folder that holds the diagnosis labels
            want = [f for f in files if labelled_train(f) and "disease" in f.lower()]
            if not want:
                print("  DENTEX's files are laid out differently than expected:", ", ".join(files[:20]))
                return []
            dirs = sorted({os.path.dirname(f) for f in want})
            print("  Downloading", len(want), "files from", ", ".join(dirs[:3]))
            snapshot_download(repo, repo_type="dataset", token=token, local_dir=root,
                              allow_patterns=[d + "/**" if d else "*disease*" for d in dirs])
    items = from_coco(root, "dentex", tile_panoramas=True)
    print("  DENTEX:", len(items), "pieces,", sum(len(i.boxes) for i in items), "boxes")
    if not items:
        print("  No labelled DENTEX X-rays were found after the download.")
    return items


def l_ends(f, ext):
    return f.lower().endswith(ext)


def extras(hataba, work):
    d = os.path.join(hataba, "study", "extra")
    os.makedirs(d, exist_ok=True)
    items = []
    for i, e in enumerate(sorted(os.listdir(d))):
        p = os.path.join(d, e)
        root = p
        if e.lower().endswith(".zip"):
            root = os.path.join(work, "extra", str(i))
            shutil.rmtree(root, ignore_errors=True)
            with zipfile.ZipFile(p) as z:
                z.extractall(root)
        elif not os.path.isdir(p):
            continue
        got = from_yolo(root, "extra:" + e) or from_coco(root, "extra:" + e)
        print("  Extra", e + ":", len(got), "pictures,", sum(len(x.boxes) for x in got), "boxes (check its licence)")
        items.extend(got)
    return items


# ---------------------------------------------------------------- writing the training set
def write(items, out, names, val_share=0.15, seed=7):
    from PIL import Image
    shutil.rmtree(out, ignore_errors=True)
    groups = sorted({i.group for i in items})
    random.Random(seed).shuffle(groups)
    nval = max(1, int(round(len(groups) * val_share))) if len(groups) >= 10 else 0
    val = set(groups[:nval])
    counts = {n: 0 for n in names}
    for split in ("train", "val"):
        os.makedirs(os.path.join(out, "images", split), exist_ok=True)
        os.makedirs(os.path.join(out, "labels", split), exist_ok=True)
    for k, it in enumerate(items):
        split = "val" if it.group in val else "train"
        with Image.open(it.path) as im:
            im = im.convert("L")
            if it.crop:
                im = im.crop(tuple(int(round(v)) for v in it.crop))
            W, H = im.size
            s = 1024.0 / max(W, H)
            if s < 1:
                im = im.resize((max(1, int(W * s)), max(1, int(H * s))), Image.LANCZOS)
            im.convert("RGB").save(os.path.join(out, "images", split, "%06d.jpg" % k), quality=92)
        rows = []
        for (c, x0, y0, x1, y1) in it.boxes:
            x0, y0, x1, y1 = max(0, x0), max(0, y0), min(W, x1), min(H, y1)
            if x1 - x0 < 2 or y1 - y0 < 2 or c not in names:
                continue
            rows.append("%d %.6f %.6f %.6f %.6f" % (names.index(c), (x0 + x1) / 2 / W, (y0 + y1) / 2 / H, (x1 - x0) / W, (y1 - y0) / H))
            if split == "train":
                counts[c] += 1
        open(os.path.join(out, "labels", split, "%06d.txt" % k), "w").write("\n".join(rows) + ("\n" if rows else ""))
    if not val:   # too few to hold any back: check on the training pictures (says so in the report)
        for f in ("images", "labels"):
            shutil.rmtree(os.path.join(out, f, "val"))
            shutil.copytree(os.path.join(out, f, "train"), os.path.join(out, f, "val"))
    with open(os.path.join(out, "data.yaml"), "w", encoding="utf-8") as y:
        y.write("path: %s\ntrain: images/train\nval: images/val\nnames:\n" % out)
        for i, n in enumerate(names):
            y.write('  %d: "%s"\n' % (i, n.replace('"', "'")))
    return counts, len(groups) - nval, nval


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--hataba", default="/content/drive/MyDrive/Hataba")
    ap.add_argument("--work", default="/content/study")
    ap.add_argument("--dentex", action="store_true", help="also study DENTEX (CC BY-NC-SA 4.0, non-commercial)")
    ap.add_argument("--model", default="yolo11s.pt")
    ap.add_argument("--epochs", type=int, default=80)
    ap.add_argument("--imgsz", type=int, default=640)
    ap.add_argument("--dry", action="store_true", help="build the training set only")
    a = ap.parse_args()
    os.makedirs(a.work, exist_ok=True)

    print("Gathering what Hataba studies:")
    items = lessons(a.hataba)
    sources = [{"name": "Dr. Elhattab's own outlines", "licence": "his own"}] if items else []
    if a.dentex:
        got = dentex(a.work, os.environ.get("HF_TOKEN") or None)
        if got:
            items += got
            sources.append({"name": "DENTEX (Hamamci et al., MICCAI 2023)", "licence": "CC BY-NC-SA 4.0"})
    got = extras(a.hataba, a.work)
    if got:
        items += got
        sources.append({"name": "Extra datasets in Hataba/study/extra", "licence": "see each dataset"})

    boxes = sum(len(i.boxes) for i in items)
    if boxes < 30:
        print("\nOnly", boxes, "outlines so far. Hataba needs at least 30 (a few hundred makes him useful)." +
              ("" if a.dentex else " Or set USE_DENTEX = True to study DENTEX too."))
        print("Draw around more findings with the teach pen (G) in the viewer, then More > Save Hataba's lessons.")
        sys.exit(1)

    found = []
    for i in items:
        for b in i.boxes:
            if b[0] not in found:
                found.append(b[0])
    names = [c for c in CLASSES if c in found] + [c for c in found if c not in CLASSES]
    data = os.path.join(a.work, "data")
    counts, ntr, nval = write(items, data, names)
    print("\nTraining set: %d X-rays to learn from, %d held back to test him." % (ntr, nval))
    for n in names:
        print("  %-20s %5d outlines" % (n, counts[n]))
    if a.dry:
        print("Dry run: built the set in", data)
        return

    from ultralytics import YOLO
    model = YOLO(a.model)
    model.train(data=os.path.join(data, "data.yaml"), epochs=a.epochs, imgsz=a.imgsz, batch=16, patience=25,
                flipud=0.5, fliplr=0.5, degrees=10, hsv_h=0, hsv_s=0, hsv_v=0.3, mosaic=1.0,
                project=os.path.join(a.work, "runs"), name="study", exist_ok=True, plots=False)
    best = os.path.join(a.work, "runs", "study", "weights", "best.pt")
    model = YOLO(best)
    m = model.val(data=os.path.join(data, "data.yaml"), imgsz=a.imgsz, plots=False)
    ap50 = {}
    try:
        for k, v in zip(m.box.ap_class_index, m.box.ap50):
            ap50[names[int(k)]] = round(float(v), 3)
    except Exception as e:
        print("Could not read the per-finding scores:", e)
    onnx = model.export(format="onnx", imgsz=a.imgsz, opset=12, simplify=True, dynamic=False)

    out = os.path.join(a.hataba, "findings")
    os.makedirs(out, exist_ok=True)
    for f in ("hataba-findings.onnx", "findings.json"):
        if os.path.exists(os.path.join(out, f)):
            shutil.copy(os.path.join(out, f), os.path.join(out, f.replace(".", "-old.", 1)))
    shutil.copy(onnx, os.path.join(out, "hataba-findings.onnx"))
    info = {
        "version": int(time.time() * 1000), "made": datetime.datetime.now().isoformat(timespec="seconds"), "where": "colab",
        "imgsz": a.imgsz, "names": names, "map50": ap50, "counts": counts, "images": ntr, "tested": nval,
        "testedOnTraining": nval == 0, "conf": 0.35, "model": a.model, "sources": sources,
    }
    json.dump(info, open(os.path.join(out, "findings.json"), "w", encoding="utf-8"), indent=1)
    print("\nREPORT CARD (how often his boxes match the test outlines, mAP@50):")
    for n in names:
        print("  %-20s %s" % (n, ("%d%%" % round(100 * ap50[n])) if n in ap50 else "-"))
    if nval == 0:
        print("  (Too few X-rays to hold any back, so these were tested on the ones he studied: expect lower in real use.)")
    print("\nNEW TRAINED EYE SAVED to", out, "- the app picks it up by itself through Google Drive.")


if __name__ == "__main__":
    main()
