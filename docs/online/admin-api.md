# Admin API (`/api/admin/v1`)

Everything the provider does, as JSON: the console at `/console` (`cloud-console/`) and the phone app (`admin_app/`) both use it. The old
server-rendered portal at `/admin` is gone; its addresses redirect to the same console page. The rules live in `AdminOperations`, `FinanceBook`, `OverviewBuilder` and `FinanceDashboard`,
so a rule changed there applies to both apps.

## Conventions

- **Auth:** `POST /auth/login` returns a token (`nxa_...`). Send it on every other call as `Authorization: Bearer <token>`.
  Tokens last 30 days. There is no sign-in cookie, so a web page cannot make a signed-in browser call the API.
- **Errors** are `{ "code": "...", "message": "..." }`. `code` is stable for the app to branch on; `message` is a sentence to show.
  - `401 unauthorized`: no token, or it expired or was signed out. Sign in again.
  - `400 <code>`: the request was refused (for example `name_required`, `date_past`, `invalid_payment`, `sign_in_taken`).
  - `404 not_found`: the client, branch, login, payment or expense does not exist.
  - `429 rate_limited`: too many wrong passwords. Wait about 15 minutes.
- **Times** ending in `Utc` are UTC (`2026-11-24T10:00:00`). **Dates** (`date`, `from`, `to`) are `yyyy-MM-dd` in the provider's own
  calendar (time zone from `Cloud:TimeZone`). **Months** are `yyyy-MM`.
- **Amounts** are JSON numbers in one currency (`currency` in `/me`, default `$`), at most 2 decimals.
- Values marked "shown once" (connection links, device tokens, phone-login passwords) cannot be fetched again. Make a new one if lost.

## Sign-in and sessions

| Method | Path | Body / query | Returns |
|---|---|---|---|
| POST | `/auth/login` | `{ username, password, deviceName? }` | `{ token, expiresAtUtc, username, sessionId }` |
| POST | `/auth/logout` | | 204. This token stops working. |
| GET | `/me` | | `{ username, sessionId, deviceName, expiresAtUtc, currency, timeZone, today }` |
| GET | `/sessions` | | Signed-in devices: `[{ id, deviceName, createdAtUtc, lastUsedAtUtc, expiresAtUtc, current }]` |
| DELETE | `/sessions/{id}` | | 204. Signs that device out (for example a lost phone). |

## Overview

| Method | Path | Returns |
|---|---|---|
| GET | `/overview` | `{ summary, clients, connected, plans { active, endingSoon, ended }, productsHeld, ordersHeld, pulse[24], litHours, attention[], thisMonth { collected, spent, profit, balance } }` |

Client rows and details carry `hasOnline`, `hasPos` and `type`: `online` (POS + Online), `pos` (POS only) or `menu` (online menu
only). A POS-only client gets no Online or connection warnings; its licences are followed instead (see Licences). A menu-only client
has Online months but no POS: no branch, no link, no licence, and no branch warnings. Details also carry `menuLive`: whether the
client's public menu answers. There is one subscription, Online; the menu is part of it and goes offline when the months and the
grace week run out, for every type.

Each item in `attention` is `{ severity: "warn"|"bad", title, reason, action, portalPath, clientId }`. `portalPath` is the console page it is about (`/console/clients/3#payments`, `/console/sites/<id>`, `/console/licences?renew=5`).
Each item in `pulse` is `{ hourUtc, contacts }`, oldest first, ending with the current hour.

## Clients

