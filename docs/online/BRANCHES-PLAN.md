# Extra PCs and branches: the plan

Written 2026-12-14. **Phases 1 and 3 are built (2026-12-15). Phase 2 is built but not yet tried on two real PCs. Phases 4 and 5 are not built.** It builds on `STORE-SERVER.md` (one server PC per store) and
`PLATFORM.md` (the Cloud copy).

## 1. The shape

```
                         Coduo Cloud
              owner website + phone app: one branch, or all
                 ▲                              ▲
                 │ internet                     │ internet
        ┌────────┴────────┐            ┌────────┴────────┐
        │ Branch 1        │            │ Branch 2        │
        │ server PC + DB  │            │ server PC + DB  │
        └──▲───────────▲──┘            └──▲──────────────┘
           │ shop network                 │
         PC 2        PC 3               PC 2
```

- **One branch = one server PC = one database = one licence key = one Cloud connection.**
- The extra PCs of a branch hold no data. They work through their branch's server PC over the shop network.
- Only the server PC talks to the Cloud. If the internet is down, every branch keeps selling.
- The combined view is put together on the owner's phone or browser, because the Cloud cannot read shop data (it is encrypted).

## 2. Decided

| | Basic | Pro |
|---|---|---|
| First branch, 1 PC, per year | $180 | $240 |
| Each further branch, 1 PC, per year | $150 | $200 |
| Each extra PC in a branch, per year | $20 | $20 |
| Online, per branch, per year, on top | $60 | $60 |
| Users | no limit | no limit |

Example: Basic, 2 branches, the first with 2 PCs = 180 + 20 + 150 + (2 x 60) = **$470 a year**.

- Pro no longer includes unlimited PCs, so the Pro text on the landing page changes.
- **Each branch owns its products completely:** quantities, prices, costs, expiry dates, minimum stock. Nothing is shared or
  overwritten between branches.
- Every branch's server PC is linked to Online.

### Who sees what (decided 2026-12-15)

**A branch never reaches another branch. Only admins see all branches.**

| Who | Signs in on | Sees |
|---|---|---|
| Branch staff, including a branch's own administrator | Their branch's PCs | That branch only. Their user does not exist at any other branch |
| Branch login (manager or staff) | Phone, owner website | That branch only. No branch picker, no totals, no names of other branches |
| **Admin** (the business owner and whoever they choose) | Phone, owner website | Every branch, and the total |

- The Cloud enforces it, not only the screens: a branch login asking for another branch gets the same "not found" as a branch that does not exist.
- It also holds if a branch PC is stolen: **each branch keeps its own encryption key**, and no branch PC ever holds another branch's key.

### Assumed (say so if wrong)

1. Branches of one client may be on different plans.
2. Clients who already have a Pro key for several PCs keep it as it is until renewal.
3. The branches page is on the owner website and the phone app. A branch's Coduo POS shows nothing about other branches.
4. Customers and their debts belong to the branch that made them. The total adds them up; a customer does not pay at another branch.

## 3. What exists and what is missing

| Piece | Today |
|---|---|
| PC count inside the signed key, "Add a till", pairing code, cap | Built |
| A second PC actually selling | Built (phase 2), tried with two copies on one PC only |
| Receipt and drawer at the second PC | Built (phase 2), not tried on real printers |
| Several branches per client in the console, each with its own link and Cloud copy | Built |
| Owner website showing more than one branch | Built (phase 3): an admin picks the branch. The phone app too since 2026-12-15 |
| One admin login that opens every branch | Built (phase 3) on the owner website; in the phone app since 2026-12-15 |
| Keeping branches apart | Built (phase 3): every login is an admin or belongs to one branch, and the Cloud checks it on every request |

On 2026-12-22 the owner asked for the new prices on the landing page, so it now lists the price of each branch and each extra PC
(the "as many counters as you need" line on Pro is gone). An extra PC is on sale before phase 2 has been tried on two real PCs.

## 4. Phases

### Phase 1: prices and limits (small) - built 2026-12-15

- Remove the user limit on every plan: `PlanRules`, `UserLimitGuard`, the users screens, the tests.
- Let a Basic key cover several PCs: `PlanRules`, `LicenseCodec`, and the three places that issue keys (Coduo Studio, `LicenseIssuer`,
  the console).
- Console: the licence form shows the yearly price (plan, first or further branch, extra PCs), and **Paid in full** copies it into the payment.
- `LICENSING.md` updated. The landing page shows these prices since 2026-12-22 (the owner asked for it before phase 2 was tried on real PCs).
- Old installs: a build from before this reads a Basic key for 3 PCs as 1 PC. Update the shop first, then send the key.

Done when: a Basic key for 3 PCs activates, shows "1 of 3 PCs", and a 4th user can be added.

### Phase 2: the second PC works (large, and the one to prove first) - built 2026-12-15, real PCs still to try

