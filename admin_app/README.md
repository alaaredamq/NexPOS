# Coduo Admin (the provider's phone app)

The provider console (`/console` on the cloud) on your phone: see and manage every client, their Online plan, branches, phone logins,
POS licences and your books. Android and iOS from one Flutter codebase. English. Separate from the shop owner's app (`mobile/`).

It talks to the cloud's **admin API** (`/api/admin/v1`, see `docs/online/admin-api.md`), the same API the console uses,
so a rule changed in the cloud applies to both.

## What it does

Four tabs, **Home · Clients · Finance · More**, with **+** in the middle: it records a payment or an expense, adds a client, issues a
licence key or records one issued elsewhere, from anywhere. Every client opens on one short page with a line per subject; each line
says how it stands and opens a page about that subject only. The phone's back button returns to Home before it leaves the app.

| Where | What you see | What you can do |
|---|---|---|
| **Home** | What needs you (shops asking for a demo first), this month's money in / out / profit / balance, Online plans (active, ending, ended), shops in contact over 24 hours | Tap a "needs you" item to open the page that settles it: the key to renew, the branch, the payments or the client |
| **Clients** | Every client with its plan and contact; search and filters with counts, both on the phone | Open a client |
| A client | Who they are, what needs you, the next steps still missing (key, Online's last day, phone login), then one line each for: | Call, WhatsApp, record a payment, renew. Edit, deactivate, remove |
| · Online subscription | State, last day, grace week | Pick the last day they paid for (any day), suspend / resume |
| · Online menu | Live, not published or offline; items, sections, hidden, without a picture | See it, edit it (browser), **import items from Excel**: save the template, choose the filled file, correct or remove items, then confirm |
| · Branches | Connection, last contact, 24-hour strip; a branch's own page adds the shop PC's licence, data held, recent syncs | Add a branch (its link shows once), new link, re-send everything, disconnect, disable, rename / Machine ID, remove |
| · Licences, Payments, History | The client's keys, everything they paid, everything done for them | Issue, renew or record a key; record or correct a payment |
| · Phone logins | Who signs in, their role and which branch they see | Add (one branch, or admin for every branch), change role or branch, new password, disable, remove |
| · What they bought | POS only, POS + Online, or Online menu only | They bought Online / the POS, POS only, Online menu only |
| **Finance** | A month or a year: collected, spent, profit, balance, budget bars, 12-month trend, renewals due, money by purpose / payer / category, every line with a search | Tap a line to correct or delete it; set the monthly budget; save the period as CSV |
| **More** | **Demo requests** from the landing page (with a badge on Home), **Online menus** of every client, **Licences** of every client (in force, needs you, not linked, all), appearance, your account and its devices | Call or WhatsApp a request back, mark it done or make it a client; import `issued.csv`; sign a lost phone out, open the console, sign out |

Links, keys and passwords the cloud shows only once open in a sheet with **Copy** and **WhatsApp**.

## How it works

- Sign in with the **same username and password as the console**. The app gets a token (30 days) and keeps it in the phone's secure
  storage (Keychain / Android Keystore). When the cloud stops accepting it (expired, or that device was signed out under More), the
  app goes back to the sign-in screen.
- Nothing is cached: every screen asks the cloud when it opens. After **any change you make in the app** (a payment, months, a key...),
  every screen loads again in the background, so Finance, the Overview and the lists already show it; the same happens when you
  come back to the app. Changes made elsewhere (the console, another phone) show then too, or pull down to refresh. Offline, a screen
  says so and offers a retry.
- **Demo requests** are asked for every minute while the app is open; a new one is announced on whatever page you are, and the Home tab
  keeps a badge until the list is opened (here or in the console).
- **Issue a key** suggests the last day from the type (a year, 45 days, 14 days) until you pick a day; a renewal carries on from the
  old key's end, so paying early loses nothing. The price line uses the cloud's yearly prices and tells a first branch from a further one.
- The key passphrase for **Issue a key** is sent for that one key and never kept, exactly as in the console.
- The online **menu editor** opens in the browser (it needs the console's sign-in there).

Layout: `lib/api` (the API client and its models), `lib/state/session.dart` (sign-in), `lib/screens` (`open.dart` decides where a
"needs you" item and the + lead; `client_screen.dart` is a client's front page and `client_pages.dart` the pages behind it),
`lib/widgets/common.dart` (cards, pills, the loader, confirm, the "shown once" sheet), `lib/util/files.dart` (picking and saving
files), `lib/theme.dart` (the console's dark colours).

It looks like the provider console (`/console`): `lib/widgets/console.dart` has its pieces (glass cards, the HUD line and
gradient titles, the floating tab bar, the gradient button) and `lib/widgets/fx.dart` its motion (the space background, the
cloud logo whose eyes blink and follow your finger, cards rising in, numbers counting up). Never-ending motion is off when the
phone asks for less motion and under `flutter test`, so `pumpAndSettle` still settles.

Each launch opens like the console (`lib/widgets/opening.dart`, after `cloud-console/src/Intro.tsx`): the cloud draws itself,
blinks, winks, becomes a window onto the app and the camera flies in through it (about 4.5 s; a tap skips ahead). Android's own
launch screen is only the page colour, so it runs straight into it.

Light and dark are the console's two palettes (`Palette.dark` / `Palette.light` in `lib/theme.dart`); `Tokens` hands out the one in
use, so read colours from `Tokens` when building or painting and never keep them in a `const`. The choice (System by default) is
kept on the phone (`lib/state/appearance.dart`); `lib/widgets/theme_switch.dart` carries out a change: the new theme spreads in a
circle from where you tapped, and every widget rebuilds and repaints with the new colours. The sun/moon button on the sign-in
screen and More → Appearance change it.

The console's type is bundled in `assets/fonts`: Geist for all text, Geist Mono for the small capitals and licence keys (SIL Open Font License, `OFL.txt` there).

## Run and build

Flutter 3.47 or newer (Dart 3.13), the same setup as the owner app (`mobile/README.md`).

```powershell
cd admin_app
flutter run                                     # on a plugged-in phone
flutter build apk --release                     # build\app\outputs\flutter-apk\app-release.apk (every phone, large)
flutter build apk --release --split-per-abi --target-platform android-arm64   # ...\app-arm64-v8a-release.apk (today's phones)
```

The app talks to **`https://coduos.com`** by default (`lib/config.dart`). For another cloud, pass it at build time, or open
**Cloud address** under the sign-in form (kept on the phone):

```powershell
flutter build apk --release --dart-define=CLOUD_URL=https://nexpos.tryasp.net   # the test cloud
flutter run --dart-define=CLOUD_URL=http://10.0.2.2:51158                       # a cloud on this PC (emulator)
```

Debug builds may use plain http (`android/app/src/debug/AndroidManifest.xml`); release builds are https-only.
Android id `com.coduo.admin`, iOS bundle `com.coduo.admin`; the icon is the Coduo Cloud mark (`coduo-cloud-brand-kit`).

## Tests

```powershell
flutter analyze
flutter test
```

`test/fixtures/*.json` are responses captured from a running cloud (every admin API call the app makes), so the tests fail if the
cloud renames a field. `test/support/fake_cloud.dart` serves them. `app_test.dart` signs in, opens every tab and every page of a client,
and records money; `client_test.dart` covers branches, logins, renewals and the CSV; `demos_menus_test.dart` covers demo requests, what
"needs you" opens and the Excel import. They check what reaches the cloud.

To refresh the fixtures after an API change: run the cloud locally, call the endpoints (the list is in `fake_cloud.dart`) and save
each response under `test/fixtures/` with the same name.

## Not done / know before shipping

- **No push alerts.** Renewals, "needs you" and new demo requests show while the app is open; nothing is pushed when it is closed (the
  cloud can email each demo request instead).
- **The menu editor is web only** (opens the browser; sign in to the console there).
- **Release signing:** `android/app/build.gradle.kts` still signs release builds with the debug key (Flutter's default). Set up an
  upload key before publishing to the Play Store.
