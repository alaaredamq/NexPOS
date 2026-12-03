# Background remover

Takes the background out of a batch of photos, on your own PC: for filling a client's online menu with clean pictures before uploading
them in the menu editor. Nothing runs on the Cloud and no photo leaves the PC.

It uses the shared `Imaging` service (`IBackgroundRemovalService`), the same one the POS uses for product pictures, and the same model
folder (`%LocalAppData%\NexPOS\models`), so a PC that already removed a background in the POS does not download the model again.

```powershell
# a folder of photos (sub-folders too); results go to a "no-background" folder next to each photo
dotnet run --project tools/BackgroundRemover -c Release -- "D:\Clients\Cafe X\photos"

# square pictures with the item centred, written to one folder
dotnet run --project tools/BackgroundRemover -c Release -- "D:\Clients\Cafe X\photos" --frame square --out "D:\Clients\Cafe X\menu"

# transparent PNGs instead of white JPEGs
dotnet run --project tools/BackgroundRemover -c Release -- burger.jpg fries.jpg --background transparent
```

| Option | Default | |
|---|---|---|
| `--out <folder>` | `no-background` next to each photo | Sub-folders of an input folder are kept. |
| `--background white\|transparent` | `white` | White is saved as JPEG (what the menu shows anyway); transparent as PNG. |
| `--frame none\|square\|wide` | `none` | `square` and `wide` (3:2) trim the photo and centre the item with an even margin. |
| `--size <px>` | `1000` | Longest side of the result (the online menu keeps 1000 px). |
| `--overwrite` | off | Photos that already have a result are skipped unless this is given. |
| `--models <folder>` | the POS's | Where `birefnet-lite-512.onnx` is. |

The first run downloads the model once (about 190 MB, checked against a pinned SHA-256). Without internet, copy
`birefnet-lite-512.onnx` into the models folder by hand. A photo takes a few seconds; results the tool doubts (almost nothing kept,
nothing removed, the middle removed) are listed at the end so you can look at them before uploading.
