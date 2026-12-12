# Background remover (desktop app)

A small Windows app for our own PCs: drop photos in, get them back without their background. Made for filling clients' online
menus with clean pictures before uploading them in the menu editor. Nothing runs on the Cloud and no photo leaves the PC.

It uses the shared `Imaging` project (`IBackgroundRemovalService` and `CutoutFrame`), the same service the POS uses for product
pictures, and the same model folder (`%LocalAppData%\NexPOS\models`). A PC that already removed a background in the POS does not
download the model again.

## Using it

- **Drop** photos or whole folders anywhere in the window (or press *Choose photos…*). Folders are searched with their
  sub-folders. JPEG, PNG and WebP.
- Each photo gets a card with the original beside the result. Photos are done one at a time, a few seconds each. You can keep
  dropping more while it works.
- **Background**: white (saved as JPEG, which is what the menu shows anyway) or transparent (PNG).
- **Shape**: keep the photo's frame, or square / wide 3:2 with the item trimmed and centred with an even margin.
- **Size**: longest side, 1000 px by default (what the online menu keeps).
- **Save to**: a `no-background` folder next to each photo, or one folder for everything (sub-folders kept).
- **Drag a finished picture out** of its card into a folder or any app that takes files. Double-click it to open it.
- A result the app doubts (almost nothing kept, nothing removed, the middle removed) is marked *Check it* in orange.
- *Redo all with these settings* runs the list again after you change the options.

The first photo starts a one-time download of the model (about 190 MB, checked against a pinned SHA-256). Without internet,
copy `birefnet-lite-512.onnx` into the models folder (*Open models folder* in the banner). The options are remembered in
`%LocalAppData%\NexPOS\background-remover.json`.

## Running and sharing it

```powershell
# run from the repository
dotnet run --project tools/BackgroundRemover -c Release

# one BackgroundRemover.exe to copy to another PC (needs the .NET 9 Desktop Runtime there)
dotnet publish tools/BackgroundRemover -c Release -r win-x64 --self-contained false -o out/BackgroundRemover

# or with .NET inside it (bigger, nothing to install)
dotnet publish tools/BackgroundRemover -c Release -r win-x64 --self-contained true -o out/BackgroundRemover
```

It builds anywhere (`EnableWindowsTargeting`), but it only runs on Windows.
