/* Coduo POS Online, owner site.
   Signs in with the owner account. A login made on the shop PC needs nothing else: its password is stretched here (PBKDF2) into a
   proof for the cloud and a key that opens the shop key the cloud hands back locked (Sync/LoginKey.cs), so the password never leaves
   this browser. Any other login asks for the shop's recovery code once. Then it reads the encrypted copy of the shop through
   /owner/v1 and decrypts it here in the browser (AES-256-GCM, same format as the phone app: "e1." + base64(nonce|ciphertext|tag),
   table and row id bound in as authenticated data). The key never leaves this browser and is kept as a non-extractable CryptoKey.
   What was read is kept in this browser for the next visit, locked with the same key (see "the copy kept in this browser").
   Changes (new product/customer/supplier, product edit, stock adjustment) go the phone app's way: sealed here with the same key
   (purpose "command", bound to the change type), queued by the cloud, applied by the shop PC, whose sealed answer is opened here. */
(function () {
'use strict';
var $ = function (s) { return document.querySelector(s); };
var API = '/owner/v1';
var BRAND = window.CODUO_BRAND;

/* ---------- copy ---------- */
var D = {
en: {
 today: 'Today', sales: 'Sales', stock: 'Stock', products: 'Products', productsSub: 'Prices as of the last copy. Tap an item to change it.', shop: 'Shop PC', signout: 'Sign out', lock: 'Lock data', dark: 'Dark mode', online: 'Online',
 greetM: 'Good morning', greetA: 'Good afternoon', greetE: 'Good evening',
 copyAt: 'Copy updated {0}', never: 'The shop PC has not sent anything yet.', refresh: 'Refresh', updating: 'Updating your shop data...',
 salesToday: 'Sales today', vsLast: '{0} vs last {1}, same hours', legToday: 'Today', legLast: 'Last {0}', soFar: 'so far',
 payments: 'Payments', receipts: 'Receipts', avgBasket: 'Average basket', noSalesYet: 'No sales yet today.',
 needs: 'Needs you', recent: 'Recent receipts', seeAll: 'See all sales', allGood: 'Nothing needs you right now.',
 nLow: '{0} items to reorder', nLowD: '{0} below their minimum and {1} out of stock.', seeStock: 'See stock',
 nDebt: 'Customers owe {0}', nDebtD: '{0} customers have an unpaid balance.', nDebtD1: '1 customer has an unpaid balance.', findSale: 'Search receipts',
 shopQuiet: 'The shop PC has been quiet for {0}', shopQuietD: 'Sales made since then appear here once it reconnects. The shop PC keeps selling.', seeShop: 'See shop PC',
 salesSub: 'Every receipt your shop PCs copied to the cloud, newest first.', yesterday: 'Yesterday', byDay: 'Takings by day', daysShown: 'Last {0} days', daysShown1: 'That day', allPay: 'All payments', pickOne: 'Pick a receipt to see what was sold.', walkIn: 'Walk-in', nRcpt: '{0} receipts', nRcpt1: '1 receipt',
 backTo: 'Showing receipts back to {0}.', older: 'Load older receipts', loadingOlder: 'Loading older receipts...', allHere: 'That is every receipt the cloud holds.',
 lookedTo: 'Searched receipts back to {0}.', lookMore: 'Search further back', noReceipts: 'No receipts yet. They appear here once the shop makes a sale.', findHint: 'Receipt number or customer',
 shownOf: 'Showing {0} of {1}.', showMore: 'Show more',
 all: 'All', cTime: 'Time', cId: 'Receipt', cCust: 'Customer', cItems: 'Items', cPay: 'Payment', cTot: 'Total',
 noMatch: 'Nothing matches.', rcpt: 'Receipt {0}', rMeta: '{0}, {1}', rTotal: 'Total', discount: 'Discount', voided: 'Void', close: 'Close', loadingItems: 'Loading the items...', noItems: 'No item lines were copied for this receipt.',
 stockSub: 'Quantities as of the last copy. They change when the shop sells.', find: 'Search items', low: 'Low', out: 'Out of stock', cName: 'Item', cQty: 'In stock', cMin: 'Minimum', cPrice: 'Price',
 inStock: 'In stock', lowS: 'Low', outS: 'Out', min: 'min',
 shopSub: 'Whether your shop PC is talking to the cloud. It keeps selling when it loses contact.', lastContact: 'Last contact', lastCopy: 'Last copy of your data', plan: 'Online plan', renews: 'Runs until {0}',
 sActive: 'Active', sGrace: 'Ended recently, still updating', sExpired: 'Ended', sSuspended: 'Paused by your provider', sNone: 'Not started',
 planNote: 'If the plan ends the shop PCs keep selling. This site stops updating after 7 days.', menuH: 'Online menu', menuP: 'A public page with your products, pictures and prices. Share it by link or print its QR code for the tables.', menuOpen: 'Open the menu editor', contactOk: 'In contact', contactLate: 'Quiet', contactOff: 'Offline',
 signTitle: 'Sign in', signSub: 'See your shop from your phone.', email: 'Email, phone or username', pass: 'Password', show: 'Show', hide: 'Hide', signBtn: 'Sign in', signing: 'Signing in',
 errEmail: 'Enter your email, phone number or username.', errPass: 'Enter your password.', noOnline: 'No account yet? Ask your provider to set one up for you.',
 lpH: 'See your shop without standing in it.', lpP: 'Sales, stock and the shop PC\'s status, copied from the shop PC every few minutes.',
 lp1: 'What you sold today and how it compares with last week', lp2: 'What is running low', lp3: 'Whether the shop PC is connected',
 trust: 'Your shop\'s data is locked with a key that only you hold. We cannot read it, and neither can this server.',
 startTitle: 'What would you like to open?', startSub: 'Signed in to {0}.', startShop: 'Your shop', startShopP: 'Sales, stock and debts from the shop PC. Asks for the recovery code once in this browser.',
 startMenu: 'Online menu', startMenuP: 'Your public menu: items, pictures, prices and the QR code for the tables.', startBack: 'Back',
 branch: 'Branch', branchNeedsCode: 'needs its recovery code', unlockBranch: 'Unlock {0}',
 branchSub: 'Type this branch\'s recovery code, printed from its shop PC (Settings, then Online). After this once, your password opens it too.',
 branchPw: 'Your password', branchPwHelp: 'So this branch opens with your password from now on. It is checked here and never sent to us.',
 myPwH: 'Your password', myPwP: 'It opens every branch. Changing it here locks every branch again with the new one, and signs out your other phones and browsers.',
 curPw: 'Current password', newPw: 'New password', newPw2: 'New password again', pwSave: 'Change password', pwChanged: 'Password changed. Every branch opens with the new one.',
 errPwMatch: 'The two new passwords are not the same.', errPwShort: 'At least 8 characters.',
 unlockTitle: 'Unlock your shop data', unlockSub: 'Type the recovery code printed from the shop PC (Settings, then Online). It stays in this browser and is never sent to us.',
 code: 'Recovery code', unlockBtn: 'Unlock', unlocking: 'Checking the code', errInvalid: 'That is not a recovery code. Check for a typo; it has 56 letters and numbers.',
 errWrong: 'That code does not open this shop\'s data. It may belong to another shop or an older key.',
 unlockPwSub: 'Type your password to open the shop\'s data in this browser again. It is checked here and never sent to us.',
 useCode: 'Use the recovery code instead', usePw: 'Use my password instead', errPwWrong: 'That password is not right.', checkingPw: 'Checking',
 errNeedsCode: 'This login now needs the recovery code. Or set its password again on the shop PC: Settings, Online, Phone logins.',
 startShopPw: 'Sales, stock and debts from the shop PC. Asks for your password.',
 hint: 'Example format: ABCD-EFGH-IJKL-... (dashes and capitals are optional)',
 errNoShop: 'No shop PC is connected to this account yet.', errPlan: 'The online plan is not active. Contact your provider.', errNet: 'Could not reach the cloud. Check your internet and try again.',
 errRate: 'Too many attempts. Try again in a few minutes.', errGeneric: 'Something went wrong. Try again.', errCreds: 'The sign-in name or password is not right.', errMayNot: 'Your login is not allowed to see this.',
 cash: 'Cash', ago: '{0} ago', min1: '{0} min', hr1: '{0} h', day1: '{0} d', justNow: 'just now', ready: 'Data decrypted in this browser', retry: 'Try again',
 changes: 'Changes', chSub: 'What you asked the shop PC to do. It applies each change when it is online.',
 newProduct: 'New product', newCustomer: 'New customer', newSupplier: 'New supplier', editProduct: 'Edit product', adjust: 'Adjust stock',
 fName: 'Name', fBarcode: 'Barcode', fBarcodeH: 'Type it or read it from the packaging.', fCategory: 'Category', fSupplier: 'Supplier', fPrice: 'Selling price', fCost: 'Cost',
 fStock: 'In stock now', fMin: 'Warn me below', fUnit: 'Sold by (optional)', notSet: 'Not set', choose: 'Choose...',
 uPiece: 'Piece', uKg: 'Kilogram', uLiter: 'Liter', uM2: 'Square meter (m²)',
 fFirst: 'First name', fLast: 'Last name', fPhoneC: 'Phone (used for reminders)', fEmailO: 'Email (optional)', fAddrNote: 'Address or note (optional)',
 fCompany: 'Company or person', fPhone: 'Phone', fCity: 'City (optional)', fAddr: 'Address (optional)', fBills: 'They bill you in',
 fOnSale: 'On sale in the shop', fOnSaleH: 'Turn off to stop selling it without deleting it.', stockNote: 'Stock is changed with Adjust stock, so every change is recorded.',
 mAdd: 'Add', mRemove: 'Remove', mCount: 'Count', fQty: 'Quantity', fCounted: 'Counted quantity', fReason: 'Reason (optional)', nowIn: 'Now in stock: {0}', after: 'After this change: {0}',
 eMin2: 'At least 2 characters.', eBarcode: 'Enter a barcode.', eChoose: 'Choose one.', eAmount: 'Enter an amount above 0.', eQty: 'Enter 0 or more.', eQtyPos: 'Enter a quantity above 0.',
 eEmail: 'That is not an email.', eCurrency: 'Choose a currency.', eNothing: 'Nothing was changed.', margin: 'Margin {0} ({1}%)',
 send: 'Send to shop', sending: 'Sending', cancel: 'Cancel', sent: 'Sent to the shop. You can follow it under Changes.',
 needKey: 'To send changes from this browser, enter the recovery code once more.', reenter: 'Enter the code',
 stWait: 'Waiting for shop', stDone: 'Done', stFix: 'Needs a fix', stGone: 'Withdrawn', withdraw: 'Withdraw', withdrawnT: 'Withdrawn. The shop PC will not get it.',
 kCustomer: 'New customer', kSupplier: 'New supplier', kProduct: 'New product', kEdit: 'Product edit', kStock: 'Stock change', kOther: 'Change',
 hiddenC: 'Encrypted change', hiddenD: 'Sealed with a key this browser does not hold.', noChanges: 'Nothing sent yet. Add a product, customer or supplier with the buttons above.',
 sName: 'Name: {0}', sPrice: 'Price {0}', sCost: 'Cost {0}', sMin: 'Minimum {0}', sOn: 'On sale', sOff: 'Stopped', sAdd: 'Add {0}', sRemove: 'Remove {0}', sSet: 'Stock count: {0}',
 cmdErr: 'Could not load your changes.', product: 'Product', pMin: 'Minimum', pPrice: 'Price', pCost: 'Cost', pQty: 'In stock',
 branches: 'All branches', allSub: 'Every branch side by side, added up in this browser with each branch\'s own key.',
 pToday: 'Today', pYesterday: 'Yesterday', pWeek: 'Last 7 days', pMonth: 'This month', pQuarter: 'This quarter', pCustom: 'Pick dates', pFrom: 'From', pTo: 'To', period: 'Period',
 tOverview: 'Overview', tRcpts: 'Receipts', mFindRc: 'Receipt number, customer or branch', tSold: 'Products sold', tStock: 'Stock and prices', tExpiry: 'Expiry', tCash: 'Cash', tVat: 'VAT',
 cDrawersNow: 'In the drawers now', cDrawer: 'Open drawers', cExpectedNow: 'Expected now', cClosed: 'Closed', cOpenSince: '{0}, since {1}', cTooOld: '{0}, open since {1}: too long ago to work out here',
 cNoneOpen: 'No drawer is open.', cShifts: 'Closed shifts in this period', cShiftsN: 'Shifts', cExpected: 'Expected', cCounted: 'Counted', cDiff: 'Short or over', cShiftsOff: '{0} with a difference',
 cNoShifts: 'No shift was closed in this period.', cNote: 'Expected cash is worked out the way each branch\'s POS does it: opening cash, plus cash sales, less cash taken out. Each currency is counted on its own.',
 vSales: 'VAT on sales', vPurch: 'VAT on purchases', vExp: 'VAT on expenses', vNet: 'Net', vPay: 'to pay', vCredit: 'credit', vFiled: 'Filed up to', vNotFiled: 'Not filed yet',
 vNotReg: 'Not registered for VAT', vMissing: '{0} with VAT but no pounds figure, left out', vNote: 'In Lebanese pounds, each sale, purchase and expense at its own day\'s rate, as on each branch\'s VAT return (boxes 100, 200 and 210). Returns are taken off the sales. The credit carried in from the last return (box 310) is not taken off here.', vLbp: 'LBP',
  vForm: 'Amounts before VAT', vB100: 'Taxable sales (100)', vB130: 'Zero-rated sales (130)', vB140: 'Exempt sales (140)', vB200: 'Purchases (200)', vB210: 'Expenses (210)',
  vToday: '{0} saved no rate of their day: today\'s rate used', vNoLbp: '{0} left out: the branch has no LBP currency',
  vFormNote: 'Column 1 of each branch\'s declaration (form Q1-2), in whole Lebanese pounds, each document at its own day\'s rate: sales less returns before VAT, split by how each line is taxed, and every purchase received and expense recorded in the period, with VAT or without.',
 mSales: 'Sales', mExpenses: 'Expenses', mOwed: 'Customers owe', mRcpts: 'Receipts', mAvg: 'Average basket', mBranch: 'Branch', mContact: 'Last contact', mTotal: 'All branches',
 mLoading: 'Reading {0}...', mLocked: '{0} is not counted: it is not open in this browser yet.', mOpen: 'Open it', mFailed: '{0} is not counted: its data could not be read.',
 mQuiet: '{0} last sent its data {1} ago, so its numbers may be behind.', mOther: 'incl. {0}', mNoSales: 'No sales in this period.',
 mByDay: 'Sales by day', mByHour: 'Sales by hour', mByWeek: 'Sales by week', mBestDay: 'Best day: {0}, {1}', mBestHour: 'Busiest hour: {0}, {1}', mBestWeek: 'Best week: {0}, {1}',
 mAsTable: 'Show as a table', mDay: 'Day', mHour: 'Hour', mOtherBr: 'Other branches',
 mNoBarcode: 'Not matched (no barcode)', mNoBarcodeP: 'These have no barcode, so they cannot be matched with the other branches. They are listed by branch.',
 mPriceDiff: 'Prices differ', mLowOut: 'Low or out', mNotThere: 'Not sold at this branch', mQtyTotal: 'Total in stock', mQtySold: 'Sold', mAmount: 'Amount',
 mExpires: 'Expires', mExpired: 'Expired', mInDays: 'In {0} days', mTodayExp: 'Today', mNoExpiry: 'Nothing expires in the next 30 days.', mExpiryP: 'Batches that expire in the next 30 days, or have expired and are still in stock.',
 mNote: 'Each branch\'s money is added up in its main currency at its own exchange rates. Products are matched on their barcode only.', mBranchCode: 'Recovery code needed'
},
ar: {
 today: 'اليوم', sales: 'المبيعات', stock: 'المخزون', products: 'المنتجات', productsSub: 'الأسعار كما في آخر نسخة. اضغط على صنف لتعديله.', shop: 'كمبيوتر المحل', signout: 'تسجيل الخروج', lock: 'قفل البيانات', dark: 'الوضع الداكن', online: 'أونلاين',
 greetM: 'صباح الخير', greetA: 'نهارك سعيد', greetE: 'مساء الخير',
 copyAt: 'آخر تحديث للنسخة {0}', never: 'لم يرسل كمبيوتر المحل أي شيء بعد.', refresh: 'تحديث', updating: 'جارٍ تحديث بيانات محلك...',
 salesToday: 'مبيعات اليوم', vsLast: '{0} مقارنة بـ{1} الماضي في الساعات نفسها', legToday: 'اليوم', legLast: '{0} الماضي', soFar: 'حتى الآن',
 payments: 'المدفوعات', receipts: 'الإيصالات', avgBasket: 'متوسط السلة', noSalesYet: 'لا مبيعات اليوم بعد.',
 needs: 'يحتاج انتباهك', recent: 'آخر الإيصالات', seeAll: 'كل المبيعات', allGood: 'لا شيء يحتاج انتباهك الآن.',
 nLow: '{0} أصناف تحتاج إعادة طلب', nLowD: '{0} تحت الحد الأدنى و{1} نفدت.', seeStock: 'المخزون',
 nDebt: 'الزبائن مدينون بـ {0}', nDebtD: '{0} زبائن عليهم رصيد غير مدفوع.', nDebtD1: 'زبون واحد عليه رصيد غير مدفوع.', findSale: 'ابحث عن إيصال',
 shopQuiet: 'كمبيوتر المحل صامت منذ {0}', shopQuietD: 'المبيعات منذ ذلك الوقت تظهر هنا عند عودة الاتصال. كمبيوتر المحل يتابع البيع.', seeShop: 'كمبيوتر المحل',
 salesSub: 'كل إيصال نسخه كمبيوتر المحل إلى السحابة، الأحدث أولاً.', yesterday: 'أمس', byDay: 'المبيعات حسب اليوم', daysShown: 'آخر {0} أيام', daysShown1: 'ذلك اليوم', allPay: 'كل طرق الدفع', pickOne: 'اختر إيصالاً لترى ما بيع فيه.', walkIn: 'زبون عابر', nRcpt: '{0} إيصال', nRcpt1: 'إيصال واحد',
 backTo: 'الإيصالات معروضة حتى {0}.', older: 'حمّل إيصالات أقدم', loadingOlder: 'جارٍ تحميل إيصالات أقدم...', allHere: 'هذه كل الإيصالات المحفوظة في السحابة.',
 lookedTo: 'تم البحث في الإيصالات حتى {0}.', lookMore: 'ابحث في الأقدم', noReceipts: 'لا إيصالات بعد. تظهر هنا عندما يبيع المحل.', findHint: 'رقم الإيصال أو الزبون',
 shownOf: 'يظهر {0} من {1}.', showMore: 'اعرض المزيد',
 all: 'الكل', cTime: 'الوقت', cId: 'الإيصال', cCust: 'الزبون', cItems: 'الأصناف', cPay: 'الدفع', cTot: 'المجموع',
 noMatch: 'لا نتائج.', rcpt: 'إيصال {0}', rMeta: '{0}، {1}', rTotal: 'المجموع', discount: 'الخصم', voided: 'ملغى', close: 'إغلاق', loadingItems: 'جارٍ تحميل الأصناف...', noItems: 'لم تُنسخ أصناف هذا الإيصال.',
 stockSub: 'الكميات حتى آخر نسخة. تتغير عندما يبيع المحل.', find: 'ابحث عن صنف', low: 'منخفض', out: 'نفد', cName: 'الصنف', cQty: 'المتوفر', cMin: 'الحد الأدنى', cPrice: 'السعر',
 inStock: 'متوفر', lowS: 'منخفض', outS: 'نفد', min: 'أدنى',
 shopSub: 'هل يتحدث كمبيوتر المحل مع السحابة. يتابع البيع إذا انقطع اتصاله.', lastContact: 'آخر اتصال', lastCopy: 'آخر نسخة من بياناتك', plan: 'خطة أونلاين', renews: 'تنتهي في {0}',
 sActive: 'فعّالة', sGrace: 'انتهت مؤخراً وما زالت تُحدَّث', sExpired: 'منتهية', sSuspended: 'موقوفة من المزوّد', sNone: 'لم تبدأ',
 planNote: 'إذا انتهت الخطة يتابع المحل البيع. يتوقف هذا الموقع عن التحديث بعد 7 أيام.', menuH: 'القائمة على الإنترنت', menuP: 'صفحة عامة فيها منتجاتك وصورها وأسعارها. شاركها برابط أو اطبع رمز QR للطاولات.', menuOpen: 'افتح محرر القائمة', contactOk: 'متصل', contactLate: 'صامت', contactOff: 'غير متصل',
 signTitle: 'تسجيل الدخول', signSub: 'شاهد محلك من هاتفك.', email: 'البريد الإلكتروني أو الهاتف أو اسم المستخدم', pass: 'كلمة المرور', show: 'إظهار', hide: 'إخفاء', signBtn: 'تسجيل الدخول', signing: 'جارٍ تسجيل الدخول',
 errEmail: 'أدخل بريدك الإلكتروني أو رقم هاتفك أو اسم المستخدم.', errPass: 'أدخل كلمة المرور.', noOnline: 'ليس لديك حساب بعد؟ اطلب من المزوّد إنشاء واحد لك.',
 lpH: 'شاهد محلك دون أن تقف فيه.', lpP: 'المبيعات والمخزون وحالة كمبيوتر المحل، منسوخة منه كل بضع دقائق.',
 lp1: 'ما بعته اليوم ومقارنته بالأسبوع الماضي', lp2: 'ما يوشك على النفاد', lp3: 'هل كمبيوتر المحل متصل',
 trust: 'بيانات محلك مقفلة بمفتاح لا يملكه غيرك. لا نستطيع قراءتها ولا هذا الخادم.',
 startTitle: 'ماذا تريد أن تفتح؟', startSub: 'دخلت إلى {0}.', startShop: 'محلك', startShopP: 'المبيعات والمخزون والديون من كمبيوتر المحل. يطلب رمز الاسترداد مرة واحدة في هذا المتصفح.',
 startMenu: 'القائمة على الإنترنت', startMenuP: 'قائمتك العامة: الأصناف والصور والأسعار ورمز QR للطاولات.', startBack: 'رجوع',
 branch: 'الفرع', branchNeedsCode: 'يحتاج رمز الاسترداد', unlockBranch: 'افتح بيانات {0}',
 branchSub: 'اكتب رمز الاسترداد لهذا الفرع، المطبوع من كمبيوتر المحل فيه (الإعدادات ثم أونلاين). بعد هذه المرة تفتحه كلمة مرورك أيضاً.',
 branchPw: 'كلمة مرورك', branchPwHelp: 'لكي يُفتح هذا الفرع بكلمة مرورك من الآن. تُفحص هنا ولا تُرسل إلينا.',
 myPwH: 'كلمة مرورك', myPwP: 'تفتح كل الفروع. تغييرها هنا يقفل كل فرع من جديد بالكلمة الجديدة، ويُخرج هواتفك ومتصفحاتك الأخرى.',
 curPw: 'كلمة المرور الحالية', newPw: 'كلمة المرور الجديدة', newPw2: 'كلمة المرور الجديدة مرة أخرى', pwSave: 'تغيير كلمة المرور', pwChanged: 'تم تغيير كلمة المرور. كل الفروع تُفتح بالكلمة الجديدة.',
 errPwMatch: 'كلمتا المرور الجديدتان غير متطابقتين.', errPwShort: '8 أحرف على الأقل.',
 unlockTitle: 'افتح بيانات محلك', unlockSub: 'اكتب رمز الاسترداد المطبوع من كمبيوتر المحل (الإعدادات ثم أونلاين). يبقى في هذا المتصفح ولا يُرسل إلينا.',
 code: 'رمز الاسترداد', unlockBtn: 'فتح', unlocking: 'جارٍ فحص الرمز', errInvalid: 'هذا ليس رمز استرداد. تحقق من الأخطاء؛ يتكون من 56 حرفاً ورقماً.',
 errWrong: 'هذا الرمز لا يفتح بيانات هذا المحل. ربما يخص محلاً آخر أو مفتاحاً قديماً.',
 unlockPwSub: 'اكتب كلمة المرور لتفتح بيانات المحل في هذا المتصفح مجدداً. تُفحص هنا ولا تُرسل إلينا.',
 useCode: 'استخدم رمز الاسترداد بدلاً من ذلك', usePw: 'استخدم كلمة المرور بدلاً من ذلك', errPwWrong: 'كلمة المرور غير صحيحة.', checkingPw: 'جارٍ الفحص',
 errNeedsCode: 'هذا الحساب يحتاج الآن رمز الاسترداد. أو عيّن كلمة مروره مجدداً على كمبيوتر المحل: الإعدادات، أونلاين، حسابات الهاتف.',
 startShopPw: 'المبيعات والمخزون والديون من كمبيوتر المحل. يطلب كلمة المرور.',
 hint: 'الشكل: ABCD-EFGH-IJKL-... (الشرطات والأحرف الكبيرة اختيارية)',
 errNoShop: 'لا يوجد كمبيوتر محل متصل بهذا الحساب بعد.', errPlan: 'خطة أونلاين غير فعّالة. تواصل مع المزوّد.', errNet: 'تعذر الوصول إلى السحابة. تحقق من الإنترنت وحاول مجدداً.',
 errRate: 'محاولات كثيرة. حاول بعد بضع دقائق.', errGeneric: 'حدث خطأ. حاول مجدداً.', errCreds: 'اسم الدخول أو كلمة المرور غير صحيحة.', errMayNot: 'حسابك غير مسموح له برؤية هذا.',
 cash: 'نقداً', ago: 'قبل {0}', min1: '{0} د', hr1: '{0} س', day1: '{0} ي', justNow: 'الآن', ready: 'البيانات مفتوحة في هذا المتصفح', retry: 'حاول مجدداً',
 changes: 'التغييرات', chSub: 'ما طلبته من كمبيوتر المحل. يطبّق كل تغيير عندما يكون متصلاً.',
 newProduct: 'منتج جديد', newCustomer: 'زبون جديد', newSupplier: 'مورّد جديد', editProduct: 'تعديل المنتج', adjust: 'تعديل المخزون',
 fName: 'الاسم', fBarcode: 'الباركود', fBarcodeH: 'اكتبه أو انقله من العبوة.', fCategory: 'الفئة', fSupplier: 'المورّد', fPrice: 'سعر البيع', fCost: 'التكلفة',
 fStock: 'المخزون الآن', fMin: 'نبّهني عند أقل من', fUnit: 'وحدة البيع (اختياري)', notSet: 'غير محددة', choose: 'اختر...',
 uPiece: 'قطعة', uKg: 'كيلوغرام', uLiter: 'لتر', uM2: 'متر مربع (م²)',
 fFirst: 'الاسم الأول', fLast: 'اسم العائلة', fPhoneC: 'الهاتف (يُستخدم للتذكير)', fEmailO: 'البريد الإلكتروني (اختياري)', fAddrNote: 'العنوان أو ملاحظة (اختياري)',
 fCompany: 'الشركة أو الشخص', fPhone: 'الهاتف', fCity: 'المدينة (اختياري)', fAddr: 'العنوان (اختياري)', fBills: 'يفوترونك بعملة',
 fOnSale: 'معروض للبيع في المحل', fOnSaleH: 'أطفئه لإيقاف بيعه دون حذفه.', stockNote: 'يُعدَّل المخزون من "تعديل المخزون" ليُسجَّل كل تغيير.',
 mAdd: 'إضافة', mRemove: 'سحب', mCount: 'جرد', fQty: 'الكمية', fCounted: 'الكمية المعدودة', fReason: 'السبب (اختياري)', nowIn: 'المخزون الحالي: {0}', after: 'بعد هذا التغيير: {0}',
 eMin2: 'حرفان على الأقل.', eBarcode: 'أدخل الباركود.', eChoose: 'اختر واحدًا.', eAmount: 'أدخل مبلغًا أكبر من 0.', eQty: 'أدخل 0 أو أكثر.', eQtyPos: 'أدخل كمية أكبر من 0.',
 eEmail: 'هذا ليس بريدًا إلكترونيًا.', eCurrency: 'اختر العملة.', eNothing: 'لم يتغير شيء.', margin: 'الهامش {0} ({1}%)',
 send: 'أرسل إلى المحل', sending: 'جارٍ الإرسال', cancel: 'إلغاء', sent: 'أُرسل إلى المحل. يمكنك متابعته من التغييرات.',
 needKey: 'لإرسال تغييرات من هذا المتصفح، أدخل رمز الاسترداد مرة أخرى.', reenter: 'أدخل الرمز',
 stWait: 'بانتظار المحل', stDone: 'تم', stFix: 'يحتاج تعديلًا', stGone: 'تم السحب', withdraw: 'سحب', withdrawnT: 'تم السحب. لن يصل إلى كمبيوتر المحل.',
 kCustomer: 'زبون جديد', kSupplier: 'مورّد جديد', kProduct: 'منتج جديد', kEdit: 'تعديل منتج', kStock: 'تعديل مخزون', kOther: 'تغيير',
 hiddenC: 'تغيير مشفّر', hiddenD: 'مقفل بمفتاح لا يملكه هذا المتصفح.', noChanges: 'لم يُرسل شيء بعد. أضف منتجًا أو زبونًا أو مورّدًا بالأزرار أعلاه.',
 sName: 'الاسم: {0}', sPrice: 'السعر {0}', sCost: 'التكلفة {0}', sMin: 'الحد الأدنى {0}', sOn: 'معروض للبيع', sOff: 'متوقف', sAdd: 'إضافة {0}', sRemove: 'سحب {0}', sSet: 'جرد المخزون: {0}',
 cmdErr: 'تعذّر تحميل التغييرات.', product: 'منتج', pMin: 'الحد الأدنى', pPrice: 'السعر', pCost: 'التكلفة', pQty: 'المتوفر',
 branches: 'كل الفروع', allSub: 'كل الفروع جنباً إلى جنب، تُجمع في هذا المتصفح بمفتاح كل فرع.',
 pToday: 'اليوم', pYesterday: 'أمس', pWeek: 'آخر 7 أيام', pMonth: 'هذا الشهر', pQuarter: 'هذا الربع', pCustom: 'اختر التاريخ', pFrom: 'من', pTo: 'إلى', period: 'الفترة',
 tOverview: 'نظرة عامة', tRcpts: 'الإيصالات', mFindRc: 'رقم الإيصال أو الزبون أو الفرع', tSold: 'المنتجات المباعة', tStock: 'المخزون والأسعار', tExpiry: 'الصلاحية', tCash: 'النقد', tVat: 'الضريبة',
 cDrawersNow: 'في الأدراج الآن', cDrawer: 'الأدراج المفتوحة', cExpectedNow: 'المتوقع الآن', cClosed: 'مغلق', cOpenSince: '{0}، منذ {1}', cTooOld: '{0}، مفتوح منذ {1}: قديم جدًا لحسابه هنا',
 cNoneOpen: 'لا يوجد درج مفتوح.', cShifts: 'الورديات المغلقة في هذه الفترة', cShiftsN: 'الورديات', cExpected: 'المتوقع', cCounted: 'المعدود', cDiff: 'نقص أو زيادة', cShiftsOff: '{0} فيها فرق',
 cNoShifts: 'لم تُغلق أي وردية في هذه الفترة.', cNote: 'يُحسب النقد المتوقع كما يحسبه نظام نقاط البيع في كل فرع: نقد الافتتاح، زائد المبيعات النقدية، ناقص النقد المسحوب. تُعد كل عملة وحدها.',
 vSales: 'الضريبة على المبيعات', vPurch: 'الضريبة على المشتريات', vExp: 'الضريبة على المصاريف', vNet: 'الصافي', vPay: 'للدفع', vCredit: 'رصيد', vFiled: 'مقدَّم حتى', vNotFiled: 'لم يُقدَّم بعد',
 vNotReg: 'غير مسجل في الضريبة', vMissing: '{0} عليها ضريبة بلا مبلغ بالليرة، غير محسوبة', vNote: 'بالليرة اللبنانية، كل بيع وشراء ومصروف بسعر يومه، كما في التصريح الضريبي لكل فرع (الخانات 100 و200 و210). تُطرح المرتجعات من المبيعات. لا يُطرح هنا الرصيد المدوّر من التصريح السابق (الخانة 310).', vLbp: 'ل.ل',
  vForm: 'المبالغ قبل الضريبة', vB100: 'المبيعات الخاضعة (100)', vB130: 'المعفاة مع حق الحسم (130)', vB140: 'المعفاة دون حق الحسم (140)', vB200: 'المشتريات (200)', vB210: 'المصاريف (210)',
  vToday: '{0} بلا سعر يومها: حُسبت بسعر اليوم', vNoLbp: '{0} غير محسوبة: لا عملة ليرة في الفرع',
  vFormNote: 'العمود 1 من التصريح الدوري لكل فرع (ق1-2)، بالليرة اللبنانية من دون كسور، كل مستند بسعر يومه: المبيعات ناقص المرتجعات قبل الضريبة، موزعة حسب ضريبة كل سطر، وكل شراء مستلم ومصروف مسجل في الفترة، عليه ضريبة أو لا.',
 mSales: 'المبيعات', mExpenses: 'المصاريف', mOwed: 'ديون الزبائن', mRcpts: 'الإيصالات', mAvg: 'متوسط السلة', mBranch: 'الفرع', mContact: 'آخر اتصال', mTotal: 'كل الفروع',
 mLoading: 'جارٍ قراءة {0}...', mLocked: '{0} غير محسوب: لم يُفتح في هذا المتصفح بعد.', mOpen: 'افتحه', mFailed: '{0} غير محسوب: تعذّرت قراءة بياناته.',
 mQuiet: 'أرسل {0} بياناته آخر مرة قبل {1}، لذا قد تكون أرقامه متأخرة.', mOther: 'منها {0}', mNoSales: 'لا مبيعات في هذه الفترة.',
 mByDay: 'المبيعات حسب اليوم', mByHour: 'المبيعات حسب الساعة', mByWeek: 'المبيعات حسب الأسبوع', mBestDay: 'أفضل يوم: {0}، {1}', mBestHour: 'أكثر ساعة بيعاً: {0}، {1}', mBestWeek: 'أفضل أسبوع: {0}، {1}',
 mAsTable: 'عرض كجدول', mDay: 'اليوم', mHour: 'الساعة', mOtherBr: 'فروع أخرى',
 mNoBarcode: 'غير مطابقة (بلا باركود)', mNoBarcodeP: 'هذه الأصناف بلا باركود، فلا يمكن مطابقتها مع الفروع الأخرى. معروضة حسب الفرع.',
 mPriceDiff: 'الأسعار مختلفة', mLowOut: 'منخفض أو نفد', mNotThere: 'غير موجود في هذا الفرع', mQtyTotal: 'المجموع في المخزون', mQtySold: 'المباع', mAmount: 'المبلغ',
 mExpires: 'تنتهي', mExpired: 'منتهية', mInDays: 'بعد {0} يوم', mTodayExp: 'اليوم', mNoExpiry: 'لا شيء تنتهي صلاحيته في الأيام الـ30 القادمة.', mExpiryP: 'دفعات تنتهي صلاحيتها في الأيام الـ30 القادمة، أو انتهت وما زالت في المخزون.',
 mNote: 'تُجمع أموال كل فرع بعملته الأساسية وبأسعار الصرف الخاصة به. تُطابق المنتجات بالباركود فقط.', mBranchCode: 'يحتاج رمز الاسترداد'
}};
var lang = 'en';
try { lang = localStorage.getItem('coduo-lang') || ((navigator.language || '').slice(0, 2) === 'ar' ? 'ar' : 'en'); } catch (e) {}
function t(k) { var s = D[lang][k] != null ? D[lang][k] : D.en[k]; for (var i = 1; i < arguments.length; i++) s = s.replace('{' + (i - 1) + '}', arguments[i]); return s; }
function loc() { return lang === 'ar' ? 'ar-u-nu-latn' : 'en-GB'; }

/* ---------- small helpers ---------- */
function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
function ic(id, c) { return '<svg class="ic ' + (c || '') + '" aria-hidden="true"><use href="#i-' + id + '"/></svg>'; }
function chip(k, i, txt) { return '<span class="chip ' + k + '">' + ic(i) + esc(txt) + '</span>'; }
function toNum(v) { if (typeof v === 'number') return v; var n = parseFloat(v == null ? '' : v); return isNaN(n) ? 0 : n; }
function flag(v) { return v === true || v === 1 || v === '1' || (typeof v === 'string' && v.toLowerCase() === 'true'); }
function text(v) { return v == null ? '' : String(v); }
function toInt(v) { if (v == null) return null; var n = parseInt(v, 10); return isNaN(n) ? null : n; }
/* The till stores UTC dates as text ("2026-11-07 17:23:57.1234567"). */
var dates = new Map();
function utcDate(v) {
  if (v == null) return null;
  var d = dates.get(v); if (d !== undefined) return d;
  if (dates.size > 100000) dates.clear();
  d = readDate(v); dates.set(v, d); return d;
}
function readDate(v) {
  var s = String(v).trim().replace(' ', 'T'); if (!s) return null;
  var tail = s.length > 10 ? s.slice(10) : '';
  var hasZone = /Z$/.test(s) || /[+-]\d\d:?\d\d$/.test(tail);
  s = s.replace(/(\.\d{3})\d+/, '$1');
  var d = new Date(hasZone ? s : s + 'Z'); return isNaN(d) ? null : d;
}
function sameDay(a, b) { return a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate(); }
function startOfDay(d) { return new Date(d.getFullYear(), d.getMonth(), d.getDate()); }
/* Building a formatter costs far more than using it, and a list asks for the same one on every row: keep them. */
var made = {};
function dated(d, o) { var k = lang + JSON.stringify(o); return isNaN(d) ? String(d) : (made[k] || (made[k] = new Intl.DateTimeFormat(loc(), o))).format(d); }
function numbered(n, min, max) { var k = min + '-' + max; return (made[k] || (made[k] = new Intl.NumberFormat('en-US', { minimumFractionDigits: min, maximumFractionDigits: max }))).format(n); }
var byText = new Intl.Collator().compare;
function timeStr(d) { return dated(d, { hour: 'numeric', minute: '2-digit' }); }
function dateStr(d) { return dated(d, { weekday: 'long', day: 'numeric', month: 'long' }); }
function dayName(d) { return dated(d, { weekday: 'long' }); }
function agoStr(then, now) {
  var m = Math.max(0, Math.round(((now || new Date()) - then) / 60000));
  if (m < 1) return t('justNow');
  var span = m < 60 ? t('min1', m) : m < 1440 ? t('hr1', Math.round(m / 60)) : t('day1', Math.round(m / 1440));
  return t('ago', span);
}
function spanStr(then) { var m = Math.max(1, Math.round((new Date() - then) / 60000)); return m < 60 ? t('min1', m) : m < 1440 ? t('hr1', Math.round(m / 60)) : t('day1', Math.round(m / 1440)); }
function toast(msg) { var el = $('#toast'); el.firstChild.textContent = msg; el.classList.add('on'); clearTimeout(toast.h); toast.h = setTimeout(function () { el.classList.remove('on'); }, 3800); }
function isDark() { var r = document.documentElement; return r.dataset.theme ? r.dataset.theme === 'dark' : matchMedia('(prefers-color-scheme:dark)').matches; }

/* ---------- session and key storage ---------- */
function load(k) { try { return JSON.parse(localStorage.getItem(k)); } catch (e) { return null; } }
function save(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch (e) {} }
function drop(k) { try { localStorage.removeItem(k); } catch (e) {} }
var session = load('coduo-owner');
if (session && session.expiresAtUtc && new Date(session.expiresAtUtc) < new Date()) { session = null; drop('coduo-owner'); }

function keyDb() {
  return new Promise(function (res, rej) {
    var r = indexedDB.open('coduo-owner', 1);
    r.onupgradeneeded = function () { r.result.createObjectStore('keys'); };
    r.onsuccess = function () { res(r.result); };
    r.onerror = function () { rej(r.error); };
  });
}
/* One key per branch for an admin ('shop:<branch id>'); a branch login has one shop, kept as 'shop'. */
function keyName(id) { var b = id || (session && session.isAdmin && session.branch); return b ? 'shop:' + b : 'shop'; }
function keyPut(k, id) { var name = keyName(id); return keyDb().then(function (db) { return new Promise(function (res, rej) { var tx = db.transaction('keys', 'readwrite'); tx.objectStore('keys').put(k, name); tx.oncomplete = res; tx.onerror = function () { rej(tx.error); }; }); }); }
function keyGet(id) { var name = keyName(id); return keyDb().then(function (db) { return new Promise(function (res) { var q = db.transaction('keys').objectStore('keys').get(name); q.onsuccess = function () { res(q.result || null); }; q.onerror = function () { res(null); }; }); }).catch(function () { return null; }); }
function keyDrop(name) { return keyDb().then(function (db) { return new Promise(function (res) { var tx = db.transaction('keys', 'readwrite'); tx.objectStore('keys').delete(name); tx.oncomplete = res; tx.onerror = res; }); }).catch(function () {}); }
function keyDel() { return keyDb().then(function (db) { return new Promise(function (res) { var tx = db.transaction('keys', 'readwrite'); tx.objectStore('keys').clear(); tx.oncomplete = res; tx.onerror = res; }); }).catch(function () {}); }

/* ---------- crypto: recovery code and rows ---------- */
var ALPHA = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
function parseCode(code) {
  var clean = String(code || '').toUpperCase().replace(/[\s-]/g, '').replace(/0/g, 'O').replace(/1/g, 'I').replace(/8/g, 'B');
  if (clean.length !== 56) return Promise.resolve(null);
  var out = [], buf = 0, bits = 0;
  for (var i = 0; i < clean.length; i++) {
    var v = ALPHA.indexOf(clean[i]); if (v < 0) return Promise.resolve(null);
    buf = (buf << 5) | v; bits += 5;
    if (bits >= 8) { out.push((buf >> (bits - 8)) & 255); bits -= 8; }
    buf &= (1 << bits) - 1;
  }
  if (out.length !== 35) return Promise.resolve(null);
  var keyBytes = new Uint8Array(out.slice(0, 32));
  return crypto.subtle.digest('SHA-256', keyBytes).then(function (h) {
    var sum = new Uint8Array(h).slice(0, 3), diff = 0;
    for (var j = 0; j < 3; j++) diff |= out[32 + j] ^ sum[j];
    return diff === 0 ? keyBytes : null;
  });
}
/* Encrypt is allowed too, for sealing changes. A key stored by an older version of this page can only decrypt (canSeal()). */
function importKey(bytes) { return crypto.subtle.importKey('raw', bytes, { name: 'AES-GCM' }, false, ['encrypt', 'decrypt']); }
function canSeal() { return !!(cryptoKey && cryptoKey.usages && cryptoKey.usages.indexOf('encrypt') > -1); }
function b64(s) { var bin = atob(s), a = new Uint8Array(bin.length); for (var i = 0; i < bin.length; i++) a[i] = bin.charCodeAt(i); return a; }
function b64e(bytes) { var s = ''; for (var i = 0; i < bytes.length; i += 0x8000) s += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000)); return btoa(s); }
/* "e1." + base64(nonce 12 | ciphertext | tag 16), with aad "<purpose or table>\n<context or id>": the phone app's ShopKey format. */
function openSealed(k, aad, payload) {
  if (typeof payload !== 'string' || payload.indexOf('e1.') !== 0) return Promise.reject(new Error('format'));
  var packed;
  try { packed = b64(payload.slice(3)); } catch (e) { return Promise.reject(new Error('format')); }
  if (packed.length < 28) return Promise.reject(new Error('format'));
  return crypto.subtle.decrypt({ name: 'AES-GCM', iv: packed.slice(0, 12), additionalData: new TextEncoder().encode(aad), tagLength: 128 }, k, packed.slice(12))
    .then(function (plain) { return JSON.parse(new TextDecoder().decode(plain)); }, function () { throw new Error('wrongkey'); });
}
function decryptRow(k, table, id, payload) { return openSealed(k, table + '\n' + id, payload); }
function seal(k, aad, obj) {
  var iv = crypto.getRandomValues(new Uint8Array(12));
  return crypto.subtle.encrypt({ name: 'AES-GCM', iv: iv, additionalData: new TextEncoder().encode(aad), tagLength: 128 }, k, new TextEncoder().encode(JSON.stringify(obj)))
    .then(function (ct) { var out = new Uint8Array(12 + ct.byteLength); out.set(iv, 0); out.set(new Uint8Array(ct), 12); return 'e1.' + b64e(out); });
}