| Method | Path | Body / query | Returns |
|---|---|---|---|
| GET | `/clients` | `?search=` (name, phone, email) `&filter=connected\|waiting\|attention\|offline\|menu` | Client rows |
| POST | `/clients` | `{ name, phone?, email?, notes?, until?, type? }` | 201 `{ client, siteId, link { url, expiresAtUtc } }`. `type` is `online` (default), `pos` or `menu`. `online`: the client, its "Main branch" and a connection link (shown once). `pos`: a **POS-only** client: no branch, no link (`siteId` and `link` are null), no Online months. `menu`: an **online-menu-only** client: its Online time is required (else 400 `months_required`), and no branch or link. `until` (`yyyy-MM-dd`) is the last day of Online: today up to 5 years ahead (else `date_past` / `date_too_far`); empty is no Online yet. Older apps send `months` from today instead, still accepted; `until` wins. The older `online: false` still means `pos`. |
| GET | `/clients/{id}` | | Client detail: fields, `subscription`, `sites[]`, `logins[]`, `payments { count, total, last12Months, last }`, `attention[]` |
| PUT | `/clients/{id}` | `{ name, phone?, email?, notes? }` | Client detail |
| POST | `/clients/{id}/activate` | | `{ id, isActive }` |
| POST | `/clients/{id}/online/enable` | | `{ id, hasOnline, link }`. A client with no branch gets its "Main branch", and `link { url, code, expiresAtUtc }` comes back once. |
| POST | `/clients/{id}/online/disable` | | `{ id, hasOnline, hasPos, type }`. POS only from now on: branches and data stay; the portal stops asking about them. Refused (`menu_only`) for a menu-only client, whose only purchase is Online. |
| POST | `/clients/{id}/pos/enable` | | `{ id, hasOnline, hasPos, type, link }`. A menu-only client bought the POS: it becomes POS + Online, keeping its months and menu, and gets its "Main branch"; `link` comes back once. |
| POST | `/clients/{id}/pos/disable` | | `{ id, hasOnline, hasPos, type, link: null }`. Online menu only from now on, for a shop with no Coduo POS: its branches that never connected are removed; its months, menu and logins stay. Refused if a branch has connected or a licence key is on record. |
| POST | `/clients/{id}/deactivate` | | `{ id, isActive }`. All its branches are refused by the cloud; the shops keep selling. |
| DELETE | `/clients/{id}` | | 204. Removes branches, cloud data, subscription and history. **Payments stay** (detached, payer name kept). |
| GET | `/clients/{id}/events` | `?take=50` (max 500) | History, newest first: `[{ id, atUtc, text }]` |

### Online subscription

| Method | Path | Body | Returns |
|---|---|---|---|
| PUT | `/clients/{id}/subscription` | `{ until }` (`yyyy-MM-dd`) | `{ state, startsAtUtc, expiresAtUtc, suspended }`. Sets the last day of Online to exactly that day: later renews, earlier corrects a mistake. Online runs to 23:59:59 of that day in `Cloud:TimeZone`, then the grace week. Today up to 5 years ahead (else 400 `date_past` / `date_too_far`; no day: `date_required`). Leaves a suspension as it is. The console and the phone app use this. |
| POST | `/clients/{id}/subscription/extend` | `{ months }` (1–60) | Older phone app builds only: adds months. Early renewals keep the time left; late ones start now. Also lifts a suspension. |
| POST | `/clients/{id}/subscription/suspend` | | Same shape |
| POST | `/clients/{id}/subscription/resume` | | Same shape |

`state` is one of `None`, `Active`, `Grace`, `Expired`, `Suspended`.

## Branches (sites)

| Method | Path | Body | Returns |
|---|---|---|---|
| POST | `/clients/{id}/sites` | `{ name, machineId? }` | 201 `{ detail, link { url, code, expiresAtUtc } }`: `detail` is the site detail below; the connection link is shown once. |
| GET | `/sites/{id}` | | `{ site, data { held, encrypted, counts }, tokens[], openLink, syncLog[] }` |
| PUT | `/sites/{id}` | `{ name, machineId? }` | Site detail |
| DELETE | `/sites/{id}` | | 204. Deletes the branch's cloud data. Nothing at the shop is touched. |
| POST | `/sites/{id}/link` | | 201 `{ url, code, expiresAtUtc, whatsAppUrl }` (shown once). Older unused links stop working. |
| POST | `/sites/{id}/disconnect` | | Site detail. Revokes the device token and any open link. |
| POST | `/sites/{id}/token` | | 201 `{ token }` (shown once). For support only; links are the normal way to connect. |
| POST | `/sites/{id}/resync` | | Site detail. The shop PC re-sends everything at its next contact. |
| POST | `/sites/{id}/enable` | | Site detail |
| POST | `/sites/{id}/disable` | | Site detail |

