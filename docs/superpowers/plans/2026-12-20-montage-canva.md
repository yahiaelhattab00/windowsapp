# Elhattab Montage 2.0 (like Canva) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add free, movable items (text, shapes, icons, photos, logo), templates, backgrounds and pages on top of the 1.1 grid montage.

**Architecture:** Items live in the model next to the grid slots and are drawn by the same `Renderer` (screen and saved picture). `MontageView` gets an item layer for select/move/resize/rotate/snap. `MainForm` holds a `Document` of pages and gains left tabs, an item properties panel and a pages strip. Project file v2 stores pages and items; v1 still loads.

**Tech Stack:** C# (latest), WinForms, .NET Framework 4.8, GDI+. Tests: the app's own `--selftest` run by `.github/workflows/montage.yml` on `windows-latest` (pictures pushed to branch `montage-selftest`). Local compile check with Mono `mcs`.

**Spec:** `docs/superpowers/specs/2026-12-20-montage-canva-design.md`

## Global Constraints
- Version `2.0.0` in `Montage/Montage.csproj`; release tag `mt-v2.0.0` happens on merge to main.
- Plain-English UI wording like 1.1; no brand logos drawn.
- Sizes in thousandths (‰) of the page short side (`Style.Unit`); item centre as fraction 0..1 of page width/height.
- v1 project files (`Elhattab Montage project 1`) must open and render as before.
- Max 12 grid photos per page (`MainForm.MaxPhotos`).

## Review Focus
- An old 1.1 project/draft opens with the same picture → self-test writes a v1 file by hand and compares thumbnails (Task 3).
- Changing picture size (e.g. square → story) keeps items on the page and in proportion → self-test renders an item page at 1080×1080 and 1080×1920 and checks every item's bounds stay inside (Task 2).
- Arabic text in a text item renders right-to-left and with outline → included in the item sheet (Task 2).
- Undo after moving/deleting an item restores it exactly → self-test via `MainForm` API (Task 5).
- Many pages saved at once produce numbered files of the right size → self-test (Task 6).

---

### Task 1: Item model and Document
**Files:** Create `Montage/Items.cs`; Modify `Montage/Model.cs`
**Produces:**
- `enum ItemKind { Text, Shape, Icon, Photo, Logo }`, `enum ShapeKind { Rect, RoundRect, Ellipse, Triangle, Star, Line, Arrow, DoubleArrow }`, `enum IconKind { Tooth, Check, Cross, Star, Heart, Sparkle, Phone, Location, Clock, Calendar, At, Arrow }`, `enum TextAlign { Left, Center, Right }`.
- `sealed class Item` with public fields: `Kind, X, Y (0..1 centre), W, H (‰), Rotation, Opacity (0..100), Locked, Hidden, Name`; text: `Text, Font, FontSize (‰), Bold, Italic, Align, LineSpacing (%), Color, OutlineColor, Outline (‰), Shadow, BoxColor (ARGB, 0 = none), BoxRound (‰)`; shape: `Shape, Fill, Stroke, StrokeWidth (‰), Dashed, Round (‰)`; icon: `Icon`; logo: `LogoPath`; photo: `Slot Slot` (null for other kinds), `Border (‰), BorderColor`. `Item Clone()`.
- `Project.Items : List<Item>`; `Project.Clone()` deep-copies items.
- `Style` new fields: `BackKind (0 solid,1 gradient,2 blur)`, `BackColor2`, `BackAngle`, `BlurPhoto` (grid index).
- `sealed class Document { List<Project> Pages; Document Clone(); }`.
- [ ] Self-test: `Item` KV round-trip (`KV.Write`/`KV.Read`) equal; `Project.Clone()` items are new instances.
- [ ] Implement; compile with mcs; commit.