/* ---------- password sign-in: the password opens the shop key (logins made on the shop PC; Sync/LoginKey.cs) ---------- */
var ENC = new TextEncoder();
/* Like api(), but a refusal never signs anyone out: a wrong password while unlocking again must not end the session. */
function post(path, body) {
  return fetch(API + path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) }).then(function (r) {
    return r.json().catch(function () { return {}; }).then(function (j) { if (r.ok) return j; throw new ApiError(r.status, j.code || '', j.message || ''); });
  }, function () { throw new ApiError(0, 'network', t('errNet')); });
}
/* PBKDF2-SHA256, then HMAC with two labels: the proof the cloud checks, and the key that opens the locked shop key. */
function stretch(password, saltB64, iterations) {
  return crypto.subtle.importKey('raw', ENC.encode(password), 'PBKDF2', false, ['deriveBits'])
    .then(function (pk) { return crypto.subtle.deriveBits({ name: 'PBKDF2', hash: 'SHA-256', salt: b64(saltB64), iterations: iterations }, pk, 256); })
    .then(function (master) { return crypto.subtle.importKey('raw', master, { name: 'HMAC', hash: 'SHA-256' }, false, ['sign']); })
    .then(function (mk) { return Promise.all([crypto.subtle.sign('HMAC', mk, ENC.encode('coduo-login-proof')), crypto.subtle.sign('HMAC', mk, ENC.encode('coduo-login-wrap'))]); })
    .then(function (two) { return { proof: b64e(new Uint8Array(two[0])), wrap: new Uint8Array(two[1]) }; });
}
/* Locks a raw shop key with a password's wrapping key (same "e1." form as the shop PC's LoginKey). */
function sealKey(wrapBytes, keyBytes) {
  var iv = crypto.getRandomValues(new Uint8Array(12));
  return crypto.subtle.importKey('raw', wrapBytes, { name: 'AES-GCM' }, false, ['encrypt'])
    .then(function (wk) { return crypto.subtle.encrypt({ name: 'AES-GCM', iv: iv, additionalData: ENC.encode('login-key\nshop'), tagLength: 128 }, wk, keyBytes); })
    .then(function (ct) { var out = new Uint8Array(12 + ct.byteLength); out.set(iv, 0); out.set(new Uint8Array(ct), 12); return 'e1.' + b64e(out); });
}
/* Opens a locked key to its raw bytes (only to lock it again under a new password); throws for the wrong password. */
function unwrapRaw(wrapBytes, wrapped) {
  var packed = b64(wrapped.slice(3));
  return crypto.subtle.importKey('raw', wrapBytes, { name: 'AES-GCM' }, false, ['decrypt'])
    .then(function (wk) { return crypto.subtle.decrypt({ name: 'AES-GCM', iv: packed.slice(0, 12), additionalData: ENC.encode('login-key\nshop'), tagLength: 128 }, wk, packed.slice(12)); })
    .then(function (raw) { return new Uint8Array(raw); });
}
function unwrapKey(wrapBytes, wrapped) {
  var packed = b64(wrapped.slice(3));
  return crypto.subtle.importKey('raw', wrapBytes, { name: 'AES-GCM' }, false, ['decrypt'])
    .then(function (wk) { return crypto.subtle.decrypt({ name: 'AES-GCM', iv: packed.slice(0, 12), additionalData: ENC.encode('login-key\nshop'), tagLength: 128 }, wk, packed.slice(12)); })
    .then(function (rawKey) { return importKey(new Uint8Array(rawKey)); });
}
/* Signs in; resolves { session, key }. key is the opened shop key, or null for a login that needs the recovery code. The locked key
   is not kept in the saved session. */
function signInRequest(email, password) {
  /* A cloud older than prelogin answers 404/405, or redirects it to its admin login (the browser follows: an HTML page, no kdf).
     All of those mean "sign in the old way"; only too many tries or a server error stops here. */
  return post('/auth/prelogin', { email: email }).catch(function (e) { if (e.status === 429 || e.status >= 500 || e.status === 0) throw e; return { kdf: 'none' }; })
    .then(function (pre) {
      if (!pre || typeof pre.kdf !== 'string') pre = { kdf: 'none' };
      var done = function (j, k, d) {
        delete j.wrappedKey; j.signIn = email;
        var list = j.branches || [];
        if (!j.isAdmin) { list.forEach(function (b) { delete b.wrappedKey; }); return { session: j, key: k }; }
        /* An admin: every branch it added comes with its key, locked with this password. Opened here, never kept as sent. */
        var keys = {};
        return Promise.all(list.map(function (b) {
          var w = b.wrappedKey; delete b.wrappedKey;
          return d && w ? unwrapKey(d.wrap, w).then(function (key) { keys[b.id] = key; }, function () {}) : null;
        })).then(function () {
          adminWrap = d ? d.wrap : null;
          j.unlock = d ? 'password' : 'recovery_code';
          j.keyed = Object.keys(keys);
          var before = session && session.isAdmin ? session.branch : null, ids = list.map(function (b) { return b.id; });
          j.branch = ids.indexOf(before) > -1 ? before : (j.keyed[0] || ids[0] || null);
          return { session: j, key: j.branch ? keys[j.branch] || null : null, keys: keys };
        });
      };
      if (pre.kdf === 'none') return post('/auth/login', { email: email, password: password }).then(function (j) { return done(j, null); });
      if (pre.kdf !== 'pbkdf2-sha256' || !(pre.iterations >= 100000 && pre.iterations <= 5000000)) throw new ApiError(0, 'bad_prelogin', '');
      return stretch(password, pre.salt, pre.iterations).then(function (d) {
        return post('/auth/login', { email: email, proof: d.proof }).then(function (j) {
          if (j.isAdmin) return done(j, null, d);
          if (j.unlock !== 'password' || !j.wrappedKey) return done(j, null);
          return unwrapKey(d.wrap, j.wrappedKey).then(function (k) { return done(j, k); }, function () { return done(j, null); });
        });
      });
    });
}

/* A console-made login's password, in memory only, from sign-in until the recovery code opens the data. Then the shop key is locked
   with it (as the shop PC would) and given to the cloud, which checks the password, so next time the password alone opens the data. */
var pendingPw = null;
/* An admin's password-derived wrapping key, in memory only, from sign-in: it locks each branch the admin adds with its recovery code. */
var adminWrap = null;
function switchToPassword(keyBytes) {
  var password = pendingPw;
  if (!password || !session || session.unlock === 'password') return Promise.resolve(false);
  var salt = b64e(crypto.getRandomValues(new Uint8Array(16))), iterations = 600000, wrap = null;
  return stretch(password, salt, iterations).then(function (d) {
    wrap = d.wrap;
    return sealKey(d.wrap, keyBytes).then(function (blob) {
      return call('POST', '/auth/password-unlock', { password: password, salt: salt, iterations: iterations, proof: d.proof, wrappedKey: blob });
    });
  }).then(function () {
    pendingPw = null;
    if (session) {
      session.unlock = 'password';
      if (session.isAdmin) { adminWrap = wrap; session.keyed = (session.keyed || []).concat([session.branch]); }
      save('coduo-owner', session);
    }
    return true;
  }, function (e) {
    if (e instanceof ApiError && e.code === 'already_password' && session) { pendingPw = null; session.unlock = 'password'; save('coduo-owner', session); return true; }
    return false; /* offline or an older cloud: the recovery code keeps working */
  });
}

/* An admin that opened a branch with its recovery code leaves that branch's key, locked with its password, for its next sign-in anywhere.
   The password comes from this sign-in (in memory) or is typed on the unlock screen; a wrong one is refused here, by opening another
   branch's key with it, before anything is sent. Resolves true when kept, 'wrongpw' for a wrong password, false otherwise. */
function addBranchKey(keyBytes, typed) {
  var branch = session && session.branch;
  if (!branch) return Promise.resolve(false);
  var wrapP = adminWrap ? Promise.resolve(adminWrap) : !typed ? Promise.resolve(null)
    : post('/auth/prelogin', { email: session.signIn || '' }).then(function (pre) { return stretch(typed, pre.salt, pre.iterations); })
      .then(function (d) {
        return api('/branches').then(function (r) {
          var other = (r.branches || []).filter(function (b) { return b.wrappedKey; })[0];
          return !other ? d.wrap : unwrapRaw(d.wrap, other.wrappedKey).then(function () { return d.wrap; }, function () { return 'wrongpw'; });
        });
      });
  return wrapP.then(function (wrap) {
    if (wrap === 'wrongpw') return 'wrongpw';
    if (!wrap) return false;
    return sealKey(wrap, keyBytes).then(function (blob) { return call('PUT', '/branches/' + encodeURIComponent(branch) + '/key', { wrappedKey: blob }); })
      .then(function () { adminWrap = wrap; session.keyed = (session.keyed || []).concat([branch]); save('coduo-owner', session); return true; });
  }).catch(function () { return false; });
}
/* An admin's new password: every branch key is opened with the current one and locked again with the new one, here; the cloud gets
   the current password's proof and the new locked keys, never a password. */
function changeAdminPassword(current, next) {
  return post('/auth/prelogin', { email: session.signIn || '' }).then(function (pre) {
    return stretch(current, pre.salt, pre.iterations).then(function (old) {
      return api('/branches').then(function (r) {
        return Promise.all((r.branches || []).filter(function (b) { return b.wrappedKey; }).map(function (b) {
          return unwrapRaw(old.wrap, b.wrappedKey).then(function (raw) { return { id: b.id, raw: raw }; });
        })).catch(function () { throw new ApiError(403, 'wrong_password', ''); });
      }).then(function (opened) {
        var salt = b64e(crypto.getRandomValues(new Uint8Array(16))), it = pre.iterations;
        return stretch(next, salt, it).then(function (d) {
          return Promise.all(opened.map(function (o) { return sealKey(d.wrap, o.raw).then(function (w) { return { branchId: o.id, wrappedKey: w }; }); }))
            .then(function (keys) { return call('POST', '/auth/password', { proof: old.proof, salt: salt, iterations: it, newProof: d.proof, keys: keys }); })
            .then(function () { adminWrap = d.wrap; });
        });
      });
    });
  });
}
function branches() { return (session && session.branches) || []; }
function branchName(id) { var b = branches().filter(function (x) { return x.id === id; })[0]; return b ? b.name : ''; }
/* Moves an admin to another branch: its own copy of the data, opened with that branch's key (or its recovery code, once). */
function switchBranch(id) {
  if (!session || !session.isAdmin) return;
  if (id === '*') { go('branches'); return; } /* every branch at once: the current one stays chosen for the other pages */
  if (id === session.branch) { if (route() === 'branches') go('today'); return; }
  session.branch = id; save('coduo-owner', session);
  cryptoKey = null; state.sel = null; state.useCode = false; state.salesShow = SALES_STEP; cmds.list = null;
  keyGet(id).then(function (k) { if (shopId() !== id) return; cryptoKey = k; useStore(); if (k) { refresh(); go('today'); } else go('unlock'); });
}
function branchPicker(id, withAll) {
  if (!session || !session.isAdmin || branches().length < 2) return '';
  var keyed = session.keyed || [], all = withAll && route() === 'branches';
  return '<label class="brpick"><span>' + t('branch') + '</span><select class="inp" id="' + id + '" aria-label="' + t('branch') + '">' +
    (withAll ? '<option value="*"' + (all ? ' selected' : '') + '>' + t('branches') + '</option>' : '') + branches().map(function (b) {
    return '<option value="' + esc(b.id) + '"' + (!all && b.id === session.branch ? ' selected' : '') + '>' + esc(b.name) + (keyed.indexOf(b.id) < 0 ? ' (' + t('branchNeedsCode') + ')' : '') + '</option>';
  }).join('') + '</select></label>';
}

/* ---------- cloud calls ---------- */
function ApiError(status, code, message) { this.status = status; this.code = code; this.message = message; }
/* Which branch an admin's call is about. The cloud answers anything else as "not found"; a branch login needs none. */
function withBranch(headers) { if (session && session.isAdmin && session.branch) headers['X-Coduo-Branch'] = session.branch; return headers; }
function api(path, branch) {
  var headers = withBranch({ Accept: 'application/json' });
  if (branch) headers['X-Coduo-Branch'] = branch;
  if (session && session.token) headers.Authorization = 'Bearer ' + session.token;
  var g = gen;
  return fetch(API + path, { headers: headers }).then(handle, function () { throw new ApiError(0, 'network', t('errNet')); })
    .then(function (j) { if (g !== gen) throw new ApiError(0, 'stale', ''); return j; });
}
function handle(r) {
  if (r.status === 204) return null;
  return r.json().catch(function () { return {}; }).then(function (j) {
    if (r.ok) return j;
    if (r.status === 401 && session && session.token) { signOut(true); }
    throw new ApiError(r.status, j.code || '', j.message || '');
  });
}
function explain(e) {
  if (!(e instanceof ApiError)) return t('errGeneric');
  if (e.code === 'network') return t('errNet');
  if (e.status === 429) return t('errRate');
  if (e.code === 'no_shop') return t('errNoShop');
  if (e.status === 402) return t('errPlan');
  if (e.status === 403) return t('errMayNot');
  if (e.code === 'invalid_credentials') return t('errCreds');
  // The change endpoints explain themselves (a bad body, a change that can no longer be withdrawn).
  if (e.status >= 400 && e.status < 500 && e.message) return e.message;
  return t('errGeneric');
}
function call(method, path, body, idem) {
  var headers = withBranch({ Accept: 'application/json' });
  if (session && session.token) headers.Authorization = 'Bearer ' + session.token;
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (idem) headers['Idempotency-Key'] = idem;
  return fetch(API + path, { method: method, headers: headers, body: body === undefined ? undefined : JSON.stringify(body) })
    .then(handle, function () { throw new ApiError(0, 'network', t('errNet')); });
}

/* ---------- the shop's data in memory ----------
   One store per branch, shared by every page (an admin's "All branches" reads the same stores as Today or Sales), filled from three
   places: the copy this browser kept from last time (so a page shows at once), then one trip to the cloud for what changed since,
   then, only when a page needs it, older receipts. */
/* The columns kept of each table; the rest of a row is dropped as soon as it is opened. */
var COLS = {
  Currencies: ['Name', 'Code', 'Notation', 'IsDefault', 'IsActive', 'RateToUSD', 'IsDeleted'],
  PaymentMethods: ['Name', 'IsDefault', 'IsDeleted'],
  Products: ['Name', 'Barcode', 'StockQuantity', 'MinimumStock', 'SellingPrice', 'CostPrice', 'CurrencyId', 'CategoryId', 'SupplierId', 'Unit', 'IsActive', 'IsDeleted'],
  ProductCategories: ['Name', 'IsActive', 'IsDeleted'],
  Suppliers: ['Name', 'Phone', 'CurrencyId', 'OrderNumber', 'IsActive', 'IsDeleted'],
  Customers: ['FirstName', 'LastName', 'PhoneNumber', 'Balance', 'IsActive', 'IsDeleted'],
  Receipts: ['ReceiptNumber', 'ReceiptDate', 'TotalAmount', 'DiscountAmount', 'CurrencyId', 'CustomerName', 'PaymentMethodId', 'IsVoid', 'VoidReason', 'IsDeleted',
    'TaxIncluded', 'TaxAmount', 'TaxAmountLbp', 'LbpRate', 'OrderId'],
  ReceiptItems: ['ReceiptId', 'ProductId', 'ProductName', 'ProductBarcode', 'Quantity', 'Unit', 'UnitPrice', 'LineTotal', 'VatTreatment', 'IsDeleted'],
  /* only for "All branches" */
  ProductBatches: ['ProductId', 'ExpiryDate', 'Quantity', 'IsDeleted'],
  Expenses: ['ExpenseDate', 'Amount', 'CurrencyId', 'Status', 'VatAmount', 'VatAmountLbp', 'LbpRate', 'IsDeleted'],
  StoreSettings: ['VatRegistered'],
  VatFilings: ['PeriodTo', 'ReopenedAt', 'IsDeleted'],
  Purchases: ['PurchaseDate', 'VatMode', 'VatAmount', 'VatAmountLbp', 'Status', 'Total', 'CurrencyId', 'LbpRate', 'IsDeleted'],
  CreditNotes: ['CreditDate', 'ReceiptId', 'CurrencyId', 'TaxAmount', 'TaxAmountLbp', 'IsDeleted'],
  CreditNoteItems: ['CreditNoteId', 'Amount', 'VatTreatment'],
  Users: ['FirstName', 'LastName', 'Username'],
  CashDrawerSession: ['UserId', 'OpenedAt', 'ClosedAt', 'IsOpen', 'OpeningCash', 'ExpectedCash', 'ActualCash', 'IsDeleted'],
  CashDrawerCounts: ['CashDrawerSessionId', 'CurrencyId', 'Opening', 'Expected', 'Actual'],
  CashDrop: ['CashDrawerSessionId', 'Amount', 'CurrencyId', 'CurrencyAmount', 'IsDeleted'],
  Orders: ['CashDrawerSessionId', 'Status', 'CurrencyId', 'TotalAmount', 'OrderDate', 'IsDeleted'],
  ReceiptPayments: ['ReceiptId', 'PaymentMethodId', 'Amount', 'IsDeleted'],
  ReceiptCash: ['ReceiptId', 'CurrencyId', 'Received', 'ChangeGiven']
};
/* Tables that only ever grow: read newest first, only as far back as a page needs. The cloud cannot search or sort what it cannot
   read, so it hands them out by the till's own numbering. The function says how far back a row is: a time, or the receipt it belongs to
   (a receipt's lines and payments are numbered just above those of earlier receipts). Every other table is a list, read whole. */