`site.connection` is one of `NotLinked`, `WaitingForShop`, `LinkExpired`, `Connected`, `Disconnected`.
`site.health` is one of `Never`, `Ok`, `Stale`, `Down`.
`site.number` is the branch's number within its client (1 is the first) and `site.code` its short code (`B2`; null for the first).

## Phone logins (the shop owner's sign-in to the phone app and owner website)

| Method | Path | Body | Returns |
|---|---|---|---|
| GET | `/clients/{id}/logins` | | `[{ id, signIn, displayName, role, permissions, isActive, createdAtUtc, lastSignInAtUtc, isAdmin, siteId }]`. An admin login (`isAdmin`, `siteId` null) sees every branch; the others only the branch `siteId`. |
| POST | `/clients/{id}/logins` | `{ signIn, displayName?, password?, role?, siteId?, isAdmin? }` | 201 `{ login, password, message, whatsAppUrl }`. With no password, one is made up. The password is shown once. `message` is the text to send the owner (also in `whatsAppUrl`): for an online-menu-only client it points to the owner website instead of asking for the recovery code. |
| PUT | `/clients/{id}/logins/{loginId}` | `{ role?, isActive?, isAdmin?, siteId? }` | The login. `isAdmin: true` makes it an admin; `isAdmin: false` with `siteId` a login of that branch only. A role or branch change, or a disable, signs its phones out. |
| POST | `/clients/{id}/logins/{loginId}/reset-password` | | `{ login, password, message, whatsAppUrl }` (shown once) |
| DELETE | `/clients/{id}/logins/{loginId}` | | 204 |

`signIn` is an email, a phone number or a username. `role` is `owner`, `manager` or `staff`.

## Finance

| Method | Path | Body / query | Returns |
|---|---|---|---|
| GET | `/finance/options` | | `{ currency, methods[], purposes[], expenseCategories[], maxAmount, today }`: what the forms offer |
| GET | `/finance/summary` | `?m=2026-11` or `?y=2026` (default: this month) | The whole dashboard (see below) |
| GET | `/finance/export` | `?m=` or `?y=` | CSV file. Money in is positive, money out negative. |

### Payments (money in)

| Method | Path | Body / query | Returns |
|---|---|---|---|
| GET | `/finance/payments` | `?from=&to=&clientId=` | `[payment]`, newest first |
| GET | `/clients/{id}/payments` | | That client's payments |
| GET | `/finance/payments/{id}` | | payment |
| POST | `/finance/payments` | `{ clientId?, payer?, amount, date?, method?, purposes?, purpose?, reference?, note? }` | 201 payment |
| PUT | `/finance/payments/{id}` | same | payment |
| DELETE | `/finance/payments/{id}` | | 204 |

With no `clientId`, the payment is other income and `payer` says where it came from (for example "Owner capital").
`date` defaults to today; `method` defaults to Cash. A payment can be for several things: `purposes` lists them (from
`/finance/options`: Online subscription, Online menu, POS licence, Set-up / installation, Hardware, Support, Other). They are stored
as one text in the form's order, joined with " + " ("Online subscription + POS licence"), which is what `purpose` holds; the older
single `purpose` still works, and with neither it is Online subscription. Nothing ticked is refused.
A payment is `{ id, clientId, payer, amount, date, method, purpose, purposes[], reference, note, createdAtUtc, createdBy }`.

### Expenses (money out)

| Method | Path | Body / query | Returns |
|---|---|---|---|
| GET | `/finance/expenses` | `?from=&to=&category=` | `[expense]`, newest first |
| GET | `/finance/expenses/{id}` | | expense |
| POST | `/finance/expenses` | `{ amount, date?, category, payee?, note? }` | 201 expense |
| PUT | `/finance/expenses/{id}` | same | expense |
| DELETE | `/finance/expenses/{id}` | | 204 |

