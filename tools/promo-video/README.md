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

# Client guide to the phone app

One video per language (3 min 17 s) that goes through all 14 pages of the phone app and says what each does, plus one
11-15 s clip per page. English app screens with English text, Arabic with Arabic. The phone never zooms: long pages
scroll, and an outline moves to the part being explained.

1. Run the demo stack and build the web version of the app as above (steps 1 and 3).
2. With the shop PC running: `LOGIN=... PASSWORD=... node capture-guide.mjs <build/web> en setup` sends a few changes, so
   the Changes page has something on it. Stop the shop PC and run it again with `offline` for one that is still waiting.
3. `node capture-guide.mjs <build/web> en`, then the same with `ar`, one after the other. `NOW=<iso time>` sets the phone's
   clock (the demo sales are from one day); `SHIFT=<minutes>` moves later Cloud times back to match.
4. `node music.mjs out/music-guide.wav --bars 100 --break 999 --drop 999 --calm`
5. `node render-guide.mjs en` and `node render-guide.mjs ar` write to `out/guide/`. `stills=steps` saves one picture per
   explanation instead, to check the outlines.

The words are in `guide-pages.js`. An outline is found by the app's own label, so a renamed label stops the render with
an error that lists what is on the page.
