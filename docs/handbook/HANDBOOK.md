# Elhattab Windows apps: handbook (Elhattab X-Ray with Hataba, KP Sensor Helper, Elhattab Portals, Elhattab Montage, Elhattab Before After)

How to build, release, fix, move data and restore backups for the clinic's Windows apps, written so anyone can take over.
The exact list of apps, versions, release checks, self-tests, files and recent changes is in [REFERENCE.md](REFERENCE.md),
which is rebuilt from the code after every push. The clinic web app (app.elhattab.online) lives in the repo
`yahiaelhattab00/elhattab-clinic-manager`, with its own handbook at `docs/handbook/HANDBOOK.md` there.

## 1. What is in this repo

| App | Folder | What it does | Release tag |
|---|---|---|---|
| **Elhattab X-Ray** | `XRay/` + `XRaySensor/` | X-ray viewer, patient list and sensor capture for the X-ray PCs, working on KP Dental's own database. Includes **Hataba**, the AI assistant (a little tooth with loupes), and the sensor service `ElhattabSensor.exe`. | `xr-v…` |
| Hataba's trainer | `XRay/trainer/` | Python (PyTorch) that trains Hataba's X-ray brain on the doctor's labelled X-rays (Colab notebooks or a clinic PC) | not released; tested by `hataba-trainer.yml` |
| KP Sensor Helper | `KPHelper/` | Tray app that keeps KP Dental's sensor open and shows new X-rays full screen | `kp-v…` |
| Elhattab Portals | `ClinicBrowser/` | Browser-style window with the clinic portals as tabs. `server_AppLinks.gs` goes in the clinic's Apps Script project to share the tab list between PCs. Opens WhatsApp Web inside the app (1.9+, `WhatsApp.cs`; each PC is linked once from the clinic phone, Linked devices; the link is kept in `%APPDATA%\ElhattabPortals\WebView2`) | `v…` (the "latest" release) |
| Elhattab Montage | `Montage/` | Puts 1–12 photos into one picture | `mt-v…` |
| Elhattab Before After | `BeforeAfter/` | Before/after pictures and loop films for the clinic TV (Gold Line design) | `ba-v…` |
| iPad page | `docs/app-q7k2m9x4/` | Full-screen home-screen page that opens the clinic app | GitHub Pages |

All apps are C# on .NET Framework 4.8 (WinForms; Before After is WPF), so they run on any Windows 10/11 PC without installing anything.

## 2. Accounts you need

