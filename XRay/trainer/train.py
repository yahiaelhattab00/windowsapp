#!/usr/bin/env python3
"""Hataba's trainer: teaches Hataba's own X-ray brain from the X-rays Dr. Yahia labelled or turned by hand.

The Elhattab X-Ray app exports the labelled X-rays (no names, no patient details) as
  <data>/images/*.jpg   - each X-ray turned the right way (crowns of upper teeth down)
  <data>/labels.csv     - file, group (anonymous patient code), jaw, side, pos
                          (jaw/side/pos are empty for X-rays he only turned by hand: they teach turning)

This script fine-tunes an image network with four answers (--brain):
  small - MobileNetV3-small on 224 px pictures (quick on any processor; the clinic PC default)
  big   - EfficientNet-B0 on 320 px pictures (sees finer detail; the default on a GPU such as Colab's.
          The app runs it on the clinic PC's graphics card when it has one)
It answers:
  turn  - how far the picture must be turned clockwise (0, 90, 180, 270)
  jaw   - upper / lower
  side  - patient's right / left
  pos   - tooth position 1..8 (1 central incisor .. 8 third molar)
and saves hataba-brain.onnx + model.json into <out>, ONLY if it beats the brain already there
on the same test X-rays. Runs on Google Colab (GPU) or on the clinic PC (CPU, overnight).
"""
import argparse, csv, json, os, random, shutil, sys, time, zlib
from datetime import datetime

import numpy as np
from PIL import Image, ImageEnhance, ImageOps

import torch
import torch.nn as nn
import torch.nn.functional as F
import torchvision

SIZE, MEAN, STD = 224, 0.5, 0.25
BRAINS = {"small": 224, "big": 320}


def set_size(n):
    global SIZE
    SIZE = int(n)
JAWS, SIDES = ["Upper", "Lower"], ["Right", "Left"]


