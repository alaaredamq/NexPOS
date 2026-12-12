# Coduo POS promo videos

Two vertical (1080x1920, 30 fps) promo videos with an original synthesised soundtrack:

- `out/CoduoPOS-Features.mp4`: the point of sale's features (52 s).
- `out/CoduoPOS-PhoneApp.mp4`: the owner phone app (46 s).

Captions are English with Arabic underneath. Screens are real screenshots of the app running on demo data.

## Steps

1. Run the demo stack: the shop PC seeded with `--seed-demo`, the client dev server at :5173 and a local
   Cloud at :5191 with the demo PC connected and a phone login (`layla@shop.test`).
2. `node capture.mjs` takes the PC and owner-website screenshots into `shots/`.
3. For the phone app: copy `mobile/` somewhere else, run `flutter create --platforms web .`, then
   `flutter build web --release --dart-define=CLOUD_URL=http://localhost:5191 --base-href /m/` (in Git Bash, set
   `MSYS_NO_PATHCONV=1`). Then run `STEPS='[...]' node capture-app.mjs <build/web>` (see the file for the step format).
4. `node music.mjs out/music-features.wav` and `node music.mjs out/music-app.wav --bars 23 --break 17 --drop 18 --prog 1203`.
5. `node render.mjs features` and `node render.mjs app`. Add `stills=2,10.5` to save single frames instead.

Scenes, captions and timings live in `promo.html` (`FEATURES` and `APP`). Each scene is 2 bars (4 s) at 120 BPM,
so the cuts land on the beat; keep that if you change them. Copy rule: never "till", no power cuts.
