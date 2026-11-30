# Elhattab Portals

Windows app that shows the clinic portals as browser-style tabs.

## Install on a PC (once)
1. Open the **Releases** page of this repository, download `ElhattabPortals.zip`.
2. Right-click the zip, **Extract All**, open the folder, double-click **Install.cmd**.
3. Use the **Elhattab Portals** shortcut on the Desktop.

## Updates
The app checks this repository's latest Release at start and every 4 hours, downloads it, and installs it the next time the app opens (or when you press **Update ready**). Nothing to reinstall.

## Publish a new version
Any push to `main` that raises `<Version>` in `ClinicBrowser/ClinicBrowser.csproj` is built and released automatically. Easiest: double-click `Publish-Update.cmd` on a PC that has Git for Windows, type the new version and a one-line note. The note is shown once to users after they update (`ClinicBrowser/whatsnew.txt`). To roll back, delete that Release on GitHub.

## Admin
Gear icon (or Ctrl+Shift+A), PIN protected: add/remove/reorder portals, share the list with other PCs, start with Windows, check for updates.

`server_AppLinks.gs` is the file to add to the clinic Apps Script project (for sharing the list between PCs).