How it was built and what was tried: `STORE-SERVER.md`, section 8.

- **Same installer, one question on first start:** "This is the main PC" or "Connect to the main PC". A connected PC starts no server
  and has no database; it opens the main PC's screens.
- **Main PC opens to the shop network**, only after the owner turns it on: firewall rule, fixed port, and Windows kept from sleeping.
- **Finding the main PC:** by its computer name, with a typed address as the fallback. A clear "main PC is off" screen that retries.
- **Security:** encrypted connection with the main PC's own certificate, trusted at pairing, because PINs cross the shop network.
  A PC that is not paired sees only the pairing screen (today only selling is blocked, it could still sign in and read).
- **Printing and the drawer at the right PC:** the main PC prepares the receipt, the PC that sold prints it and opens its own drawer.
  Every print button goes through this, and each PC has its own printer choice.
- **Which PC sold it** is kept on the receipt and the drawer session, with a filter in sales and the Z report. Drawers are already
  per cashier, so two counters can be open at once.

Done when: two real PCs sell the last item at the same moment and only one succeeds, each prints on its own printer, and pulling the
main PC's network cable shows the right message and loses no finished sale.

Needs from the owner: a second PC and a second receipt printer for the test.

### Phase 3: branches in the Cloud (medium) - built 2026-12-15

How it was built: see "Phase 3 as built" at the end of this phase.


- Console: "Add a branch" issues its link, records the further-branch price, and shows each branch's plan, PCs and renewal.
- **Every login is either an admin or belongs to one branch.** The Cloud checks it on every request: reading, changes, menu and orders.
- **A branch PC manages only its own branch's logins.** It does not list admins and cannot make, reset, change or remove one.
- **Making an admin:** you mark the login as admin in the console, at the owner's request. That alone opens no data, because the keys are not yours to give.
- **The admin adds each branch once:** on their own phone or website they type that branch's recovery code, and it is locked with their password.
  After that, one sign-in opens every branch. The admin's password is never typed at a branch PC.
- **An admin changes their password on their own phone or website**, which locks all the branch keys again. If it is forgotten, you reset it
  in the console and they type each branch's recovery code again.
- **Existing logins stay with the branch they have today.** Nobody becomes an admin by accident when a second branch is added.
- **The online menu** is shared by all branches, so with several branches only an admin edits it. A branch login sees its own branch's orders.
- Changes sent from the phone are tied to one branch, so they cannot be replayed at another.
- **Branch code in receipt and invoice numbers** (`B2-INV-2026-000001`). Without it two branches of one company issue the same invoice
  number. The first branch keeps its numbers as they are.

Done when: an admin opens both branches with one sign-in, and tests prove that a branch 2 login **and** a branch 2 PC are refused everything of
branch 1: data, changes, logins, menu orders and even its name.

#### Phase 3 as built

- **Data:** `OwnerUser.SiteId` (its branch) and `OwnerUser.IsAdmin`; `OwnerBranchKey` holds an admin's key for each branch, locked with its
  password; `Site.BranchNumber` (1, 2, 3..., never reused, from `Client.LastBranchNumber`). Migration `AddBranchLogins` numbers the
  existing branches by age and pins every existing login to its client's branch.
- **The check:** `OwnerAuth` (`CommandServices.cs`) picks the branch from the `X-Coduo-Branch` header among the branches the login may
  open (`OwnerBranches.MayOpen`). Any other id, or a branch of another client, gets the same 404 as a made-up one.
- **Branch PCs:** `DevicePhoneLoginEndpoints.cs` lists and changes only its own branch's non-admin logins.
- **Online menu:** with several branches only an admin edits it (403 `admin_only`); a branch login lists and moves its own branch's orders.
- **Console:** branch cards show the branch number, code, plan, PCs and renewal; "Add a branch" opens the new branch with its link;
  each phone login has a "which branch do they see" picker (a branch, or Admin). A new login must name its branch when there are several.
- **Owner website:** an admin gets a branch picker. A branch it has not added asks for that branch's recovery code once (and the
  password, after a reload, to lock it); then the password opens every branch. Shop PC > Your password changes it and locks every branch
  key again in the browser (`POST /owner/v1/auth/password`). Keys are kept per branch in the browser.