### Budgets

A budget applies from its month onward, until a later one replaces it. A year adds up each month's budget.

| Method | Path | Body | Returns |
|---|---|---|---|
| GET | `/finance/budgets` | | Every budget set: `[{ month, incomeTarget, spendingLimit, updatedAtUtc }]` |
| GET | `/finance/budgets/{yyyy-MM}` | | The budget in force that month: `{ month, incomeTarget, spendingLimit, setIn }` |
| PUT | `/finance/budgets/{yyyy-MM}` | `{ incomeTarget?, spendingLimit? }` | The row. A null or missing amount means none from that month on. |
| DELETE | `/finance/budgets/{yyyy-MM}` | | 204. The earlier budget applies again. |

### `/finance/summary` response

```jsonc
{
  "period": { "kind": "month", "label": "November 2026", "from": "2026-11-01", "to": "2026-11-30",
              "query": "m=2026-11", "previous": "m=2026-10", "next": "m=2026-12" },
  "currency": "$",
  "collected": 365, "spent": 143, "profit": 222, "marginPercent": 61, "balance": 5586,
  "previous": { "collected": 250, "spent": 92, "profit": 158 },
  "change": { "collected": "+46%", "spent": "+55%" },   // null when the previous period had nothing
  "payingClients": 3,
  "budget": {
    "monthBudget": { "month": "2026-01", "incomeTarget": 600, "spendingLimit": 250, "updatedAtUtc": "..." },
    "income":   { "planned": 600, "actual": 365, "left": 235, "percent": 61, "over": false },
    "spending": { "planned": 250, "actual": 143, "left": 107, "percent": 57, "over": false }
  },
  "trend": [ { "month": "2025-12", "collected": 1590, "spent": 78, "profit": 1512 } /* 12 months, oldest first */ ],
  "averages": { "collected": 593.75, "spent": 128.25, "profit": 465.5 },
  "byPayer":    [ { "name": "Sunrise Pharmacy", "amount": 130, "count": 1, "clientId": 5 } ],
  "byPurpose":  [ { "name": "Online subscription", "amount": 365, "count": 3, "clientId": null } ],
  "byCategory": [ { "name": "Transport", "amount": 60, "count": 1, "clientId": null } ],
  "renewals": [ { "clientId": 3, "name": "Beirut Electronics", "endsAtUtc": "...", "lastPaid": 115 } ],
  "renewalsExpected": 115,
  "attention": [ { "severity": "warn", "title": "...", "reason": "...", "action": "...", "portalPath": "...", "clientId": 2 } ],
  "lines": [ { "type": "payment", "id": 41, "date": "2026-11-19", "who": "Cedar Bakery", "clientId": 2,
               "details": "Online subscription · OMT", "note": null, "amount": 120 } ]
}
```

## Licences (POS licence keys)

Every Coduo POS licence key the cloud knows about, linked to its client and to the branch whose shop PC has the same Machine ID.
Keys get here five ways (`source`): **Cloud** (issued here), **Keygen** (Coduo Studio, the desktop keygen, or LicenseIssuer reports each key it
signs), **Pasted**, **Imported** (from `issued.csv`, details only), **Till** (a connected shop PC showed its key at check-in; the key
text is not kept). The same key reported twice is one record.

