# Development and releases

[繁體中文](development.zh-Hant.md) · [Back to README](../README.md)

## Prerequisites

- Windows x64 for the installer build.
- The .NET 10 SDK specified in [global.json](../global.json).
- PowerShell 7 (`pwsh`) for the installer script.
- Internet access to restore NuGet packages and the pinned Velopack tool.
- FFmpeg and ffprobe for media integration tests.

## Run and test

Run these commands from the repository root:

```powershell
dotnet run --project src/NootBook.Desktop
dotnet build NootBook.slnx -c Release
dotnet test NootBook.slnx -c Release
```

To run tests without the media category:

```powershell
dotnet test NootBook.slnx -c Release --filter "Category!=Media"
```

This does not verify media functionality. `NootBook.OfflineRunner` remains an optional socket-free test runner.

## Generate the Windows release files

From the repository root, run:

```powershell
pwsh -File .\scripts\Build-WindowsInstaller.ps1 -Version 1.0.2
```

The script restores `vpk` from [.config/dotnet-tools.json](../.config/dotnet-tools.json), publishes a self-contained Windows x64 app with update support, and packages it with Velopack. The required .NET runtime is included. The temporary publish directory is cleaned after the build.

Output directory:

```text
artifacts/velopack/1.0.2/
```

| File | Purpose | Upload to GitHub Release |
| --- | --- | --- |
| `*-Setup.exe` | Installer for users | Yes |
| `releases.win.json` | Update feed index | Yes |
| `*-full.nupkg` | Full application update package | Yes |
| `*-Portable.zip` | Portable version that runs without installing | Yes |
| `assets.win.json` | Velopack list of the release assets | Yes |

The script disables delta packages. The output directory is ignored by Git; publish the installer and update files as release attachments.

## Automated builds (GitHub Actions)

- [`ci.yml`](../.github/workflows/ci.yml) builds and tests on every push to `main` and every pull request. It does not package or publish anything.
- [`release.yml`](../.github/workflows/release.yml) runs when a tag starting with `v` is pushed: it tests, packages and uploads the five files to a **draft** release. You can also run it by hand from the Actions page with a version; that only packages and keeps the files as workflow artifacts, without creating a release.

To release a new version with a tag:

```powershell
git tag -a v1.0.4 -m "NootBook 1.0.4"
git push origin v1.0.4
```

When the workflow finishes, open the draft under Releases, write the release notes and press Publish. Until then learners cannot see the draft and installed apps are not offered the update.

## Publish on GitHub by hand

Without GitHub Actions, build locally and publish with these steps:

1. Commit the intended source changes, including `.config/dotnet-tools.json`.
2. Create a release in [krisonepiece/NootBook](https://github.com/krisonepiece/NootBook/releases) with tag `v1.0.2` targeting that commit.
3. Attach all five files from the same build: `*-Setup.exe`, `*-Portable.zip`, `*-full.nupkg`, `releases.win.json` and `assets.win.json`. Keep their generated names.
4. Write the release notes (what changed for learners) and publish as a stable release. The current app uses `GithubSource` with `prerelease: false` and no GitHub token, so its update source must be public.

For the next release, use a version higher than the latest release (for example `1.0.3` after `1.0.2`), build again, and publish its matching files together. The installed app checks for updates when it starts and under **Settings → Updates and about**.

Packaging reference: [Velopack output files](https://docs.velopack.io/packaging/overview).

## Repository contents

Keep source, tests, package lockfiles, `.config/dotnet-tools.json`, license notices ([LICENSE](../LICENSE), [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)), and `samples/` in Git. `samples/tears-of-steel/` holds the CC BY 3.0 clip, its subtitles, cover and study cards, which the app bundles and turns into a notebook on first launch; any new sample needs a compatible license and an attribution file next to it. Build output, installers, local notebooks, personal backups, API credentials, and local subtitle material in `mf-sample/` are excluded by `.gitignore`.

Removing a file from the current tree does not remove it from previous commits. Check the history before publishing private or unapproved sample material.

See the [development plan](plan.md) for where the project is heading.
