# Reference (generated)

> Made by `tools/docs-gen.mjs` from the code on every push to `main`. Do not edit by hand: change the code or the
> generator. The how-to guide is [HANDBOOK.md](HANDBOOK.md).

Commit: `01c600f` · 2026-12-31

## Apps and current versions

| App | Folder | Version | Release tag | Download | Built by | What's new (first line) |
|---|---|---|---|---|---|---|
| Elhattab Before After | `BeforeAfter/` | 1.2.0 | `ba-v…` | `ElhattabBeforeAfter.zip` | `beforeafter.yml` | Elhattab Before After 1.2.0 |
| ElhattabPortals | `ClinicBrowser/` | 1.10.0 | `v…` | `ElhattabPortals.zip` | `build.yml` | Messages: you can now edit a message after sending it. The Doctor can edit any message. |
| KP Sensor Helper | `KPHelper/` | 1.4.1 | `kp-v…` | `KPSensorHelper.zip` | `kphelper.yml` | The app now sends crash reports and simple usage counts to Claude by itself, so problems can be found and fixed. No pati |
| Elhattab Montage | `Montage/` | 2.0.1 | `mt-v…` | `ElhattabMontage.zip` | `montage.yml` | The app now sends crash reports and simple usage counts to Claude by itself, so problems can be found and fixed. No pati |
| Elhattab X-Ray | `XRay/` | 3.16.0 | `xr-v…` | `ElhattabXRay.zip` | `xray.yml` | Case status: on a patient's page, press Status and choose Done, Postponed, Cancelled, No show or Scheduled. It is saved  |
| ElhattabSensor (part of Elhattab X-Ray) | `XRaySensor/` | 2.7.0 | `xr-v…` | `ElhattabXRay.zip` | `xray.yml` |  |

## Checks run before each release (GitHub Actions)

### `beforeafter.yml`: Elhattab Before After - build and release

Runs on pushes to: main, 'ba-*'

- Work out version
- Build
- Check output
- Make sure Windows' video part is on (server builds leave it off)
- Self-test (cropping, projects, pictures, video, updating, window)
- Share self-test pictures (test branches only)
- Package
- Publish release

### `build.yml`: Build and release

Runs on pushes to: main, 'portals-*'

- Work out version
- Build
- Check output
- Check loader is 64-bit
- Self-test
- Package
- Publish release

### `docs.yml`: Docs - refresh the generated reference

Runs on pushes to: main

- Generate
- Commit if changed

### `hataba-trainer.yml`: Hataba trainer - self test

Runs on pushes to: main, 'xray-*'

- Install (CPU)
- Train on a fake dataset
- Second run must test against the first brain
- Check the brain loads and answers
- Big brain trains, is tested against the small one, and loads at 320 px

### `kphelper.yml`: KP Sensor Helper - build and release

Runs on pushes to: main, 'kp-*'

- Work out version
- Build
- Check output
- Package
- Publish release

### `montage.yml`: Elhattab Montage - build and release

Runs on pushes to: main, 'mt-*'

- Work out version
- Build
- Add LibRaw (develops RAW camera files)
- Get a sample RAW for the test
- Check output
- Self-test (layouts, editor, RAW, projects, window)
- Share self-test pictures (test branches only)
- Package
- Publish release

### `xray.yml`: Elhattab X-Ray - build and release

Runs on pushes to: main, 'xray-*'

