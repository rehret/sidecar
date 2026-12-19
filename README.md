# Sidecar

A desktop companion for games: each game's web pages, notes, lists, reference material and apps in one window, with one search over all of them, set up with YAML config instead of code.

## Build

```
dotnet build
dotnet test
dotnet run --project src/Sidecar.App
```

Requires the .NET 10 SDK and the WebView2 runtime (included in Windows 11).

## Options

- `--game <folder>`: open that game at startup (the folder name under `games\`).
- `--settings <path>`: use another settings file instead of `%APPDATA%\Sidecar\settings.yaml`.

## Notes editor

The editor page in `src/Sidecar.App/Editor` is built from `editor/` and committed, so building Sidecar needs no Node. After changing `editor/src`:

```
cd editor
npm install
npm run build
```