def letterbox(img):
    """Fit into SIZE x SIZE on black, keeping its shape (the app does exactly the same)."""
    w, h = img.size
    s = SIZE / max(w, h)
    nw, nh = max(1, round(w * s)), max(1, round(h * s))
    img = img.resize((nw, nh), Image.BOX)
    c = Image.new("L", (SIZE, SIZE), 0)
    c.paste(img, ((SIZE - nw) // 2, (SIZE - nh) // 2))
    return c


def to_array(img):
    a = np.asarray(img, dtype=np.float32) / 255.0
    return ((a - MEAN) / STD)[None]


def turn_ccw(img, k):
    for _ in range(k % 4):
        img = img.transpose(Image.ROTATE_90)  # PIL ROTATE_90 is counter-clockwise
    return img


def read_rows(data):
    rows = []
    with open(os.path.join(data, "labels.csv"), newline="", encoding="utf-8") as f:
        for r in csv.DictReader(f):
            p = os.path.join(data, "images", r["file"])
            if not os.path.exists(p):
                continue
            jaw = JAWS.index(r["jaw"]) if r.get("jaw") in JAWS else -1
            side = SIDES.index(r["side"]) if r.get("side") in SIDES else -1
            pos = int(r["pos"]) - 1 if r.get("pos", "0").isdigit() and 1 <= int(r["pos"]) <= 8 else -1
            rows.append(dict(path=p, group=r.get("group") or r["file"], jaw=jaw, side=side, pos=pos))
    return rows


def split(rows, seed=7):
    val = [r for r in rows if zlib.crc32(r["group"].encode()) % 100 < 15]
    if len(val) < max(10, len(rows) // 12):  # too few patients for a fair split: split by X-ray
        rnd = random.Random(seed)
        rs = rows[:]
        rnd.shuffle(rs)
        n = max(10, len(rs) * 15 // 100)
        return rs[n:], rs[:n]
    vs = set(id(r) for r in val)
    return [r for r in rows if id(r) not in vs], val


class Data(torch.utils.data.Dataset):
    def __init__(self, rows, train):
        self.rows, self.train = rows, train
        self.items = [(i, 0) for i in range(len(rows))] if train else [(i, k) for i in range(len(rows)) for k in range(4)]

    def __len__(self):
        return len(self.items)

    def __getitem__(self, n):
        i, k = self.items[n]
        r = self.rows[i]
        img = Image.open(r["path"]).convert("L")
        side = r["side"]
        if self.train:
            if random.random() < 0.5:  # a mirror image is the other side of the mouth
                img = ImageOps.mirror(img)
                if side >= 0:
                    side = 1 - side
            img = ImageEnhance.Brightness(img).enhance(random.uniform(0.75, 1.25))
            img = ImageEnhance.Contrast(img).enhance(random.uniform(0.7, 1.35))
            g = random.uniform(0.75, 1.35)
            img = img.point(lambda v: int(255 * (v / 255.0) ** g))
            w, h = img.size
            s = random.uniform(0.82, 1.0)
            cw, ch = int(w * s), int(h * s)
            x0, y0 = random.randint(0, w - cw), random.randint(0, h - ch)
            img = img.crop((x0, y0, x0 + cw, y0 + ch))
            img = img.rotate(random.uniform(-12, 12), resample=Image.BILINEAR, fillcolor=0)
            k = random.randrange(4)
        img = turn_ccw(img, k)  # needs k*90 clockwise to be right again
        x = torch.from_numpy(to_array(letterbox(img)))
        return x, k, r["jaw"], side, r["pos"]


class Net(nn.Module):
    def __init__(self, kind="small", pretrained=True):
        super().__init__()
        make, width = (torchvision.models.efficientnet_b0, 1280) if kind == "big" else (torchvision.models.mobilenet_v3_small, 576)
        m = None
        if pretrained:
            try:
                m = make(weights="DEFAULT")
            except Exception as e:
                print("Could not download the pretrained network (" + str(e) + "); starting from scratch.")
        if m is None:
            m = make(weights=None)
        self.features = m.features
        self.neck = nn.Sequential(nn.AdaptiveAvgPool2d(1), nn.Flatten(), nn.Linear(width, 256), nn.Hardswish(), nn.Dropout(0.25))
        self.turn, self.jaw, self.side, self.pos = nn.Linear(256, 4), nn.Linear(256, 2), nn.Linear(256, 2), nn.Linear(256, 8)
        self.register_buffer("im_mean", torch.tensor([0.485, 0.456, 0.406]).view(1, 3, 1, 1))
        self.register_buffer("im_std", torch.tensor([0.229, 0.224, 0.225]).view(1, 3, 1, 1))

    def forward(self, x):
        x = x * STD + MEAN
        x = (x.repeat(1, 3, 1, 1) - self.im_mean) / self.im_std
        f = self.neck(self.features(x))
        return self.turn(f), self.jaw(f), self.side(f), self.pos(f)


class Exported(nn.Module):
    """What the app runs: probabilities, not raw scores."""

    def __init__(self, net):
        super().__init__()
        self.net = net

    def forward(self, image):
        t, j, s, p = self.net(image)
        return F.softmax(t, 1), F.softmax(j, 1), F.softmax(s, 1), F.softmax(p, 1)


def ce(logits, y):
    m = y >= 0
    if not m.any():
        return logits.sum() * 0
    return F.cross_entropy(logits[m], y[m])


def score_of(acc):
    parts, ws = [], []
    for k, w in (("turn", 1.0), ("jaw", 1.0), ("side", 1.0), ("pos", 0.6)):
        if acc.get(k) is not None:
            parts.append(acc[k] * w)
            ws.append(w)
    return sum(parts) / sum(ws) if ws else 0.0


def evaluate(predict, loader):
    """predict(x) -> 4 probability arrays. Turn on all 4 turns; place on the right-way-up picture."""
    hit = {k: 0 for k in ("turn", "jaw", "side", "pos")}
    tot = dict(hit)
    for x, k, jaw, side, pos in loader:
        t, j, s, p = predict(x)
        hit["turn"] += int((t.argmax(1) == k.numpy()).sum())
        tot["turn"] += len(k)
        up = (k == 0).numpy()
        for name, out, y in (("jaw", j, jaw), ("side", s, side), ("pos", p, pos)):
            y = y.numpy()
            m = up & (y >= 0)
            hit[name] += int((out.argmax(1)[m] == y[m]).sum())
            tot[name] += int(m.sum())
    return {k: (hit[k] / tot[k] if tot[k] else None) for k in hit}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--data", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--where", default="pc")
    ap.add_argument("--epochs", type=int, default=0)
    ap.add_argument("--force", action="store_true")
    ap.add_argument("--brain", choices=["auto", "small", "big"], default="auto",
                    help="auto = big on a GPU, small on a processor")
    a = ap.parse_args()

    random.seed(1)
    torch.manual_seed(1)
    dev = "cuda" if torch.cuda.is_available() else "cpu"
    if dev == "cpu":
        torch.set_num_threads(max(1, (os.cpu_count() or 2) - 1))
    kind = a.brain if a.brain != "auto" else ("big" if dev == "cuda" else "small")
    set_size(BRAINS[kind])
    rows = read_rows(a.data)
    turned_only = sum(1 for r in rows if r["jaw"] < 0 and r["side"] < 0)
    print("X-rays:", len(rows), "(" + str(turned_only) + " turned by hand, teaching turning only) | device:", dev, "| brain:", kind, SIZE, "px", flush=True)
    if len(rows) < 60:
        print("Hataba needs at least 60 X-rays, labelled or turned by hand, to train his brain (has " + str(len(rows)) + "). Use Teaching mode first.")
        sys.exit(3)
    tr, va = split(rows)
    print("Training on", len(tr), "· testing on", len(va), flush=True)
    epochs = a.epochs or (30 if dev == "cuda" else 14)
    workers = 2 if (dev == "cuda" and os.name != "nt") else 0
    tl = torch.utils.data.DataLoader(Data(tr, True), batch_size=32, shuffle=True, num_workers=workers, drop_last=len(tr) > 64)
    vl = torch.utils.data.DataLoader(Data(va, False), batch_size=64, shuffle=False, num_workers=workers)

    net = Net(kind).to(dev)
    back = list(net.features.parameters())
    head = [p for n, p in net.named_parameters() if not n.startswith("features.")]
    opt = torch.optim.AdamW([{"params": back, "lr": 4e-4}, {"params": head, "lr": 2e-3}], weight_decay=1e-4)
    sched = torch.optim.lr_scheduler.OneCycleLR(opt, max_lr=[4e-4, 2e-3], total_steps=epochs * max(1, len(tl)))

    def predict_torch(x):
        net.eval()
        with torch.no_grad():
            return [F.softmax(o, 1).cpu().numpy() for o in net(x.to(dev))]

    best, best_state, t0 = -1, None, time.time()
    for ep in range(epochs):
        net.train()
        total = 0.0
        for x, k, jaw, side, pos in tl:
            x, k, jaw, side, pos = x.to(dev), k.to(dev), jaw.to(dev), side.to(dev), pos.to(dev)
            t, j, s, p = net(x)
            loss = ce(t, k) + ce(j, jaw) + ce(s, side) + 0.7 * ce(p, pos)
            opt.zero_grad()
            loss.backward()
            opt.step()
            sched.step()
            total += float(loss)
        acc = evaluate(predict_torch, vl)
        sc = score_of(acc)
        print("epoch %d/%d  loss %.3f  test: %s  score %.3f  (%.0fs)" % (ep + 1, epochs, total / max(1, len(tl)),
              " ".join("%s %s" % (k, "-" if v is None else "%.0f%%" % (100 * v)) for k, v in acc.items()), sc, time.time() - t0), flush=True)
        if sc > best:
            best, best_acc = sc, acc
            best_state = {k: v.detach().cpu().clone() for k, v in net.state_dict().items()}

    net.load_state_dict(best_state)
    net = net.cpu().eval()
    os.makedirs(a.out, exist_ok=True)
    tmp = os.path.join(a.out, "hataba-brain.onnx.new")
    dummy = torch.zeros(1, 1, SIZE, SIZE)
    kw = dict(input_names=["image"], output_names=["turn", "jaw", "side", "pos"], dynamic_axes={"image": {0: "n"}}, opset_version=17)
    try:
        torch.onnx.export(Exported(net), dummy, tmp, dynamo=False, **kw)
    except TypeError:
        torch.onnx.export(Exported(net), dummy, tmp, **kw)

    # the brain already in use, checked on the same test X-rays: only replace it with a better one
    old_path = os.path.join(a.out, "hataba-brain.onnx")
    old_score = None
    if os.path.exists(old_path) and not a.force:
        try:
            import onnxruntime as ort
            sess = ort.InferenceSession(old_path, providers=["CPUExecutionProvider"])
            old_size = SIZE
            try:
                with open(os.path.join(a.out, "model.json")) as f:
                    old_size = int(json.load(f).get("size", 224))
            except Exception:
                pass
            new_size = SIZE
            set_size(old_size)  # the old brain sees the test X-rays at its own size
            try:
                vl_old = torch.utils.data.DataLoader(Data(va, False), batch_size=64, shuffle=False, num_workers=workers)
                old = evaluate(lambda x: sess.run(None, {"image": x.numpy().astype(np.float32)}), vl_old)
            finally:
                set_size(new_size)
            old_score = score_of(old)
            print("Brain in use now scores %.3f on the same test; new one %.3f" % (old_score, best), flush=True)
        except Exception as e:
            print("Could not test the old brain (" + str(e) + ")")
    if old_score is not None and best < old_score - 0.005:
        os.remove(tmp)
        print("KEPT the old brain: the new one isn't better yet. Label more X-rays and train again.")
        sys.exit(4)

    info = dict(version=int(time.time()), made=datetime.now().isoformat(timespec="seconds"), where=a.where,
                examples=len(rows), trained=len(tr), tested=len(va), epochs=epochs, acc=best_acc, score=best,
                size=SIZE, mean=MEAN, std=STD, brain=kind, previous_score=old_score)
    os.replace(tmp, old_path)
    with open(os.path.join(a.out, "model.json.new"), "w") as f:
        json.dump(info, f, indent=1)
    os.replace(os.path.join(a.out, "model.json.new"), os.path.join(a.out, "model.json"))
    print("NEW BRAIN SAVED: score %.3f · %s" % (best, json.dumps(best_acc)), flush=True)


if __name__ == "__main__":
    main()
