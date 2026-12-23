> **Start here: [docs/handbook/HANDBOOK.md](docs/handbook/HANDBOOK.md)** (build, release, fix, move data, restore backups for every app, including Elhattab X-Ray and Hataba) and the auto-generated [docs/handbook/REFERENCE.md](docs/handbook/REFERENCE.md).

# Elhattab Portals

Windows app that shows the clinic portals as browser-style tabs.

## Install on a PC (once)
1. Open the **Releases** page of this repository, download `ElhattabPortals.zip`.
2. Right-click the zip, **Extract All**, open the folder, double-click **Install.cmd**.
3. Use the **Elhattab Portals** shortcut on the Desktop.

## Updates
The app checks this repository's latest Release at start and every 4 hours (10 minutes after a failed check), downloads it, and installs it the next time the app opens, when you press **Update ready**, or when nobody has used the PC for 2 hours. Nothing to reinstall.

## Publish a new version
Any push to `main` that raises `<Version>` in `ClinicBrowser/ClinicBrowser.csproj` is built and released automatically. Easiest: double-click `Publish-Update.cmd` on a PC that has Git for Windows, type the new version and a one-line note. The note is shown once to users after they update (`ClinicBrowser/whatsnew.txt`). To roll back, delete that Release on GitHub.

## Admin
Gear icon (or Ctrl+Shift+A), PIN protected: Messages on/off, start with Windows, full screen, keep running by the clock, automatic sign-out, activity log, check for updates. The app opens one site, the clinic app (`AppConfig.OneAppUrl`).

`server_AppLinks.gs` is the file to add to the clinic Apps Script project (for sharing the list between PCs).

---

# KP Sensor Helper

Small app by the clock (system tray) for the X-ray PC running KP Dental:

- **Keep sensor open** – presses *Open* on the Acquisition tab whenever the sensor isn't open (never presses *Close*).
- **Full screen new X-rays** – clicks each new X-ray so KP Dental shows it big.
- **Clear view when 6 images** – presses KP Dental's *Clear* when the view is full. Clear only hides images; nothing is deleted.

Right-click the icon to tick/untick each option. Shortcuts: Ctrl+Alt+O / F / A toggle the three options, Ctrl+Alt+S open sensor now, Ctrl+Alt+L show newest X-ray, Ctrl+Alt+C clear now.

## Install (once, on the X-ray PC)
1. Releases → newest **KP Sensor Helper** (tag `kp-v…`) → download `KPSensorHelper.zip`, extract.
2. Double-click **Install.cmd**, click **Yes** once. It runs as admin at every log-on with no more prompts (needed because KP Dental runs as admin).
3. Right-click the icon → **Setup → Teach: newest X-ray**, then **Teach: Clear button** (one time).

## Updates
Checks Releases tagged `kp-v*` at start and every 4 hours; installs when no X-ray has been taken for a few minutes. To publish: raise `<Version>` in `KPHelper/KPHelper.csproj` (and edit `KPHelper/whatsnew.txt`), push to `main`. These releases are not marked "latest", so Elhattab Portals keeps updating normally.

Settings and log: `C:\ProgramData\KPSensorHelper`.

---

# Elhattab X-Ray

X-ray viewer and patient list for the X-ray PC, working on KP Dental's own data.

- **KP Dental data folder** (Settings): the folder with KP's `sqlite\ypb.db` and `patients\`. When set, patients, X-rays, tooth labels, turns and notes are KP's own, read and written in KP's database, so both programs show the same. KP's database is backed up to `<app folder>\kp-backup` before the first change of each session and every 20 minutes. Nothing is ever deleted.
- **Recover old KP patients**: copies back patients and X-ray records from KP's own hourly backup (`db\...\DB_*.zip`) that KP's current database lacks (only adds).
- X-rays KP saves are picked up as they are written and filed to the patient open in this app.
- Viewer: length, canal length, angle, calibration, arrows and text, loupe, right-drag brightness/contrast, styles, thumbnail strip, copy/save/print.

Install: Releases → newest **Elhattab X-Ray** (tag `xr-v…`) → `ElhattabXRay.zip` → Install.cmd. Installs for the current Windows user in `%LOCALAPPDATA%\Programs\Elhattab X-Ray` (no admin rights), starts with Windows. Older copies in Program Files move themselves there on update.

Updates: checks Releases tagged `xr-v*` a few seconds after start and every 15 minutes, downloads in the background and installs by itself like Elhattab Portals: at the next start, or within a minute once nobody is clicking or typing (no X-ray in the last 3 minutes). If a new version fails to start 3 times, the previous one is put back. To publish: raise `<Version>` in `XRay/XRay.csproj`, edit `XRay/whatsnew.txt`, push to `main`.

---

# Elhattab Montage

Puts 1 to 12 photos into one picture (case photos for posts, before and after, print).

- Pick how many photos (1 to 12) and a layout; the neatest layouts come first.
- Drag a photo onto another to swap them, drag inside a photo to move it, mouse wheel to zoom. Right-click a photo to turn, mirror, show it whole, label it (Before, During, After, قبل, بعد or your own) or remove it.
- Spacing, outer border, rounded corners, background colour, numbers, a title above or under the photos, your name and logo on the picture. These settings are kept for next time.
- Sizes: square, Instagram portrait, story, wide, A4 for print at 300 dpi, or your own. Saves JPG or PNG, or copies the picture to paste in WhatsApp.
- Photos can be dropped on the window, or picked in File Explorer: right-click > Send to > Elhattab Montage.

Install: Releases → newest **Elhattab Montage** (tag `mt-v…`) → `ElhattabMontage.zip` → extract → Install.cmd. Installs for the current Windows user in `%LOCALAPPDATA%\Programs\Elhattab Montage` (no admin rights).

Updates: checks Releases tagged `mt-v*` a few seconds after start and every 4 hours, downloads in the background, and installs at the next start or when you click **Update ready**. To publish: raise `<Version>` in `Montage/Montage.csproj`, edit `Montage/whatsnew.txt`, push to `main`. Branches named `mt-*` build and test without releasing.

---

# Elhattab Before After

Makes the clinic TV's before and after pictures and films in the Gold Line design.

- Add a before and an after photo (or many at once: by file name they become before, after, before, after…), drag to move them, scroll to zoom, straighten, turn, mirror, show the whole photo, set its light. The original photos are never changed.
- Save a picture (4K or Full HD), a video of one case, or one loop video of all the ticked cases. The loop ends exactly where it starts. The doctor's name stays on screen all the time.
- Projects (`.ecases`) keep the photos inside. The work in progress is kept by itself.
- Play full screen on a second screen or TV.

Install: Releases → newest **Elhattab Before After** (tag `ba-v…`) → `ElhattabBeforeAfter.zip` → extract → Install.cmd (no admin rights). Settings, the draft and copies of the photos are in `%LOCALAPPDATA%\ElhattabBeforeAfter`.

Updates: asks GitHub for `ba-v*` tags when it opens and every half hour, downloads in the background, checks the checksum, and installs at the next start, on **Update ready**, or when nobody has touched the PC for 20 minutes. If a new version fails to start 3 times, the previous one is put back and that version is skipped. To publish: raise `<Version>` in `BeforeAfter/BeforeAfter.csproj`, edit `BeforeAfter/whatsnew.txt`, push to `main`. Branches named `ba-*` build and test without releasing. Never commit patient photos: the self-test draws its own.