- **GitHub**: `yahiaelhattab00/windowsapp` (public). Releases are made by GitHub Actions; PCs download updates from Releases.
- **Clinic app** (for X-Ray's patient sync and online copies): the doctor makes a link code in the clinic app (Elhattab X-Ray screen). Online copies (`XRay/PhoneCopy.cs`, Settings, Clinic app) are full-size JPEGs of every patient's X-rays in the clinic app's private storage, for viewing only: they are not a backup, and nothing in X-Ray restores from them. What was sent is kept in `phone-copies.json`, so an upload goes on where it stopped.
- Optional, set in X-Ray Settings on the clinic server PC: a Google Drive for desktop folder or a **Cloudflare R2** bucket
  for the cloud copy; an **Anthropic API key** for Hataba's online brain (off unless the doctor turns it on).
  These keys are stored on the PC, never in git.

## 3. Building and running

You need Windows with the .NET SDK (any recent one; it builds `net48` projects) or Visual Studio.

```powershell
dotnet build XRay/XRay.csproj -c Release -o xrdist
dotnet build XRaySensor/XRaySensor.csproj -c Release -o xrsensor
copy xrsensor\ElhattabSensor.exe xrdist\
xrdist\ElhattabXRay.exe                     # run it
xrdist\ElhattabXRay.exe --selftest-safety C:\temp\t   # one self-test; exit code 0 = passed (full list in REFERENCE.md)
```
Other apps: `dotnet build KPHelper/KPHelper.csproj`, `ClinicBrowser/ClinicBrowser.csproj`, `Montage/Montage.csproj`, `BeforeAfter/BeforeAfter.csproj`.
Without a Windows PC, push to a branch named `xray-*` (X-Ray), `kp-*`, `mt-*`, `ba-*` or `portals-*` (Elhattab Portals; its self-test is `ElhattabPortals.exe --selftest <folder>`, on a made-up page): GitHub Actions builds and runs every
self-test there without releasing.

Hataba's trainer: `XRay/trainer/setup-trainer.ps1` installs a private Python + PyTorch on a clinic PC; or open
`Hataba_Colab.ipynb` in Google Colab. `python XRay/trainer/selftest.py /tmp/ds && python XRay/trainer/train.py --data /tmp/ds --out /tmp/brain --epochs 3` checks it end to end.

Hataba's "Smooth" pictures (`XRay/assets/hataba`) come from Blender: `pip install bpy scikit-image pillow`, `python tools/hataba-smooth/smooth.py <renders> all`,
then `python tools/hataba-smooth/bake.py <renders> XRay/assets/hataba`. A new outfit or prop in `Hataba.cs` needs a `lay_<name>` there too; `--selftest-quiet` fails when one is missing.

## 4. Releasing (deploying) and rolling back

1. Change the code. Raise `<Version>` in the app's `.csproj` (X-Ray: `XRay/XRay.csproj`; the sensor service follows it).
2. Write what's new in the app's `whatsnew.txt` (users see it once after updating; it is also the release note).
3. Push to `main`. The app's workflow builds, runs the self-tests, and publishes a GitHub Release with the zip.
   For Elhattab Portals, `Publish-Update.cmd` does steps 1–3 for you.
4. PCs update by themselves: X-Ray checks a few seconds after start and every 15 minutes and installs at the next start
   or when nobody has used it for a minute (no X-ray in the last 3 minutes); the others check every 4 hours
   (Portals: again after 10 minutes if a check failed, and it installs by itself when nobody has used the PC for 2 hours;
   Before After: every half hour, and by itself when nobody has touched the PC for 20 minutes and no video is being made or played).
   The "Update ready" line or the update button installs straight away.

**Roll back.** Each X-Ray PC (and Before After, 1.1+) puts the previous version back by itself if a new version fails to start 3 times, and
never downloads that version again. To stop a bad version reaching more PCs, delete its Release on GitHub (Releases page).
PCs never go down a version on their own: fix or `git revert` the change and release a **higher** version.

**First install on a PC:** Releases → newest release of the app → download the zip → extract → `Install.cmd`.
X-Ray installs per user in `%LOCALAPPDATA%\Programs\Elhattab X-Ray` (no admin) and starts with Windows.
KP Sensor Helper needs one "Yes" (it runs as admin because KP Dental does).

## 5. Where things are on a PC (Elhattab X-Ray)

| What | Where |
|---|---|
| Program | `%LOCALAPPDATA%\Programs\Elhattab X-Ray` (Settings → "The program" → Move… can move it) |
| Settings, logs, update files, Hataba's files | `C:\ProgramData\ElhattabXRay` (or where "Move…" put it): `settings.json` (+ `.bak`), `log.txt`, `crash.txt`, `crashes.txt`, `activity.json` (activity log, last 10 days), `recycle-bin.json`, `rollback\`, `sensor-driver\` |
| X-rays and photos ("This app's folder") | Chosen in Settings → Folders. Holds `kp-backup\` (copies of KP's database) and "Sensor driver backup" |
| Autoclave records (3.11.0+) | Read from the folder chosen on the Autoclave page (the autoclave's USB flash). Nothing is written there. From 3.12.0 each new record is kept once in `autoclave\` in the app's data folder (never replaced or deleted), and the page shows that log; backups copy it to `autoclave\`. To restore on a new PC: Autoclave > Choose folder > `autoclave` in the backup. The flash's folder is remembered as `AutoclaveDir` in `settings.json`. Reader, checks and reports: `XRay/Autoclave.cs`. On a linked PC the newest cycle number, the newest failed one and (3.11.1+) the newest one passed without a vacuum go to the clinic app (`xr_autoclave`), and from 3.12.0 the cycles it doesn't have yet (`xr_clave_log`) |
| Clinic app page (3.17.0+, `XRay/ClinicWeb.cs`) | The clinic website in Microsoft Edge WebView2, inside X-Ray's window. Its browser files are in `%LOCALAPPDATA%\ElhattabXRay\web` (no patient records belong there; deleting the folder while X-Ray is closed only means signing in again). It signs out each time X-Ray is closed. `Microsoft.Web.WebView2.*.dll` and `WebView2Loader.dll` must sit beside the program. |
| KP Dental's data | KP's data folder (Settings → "KP Dental's data folder"): `sqlite\ypb.db` and `patients\` |
| Hataba's shared brain | `<KP folder>\.elhattab\hataba\brain` (all PCs), or this PC only; trainer files in `%LOCALAPPDATA%\ElhattabXRay\trainer` |
| Elhattab Before After | Program `%LOCALAPPDATA%\Programs\Elhattab Before After`; `draft.json` (work in progress), `photos\` (copies of added photos), `prefs.txt`, `log.txt`, `update\`, `rollback\` in `%LOCALAPPDATA%\ElhattabBeforeAfter`. Films are made with Windows' own Media Foundation |
| Elhattab Portals | Program `%LOCALAPPDATA%\ElhattabPortals\app`; settings (`config.json` + `.bak`), `log.txt`, `rollback\` in `%APPDATA%\ElhattabPortals` |
| KP Sensor Helper | `C:\ProgramData\KPSensorHelper` (settings and log) |

## 6. Fixing problems

| Symptom | What to do |
|---|---|
| X-Ray opens in "safe start" (extras paused) | It crashed twice early. Details in `crash.txt`. Fix the cause and release a new version (a new version starts afresh), or press "Turn everything back on". |
| A new version won't start | It goes back by itself after 3 failed starts. Read `log.txt` / `crash.txt`, fix, release a higher version. |
| No X-rays arrive from the sensor | Settings → Sensor: "Who uses the sensor", "Sensor driver" (Check now / Restore… from the driver backup), "Sensor shots" lists every picture of the last 60 days even if it never reached a patient. |
| Orange line at the top of X-Ray (2.96+) | "Not on the disk yet": the disk is full or another program holds the file; free space, press Try again, and don't close the app (changes are in memory until then). "KP Dental's patients can't be reached": turn on the clinic server PC / check the network; it reconnects by itself. "Only … left on drive": free space on that drive. |
| Library looks empty | Settings → Folders: check "KP Dental's data folder" and "This app's folder" still point to the right drive. `settings.json.bak` is the last good settings file. |
| Patients not syncing with the clinic app | Settings → Clinic app: status line; link the PC again with a new code. Changes should show within seconds (`XRay/ClinicLive.cs` keeps one connection to `wss://app.elhattab.online/_live`); slower, up to 3 minutes, means that connection is down: look for "Clinic live" in `log.txt`. After failures it waits 5 → 60 minutes. Also check the clinic app's daily limit (clinic handbook, "Fixing"). |
| The clinic app page inside X-Ray is empty or fails | The page says why; the X-rays never depend on it. "Needs WebView2": install Microsoft's free Evergreen WebView2 Runtime. "Error 5xx": the clinic app itself is down (clinic handbook). Otherwise close X-Ray, delete `%LOCALAPPDATA%\ElhattabXRay\web`, open it again and look for "Clinic page" in `log.txt`. To switch the page off on one PC: Settings → Clinic app → "Clinic app inside this window". A new screen name or file link on the website can break "Clinic file": the page is driven by the `Script` in `ClinicWeb.cs` (`nav('file','&pid=…')`, `xrLib`). Check: `ElhattabXRay.exe --selftest-clinicweb <folder>`. |
| Update never installs | Settings → About → Check for updates; `log.txt` says why. The release must have the zip and tag `xr-v<version>`. |
| Before After never updates | "Check for updates" under the list of cases says why; details in `%LOCALAPPDATA%\ElhattabBeforeAfter\log.txt`. Versions 1.0.0 and 1.0.1 only see the 40 newest releases of the whole repo: install the newest zip once by hand. `blocked.txt` there names a version that would not start. |
| A release workflow failed | GitHub → Actions → the failed run: the self-test step prints its `report.txt`. |
| Read the doctor's suggestions | "Suggest" tab (X-Ray 2.99+, Portals 1.7+; one file for both, `XRay/Suggest.cs`): posts to the clinic app (`/_say/send`) with the doctor's clinic password; read them in D1 `elhattab-activity`, table `say` (clinic handbook). A change in `XRay/Suggest.cs` needs a new version of both apps. |
| Find what is slow or failing on the PCs | Activity log (X-Ray 2.95+, Portals 1.5+, Montage 2.0.1+, Before After 1.0.1+, KP Sensor Helper 1.4.1+; `ClinicBrowser/Activity.cs` is one file for all but X-Ray, so a change there needs a new version of each): each PC counts features used, timings, crashes and errors (masked, with the method names where it happened) in `activity.json` and posts its day to the clinic app (`/_act/pc`) about hourly; read it in Cloudflare D1 `elhattab-activity` (tables `act_day`, `act_err`; clinic handbook). Off: Settings → About → Activity log, or for all PCs in the clinic app's Settings. |
| Hataba misbehaves | Settings → Hataba card (quiet rules, Do Not Disturb, light mode for slow PCs). His brain is optional; delete the shared brain folder to go back to the built-in rules. |

Rules when fixing: smallest change, never delete X-rays or patient records, keep self-tests passing, add a self-test for
anything that could lose data.

## 7. Moving data (migrations)

- **Move X-Ray's folder** to another drive: Settings → Folders → This app's folder → Move… (copies every file, checks each copy, then frees the old folder).
- **Move the program**: Settings → Folders → The program → Move….
- **New PC**: install Elhattab X-Ray, then Settings → Backup → Restore… → "Bring back the whole clinic" from a USB/folder backup (an iCloud Drive folder too). A backup is never used as KP Dental's data folder: chosen there, it opens to look only. A backup place inside iCloud Drive (`iCloudDrive` in its path) also gets each new X-ray about a minute after it is added, with one patient list a day (`UsbBackup.NewOnes`). A PC outside the clinic sees them with Settings → Backup → See the clinic's X-rays from iCloud (`XRay/BackupView.cs`, read only). While X-Ray is open there it also looks every 5 minutes and brings new X-rays down by itself (`XRay/ICloudGet.cs`): the Clinic button on the left bar and "from the clinic" on the patient's page. Edits made there (turn, look, teeth, note, drawings) go to the clinic PC through the clinic app, `/_xr/edits` (`XRay/ClinicEdits.cs`): only the changed fields with their old values, applied by the PC that backs up to iCloud; if both changed the same field the clinic's stays and the sender is asked. Waiting edits, and the last 500 applied with the values from before, are in `clinic-edits.json` in the app's settings folder.
- **Several PCs**: on the main PC "Make this PC the clinic server" (shares the X-ray folder on the network); other PCs choose it.
- **KP Dental data**: X-Ray reads and writes KP's own database. "Recover old KP patients" copies back patients and X-ray records
  from KP's own hourly backups (`db\...\DB_*.zip`) that KP's current database lacks; it only adds, after making a backup.
- **Settings file format**: new settings get defaults when missing, so old `settings.json` files keep working. Never rename a setting.

## 8. Backups and restoring

| Backup | Made | Restore |
|---|---|---|
| KP database copy | `<app folder>\kp-backup\ypb-<date>.db` before the first change of each session and every 20 minutes | Close KP Dental and X-Ray, copy the chosen `ypb-….db` over `<KP data>\sqlite\ypb.db` (keep the current file aside first) |
| USB / folder backups (up to 3 places) | Scheduled, Settings → Backup; every X-ray file copied once and never deleted, plus a dated patient list (newest 60). The space is checked first: a drive that is too small is refused before anything is copied (3 GB stay free on the Windows drive, 100 MB elsewhere). A failed scheduled backup is said once a day and tried again after 3 hours; after a week without a finished one a warning line shows. Back up now can update the newest list instead of adding one: the old list is deleted only after the new one is written and holds everything the old one had | Settings → Backup → Restore… → one patient or the whole clinic |
| Cloud copy (one PC, the clinic server) | Google Drive folder "Elhattab X-Ray backup" or a private Cloudflare R2 bucket; new/changed files only, the patients' database as a daily snapshot | Download the copy from Google Drive (or the R2 bucket) to the PC; it mirrors this app's folder (and the KP folder). Put the files back in place with the apps closed, or point Settings → Folders at the downloaded folder. Not yet tried end to end. |
| Recycle bin | Removed patients and X-rays stay 30 days; files are never erased | Patients page → Recycle bin (top right) → Put back |
| Sensor driver | `sensor-driver\` and "Sensor driver backup" | Settings → Sensor → Sensor driver → Restore… |
| Previous program version | `C:\ProgramData\ElhattabXRay\rollback` | Automatic after 3 failed starts |

Backups hold patient records: keep the drives private.

## 9. Keeping these docs current

- `REFERENCE.md` is generated by `tools/docs-gen.mjs` and refreshed by `.github/workflows/docs.yml` after every push to `main`.
  Because that adds a commit to `main` after each push, run `git pull --rebase` before your next push (`Publish-Update.cmd` does).
  Run `node tools/docs-gen.mjs` to see it. It reads each file's first `/// <summary>` (or comment), the `.csproj` versions,
  `whatsnew.txt`, the workflows and the self-test switches in `XRay/Program.cs`.
- This handbook is written by hand. **Any change to how an app is built, released, fixed, moved or restored must update
  this file in the same commit** (rule in `CLAUDE.md`).
