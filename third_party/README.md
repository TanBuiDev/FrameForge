# Upstream source reference library

Six independent upstream snapshots are pinned in [upstream-lock.json](upstream-lock.json).
The manifest records the expected commit and root tree, not proof that the snapshot has already been imported.

## Import / verify

From a clean local `main` checkout with Git and git-subtree installed, run:

```powershell
git pull --ff-only origin main
pwsh -NoProfile -File scripts/Import-Upstreams.ps1
pwsh -NoProfile -File scripts/Verify-Upstreams.ps1
git push origin main
```

For Windows PowerShell, use `powershell -NoProfile -File` instead of `pwsh`. The import script supports `-Push` to perform a non-force push only after all six root trees match their pins. An interrupted run may leave local subtree commits; rerun from the clean local main branch to resume. No upstream build scripts are executed.

For a reviewed update, edit both commit and tree in the lock manifest, commit the manifest, then run `scripts/Update-Upstreams.ps1` and `scripts/Verify-Upstreams.ps1`. Resolve any conflicts locally; do not force-push or silently modify vendored code. Exact root-tree verification intentionally rejects local modifications.

Gitlink entries in Whisper.net, VMAF, and Video2X are retained as upstream tree entries, not expanded. Their nested submodules require separate setup if building those projects. These are source references; they are not added to FrameForge.slnx or the application build. Video2X includes large model blobs. Total pinned blob sizes are about 743 MB before compression, excluding nested submodule contents and Git metadata. Review model licenses and redistribution obligations separately.

See [third-party notices](../THIRD-PARTY-NOTICES.md). Do not assume the FrameForge project has a license merely because its repository is public.
