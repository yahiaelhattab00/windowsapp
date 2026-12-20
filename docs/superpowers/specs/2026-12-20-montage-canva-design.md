# Elhattab Montage 2.0 — "like Canva" (design)

Approved by Yahia on 2026-12-20 ("do it") from the design proposed in chat.

## Why
Yahia makes case posts (before/after, steps, announcements) for his Instagram and Facebook
(@yahiaelhattab). Montage 1.1 can only tile photos in a fixed grid with one title line and a
corner watermark. He wants posts that look *designed*, the way Canva lets you lay them out.

## Goals
- Keep the grid as the quick start: pick a count and layout, drop photos in.
- On top of the grid, free **items** that can be moved, resized, rotated, stacked:
  text boxes, shapes and arrows, simple icons, free photos, logo, watermark.
- Canva-style handling: drag, corner/side handles, rotate handle, snap guides to page centre,
  edges and other items, layers list (forward/back, lock, hide), duplicate, copy/paste,
  opacity, align, undo/redo, arrow-key nudge.
- Templates: Before/After, Case of the Week, Treatment Steps 1-2-3, Clinic Announcement, in the
  clinic's green and gold with his name, handle and logo filled in; save own design as template.
- Backgrounds: solid, gradient, or a blurred photo from the page.
- Pages: several pages in one project (Instagram carousel); save all pages at once.
- Old 1.x projects and drafts open unchanged. Ships as 2.0.0 through the existing auto-update.

## Non-goals
- No online stock photos/fonts library, no accounts, no cloud sync, no video/animation.
- No drawing of brand logos (Instagram/WhatsApp glyphs); generic icons only.
- No rewrite of the photo editor, RAW, social sizes or updater: they stay as they are.

## Anti-goals (a failure even if it "works")
- An old project opening differently, or losing a photo or edit.
- The quick grid montage becoming slower or harder than in 1.1.
- Saved pictures not matching what is on screen.

## Constraints
- Existing app: WinForms, .NET Framework 4.8, GDI+, single self-contained exe, built and
  self-tested on GitHub Actions (`montage.yml`), released as `mt-v<version>`.
- Same renderer draws screen and saved picture (scale factor), so items must render through it.
- Sizes stay resolution-independent (thousandths of the page's short side), so a post resized to
  another social size keeps its look.

## Approaches considered
1. **Extend the WinForms app with an item layer (chosen).** Add items to the model and renderer,
   item editing to the canvas, new side panels. Keeps the exe, installer, updater, self-test and
   all 1.1 features. GDI+ is enough for text, outlines, shapes, rotation.
2. Rewrite the editor as a web page inside WebView2. Easier rich UI, but a second tech stack,
   a new runtime dependency on the clinic PC, and every 1.1 feature to redo. Rejected: big risk
   for no gain the user asked for.
3. Only add more fixed options (more title positions, stickers in corners). Cheap, but not Canva:
   nothing moves freely. Rejected: doesn't meet the goal.

## Design (decisions)
- **Model.** `Document { List<Project> Pages }`; each page is today's `Project` (slots, layout,
  style) plus `List<Item> Items`. Item centre is stored as a fraction of page width/height, size
  and font size in thousandths of the short side, rotation in degrees. Kinds: Text, Shape, Icon,
  Photo, Logo. Photo items reuse `Slot` (photo, edit, zoom/pan/turn/flip).
- **Style additions:** background kind (solid/gradient/blur), second colour, gradient angle,
  which photo to blur.
- **Rendering order:** background → grid photos → 1.x title/watermark/logo (still supported) →
  items in list order. Selection handles and guides are drawn by the view only.
- **Text:** width set by the box, height follows the text; corner handles scale font and width,
  side handles change width. Font, size, bold, italic, alignment, colour, outline, shadow, box
  behind text (colour, rounding), line spacing. Arabic shows right-to-left automatically.
  Double-click to type on the page.
- **Shapes:** rectangle, rounded rectangle, circle, triangle, star, line, arrow, double arrow;
  fill, outline colour and width, dashed.
- **Icons** (drawn by code): tooth, check, cross, star, heart, sparkle, phone, location, clock,
  calendar, at-sign, arrow.
- **1.x watermark/logo/title** become movable on request ("Make movable" turns them into items);
  "Add → My watermark" adds his saved watermark as items.
- **Left panel tabs:** Layout (today's count + layouts), Templates, Text, Elements, Layers,
  Background. **Right panel:** properties of the selected item, or today's settings.
- **Pages strip** under the canvas: thumbnails, add, duplicate, delete, move left/right.
  Picture size applies to all pages. Save picture / Copy / Several sizes work on all pages
  when there are several (files numbered).
- **Project file v2** (`Elhattab Montage project 2`): pages, items and their photos inside the
  same zip; v1 files still load as one page. Own templates are project files in the app's
  `templates` folder with grid photos left out.
- **Self-test** grows: every item kind and template rendered to pictures, v2 round-trip, v1
  file still opens, window screenshots with items and pages.

## Left to the builder
Exact panel layout and wording (plain English, like 1.1), icon shapes, snapping distance,
template details within the clinic colours, keyboard shortcuts beyond the common ones.