- **POS:** the server PC learns its code on each check-in (`SyncPing.BranchCode`, kept in AppSettings `BranchCode`). Receipts become
  invoices `B2-INV-...`; the first branch keeps its invoice numbers. **Sale numbers (changed 2026-12-15, at the owner's request):** the
  branch's two digits and its own six-digit serial, `01-002362` at the first branch, `02-038093` at the second, never restarting; the order
  carries its receipt's number (`Infrastructure/Data/SaleNumbers.cs`). Sales made before keep their printed numbers (`RCP-20261215-002`),
  and their orders show that number too. An order whose receipt failed is shown as `ORD-000042`.
- **Tests:** `Cloud.Tests/BranchIsolationTests.cs` (14) proves a branch 2 login and a branch 2 PC are refused everything of branch 1;
  `Tests/Repositories/BranchCodeNumberTests.cs` (3) the numbers.

Not done in phase 3:

- **Phone app:** done on 2026-12-15, with phase 4 (see there).
- **Credit notes** (`CN-000001`) have no branch code yet.
- **SQL Server:** the migration and its data step were run on SQLite only (tests and a fresh database); the SQL Server one was not run.
- **Branch logins on the menu page** of a client with several branches get "admins only" instead of an orders-only view.
- **Not tried with real shop PCs** at two branches.

### Phase 4: the branches page (large) - first part built 2026-12-15 (owner website)

**As built, 2026-12-15:** the owner website has an "All branches" page (`#branches`, in `Cloud/wwwroot/owner/owner.js`, section
"all branches"), for admins of a client with two or more branches. It is the first choice in the branch picker and in the side menu.
On a phone it is only in the picker, so the tab bar keeps five tabs. A branch login never sees it.
- No cloud code changed. The cloud cannot read the rows, so the browser reads each branch's own copy. Each read carries that branch's
  `X-Coduo-Branch` header and is opened with that branch's key from this browser. The browser then adds the branches up.
- Period: Today, Yesterday, Last 7 days, This month, or two picked dates. Receipts and their lines are read newest first, only back to
  the start of the period. Products, customers, batches, expenses and currencies are read whole.
- Overview: sales, receipts, average basket, expenses and customer debts, per branch and in total, with each branch's last contact.
  Money goes into each branch's main currency at that branch's `RateToUSD`. If the main currencies differ, the totals are shown per
  currency.
- Products sold, and Stock and prices: one row per barcode with a column per branch. Price differences are marked and can be
  filtered, as can low or out of stock. Products without a barcode are listed by branch under "Not matched".
- Expiry: batches still in stock that have expired or expire within 30 days, at every branch, soonest first.
- A branch not open in this browser is named above the totals, with an "Open it" button, and left out of them. So is one that could
  not be read. A branch quiet for over an hour is named too.
- Tried on two local test shops: each branch's figures equal its own Today page (sales, receipts, debts), and "All" is their sum.

**The phone app, as built 2026-12-15** (`mobile/`):
- **Signing in:** an admin's sign-in opens every branch key it holds with the password, on the phone. Each key is kept in secure storage
  under its own name (`shop_key:<branch id>`), never in one slot. The branch list and the chosen branch are kept in preferences.
- **Branch on every call:** each call names the chosen branch (`X-Coduo-Branch`, `HttpOwnerApi.forBranch`). A branch login names none
  and works as before, with its one key under `shop_key`.
- **Branch picker:** a chip under the shop's name on Today, and a card at the top of Manage. It offers "All branches" or one branch.
  A branch whose key the phone lacks says "Needs its recovery code once".
- **Switching branch:** this drops the other branch's rows and opens the new one's with its own key. A refresh still running for the
  old branch is dropped, never mixed in (`ShopData._slot`). Alerts while the app is closed watch the branch last chosen.
- **Adding a branch:** its recovery code opens it, and its key is locked with the admin's password and left with the cloud
  (`PUT /branches/{id}/key`), as on the website. After an app restart the password is no longer in memory, so the phone asks for it once.
- **"All branches":** the website page's rules (`lib/data/all_branches.dart`, `lib/screens/all_branches_screen.dart`). Periods: today,
  yesterday, 7 days, this month and picked dates. Tabs: overview with each branch, products sold, stock and prices, and expiry.
- **Tried:** against the local test cloud, the phone's figures equal the website's (today $371.18 from 30 receipts, the month $5,216.22
  from 346, 5 low, 1 price differs, 3 expiry batches). The branch login got 404 for another branch. Tests: `test/branches_test.dart`.

**Cash and VAT, as built 2026-12-16** (website and phone app, same rules; no cloud or POS change, the tables were already mirrored):
- **Cash tab:** what each open drawer should hold now, per currency, with the cashier and since when; and the shifts closed in the
  period with expected, counted and short or over. Worked out as `CashDrawerService` does: opening cash (per currency from
  `CashDrawerCounts`), plus cash sales (a split payment counts only its cash part; a sale that recorded its notes in `ReceiptCash`
  counts those notes; card and other kinds are left out), less drops. The newest open drawer per cashier counts. A drawer open more than
  31 days is named but not worked out, so the page never reads that far back. Totals add dollars to dollars and pounds to pounds, with
  no exchange rate.
- **VAT tab:** per branch and in total, in pounds as each document saved them: VAT on sales less returns (box 100), on purchases (200),
  on expenses (210), the net to pay or credit, the last filed period (reopened ones ignored), and "not registered" or "no pounds figure"
  notes. The credit carried in (box 310) is not taken off; the note says so.
- **This quarter** was added to the periods, for VAT.
- **Tried:** on the two local test shops (open drawers by two cashiers with a mixed-currency sale, a card sale and a drop, VAT on, a VAT
  purchase, a VAT expense, a return, a shift closed $5.90 short, November filed at Beirut). The website and the phone showed exactly
  the POS's own figures: drawers $155.60 + 1,000,000 L.L. and $151.20 + 1,000,000 L.L.; VAT credit 64,440 and 134,250 L.L.
- Also fixed: expenses were counted on their UTC calendar day, so a late-night expense could fall on the wrong day; and the phone app
  showed amounts with cents as "$5.9" instead of "$5.90".

- **Amounts before VAT (2026-12-16):** column 1 of each branch's declaration, per branch and in total: taxable sales (100), zero-rated
  (130) and exempt (140), less returns, and every purchase received (200) and expense recorded (210), with VAT or without. Worked out as
  `VatReturnService`'s `VatForm`: a sale's discount (or cash rounding) is shared over its lines as at checkout (`VatMath.ShareDiscount`),
  each document at its own day's rate (the rate it saved, else the one its pounds VAT implies, else 1 for pounds, else today's rate,
  which is named), whole pounds. Reads `CreditNoteItems` whole and a few more columns; no cloud or POS change. A return of a sale
  older than the period is judged by its own lines' VAT treatment and its own pounds VAT, as its sale is not read.
  Tried on the two test shops after a discounted sale over a standard, a zero-rated and an exempt product, a return of the exempt line,
  a 10%-off exempt sale, and a purchase and an expense without VAT: every box on the website and the phone equalled the POS's own
  declaration (all branches: 2,319,840 / 614,865 / 773,280 / 3,938,000 / 3,132,500 L.L.).