### Task 2: Draw items and backgrounds
**Files:** Create `Montage/ItemRenderer.cs`; Modify `Montage/Renderer.cs`
**Produces:** `ItemRenderer.Draw(Graphics g, Item it, Style st, float scale, bool full)`; `ItemRenderer.Box(Item it, Style st) : RectangleF` (unrotated box in page px, text height measured); `ItemRenderer.Corners(Item, Style) : PointF[4]`; `ItemRenderer.Hit(Item, Style, PointF pagePt) : bool`; `ItemRenderer.IconPath(IconKind) : GraphicsPath` in a 100×100 box. `Renderer.Draw` draws background kind first and items after the 1.x title/watermark/logo.
- [ ] Self-test `items.png`: one of every kind incl. Arabic outlined text, rotated shape, arrow, all icons; same page at 1080×1080 and 1080×1920, assert each item's corners inside the page.
- [ ] Self-test `backgrounds.png`: gradient and blur; assert blur page pixel ≠ plain background colour.
- [ ] Implement; compile; commit.

### Task 3: Project file v2
**Files:** Modify `Montage/ProjectFile.cs`
**Produces:** `ProjectFile.Save(Document d, string path, Bitmap thumb)`, `ProjectFile.Load(string path, List<string> problems) : Document`; header `Elhattab Montage project 2`; sections `[page]`, `[style]`, `[slot]`, `[edit]`, `[item]`, `[itemslot]`, `[itemedit]`; photos at `photos/<page>-<i>.<ext>` and `photos/<page>-item<j>.<ext>`. v1 text loads as one page.
- [ ] Self-test: 2-page doc with items (one photo item) round-trips: page count, item KV, thumbnails diff ≤ 6. Hand-written v1 zip opens as one page with same thumb.
- [ ] Implement; compile; commit.

### Task 4: Canvas item editing
**Files:** Modify `Montage/MontageView.cs`
**Produces:** `int SelectedItem` (−1 none); events `ItemSelectionChanged`, `ItemDoubleClicked(int)`, `ItemMenuRequested(int, Point)`; move (drag), 8 resize handles (corner keeps ratio; text corner scales font), rotate handle (Shift snaps 15°), snap to page centre/edges and other items within 6 screen px with guide lines; locked items can be selected but not moved; hidden items ignored; inline text editing via an overlay `TextBox` (`BeginTextEdit(int)`). Public for tests: `PagePoint(Point screen)`, `ScreenPoint(PointF page)`, `HitItem(Point screen)`.
- [ ] Self-test: in a shown MainForm, `HitItem` at an item's screen centre returns it; simulated drag via `View.TestDrag(from,to)` moves the item by the expected page distance (±2 px).
- [ ] Implement; compile; commit.

### Task 5: MainForm: document, panels, layers
**Files:** Modify `Montage/MainForm.cs`; Create `Montage/ItemPanel.cs` (right-panel item properties), `Montage/SidePanels.cs` (left tabs: Layout, Templates, Text, Elements, Layers, Background)
**Produces:** `_doc : Document`, `_page : int`; undo snapshots `Document`; item commands `AddItem(Item)`, `DeleteItem()`, `DuplicateItem()`, `MoveItemLayer(int delta)`, `AlignItem(string how)`, Ctrl+C/V/D/Delete/arrows on items; "Make movable" for 1.x watermark/logo/title; "Add → My watermark".
- [ ] Self-test: add text item, move, undo → back at original X/Y; delete, undo → restored; `window_items.png` with a selected text item.
- [ ] Implement; compile; commit.

### Task 6: Templates and pages
**Files:** Create `Montage/Templates.cs`; Modify `Montage/MainForm.cs`
**Produces:** `Templates.BuiltIn() : List<Tuple<string, Func<Style, Project>>>` (Before/After, Case of the Week, Treatment Steps 1-2-3, Clinic Announcement), `Templates.SaveOwn(Project, name)`, `Templates.Own()`; template picker dialog; pages strip (add, duplicate, delete, move, select); save picture / copy / several sizes over all pages (`name 1.jpg`, `name 2.jpg`…).
- [ ] Self-test: each template renders with sample photos to `template_<n>.jpg`; 3-page doc saved via `MainForm.SavePages(dir, base)` gives 3 files of the page size.
- [ ] Implement; compile; commit.

### Task 7: Release
**Files:** `Montage/Montage.csproj` (2.0.0), `Montage/whatsnew.txt`
- [ ] Push branch `mt-2.0.0`; CI self-test passes; inspect pictures on `montage-selftest`.
- [ ] Merge to main (user's standing permission) → release `mt-v2.0.0`.