- Work out version
- Build
- Self-test (faint 16-bit X-rays come out clear)
- Self-test (sensor service never loses a picture)
- Self-test (sensor shots are kept and listed)
- Self-test (a home folder saved without its drive's \ is put right)
- Self-test (activity log - counting, masking, day file)
- Self-test (audit fixes - folder move, data file copies, sync never wipes, KP move all-or-nothing)
- Self-test (a clinic change KP's database refuses is kept and tried again)
- Self-test (a change in the clinic app starts a sync at once)
- Self-test (names typed with the wrong keyboard layout are found)
- Self-test (low dose - a cleaned half-dose X-ray is as clean as a full one)
- Self-test (X O - Hataba on Hard never loses)
- Self-test (autoclave records)
- Self-test (Hataba quiet rules)
- Self-test (Settings - every card in a topic, the scroll bar comes and goes)
- Self-test (New and Edit patient - Save always there, every field reached)
- Self-test (small windows and lists - buttons in sight, ticks, choices and keys work, light and dark)
- Self-test (patients page - the preview under the mouse)
- Self-test (compare view - Link, fit, dates)
- Smoke test (the app opens, keeps running, opens in safe mode after two crashes, and in light mode on a slow PC)
- Update test (an old copy downloads the newest release and installs it at its next start)
- Check output
- Package
- Publish release

## Elhattab X-Ray self-tests (`ElhattabXRay.exe <switch> <folder>`, exit code 0 = passed)

| Switch | Checks |
|---|---|
| `--selftest-levels` | writes report.txt there, exit code 0 = passed |
| `--selftest-compare` | Compare: Link, fit, dates, take off |
| `--selftest-preview` | patients page: the preview under the mouse |
| `--selftest-patientcard` | New / Edit patient: Save always there, every field reached |
| `--selftest-windows` | the small windows and lists, light and dark: buttons, ticks, keys, pictures |
| `--selftest-settings` | Settings: every card in a topic, the scroll bar comes and goes |
| `--selftest-xo` | X O: Hataba on Hard never loses |
| `--selftest-quiet` | Hataba: quiet rules, Do Not Disturb, retakes |
| `--selftest-autoclave` | autoclave records: reading, what to check, search, CSV and PDF |
| `--selftest-keyboard` | names typed with the wrong keyboard layout are found |
| `--selftest-lowdose` | low-dose clean-up and exposure reading on a made-up X-ray |
| `--selftest-safety` | folder move, data file copies, clinic sync never wipes |
| `--selftest-owed` | a clinic change KP's database refuses is kept and tried again |
| `--selftest-capture` | sensor shots: raw copies, ledger, listing |
| `--selftest-activity` | activity log: counting, masking, day file |
| `--selftest-live` | a change in the clinic app starts a sync at once |
| `--selftest-home` | a drive-relative home folder is put right |

## `XRay/`

| File | What it is |
|---|---|
| `Activity.cs` | Activity log (2.95): counts what is used on this PC and what goes wrong, one day at a time, so the doctor's Claude can read it and suggest fixes and updates. Kept in activity.json beside the settings (the last 10 days... |
| `Anatomy.cs` | How Hataba places an X-ray in the mouth, the way Dr. Yahia does: 1. Turned the right way (as the X-ray is shown): crowns pointing down = upper jaw, crowns up = lower jaw. 2. The main tooth is in the middle. Its distal... |
| `Assistant.cs` | One thing the assistant found, in the X-ray file's own pixels (so it stays put when the X-ray is turned). |
| `Autoclave.cs` | Autoclave records: reads the TXT file the autoclave (Joinchamp B23, and others that print the same record) saves on its USB flash for every cycle, checks each one, and makes the CSV and PDF reports. It only reads: not... |
| `AutoclavePage.cs` | The Autoclave page: choose the folder on the autoclave's USB flash, see how every cycle went and what to check, search, and save it as PDF or CSV. |
| `Avatar.cs` | Male / female for each patient. KP Dental saves "male" for everyone unless changed, so a confirmed choice (made here) wins, then KP's "female", then a guess from the first name. |
| `BackupView.cs` | One patient's X-rays straight from a backup (iCloud, USB…), to look only: nothing in the backup or in this PC's own library is changed. With edit: turn, brightness, teeth and note can be changed, and go to the clinic ... |
| `Brain.cs` | Hataba's trained brain: a small image network trained on the doctor's own labelled X-rays (on Google Colab or overnight on a clinic PC). It runs offline here, shared by every PC through the KP folder. Answers: how to ... |
| `Capture.cs` | Every picture the sensor service saves into the capture folder is written down here once it is in a patient's file (or the Inbox). Anything in the capture folder that isn't written down has not arrived yet: SensorHost... |
| `Cases.cs` | One case: how long you worked on a patient. Started by hand or by the first X-ray. |
| `ClinicEdits.cs` | Edits made on a PC outside the clinic (turn, look, teeth, note, drawings) reach the clinic PC. Only the fields that changed travel, each with the value it had before, through the clinic app (/_xr/edits); the X-ray's p... |
| `ClinicLive.cs` | One quiet connection to the clinic app, so a patient changed on a phone, the website or the other X-ray PC shows here within seconds. The clinic app only says "something changed" (no names, nothing about the patient);... |
| `ClinicSync.cs` | Keeps the patients in step with the clinic app (app.elhattab.online). The PC is linked once with a code the doctor makes in the clinic app, so no password is kept here; the clinic app's answer token is stored encrypte... |
| `CloudCopy.cs` | A copy of every X-ray outside the clinic, so a fire, theft or a dead disk never takes them. Runs on the one PC where it's turned on (the clinic server). Copies only what's new or changed, never deletes anything in the... |
| `CompareForm.cs` | Compare: up to six X-rays side by side (oldest on the left), each with its date and time under it. Link on (top right): zoom or move one and they all follow. Link off: each one zooms and moves on its own. + Add X-ray ... |
| `CrownFinder.cs` | Which way the crowns point on a new X-ray, as the sensor gives it. On this clinic's sensor the crowns are always on the right (teeth lying across the picture) or at the bottom (teeth standing up). Teeth make long edge... |
| `DataMove.cs` | Moves this app's folder (X-rays, photos, KP backups…) to another folder or drive: copies every file, checks each copy, then frees the old folder. Nothing is removed until its copy is checked. |
| `Density.cs` | Bone density read from the X-ray, with an ESTIMATED Misch class (D1–D5). A periapical X-ray has no Hounsfield units, so the grey value is measured against references in the same picture (air = the darkest 2%, enamel/m... |
| `Dialogs.cs` | Add / edit a patient. |
| `DriverBackup.cs` | A copy of KP Dental's sensor driver (FpdSys.dll and its files, plus the sensor's settings and calibration) kept next to this app's own data, so the sensor still works if KP Dental is removed, moved or damaged. SensorH... |
| `DriverCheck.cs` | Looks at the sensor's driver the way Windows sees it: KP's FpdSys.dll (version, date), the sensor on USB (Device Manager status and the Windows driver it uses), the sensor service, and the backups of the driver. Only ... |
| `Duplicates.cs` | Finds patients entered more than once (same name written a bit differently, or the same phone with the same first name) so they can be merged in one click, with the merge from Merges (which can be undone). |
| `Enhance.cs` | Makes sensor X-rays clear and sharp. Display only: files are never changed. The sensor's picture is optically soft (about 6 pixels of blur), so the blur is undone first (a Wiener deconvolution done with an FFT), with ... |
| `Exporter.cs` | Saving X-rays at full quality: 16-bit TIFF, DICOM (intra-oral X-ray) and PDF. The X-ray file itself is never changed; only the turn and mirror are applied. |
| `Fft.cs` | 2D FFT (radix 2) and the Wiener deconvolution that undoes the sensor's blur. |
| `Findings.cs` | Hataba's trained eye: a small YOLO detector trained on Google Colab (Hataba_Study.ipynb) from the doctor's own teach-pen outlines, plus open dental X-ray datasets he chooses. It boxes caries, periapical lesions, bone ... |
| `Hataba.cs` (Hataba) | Hataba (حطبة): the AI assistant as a little tooth with loupes. He stands in the corner of the main window and of the viewer, reads every X-ray with the doctor and tells him what he sees. One switch turns him (and the ... |
| `HatabaBook.cs` (Hataba) | Hataba's X-ray book: what dental radiology teaches about reading periapicals and bitewings, written for him in plain words (not copied from any textbook). He uses it to explain what he marks, to warn about look-alikes... |
| `HatabaCard.cs` (Hataba) | Hataba's card (2.76): opens when you click him. What he kept for you (with 👍 / 👎), today's X-rays and likely retakes, how often he's been right, and Quiz me / Do Not Disturb / Chat. Same retro look as his bubble. Th... |
| `HatabaChat.cs` (Hataba) | What Hataba can see right now (filled in by the window he stands in). |
| `HatabaFire.cs` (Hataba) | Retro pixel flames that rise up the bottom of a window for a few seconds when Hataba is furious. Only over the window he stands in (never the patient's screen), clicks go straight through it, and it ends by itself. Se... |
| `HatabaGames.cs` (Hataba) | Little games to play with Hataba between patients: Cavity bugs (zap the bugs before they eat the tooth), Brush · Floss · Bug (rock-paper-scissors, dental style), Which way up? (you and Hataba race to put your own X-ra... |
| `HatabaParty.cs` (Hataba) | Party games for 2 to 4 players on one PC, in English, with Hataba as the host: Hataba's quiz, Reaction race, Draw and guess, Connect four, Hataba says. Each player has one key: player 1 = A, player 2 = L, player 3 = Z... |
| `HatabaRetro.cs` (Hataba) | The retro look of what Hataba says: pixel letters, thick boxes, square buttons. |
| `HatabaRun.cs` (Hataba) | Super Hataba (سوبر حطبة): a side-scrolling jump-and-run game starring Hataba, in the games window. Three short levels (Smile Street, Plaque Caves, Sugar Mountain): run and jump, stomp cavity bugs and flying sugar cube... |
| `HatabaSmooth.cs` (Hataba) | The "Smooth" style of Hataba: a soft 3D tooth instead of pixels. His body, clothes and props are pictures (assets\hataba, drawn by tools\hataba-smooth); his face is drawn here, so his eyes follow the mouse and his mou... |
| `HatabaSound.cs` (Hataba) | Hataba's little retro sounds: 8-bit chirps made in code (no sound files), so they match his pixel look. Settings → Hataba → "His sounds": Normal, Soft or Off (kept per PC, because each PC has its own speakers). |
| `HatabaWardrobe.cs` (Hataba) | What Hataba wears. Automatic: holidays first (Ramadan lantern, Eid party hat, New Year Santa hat), then the weather in Damietta (umbrella when it rains, beanie and scarf when it's cold, sunglasses on a hot sunny day),... |
| `HatabaWipe.cs` (Hataba) | Hataba cleans the screen: pixel smudges and dust appear on the window, a cloth sweeps across in rows wiping them off, and sparkles twinkle where it's clean. About 4 seconds, only over the window he stands in (never th... |
| `HatabaXO.cs` (Hataba) | X O (tic-tac-toe): against Hataba (easy or hard) or two players on one PC. Click a square or press 1 to 9 (1 = top left, 9 = bottom right). Nothing here runs until the game is opened. |
| `HelpForm.cs` | Short how-to guides, plus "Report a problem", which saves a report file (the log with patient names taken out) on the Desktop for the doctor to send to whoever he chooses. Nothing is sent from here. |
| `HomeFix.cs` | "Move the program" to a drive's root (for example D:) used to save the new home as "D:Elhattab X-Ray\Home", with no "\" after the drive. Windows reads such a path from whatever folder is current on D:, which depends o... |
| `HoverPreview.cs` | Patients page: resting the mouse on a patient for 2 seconds shows who it is and the newest X-rays, without opening the file. It only shows: it never takes the keyboard or a click, and it goes away when the mouse leave... |
| `ICloudGet.cs` | A PC outside the clinic: brings the clinic's X-rays down from iCloud by itself (iCloud keeps them online until a file is read), newest first, and keeps the clinic's newest list of patients ready for the Clinic button ... |
| `Icons.cs` | One set of line icons for the whole app, drawn as shapes so they look the same on every PC and at every size (before 3.5 they were letters from three Windows fonts, each with its own weight). A button keeps its old le... |
| `ImageLoader.cs` | A grey X-ray image, 8 bits per pixel, row by row. |
| `ImageOps.cs` | The four one-click looks in the viewer (2.84): HD (KP Dental's HD view, the default), Endo (canals, files and apices), Inverse (HD in negative) and Color (HD with densities in colour). Each is just a saved Style, Filt... |
| `Install.cmd` |  |
| `Install.cs` | Where the app lives: the user's own folder (no admin rights needed to run or update), started with Windows from the user's Run key. |
| `KeyboardSwap.cs` | Names typed with the wrong keyboard layout: "hpl]" is احمد typed with the keyboard left on English (standard Arabic 101 layout), and "ؤاشقمثس" is "charles" typed on Arabic. The patient search also tries the text swapp... |
| `KpAcquisition.cs` | Brings KP Dental's window to the front and opens its Acquisition tab, the way KP Sensor Helper does: by the tab's place in KP Dental's window (measured on the X-ray PC) and its red icon once it is open. KP Dental runs... |
| `KpHd.cs` | KP Dental's HD look made by KP's own library, so it is identical to KP's viewer. KP's library is 32-bit, so ElhattabSensor.exe (32-bit) runs it: ElhattabSensor.exe --kphd. Each result is kept in &lt;Settings.Dir&gt;\k... |
| `KpLibrary.cs` | KP Dental's own data folder used directly, so both programs see the same patients, X-rays, teeth and notes. Layout: sqlite\ypb.db (patients, images, processing), patients\&lt;patient id&gt;\&lt;uuid&gt;.png (+ -zoom.p... |
| `KpLink.cs` | The link to KP Dental, which keeps driving the sensor in the background: notices each new X-ray file it saves and reads the sensor's state from its Open/Close button. Only reads KP Dental; never clicks it and never ch... |
| `KpTeacher.cs` | Hataba learns KP Dental's picture processing from the X-rays KP already processed: for every X-ray KP keeps a small processed copy ("-zoom.png") next to the raw file, exactly lined up. Each pair adds to a running leas... |
| `Lessons.cs` | What the doctor teaches Hataba by drawing on X-rays (the ✎ pen, key G). Each drawing is a "teach" mark: an outline in original-file pixels with what it is. Export writes them as a YOLO segmentation dataset (no names, ... |
| `Levels.cs` | The sensor sends its raw 16-bit levels, squeezed into the light end of the range (inverted 14-bit counts, about 49,000 to 65,535). Saved as they came, those files look almost white in Windows Explorer, KP Dental and e... |
| `Light.cs` | Light mode, for slower PCs: Hataba moves and redraws less, thinks on the processor (no graphics-card start-up), studies slowly and later, his surprise effects (fire, screen cleaning) stay off, and the clinic sync, clo... |
| `LowDose.cs` | Low-dose HD (2.91): the clean-up that lets a shorter exposure look as clean as a full one, and the exposure reading that tells you how short the timer can go. The maths is in LowDoseCore. The app can't change the dose... |
| `LowDoseCore.cs` | The maths of the low-dose clean-up and the exposure reading (2.91). Pure: pixels in, pixels out. A shorter exposure gives the sensor fewer X-ray photons, and the picture gets grainier (quantum mottle): the grain grows... |
| `MainForm.cs` | While the app is idle the assistant studies the doctor's labelled X-rays (low priority, a few per second). |
| `MenuLook.cs` | How every right-click and drop-down menu looks: the app's own colours (dark over the X-ray viewer and Compare), roomy rows, the keyboard shortcut in its own column at the right, and Delete / Remove in red. The menus t... |
| `MergeAsk.cs` | Asked before a merge when the copies of a patient differ: which name stays, and which phone, birth date, gender, address or email. Nothing is chosen in advance, and what isn't chosen goes to the patient's notes. |
| `Merges.cs` | Merging a patient entered twice: the X-rays of one move to the other, empty details are filled from it, and the merged patient goes to Removed patients. Where the two differ the doctor chooses (MergeAsk) and the value... |
| `MessageBox.cs` | Every message and question of the app, in the app's own look. It stands in for Windows' MessageBox (same name, same answers, same keys), and hands over to it when there is no window thread to draw on (a crash while op... |
| `OnlineBrain.cs` | Hataba's online brain: sends one X-ray picture (no name, no patient details) and the question to Claude through the doctor's own Anthropic API key, and returns the written reading. Off unless the doctor turns it on an... |
| `OrientFix.cs` | Hataba fixing X-rays that come in turned, upside down or mirrored — like a dental X-ray technician would. One switch stops him (Settings → Hataba, his right-click menu, or telling him "stop fixing"), and every fix he ... |
| `Passcode.cs` | Settings are locked with the doctor's passcode. Once opened, they stay open for 10 minutes after you leave them. |
| `PatientCardForm.cs` | Add or edit a patient on one clean card: name (matches show while typing, so nobody is added twice), male/female, age, phone; more details fold out. Save opens the patient, ready for the X-ray. |
| `PatientScreen.cs` | The Chairside screen: the monitor on the dental unit. Shows your welcome (logo, name, details, clock), greets the patient by first name, and shows an X-ray big when you send one. It never takes the keyboard or mouse f... |
| `PhoneCopy.cs` | Online copies (2.77 as small phone copies; full size since 3.2.2): a high-quality JPEG of each X-ray, as it looks in the app, goes to the clinic app, so staff can see it read-only on a phone or a PC elsewhere and send... |
| `PhoneShare.cs` | "To phone": shows a QR code; the phone (on the clinic's Wi-Fi) opens the X-ray from this PC and can save it. A tiny web server runs only while the window is open, with a random address that changes every time. |
| `Photos.cs` | Outside images kept with a patient beside the X-rays: a panorama from a centre, intra-oral or face photos, a scan of a referral. Stored in this app's folder: photos\&lt;patient&gt;\ with a small photos.json list. |
| `Printing.cs` | Pages of X-rays: 1 to 6 on a page, portrait or landscape, with the clinic's name, address and logo at the top. Used for printing and for PDF. |
| `Program.cs` | How long opening has taken so far, since the app itself began (the time before that is Windows loading it). |
| `PutBack.cs` | 2.99.5: before 2.88, an X-ray another clinic took with KP Dental (saved into the shared KP folder) was moved into the patient open on this PC. This finds those X-rays so they can go back to the patient they were taken... |
| `RecycleBin.cs` | Removed patients and X-rays stay here for 30 days and can be put back. After that they leave the bin and the lists; their files are never erased (a USB backup or the cloud copy still has them). |
| `SafeStart.cs` | Keeps the app opening even when one of its parts keeps crashing on a PC. Every start leaves a "starting" mark that is wiped once the app has run 8 seconds; every fatal error is written down (with its full details in c... |
| `SafetyTest.cs` | Build check for the audit fixes (ElhattabXRay.exe --selftest-safety folder): moving the app's folder never deletes the files themselves, data files keep their last good copy and a damaged one never empties the library... |
| `SensorHost.cs` | Runs ElhattabSensor.exe (32-bit), which keeps the sensor connected through KP's driver files without KP Dental being open, and turns its saved exposures into new X-rays. |
| `SensorSwitch.cs` | Hands the sensor between KP Dental and Elhattab X-Ray. Only one program can hold the sensor: while KP Dental is open it has it. "Use the sensor here" closes KP Dental (and KP Sensor Helper, which would open it again);... |
| `Session.cs` | Hataba's memory of the visit in progress: the tooth the doctor says he's working on, and how the doctor turned this patient's X-rays. Pre-op, working length, master cone, post-op of the same tooth are taken with the s... |
| `Settings.cs` | Patients opened lately on this PC, newest first, with when (kept to the last 12). |
| `SettingsPage.cs` | Settings as a page of cards, laid out like Victor Ray's. Every change is saved straight away. |
| `Shortcuts.cs` | Keyboard shortcuts sheet (F1). |
| `StatsPage.cs` | Statistics: patients, X-rays, busy times, teeth, sensor use and case times. |
| `Store.cs` | A measurement or mark drawn on an X-ray. Points are in the original file's pixels. |
| `Suggest.cs` | "Suggest" tab (X-Ray 2.99, Portals 1.7; one file used by both): a slim tab on the right edge of each big window. The doctor writes a suggestion or a problem, types his clinic password, and it goes to the clinic app (/... |
| `TeachForm.cs` | Teaching mode: unlabelled X-rays one after another, labelled in a few seconds each. Turn with ← → (or Q/E), mirror with H, type the main tooth (FDI, e.g. 46), Enter saves and goes on, S skips, Esc closes. Hataba pre-f... |
| `Teeth.cs` | FDI tooth numbers, series templates and the automatic orientation of new X-rays. |
| `Thumbs.cs` | Small previews, made in the background and kept in memory. |
| `ToothChartForm.cs` | Full-mouth chart for the open patient: drag an X-ray from the strip onto a tooth and the X-ray is named with that tooth (hold Ctrl to add the tooth to the ones it already has). Each tooth shows how many X-rays show it... |
| `TurnForm.cs` | Turning lessons: X-rays one by one so the doctor shows Hataba the right way up, in a second each. Its own window: the picture fills the middle, and a turning bar of its own sits along the bottom, so nothing covers the... |
| `Ui.cs` | Colours and fonts. Light (default) or dark; the X-ray viewer is always dark. |
| `Uninstall.cmd` |  |
| `Updater.cs` | Updates from this repository's GitHub Releases tagged "xr-v1.2.3" (Elhattab Portals releases are tagged "v1.2.3" and are ignored). |
| `UsbBackup.cs` | Scheduled copies to a USB drive (or any folder) that can be brought back: one patient or the whole clinic. The drive gets a folder "Elhattab X-Ray USB backup" with every X-ray file (copied once, never deleted), the ph... |
| `ViewerForm.cs` | How far one wheel notch, one + / − press or one trackpad swipe zooms an X-ray (Settings → Images → Zoom speed). A wheel step follows the size of the scroll, so a trackpad or a smooth-scrolling mouse that sends many sm... |
| `WinLook.cs` | The Windows 11 look of the app's small windows and lists, in the app's own colours: title bar in the window's colour, tall list rows with a rounded highlight, text boxes and drop-downs with a thin frame, drawn ticks a... |
| `WindowsTest.cs` | Self-test of the small windows and lists (duplicates, recycle bin, restore, chooser, questions, messages): opens each one in the light and the dark theme with made-up patients, checks that the buttons can be seen and ... |

## `XRay/trainer/`

| File | What it is |
|---|---|
| `selftest.py` | Makes a small fake dataset (bright 'crowns' at the bottom = upper jaw, at the top = lower) to check the trainer runs end to end. |
| `setup-trainer.ps1` | Sets up Hataba's trainer on this PC: a private copy of Python + PyTorch (CPU), about 400 MB. Nothing else on the PC is changed. Run again any time to repair it. |
| `study.py` | Hataba's study session: trains his "trained eye" that finds caries, periapical lesions, bone loss and more. It gathers outlined X-rays from: 1. Dr. Elhattab's own lessons (teach pen, G, in Elhattab X-Ray; More > Save ... |
| `train.py` | Hataba's trainer: teaches Hataba's own X-ray brain from the X-rays Dr. Yahia labelled or turned by hand. The Elhattab X-Ray app exports the labelled X-rays (no names, no patient details) as /images/*.jpg - each X-ray ... |

## `XRaySensor/`

| File | What it is |
|---|---|
| `KpHd.cs` | KP Dental's own picture processing, run with KP's own library (woodImage.dll + opencv_world440.dll, 32-bit, in KP's client folder), so the X-ray looks exactly as KP Dental shows it. ElhattabSensor.exe --kphd "&lt;KP c... |
| `Program.cs` | Keeps the iRay / Woodpecker intraoral sensor (KP K-Sensor) connected and ready all the time, through the iDetector SDK that KP Dental installs (FpdSys.dll, 32-bit). Every exposure is saved as a 16-bit PNG into the cap... |

## `KPHelper/`

| File | What it is |
|---|---|
| `Install.cmd` |  |
| `KpEngine.cs` | Watches KP Dental on a background thread: keeps the sensor open, shows new X-rays full screen and clears the 6-image view. Never deletes anything. |
| `Native.cs` | Is the screen pixel KP Dental's red (selected tab)? |
| `Program.cs` | Start through the scheduled task made by Install.cmd: runs as admin without a prompt. |
| `Settings.cs` | What the helper learned about where the X-ray thumbnails are (set by "Teach"). |
| `TrayApp.cs` | The icon by the clock: menu with tick boxes, keyboard shortcuts, notifications and updates. |
| `Uninstall.cmd` |  |
| `Updater.cs` | Updates from this repository's GitHub Releases tagged "kp-v1.2.3" (Elhattab Portals releases are tagged "v1.2.3" and are ignored). |

## `ClinicBrowser/`

| File | What it is |
|---|---|
| `Activity.cs` | Activity log (Elhattab Portals 1.5, same as Elhattab X-Ray 2.95): counts what is used on this PC and what goes wrong, one day at a time, so the doctor's Claude can read it and suggest fixes and updates. Kept in activi... |
| `Config.cs` | Talks to AppLinks.gs in the clinic's Apps Script project (optional). |
| `MainForm.cs` |  |
| `Program.cs` | Opening the app a second time shows the window that is already open. |
| `ReplyForm.cs` |  |
| `SelfTest.cs` | Self-test (ElhattabPortals.exe --selftest folder): opens the real window on a made-up page served by this PC and checks updates in an Arabic folder, settings recovery, pop-ups, Messages while minimised, links opened l... |
| `ToastForm.cs` | 1 at 100 % display size, 1.5 at 150 %... (the text already grows by itself). |
| `Updater.cs` | Checks GitHub Releases, downloads + verifies the zip, and swaps the files when the app restarts. |
| `WhatsApp.cs` | WhatsApp inside the app (1.9.0): every WhatsApp button of the clinic page opens the chat here, message already written, instead of the PC's browser. It is WhatsApp's own website (web.whatsapp.com), linked to the phone... |

## `Montage/`

| File | What it is |
|---|---|
| `EditorForm.cs` | The photo editor: look at a photo (histogram, camera details, colour under the mouse), fix its light and colour, straighten, turn and crop it, then put it back in the montage or save it as JPG or PNG. |
| `ImageOps.cs` | Changes made to one photo in the photo editor. Nothing is written into the photo file: the changes are kept here and applied when the photo is shown or saved. |
| `Infra.cs` | Settings and log for this Windows user: %LOCALAPPDATA%\ElhattabMontage. |
| `Install.cmd` |  |
| `ItemRenderer.cs` | Draws free items (text, shapes, icons, photos, logos) and answers where they are. Layout is worked out in picture pixels and then multiplied by the scale, like the rest of the montage, so text wraps the same on screen... |
| `Items.cs` | Something placed freely on the page, over the photos: text, a shape, an icon, a photo or a logo. Its centre is kept as a share (0..1) of the page's width and height; its size, font size and line widths in thousandths ... |
| `Layouts.cs` | A layout is a tree of splits. A split puts its children side by side (Across) or on top of each other (Down), sized by weight. Leaves are numbered in reading order. |
| `MainForm.Items.cs` | 2.0: the left tabs (layout, templates, text, elements, layers, background), the item panel on the right, the pages strip under the picture, and everything done to free items. |
| `MainForm.cs` | Picks a layout for the new count, keeping the same kind when there is one. |
| `Model.cs` | One photo file. Only a smaller copy is kept in memory; the full photo is read again when saving. |
| `MontageView.cs` | The live picture in the middle of the window. Photos in the grid: drag inside one to move it in its place, drag it onto another place to swap, mouse wheel to zoom. Free items: click to pick, drag to move (it snaps to ... |
| `Program.cs` | Twelve made-up photos of different shapes, one of them marked by the "camera" as held sideways. |
| `ProjectFile.cs` | A montage project file (.emontage): one file with the layout, every setting, every photo's place and edits, and a copy of each photo, so it opens the same on any PC even when the photos have moved. |
| `RawDecoder.cs` | Opens camera RAW files. In order: LibRaw (comes with the app, develops the real RAW data), Windows' own RAW support, and last the full-size JPEG that cameras keep inside the RAW file. |
| `Renderer.cs` | Draws a montage. Everything is laid out in picture pixels and multiplied by a scale, so the screen preview and the saved picture are drawn by the same code. |
| `SelfTest2.cs` | Self-test for 2.0: free items, backgrounds, pages, templates, project file v2 and the window. |
| `Templates.cs` | Ready-made page designs in the clinic's green and gold, and the user's own saved designs. A template is built for the current picture size, so it fits a square post, a portrait post or a story. |
| `Uninstall.cmd` | removes the program; your projects and drafts are kept; your saved pictures are not touched, settings stay in %LOCALAPPDATA%\ElhattabMontage |

## `BeforeAfter/`

| File | What it is |
|---|---|
| `Exporter.cs` | Saves the pictures and films. Works on its own thread and writes to a temporary name first, so a stopped or failed film never leaves half a file. |
| `Infra.cs` | Settings and log for this Windows user: %LOCALAPPDATA%\ElhattabBeforeAfter. |
| `Install.cmd` |  |
| `MainWindow.cs` | The main window: cases on the left, the live design in the middle, photo / design / video choices on the right, and the save buttons. |
| `Model.cs` | What a project holds: the cases (two photos and a treatment name each), the design, and the video choices. |
| `Photos.cs` | Keeps an untouched copy of every photo that was added (so moving the original can't break a project), opens them the right way up, and cuts out the square that shows in the design. |
| `Preview.cs` | The live picture in the middle of the window. While editing: drag a photo to move it, scroll to zoom, double-click to choose, drop files. While playing: shows the film in real time with the same drawing code as the sa... |
| `Program.cs` | Starts the app, puts in a downloaded update, or runs the build's self-test (--selftest folder). |
| `ProjectFile.cs` | A project file (.ecases): one zip with project.json and a copy of every photo, so it opens the same on any PC. |
| `QrCode.cs` | Makes a QR code (byte mode, medium error correction, up to about 210 letters) as a grid of dark squares. |
| `Scene.cs` | Draws the Gold Line design: the preview, the saved picture and every video frame all come from here, so they always match. Places are in a 1920 x 1080 page. Slow parts (shadows, text, photos) are drawn once into layer... |
| `SelfTest.cs` | Run by the build on GitHub, with made-up photos: cropping, projects, undo, the still picture, the film (no jump when it repeats, name always there), updating and going back, and the window. |
| `Timeline.cs` | What is on screen at one moment of a video. The still picture is . |
| `Ui.cs` | Small helpers that build the window: the clinic theme, labels, buttons, sliders and lists. |
| `Uninstall.cmd` |  |
| `Updater.cs` | Keeps the app up to date from this repository's GitHub Releases tagged "ba-v1.2.3": downloads in the background, checks the file, swaps the new version in and opens it again, and puts the previous version back if a ne... |
| `VideoWriter.cs` | Writes an H.264 .mp4 with Windows' own Media Foundation, so nothing extra has to be installed. |

## `install/`

| File | What it is |
|---|---|
| `Install.cmd` |  |

## Last 15 commits

- 2026-12-31 X-Ray 3.16.0: set the visit's status in the clinic app; Done stops the case timer and records finish time and duration
- 2026-12-31 Docs: refresh generated reference
- 2026-12-30 Edits made outside the clinic reach the clinic PC (only changed fields, the clinic's value stays on a clash)
- 2026-12-30 X-Ray 3.15.0: a PC outside the clinic gets the clinic's new X-rays from iCloud by itself, read only
- 2026-12-29 Docs: refresh generated reference
- 2026-12-29 X-Ray 3.14.0: Windows 11 look for the lists, small windows and messages
- 2026-12-29 Docs: refresh generated reference
- 2026-12-29 X-Ray 3.13.0: a merge asks which name and details to keep
- 2026-12-29 MergeAsk: no value is ticked when the window opens
- 2026-12-29 X-Ray: a merge asks which name and details to keep, and loses nothing of either patient
- 2026-12-29 Docs: refresh generated reference
- 2026-12-29 X-Ray 3.12.1: Save is always visible in Edit patient (#109)
- 2026-12-29 Docs: refresh generated reference
- 2026-12-29 X-Ray 3.12.0: the autoclave's records are kept on this PC, backed up, and shown in the clinic app
- 2026-12-29 Docs: refresh generated reference
