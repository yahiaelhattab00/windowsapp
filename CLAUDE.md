# Rules for anyone (Claude, Muse, a developer) changing this repo

- Read `docs/handbook/HANDBOOK.md` first: what each app is, how to build, release, fix, move data and restore backups.
- A push to `main` that raises an app's `<Version>` releases it to every clinic PC. Merge only with the doctor's OK.
- Keep every self-test passing; add one for anything that could lose X-rays or patient records.
- If a change affects building, releasing, fixing, moving data or backups, update `docs/handbook/HANDBOOK.md` in the same commit.
- `docs/handbook/REFERENCE.md` is generated (`node tools/docs-gen.mjs`, refreshed by GitHub Actions on every push to `main`). Don't edit it by hand. Start each new file with a `/// <summary>` saying what it is, so the reference describes it.
- Log each change in `SYNC.md` of `yahiaelhattab00/elhattab-clinic-manager` (shared log). Never commit keys or patient data.