- **Sales chart (2026-12-16):** on the Overview tab, the period's sales as bars stacked by branch: by hour for one day (08:00 to 20:00,
  widened to any hour that sold), by day up to 92 days, by week past that. The same receipts as the Sales figure (not void, in the
  period, each in its branch's main currency at its own rates), so the bars add up to it; one chart per main currency. A branch keeps
  its colour by its place in the branch list (a fixed colour-blind-safe order of eight; past eight branches the rest share one
  "Other branches" bar). The website shows each bar's figures on hover or keyboard focus and has "Show as a table"; the phone shows
  them when a bar is tapped. Both name the best day (or hour, or week). Oldest on the left in Arabic too, as on the Today chart.
  Tried on the two test shops: today, 7 days, this month and this quarter all add up to the Sales figure (5.68, ,365.32,
  ,271.90, 4,565.40), and the phone shows the same bars and figures as the website.

**Not yet:** a try on a real phone with two real shops.


**Admins only.** On the owner website and the phone app, with a picker at the top: **All branches** or one. A branch login keeps today's pages.

| Section | All branches | One branch |
|---|---|---|
| Today | Total, and each branch side by side | As today |
| Sales and reports | Any dates, totals by branch and by product | Same, for the branch |
| Stock | Each product with the quantity at every branch, and the total | Its list, with low stock |
| Prices | Each product's price per branch, differences marked | Edit price, adjust stock |
| Expiry | Nearest dates across branches | Its batches |
| Debts, cash, expenses | Sum and per branch | Its details |
| Branch state | Last contact, for every branch | Same |

- **Totals by product match on the barcode.** Products without one are listed under "not matched", never guessed by name.
- Money is added up in the main currency with each branch's own rate, and the page shows how fresh each branch's numbers are.
- A branch that is offline is named next to the total, so a partial total never looks complete.
- VAT: one company files one return, so the page gives the total of the branches' VAT boxes. Check with an accountant before relying on it.

Done when: for the same dates, "All" equals the sum of each branch's own reports, checked on two test shops.

### Phase 5: working between branches (medium, after the first client uses phase 4)

**Started by an admin**, from the branches page. A branch sees only what was sent to it.

- **Send a product to other branches:** type it once, it is created there with quantity 0, and each branch then sets its own price.
- **Change a price at several branches** at once, by choice.
- **Move stock:** the admin orders the move, branch 1 sends, the goods are "on the way", branch 2 confirms what arrived. Both product histories record it. It works
  if one side is offline; the other sees it later.

## 5. Order

1 → 2 → 3 → 4 → 5. Extra PCs can be sold after phase 2, and branches after phase 4. Phases 3 and 4 do not depend on phase 2, so they can
go first if a client with branches is waiting.

## 6. Not planned

- One shared product list that forces the same products on every branch.
- Shared customer debts between branches.
- A second PC that sells while its main PC is off.
- Selling without a main PC in the branch (one database in the Cloud).