function dateMark(col) { return function (o) { var d = utcDate(o[col]); return d ? d.getTime() : null; }; }
function receiptMark(o) { return toInt(o.ReceiptId); }
var GROWS = { Receipts: dateMark('ReceiptDate'), Orders: dateMark('OrderDate'), ReceiptItems: receiptMark, ReceiptPayments: receiptMark, ReceiptCash: receiptMark };
var FIRST_PAGE = 200, FIRST_LINES = 600, PAGE = 1000, OLDER = 300, REUSE_MS = 120000;
/* Two tills ringing up at once interleave their lines: look this many receipts past the one wanted. */
var SLACK = 3;
/* Permission bits, the cloud's OwnerPermissions (the cloud enforces them; this only hides what a login cannot use). */
var P = { sales: 1, stock: 2, debts: 4, add: 8, edit: 16, financials: 32 };
function perms() { var p = me && me.permissions != null ? me.permissions : session && session.permissions; return p == null ? 0 : +p; }
function can(bit) { return (perms() & bit) !== 0; }
/* The shop runs the Basic licence plan: no suppliers, so they are left out (the shop PC refuses those changes anyway). Stock counts are in every plan.
   Unknown (an older shop PC or cloud) counts as Pro, which is what every shop was before plans. */
function basic() { return (me && me.shopPlan) === 'Basic'; }

function freshFeed() { return { started: false, before: null, hasMore: true, min: null, oldest: null, cursor: null, loading: null }; }
function newStore(id) {
  var S = { id: id, name: '', key: null, ready: null, loaded: false, dead: false, me: null, asOf: null, state: 'loading', error: null,
    run: null, done: {}, checkedAt: 0, flying: {}, flights: 0, urgent: 0, denied: {} };
  return empty(S);
}
function empty(S) {
  S.rows = {}; S.feeds = {}; S.cursor = {}; S.have = {}; S.dirty = {}; S.lines = { done: {}, busy: null }; S.index = null; S.version = (S.version || 0) + 1;
  Object.keys(COLS).forEach(function (k) { S.rows[k] = {}; if (GROWS[k]) S.feeds[k] = freshFeed(); });
  return S;
}
/* `store` is the branch the pages other than "All branches" show; the names after it are its parts, which those pages read. */
var stores = {}, cryptoKey = null, store = newStore(''), rows, denied, feed, lines, asOf = null, me = null, busy = false, loadError = null;
/* Counts each change of branch: an answer to a one-off call (api) sent before it is dropped. */
var gen = 0;
function look(S) {
  if (S !== store) return;
  rows = S.rows; denied = S.denied; feed = S.feeds.Receipts; lines = S.lines; asOf = S.asOf; busy = !!S.run; loadError = S.error;
  if (S.me) me = S.me;
}
look(store);
function shopId() { return (session && session.isAdmin && session.branch) || ''; }
/* The store for a branch. With its key, the copy kept in this browser is opened, once. */
function storeFor(id, k) {
  var S = stores[id] || (stores[id] = newStore(id));
  if (k && !S.key) { S.key = k; S.ready = fromBrowser(S); }
  return S;
}
function useStore() {
  var id = shopId(); gen++;
  store = cryptoKey ? storeFor(id, cryptoKey) : newStore(id);
  me = store.me; look(store);
}
/* Forgets a branch's data (in memory); whatever is still on its way for it is ignored when it comes. */
function forget(S) { S.dead = true; if (stores[S.id] === S) delete stores[S.id]; multi.loadedFor = null; }
function resetData() { forget(store); useStore(); }
function forgetAll() { Object.keys(stores).forEach(function (id) { forget(stores[id]); }); resetData(); }

/* ---- the copy kept in this browser ----
   What was read is kept between visits, so the next one starts with figures on screen and asks the cloud only for what changed.
   It is locked with the shop's key before it is written (AES-GCM, purpose "browser-copy"), the key the rows travel under, and that
   key cannot be taken out of the browser. Locking the data, signing in or out, and an ended plan wipe it. */
var KEPT_ROWS = 20000, KEPT_FORMAT = 1;
function copyDb() {
  return new Promise(function (res, rej) {
    var r = indexedDB.open('coduo-owner-data', 1);
    r.onupgradeneeded = function () { r.result.createObjectStore('tables'); };
    r.onsuccess = function () { res(r.result); };
    r.onerror = function () { rej(r.error); };
  });
}
function copyTx(mode, work) {
  return copyDb().then(function (db) {
    return new Promise(function (res, rej) {
      var tx = db.transaction('tables', mode), q = work(tx.objectStore('tables'));
      tx.oncomplete = function () { db.close(); res(q && q.result); };
      tx.onerror = tx.onabort = function () { db.close(); rej(tx.error); };
    });
  });
}
function copyRange(id) { return IDBKeyRange.bound(id + '|', id + '|\uffff'); }
function copyDrop(id) { return copyTx('readwrite', function (s) { s.delete(copyRange(id)); }).catch(function () {}); }
function copyClear() { return copyTx('readwrite', function (s) { s.clear(); }).catch(function () {}); }
function copyAad(name) { return ENC.encode('browser-copy\n' + name); }
function lockCopy(k, name, obj) {
  var iv = crypto.getRandomValues(new Uint8Array(12));
  return crypto.subtle.encrypt({ name: 'AES-GCM', iv: iv, additionalData: copyAad(name), tagLength: 128 }, k, ENC.encode(JSON.stringify(obj)))
    .then(function (ct) { return { name: name, iv: iv, data: ct }; });
}
function openCopy(k, r) {
  return crypto.subtle.decrypt({ name: 'AES-GCM', iv: r.iv, additionalData: copyAad(r.name), tagLength: 128 }, k, r.data)
    .then(function (plain) { return JSON.parse(new TextDecoder().decode(plain)); });
}
/* Resolves when the store holds what this browser kept. A table whose copy will not open, or is from another version of this page, is
   simply read again. */
function fromBrowser(S) {
  return copyTx('readonly', function (s) { return s.getAll(copyRange(S.id)); }).then(function (list) {
    return Promise.all((list || []).map(function (r) {
      var table = r.name.slice(S.id.length + 1);
      return openCopy(S.key, r).then(function (c) {
        if (c.v !== KEPT_FORMAT) return;
        if (table === '@') { S.me = c.me; S.asOf = c.asOf ? new Date(c.asOf) : null; return; }
        var cols = COLS[table]; if (!cols || c.cols !== cols.join()) return;
        var into = S.rows[table];
        c.ids.forEach(function (id, i) { var o = {}, v = c.vals[i]; for (var n = 0; n < cols.length; n++) o[cols[n]] = v[n]; into[id] = o; });
        if (GROWS[table]) { var f = S.feeds[table]; f.started = true; f.before = c.before; f.hasMore = c.hasMore; f.cursor = c.cursor; markBack(S, table, c.ids); }
        else { S.cursor[table] = c.cursor; S.have[table] = true; }
      }).catch(function () {});
    }));
  }).catch(function () {}).then(function () { S.version++; S.loaded = true; look(S); });
}
/* Writes the tables that changed, after a read. Only whole ones: a list that was cut short is read again next time. */
function toBrowser(S) {
  if (S.dead || !S.key || !S.key.usages || S.key.usages.indexOf('encrypt') < 0) return;
  var names = Object.keys(S.dirty); S.dirty = {};
  var jobs = names.filter(function (table) { return GROWS[table] ? S.feeds[table].started : S.have[table]; }).map(function (table) {
    var all = S.rows[table], cols = COLS[table], f = S.feeds[table], ids = Object.keys(all).map(Number), c = { v: KEPT_FORMAT, cols: cols.join() };
    if (f) {
      c.before = f.before; c.hasMore = f.hasMore; c.cursor = f.cursor;
      ids = ids.filter(function (id) { return !f.hasMore || f.before == null || id >= f.before; }).sort(function (a, b) { return b - a; });
      if (ids.length > KEPT_ROWS) { ids.length = KEPT_ROWS; c.hasMore = true; c.before = ids[KEPT_ROWS - 1]; }
    } else c.cursor = S.cursor[table];
    c.ids = ids; c.vals = ids.map(function (id) { var o = all[id]; return cols.map(function (col) { return o[col]; }); });
    return lockCopy(S.key, S.id + '|' + table, c);
  });
  jobs.push(lockCopy(S.key, S.id + '|@', { v: KEPT_FORMAT, me: S.me, asOf: S.asOf && S.asOf.toISOString() }));
  Promise.all(jobs).then(function (done) {
    if (S.dead) return; /* locked or signed out meanwhile */
    return copyTx('readwrite', function (s) {
      Object.keys(S.denied).forEach(function (table) { s.delete(S.id + '|' + table); });
      done.forEach(function (r) { s.put(r, r.name); });
    });
  }).catch(function () {}); /* a full or blocked disk only means a slower next visit */
}

/* ---- reading ---- */
/* Opens a page of rows, keeps the columns this site uses, and hands back their ids. */
function openRows(S, table, list) {
  var cols = COLS[table], into = S.rows[table];
  return Promise.all((list || []).map(function (r) { return decryptRow(S.key, table, r.id, r.payload); })).then(function (plain) {
    if (!plain.length || S.rows[table] !== into) return [];
    S.version++; S.dirty[table] = true;
    return plain.map(function (p, i) { var o = {}; cols.forEach(function (c) { o[c] = p[c]; }); into[list[i].id] = o; return list[i].id; });
  });
}
/* Notes how far back the rows just read of a growing table go. */
function markBack(S, table, ids) {
  var f = S.feeds[table], mark = GROWS[table];
  ids.forEach(function (id) { var m = mark(S.rows[table][id]); if (m != null && (f.min == null || m < f.min)) f.min = m; });
  if (table === 'Receipts' && f.min != null) f.oldest = new Date(f.min);
}
/* Starts a growing table over from its newest rows: the shop PC sent a whole new copy, or deleted rows (a restored backup does both). */
function startOver(S, table) {
  S.rows[table] = {}; S.version++; S.dirty[table] = true;
  var f = S.feeds[table], fresh = freshFeed(); for (var k in fresh) if (k !== 'loading') f[k] = fresh[k];
  if (table === 'ReceiptItems') S.lines = { done: {}, busy: null };
  look(S);
}
/* The receipts held in one unbroken run from the newest down (a change to an older one can arrive on its own: it waits its turn). */
function inRun(id) { return !feed.hasMore || feed.before == null || id >= feed.before; }
/* Does a growing table go back past `limit`? */
function reaches(S, table, limit) { var f = S.feeds[table]; return !!S.denied[table] || (f.started && (!f.hasMore || (f.min != null && f.min < limit))); }

/* One trip: several reads, and /me, in one answer (POST /owner/v1/read). */
function readMany(S, reads) {
  var headers = { Accept: 'application/json', 'Content-Type': 'application/json' };
  if (session && session.token) headers.Authorization = 'Bearer ' + session.token;
  if (S.id) headers['X-Coduo-Branch'] = S.id;
  return fetch(API + '/read', { method: 'POST', headers: headers, body: JSON.stringify({ reads: reads }) })
    .then(function (r) { if (S.dead) throw new ApiError(0, 'stale', ''); return handle(r); }, function () { throw new ApiError(0, 'network', t('errNet')); })
    .then(function (p) {
      if (S.dead) throw new ApiError(0, 'stale', '');
      if (p.asOfUtc) S.asOf = new Date(p.asOfUtc);
      S.me = p.me;
      return p.results;
    });
}

/* What a page needs: `lists` read whole, and for each growing table how far back (a function that gives the mark to read past, or null
   for no further than the first page). `later`: not even the first page until it says how far. `now`: the tables the open page shows. */
function weekBack() { var d = startOfDay(new Date()); d.setDate(d.getDate() - 7); return d; }
var SHOP_NEED = {
  lists: ['Currencies', 'PaymentMethods', 'Products', 'ProductCategories', 'Suppliers', 'Customers'],
  grows: {
    Receipts: function () { return weekBack().getTime(); },
    ReceiptItems: function () { return null; } /* the newest lines, so a receipt from today opens without asking */
  },
  later: {},
  now: function () { return route() === 'stock' ? ['Currencies', 'Products'] : ['Currencies', 'PaymentMethods', 'Receipts', 'Customers']; }
};

/* What is still to be asked for, given what the store holds. */
function wanted(S) {
  var R = S.run, out = [], seen = {}, grows = {};
  R.needs.forEach(function (need) {
    need.lists.forEach(function (table) {
      if (seen[table] || S.denied[table] || S.flying[table] || R.done[table]) return;
      seen[table] = true;
      out.push(R.ids[table] ? { table: table, ids: true } : { table: table, cursor: S.cursor[table], limit: PAGE, count: true });
    });
    Object.keys(need.grows).forEach(function (table) {
      var limit = need.grows[table](S), g = grows[table] || (grows[table] = { limit: null, first: false });
      if (limit != null && (g.limit == null || limit < g.limit)) g.limit = limit;
      if (!need.later[table] || limit != null) g.first = true;
    });
  });
  Object.keys(grows).forEach(function (table) {
    if (S.denied[table] || S.flying[table]) return;
    var f = S.feeds[table], g = grows[table];
    if (!f.started) { if (g.first) out.push({ table: table, newest: true, limit: table === 'ReceiptItems' ? FIRST_LINES : FIRST_PAGE }); }
    else if (!R.done[table]) out.push({ table: table, cursor: f.cursor, limit: PAGE, count: true, countFrom: f.hasMore ? f.before : null });
    else if (g.limit != null && !reaches(S, table, g.limit)) out.push({ table: table, newest: true, before: f.before, limit: PAGE });
  });
  return out;
}
/* Puts one answer in the store. */
function take(S, R, asked, r) {
  var table = asked.table, f = S.feeds[table];
  if (r.denied) { S.denied[table] = true; S.rows[table] = {}; S.version++; return; }
  if (r.skipped) return; /* the answer was full: it is asked for again */
  if (r.ids) {
    var there = {}; r.ids.forEach(function (id) { there[id] = true; });
    for (var id in S.rows[table]) if (!there[id]) delete S.rows[table][id];
    S.version++; S.dirty[table] = true; S.have[table] = true; R.done[table] = true;
    return;
  }
  return openRows(S, table, r.rows).then(function (got) {
    if (!f) {
      if (r.nextCursor !== S.cursor[table]) { S.cursor[table] = r.nextCursor; S.dirty[table] = true; }
      if (r.hasMore) return;
      var n = Object.keys(S.rows[table]).length;
      /* More rows here than there: the shop deleted some, so ask which are left. Fewer (the cloud's clock was set back): read it all again. */
      if (n > r.count) { R.ids[table] = true; return; }
      if (n < r.count && !R.again[table]) { R.again[table] = true; S.cursor[table] = null; return; }
      if (!S.have[table]) S.dirty[table] = true;
      S.have[table] = true; R.done[table] = true;
    } else if (asked.newest) {
      if (asked.before == null) { f.started = true; f.cursor = r.changesCursor || null; R.done[table] = true; }
      f.before = r.nextBefore == null ? null : r.nextBefore; f.hasMore = !!r.hasMore && got.length > 0;
      S.dirty[table] = true; markBack(S, table, got);
    } else {
      if (r.nextCursor !== f.cursor) { f.cursor = r.nextCursor; S.dirty[table] = true; }
      /* A whole new copy from the shop PC changes every row at once: start over from the newest instead of reading it all. */
      if (r.hasMore) { if ((R.pages[table] = (R.pages[table] || 0) + 1) >= 3) startOver(S, table); return; }
      var held = 0; for (var h in S.rows[table]) if (asked.countFrom == null || +h >= asked.countFrom) held++;
      if (held !== r.count && !R.again[table]) { R.again[table] = true; startOver(S, table); return; }
      R.done[table] = true;
    }
  });
}
/* Sends what is wanted. A first visit asks for what the open page shows and, when that is in, for the rest; after that everything
   fits in one small trip. */
function pump(S) {
  var R = S.run; if (!R || S.dead) return;
  var list = wanted(S), names = {};
  if (!list.length) { if (!S.flights) finish(S, null); return; }
  R.needs.forEach(function (need) { need.now().forEach(function (table) { names[table] = true; }); });
  var now = list.filter(function (q) { return names[q.table]; }), urgent = now.length > 0;
  if (list.some(function (q) { return q.newest || (!GROWS[q.table] && !S.have[q.table]); })) { if (urgent) list = now; else if (S.urgent) return; }
  list.forEach(function (q) { S.flying[q.table] = true; });
  S.flights++; if (urgent) S.urgent++;
  readMany(S, list).then(function (results) { return Promise.all(list.map(function (q, i) { return take(S, R, q, results[i]); })); })
    .then(function () { return null; }, function (e) { return e; })
    .then(function (e) {
      list.forEach(function (q) { delete S.flying[q.table]; });
      S.flights--; if (urgent) S.urgent--;
      if (S.dead) return;
      if (e && S.run === R) finish(S, e); else pump(S);
      drawSoon(S);
    });
}
function finish(S, e) {
  var R = S.run, after = Promise.resolve();
  S.run = null; S.error = e; S.done = R.done; S.state = !e ? 'ok' : e.message === 'wrongkey' ? 'locked' : 'error';
  if (!e) S.checkedAt = Date.now();
  if (e && e.status === 402) {
    /* Reading follows the plan: once it has ended the copy here goes too. /me still answers, and says what state the plan is in. */
    copyDrop(S.id); empty(S); S.done = {};
    after = api('/me', S.id).then(function (m) { S.me = m; }, function () {});
  } else if (S.state !== 'locked') setTimeout(function () { toBrowser(S); }, 0);
  after.then(function () { if (!S.dead) drawSoon(S); R.end(); });
}
/* Brings a store up to date with what `need` asks for. again: ask what changed even if that was just done. Joins a read that is already
   under way. Resolves when done, also when it failed (S.error says so). */
function pull(S, need, again) {
  if (S.dead || !S.key) return Promise.resolve();
  if (!S.run) {
    var end, promise = new Promise(function (res) { end = res; }), recent = !again && Date.now() - S.checkedAt < REUSE_MS;
    S.run = { needs: [], done: recent ? S.done : {}, ids: {}, pages: {}, again: {}, end: end, promise: promise };
    S.error = null; S.state = 'loading';
  }
  var R = S.run; if (R.needs.indexOf(need) < 0) R.needs.push(need);
  look(S);
  S.ready.then(function () { if (S.run === R) pump(S); });
  return R.promise;
}
/* Draws after data came in, once for everything that came in together. */
var drawing = false;
function drawSoon(S) {
  look(S);
  if (drawing || (S !== store && route() !== 'branches')) return;
  drawing = true;
  setTimeout(function () { drawing = false; if (session && cryptoKey) render(); }, 0);
}

/* Older receipts, a page at a time, as the Sales list is scrolled or searched. */
function olderReceipts() {
  var S = store, f = feed;
  if (f.loading) return f.loading;
  if (!f.started || !f.hasMore || S.denied.Receipts || S.flying.Receipts) return Promise.resolve();
  var q = { table: 'Receipts', newest: true, before: f.before, limit: OLDER };
  S.flying.Receipts = true;
  return (f.loading = readMany(S, [q]).then(function (r) { return take(S, { done: {} }, q, r[0]); }).then(function () { return null; }, function (e) { return e; }).then(function (e) {
    f.loading = null; delete S.flying.Receipts; look(S);
    if (S.run) pump(S); else if (!e) toBrowser(S);
    if (e && e.code !== 'stale') throw e;
  }));
}

/* ---- a receipt's lines, fetched when it is opened ----
   Lines are numbered by the till as they are rung up, so a receipt's lines sit together, just above those of earlier receipts. The
   newest are already here; for an older receipt the cloud cannot look it up, so this finds the spot by asking for a dozen single rows
   spread over the range, many times narrower each trip (about 4 trips for a million lines), then reads the page or two around it. */
var PROBES = 12;
function linesFor(rid) {
  var S = store, L = S.lines;
  if (L.done[rid]) return Promise.resolve();
  if (reaches(S, 'ReceiptItems', rid - SLACK)) { L.done[rid] = true; return Promise.resolve(); }
  var top = rid + SLACK, lo = 0, hi = null, last = 0, held = S.rows.ReceiptItems;
  for (var id in held) { var r = toInt(held[id].ReceiptId), n = +id; if (n > last) last = n; if (r > top) { if (hi == null || n < hi) hi = n; } else if (n > lo) lo = n; }
  if (hi == null && last) hi = last + 1;
  function line(before, limit) { return { table: 'ReceiptItems', newest: true, before: before, limit: limit }; }
  function read(reads) {
    return readMany(S, reads).then(function (got) {
      return Promise.all(got.map(function (g) { return openRows(S, 'ReceiptItems', g.rows).then(function (ids) { return { ids: ids, more: g.hasMore, next: g.nextBefore }; }); }));
    });
  }
  function of(id) { return toInt(S.rows.ReceiptItems[id].ReceiptId); }
  function narrow() {
    if (hi == null) return read([line(null, 1)]).then(function (got) { if (!got[0].ids.length) return 'none'; hi = got[0].ids[0] + 1; return narrow(); });
    if (hi - lo <= 200) return Promise.resolve();
    var mids = []; for (var i = 1; i <= PROBES; i++) mids.push(Math.floor(lo + (hi - lo) * i / (PROBES + 1)));
    return read(mids.map(function (m) { return line(m + 1, 1); })).then(function (got) {
      got.forEach(function (g, i) { var at = g.ids[0]; if (at != null && of(at) > top) { if (at < hi) hi = at; } else if (mids[i] > lo) lo = mids[i]; });
      return narrow();
    });
  }
  function walk(before) {
    return read([line(before, 200)]).then(function (got) {
      if (got[0].more && !got[0].ids.some(function (id) { return of(id) < rid - SLACK; })) return walk(got[0].next);
    });
  }
  return narrow().then(function (x) { if (x !== 'none') return walk(hi); }).then(function () { L.done[rid] = true; });
}
/* The lines held for a receipt. Sorted by receipt once, and again only when rows arrived. */
function linesOf(S, rid) {
  if (!S.index || S.index.version !== S.version) {
    var by = {}, all = S.rows.ReceiptItems;
    for (var id in all) { if (flag(all[id].IsDeleted)) continue; var r = toInt(all[id].ReceiptId); (by[r] = by[r] || []).push(+id); }
    S.index = { version: S.version, by: by };
  }
  return (S.index.by[rid] || []).slice().sort(function (a, b) { return a - b; }).map(function (id) { return S.rows.ReceiptItems[id]; });
}

/* Today, Sales, Stock...: brings the open branch up to date. */
function refresh() {
  if (!cryptoKey) return Promise.resolve();
  if (store.dead || store.id !== shopId() || !store.key) useStore();
  var S = store, p = pull(S, SHOP_NEED, true);
  S.ready.then(function () { if (S === store && cryptoKey) render(); }); /* what this browser kept, while the cloud is asked */
  return p.then(function () { if (S === store && S.state === 'locked') return lockData(); });
}
/* all: the Lock button, which locks every branch in this browser; otherwise only the key that failed (this branch). */
function lockData(all) {
  var id = store.id, name = keyName(); cryptoKey = null;
  if (all) { resetMulti(); forgetAll(); } else resetData();
  return (all ? Promise.all([keyDel(), copyClear()]) : Promise.all([keyDrop(name), copyDrop(id)])).then(function () { go('unlock'); });
}
function signOut(expired) {
  var token = session && session.token;
  session = null; cryptoKey = null; pendingPw = null; adminWrap = null; cmds.list = null; drop('coduo-owner'); resetMulti(); forgetAll();
  if (token && !expired) fetch(API + '/auth/logout', { method: 'POST', headers: { Authorization: 'Bearer ' + token } }).catch(function () {});
  Promise.all([keyDel(), copyClear()]).then(function () { go('signin'); });
}

/* ---------- reports (same rules as the phone app) ---------- */
function live(table) { var out = []; for (var id in rows[table]) { var r = rows[table][id]; if (!flag(r.IsDeleted)) out.push([+id, r]); } return out; }
function currencies() {
  var by = {}, main = null;
  live('Currencies').forEach(function (e) {
    var r = e[1], c = { id: e[0], code: text(r.Code), notation: text(r.Notation) || text(r.Code), isDefault: flag(r.IsDefault) };
    by[e[0]] = c; if (c.isDefault) main = c;
  });
  var any = Object.keys(by)[0];
  main = main || (any ? by[any] : { id: null, code: '', notation: '', isDefault: true });
  return { by: by, main: main, of: function (id) { return by[id] || main; } };
}
function money(n, cur) {
  var dec = /^(USD|EUR|GBP|CHF)$/i.test(cur.code) ? 2 : (Math.abs(n) % 1 ? 2 : 0);
  var num = numbered(Math.abs(n), dec, dec);
  var sign = n < 0 ? '-' : '';
  return /^[$€£]$/.test(cur.notation) ? sign + cur.notation + num : sign + num + (cur.notation ? ' ' + cur.notation : '');
}
function methodName(id) { var m = rows.PaymentMethods[id]; return m ? text(m.Name) : ''; }
function todayReport(now) {
  var cur = currencies(), today = startOfDay(now), lastWeek = new Date(today); lastWeek.setDate(lastWeek.getDate() - 7);
  var hours = {}, lastHours = {}, pay = {}, others = {}, orders = 0, total = 0, lastTotalSoFar = 0, lastWeekAll = 0;
  live('Receipts').forEach(function (e) {
    var r = e[1]; if (flag(r.IsVoid)) return;
    var when = utcDate(r.ReceiptDate); if (!when) return;
    var amount = toNum(r.TotalAmount), cid = toInt(r.CurrencyId), isMain = cid == null || cid === cur.main.id || cur.main.id == null;
    if (sameDay(when, lastWeek) && isMain) {
      lastHours[when.getHours()] = (lastHours[when.getHours()] || 0) + amount; lastWeekAll += amount;
      if (when.getHours() < now.getHours() || (when.getHours() === now.getHours() && when.getMinutes() <= now.getMinutes())) lastTotalSoFar += amount;
    }
    if (!sameDay(when, today)) return;
    orders++;
    if (isMain) { total += amount; hours[when.getHours()] = (hours[when.getHours()] || 0) + amount; var m = methodName(toInt(r.PaymentMethodId)); if (m) pay[m] = (pay[m] || 0) + amount; }
    else { var n = cur.of(cid).notation; others[n] = (others[n] || 0) + amount; }
  });
  var first = Math.min(8, now.getHours()); Object.keys(hours).forEach(function (h) { first = Math.min(first, +h); });
  var last = Math.max(20, now.getHours()); Object.keys(lastHours).forEach(function (h) { last = Math.max(last, +h); });
  var series = []; for (var h = first; h <= last; h++) series.push({ h: h, today: h <= now.getHours() ? (hours[h] || 0) : null, last: lastHours[h] || 0 });
  return {
    cur: cur, total: total, orders: orders, series: series, lastWeek: lastWeek,
    pay: Object.keys(pay).map(function (k) { return [k, pay[k]]; }).sort(function (a, b) { return b[1] - a[1]; }),
    others: Object.keys(others).map(function (k) { return [k, others[k]]; }),
    pct: lastTotalSoFar > 0 ? (total - lastTotalSoFar) / lastTotalSoFar * 100 : null
  };
}
/* Keeps what `work` made of the open branch's rows until rows arrive. */
var worked = {};
function once(name, work) { var w = worked[name]; if (!w || w.of !== store || w.version !== store.version) w = worked[name] = { of: store, version: store.version, out: work() }; return w.out; }
function sales(limit) { var list = once('sales', allSales); return limit ? list.slice(0, limit) : list; }
function allSales() {
  var cur = currencies();
  return live('Receipts').filter(function (e) { return inRun(e[0]); }).map(function (e) {
    var r = e[1], cid = toInt(r.CurrencyId);
    return { id: e[0], number: text(r.ReceiptNumber), when: utcDate(r.ReceiptDate), total: toNum(r.TotalAmount), discount: toNum(r.DiscountAmount), cur: cur.of(cid), customer: text(r.CustomerName), pay: methodName(toInt(r.PaymentMethodId)), isVoid: flag(r.IsVoid), voidReason: text(r.VoidReason) };
  }).sort(function (a, b) { return (b.when ? b.when.getTime() : 0) - (a.when ? a.when.getTime() : 0); });
}
function stockItems() { return once('stock', allStock); }
function allStock() {
  var cur = currencies(), out = [];
  live('Products').forEach(function (e) {
    var p = e[1]; if (!flag(p.IsActive)) return;
    var q = toNum(p.StockQuantity), min = p.MinimumStock == null ? null : toNum(p.MinimumStock);
    out.push({ id: e[0], name: text(p.Name), key: text(p.Name).toLowerCase(), barcode: text(p.Barcode), qty: q, min: min, unit: text(p.Unit), price: toNum(p.SellingPrice), cur: cur.of(toInt(p.CurrencyId)),
      level: q <= 0 ? 0 : (min != null && min > 0 && q <= min ? 1 : 2) });
  });
  return out.sort(function (a, b) { return a.level - b.level || byText(a.key, b.key); });
}
function debts() {
  var cur = currencies().main, n = 0, sum = 0;
  live('Customers').forEach(function (e) { var b = toNum(e[1].Balance); if (b > 0) { n++; sum += b; } });
  return { n: n, sum: sum, cur: cur };
}
function freshness() {
  var seen = me && me.shopLastSeenUtc ? new Date(me.shopLastSeenUtc) : null, minutes = seen ? (new Date() - seen) / 60000 : null;
  return { seen: seen, state: seen == null ? 'off' : minutes <= 10 ? 'ok' : minutes <= 60 ? 'late' : 'off' };
}

/* ---------- all branches (admins) ----------
   The cloud cannot add up what it cannot read. So this page reads each branch's own copy, with that branch's key and its own
   X-Coduo-Branch header, and adds them up here in the browser. A branch that is not open in this browser, or cannot be read, is
   named next to the totals, never left out quietly. Products are matched across branches on the barcode only, never by name. */
