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

GitHub Actions (`.github/workflows/build.yml`) builds and tests every push. Settings and games are kept outside the program, so installing, updating and uninstalling leave them alone.

- **Full releases**: push a tag such as `v1.0.0`. The release has `SidecarApp-win-Setup.exe`, which installs Sidecar in `%LocalAppData%\SidecarApp` with a Start menu shortcut, and `SidecarApp-win-Portable.zip`, which runs from wherever it's unpacked. Both update themselves: Sidecar looks for a newer full release at startup, downloads it, and installs it when it closes or when you pick Restart. Settings, under General, has Check for updates. Packing uses [Velopack](https://velopack.io); the `vpk` tool in `.config/dotnet-tools.json` must be the same version as the Velopack package.
- **Pre-releases**: a tag with a suffix, such as `v1.1.0-beta.1`, gets a plain zip and is never offered as an update.
- **latest**: a pre-release with a plain zip, replaced on every push to `main`. To update one, close Sidecar and replace the folder.

A copy run from source or from a plain zip doesn't update.

The settings window shows which build is running, under General.

## License

MIT, in `LICENSE`.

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
