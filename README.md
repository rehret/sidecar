# Sidecar

A desktop companion for games: each game's web pages, notes, lists, reference material and apps in one window, with one search over all of them, set up with YAML config instead of code.

## Build

```
dotnet build
dotnet test
dotnet run --project src/Sidecar.App
```

Requires the .NET 10 SDK and the WebView2 runtime (included in Windows 11).

## Published builds

GitHub Actions (`.github/workflows/build.yml`) builds and tests every push. The zip on the Releases page runs by itself: unpack it and start `Sidecar.exe`. To update, close Sidecar and replace the folder; settings and games are kept elsewhere.

- **latest**: a pre-release, replaced on every push to `main`.
- **Full releases**: push a tag such as `v1.0.0`. One with a suffix, such as `v1.1.0-beta.1`, becomes a pre-release.

The settings window shows which build is running, under General.

## Options

- `--game <folder>`: open that game at startup (the folder name under `games\`).
- `--settings <path>`: use another settings file instead of `%APPDATA%\Sidecar\settings.yaml`.

## Notes editor

The editor page in `src/Sidecar.App/Editor` shows notes and the Markdown texts in reference. A picture pasted into either is saved in the `pictures` folder beside the text and linked from it. The page is built from `editor/` and committed, so building Sidecar needs no Node. After changing `editor/src`:

```
cd editor
npm install
npm run build
```