function multiBranch() { return !!(session && session.isAdmin && branches().length > 1); }
/* A drawer left open longer than this is named, not worked out: it would mean reading that far back on every visit. */
var DRAWER_DAYS = 31;
var multi = { run: 0, period: 'today', from: null, to: null, tab: 'overview', q: '', kf: 'all', pf: 'all', sel: null, show: 200, br: {}, order: [], range: null, loadedFor: null };
function dayInput(d) { return d.getFullYear() + '-' + ('0' + (d.getMonth() + 1)).slice(-2) + '-' + ('0' + d.getDate()).slice(-2); }
function fromInput(s) { var m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(s || ''); return m ? new Date(+m[1], +m[2] - 1, +m[3]) : null; }
/* A calendar day stored by the shop PC ("2026-12-20 00:00:00"): the day as written, not moved by the time zone. */
function calDay(v) { var m = /^(\d{4})-(\d{2})-(\d{2})/.exec(text(v)); return m ? new Date(+m[1], +m[2] - 1, +m[3]) : null; }
function periodRange() {
  var today = startOfDay(new Date()), from = new Date(today), to = new Date(today), p = multi.period;
  if (p === 'yesterday') { from.setDate(from.getDate() - 1); to = new Date(from); }
  else if (p === 'week') from.setDate(from.getDate() - 6);
  else if (p === 'month') from.setDate(1);
  else if (p === 'quarter') from = new Date(today.getFullYear(), Math.floor(today.getMonth() / 3) * 3, 1);
  else if (p === 'custom' && multi.from && multi.to) { from = new Date(multi.from); to = new Date(multi.to); }
  var end = new Date(to); end.setDate(end.getDate() + 1);
  return { from: from, to: to, end: end, key: p + ':' + dayInput(from) + ':' + dayInput(to) };
}
function resetMulti() { multi.run++; multi.br = {}; multi.order = []; multi.loadedFor = null; }
/* ---- reading the branches ----
   Each branch's store (the one its own pages use) is brought up to date on its own, side by side. A tab's figures are drawn as soon as
   the store holds what they need, from this browser's copy if it has one, with a note next to them while the cloud is being asked. */
/* Every table a tab's figures read. A table missing here would show a figure before its rows are in, so add it when a tab reads more.
   A part is a list, or 'receipts' and 'items' (of the period) or 'drawers' (sales since the open drawers were opened). */
var TAB_PARTS = {
  overview: ['Currencies', 'Customers', 'Expenses', 'receipts'],
  receipts: ['Currencies', 'PaymentMethods', 'receipts', 'items'],
  sold: ['Currencies', 'Products', 'receipts', 'items'],
  stock: ['Currencies', 'Products'],
  expiry: ['Products', 'ProductBatches'],
  cash: ['Currencies', 'PaymentMethods', 'Users', 'CashDrawerSession', 'CashDrawerCounts', 'CashDrop', 'drawers'],
  vat: ['Currencies', 'StoreSettings', 'VatFilings', 'Purchases', 'Expenses', 'CreditNotes', 'CreditNoteItems', 'receipts', 'items']
};
var PART_TABLES = { receipts: ['Receipts'], items: ['Receipts', 'ReceiptItems'], drawers: ['CashDrawerSession', 'Receipts', 'Orders', 'ReceiptPayments', 'ReceiptCash'] };
function tabTables() { return TAB_PARTS[multi.tab].reduce(function (all, p) { return all.concat(PART_TABLES[p] || [p]); }, []); }
/* The lowest receipt number held from `from` on (and before `end`), less a few: how far back lines and payments must be read. */
function linesBack(S, from, end) {
  var low = null, all = S.rows.Receipts;
  for (var id in all) { if (low != null && +id >= low) continue; var d = utcDate(all[id].ReceiptDate); if (d && d >= from && (!end || d < end)) low = +id; }
  return low == null ? null : low - SLACK;
}
/* An open drawer: its sales, how each was paid and which notes changed hands, back to when it was opened. */
function drawerBack(S) { var d = openFrom(S); return d && reaches(S, 'Receipts', d.getTime()) ? linesBack(S, d) : null; }
var ALL_NEED = {
  lists: ['Currencies', 'Products', 'Customers', 'ProductBatches', 'Expenses', 'StoreSettings', 'VatFilings', 'Purchases', 'CreditNotes',
    'CreditNoteItems', 'PaymentMethods', 'Users', 'CashDrawerSession', 'CashDrawerCounts', 'CashDrop'],
  grows: {
    Receipts: function (S) { var from = multi.range.from, d = openFrom(S); return (d && d < from ? d : from).getTime(); },
    ReceiptItems: function (S) { return linesBack(S, multi.range.from, multi.range.end); },
    Orders: function (S) { var d = openFrom(S); return d ? d.getTime() : null; },
    ReceiptPayments: drawerBack, ReceiptCash: drawerBack
  },
  later: { Orders: true, ReceiptPayments: true, ReceiptCash: true },
  now: function () { return route() === 'branches' ? tabTables() : []; }
};
function partReady(S, part) {
  var r = multi.range, low, d;
  if (part === 'receipts') return reaches(S, 'Receipts', r.from.getTime());
  if (part === 'items') { low = linesBack(S, r.from, r.end); return partReady(S, 'receipts') && (low == null || reaches(S, 'ReceiptItems', low)); }
  if (part === 'drawers') {
    if (!partReady(S, 'CashDrawerSession')) return false;
    d = openFrom(S); if (!d) return true;
    low = drawerBack(S);
    return reaches(S, 'Orders', d.getTime()) && reaches(S, 'Receipts', d.getTime()) && (low == null || (reaches(S, 'ReceiptPayments', low) && reaches(S, 'ReceiptCash', low)));
  }
  return !!(S.have[part] || S.denied[part]);
}
/* Does the store hold everything the open tab shows about this branch? */
function tabReady(B) { return (B.state === 'ok' || B.state === 'loading') && !!B.me && !!multi.range && TAB_PARTS[multi.tab].every(function (p) { return partReady(B, p); }); }
/* And has the cloud been asked what changed in it? */
function tabFresh(B) {
  if (B.state !== 'loading') return true;
  return !!B.run && tabReady(B) && tabTables().every(function (tb) { return B.run.done[tb] || B.denied[tb] || (B.feeds[tb] && !B.feeds[tb].started); });
}
/* fresh: ask every branch what changed (Refresh). Otherwise (another period) an answer from the last two minutes will do, and only
   receipts from further back are asked for. */
function loadAll(fresh) {
  if (!multiBranch()) return;
  var range = periodRange(), list = branches(), run = ++multi.run;
  multi.range = range; multi.loadedFor = range.key; multi.br = {}; multi.order = list.map(function (b) { return b.id; });
  list.forEach(function (b) {
    var S = multi.br[b.id] = storeFor(b.id, b.id === shopId() ? cryptoKey : null); S.name = b.name;
    if (S.key) { pull(S, ALL_NEED, fresh); return; }
    S.state = 'loading';
    keyGet(b.id).then(function (k) {
      if (run !== multi.run || S.dead) return;
      if (k) { storeFor(b.id, k); pull(S, ALL_NEED, fresh); S.ready.then(function () { drawSoon(S); }); return; }
      /* Not open here: its totals are left out, but when it last reached the cloud is not secret. */
      S.state = 'locked'; drawSoon(S);
      return api('/me', b.id).then(function (m) { S.me = m; drawSoon(S); }, function () {});
    });
  });
  render();
}
function liveOf(B, table) { var out = [], src = B.rows[table] || {}; for (var id in src) { var r = src[id]; if (!flag(r.IsDeleted)) out.push([+id, r]); } return out; }
/* A branch's currencies, with RateToUSD (units of the currency for one dollar) to bring any amount into its main currency. */
function curOf(B) {
  var by = {}, main = null;
  liveOf(B, 'Currencies').forEach(function (e) {
    var r = e[1], c = { id: e[0], code: text(r.Code), notation: text(r.Notation) || text(r.Code), isDefault: flag(r.IsDefault), rate: toNum(r.RateToUSD) };
    by[e[0]] = c; if (c.isDefault) main = c;
  });
  var any = Object.keys(by)[0];
  main = main || (any ? by[any] : { id: null, code: '', notation: '', rate: 1 });
  return {
    main: main, of: function (id) { return by[id] || main; },
    toMain: function (n, id) { var c = by[id] || main; return c === main || !(c.rate > 0) || !(main.rate > 0) ? n : n / c.rate * main.rate; }
  };
}
/* The branches whose figures the open tab can show. */
function okBranches() { return multi.order.map(function (id) { return multi.br[id]; }).filter(function (B) { return B && tabReady(B); }); }
function inPeriod(d) { var r = multi.range; return d && d >= r.from && d < r.end; }
function sumsOf(B) {
  var cur = curOf(B), s = { B: B, cur: cur.main, sales: 0, n: 0, other: {}, exp: 0, owed: 0, rcur: {} };
  liveOf(B, 'Receipts').forEach(function (e) {
    var r = e[1]; if (flag(r.IsVoid) || !inPeriod(utcDate(r.ReceiptDate))) return;
    var cid = toInt(r.CurrencyId), amount = toNum(r.TotalAmount), c = cur.of(cid);
    s.n++; s.rcur[e[0]] = cid; s.sales += cur.toMain(amount, cid);
    if (c !== cur.main) s.other[c.notation] = (s.other[c.notation] || 0) + amount;
  });
  liveOf(B, 'Expenses').forEach(function (e) {
    var x = e[1]; if (cancelled(x.Status) || !inPeriod(utcDate(x.ExpenseDate))) return;
    s.exp += cur.toMain(toNum(x.Amount), toInt(x.CurrencyId));
  });
  liveOf(B, 'Customers').forEach(function (e) { var b = toNum(e[1].Balance); if (b > 0) s.owed += b; });
  return s;
}
/* Totals per main currency (one, unless branches keep their books in different ones). */
function addUp(list, pick) {
  var by = {};
  list.forEach(function (s) { var k = s.cur.code || s.cur.notation; (by[k] = by[k] || { cur: s.cur, v: 0 }).v += pick(s); });
  return Object.keys(by).map(function (k) { return by[k]; });
}
function moneyList(parts) { return parts.length ? parts.map(function (p) { return money(p.v, p.cur); }).join(' + ') : '-'; }
function soldMatrix(sums) {
  var map = {}, loose = [];
  sums.forEach(function (s) {
    var B = s.B, cur = curOf(B), prods = B.rows.Products || {}, mine = {};
    liveOf(B, 'ReceiptItems').forEach(function (e) {
      var l = e[1], rid = toInt(l.ReceiptId); if (!(rid in s.rcur)) return;
      var p = prods[toInt(l.ProductId)], bc = text(l.ProductBarcode).trim() || (p ? text(p.Barcode).trim() : ''), qty = toNum(l.Quantity), amount = cur.toMain(toNum(l.LineTotal), s.rcur[rid]);
      if (!bc) { var nm = text(l.ProductName), x = mine[nm] || (mine[nm] = { branch: B.name, name: nm, qty: 0, amount: 0, cur: s.cur }); x.qty += qty; x.amount += amount; return; }
      var m = map[bc] || (map[bc] = { barcode: bc, name: text(l.ProductName), at: {}, amounts: {} });
      m.at[B.id] = (m.at[B.id] || 0) + qty;
      var k = s.cur.code || s.cur.notation; (m.amounts[k] = m.amounts[k] || { cur: s.cur, v: 0 }).v += amount;
    });
    Object.keys(mine).forEach(function (k) { loose.push(mine[k]); });
  });
  var list = Object.keys(map).map(function (bc) {
    var m = map[bc], parts = Object.keys(m.amounts).map(function (k) { return m.amounts[k]; });
    m.qty = Object.keys(m.at).reduce(function (a, id) { return a + m.at[id]; }, 0); m.parts = parts; m.sortBy = parts.reduce(function (a, p) { return a + p.v; }, 0);
    return m;
  }).sort(function (a, b) { return b.sortBy - a.sortBy || byText(a.name, b.name); });
  loose.sort(function (a, b) { return b.amount - a.amount; });
  return { list: list, loose: loose };
}
function stockMatrix(oks) {
  var map = {}, loose = [];
  oks.forEach(function (B) {
    var cur = curOf(B);
    liveOf(B, 'Products').forEach(function (e) {
      var p = e[1]; if (!flag(p.IsActive)) return;
      var bc = text(p.Barcode).trim(), q = toNum(p.StockQuantity), min = p.MinimumStock == null ? null : toNum(p.MinimumStock);
      var it = { qty: q, min: min, unit: text(p.Unit), price: toNum(p.SellingPrice), cur: cur.of(toInt(p.CurrencyId)), level: q <= 0 ? 0 : (min != null && min > 0 && q <= min ? 1 : 2) };
      if (!bc) { loose.push({ branch: B.name, name: text(p.Name), it: it }); return; }
      var m = map[bc] || (map[bc] = { barcode: bc, name: text(p.Name), at: {} });
      if (m.at[B.id]) { m.at[B.id].qty += q; m.at[B.id].level = Math.min(m.at[B.id].level, it.level); } else m.at[B.id] = it;
    });
  });
  var list = Object.keys(map).map(function (bc) {
    var m = map[bc], ids = Object.keys(m.at), seen = {};
    m.qty = 0; m.low = false; m.unit = '';
    ids.forEach(function (id) { var it = m.at[id]; m.qty += it.qty; m.unit = m.unit || it.unit; if (it.level < 2) m.low = true; seen[(it.cur.code || it.cur.notation) + ':' + it.price.toFixed(2)] = true; });
    m.priceDiff = Object.keys(seen).length > 1;
    return m;
  }).sort(function (a, b) { return byText(a.name.toLowerCase(), b.name.toLowerCase()); });
  loose.sort(function (a, b) { return byText(a.branch, b.branch) || byText(a.name, b.name); });
  return { list: list, loose: loose };
}
function expiryList(oks) {
  var today = startOfDay(new Date()), until = new Date(today), out = [];
  until.setDate(until.getDate() + 30);
  oks.forEach(function (B) {
    var prods = B.rows.Products || {};
    liveOf(B, 'ProductBatches').forEach(function (e) {
      var x = e[1], d = calDay(x.ExpiryDate), q = toNum(x.Quantity), p = prods[toInt(x.ProductId)];
      if (!d || q <= 0 || d > until || (p && flag(p.IsDeleted))) return;
      out.push({ when: d, days: Math.round((d - today) / 86400000), branch: B.name, name: p ? text(p.Name) : '#' + x.ProductId, barcode: p ? text(p.Barcode) : '', qty: q, unit: p ? text(p.Unit) : '' });
    });
  });
  return out.sort(function (a, b) { return a.when - b.when || byText(a.name, b.name); });
}
function qtyStr(n) { return numbered(n, 0, 3); }
function contactOf(B) {
  var seen = B.me && B.me.shopLastSeenUtc ? new Date(B.me.shopLastSeenUtc) : null, m = seen ? (new Date() - seen) / 60000 : null;
  return { seen: seen, state: seen == null ? 'off' : m <= 10 ? 'ok' : m <= 60 ? 'late' : 'off' };
}
function contactChip(B) {
  var c = contactOf(B);
  if (!c.seen) return chip('bad', 'alert', t('contactOff'));
  return chip(c.state === 'ok' ? 'good' : c.state === 'late' ? 'warn' : 'bad', c.state === 'ok' ? 'check' : 'clock', agoStr(c.seen));
}
/* Which branches the totals leave out or may be behind on, said next to them. */
function multiNotes() {
  var out = [];
  multi.order.forEach(function (id) {
    var B = multi.br[id]; if (!B) return;
    if (B.state === 'loading' && !tabFresh(B)) out.push('<div class="banner" role="status">' + ic('refresh', 'spin') + '<span>' + esc(t('mLoading', B.name)) + '</span></div>');
    else if (B.state === 'locked') out.push('<div class="banner bad" role="alert">' + ic('key') + '<span>' + esc(t('mLocked', B.name)) + '</span><button type="button" class="btn sm" data-goto="' + esc(B.id) + '">' + t('mOpen') + '</button></div>');
    else if (B.state === 'error') out.push('<div class="banner bad" role="alert">' + ic('alert') + '<span>' + esc(t('mFailed', B.name)) + '</span><button type="button" class="btn sm" id="mretry">' + t('retry') + '</button></div>');
    else { var c = contactOf(B); if (c.state === 'off' && c.seen) out.push('<div class="banner" role="status">' + ic('clock') + '<span>' + esc(t('mQuiet', B.name, spanStr(c.seen))) + '</span></div>'); }
  });
  return out.join('');
}
/* ---- cash and VAT across branches ----
   Both follow each branch's POS: the drawer the way CashDrawerService works it out (opening cash, plus cash sales, less cash taken out,
   each currency on its own), and VAT the way the VAT return adds it up (each document's own LBP figure, saved on its day). */