| Method | Path | Body / query | Returns |
|---|---|---|---|
| GET | `/licenses` | `?show=current\|attention\|unassigned\|all&search=&clientId=` | `[licence]`, newest first. `current` (default) leaves out replaced keys. |
| GET | `/clients/{id}/licenses` | | That client's licences, replaced ones included |
| GET | `/licenses/{id}` | | licence |
| GET | `/licenses/signer` | | `{ state, ready, message }`: whether keys can be issued here (`Off`, `Missing`, `NotProtected`, `Unreadable`, `Ready`) |
| GET | `/licenses/prices` | | `{ currency, basic: { firstBranch, furtherBranch }, pro: { … }, extraPc, onlinePerBranch }`: the yearly prices, for the issue form only |
| POST | `/licenses/issue` | `{ clientId?, machineId, customer?, kind, plan, seats?, days?, until?, note?, paymentAmount?, paymentMethod?, passphrase }` | 201 `{ license, whatsAppUrl }` |
| POST | `/licenses/record` | `{ key, clientId?, source?: "Keygen", note? }` | 201 new / 200 already on record. The signature is checked. |
| POST | `/licenses/import` | the issued.csv file as the body (`text/csv`) | `{ added, alreadyKnown, linked, problems[] }` |
| PUT | `/licenses/{id}` | `{ clientId?, note? }` | licence. `clientId: null` unlinks; a missing field is left as is. |
| DELETE | `/licenses/{id}` | | 204. Refused (`issued_here`) for keys issued here. The key keeps working at the shop either way. |

A licence is `{ id, clientId, clientName, siteId, machineId, customer, kind, plan, seats, issuedOn, validUntil, timeLimited, status,
statusLabel, serial, key, source, paymentId, note, createdAtUtc, createdBy }`. `key` is null when only the details are known.

`status` is `Active`, `EndingSoon` (time-limited, 14 days or less), `Grace` (ended, the shop still sells for 7 days), `Expired`,
`Updates` (Full key), `UpdatesEnding` (updates plan ends within 30 days), `UpdatesEnded` or `Superseded` (a newer key exists for that PC).

**Issuing:** `kind` is `yearly` or `trial` (`provisional` is accepted as the old name of yearly; `full` is refused with `bad_kind`); `plan` is `basic` or `pro` (required, never assumed); `seats` (the PCs covered) is
1–255, on either plan. Length: `until` (yyyy-MM-dd), else `days`, else 365 / 45 / 14 by kind. `customer` defaults to the client's name (cut to
60 bytes). `paymentAmount` also records a "POS licence" payment in Finance, linked to the key. Errors: `wrong_passphrase` (400),
`passphrase_required` (400), `rate_limited` (429, after 5 wrong passphrases), `signer_off` / `signer_missing` / `signer_notprotected` /
`key_mismatch` (409: the server is not set up to sign), plus the usual 400 codes (`bad_machine_id`, `bad_plan`, `bad_seats`, ...).

Ending licences also appear in `/overview` `attention` and in `/finance/summary` `renewals` (with `what` and `licenseId`).

## Online menu editor

The menu editor API (`/menu/v1/...`, used by `wwwroot/owner/menu.html`) also accepts the admin token. Add `?client={id}` to
every call to say which client's menu you are editing, as the console does.

## Online menus (filling a client's menu for them)

Provider only: none of this is on the owner side. The console's Online menus page and the client page's Online menu card use it.

| Call | What it does |
|---|---|
| `GET /menus` | Every client with Online or a menu: `clientId`, `clientName`, `isActive`, `type`, `live`, `state` (`none` / `draft` / `published`), `editorUrl` (the menu editor opened as that client), and `menu` (null before one is made): `title`, `slug`, `url`, `previewUrl` (works before publishing), `sections`, `items`, `hidden`, `noPicture`, `fromPos`, `currency`, `updatedAtUtc`. Menus first, most recently changed first. |
| `GET /clients/{id}/menu/template` | An .xlsx made for this menu: Items sheet (Section, Name, Description, Price, one `Price: <order type>` column per order type, Hidden, Sold out) with dropdowns, a Guide sheet with an example, a hidden Lists sheet. |
| `POST /clients/{id}/menu/import` | Body: the .xlsx as is (`Content-Type` the xlsx type, at most 10 MB, at most 5000 items). Checks it and saves nothing, unless `?apply=true`. |
| `POST /clients/{id}/menu/import/rows` | Body: `{ rows: [...] }`, the `items` of a check as they were or after editing (same fields). Checks them again; `?apply=true` saves them. This is the console's "review, edit, confirm" step. |

Both import calls answer the same shape: `applied`, `rows`, `added`, `updated`, `unchanged`, `skipped`, `newSections`, `issues`
(`row`, `message`, `skipped`; at most 200, then `moreIssues`), `currency`, `sections` (on the menu now), `orderTypes` (`id`, `name`),
and `items`, one per row in order: `row` (the file's row number), `section`, `name`, `description`, `price`, `typePrices`
(order type id → price), `hidden`, `soldOut` (all as typed, so a review can show and fix them), `status` (`add`, `update`, `same`,
`skip`), `message`, `fromPos`, `priceText`, `typePriceTexts`.

Rules: a row whose section and name match an item on the menu (case ignored) updates it, and its empty cells keep what it has; any other
row adds an item (Name and Price needed). A section not on the menu is made. An item from the POS keeps its name, price and section (a note
says so). A row with a problem is left out; the others go in, in one transaction. A client with no menu gets one on the first apply.
Applying writes a line on the client's history. Errors: `bad_file` (400) when the file cannot be read, has no Name column, names an
order type the menu does not have, or there are no rows.

## Demo requests (the landing page's slip)

The slip at the bottom of the landing page posts to `POST /api/demo-requests` (outside `/api/admin/v1`, no sign-in). Body (JSON, or
a plain form post when scripting is off): `business` (what they sell and where, needed, up to 300), `phone` (needed, phone shape),
`name` (optional, up to 80), `plan` (`Basic`, `Pro` or `Online`, from the coupon they tore; anything else is dropped), `website` (a
hidden field: when filled the answer is still 201 and nothing is kept). Answers 201 `{ ok: true }`; a form post is sent back to
`/?demo=sent#contact` or `/?demo=failed#contact`. Errors: `business_required`, `phone_required`, `bad_phone` (400), `rate_limited`
(429, after 6 slips from one address in 10 minutes).

| Call | What it does |
|---|---|
| `GET /demo-requests` | `?show=open` (default: not done), `done` or `all`. Answers `unseen` (no one has opened them, whatever `show` says), `latestId` (the newest request's id, so a poller can tell when one arrives) and `items`, newest first, at most 500: `id`, `name`, `phone`, `business`, `plan`, `phoneLink` (tel:), `whatsAppLink` (wa.me with a greeting filled in), `createdAtUtc`, `seenAtUtc`, `doneAtUtc`. |
| `POST /demo-requests/seen` | Marks every request seen (`{ seen: n }`). The console calls it when its Demo requests page opens, which clears the rail badge. |
| `PUT /demo-requests/{id}` | Body `{ done: true \| false }`: handled (called back, demo given), or open again. Answers the request. |
| `DELETE /demo-requests/{id}` | Deletes it for good (204). |
| `POST /demo-requests/test-email` | Sends a sample alert now (`{ sentTo: [...] }`). `email_off` (409) while email is not set up; `email_failed` (502) with the mail server's own words when it refuses. |

The console polls `GET /demo-requests` every 30 seconds, even in a background tab: the rail shows the `unseen` count, the tab title
starts with it, and a new request brings a toast and, once the provider allows it on the Demo requests page, a desktop notification.
With no console open, email covers it; `GET /demo-requests` also answers `email` (`on`, `to`).

**Email alerts.** Each new request is emailed once both settings below are in the server's `cloud.settings.json` (site root; the
publish never overwrites it). The email is plain text: name, what they sell, phone, plan, the time in the provider's zone, WhatsApp and
call links, and a link to `/console/demos` when `PublicUrl` is set.

```json
"Mail": { "Host": "smtp.gmail.com", "Port": 587, "UseSsl": true, "UserName": "you@gmail.com", "Password": "app password", "From": "", "FromName": "Coduo POS" },
"DemoAlertEmails": "you@gmail.com, partner@example.com"
```

Use port 587 (STARTTLS); port 465 does not work with the .NET mail client. A Gmail account needs 2-step verification and an app
password (Google account, Security, App passwords), not the account password. `From` defaults to `UserName`. The visitor never waits
for the mail: it is queued and sent in the background, and a failure is only logged (the request is on the console either way).
Restart the site after changing the file, then press "Send a test email" on the console's Demo requests page.