function cancelled(v) { return v === 1 || v === '1' || v === 'Cancelled'; }
function vatNone(v) { return v == null || v === 0 || v === '0' || v === 'None'; }
function received(v) { return v == null || v === 0 || v === '0' || v === 'Received'; }
/* The drawers open now, the newest per cashier: an older open one of the same cashier is a shift its PC never closed. */
function openDrawers(B) {
  var by = {};
  liveOf(B, 'CashDrawerSession').forEach(function (e) {
    var s = e[1]; if (!flag(s.IsOpen)) return;
    var u = text(s.UserId), d = utcDate(s.OpenedAt) || new Date(0);
    if (!by[u] || by[u].at < d) by[u] = { id: e[0], row: s, at: d };
  });
  return Object.keys(by).map(function (k) { return by[k]; }).sort(function (a, b) { return a.at - b.at; });
}
function drawerCutoff() { var d = new Date(); d.setDate(d.getDate() - DRAWER_DAYS); return d; }
/* How far back the sales must be read for the open drawers, or null when none is open (or each was opened too long ago). */
function openFrom(B) {
  var cut = drawerCutoff(), oldest = null;
  openDrawers(B).forEach(function (o) { if (o.at >= cut && (!oldest || o.at < oldest)) oldest = o.at; });
  return oldest;
}
function personOf(B, id) {
  var u = (B.rows.Users || {})[toInt(id)]; if (!u) return '';
  var n = (text(u.FirstName) + ' ' + text(u.LastName)).trim(); return n || text(u.Username);
}
/* PaymentKinds.Of on the POS: a name with "cash" (or none) is cash, one with "card" is card, anything else (Whish, debt) is other. */
function payKind(name) { var n = text(name).toLowerCase(); return !n.trim() || n.indexOf('cash') > -1 ? 'cash' : n.indexOf('card') > -1 ? 'card' : 'other'; }
function addTo(into, id, v) { into[id] = (into[id] || 0) + v; }
/* Amounts by currency, the main currency first. */
function partsOf(by, cur) {
  return Object.keys(by).map(Number).sort(function (a, b) { return (b === cur.main.id) - (a === cur.main.id) || a - b; })
    .map(function (id) { return { cur: cur.of(id), v: by[id] }; });
}
/* Adds lists of amounts by currency code, so dollars at one branch add to dollars at another without any exchange rate. */
function sumParts(lists) {
  var by = {}, order = [];
  lists.forEach(function (l) { l.forEach(function (p) { var k = p.cur.code || p.cur.notation; if (!by[k]) { by[k] = { cur: p.cur, v: 0 }; order.push(k); } by[k].v += p.v; }); });
  return order.map(function (k) { return by[k]; });
}
function nonZero(parts) { var nz = parts.filter(function (p) { return Math.abs(p.v) > 0.0049; }); return nz.length ? nz : parts.slice(0, 1); }
function signedList(parts) { return parts.length ? parts.map(function (p) { return (p.v > 0.0049 ? '+' : '') + money(Math.abs(p.v) < 0.005 ? 0 : p.v, p.cur); }).join(' ') : '-'; }
function whenStr(d) {
  var o = sameDay(d, new Date()) ? { hour: '2-digit', minute: '2-digit' } : { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' };
  return d.toLocaleString(loc(), o);
}
/* One branch's cash: what each open drawer should hold now, and how the shifts closed in the period were counted. */
function cashOf(B) {
  var cur = curOf(B), cut = drawerCutoff(), currencies = liveOf(B, 'Currencies'), known = {};
  currencies.forEach(function (e) { known[e[0]] = true; });
  var idOrMain = function (id) { id = toInt(id); return id != null && known[id] ? id : cur.main.id; };
  /* What a drawer is counted in: the main currency, then dollars and pounds (DrawerMoney.Kept). */
  var kept = currencies.filter(function (e) { var r = e[1], code = text(r.Code); return flag(r.IsDefault) || ((r.IsActive == null || flag(r.IsActive)) && (code === 'USD' || code === 'LBP')); }).map(function (e) { return e[0]; });
  var group = function (table, key) { var by = {}; liveOf(B, table).forEach(function (e) { var k = toInt(e[1][key]); if (k != null) (by[k] = by[k] || []).push(e); }); return by; };
  var counts = group('CashDrawerCounts', 'CashDrawerSessionId'), drops = group('CashDrop', 'CashDrawerSessionId');
  var rcOfOrder = group('Receipts', 'OrderId'), paysOf = group('ReceiptPayments', 'ReceiptId'), notesOf = group('ReceiptCash', 'ReceiptId');
  var methods = B.rows.PaymentMethods || {}, methodOf = function (id) { var m = methods[toInt(id)]; return m ? text(m.Name) : ''; };
  var sold = {};
  liveOf(B, 'Orders').forEach(function (e) { var o = e[1], sid = toInt(o.CashDrawerSessionId), st = toInt(o.Status); if (sid != null && st !== 4 && st !== 5) (sold[sid] = sold[sid] || []).push(e); });
  /* The newest of an order's receipts that has rows in `by`: the newest receipt speaks for the order. */
  var newestIn = function (rcs, by) { var best = null; rcs.forEach(function (r) { if ((!by || by[r[0]]) && (best == null || r[0] > best)) best = r[0]; }); return best; };

  var open = openDrawers(B).map(function (o) {
    var s = o.row, who = personOf(B, s.UserId);
    if (o.at < cut) return { who: who, at: o.at, old: true, parts: [] };
    var notes = {};
    (sold[o.id] || []).forEach(function (e) {
      var ord = e[1], rcs = rcOfOrder[e[0]] || [], last = newestIn(rcs), payR = newestIn(rcs, paysOf), cashR = newestIn(rcs, notesOf);
      var put = function (method, amount) { if (payKind(method) === 'cash' && cashR == null) addTo(notes, idOrMain(ord.CurrencyId), amount); };
      var parts = payR != null ? paysOf[payR] : null;
      if (parts && parts.length > 1) parts.forEach(function (p) { put(methodOf(p[1].PaymentMethodId), toNum(p[1].Amount)); });
      else put(last != null ? methodOf(B.rows.Receipts[last].PaymentMethodId) : '', toNum(ord.TotalAmount));
      if (cashR != null) notesOf[cashR].forEach(function (c) { addTo(notes, idOrMain(c[1].CurrencyId), toNum(c[1].Received) - toNum(c[1].ChangeGiven)); });
    });
    var opening = {}, out = {};
    if (counts[o.id]) counts[o.id].forEach(function (c) { opening[toInt(c[1].CurrencyId)] = toNum(c[1].Opening); });
    else opening[cur.main.id] = toNum(s.OpeningCash);
    (drops[o.id] || []).forEach(function (d) { addTo(out, idOrMain(d[1].CurrencyId), d[1].CurrencyAmount != null ? toNum(d[1].CurrencyAmount) : toNum(d[1].Amount)); });
    var ids = {}, by = {};
    kept.concat(Object.keys(opening), Object.keys(notes), Object.keys(out), [cur.main.id]).forEach(function (id) { if (id != null) ids[+id] = true; });
    Object.keys(ids).forEach(function (id) { by[id] = (opening[id] || 0) + (notes[id] || 0) - (out[id] || 0); });
    return { who: who, at: o.at, parts: partsOf(by, cur) };
  });

  /* Shifts closed in the period: the figures the POS stored when it closed them. */
  var shifts = 0, off = 0, expected = {}, counted = {}, diff = {};
  liveOf(B, 'CashDrawerSession').forEach(function (e) {
    var s = e[1]; if (flag(s.IsOpen) || !inPeriod(utcDate(s.ClosedAt))) return;
    shifts++;
    var rows = counts[e[0]]
      ? counts[e[0]].map(function (c) { var r = c[1]; return { id: idOrMain(r.CurrencyId), exp: r.Expected != null ? toNum(r.Expected) : toNum(r.Opening), act: r.Actual != null ? toNum(r.Actual) : null }; })
      : [{ id: cur.main.id, exp: s.ExpectedCash != null ? toNum(s.ExpectedCash) : toNum(s.OpeningCash), act: s.ActualCash != null ? toNum(s.ActualCash) : null }];
    var isOff = false;
    rows.forEach(function (r) {
      addTo(expected, r.id, r.exp);
      if (r.act == null) return;
      addTo(counted, r.id, r.act); addTo(diff, r.id, r.act - r.exp);
      if (Math.abs(r.act - r.exp) > 0.009) isOff = true;
    });
    if (isOff) off++;
  });
  return { B: B, open: open, now: sumParts(open.map(function (o) { return o.parts; })), shifts: shifts, off: off, expected: partsOf(expected, cur), counted: partsOf(counted, cur), diff: partsOf(diff, cur) };
}
/* One branch's VAT for the period, in Lebanese pounds as each document saved them (VatReturnService on the POS). */
function vatOf(B) {
  var st = liveOf(B, 'StoreSettings')[0], v = { B: B, registered: st ? flag(st[1].VatRegistered) : null, sales: 0, returns: 0, purch: 0, exp: 0, missing: 0, filed: null };
  liveOf(B, 'Receipts').forEach(function (e) {
    var r = e[1]; if (!flag(r.TaxIncluded) || flag(r.IsVoid) || !inPeriod(utcDate(r.ReceiptDate))) return;
    if (r.TaxAmountLbp != null) v.sales += toNum(r.TaxAmountLbp); else if (toNum(r.TaxAmount) !== 0) v.missing++;
  });
  liveOf(B, 'CreditNotes').forEach(function (e) {
    var n = e[1]; if (!inPeriod(utcDate(n.CreditDate))) return;
    if (n.TaxAmountLbp != null) v.returns += toNum(n.TaxAmountLbp); else if (toNum(n.TaxAmount) !== 0) v.missing++;
  });
  liveOf(B, 'Purchases').forEach(function (e) {
    var p = e[1]; if (vatNone(p.VatMode) || !received(p.Status) || !inPeriod(utcDate(p.PurchaseDate))) return;
    if (p.VatAmountLbp != null) v.purch += toNum(p.VatAmountLbp); else if (toNum(p.VatAmount) !== 0) v.missing++;
  });
  liveOf(B, 'Expenses').forEach(function (e) {
    var x = e[1]; if (toNum(x.VatAmount) === 0 || cancelled(x.Status) || !inPeriod(utcDate(x.ExpenseDate))) return;
    if (x.VatAmountLbp != null) v.exp += toNum(x.VatAmountLbp); else v.missing++;
  });
  /* The last return still in force: a reopened one no longer locks its days. */
  liveOf(B, 'VatFilings').forEach(function (e) {
    var f = e[1]; if (text(f.ReopenedAt) !== '') return;
    var d = calDay(f.PeriodTo); if (d && (!v.filed || d > v.filed)) v.filed = d;
  });
  v.out = v.sales - v.returns; v.net = v.out - v.purch - v.exp;
  return v;
}
/* Column 1 of the branch's declaration (VatReturnService's VatForm on the POS): amounts before VAT in whole pounds, each document at
   its own day's rate - the rate it saved, else the one its pounds VAT implies, else 1 for pounds, else today's rate. */
function round2(n) { return (n < 0 ? -1 : 1) * Math.round(Math.abs(n) * 100 + 1e-7) / 100; }
function whole(n) { return (n < 0 ? -1 : 1) * Math.floor(Math.abs(n) + 0.5 + 1e-7); }
function treatOf(v) { if (v === 'ZeroRated') return 1; if (v === 'Exempt') return 2; var n = toInt(v); return n == null ? 0 : n; }
/* VatMath.ShareDiscount: a discount split over the lines by what they sell for, cent-rounded, the last line taking what is left. */
function shareDiscount(gross, discount) {
  var all = gross.reduce(function (a, g) { return a + g; }, 0), shared = 0;
  discount = all <= 0 ? 0 : Math.min(discount, all);
  return gross.map(function (g, i) {
    var s = i === gross.length - 1 ? round2(discount - shared) : all === 0 ? 0 : round2(discount * g / all);
    shared += s; return s;
  });
}
function vatFormOf(B) {
  var cur = {}, lbp = null, f = { B: B, b100: 0, b130: 0, b140: 0, b200: 0, b210: 0, today: 0, without: 0 };
  liveOf(B, 'Currencies').forEach(function (e) { cur[e[0]] = e[1]; if (text(e[1].Code) === 'LBP' && flag(e[1].IsActive)) lbp = e[1]; });
  var rateOf = function (saved, vat, vatLbp, currencyId) {
    if (saved != null && text(saved) !== '') return toNum(saved);
    if (toNum(vat) !== 0 && vatLbp != null && text(vatLbp) !== '') return toNum(vatLbp) / toNum(vat);
    var c = cur[toInt(currencyId)];
    if (c && text(c.Code) === 'LBP') return 1;
    if (c && lbp && toNum(c.RateToUSD)) { f.today++; return toNum(lbp.RateToUSD) / toNum(c.RateToUSD); }
    f.without++; return 0;
  };
  var parts = [0, 0, 0];
  var lines = {};
  liveOf(B, 'ReceiptItems').forEach(function (e) { var id = toInt(e[1].ReceiptId); (lines[id] = lines[id] || []).push(e); });
  var receipts = B.rows.Receipts || {};
  liveOf(B, 'Receipts').forEach(function (e) {
    var r = e[1]; if (!flag(r.TaxIncluded) || flag(r.IsVoid) || !inPeriod(utcDate(r.ReceiptDate))) return;
    var its = (lines[e[0]] || []).sort(function (a, b) { return a[0] - b[0]; }).map(function (x) { return x[1]; });
    var tax = toNum(r.TaxAmount), total = toNum(r.TotalAmount), paid = [0, 0, 0];
    if (!its.length) paid[0] = total; /* lines not read: counted as standard-rated */
    else {
      var gross = its.map(function (i) { return toNum(i.LineTotal); });
      var shares = shareDiscount(gross, gross.reduce(function (a, g) { return a + g; }, 0) - total);
      its.forEach(function (i, n) { var t = treatOf(i.VatTreatment); if (t >= 0 && t <= 2) paid[t] += gross[n] - shares[n]; });
    }
    var rate = rateOf(r.LbpRate, tax, r.TaxAmountLbp, r.CurrencyId);
    parts[0] += (paid[0] - tax) * rate; parts[1] += paid[1] * rate; parts[2] += paid[2] * rate;
  });
  var back = {};
  liveOf(B, 'CreditNoteItems').forEach(function (e) { var id = toInt(e[1].CreditNoteId); (back[id] = back[id] || []).push(e[1]); });
  liveOf(B, 'CreditNotes').forEach(function (e) {
    var n = e[1]; if (!inPeriod(utcDate(n.CreditDate))) return;
    var its = back[e[0]] || [], sale = receipts[toInt(n.ReceiptId)];
    /* Only returns of sales with VAT: their lines say how they were taxed (null on a sale without VAT). */
    if (sale ? !flag(sale.TaxIncluded) : !its.some(function (i) { return i.VatTreatment != null && text(i.VatTreatment) !== ''; })) return;
    var amt = [0, 0, 0];
    its.forEach(function (i) { var t = treatOf(i.VatTreatment); if (t >= 0 && t <= 2) amt[t] += toNum(i.Amount); });
    var tax = toNum(n.TaxAmount), saleRate = null;
    if (sale) saleRate = sale.LbpRate != null && text(sale.LbpRate) !== '' ? sale.LbpRate : toNum(sale.TaxAmount) !== 0 && sale.TaxAmountLbp != null ? toNum(sale.TaxAmountLbp) / toNum(sale.TaxAmount) : null;
    var rate = rateOf(saleRate, -tax, n.TaxAmountLbp != null && text(n.TaxAmountLbp) !== '' ? -toNum(n.TaxAmountLbp) : null, n.CurrencyId);
    parts[0] -= (amt[0] - tax) * rate; parts[1] -= amt[1] * rate; parts[2] -= amt[2] * rate;
  });
  f.b100 = whole(parts[0]); f.b130 = whole(parts[1]); f.b140 = whole(parts[2]);
  var p200 = 0, p210 = 0;
  liveOf(B, 'Purchases').forEach(function (e) {
    var p = e[1]; if (!received(p.Status) || !inPeriod(utcDate(p.PurchaseDate))) return;
    p200 += (toNum(p.Total) - toNum(p.VatAmount)) * rateOf(p.LbpRate, p.VatAmount, p.VatAmountLbp, p.CurrencyId);
  });
  liveOf(B, 'Expenses').forEach(function (e) {
    var x = e[1]; if (cancelled(x.Status) || !inPeriod(utcDate(x.ExpenseDate))) return;
    p210 += (toNum(x.Amount) - toNum(x.VatAmount)) * rateOf(x.LbpRate, x.VatAmount, x.VatAmountLbp, x.CurrencyId);
  });
  f.b200 = whole(p200); f.b210 = whole(p210);
  return f;
}
function stateWord(B) { return B.state === 'locked' ? t('mBranchCode') : B.state === 'loading' ? t('updating') : t('errGeneric'); }
function kpiTile(label, value, sub) { var many = value.indexOf('<i>') > -1; return '<div><span>' + label + '</span><b class="num' + (many ? ' ml' : '') + '">' + value + '</b>' + (sub ? '<small>' + sub + '</small>' : '') + '</div>'; }
/* Amounts in more than one currency, one under the other: a tile is too narrow for them side by side. */
function moneyLines(parts, show) { return parts.length > 1 ? parts.map(function (p) { return '<i>' + show([p]) + '</i>'; }).join('') : parts.length ? show(parts) : '-'; }
function cashPane(oks) {
  var list = oks.map(cashOf), of = function (B) { return list.filter(function (x) { return x.B === B; })[0]; };
  var nowAll = nonZero(sumParts(list.map(function (c) { return c.now; }))), openN = list.reduce(function (a, c) { return a + c.open.filter(function (o) { return !o.old; }).length; }, 0);
  var shifts = list.reduce(function (a, c) { return a + c.shifts; }, 0), offN = list.reduce(function (a, c) { return a + c.off; }, 0);
  var diffAll = sumParts(list.map(function (c) { return c.diff; }));
  var band = '<section class="panel mkpi">' + kpiTile(t('cExpectedNow'), openN ? moneyLines(nowAll, moneyList) : '-', t('cDrawer') + ': ' + openN) +
    kpiTile(t('cShiftsN'), String(shifts), offN ? esc(t('cShiftsOff', offN)) : '') + kpiTile(t('cCounted'), moneyLines(nonZero(sumParts(list.map(function (c) { return c.counted; }))), moneyList)) +
    kpiTile(t('cDiff'), moneyLines(nonZero(diffAll), signedList)) + '</section>';
  var nowRows = multi.order.map(function (id) {
    var B = multi.br[id]; if (!B) return '';
    var c = of(B);
    if (!c) return '<tr class="off"><td><b>' + esc(B.name) + '</b><small>' + stateWord(B) + '</small></td><td class="na">-</td><td class="na">-</td></tr>';
    var who = c.open.length ? c.open.map(function (o) { return '<small>' + esc(t(o.old ? 'cTooOld' : 'cOpenSince', o.who || '-', whenStr(o.at))) + '</small>'; }).join('') : '<small>' + t('cClosed') + '</small>';
    var n = c.open.filter(function (o) { return !o.old; }).length;
    return '<tr><td><b>' + esc(B.name) + '</b>' + who + '</td><td>' + n + '</td><td>' + (n ? moneyList(nonZero(c.now)) : '-') + '</td></tr>';
  }).join('');
  var nowHtml = '<section class="panel"><div class="ph"><h2>' + t('cDrawersNow') + '</h2></div><div class="mwrap"><table class="mt"><thead><tr><th>' + t('mBranch') + '</th><th>' + t('cDrawer') + '</th><th>' + t('cExpectedNow') + '</th></tr></thead><tbody>' + nowRows +
    '<tr class="tot"><td>' + t('mTotal') + '</td><td>' + openN + '</td><td>' + (openN ? moneyList(nowAll) : '-') + '</td></tr></tbody></table></div></section>';
  var shiftRows = multi.order.map(function (id) {
    var B = multi.br[id]; if (!B) return '';
    var c = of(B);
    if (!c) return '<tr class="off"><td><b>' + esc(B.name) + '</b><small>' + stateWord(B) + '</small></td><td class="na" colspan="4">-</td></tr>';
    if (!c.shifts) return '<tr><td><b>' + esc(B.name) + '</b></td><td>0</td><td class="na">-</td><td class="na">-</td><td class="na">-</td></tr>';
    var short = c.diff.some(function (p) { return p.v < -0.009; });
    return '<tr><td><b>' + esc(B.name) + '</b></td><td>' + c.shifts + (c.off ? '<small>' + esc(t('cShiftsOff', c.off)) + '</small>' : '') + '</td><td>' + moneyList(nonZero(c.expected)) + '</td><td>' + moneyList(nonZero(c.counted)) + '</td>' +
      '<td class="' + (short ? 'out' : '') + '">' + signedList(nonZero(c.diff)) + '</td></tr>';
  }).join('');
  var shiftHtml = '<section class="panel"><div class="ph"><h2>' + t('cShifts') + '</h2></div><div class="mwrap"><table class="mt"><thead><tr><th>' + t('mBranch') + '</th><th>' + t('cShiftsN') + '</th><th>' + t('cExpected') + '</th><th>' + t('cCounted') + '</th><th>' + t('cDiff') + '</th></tr></thead><tbody>' + shiftRows +
    '<tr class="tot"><td>' + t('mTotal') + '</td><td>' + shifts + '</td><td>' + moneyList(nonZero(sumParts(list.map(function (c) { return c.expected; })))) + '</td><td>' + moneyList(nonZero(sumParts(list.map(function (c) { return c.counted; })))) + '</td><td>' + signedList(nonZero(diffAll)) + '</td></tr></tbody></table></div></section>';
  return band + nowHtml + shiftHtml + '<p class="muted mnote">' + t('cNote') + '</p>';
}
/* The pounds as the shops write them (their LBP currency's sign), so this tab and the cash tab agree. */
function lbpOf(oks) {
  for (var i = 0; i < oks.length; i++) { var c = liveOf(oks[i], 'Currencies').filter(function (e) { return text(e[1].Code) === 'LBP'; })[0]; if (c) return { code: 'LBP', notation: text(c[1].Notation) || t('vLbp') }; }
  return { code: 'LBP', notation: t('vLbp') };
}
function vatPane(oks) {
  var list = oks.map(vatOf), lbp = lbpOf(oks), L = function (n) { return money(Math.round(n), lbp); };
  var sum = function (k) { return list.reduce(function (a, v) { return a + v[k]; }, 0); };
  var net = function (n) { return L(Math.abs(n)) + '<small>' + (n >= 0 ? t('vPay') : t('vCredit')) + '</small>'; };
  var dateStr = function (d) { return d.toLocaleDateString(loc(), { day: 'numeric', month: 'short', year: 'numeric' }); };
  var totNet = sum('net');
  var band = '<section class="panel mkpi">' + kpiTile(t('vSales'), L(sum('out'))) + kpiTile(t('vPurch'), L(sum('purch'))) + kpiTile(t('vExp'), L(sum('exp'))) +
    kpiTile(t('vNet'), L(Math.abs(totNet)), totNet >= 0 ? t('vPay') : t('vCredit')) + '</section>';
  var rowsHtml = multi.order.map(function (id) {
    var B = multi.br[id]; if (!B) return '';
    var v = list.filter(function (x) { return x.B === B; })[0];
    if (!v) return '<tr class="off"><td><b>' + esc(B.name) + '</b><small>' + stateWord(B) + '</small></td><td class="na" colspan="5">-</td></tr>';
    var notes = (v.registered === false ? '<small>' + t('vNotReg') + '</small>' : '') + (v.missing ? '<small>' + esc(t('vMissing', v.missing)) + '</small>' : '');
    return '<tr><td><b>' + esc(B.name) + '</b>' + notes + '</td><td>' + L(v.out) + '</td><td>' + L(v.purch) + '</td><td>' + L(v.exp) + '</td><td>' + net(v.net) + '</td>' +
      '<td>' + (v.filed ? esc(dateStr(v.filed)) : '<span class="muted">' + t('vNotFiled') + '</span>') + '</td></tr>';
  }).join('');
  var table = '<section class="panel"><div class="mwrap"><table class="mt"><thead><tr><th>' + t('mBranch') + '</th><th>' + t('vSales') + '</th><th>' + t('vPurch') + '</th><th>' + t('vExp') + '</th><th>' + t('vNet') + '</th><th>' + t('vFiled') + '</th></tr></thead><tbody>' + rowsHtml +
    '<tr class="tot"><td>' + t('mTotal') + '</td><td>' + L(sum('out')) + '</td><td>' + L(sum('purch')) + '</td><td>' + L(sum('exp')) + '</td><td>' + net(totNet) + '</td><td></td></tr></tbody></table></div></section>';
  var forms = oks.map(vatFormOf), fsum = function (k) { return forms.reduce(function (a, x) { return a + x[k]; }, 0); };
  var boxes = ['b100', 'b130', 'b140', 'b200', 'b210'], heads = ['vB100', 'vB130', 'vB140', 'vB200', 'vB210'];
  var formRows = multi.order.map(function (id) {
    var B = multi.br[id]; if (!B) return '';
    var x = forms.filter(function (y) { return y.B === B; })[0];
    if (!x) return '<tr class="off"><td><b>' + esc(B.name) + '</b><small>' + stateWord(B) + '</small></td><td class="na" colspan="5">-</td></tr>';
    var notes = (x.today ? '<small>' + esc(t('vToday', x.today)) + '</small>' : '') + (x.without ? '<small>' + esc(t('vNoLbp', x.without)) + '</small>' : '');
    return '<tr><td><b>' + esc(B.name) + '</b>' + notes + '</td>' + boxes.map(function (k) { return '<td>' + L(x[k]) + '</td>'; }).join('') + '</tr>';
  }).join('');
  var formHtml = '<section class="panel"><div class="ph"><h2>' + t('vForm') + '</h2></div><div class="mwrap"><table class="mt"><thead><tr><th>' + t('mBranch') + '</th>' +
    heads.map(function (h) { return '<th>' + t(h) + '</th>'; }).join('') + '</tr></thead><tbody>' + formRows +
    '<tr class="tot"><td>' + t('mTotal') + '</td>' + boxes.map(function (k) { return '<td>' + L(fsum(k)) + '</td>'; }).join('') + '</tr></tbody></table></div></section>';
  return band + table + formHtml + '<p class="muted mnote">' + t('vNote') + '</p><p class="muted mnote">' + t('vFormNote') + '</p>';
}
function branchesView() {
  var r = multi.range || periodRange(), oks = okBranches();
  var per = [['today', 'pToday'], ['yesterday', 'pYesterday'], ['week', 'pWeek'], ['month', 'pMonth'], ['quarter', 'pQuarter'], ['custom', 'pCustom']].map(function (p) {
    return '<button type="button" data-mper="' + p[0] + '" aria-pressed="' + (multi.period === p[0]) + '">' + t(p[1]) + '</button>';
  }).join('');
  var dates = multi.period === 'custom' ? '<div class="mdates"><label>' + t('pFrom') + ' <input class="inp" type="date" id="mfrom" value="' + dayInput(r.from) + '" max="' + dayInput(new Date()) + '"></label>' +
    '<label>' + t('pTo') + ' <input class="inp" type="date" id="mto" value="' + dayInput(r.to) + '" max="' + dayInput(new Date()) + '"></label></div>' : '';
  var tabs = [['overview', 'tOverview'], ['receipts', 'tRcpts'], ['sold', 'tSold'], ['stock', 'tStock'], ['expiry', 'tExpiry'], ['cash', 'tCash'], ['vat', 'tVat']].map(function (p) {
    return '<button type="button" data-mtab="' + p[0] + '" aria-pressed="' + (multi.tab === p[0]) + '">' + t(p[1]) + '</button>';
  }).join('');
  var body = multi.tab === 'receipts' ? receiptsPane(oks) : multi.tab === 'sold' ? soldPane(oks) : multi.tab === 'stock' ? stockPane(oks) : multi.tab === 'expiry' ? expiryPane(oks) : multi.tab === 'cash' ? cashPane(oks) : multi.tab === 'vat' ? vatPane(oks) : overviewPane(oks);
  var inner = '<header class="head"><div><h1>' + t('branches') + '</h1><p>' + t('allSub') + '</p></div><div class="hacts"><button type="button" class="btn sm" id="mrfr">' + ic('refresh', 'sm') + t('refresh') + '</button></div></header>' +
    '<div class="tools"><div class="segf" role="group" aria-label="' + t('period') + '">' + per + '</div>' + dates + '</div>' +
    multiNotes() +
    '<div class="tools"><div class="segf" role="group" aria-label="' + t('branches') + '">' + tabs + '</div></div>' + body +
    '<p class="muted mnote">' + t('mNote') + '</p>';
  return shell('branches', inner);
}
function overviewPane(oks) {
  var sums = oks.map(sumsOf), sales = addUp(sums, function (s) { return s.sales; }), n = sums.reduce(function (a, s) { return a + s.n; }, 0);
  var exp = addUp(sums, function (s) { return s.exp; }), owed = addUp(sums, function (s) { return s.owed; });
  var avg = sales.length === 1 && n ? money(sales[0].v / n, sales[0].cur) : '-';
  var tile = function (label, value, sub) { return '<div><span>' + label + '</span><b class="num">' + value + '</b>' + (sub ? '<small>' + sub + '</small>' : '') + '</div>'; };
  var band = '<section class="panel mkpi">' + tile(t('mSales'), moneyList(sales), n === 1 ? t('nRcpt1') : t('nRcpt', n)) + tile(t('mAvg'), avg) + tile(t('mExpenses'), moneyList(exp)) + tile(t('mOwed'), moneyList(owed)) + '</section>';
  var rowsHtml = multi.order.map(function (id) {
    var B = multi.br[id]; if (!B) return '';
    var s = sums.filter(function (x) { return x.B === B; })[0];
    if (!s) return '<tr class="off"><td><b>' + esc(B.name) + '</b><small>' + (B.state === 'locked' ? t('mBranchCode') : B.state === 'loading' ? t('updating') : t('errGeneric')) + '</small></td><td>' + (B.me ? contactChip(B) : '') + '</td><td class="na" colspan="5">-</td></tr>';
    var others = Object.keys(s.other).map(function (k) { return qtyStr(s.other[k]) + ' ' + k; }).join(', ');
    return '<tr><td><b>' + esc(B.name) + '</b></td><td>' + contactChip(B) + '</td><td>' + money(s.sales, s.cur) + (others ? '<small>' + esc(t('mOther', others)) + '</small>' : '') + '</td><td>' + s.n + '</td>' +
      '<td>' + (s.n ? money(s.sales / s.n, s.cur) : '-') + '</td><td>' + money(s.exp, s.cur) + '</td><td>' + money(s.owed, s.cur) + '</td></tr>';
  }).join('');
  var total = '<tr class="tot"><td>' + t('mTotal') + '</td><td></td><td>' + moneyList(sales) + '</td><td>' + n + '</td><td>' + avg + '</td><td>' + moneyList(exp) + '</td><td>' + moneyList(owed) + '</td></tr>';
  return band + chartPanels(oks) + '<section class="panel"><div class="mwrap"><table class="mt"><thead><tr><th>' + t('mBranch') + '</th><th>' + t('mContact') + '</th><th>' + t('mSales') + '</th><th>' + t('mRcpts') + '</th><th>' + t('mAvg') + '</th><th>' + t('mExpenses') + '</th><th>' + t('mOwed') + '</th></tr></thead><tbody>' + rowsHtml + total + '</tbody></table></div></section>';
}
/* Sales over the period, stacked by branch: by hour for one day, by day up to 92 days, by week past that. The same receipts as the
   Sales tile (not void, in the period, in the branch's main currency), so the bars add up to it. */
function chartBuckets(r) {
  var days = Math.round((r.end - r.from) / 864e5), list = [], d, e;
  if (days <= 1) {
    for (var h = 0; h < 24; h++) { d = new Date(r.from); d.setHours(h); e = new Date(r.from); e.setHours(h + 1); list.push({ from: d, end: e, h: h }); }
    return { kind: 'hour', list: list };
  }
  var step = days > 92 ? 7 : 1;
  for (d = new Date(r.from); d < r.end; d = e) { e = new Date(d); e.setDate(e.getDate() + step); if (e > r.end) e = new Date(r.end); list.push({ from: new Date(d), end: e }); }
  return { kind: step === 7 ? 'week' : 'day', list: list };
}
function bucketOf(list, d) {
  var lo = 0, hi = list.length - 1;
  while (lo <= hi) { var m = (lo + hi) >> 1; if (d < list[m].from) hi = m - 1; else if (d >= list[m].end) lo = m + 1; else return m; }
  return -1;
}
/* One chart per main currency (one, unless branches keep their books in different ones). A branch keeps its colour by its place in
   the branch list; past eight branches the eighth onward share one "Other branches" bar. */
function salesSeries(oks) {
  var bk = chartBuckets(multi.range), groups = {}, order = [], many = multi.order.length > 8;
  oks.forEach(function (B) {
    var cur = curOf(B), k = cur.main.code || cur.main.notation, slot = multi.order.indexOf(B.id);
    var g = groups[k] || (groups[k] = { cur: cur.main, series: [] }); if (order.indexOf(k) < 0) order.push(k);
    var v = bk.list.map(function () { return 0; });
    liveOf(B, 'Receipts').forEach(function (e) {
      var r = e[1], d = utcDate(r.ReceiptDate); if (flag(r.IsVoid) || !inPeriod(d)) return;
      var i = bucketOf(bk.list, d); if (i > -1) v[i] += cur.toMain(toNum(r.TotalAmount), toInt(r.CurrencyId));
    });
    var other = many && slot >= 7, s = other ? g.series.filter(function (x) { return x.other; })[0] : null;
    if (s) s.v = s.v.map(function (x, i) { return x + v[i]; });
    else g.series.push({ name: other ? t('mOtherBr') : B.name, color: other ? 'var(--c3)' : 'var(--s' + (slot + 1) + ')', slot: other ? 99 : slot, other: other, v: v });
  });
  var list = bk.list, from = 0, to = list.length - 1;
  if (bk.kind === 'hour') { /* the shop's day, widened to any hour that sold */
    var hit = list.map(function (b, i) { return order.some(function (k) { return groups[k].series.some(function (s) { return s.v[i] > 0; }); }); });
    from = Math.min(8, hit.indexOf(true) < 0 ? 8 : hit.indexOf(true)); to = Math.max(20, hit.lastIndexOf(true));
  }
  return { kind: bk.kind, list: list.slice(from, to + 1), groups: order.map(function (k) {
    var g = groups[k]; g.series.sort(function (a, b) { return a.slot - b.slot; });
    g.series.forEach(function (s) { s.v = s.v.slice(from, to + 1); });
    g.total = g.series[0].v.map(function (x, i) { return g.series.reduce(function (a, s) { return a + s.v[i]; }, 0); });
    return g;
  }) };
}
/* The smallest round step (1, 2, 2.5 or 5 times a power of ten) that covers the tallest bar in at most five gridlines. */
function niceScale(max) {
  if (!(max > 0)) return { step: 1, n: 4 };
  for (var p = Math.pow(10, Math.floor(Math.log10(max / 5))); ; p *= 10) {
    var ms = [1, 2, 2.5, 5];
    for (var i = 0; i < ms.length; i++) { var step = ms[i] * p, n = Math.ceil(max / step - 1e-9); if (n <= 5) return { step: step, n: Math.max(n, 1) }; }
  }
}
function compactNum(v) { try { return new Intl.NumberFormat('en-US', { notation: 'compact', maximumFractionDigits: 1 }).format(v); } catch (e) { return Math.round(v).toLocaleString('en-US'); } }
function bucketTick(kind, b, i, n) {
  if (kind === 'hour') return (b.h < 10 ? '0' : '') + b.h;
  if (kind === 'day' && n <= 8) return '<i class="wd">' + esc(dated(b.from, { weekday: 'short' })) + '</i>' + b.from.getDate();
  return b.from.getDate() === 1 || i === 0 || kind === 'week' ? esc(dated(b.from, { day: 'numeric', month: 'short' })) : String(b.from.getDate());
}
function bucketName(kind, b) {
  if (kind === 'hour') { var two = function (h) { return (h < 10 ? '0' : '') + h + ':00'; }; return two(b.h) + '–' + two((b.h + 1) % 24); }
  var o = { weekday: 'short', day: 'numeric', month: 'short' };
  if (kind === 'day') return dated(b.from, o);
  var last = new Date(b.end); last.setDate(last.getDate() - 1);
  return dated(b.from, { day: 'numeric', month: 'short' }) + ' – ' + last.toLocaleDateString(loc(), { day: 'numeric', month: 'short' });
}
function chartPanels(oks) {
  if (!oks.length || !multi.range) return '';
  var S = salesSeries(oks), title = t(S.kind === 'hour' ? 'mByHour' : S.kind === 'week' ? 'mByWeek' : 'mByDay');
  multi.chart = S;
  return S.groups.map(function (g, gi) {
    var n = S.list.length, max = Math.max.apply(null, g.total.concat([0])), sc = niceScale(max), top = sc.step * sc.n, sum = g.total.reduce(function (a, x) { return a + x; }, 0);
    var ylab = '', grid = '';
    for (var k = 0; k <= sc.n; k++) { ylab += '<span style="bottom:' + (k / sc.n * 100) + '%">' + compactNum(sc.step * k) + '</span>'; grid += '<div class="gl" style="bottom:' + (k / sc.n * 100) + '%"></div>'; }
    /* Which bars get a date under them: every one up to 14, else the 1st, 8th, 15th and 22nd of each month (by day) or every few.
       "minor" ones are dropped on a phone. */
    var mark = function (b, i) {
      if (n <= 14) return n > 8 && i % 2 ? 'minor' : 'major';
      if (S.kind === 'day') { var d = b.from.getDate(); return d === 1 || d === 15 ? 'major' : d === 8 || d === 22 ? 'minor' : ''; }
      var st = Math.ceil(n / 12); return i % st ? '' : (i / st) % 2 ? 'minor' : 'major';
    }, cols = '', xl = '';
    S.list.forEach(function (b, i) {
      var tot = g.total[i], segs = g.series.map(function (s) { return s.v[i] > 0 ? '<i style="height:' + (s.v[i] / tot * 100) + '%;background:' + s.color + '"></i>' : ''; }).join('');
      cols += '<div class="col sc" tabindex="0" data-sc="' + gi + ':' + i + '" aria-label="' + esc(bucketName(S.kind, b) + ': ' + money(tot, g.cur)) + '">' + (tot > 0 ? '<div class="stk" style="height:' + (tot / top * 100) + '%">' + segs + '</div>' : '') + '</div>';
      var m = mark(b, i); xl += '<span' + (m === 'minor' ? ' class="minor"' : '') + '>' + (m ? bucketTick(S.kind, b, i, n) : '') + '</span>';
    });
    var best = -1; g.total.forEach(function (x, i) { if (x > 0 && (best < 0 || x > g.total[best])) best = i; });
    var head = '<div class="ph"><h2>' + title + (S.groups.length > 1 ? ' (' + esc(g.cur.notation) + ')' : '') + '</h2></div>' +
      (best > -1 ? '<p class="muted" style="font-size:13.5px">' + t(S.kind === 'hour' ? 'mBestHour' : S.kind === 'week' ? 'mBestWeek' : 'mBestDay', '<b>' + esc(bucketName(S.kind, S.list[best])) + '</b>', '<b class="num" dir="ltr">' + esc(money(g.total[best], g.cur)) + '</b>') + '</p>' : '<p class="empty">' + t('mNoSales') + '</p>');
    var legend = g.series.length > 1 ? '<div class="legend">' + g.series.map(function (s) { return '<span><i class="lg-bar" style="background:' + s.color + '"></i>' + esc(s.name) + '</span>'; }).join('') + '</div>' : '';
    var rows = S.list.map(function (b, i) { return g.total[i] > 0 ? '<tr><td>' + esc(bucketName(S.kind, b)) + '</td>' + (g.series.length > 1 ? g.series.map(function (s) { return '<td>' + (s.v[i] > 0 ? money(s.v[i], g.cur) : '-') + '</td>'; }).join('') : '') + '<td><b>' + money(g.total[i], g.cur) + '</b></td></tr>' : ''; }).join('');
    var many = g.series.length > 1, table = best < 0 ? '' : '<details class="mtv"><summary>' + t('mAsTable') + '</summary><div class="mwrap"><table class="mt"><thead><tr><th>' + t(S.kind === 'hour' ? 'mHour' : 'mDay') + '</th>' +
      (many ? g.series.map(function (s) { return '<th>' + esc(s.name) + '</th>'; }).join('') : '') + '<th>' + t(many ? 'mTotal' : 'mSales') + '</th></tr></thead><tbody>' + rows +
      '<tr class="tot"><td>' + t('mTotal') + '</td>' + (many ? g.series.map(function (s) { return '<td>' + money(s.v.reduce(function (a, x) { return a + x; }, 0), g.cur) + '</td>'; }).join('') : '') + '<td>' + money(sum, g.cur) + '</td></tr></tbody></table></div></details>';
    return '<section class="panel">' + head + (best < 0 ? '' :
      '<div class="chart schart" dir="ltr" role="img" aria-label="' + esc(title + ': ' + money(sum, g.cur)) + '"><div class="yax">' + ylab + '</div><div class="plot">' + grid +
      '<div class="cols" style="grid-template-columns:repeat(' + n + ',minmax(0,1fr))">' + cols + '</div><div class="mtip" hidden></div></div><div class="xl" style="grid-template-columns:repeat(' + n + ',minmax(0,1fr))">' + xl + '</div></div>' + legend) + table + '</section>';
  }).join('');
}
/* The figures of the bar under the pointer (or keyboard focus): its day, each branch that sold, and the total. */
function bindChart() {
  document.querySelectorAll('[data-sc]').forEach(function (c) {
    var show = function () {
      var S = multi.chart, p = c.dataset.sc.split(':'), g = S && S.groups[+p[0]], i = +p[1]; if (!g) return;
      var tip = c.closest('.plot').querySelector('.mtip');
      tip.innerHTML = '<b>' + esc(bucketName(S.kind, S.list[i])) + '</b>' + (g.series.length > 1 ? g.series.filter(function (s) { return s.v[i] > 0; }).map(function (s) {
        return '<span><i style="background:' + s.color + '"></i>' + esc(s.name) + '<em class="num">' + esc(money(s.v[i], g.cur)) + '</em></span>';
      }).join('') : '') + '<span class="mtt">' + t(g.series.length > 1 ? 'mTotal' : 'mSales') + '<em class="num">' + esc(money(g.total[i], g.cur)) + '</em></span>';
      tip.hidden = false;
      var plot = c.closest('.plot').getBoundingClientRect(), r = c.getBoundingClientRect(), w = tip.offsetWidth;
      var x = r.left - plot.left + r.width / 2 - w / 2; tip.style.left = Math.max(0, Math.min(plot.width - w, x)) + 'px';
    };
    var hide = function () { var tip = c.closest('.plot').querySelector('.mtip'); if (tip) tip.hidden = true; };
    c.addEventListener('pointerenter', show); c.addEventListener('focus', show);
    c.addEventListener('pointerleave', hide); c.addEventListener('blur', hide);
  });
}
function search(list, get) { var q = multi.q.trim().toLowerCase(); return q ? list.filter(function (x) { return get(x).toLowerCase().indexOf(q) > -1; }) : list; }
function moreFoot(shown, all) { return all > shown ? '<div class="lfoot"><p>' + t('shownOf', shown.toLocaleString('en-US'), all.toLocaleString('en-US')) + '</p><button type="button" class="btn sm" id="mmore">' + t('showMore') + '</button></div>' : ''; }
function findBox() { return '<div class="srch"><label class="sr" for="mq">' + t('find') + '</label>' + ic('search', 'sm') + '<input id="mq" type="search" placeholder="' + t('find') + '" value="' + esc(multi.q) + '" autocomplete="off"></div>'; }
function soldPane(oks) {
  var sm = soldMatrix(oks.map(sumsOf)), list = search(sm.list, function (m) { return m.name + ' ' + m.barcode; }), shown = list.slice(0, multi.show);
  var head = '<tr><th>' + t('cName') + '</th>' + oks.map(function (B) { return '<th>' + esc(B.name) + '</th>'; }).join('') + '<th>' + t('mQtySold') + '</th><th>' + t('mAmount') + '</th></tr>';
  var body = shown.map(function (m) {
    return '<tr><td><b>' + esc(m.name) + '</b><small class="mono">' + esc(m.barcode) + '</small></td>' + oks.map(function (B) { return m.at[B.id] ? '<td>' + qtyStr(m.at[B.id]) + '</td>' : '<td class="na">-</td>'; }).join('') +
      '<td><b>' + qtyStr(m.qty) + '</b></td><td>' + moneyList(m.parts) + '</td></tr>';
  }).join('');
  var loose = search(sm.loose, function (x) { return x.name + ' ' + x.branch; });
  var looseHtml = loose.length ? '<section class="panel"><div class="ph"><h2>' + t('mNoBarcode') + '</h2></div><p class="muted" style="font-size:14px">' + t('mNoBarcodeP') + '</p><div class="mwrap"><table class="mt"><thead><tr><th>' + t('cName') + '</th><th>' + t('mBranch') + '</th><th>' + t('mQtySold') + '</th><th>' + t('mAmount') + '</th></tr></thead><tbody>' +
    loose.slice(0, 200).map(function (x) { return '<tr><td>' + esc(x.name) + '</td><td>' + esc(x.branch) + '</td><td>' + qtyStr(x.qty) + '</td><td>' + money(x.amount, x.cur) + '</td></tr>'; }).join('') + '</tbody></table></div></section>' : '';
  return '<div class="tools">' + findBox() + '</div><section class="panel">' + (list.length ? '<div class="mwrap"><table class="mt"><thead>' + head + '</thead><tbody>' + body + '</tbody></table></div>' + moreFoot(shown.length, list.length) : '<p class="empty">' + (sm.list.length ? t('noMatch') : t('mNoSales')) + '</p>') + '</section>' + looseHtml;
}
function stockPane(oks) {
  var sm = stockMatrix(oks);
  var all = sm.list, lowN = all.filter(function (m) { return m.low; }).length, diffN = all.filter(function (m) { return m.priceDiff; }).length;
  var fc = [['all', t('all'), all.length], ['low', t('mLowOut'), lowN], ['diff', t('mPriceDiff'), diffN]].map(function (a) { return '<button type="button" class="fc" data-mkf="' + a[0] + '" aria-pressed="' + (multi.kf === a[0]) + '">' + a[1] + ' <em>' + a[2] + '</em></button>'; }).join('');
  var list = search(all.filter(function (m) { return multi.kf === 'all' || (multi.kf === 'low' && m.low) || (multi.kf === 'diff' && m.priceDiff); }), function (m) { return m.name + ' ' + m.barcode; });
  var shown = list.slice(0, multi.show);
  var head = '<tr><th>' + t('cName') + '</th>' + oks.map(function (B) { return '<th>' + esc(B.name) + '</th>'; }).join('') + '<th>' + t('mQtyTotal') + '</th></tr>';
  var body = shown.map(function (m) {
    return '<tr><td><b>' + esc(m.name) + '</b><small class="mono">' + esc(m.barcode) + '</small>' + (m.priceDiff ? chip('warn', 'alert', t('mPriceDiff')) : '') + '</td>' + oks.map(function (B) {
      var it = m.at[B.id];
      if (!it) return '<td class="na" title="' + esc(t('mNotThere')) + '">-</td>';
      return '<td class="' + (it.level === 0 ? 'out' : it.level === 1 ? 'lo' : '') + '">' + qtyStr(it.qty) + (it.unit ? ' ' + esc(it.unit) : '') + '<small>' + money(it.price, it.cur) + '</small></td>';
    }).join('') + '<td><b>' + qtyStr(m.qty) + (m.unit ? ' ' + esc(m.unit) : '') + '</b></td></tr>';
  }).join('');
  var loose = search(sm.loose, function (x) { return x.name + ' ' + x.branch; });
  var looseHtml = loose.length ? '<section class="panel"><div class="ph"><h2>' + t('mNoBarcode') + '</h2></div><p class="muted" style="font-size:14px">' + t('mNoBarcodeP') + '</p><div class="mwrap"><table class="mt"><thead><tr><th>' + t('cName') + '</th><th>' + t('mBranch') + '</th><th>' + t('cQty') + '</th><th>' + t('cPrice') + '</th></tr></thead><tbody>' +
    loose.slice(0, 200).map(function (x) { return '<tr><td>' + esc(x.name) + '</td><td>' + esc(x.branch) + '</td><td class="' + (x.it.level === 0 ? 'out' : x.it.level === 1 ? 'lo' : '') + '">' + qtyStr(x.it.qty) + '</td><td>' + money(x.it.price, x.it.cur) + '</td></tr>'; }).join('') + '</tbody></table></div>' + (loose.length > 200 ? '<p class="muted">' + t('shownOf', 200, loose.length.toLocaleString('en-US')) + '</p>' : '') + '</section>' : '';
  return '<div class="tools">' + findBox() + fc + '</div><section class="panel">' + (list.length ? '<div class="mwrap"><table class="mt"><thead>' + head + '</thead><tbody>' + body + '</tbody></table></div>' + moreFoot(shown.length, list.length) : '<p class="empty">' + t('noMatch') + '</p>') + '</section>' + looseHtml;
}
function expiryPane(oks) {
  var list = search(expiryList(oks), function (x) { return x.name + ' ' + x.barcode + ' ' + x.branch; }), shown = list.slice(0, multi.show);
  var body = shown.map(function (x) {
    var c = x.days < 0 ? chip('bad', 'alert', t('mExpired')) : x.days === 0 ? chip('bad', 'clock', t('mTodayExp')) : chip(x.days <= 7 ? 'warn' : 'mute', 'clock', t('mInDays', x.days));
    return '<tr><td><b>' + esc(x.name) + '</b><small class="mono">' + esc(x.barcode) + '</small></td><td>' + esc(x.branch) + '</td><td>' + esc(dated(x.when, { day: 'numeric', month: 'short', year: 'numeric' })) + '</td><td>' + c + '</td><td>' + qtyStr(x.qty) + (x.unit ? ' ' + esc(x.unit) : '') + '</td></tr>';
  }).join('');
  return '<div class="tools">' + findBox() + '</div><section class="panel"><p class="muted" style="font-size:14px;margin-bottom:8px">' + t('mExpiryP') + '</p>' + (list.length ? '<div class="mwrap"><table class="mt"><thead><tr><th>' + t('cName') + '</th><th>' + t('mBranch') + '</th><th>' + t('mExpires') + '</th><th></th><th>' + t('cQty') + '</th></tr></thead><tbody>' + body + '</tbody></table></div>' + moreFoot(shown.length, list.length) : '<p class="empty">' + t('mNoExpiry') + '</p>') + '</section>';
}
/* Every receipt of the period from every open branch, newest first, each named with its branch. Same look as the Sales page. */
function multiReceipts(oks) {
  var out = [];
  oks.forEach(function (B) {
    var cur = curOf(B), pm = B.rows.PaymentMethods || {};
    liveOf(B, 'Receipts').forEach(function (e) {
      var r = e[1], when = utcDate(r.ReceiptDate); if (!inPeriod(when)) return;
      var cid = toInt(r.CurrencyId), total = toNum(r.TotalAmount), m = pm[toInt(r.PaymentMethodId)];
      out.push({ key: B.id + ':' + e[0], B: B, id: e[0], branch: B.name, number: text(r.ReceiptNumber), when: when, total: total, discount: toNum(r.DiscountAmount),
        cur: cur.of(cid), main: cur.main, inMain: cur.toMain(total, cid), customer: text(r.CustomerName), pay: m ? text(m.Name) : '', isVoid: flag(r.IsVoid), voidReason: text(r.VoidReason) });
    });
  });
  return out.sort(function (a, b) { return b.when - a.when; });
}
function multiItems(s) {
  return linesOf(s.B, s.id).map(function (l) {
    var qty = toNum(l.Quantity), total = toNum(l.LineTotal), price = l.UnitPrice == null ? (qty ? total / qty : 0) : toNum(l.UnitPrice);
    return { name: text(l.ProductName), qty: qty, unit: text(l.Unit), price: price, total: total };
  });
}
function receiptsPane(oks) {
  var all = multiReceipts(oks), pays = [];
  all.forEach(function (s) { if (s.pay && pays.indexOf(s.pay) < 0) pays.push(s.pay); });
  if (multi.pf !== 'all' && pays.indexOf(multi.pf) < 0) multi.pf = 'all';
  var seg = ['all'].concat(pays).map(function (k) { return '<button type="button" data-mpf="' + esc(k) + '" aria-pressed="' + (multi.pf === k) + '">' + (k === 'all' ? t('all') : esc(k)) + '</button>'; }).join('');
  var list = search(all.filter(function (s) { return multi.pf === 'all' || s.pay === multi.pf; }), function (s) { return s.number + ' ' + s.customer + ' ' + s.branch; });
  var shown = list.slice(0, multi.show);

  // Day totals count the whole day (voids left out), not only the rows shown so far.
  var days = {};
  list.forEach(function (s) {
    var k = startOfDay(s.when).getTime(), d = days[k] || (days[k] = { n: 0, parts: [] });
    if (!s.isVoid) { d.n++; d.parts.push({ cur: s.main, v: s.inMain }); }
  });
  var wide = wideSales();
  if (wide && shown.length && !shown.some(function (s) { return s.key === multi.sel; })) multi.sel = shown[0].key;
  if (!wide) multi.sel = null;

  var body = '', lastDay = null;
  shown.forEach(function (s) {
    var day = startOfDay(s.when).getTime();
    if (day !== lastDay) {
      lastDay = day; var d = days[day];
      body += '<div class="dayh"><span class="dl">' + dayLabel(new Date(day)) + '</span><span class="dn num">' + (d.n === 1 ? t('nRcpt1') : t('nRcpt', d.n)) + '</span>' +
        '<span class="dt num">' + moneyList(addUp(d.parts, function (p) { return p.v; })) + '</span></div>';
    }
    body += '<button type="button" class="srow' + (s.isVoid ? ' void' : '') + (s.key === multi.sel ? ' sel' : '') + '" data-mrc="' + esc(s.key) + '"' + (s.key === multi.sel ? ' aria-current="true"' : '') + '>' +
      '<span class="c-time num">' + esc(timeStr(s.when)) + '</span>' +
      '<span class="c-who"><span class="c-id mono" dir="ltr">' + esc(s.number) + '</span><span class="c-cust"><b class="c-br">' + esc(s.branch) + '</b> · <span' + (s.customer ? '' : ' class="none"') + '>' + esc(s.customer || t('walkIn')) + '</span></span></span>' +
      '<span class="c-pay">' + (s.isVoid ? chip('bad', 'alert', t('voided')) : s.pay ? '<span class="pdot" data-p="' + pays.indexOf(s.pay) % 4 + '"></span>' + esc(s.pay) : '') + '</span>' +
      '<span class="c-tot num">' + money(s.total, s.cur) + '</span></button>';
  });
  var empty = !list.length ? '<p class="empty">' + (all.length ? t('noMatch') : t('mNoSales')) + '</p>' : '';
  var chosen = wide && multi.sel ? shown.filter(function (s) { return s.key === multi.sel; })[0] : null;
  var pane = wide ? '<aside class="rpane" aria-label="' + t('cId') + '">' + (chosen ? receiptCard(chosen, multiItems(chosen)) : '<div class="slip"><p class="muted">' + t('pickOne') + '</p></div>') + '</aside>' : '';
  return '<div class="tools"><div class="srch"><label class="sr" for="mq">' + t('find') + '</label>' + ic('search', 'sm') + '<input id="mq" type="search" placeholder="' + t('mFindRc') + '" value="' + esc(multi.q) + '" autocomplete="off"></div>' +
    '<div class="segf" role="group" aria-label="' + t('cPay') + '">' + seg + '</div></div>' +
    '<div class="split' + (wide ? ' two' : '') + '"><section class="panel ledger" aria-label="' + t('tRcpts') + '">' + body + empty + moreFoot(shown.length, list.length) + '</section>' + pane + '</div>';
}
function openMultiReceipt(key) {
  if (route() === 'branches' && wideSales()) { multi.sel = key; render(); return; }
  var s = multiReceipts(okBranches()).filter(function (x) { return x.key === key; })[0]; if (!s) return;
  var d = $('#dlg'); d.innerHTML = receiptCard(s, multiItems(s), true); d.dataset.sale = '';
  if (!d.open) d.showModal();
}
function bindBranches() {
  document.querySelectorAll('[data-mpf]').forEach(function (b) { b.onclick = function () { multi.pf = b.dataset.mpf; multi.show = 200; render(); }; });
  document.querySelectorAll('[data-mrc]').forEach(function (b) { b.onclick = function () { openMultiReceipt(b.dataset.mrc); }; });
  document.querySelectorAll('[data-mper]').forEach(function (b) { b.onclick = function () {
    multi.period = b.dataset.mper;
    if (multi.period === 'custom' && !multi.from) { var r = periodRange(); multi.from = r.from; multi.to = r.to; }
    multi.show = 200; loadAll();
  }; });
  ['mfrom', 'mto'].forEach(function (id) { var el = $('#' + id); if (el) el.onchange = function () {
    var a = fromInput($('#mfrom').value), b = fromInput($('#mto').value); if (!a || !b) return;
    if (a > b) { var x = a; a = b; b = x; }
    multi.from = a; multi.to = b; loadAll();
  }; });
  document.querySelectorAll('[data-mtab]').forEach(function (b) { b.onclick = function () { multi.tab = b.dataset.mtab; multi.show = 200; multi.order.forEach(function (id) { if (multi.br[id]) pump(multi.br[id]); }); render(); }; });
  document.querySelectorAll('[data-mkf]').forEach(function (b) { b.onclick = function () { multi.kf = b.dataset.mkf; multi.show = 200; render(); }; });
  document.querySelectorAll('[data-goto]').forEach(function (b) { b.onclick = function () { switchBranch(b.dataset.goto); }; });
  var q = $('#mq'); if (q) q.oninput = function () { multi.q = q.value; multi.show = 200; render(); };
  var mm = $('#mmore'); if (mm) mm.onclick = function () { multi.show += 200; render(); };
  bindChart();
  ['mrfr', 'mretry'].forEach(function (id) { var el = $('#' + id); if (el) el.onclick = function () { loadAll(true); }; });
}

/* ---------- router ---------- */
var SALES_STEP = 300; /* rows of the Sales list drawn at a time */
var state = { salesFilter: 'all', stockFilter: 'all', stockQ: '', salesQ: '', salesLook: 4, salesShow: SALES_STEP, salesMore: false, stockShow: 200, sel: null };
var APP_ROUTES = ['branches', 'today', 'sales', 'stock', 'changes', 'shop'];
function route() {
  var h = (location.hash || '').slice(1);
  if (!session) return 'signin';
  // A shop with no POS (no till has ever reached us) only has its online menu: that is where it goes.
  if (session.hasTill === false) return 'menu';
  // Not unlocked here yet: first a choice between the shop's data (needs the recovery code) and the menu (does not).
  if (!cryptoKey) return h === 'unlock' || !can(P.edit) ? 'unlock' : 'start';
  if (h === 'branches' && !multiBranch()) return 'today';
  return APP_ROUTES.indexOf(h) > -1 ? h : 'today';
}
var MENU_URL = '/owner/menu.html';
function go(r) { if (location.hash.slice(1) === r) render(); else location.hash = '#' + r; }

function topBar() {
  return '<div class="grp"></div><div class="grp"><div class="seg" role="group" aria-label="Language">' +
    '<button type="button" data-lang="en" aria-pressed="' + (lang === 'en') + '">EN</button>' +
    '<button type="button" data-lang="ar" aria-pressed="' + (lang === 'ar') + '" lang="ar">العربية</button></div>' +
    '<div class="seg"><button type="button" id="themeBtn" aria-pressed="' + isDark() + '">' + ic('moon', 'sm') + t('dark') + '</button></div></div>';
}

/* ---------- sign in ---------- */
function signinView() {
  var pts = ['lp1', 'lp2', 'lp3'].map(function (k) { return '<div class="nr">' + ic('check') + '<b>' + t(k) + '</b></div>'; }).join('');
  return '<div class="login"><section class="lf"><div class="lgrow">' + BRAND.logo + '<span class="chip info">' + t('online') + '</span></div>' +
    '<form id="lform" novalidate><h1>' + t('signTitle') + '</h1><p class="muted" style="margin-bottom:22px">' + t('signSub') + '</p>' +
    '<div class="fld"><label for="em">' + t('email') + '</label><input class="inp" id="em" type="text" dir="ltr" autocomplete="username" autocapitalize="off" spellcheck="false" aria-describedby="emerr"><div id="emerr" class="err" role="alert" hidden>' + ic('alert', 'sm') + t('errEmail') + '</div></div>' +
    '<div class="fld"><label for="pw">' + t('pass') + '</label><div class="pw"><input class="inp" id="pw" type="password" autocomplete="current-password" aria-describedby="pwerr"><button type="button" id="pwt" aria-controls="pw">' + t('show') + '</button></div><div id="pwerr" class="err" role="alert" hidden>' + ic('alert', 'sm') + t('errPass') + '</div></div>' +
    '<div id="formerr" class="err" role="alert" hidden style="margin-bottom:12px"></div>' +
    '<button class="btn pri" id="sbtn" type="submit">' + t('signBtn') + '</button></form>' +
    '<p class="foot">' + t('noOnline') + '</p></section>' +
    '<section class="lp"><h2>' + t('lpH') + '</h2><p class="lead">' + t('lpP') + '</p><div class="now">' + pts + '</div>' +
    '<p class="trust">' + ic('shield') + '<span>' + t('trust') + '</span></p></section></div>';
}
function bindSignin() {
  var em = $('#em'), pw = $('#pw');
  $('#pwt').onclick = function () { var s = pw.type === 'password'; pw.type = s ? 'text' : 'password'; this.textContent = s ? t('hide') : t('show'); };
  $('#lform').onsubmit = function (e) {
    e.preventDefault();
    var bad = false; $('#emerr').hidden = !!em.value.trim(); $('#pwerr').hidden = !!pw.value; em.toggleAttribute('aria-invalid', !em.value.trim()); pw.toggleAttribute('aria-invalid', !pw.value);
    if (!em.value.trim()) { em.focus(); bad = true; } else if (!pw.value) { pw.focus(); bad = true; }
    if (bad) return;
    var b = $('#sbtn'), fe = $('#formerr'); fe.hidden = true; b.disabled = true; b.textContent = t('signing') + '...';
    signInRequest(em.value.trim(), pw.value)
      .then(function (r) {
        session = r.session; save('coduo-owner', session);
        pendingPw = session.unlock === 'password' ? null : pw.value;
        return Promise.all([keepKeys(r), copyClear()]).then(function () { return r.key || keyGet(); });
      })
      .then(function (k) {
        if (session.hasTill === false) { location.replace(MENU_URL); return; }
        if (k) { cryptoKey = k; resetData(); refresh(); go('today'); } else go(can(P.edit) ? 'start' : 'unlock');
      })
      .catch(function (err) { fe.innerHTML = ic('alert', 'sm') + esc(explain(err)); fe.hidden = false; b.disabled = false; b.textContent = t('signBtn'); });
  };
}

/* Keeps the keys a sign-in opened in this browser: one per branch for an admin. */
function keepKeys(r) {
  var all = r.keys || {};
  return Promise.all(Object.keys(all).map(function (id) { return keyPut(all[id], id); })).then(function () { return r.key ? keyPut(r.key) : null; });
}

/* ---------- start: the shop's data or its online menu ---------- */
function startView() {
  var pick = function (href, icon, title, text) {
    return '<a class="pick" href="' + href + '">' + '<span class="pi">' + ic(icon) + '</span><span><b>' + title + '</b><small>' + text + '</small></span>' + ic('next', 'flip') + '</a>';
  };
  return '<div class="login"><section class="lf"><div class="lgrow">' + BRAND.logo + '<span class="chip info">' + t('online') + '</span></div>' +
    '<div><h1>' + t('startTitle') + '</h1><p class="muted" style="margin-bottom:22px">' + esc(t('startSub', session.clientName || '')) + '</p>' +
    '<div class="picks">' + pick('#unlock', 'key', t('startShop'), t(session.unlock === 'password' ? 'startShopPw' : 'startShopP')) + pick(MENU_URL, 'menu', t('startMenu'), t('startMenuP')) + '</div></div>' +
    '<p class="foot"><button type="button" class="linkbtn" id="sout">' + t('signout') + '</button></p></section>' +
    '<section class="lp"><h2>' + t('lpH') + '</h2><p class="lead">' + t('trust') + '</p></section></div>';
}

/* ---------- unlock ---------- */
/* A login made on the shop PC unlocks again with its password (signing in again); others, or anyone who asks, with the code. */
function withPassword() {
  return session && session.unlock === 'password' && !state.useCode && (!session.isAdmin || (session.keyed || []).indexOf(session.branch) > -1);
}
function unlockPwView() {
  return '<div class="login"><section class="lf"><div class="lgrow">' + BRAND.logo + '<span class="chip info">' + t('online') + '</span></div>' +
    '<form id="uform" novalidate><h1>' + t('unlockTitle') + '</h1><p class="muted" style="margin-bottom:22px;max-width:46ch">' + t('unlockPwSub') + '</p>' +
    '<div class="fld"><label for="upw">' + t('pass') + '</label><div class="pw"><input class="inp" id="upw" type="password" autocomplete="current-password" aria-describedby="cerr"><button type="button" id="upwt" aria-controls="upw">' + t('show') + '</button></div><div id="cerr" class="err" role="alert" hidden></div></div>' +
    '<button class="btn pri" id="ubtn" type="submit">' + t('unlockBtn') + '</button>' +
    '<p style="margin-top:14px"><button type="button" class="linkbtn" id="ucode">' + t('useCode') + '</button></p></form>' +
    '<p class="foot">' + (can(P.edit) ? '<a class="linkbtn" href="#start">' + t('startBack') + '</a> · ' : '') + '<button type="button" class="linkbtn" id="uout">' + t('signout') + '</button></p></section>' +
    '<section class="lp"><h2>' + t('lpH') + '</h2><p class="lead">' + t('trust') + '</p></section></div>';
}
function bindUnlockPw() {
  var pw = $('#upw'), err = $('#cerr'), b = $('#ubtn');
  $('#uout').onclick = function () { signOut(); };
  $('#ucode').onclick = function () { state.useCode = true; render(); };
  $('#upwt').onclick = function () { var sh = pw.type === 'password'; pw.type = sh ? 'text' : 'password'; this.textContent = sh ? t('hide') : t('show'); };
  function fail(msg) { err.innerHTML = ic('alert', 'sm') + esc(msg); err.hidden = false; pw.setAttribute('aria-invalid', 'true'); b.disabled = false; b.textContent = t('unlockBtn'); pw.focus(); }
  $('#uform').onsubmit = function (e) {
    e.preventDefault(); err.hidden = true; pw.removeAttribute('aria-invalid');
    if (!pw.value) return fail(t('errPass'));
    b.disabled = true; b.textContent = t('checkingPw') + '...';
    var old = session.token;
    signInRequest(session.signIn || '', pw.value).then(function (r) {
      session = r.session; save('coduo-owner', session);
      fetch(API + '/auth/logout', { method: 'POST', headers: { Authorization: 'Bearer ' + old } }).catch(function () {}); // the sign-in it replaces
      if (!r.key) { state.useCode = true; render(); var ce = $('#cerr'); if (ce) { ce.innerHTML = ic('alert', 'sm') + esc(t('errNeedsCode')); ce.hidden = false; } return; }
      cryptoKey = r.key; return keepKeys(r).then(function () { resetData(); refresh(); go('today'); });
    }).catch(function (e2) { fail(e2 instanceof ApiError && e2.status === 401 ? t('errPwWrong') : explain(e2)); });
  };
}
function unlockView() {
  var admin = session && session.isAdmin && session.branch;
  /* An admin whose password already opens branches, after a reload: it types it once more so this branch joins them. */
  var askPw = admin && session.unlock === 'password' && !adminWrap;
  return '<div class="login"><section class="lf"><div class="lgrow">' + BRAND.logo + '<span class="chip info">' + t('online') + '</span></div>' +
    '<form id="uform" novalidate><h1>' + (admin ? esc(t('unlockBranch', branchName(session.branch))) : t('unlockTitle')) + '</h1><p class="muted" style="margin-bottom:22px;max-width:46ch">' + t(admin ? 'branchSub' : 'unlockSub') + '</p>' +
    branchPicker('ubr') +
    '<div class="fld"><label for="code">' + t('code') + '</label><input class="inp mono" id="code" type="text" autocomplete="off" autocapitalize="characters" spellcheck="false" dir="ltr" aria-describedby="cerr chint"><p class="help" id="chint">' + t('hint') + '</p><div id="cerr" class="err" role="alert" hidden></div></div>' +
    (askPw ? '<div class="fld"><label for="bpw">' + t('branchPw') + '</label><input class="inp" id="bpw" type="password" autocomplete="current-password"><p class="help">' + t('branchPwHelp') + '</p></div>' : '') +
    '<button class="btn pri" id="ubtn" type="submit">' + t('unlockBtn') + '</button>' +
    (session && session.unlock === 'password' && !(admin && (session.keyed || []).indexOf(session.branch) < 0) ? '<p style="margin-top:14px"><button type="button" class="linkbtn" id="upwmode">' + t('usePw') + '</button></p>' : '') + '</form>' +
    '<p class="foot">' + (can(P.edit) ? '<a class="linkbtn" href="#start">' + t('startBack') + '</a> · ' : '') + '<button type="button" class="linkbtn" id="uout">' + t('signout') + '</button></p></section>' +
    '<section class="lp"><h2>' + t('lpH') + '</h2><p class="lead">' + t('trust') + '</p></section></div>';
}
function bindUnlock() {
  var code = $('#code'), err = $('#cerr');
  $('#uout').onclick = function () { signOut(); };
  var pwMode = $('#upwmode'); if (pwMode) pwMode.onclick = function () { state.useCode = false; render(); };
  var ubr = $('#ubr'); if (ubr) ubr.onchange = function () { switchBranch(ubr.value); };
  function fail(msg) { err.innerHTML = ic('alert', 'sm') + esc(msg); err.hidden = false; code.setAttribute('aria-invalid', 'true'); $('#ubtn').disabled = false; $('#ubtn').textContent = t('unlockBtn'); code.focus(); }
  $('#uform').onsubmit = function (e) {
    e.preventDefault(); err.hidden = true; code.removeAttribute('aria-invalid');
    var b = $('#ubtn'); b.disabled = true; b.textContent = t('unlocking') + '...';
    parseCode(code.value).then(function (bytes) {
      if (!bytes) return fail(t('errInvalid'));
      return importKey(bytes).then(function (k) {
        /* Check the key against the shop's own data before keeping it, so a wrong code is refused instead of showing blanks. */
        var tables = ['Currencies', 'Products', 'Customers', 'Receipts'], i = 0;
        function next() {
          if (i >= tables.length) return Promise.resolve('unverified');
          var table = tables[i++];
          return api('/rows?table=' + table + '&limit=1').then(function (p) {
            if (!p.rows || !p.rows.length) return next();
            return decryptRow(k, table, p.rows[0].id, p.rows[0].payload).then(function () { return 'ok'; }, function () { return 'wrong'; });
          }, function (e) { if (e instanceof ApiError && e.status === 403) return next(); throw e; });
        }
        return next().then(function (r) {
          if (r === 'wrong') return fail(t('errWrong'));
          var keep = Promise.resolve();
          if (r === 'ok') { /* only a key proven against the shop's rows */
            if (session.isAdmin && session.unlock === 'password') {
              var bp = $('#bpw');
              keep = addBranchKey(bytes, bp ? bp.value : '').then(function (kept) { if (kept === 'wrongpw') throw new ApiError(403, 'wrong_password', ''); });
            } else switchToPassword(bytes).then(function (ok) { if (ok && session && session.isAdmin) render(); }); /* the picker drops "needs its recovery code" */
          }
          return keep.then(function () {
            cryptoKey = k; return keyPut(k).then(function () { resetData(); refresh(); go('today'); });
          }, function () { fail(t('errPwWrong')); });
        });
      });
    }).catch(function (e2) { fail(explain(e2)); });
  };
}

/* ---------- app shell ---------- */
var NAV = [['branches', 'branches'], ['today', 'today'], ['sales', 'sales'], ['stock', 'stock'], ['changes', 'changes'], ['shop', 'tills']];
function shell(r, inner) {
  var nav = NAV.filter(function (n) { return (n[0] !== 'changes' || can(P.add) || can(P.edit)) && (n[0] !== 'branches' || multiBranch()); });
  var label = function (n) { return t(n[0]); };
  var rail = nav.map(function (n) { return '<a class="nav" href="#' + n[0] + '"' + (r === n[0] ? ' aria-current="page"' : '') + '>' + ic(n[1]) + label(n) + '</a>'; }).join('');
  /* The phone's tab bar has room for five: all branches is in the branch picker above it. */
  var tabs = nav.filter(function (n) { return n[0] !== 'branches'; }).map(function (n) { return '<a href="#' + n[0] + '"' + (r === n[0] ? ' aria-current="page"' : '') + '>' + ic(n[1]) + label(n) + '</a>'; }).join('');
  var name = session.clientName || '', initials = (session.displayName || name || '?').split(/\s+/).map(function (w) { return w[0]; }).join('').slice(0, 2).toUpperCase();
  return '<div class="mtop"><div class="brand">' + BRAND.mark + '<span><b>Coduo POS</b><small>' + esc(name) + '</small></span></div>' + branchPicker('mbrsel', true) + '<button type="button" id="mout" aria-label="' + t('signout') + '">' + ic('out') + '</button></div>' +
    '<div class="app"><aside class="rail"><div class="brand">' + BRAND.mark + '<span><b>Coduo POS</b><small>' + t('online') + '</small></span></div>' +
    branchPicker('brsel', true) +
    '<nav aria-label="Main" style="display:flex;flex-direction:column;gap:4px">' + rail + '</nav><div class="sp"></div>' +
    '<div class="me"><span class="av" aria-hidden="true">' + esc(initials) + '</span><span style="flex:1;min-width:0">' + esc(session.displayName || '') + '<small>' + esc(name) + '</small></span></div>' +
    '<button type="button" class="nav" id="rlock" style="background:none;border:0;width:100%;text-align:start;cursor:pointer">' + ic('key') + t('lock') + '</button>' +
    '<button type="button" class="nav" id="rout" style="background:none;border:0;width:100%;text-align:start;cursor:pointer">' + ic('out') + t('signout') + '</button></aside>' +
    '<section class="main" id="mainc" tabindex="-1">' + banner() + inner + '</section></div><nav class="tabbar" aria-label="Main">' + tabs + '</nav>';
}
function banner() {
  if (loadError) return '<div class="banner bad" role="alert">' + ic('alert') + '<span>' + esc(explain(loadError)) + '</span><button type="button" class="btn sm" id="retry">' + t('retry') + '</button></div>';
  if (busy) return '<div class="banner" role="status">' + ic('refresh') + '<span>' + t('updating') + '</span></div>';
  return '';
}
function copyChip() {
  if (!asOf) return chip('mute', 'clock', t('never'));
  var m = (new Date() - asOf) / 60000;
  return chip(m <= 15 ? 'good' : m <= 120 ? 'warn' : 'bad', m <= 15 ? 'check' : 'alert', t('copyAt', agoStr(asOf)));
}

/* Today */
function niceTop(max) {
  if (max <= 0) return 100;
  var step = max / 4, p = Math.pow(10, Math.floor(Math.log10(step))), m = [1, 2, 2.5, 5, 10].filter(function (x) { return x * p >= step; })[0];
  return m * p * 4;
}
function todayView() {
  var now = new Date(), rep = todayReport(now), cur = rep.cur.main, g = now.getHours() < 12 ? 'greetM' : now.getHours() < 18 ? 'greetA' : 'greetE';
  var maxV = 0; rep.series.forEach(function (s) { maxV = Math.max(maxV, s.today || 0, s.last); });
  var top = niceTop(maxV);
  var ticks = [0, 1, 2, 3, 4].map(function (i) { return top / 4 * i; });
  var ylab = '', grid = '';
  ticks.forEach(function (v) { ylab += '<span style="bottom:' + (v / top * 100) + '%">' + Math.round(v).toLocaleString('en-US') + '</span>'; grid += '<div class="gl" style="bottom:' + (v / top * 100) + '%"></div>'; });
  var n = rep.series.length, cols = '', xl = '';
  rep.series.forEach(function (s) {
    var cur2 = s.h === now.getHours();
    cols += '<div class="col">' + (s.today != null && s.today > 0 ? '<div class="bar' + (cur2 ? ' part' : '') + '" style="height:' + (s.today / top * 100) + '%"></div>' : '') +
      (s.last > 0 ? '<div class="tick' + (s.today == null ? ' fut' : '') + '" style="bottom:' + (s.last / top * 100) + '%"></div>' : '') + '</div>';
    xl += '<span>' + (s.h < 10 ? '0' : '') + s.h + '</span>';
  });
  var payTotal = rep.pay.reduce(function (a, p) { return a + p[1]; }, 0), colors = ['var(--c1)', 'var(--c2)', 'var(--c3)', 'var(--muted)'];
  var stack = rep.pay.map(function (p, i) { return '<i style="width:' + (p[1] / payTotal * 100) + '%;background:' + colors[Math.min(i, 3)] + '"></i>'; }).join('');
  var prow = rep.pay.map(function (p, i) { return '<div class="pr"><span class="sw" style="background:' + colors[Math.min(i, 3)] + '"></span><span class="nm">' + esc(p[0]) + '</span><span class="pc num">' + (p[1] / payTotal * 100).toFixed(1) + '%</span><span class="am num">' + money(p[1], cur) + '</span></div>'; }).join('');
  var rec = sales(5).map(function (s) { return '<button type="button" class="rrow" data-sale="' + s.id + '"><span class="tm num">' + (s.when ? timeStr(s.when) : '') + '</span><span class="id">' + esc(s.number) + '</span>' + (s.pay ? '<span class="chip mute">' + esc(s.pay) + '</span>' : '') + '<span class="tot num">' + money(s.total, s.cur) + '</span></button>'; }).join('');
  var stk = stockItems(), low = stk.filter(function (s) { return s.level === 1; }).length, outN = stk.filter(function (s) { return s.level === 0; }).length, db = debts(), fr = freshness(), att = '';
  if (fr.state !== 'ok') att += '<div class="ai"><span class="ico ' + (fr.state === 'off' ? 'bad' : 'warn') + '">' + ic('alert') + '</span><div class="tx"><b>' + (fr.seen ? t('shopQuiet', spanStr(fr.seen)) : t('never')) + '</b><p>' + t('shopQuietD') + '</p></div><a href="#shop">' + t('seeShop') + '</a></div>';
  if (low + outN > 0) att += '<div class="ai"><span class="ico warn">' + ic('stock') + '</span><div class="tx"><b>' + t('nLow', low + outN) + '</b><p>' + t('nLowD', low, outN) + '</p></div><a href="#stock">' + t('seeStock') + '</a></div>';
  if (db.n > 0) att += '<div class="ai"><span class="ico info">' + ic('users') + '</span><div class="tx"><b>' + t('nDebt', money(db.sum, db.cur)) + '</b><p>' + (db.n === 1 ? t('nDebtD1') : t('nDebtD', db.n)) + '</p></div></div>';
  if (!att) att = '<p class="muted">' + t('allGood') + '</p>';
  var delta = rep.pct == null ? '' : chip(rep.pct >= 0 ? 'good' : 'warn', rep.pct >= 0 ? 'up' : 'down', '‎' + (rep.pct >= 0 ? '+' : '') + rep.pct.toFixed(1) + '%');
  var others = rep.others.map(function (o) { return '<div class="lbp">+ ' + esc(o[1].toLocaleString('en-US', { maximumFractionDigits: 2 })) + ' ' + esc(o[0]) + '</div>'; }).join('');
  var lw = dayName(rep.lastWeek);
  var inner = '<header class="head"><div><h1>' + t(g) + (session.displayName ? ', ' + esc(session.displayName.split(' ')[0]) : '') + '</h1><p>' + dateStr(now) + '</p></div><div style="display:flex;gap:8px;flex-wrap:wrap;align-items:center">' + copyChip() + '<button type="button" class="btn sm" id="rfr">' + ic('refresh', 'sm') + t('refresh') + '</button></div></header>' +
    '<div class="g"><section class="panel s8" aria-labelledby="h-sales"><div class="ph"><h2 id="h-sales">' + t('salesToday') + '</h2>' + delta + '</div>' +
    '<div class="big">' + money(rep.total, cur) + '</div>' + others + (rep.pct == null ? '' : '<p class="muted" style="font-size:13.5px;margin-top:6px">' + t('vsLast', '<bdi dir="ltr">' + (rep.pct >= 0 ? '+' : '') + rep.pct.toFixed(1) + '%</bdi>', esc(lw)) + '</p>') +
    (rep.orders === 0 ? '<p class="empty">' + t('noSalesYet') + '</p>' : '') +
    '<div class="chart" dir="ltr" style="--n:' + n + '" role="img" aria-label="' + t('salesToday') + ': ' + esc(money(rep.total, cur)) + '"><div class="yax">' + ylab + '</div><div class="plot">' + grid + '<div class="cols" style="grid-template-columns:repeat(' + n + ',minmax(0,1fr))">' + cols + '</div></div><div class="xl" style="grid-template-columns:repeat(' + n + ',minmax(0,1fr))">' + xl + '</div></div>' +
    '<div class="legend"><span><i class="lg-bar"></i>' + t('legToday') + '</span><span><i class="lg-tick"></i>' + t('legLast', esc(lw)) + '</span></div></section>' +
    '<section class="panel s4" aria-labelledby="h-pay"><div class="ph"><h2 id="h-pay">' + t('payments') + '</h2></div>' + (rep.pay.length ? '<div class="stack">' + stack + '</div><div class="pay">' + prow + '</div>' : '<p class="muted">' + t('noSalesYet') + '</p>') +
    '<div class="kv"><div><b class="num">' + rep.orders + '</b><span>' + t('receipts') + '</span></div><div><b class="num">' + (rep.orders ? money(rep.total / rep.orders, cur) : '-') + '</b><span>' + t('avgBasket') + '</span></div></div></section>' +
    '<section class="panel s7" aria-labelledby="h-need"><div class="ph"><h2 id="h-need">' + t('needs') + '</h2></div><div class="att">' + att + '</div></section>' +
    '<section class="panel s5" aria-labelledby="h-rec"><div class="ph"><h2 id="h-rec">' + t('recent') + '</h2></div><div class="rl">' + (rec || '<p class="muted">' + t('noSalesYet') + '</p>') + '</div><a class="more" href="#sales">' + t('seeAll') + ic('arrow', 'sm') + '</a></section></div>';
  return shell('today', inner);
}

/* Sales */
var STRIP_DAYS = 14;
function salesFiltered() { return !!state.salesQ.trim() || state.salesFilter !== 'all'; }
function dayLabel(d) {
  var today = startOfDay(new Date()), y = new Date(today); y.setDate(y.getDate() - 1);
  var full = dated(d, { weekday: 'short', day: 'numeric', month: 'short' });
  if (sameDay(d, today)) return '<b>' + t('legToday') + '</b><span>' + esc(full) + '</span>';
  if (sameDay(d, y)) return '<b>' + t('yesterday') + '</b><span>' + esc(full) + '</span>';
  return '<b>' + esc(dayName(d)) + '</b><span>' + esc(dated(d, { day: 'numeric', month: 'short', year: d.getFullYear() === today.getFullYear() ? undefined : 'numeric' })) + '</span>';
}
function compact(n) { return n >= 1000 ? new Intl.NumberFormat('en-US', { notation: 'compact', maximumFractionDigits: 1 }).format(n) : Math.round(n).toLocaleString('en-US'); }
/* Wide screens show the list and the chosen receipt side by side; narrower ones open the receipt as a sheet. */
function wideSales() { return matchMedia('(min-width:1180px)').matches; }
function salesView() {
  var all = sales(), main = currencies().main;
  // The filter offers the shop's own payment methods (plus any a receipt names that is no longer on the list).
  var pays = live('PaymentMethods').map(function (e) { return text(e[1].Name); }).filter(Boolean);
  all.forEach(function (s) { if (s.pay && pays.indexOf(s.pay) < 0) pays.push(s.pay); });
  if (state.salesFilter !== 'all' && pays.indexOf(state.salesFilter) < 0) state.salesFilter = 'all';
  var seg = ['all'].concat(pays).map(function (k) { return '<button type="button" data-sf="' + esc(k) + '" aria-pressed="' + (state.salesFilter === k) + '">' + (k === 'all' ? t('all') : esc(k)) + '</button>'; }).join('');
  var q = state.salesQ.trim().toLowerCase();
  var list = all.filter(function (s) { return (state.salesFilter === 'all' || s.pay === state.salesFilter) && (!q || (s.number + ' ' + s.customer).toLowerCase().indexOf(q) > -1); });

  // One group per day, with the day's count and takings (voids left out), so the list reads like the till's own day reports.
  var groups = [], g = null;
  list.forEach(function (s) {
    var day = s.when ? startOfDay(s.when).getTime() : 0;
    if (!g || g.day !== day) { g = { day: day, items: [], total: 0, n: 0 }; groups.push(g); }
    g.items.push(s);
    if (!s.isVoid) { g.n++; if (s.cur.id === main.id || main.id == null) g.total += s.total; }
  });
  var lastPartial = function (i) { return i === groups.length - 1 && feed.hasMore; };

  var wide = wideSales();
  if (wide && list.length && !list.some(function (s) { return s.id === state.sel; })) state.sel = list[0].id;
  if (!wide) state.sel = null;

  // Takings by day: the newest fortnight held, oldest on the start side. A bar is also the way to that day in the list.
  var strip = groups.filter(function (gr) { return gr.day; }).slice(0, STRIP_DAYS).reverse(), top = 0;
  strip.forEach(function (gr) { top = Math.max(top, gr.total); });
  var bars = strip.map(function (gr) {
    var d = new Date(gr.day), now = sameDay(d, new Date()), part = lastPartial(groups.indexOf(gr));
    return '<button type="button" class="dbar' + (now ? ' now' : '') + (part ? ' part' : '') + '" data-day="' + gr.day + '" style="--h:' + (top ? gr.total / top : 0).toFixed(3) + '" aria-label="' + esc(d.toLocaleDateString(loc(), { weekday: 'long', day: 'numeric', month: 'long' }) + ': ' + money(gr.total, main)) + '">' +
      '<span class="v num">' + compact(gr.total) + '</span><span class="b"></span><span class="w">' + esc(now ? t('legToday') : d.toLocaleDateString(loc(), { weekday: 'short' })) + '</span><span class="n num">' + d.getDate() + '</span></button>';
  }).join('');
  // The period totals are of those same days. They leave out the oldest day held while it may still be missing receipts (unless it is the only one).
  var newest = groups[0], sum = 0, cnt = 0, days = 0;
  groups.slice(0, STRIP_DAYS).forEach(function (gr, i) { if (!lastPartial(i) || groups.length === 1) { sum += gr.total; cnt += gr.n; days++; } });
  var band = strip.length ? '<section class="panel band" aria-labelledby="h-days">' +
    '<div class="kpis"><div><span>' + (newest && sameDay(new Date(newest.day), new Date()) ? t('legToday') : esc(new Date(newest.day).toLocaleDateString(loc(), { weekday: 'long' }))) + '</span><b class="num">' + money(newest.total, main) + '</b><small>' + (newest.n === 1 ? t('nRcpt1') : t('nRcpt', newest.n)) + '</small></div>' +
    '<div><span>' + (days === 1 ? t('daysShown1') : t('daysShown', days)) + '</span><b class="num">' + money(sum, main) + '</b><small>' + (cnt === 1 ? t('nRcpt1') : t('nRcpt', cnt)) + '</small></div>' +
    '<div><span>' + t('avgBasket') + '</span><b class="num">' + (cnt ? money(sum / cnt, main) : '-') + '</b><small>' + esc(state.salesFilter === 'all' ? t('allPay') : state.salesFilter) + '</small></div></div>' +
    '<div class="dstrip" dir="ltr"><h2 id="h-days" class="sr">' + t('byDay') + '</h2>' + bars + '</div></section>' : '';

  var left = state.salesShow, hidden = list.length > left;
  var body = groups.map(function (gr, i) {
    if (left <= 0) return '';
    var items = gr.items.slice(0, left); left -= items.length;
    var head = '<div class="dayh" id="d-' + gr.day + '"><span class="dl">' + (gr.day ? dayLabel(new Date(gr.day)) : '<b>-</b>') + '</span>' +
      '<span class="dn num">' + (gr.n === 1 ? t('nRcpt1') : t('nRcpt', gr.n)) + '</span><span class="dt num">' + money(gr.total, main) + (lastPartial(i) ? ' <small>' + t('soFar') + '</small>' : '') + '</span></div>';
    return head + items.map(function (s) {
      return '<button type="button" class="srow' + (s.isVoid ? ' void' : '') + (s.id === state.sel ? ' sel' : '') + '" data-sale="' + s.id + '"' + (s.id === state.sel ? ' aria-current="true"' : '') + '>' +
        '<span class="c-time num">' + (s.when ? esc(timeStr(s.when)) : '') + '</span>' +
        '<span class="c-who"><span class="c-id mono" dir="ltr">' + esc(s.number) + '</span><span class="c-cust' + (s.customer ? '' : ' none') + '">' + esc(s.customer || t('walkIn')) + '</span></span>' +
        '<span class="c-pay">' + (s.isVoid ? chip('bad', 'alert', t('voided')) : s.pay ? '<span class="pdot" data-p="' + Math.max(0, pays.indexOf(s.pay)) % 4 + '"></span>' + esc(s.pay) : '') + '</span>' +
        '<span class="c-tot num">' + money(s.total, s.cur) + '</span></button>';
    }).join('');
  }).join('');

  var back = feed.oldest ? esc(feed.oldest.toLocaleDateString(loc(), { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' })) : '';
  var foot;
  if (denied.Receipts) foot = '<p>' + t('errMayNot') + '</p>';
  else if (hidden) foot = '<p>' + t('shownOf', state.salesShow.toLocaleString('en-US'), list.length.toLocaleString('en-US')) + '</p><button type="button" class="btn sm" id="older">' + t('showMore') + '</button>';
  else if (feed.loading) foot = '<p class="ld">' + ic('refresh', 'sm spin') + t('loadingOlder') + '</p>';
  else if (!feed.hasMore) foot = feed.started && all.length ? '<p>' + t('allHere') + '</p>' : '';
  else foot = '<p>' + (salesFiltered() ? t('lookedTo', back) : t('backTo', back)) + '</p><button type="button" class="btn sm" id="older">' + t(salesFiltered() ? 'lookMore' : 'older') + '</button>';

  var empty = !list.length && !feed.loading && !busy ? '<p class="empty">' + (all.length ? t('noMatch') : t('noReceipts')) + '</p>' : '';
  var chosen = wide && state.sel != null ? all.filter(function (s) { return s.id === state.sel; })[0] : null;
  var pane = wide ? '<aside class="rpane" aria-label="' + t('cId') + '">' + (chosen ? receiptCard(chosen, lines.done[chosen.id] ? itemsOf(chosen.id) : null) : '<div class="slip"><p class="muted">' + t('pickOne') + '</p></div>') + '</aside>' : '';

  state.salesMore = hidden;
  var inner = '<header class="head"><div><h1>' + t('sales') + '</h1><p>' + t('salesSub') + '</p></div><div class="hacts">' + copyChip() + '<button type="button" class="btn sm" id="rfr">' + ic('refresh', 'sm') + t('refresh') + '</button></div></header>' +
    band +
    '<div class="tools"><div class="srch"><label class="sr" for="sq">' + t('findSale') + '</label>' + ic('search', 'sm') + '<input id="sq" type="search" placeholder="' + t('findHint') + '" value="' + esc(state.salesQ) + '" autocomplete="off"></div>' +
    '<div class="segf" role="group" aria-label="' + t('cPay') + '">' + seg + '</div></div>' +
    '<div class="split' + (wide ? ' two' : '') + '"><section class="panel ledger" aria-label="' + t('sales') + '">' +
    body + empty + (foot ? '<div class="lfoot" id="more">' + foot + '</div>' : '') + '</section>' + pane + '</div>';
  return shell('sales', inner);
}
/* The chosen receipt in the side pane fetches its lines once, then draws again. */
function fillPane() {
  if (route() !== 'sales' || state.sel == null || lines.done[state.sel] || lines.busy === state.sel) return;
  var id = state.sel, L = lines; L.busy = id;
  linesFor(id).catch(function () { L.done[id] = true; }).then(function () { L.busy = null; if (state.sel === id && lines === L) render(); });
}
/* Older receipts: when the end of the list comes into view, or on the button. A search or filter reads a few pages on its own
   (so a match from last month still turns up), then waits for the button rather than walking the whole history unasked. */
function loadOlder() {
  if (state.salesMore) { state.salesShow += SALES_STEP; render(); return; }
  if (feed.loading || !feed.hasMore) return;
  state.salesShow += OLDER;
  var p = olderReceipts(); render();
  p.then(function () { render(); }, function (e) { loadError = e; render(); });
}
var seeEnd = null;
function watchEnd() {
  if (seeEnd) { seeEnd.disconnect(); seeEnd = null; }
  var end = $('#more'); if (!end || !('IntersectionObserver' in window) || route() !== 'sales' || (busy && !state.salesMore)) return;
  seeEnd = new IntersectionObserver(function (es) {
    if (!es[0].isIntersecting || (!state.salesMore && (feed.loading || !feed.hasMore))) return;
    if (!state.salesMore && salesFiltered()) { if (state.salesLook <= 0) return; state.salesLook--; }
    loadOlder();
  }, { rootMargin: '400px 0px' });
  seeEnd.observe(end);
}

/* Stock */
function stockView() {
  var all = stockItems(), low = all.filter(function (i) { return i.level === 1; }).length, out = all.filter(function (i) { return i.level === 0; }).length;
  var fc = [['all', t('all'), all.length], ['low', t('low'), low], ['out', t('out'), out]].map(function (a) { return '<button type="button" class="fc" data-kf="' + a[0] + '" aria-pressed="' + (state.stockFilter === a[0]) + '">' + a[1] + ' <em>' + a[2] + '</em></button>'; }).join('');
  var q = state.stockQ.toLowerCase();
  var matched = all.filter(function (it) { return (state.stockFilter === 'all' || (state.stockFilter === 'low' && it.level === 1) || (state.stockFilter === 'out' && it.level === 0)) && (!q || (it.name + ' ' + it.barcode).toLowerCase().indexOf(q) > -1); });
  var list = matched.slice(0, state.stockShow);
  // Drawing thousands of rows at once is what makes a long list slow; show them in steps.
  var more = matched.length > list.length ? '<div class="lfoot"><p>' + t('shownOf', list.length.toLocaleString('en-US'), matched.length.toLocaleString('en-US')) + '</p><button type="button" class="btn sm" id="kmore">' + t('showMore') + '</button></div>' : '';
  var rowsHtml = list.length ? list.map(function (it) {
    var st = it.level === 0 ? ['bad', 'alert', t('outS')] : it.level === 1 ? ['warn', 'alert', t('lowS')] : ['good', 'check', t('inStock')];
    var q2 = numbered(it.qty, 0, 3), m2 = it.min == null ? '-' : numbered(it.min, 0, 3);
    // Each row opens the item (details, and Edit / Adjust stock for a login allowed to change it).
    return '<button type="button" class="krow" data-prod="' + it.id + '"><span class="nm"><b>' + esc(it.name) + '</b><small class="mono">' + esc(it.barcode) + '</small><small class="m-only"> ' + q2 + ' / ' + t('min') + ' ' + m2 + ' &nbsp;' + money(it.price, it.cur) + '</small></span>' +
      '<span class="num r d-only">' + q2 + (it.unit ? ' ' + esc(it.unit) : '') + '</span><span class="num r d-only muted">' + m2 + '</span><span class="num r d-only">' + money(it.price, it.cur) + '</span><span class="d-only">' + chip(st[0], st[1], st[2]) + '</span>' +
      '<span class="m-only" style="justify-self:end">' + chip(st[0], st[1], st[2]) + '</span></button>';
  }).join('') : '<p class="empty">' + t('noMatch') + '</p>';
  var addBtn = canAddProduct() ? '<button type="button" class="btn sm pri" data-new="product">' + ic('plus', 'sm') + t('newProduct') + '</button>' : '';
  var inner = '<header class="head"><div><h1>' + t('stock') + '</h1><p>' + t('stockSub') + '</p></div><div class="hacts">' + copyChip() + addBtn + '</div></header>' +
    '<div class="tools"><div class="srch"><label class="sr" for="kq">' + t('find') + '</label>' + ic('search', 'sm') + '<input id="kq" type="search" placeholder="' + t('find') + '" value="' + esc(state.stockQ) + '" autocomplete="off"></div>' + fc + '</div>' +
    '<section class="panel tbl"><div class="kth k4"><span>' + t('cName') + '</span><span class="r">' + t('cQty') + '</span><span class="r">' + t('cMin') + '</span><span class="r">' + t('cPrice') + '</span><span></span></div>' + rowsHtml + more + '</section>';
  return shell('stock', inner);
}

/* Shop PC */
function shopView() {
  var fr = freshness(), m = me || {}, planName = { Active: 'sActive', Grace: 'sGrace', Expired: 'sExpired', Suspended: 'sSuspended', None: 'sNone' }[m.subscription] || 'sActive';
  var planChip = chip(m.subscription === 'Active' ? 'good' : m.subscription === 'Grace' ? 'warn' : 'bad', m.subscription === 'Active' ? 'check' : 'alert', t(planName));
  var contact = fr.state === 'ok' ? chip('good', 'check', t('contactOk')) : fr.state === 'late' ? chip('warn', 'clock', t('contactLate')) : chip('bad', 'alert', t('contactOff'));
  var inner = '<header class="head"><div><h1>' + t('shop') + '</h1><p>' + t('shopSub') + '</p></div></header><div class="g">' +
    '<section class="panel s8 till"><div class="th2"><h2>' + esc(m.siteName || session.siteName || t('shop')) + '</h2>' + contact + '</div>' +
    '<div class="meta"><span>' + t('lastContact') + ': <b class="num">' + (fr.seen ? esc(agoStr(fr.seen)) + ' (' + esc(timeStr(fr.seen)) + ')' : '-') + '</b></span><span>' + t('lastCopy') + ': <b class="num">' + (asOf ? esc(agoStr(asOf)) + ' (' + esc(timeStr(asOf)) + ')' : '-') + '</b></span></div></section>' +
    '<aside class="panel s4" style="align-self:start"><div class="ph"><h2>' + t('plan') + '</h2>' + planChip + '</div>' + (m.expiresAtUtc ? '<p>' + t('renews', esc(new Date(m.expiresAtUtc).toLocaleDateString(loc(), { day: 'numeric', month: 'long', year: 'numeric' }))) + '</p>' : '') + '<p class="muted" style="font-size:14px;margin-top:10px">' + t('planNote') + '</p></aside>' +
    (session.isAdmin && session.unlock === 'password' ? '<section class="panel s12"><div class="ph"><h2>' + t('myPwH') + '</h2></div><p class="muted" style="font-size:14px;max-width:60ch">' + t('myPwP') + '</p>' +
      '<form id="pwform" novalidate style="max-width:420px;margin-top:12px">' +
      '<div class="fld"><label for="pwc">' + t('curPw') + '</label><input class="inp" id="pwc" type="password" autocomplete="current-password"></div>' +
      '<div class="fld"><label for="pwn">' + t('newPw') + '</label><input class="inp" id="pwn" type="password" autocomplete="new-password" minlength="8"></div>' +
      '<div class="fld"><label for="pwn2">' + t('newPw2') + '</label><input class="inp" id="pwn2" type="password" autocomplete="new-password" minlength="8"></div>' +
      '<div id="pwerr2" class="err" role="alert" hidden style="margin-bottom:12px"></div><button class="btn" id="pwsave" type="submit">' + t('pwSave') + '</button></form></section>' : '') +
    (can(P.edit) ? '<section class="panel s12"><div class="ph"><h2>' + t('menuH') + '</h2></div><p class="muted" style="font-size:14px">' + t('menuP') + '</p><p style="margin-top:12px"><a class="btn" href="/owner/menu.html">' + t('menuOpen') + '</a></p></section>' : '') + '</div>';
  return shell('shop', inner);
}

/* receipt: drawn as the till's slip, in the side pane on wide screens and in a sheet otherwise */
function receiptCard(s, items, closable) {
  var cur = s.cur;
  var rows2 = items === null ? '<div class="sk"><i></i><i></i><i></i></div><p class="muted ldl">' + t('loadingItems') + '</p>'
    : items.length ? items.map(function (x) {
      return '<div class="ln"><div class="a">' + esc(x.name) + '<small class="num"><bdi dir="ltr">' + numbered(x.qty, 0, 3) + (x.unit ? ' ' + esc(x.unit) : '') + ' × ' + money(x.price, cur) + '</bdi></small></div><b class="num">' + money(x.total, cur) + '</b></div>';
    }).join('') : '<p class="muted">' + t('noItems') + '</p>';
  var when = s.when ? s.when.toLocaleString(loc(), { weekday: 'short', day: 'numeric', month: 'short', hour: 'numeric', minute: '2-digit' }) : '';
  var count = items && items.length ? items.reduce(function (a, x) { return a + x.qty; }, 0) : null;
  return '<div class="slip' + (s.isVoid ? ' void' : '') + '">' +
    '<div class="sh"><span class="k">' + t('cId') + '</span>' + (s.isVoid ? chip('bad', 'alert', t('voided')) : s.pay ? '<span class="chip mute">' + esc(s.pay) + '</span>' : '') + '</div>' +
    '<h2 id="dlg-t" class="mono" dir="ltr">' + esc(s.number) + '</h2>' +
    '<p class="sm2">' + esc(when) + (s.branch ? ' · <b>' + esc(s.branch) + '</b>' : '') + '</p>' +
    '<dl class="who"><div><dt>' + t('cCust') + '</dt><dd>' + esc(s.customer || t('walkIn')) + '</dd></div>' + (count != null ? '<div><dt>' + t('cItems') + '</dt><dd class="num">' + numbered(count, 0, 3) + '</dd></div>' : '') + '</dl>' +
    '<div class="lines">' + rows2 + '</div>' +
    (s.discount > 0 ? '<div class="ln disc"><div class="a">' + t('discount') + '</div><b class="num">-' + money(s.discount, cur) + '</b></div>' : '') +
    '<div class="tt"><span>' + t('rTotal') + '</span><span class="num">' + money(s.total, cur) + '</span></div>' +
    (s.isVoid && s.voidReason ? '<p class="vr">' + ic('alert', 'sm') + esc(s.voidReason) + '</p>' : '') +
    (closable ? '<div class="df"><button type="button" class="btn pri" data-close>' + t('close') + '</button></div>' : '') +
    '</div>';
}
function openSale(id) {
  // Wide Sales screen: the receipt opens in the side pane instead of on top of the list.
  if (route() === 'sales' && wideSales()) { state.sel = id; render(); fillPane(); return; }
  var s = sales().filter(function (x) { return x.id === id; })[0]; if (!s) return;
  var d = $('#dlg');
  function body(items) { d.innerHTML = receiptCard(s, items, true); }
  var ready = lines.done[id];
  body(ready ? itemsOf(id) : null);
  if (!d.open) d.showModal();
  d.dataset.sale = id;
  if (!ready) linesFor(id).then(function () { if (d.open && d.dataset.sale == id) body(itemsOf(id)); }, function () { if (d.open && d.dataset.sale == id) body([]); });
}

function itemsOf(receiptId) {
  return linesOf(store, receiptId).map(function (r) { return { name: text(r.ProductName), qty: toNum(r.Quantity), unit: text(r.Unit), price: toNum(r.UnitPrice), total: toNum(r.LineTotal) }; });
}

/* ---------- changes: the phone app's five, sealed to the shop ---------- */
var KINDS = {
  customer: { route: '/customers', type: 'customer.create', label: 'kCustomer' },
  supplier: { route: '/suppliers', type: 'supplier.create', label: 'kSupplier' },
  product: { route: '/products', type: 'product.create', label: 'kProduct' },
  productEdit: { route: '/product-edits', type: 'product.update', label: 'kEdit' },
  stock: { route: '/stock-changes', type: 'stock.adjust', label: 'kStock' }
};
function kindOf(type) { for (var k in KINDS) if (KINDS[k].type === type) return KINDS[k]; return null; }
/* The product form offers the shop's categories and suppliers, so (like the phone) it needs to be allowed to read both. */
function canAddProduct() { return can(P.add) && can(P.stock) && can(P.debts); }
function uuid() {
  if (crypto.randomUUID) return crypto.randomUUID();
  var b = crypto.getRandomValues(new Uint8Array(16)), h = ''; b[6] = (b[6] & 15) | 64; b[8] = (b[8] & 63) | 128;
  for (var i = 0; i < 16; i++) h += (b[i] + 256).toString(16).slice(1) + ([3, 5, 7, 9].indexOf(i) > -1 ? '-' : '');
  return h;
}
/* Sends one change: { enc: seal({ k, body }) } bound to the change type, with the idempotency key the form made when it opened,
   so pressing Send twice or retrying after a dropped connection can never create two of the same thing. */
function submitChange(kind, body, idem) {
  return seal(cryptoKey, 'command\n' + kind.type, { k: idem, body: body }).then(function (enc) { return call('POST', kind.route, { enc: enc }, idem); });
}
/* A change as the owner should see it: request (and the shop's answer) opened with the key; anything that will not open is marked hidden. */
function openChange(c) {
  var req = c.payload && typeof c.payload.enc === 'string', ans = c.data && typeof c.data.enc === 'string';
  if (!req && !ans) return Promise.resolve(c);
  var out = { id: c.id, type: c.type, status: c.status, requestedBy: c.requestedBy, createdAtUtc: c.createdAtUtc, completedAtUtc: c.completedAtUtc, code: c.code, message: c.message, data: c.data, payload: c.payload };
  var p1 = req ? openSealed(cryptoKey, 'command\n' + c.type, c.payload.enc).then(function (o) { out.payload = (o && o.body) || {}; }) : Promise.resolve();
  var p2 = ans ? openSealed(cryptoKey, 'result\n' + c.id, c.data.enc).then(function (o) { if (o.message) out.message = o.message; out.data = o.data || null; }) : Promise.resolve();
  return Promise.all([p1, p2]).then(function () { return out; }, function () { out.hidden = true; return out; });
}
var cmds = { list: null, error: null, busy: false, timer: null };
function loadChanges() {
  if (cmds.busy || !cryptoKey) return Promise.resolve();
  cmds.busy = true; clearTimeout(cmds.timer);
  return call('GET', '/commands?limit=50').then(function (list) { return Promise.all((list || []).map(openChange)); })
    .then(function (list) { cmds.list = list; cmds.error = null; }, function (e) { cmds.error = e; })
    .then(function () {
      cmds.busy = false;
      if (route() === 'changes') {
        renderKeepFocus();
        // Follow changes still on their way, so "Waiting for shop" turns into Done or Needs a fix by itself.
        if ((cmds.list || []).some(function (c) { return c.status === 'queued' || c.status === 'delivered'; })) cmds.timer = setTimeout(loadChanges, 8000);
      }
    });
}
function renderKeepFocus() { if ($('#dlg').open) return; render(); }

function nfmt(v) { return numbered(toNum(v), 0, 3); }
function changeTitle(c) {
  if (c.hidden) return t('hiddenC');
  var k = kindOf(c.type), p = c.payload || {};
  if (c.type === 'customer.create') return [text(p.firstName), text(p.lastName)].join(' ').trim() || t(k.label);
  if (c.type === 'supplier.create' || c.type === 'product.create') return text(p.name) || t(k.label);
  if (c.type === 'product.update' || c.type === 'stock.adjust') { var pr = rows.Products[p.productId]; return pr ? text(pr.Name) : t('product'); }
  return k ? t(k.label) : t('kOther');
}
function changeDetail(c) {
  if (c.hidden) return t('hiddenD');
  var p = c.payload || {}, bits = [];
  if (c.type === 'stock.adjust') bits.push(p.type === 'add' ? t('sAdd', nfmt(p.quantity)) : p.type === 'remove' ? t('sRemove', nfmt(p.quantity)) : t('sSet', nfmt(p.quantity)));
  if (c.type === 'product.update') {
    if (p.name != null) bits.push(t('sName', p.name));
    if (p.sellingPrice != null) bits.push(t('sPrice', nfmt(p.sellingPrice)));
    if (p.purchasePrice != null) bits.push(t('sCost', nfmt(p.purchasePrice)));
    if (p.minStockLevel != null) bits.push(t('sMin', nfmt(p.minStockLevel)));
    if (p.isActive != null) bits.push(p.isActive ? t('sOn') : t('sOff'));
  }
  if (p.reason) bits.push(p.reason);
  return bits.join(' · ');
}
function changesView() {
  var acts = (canAddProduct() ? '<button type="button" class="btn sm" data-new="product">' + ic('plus', 'sm') + t('newProduct') + '</button>' : '') +
    (can(P.add) ? '<button type="button" class="btn sm" data-new="customer">' + ic('plus', 'sm') + t('newCustomer') + '</button>' + (basic() ? '' : '<button type="button" class="btn sm" data-new="supplier">' + ic('plus', 'sm') + t('newSupplier') + '</button>') : '');
  var body;
  if (cmds.list === null && !cmds.error) body = '<p class="empty">' + t('updating') + '</p>';
  else if (cmds.error && cmds.list === null) body = '<div class="banner bad" role="alert" style="margin:12px">' + ic('alert') + '<span>' + t('cmdErr') + ' ' + esc(explain(cmds.error)) + '</span><button type="button" class="btn sm" id="cretry">' + t('retry') + '</button></div>';
  else if (!cmds.list.length) body = '<p class="empty">' + t('noChanges') + '</p>';
  else body = cmds.list.map(function (c) {
    var k = kindOf(c.type), st = c.status === 'applied' ? ['good', 'check', t('stDone')] : c.status === 'rejected' ? ['bad', 'alert', t('stFix')] : c.status === 'discarded' ? ['mute', 'clock', t('stGone')] : ['warn', 'clock', t('stWait')];
    var when = c.createdAtUtc ? new Date(c.createdAtUtc) : null, detail = changeDetail(c);
    return '<div class="crow"><div class="cm"><span class="ck">' + (k ? t(k.label) : t('kOther')) + (when ? ' · <span class="num">' + esc(agoStr(when)) + '</span>' : '') + (c.requestedBy ? ' · ' + esc(c.requestedBy) : '') + '</span>' +
      '<b>' + esc(changeTitle(c)) + '</b>' + (detail ? '<small>' + esc(detail) + '</small>' : '') +
      (c.status === 'rejected' && c.message ? '<small class="cbad">' + ic('alert', 'sm') + esc(c.message) + '</small>' : '') + '</div>' +
      '<div class="ca">' + chip(st[0], st[1], st[2]) + (c.status === 'queued' ? '<button type="button" class="btn sm" data-withdraw="' + esc(c.id) + '">' + t('withdraw') + '</button>' : '') + '</div></div>';
  }).join('');
  var inner = '<header class="head"><div><h1>' + t('changes') + '</h1><p>' + t('chSub') + '</p></div><div class="hacts">' + acts + '</div></header>' +
    '<section class="panel tbl">' + body + '</section>';
  return shell('changes', inner);
}

/* ---------- forms (in the dialog) ---------- */
/* Reads a number typed with a dot, a comma or the Arabic decimal sign, in Western or Arabic-Indic digits. */
function parseNum(s) {
  s = String(s == null ? '' : s).trim().replace(/[٠-٩]/g, function (d) { return String(d.charCodeAt(0) - 0x660); }).replace(/[۰-۹]/g, function (d) { return String(d.charCodeAt(0) - 0x6F0); }).replace(/[,٫]/g, '.');
  if (!s || !/^-?\d*\.?\d+$|^-?\d+\.$/.test(s)) return null;
  var n = Number(s); return isFinite(n) ? n : null;
}
function fld(id, label, o) {
  o = o || {};
  var attrs = o.num ? ' inputmode="decimal" dir="ltr"' : o.ltr ? ' dir="ltr"' : '';
  return '<div class="fld"><label for="' + id + '">' + label + '</label><input class="inp' + (o.mono ? ' mono' : '') + '" id="' + id + '" type="' + (o.type || 'text') + '"' + attrs +
    ' value="' + esc(o.value == null ? '' : o.value) + '" autocomplete="off"' + (o.cap ? ' autocapitalize="sentences"' : '') + ' aria-describedby="' + id + '-e' + (o.help ? ' ' + id + '-h' : '') + '">' +
    (o.help ? '<p class="help" id="' + id + '-h">' + o.help + '</p>' : '') + '<div class="err" id="' + id + '-e" role="alert" hidden></div></div>';
}
function sel(id, label, options, value, blank) {
  var opts = (blank != null ? '<option value="">' + esc(blank) + '</option>' : '') + options.map(function (o) { return '<option value="' + esc(o[0]) + '"' + (String(o[0]) === String(value) ? ' selected' : '') + '>' + esc(o[1]) + '</option>'; }).join('');
  return '<div class="fld"><label for="' + id + '">' + label + '</label><select class="inp" id="' + id + '" aria-describedby="' + id + '-e">' + opts + '</select><div class="err" id="' + id + '-e" role="alert" hidden></div></div>';
}
function pair(a, b) { return '<div class="fpair">' + a + b + '</div>'; }
function val(id) { var el = $('#' + id); return el ? el.value.trim() : ''; }
function orNull(id) { var v = val(id); return v ? v : null; }
/* Shows or clears one field's message; returns whether the field is fine. */
function check(id, msg) {
  var el = $('#' + id), e = $('#' + id + '-e'); if (!el) return true;
  if (msg) { e.innerHTML = ic('alert', 'sm') + esc(msg); e.hidden = false; el.setAttribute('aria-invalid', 'true'); } else { e.hidden = true; el.removeAttribute('aria-invalid'); }
  return !msg;
}
var UNITS = [['piece', 'uPiece'], ['kg', 'uKg'], ['liter', 'uLiter'], ['m²', 'uM2']];
function lookups() {
  var cats = live('ProductCategories').filter(function (e) { return flag(e[1].IsActive); }).map(function (e) { return [e[0], text(e[1].Name)]; })
    .sort(function (a, b) { return a[1].localeCompare(b[1]); });
  var sups = live('Suppliers').filter(function (e) { return flag(e[1].IsActive); }).sort(function (a, b) {
    var ao = a[1].OrderNumber == null, bo = b[1].OrderNumber == null; if (ao !== bo) return ao ? 1 : -1;
    return (toNum(a[1].OrderNumber) - toNum(b[1].OrderNumber)) || text(a[1].Name).localeCompare(text(b[1].Name));
  }).map(function (e) { return [e[0], text(e[1].Name)]; });
  var curs = live('Currencies').filter(function (e) { return flag(e[1].IsActive); }).sort(function (a, b) {
    return (flag(b[1].IsDefault) ? 1 : 0) - (flag(a[1].IsDefault) ? 1 : 0) || text(a[1].Name).localeCompare(text(b[1].Name));
  }).map(function (e) { return [e[0], text(e[1].Code) + (e[1].Notation ? ' (' + text(e[1].Notation) + ')' : '')]; });
  return { cats: cats, sups: sups, curs: curs };
}

/* One form in the dialog: the fields, a Send button, and what Send does. build() returns the body, or null after marking what is wrong. */
function openForm(title, fieldsHtml, kind, build, afterBind) {
  var d = $('#dlg'), idem = uuid(), sending = false;
  d.innerHTML = '<form id="cf" novalidate><div class="dh"><h2 id="dlg-t" style="font-size:19px">' + esc(title) + '</h2></div>' +
    '<div class="db">' + (canSeal() ? '' : '<div class="banner" role="status" style="margin:0 0 14px">' + ic('key') + '<span>' + t('needKey') + '</span><button type="button" class="btn sm" id="cfkey">' + t('reenter') + '</button></div>') +
    fieldsHtml + '<div id="cferr" class="err" role="alert" hidden style="margin-bottom:6px"></div></div>' +
    '<div class="df"><button type="button" class="btn" data-close>' + t('cancel') + '</button><button type="submit" class="btn pri" id="cfsend"' + (canSeal() ? '' : ' disabled') + '>' + t('send') + '</button></div></form>';
  if (!d.open) d.showModal();
  var kb = $('#cfkey'); if (kb) kb.onclick = function () { d.close(); lockData(); };
  if (afterBind) afterBind();
  // A field's message goes as soon as it is edited; Send checks everything again.
  d.querySelectorAll('.inp').forEach(function (el) {
    var clear = function () { check(el.id, null); $('#cferr').hidden = true; };
    el.addEventListener('input', clear); el.addEventListener('change', clear);
  });
  var first = d.querySelector('input,select'); if (first) first.focus();
  $('#cf').onsubmit = function (e) {
    e.preventDefault(); if (sending || !canSeal()) return;
    var fe = $('#cferr'); fe.hidden = true;
    var body = build(); if (!body) { var bad = d.querySelector('[aria-invalid="true"]'); if (bad) bad.focus(); return; }
    if (body.error) { fe.innerHTML = ic('alert', 'sm') + esc(body.error); fe.hidden = false; return; }
    var b = $('#cfsend'); sending = true; b.disabled = true; b.textContent = t('sending') + '...';
    submitChange(kind, body, idem).then(function () {
      d.close(); toast(t('sent'));
      loadChanges();
    }, function (err) {
      sending = false; b.disabled = false; b.textContent = t('send');
      fe.innerHTML = ic('alert', 'sm') + esc(explain(err)); fe.hidden = false;
    });
  };
}
function strip(o) { var r = {}; for (var k in o) if (o[k] != null) r[k] = o[k]; return r; }

function newCustomer() {
  openForm(t('newCustomer'), pair(fld('cfirst', t('fFirst'), { cap: true }), fld('clast', t('fLast'), { cap: true })) +
    fld('cphone', t('fPhoneC'), { type: 'tel', ltr: true }) + fld('cmail', t('fEmailO'), { type: 'email', ltr: true }) + fld('caddr', t('fAddrNote')), KINDS.customer, function () {
    var mail = val('cmail');
    var ok = [check('cfirst', val('cfirst').length >= 2 ? null : t('eMin2')), check('clast', val('clast').length >= 2 ? null : t('eMin2')),
      check('cmail', !mail || mail.indexOf('@') > -1 ? null : t('eEmail'))].every(Boolean);
    return ok ? strip({ firstName: val('cfirst'), lastName: val('clast'), phoneNumber: orNull('cphone'), email: orNull('cmail'), address: orNull('caddr') }) : null;
  });
}
function newSupplier() {
  var l = lookups();
  openForm(t('newSupplier'), fld('sname', t('fCompany'), { cap: true }) + fld('sphone', t('fPhone'), { type: 'tel', ltr: true }) + fld('smail', t('fEmailO'), { type: 'email', ltr: true }) +
    pair(fld('scity', t('fCity')), fld('saddr', t('fAddr'))) + sel('scur', t('fBills'), l.curs, l.curs.length ? l.curs[0][0] : '', l.curs.length ? null : t('choose')), KINDS.supplier, function () {
    var mail = val('smail');
    var ok = [check('sname', val('sname').length >= 2 ? null : t('eMin2')), check('smail', !mail || mail.indexOf('@') > -1 ? null : t('eEmail')),
      check('scur', val('scur') ? null : t('eCurrency'))].every(Boolean);
    return ok ? strip({ name: val('sname'), currencyId: +val('scur'), phone: orNull('sphone'), email: orNull('smail'), city: orNull('scity'), address: orNull('saddr') }) : null;
  });
}
function marginText(priceId, costId) {
  var p = parseNum(val(priceId)), c = parseNum(val(costId));
  if (p == null || c == null || p <= 0) return '';
  var gain = p - c; return t('margin', gain.toFixed(2), Math.round(gain / p * 100));
}
function newProduct() {
  var l = lookups(), nb = !basic();
  var hidden = function (id, v) { return '<input type="hidden" id="' + id + '" value="' + esc(String(v)) + '">'; };
  var defSup = l.sups.filter(function (x) { return String(x[0]) === '1'; })[0] || l.sups[0];
  var units = UNITS.map(function (u) { return [u[0], t(u[1])]; });
  openForm(t('newProduct'),
    fld('pname', t('fName'), { cap: true }) + fld('pbar', t('fBarcode'), { mono: true, ltr: true, help: t('fBarcodeH') }) +
    (nb ? pair(sel('pcat', t('fCategory'), l.cats, l.cats.length === 1 ? l.cats[0][0] : '', t('choose')), sel('psup', t('fSupplier'), l.sups, l.sups.length === 1 ? l.sups[0][0] : '', t('choose')))
      : sel('pcat', t('fCategory'), l.cats, l.cats.length === 1 ? l.cats[0][0] : '', t('choose')) + hidden('psup', defSup ? defSup[0] : '')) +
    pair(fld('pprice', t('fPrice'), { num: true }), fld('pcost', t('fCost'), { num: true })) + '<p class="help fmargin" id="pmargin"></p>' +
    pair(fld('pstock', t('fStock'), { num: true, value: '0' }), fld('pmin', t('fMin'), { num: true, value: '0' })) +
    sel('punit', t('fUnit'), units, '', t('notSet')), KINDS.product, function () {
    var price = parseNum(val('pprice')), cost = parseNum(val('pcost')), stock = parseNum(val('pstock') || '0'), min = parseNum(val('pmin') || '0');
    var ok = [check('pname', val('pname').length >= 2 ? null : t('eMin2')), check('pbar', val('pbar') ? null : t('eBarcode')),
      check('pcat', val('pcat') ? null : t('eChoose')), check('psup', val('psup') ? null : t('eChoose')),
      check('pprice', price != null && price > 0 ? null : t('eAmount')), check('pcost', cost != null && cost > 0 ? null : t('eAmount')),
      check('pstock', stock != null && stock >= 0 ? null : t('eQty')), check('pmin', min != null && min >= 0 ? null : t('eQty'))].every(Boolean);
    return ok ? strip({ name: val('pname'), barcode: val('pbar'), categoryId: +val('pcat'), supplierId: +val('psup'), purchasePrice: cost, sellingPrice: price,
      stockQuantity: stock, minStockLevel: min, unit: orNull('punit'), isActive: true }) : null;
  }, function () {
    function upd() { $('#pmargin').textContent = marginText('pprice', 'pcost'); }
    $('#pprice').oninput = upd; $('#pcost').oninput = upd;
  });
}
function productRow(id) { var r = rows.Products[id]; return r && !flag(r.IsDeleted) ? r : null; }
function editProduct(id) {
  var r = productRow(id); if (!r) return;
  var was = { name: text(r.Name), price: toNum(r.SellingPrice), cost: r.CostPrice == null ? null : toNum(r.CostPrice), min: r.MinimumStock == null ? null : toNum(r.MinimumStock), active: flag(r.IsActive) };
  var showCost = can(P.financials);
  openForm(t('editProduct'), fld('ename', t('fName'), { value: was.name, cap: true }) +
    (showCost ? pair(fld('eprice', t('fPrice'), { num: true, value: nfmt(was.price).replace(/,/g, '') }), fld('ecost', t('fCost'), { num: true, value: was.cost == null ? '' : nfmt(was.cost).replace(/,/g, '') }))
      : fld('eprice', t('fPrice'), { num: true, value: nfmt(was.price).replace(/,/g, '') })) +
    fld('emin', t('fMin'), { num: true, value: was.min == null ? '' : nfmt(was.min).replace(/,/g, '') }) +
    '<label class="tgl"><input type="checkbox" id="eon"' + (was.active ? ' checked' : '') + '><span><b>' + t('fOnSale') + '</b><small>' + t('fOnSaleH') + '</small></span></label>' +
    '<p class="help" style="margin-top:12px">' + t('stockNote') + '</p>', KINDS.productEdit, function () {
    var name = val('ename'), price = parseNum(val('eprice')), cost = showCost && val('ecost') ? parseNum(val('ecost')) : null, min = val('emin') ? parseNum(val('emin')) : null, on = $('#eon').checked;
    var ok = [check('ename', name.length >= 2 ? null : t('eMin2')), check('eprice', price != null && price > 0 ? null : t('eAmount')),
      showCost ? check('ecost', !val('ecost') || (cost != null && cost > 0) ? null : t('eAmount')) : true,
      check('emin', !val('emin') || (min != null && min >= 0) ? null : t('eQty'))].every(Boolean);
    if (!ok) return null;
    var body = { productId: id };
    if (name !== was.name) body.name = name;
    if (price !== was.price) body.sellingPrice = price;
    if (cost != null && cost !== was.cost) body.purchasePrice = cost;
    if (min != null && min !== was.min) body.minStockLevel = min;
    if (on !== was.active) body.isActive = on;
    return Object.keys(body).length > 1 ? body : { error: t('eNothing') };
  });
}
function adjustStock(id) {
  var r = productRow(id); if (!r) return;
  var now = toNum(r.StockQuantity), unit = text(r.Unit), mode = 'add';
  openForm(t('adjust'), '<p style="margin:0 0 4px;font-weight:600">' + esc(text(r.Name)) + '</p><p class="help" style="margin:0 0 14px">' + t('nowIn', nfmt(now) + (unit ? ' ' + esc(unit) : '')) + '</p>' +
    '<div class="seg" role="group" aria-label="' + t('adjust') + '" style="margin-bottom:14px"><button type="button" data-mode="add" aria-pressed="true">' + t('mAdd') + '</button><button type="button" data-mode="remove" aria-pressed="false">' + t('mRemove') + '</button><button type="button" data-mode="set" aria-pressed="false">' + t('mCount') + '</button></div>' +
    fld('aqty', t('fQty'), { num: true }) + '<p class="help" id="aafter" style="margin:-8px 0 14px"></p>' + fld('areason', t('fReason')), KINDS.stock, function () {
    var q = parseNum(val('aqty'));
    var ok = check('aqty', q == null ? (mode === 'set' ? t('eQty') : t('eQtyPos')) : mode === 'set' ? (q >= 0 ? null : t('eQty')) : (q > 0 ? null : t('eQtyPos')));
    return ok ? strip({ productId: id, type: mode, quantity: q, reason: orNull('areason') }) : null;
  }, function () {
    function upd() {
      var q = parseNum(val('aqty')), after = q == null ? null : mode === 'add' ? now + q : mode === 'remove' ? now - q : q;
      $('#aafter').textContent = after == null ? '' : t('after', nfmt(after) + (unit ? ' ' + unit : ''));
      $('label[for="aqty"]').textContent = mode === 'set' ? t('fCounted') : t('fQty');
    }
    document.querySelectorAll('#dlg [data-mode]').forEach(function (b) {
      b.onclick = function () { mode = b.dataset.mode; document.querySelectorAll('#dlg [data-mode]').forEach(function (x) { x.setAttribute('aria-pressed', String(x === b)); }); upd(); };
    });
    $('#aqty').oninput = upd;
  });
}
/* The item window from the Stock list: the facts, and the two changes a login allowed to edit may send. */
function openProduct(id) {
  var r = productRow(id); if (!r) return;
  var cur = currencies().of(toInt(r.CurrencyId)), q = toNum(r.StockQuantity), unit = text(r.Unit);
  var fact = function (k, v) { return '<div class="ln"><div class="a muted">' + k + '</div><b class="num" style="font-weight:500">' + v + '</b></div>'; };
  var d = $('#dlg');
  d.innerHTML = '<div class="dh"><div><h2 id="dlg-t" style="font-size:19px">' + esc(text(r.Name)) + '</h2><p class="muted mono" style="font-size:13.5px;margin-top:2px">' + esc(text(r.Barcode)) + '</p></div>' +
    (flag(r.IsActive) ? '' : chip('mute', 'clock', t('sOff'))) + '</div>' +
    '<div class="db">' + fact(t('pQty'), nfmt(q) + (unit ? ' ' + esc(unit) : '')) + fact(t('pMin'), r.MinimumStock == null ? '-' : nfmt(r.MinimumStock)) + fact(t('pPrice'), money(toNum(r.SellingPrice), cur)) +
    (can(P.financials) && r.CostPrice != null ? fact(t('pCost'), money(toNum(r.CostPrice), cur)) : '') + '</div>' +
    '<div class="df"><button type="button" class="btn" data-close>' + t('close') + '</button>' +
    (can(P.edit) ? '<button type="button" class="btn" id="pdedit">' + ic('edit', 'sm') + t('editProduct') + '</button>' + '<button type="button" class="btn pri" id="pdadj">' + ic('stock', 'sm') + t('adjust') + '</button>' : '') + '</div>';
  if (!d.open) d.showModal();
  var e1 = $('#pdedit'); if (e1) e1.onclick = function () { editProduct(id); };
  var e2 = $('#pdadj'); if (e2) e2.onclick = function () { adjustStock(id); };
}
function withdraw(id, btn) {
  btn.disabled = true;
  call('DELETE', '/commands/' + encodeURIComponent(id)).then(function () { toast(t('withdrawnT')); loadChanges(); }, function (e) { btn.disabled = false; toast(explain(e)); loadChanges(); });
}

/* ---------- render ---------- */
function render() {
  var r = route();
  // Data arriving while someone types in a search box must not take the cursor away.
  var fa = document.activeElement, fid = fa && (fa.id === 'sq' || fa.id === 'kq' || fa.id === 'mq') ? fa.id : null, pos = fid ? fa.selectionStart : 0;
  if (r === 'menu') { location.replace(MENU_URL); return; }
  if (APP_ROUTES.indexOf(r) > -1 && store.key && !store.loaded) { var waiting = store; store.ready.then(function () { if (store === waiting && cryptoKey) render(); }); return; }
  document.documentElement.lang = lang; document.documentElement.dir = lang === 'ar' ? 'rtl' : 'ltr';
  $('#topbar').innerHTML = topBar();
  var lg = $('#login'), ap = $('#app');
  var isApp = APP_ROUTES.indexOf(r) > -1;
  lg.hidden = isApp; ap.hidden = !isApp;
  document.body.classList.toggle('in-app', isApp);
  if (r === 'signin') { lg.innerHTML = signinView(); bindSignin(); }
  else if (r === 'unlock') { if (withPassword()) { lg.innerHTML = unlockPwView(); bindUnlockPw(); } else { lg.innerHTML = unlockView(); bindUnlock(); } }
  else if (r === 'start') { lg.innerHTML = startView(); $('#sout').onclick = function () { signOut(); }; }
  else {
    if (r === 'branches' && multi.loadedFor !== periodRange().key) { loadAll(); return; } /* it draws again itself */
    ap.innerHTML = ({ branches: branchesView, today: todayView, sales: salesView, stock: stockView, changes: changesView, shop: shopView })[r]();
  }
  bind();
  if (fid) { var n = $('#' + fid); if (n) { n.focus(); try { n.setSelectionRange(pos, pos); } catch (e) {} } }
  watchEnd(); fillPane();
}
function bind() {
  document.querySelectorAll('[data-lang]').forEach(function (b) { b.onclick = function () { lang = b.dataset.lang; try { localStorage.setItem('coduo-lang', lang); } catch (e) {} render(); }; });
  var tb = $('#themeBtn'); if (tb) tb.onclick = function () { var root = document.documentElement; root.dataset.theme = isDark() ? 'light' : 'dark'; render(); };
  ['mout', 'rout'].forEach(function (id) { var b = $('#' + id); if (b) b.onclick = function () { signOut(); }; });
  var lk = $('#rlock'); if (lk) lk.onclick = function () { lockData(true); };
  ['brsel', 'mbrsel'].forEach(function (id) { var s = $('#' + id); if (s) s.onchange = function () { switchBranch(s.value); }; });
  var pf = $('#pwform'); if (pf) pf.onsubmit = function (e) {
    e.preventDefault();
    var cur = $('#pwc').value, n1 = $('#pwn').value, n2 = $('#pwn2').value, err = $('#pwerr2'), b = $('#pwsave');
    function fail(msg) { err.innerHTML = ic('alert', 'sm') + esc(msg); err.hidden = false; b.disabled = false; }
    err.hidden = true;
    if (!cur) return fail(t('errPass'));
    if (n1.length < 8) return fail(t('errPwShort'));
    if (n1 !== n2) return fail(t('errPwMatch'));
    b.disabled = true;
    changeAdminPassword(cur, n1).then(function () { pf.reset(); b.disabled = false; toast(t('pwChanged')); },
      function (e2) { fail(e2 instanceof ApiError && e2.code === 'wrong_password' ? t('errPwWrong') : explain(e2)); });
  };
  var rf = $('#rfr'); if (rf) rf.onclick = function () { refresh(); };
  var rt = $('#retry'); if (rt) rt.onclick = function () { refresh(); };
  document.querySelectorAll('[data-sale]').forEach(function (b) { b.onclick = function () { openSale(+b.dataset.sale); }; });
  document.querySelectorAll('[data-sf]').forEach(function (b) { b.onclick = function () { state.salesFilter = b.dataset.sf; state.salesLook = 4; state.salesShow = SALES_STEP; render(); }; });
  document.querySelectorAll('[data-kf]').forEach(function (b) { b.onclick = function () { state.stockFilter = b.dataset.kf; state.stockShow = 200; render(); }; });
  function wire(id, key) { var q = $('#' + id); if (q) q.oninput = function () { state[key] = q.value; state.salesLook = 4; state.salesShow = SALES_STEP; state.stockShow = 200; render(); }; }
  wire('sq', 'salesQ'); wire('kq', 'stockQ');
  var ol = $('#older'); if (ol) ol.onclick = function () { state.salesLook = 4; loadOlder(); };
  document.querySelectorAll('[data-day]').forEach(function (b) { b.onclick = function () {
    // A day further down than the list was drawn: draw down to it first.
    var h, id = 'd-' + b.dataset.day; while (!(h = document.getElementById(id)) && state.salesMore) { state.salesShow += SALES_STEP; render(); }
    if (h) h.scrollIntoView({ behavior: matchMedia('(prefers-reduced-motion:reduce)').matches ? 'auto' : 'smooth', block: 'start' }); }; });
  // A narrow screen shows the newest days first; where someone scrolled the bars to stays put when the page draws again.
  var ds = document.querySelector('.dstrip');
  if (ds) { ds.scrollLeft = state.stripLeft == null ? ds.scrollWidth : state.stripLeft; ds.onscroll = function () { state.stripLeft = ds.scrollLeft >= ds.scrollWidth - ds.clientWidth - 2 ? null : ds.scrollLeft; }; }
  var km = $('#kmore'); if (km) km.onclick = function () { state.stockShow += 200; render(); };
  document.querySelectorAll('[data-prod]').forEach(function (b) { b.onclick = function () { openProduct(+b.dataset.prod); }; });
  document.querySelectorAll('[data-new]').forEach(function (b) { b.onclick = function () { ({ product: newProduct, customer: newCustomer, supplier: newSupplier })[b.dataset.new](); }; });
  document.querySelectorAll('[data-withdraw]').forEach(function (b) { b.onclick = function () { withdraw(b.dataset.withdraw, b); }; });
  var cr = $('#cretry'); if (cr) cr.onclick = function () { loadChanges(); };
  bindBranches();
}
$('#dlg').addEventListener('click', function (e) { if ((e.target.hasAttribute && e.target.hasAttribute('data-close')) || e.target === this) this.close(); });
/* The Sales screen changes shape (side pane or sheet) at a width: draw again when the window crosses it. */
matchMedia('(min-width:1180px)').addEventListener('change', function () { if ((route() === 'sales' || (route() === 'branches' && multi.tab === 'receipts')) && !$('#dlg').open) render(); });
window.addEventListener('hashchange', function () {
  var d = $('#dlg'); if (d.open) d.close();
  if (route() === 'changes') loadChanges(); else clearTimeout(cmds.timer);
  render(); window.scrollTo(0, 0);
});

/* ---------- start ---------- */
if (session) {
  // Whether the shop has a POS can change (a menu-only shop installs one later), and older sessions do not say: ask before choosing a page.
  var asked = session.hasTill === true ? Promise.resolve() : api('/me').then(function (m) {
    me = m; if (session) { session.hasTill = m.hasTill; save('coduo-owner', session); }
  }, function () {});
  Promise.all([keyGet(), asked]).then(function (r) {
    var k = r[0];
    if (k && session && session.hasTill !== false) { cryptoKey = k; useStore(); refresh(); if (route() === 'changes') loadChanges(); }
    else render();
  });
} else render();
})();
