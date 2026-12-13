// What the client guide says about each page of the phone app. One entry per page, shown in this order.
//   hl: what to outline, as [English label, Arabic label] (one part) or a list of those (first to last, outlined together).
//   Labels are the app's own, as saved by capture-guide.mjs. box: hand-measured [y, height] per language, where the app
//   has no label of its own (charts). grow: extra height (or less), where the app's label is not the whole part.
window.GUIDE = [
  { id: 'sign-in', img: 'signin', dark: true, t: ['Sign in', 'تسجيل الدخول'], s: ['Open your shop from your phone.', 'افتح محلك من هاتفك.'], steps: [
    { hl: [['Email, phone', 'البريد الإلكتروني'], ['Password', 'كلمة المرور']], c: ['Type your email and password.', 'اكتب بريدك الإلكتروني وكلمة المرور.'] },
    { hl: ['Sign in', 'تسجيل الدخول'], c: ['Tap Sign in. The first time, it may ask once for your recovery code.', 'اضغط تسجيل الدخول. أول مرة قد يطلب رمز الاسترداد مرة واحدة.'] },
    { hl: ['عربي', 'English'], c: ['Switch between English and Arabic here.', 'بدّل بين العربية والإنجليزية من هنا.'] },
  ] },
  { id: 'today', img: 'today', t: ['Today', 'اليوم'], s: ['Your day on one page.', 'يومك في صفحة واحدة.'], steps: [
    { hl: ["Today's sales", 'مبيعات اليوم'], c: ["Today's sales, hour by hour, compared with last week.", 'مبيعات اليوم ساعة بساعة، مقارنة بالأسبوع الماضي.'] },
    { hl: [['Low stock', 'مخزون منخفض'], ['Cash drawer', 'صندوق النقد']], c: ['What needs your attention. Tap a line to open it.', 'ما يحتاج انتباهك. اضغط أي سطر لفتحه.'] },
    { hl: [['Today by payment', 'اليوم حسب الدفع'], ['Cash / ', 'Cash / ']], c: ['How customers paid today: cash, card and more.', 'كيف دفع الزبائن اليوم: نقدًا أو بالبطاقة أو غيرها.'] },
    { hl: ['Copy today', 'نسخ ملخص اليوم'], c: ["Copy the day's summary and paste it into WhatsApp.", 'انسخ ملخص اليوم والصقه في واتساب.'] },
  ] },
  { id: 'sales', img: 'sales', t: ['Sales', 'المبيعات'], s: ['Every receipt, newest first.', 'كل الإيصالات، الأحدث أولًا.'], steps: [
    { hl: [['#RCP-20261212-021', '#RCP-20261212-021'], ['#RCP-20261212-017', '#RCP-20261212-017']], c: ['The time, the customer, how it was paid and the amount.', 'الوقت والزبون وطريقة الدفع والمبلغ.'] },
    { hl: ['Receipt number', 'رقم الإيصال'], c: ['Search by receipt number or customer name.', 'ابحث برقم الإيصال أو باسم الزبون.'] },
    { hl: ['#RCP-20261212-020', '#RCP-20261212-020'], c: ['Tap a receipt to see what is in it.', 'اضغط أي إيصال لترى ما فيه.'] },
  ] },
  { id: 'receipt', img: 'sale', t: ['Receipt', 'الإيصال'], s: ['One sale, in full.', 'عملية بيع واحدة بكل تفاصيلها.'], steps: [
    { hl: [['Saturday 12', 'السبت'], ['Paid', 'مدفوعة']], c: ['The total, the date, and if it is paid or on account.', 'المجموع والتاريخ، وهل هو مدفوع أو على الحساب.'] },
    { hl: [['Items (', 'المنتجات ('], ['Shampoo', 'Shampoo']], c: ['The items sold. Tap one to open that product.', 'المنتجات المباعة. اضغط أحدها لفتح صفحته.'] },
    { hl: [['Totals', 'المجاميع'], ['Total / ', 'الإجمالي / ']], c: ['The total and how much was paid.', 'الإجمالي والمبلغ المدفوع.'] },
  ] },
  { id: 'reports', img: 'reports', t: ['Reports', 'التقارير'], s: ['How the shop is doing.', 'كيف يسير عمل المحل.'], steps: [
    { hl: [['Last 7 days', 'آخر 7'], ['Last 30 days', 'آخر 30']], c: ['Choose the last 7 or 30 days.', 'اختر آخر 7 أيام أو آخر 30 يومًا.'] },
    { box: [[299, 215], [279, 215]], c: ['Your sales day by day, and your best day.', 'مبيعاتك يومًا بيوم، وأفضل يوم لديك.'] },
    { box: [[522, 358], [502, 358]], c: ['Your best sellers, and how much each one made.', 'المنتجات الأكثر مبيعًا، وكم حقق كل منها.'] },
    { box: [[887, 155], [869, 155]], c: ['An estimate of your profit: sales less cost.', 'تقدير لربحك: المبيعات ناقص التكلفة.'] },
  ] },
  { id: 'stock', img: 'stock', t: ['Stock', 'المخزون'], s: ['What you have, and what is running out.', 'ما لديك، وما أوشك على النفاد.'], steps: [
    { hl: [['Chewing Gum', 'Chewing Gum'], ['Toilet Paper', 'Toilet Paper']], c: ['It opens on what is finished or running low.', 'تفتح الصفحة على ما نفد أو انخفض.'] },
    { hl: ['All products', 'كل المنتجات'], c: ['Tap here to see all your products.', 'اضغط هنا لترى كل منتجاتك.'] },
    { hl: ['Product name', 'اسم المنتج'], c: ['Search by name or barcode.', 'ابحث بالاسم أو بالباركود.'] },
  ] },
  { id: 'product', img: 'product', t: ['Product', 'المنتج'], s: ['Everything about one item.', 'كل شيء عن منتج واحد.'], steps: [
    { hl: ['In stock / ', 'في المخزون / '], c: ['How many are left, and when you get a warning.', 'كم بقي منه، ومتى يصلك التنبيه.'] },
    { hl: [['Adjust stock', 'تعديل المخزون'], ['Edit', 'تعديل']], exact: true, c: ['Correct its stock, or change its name and prices.', 'صحّح مخزونه، أو غيّر اسمه وأسعاره.'] },
    { hl: [['Prices', 'الأسعار'], ['Selling price', 'سعر البيع']], c: ['Its price, its cost and your margin.', 'سعره وتكلفته وهامش ربحك.'] },
    { hl: [['Last 30 days', 'آخر 30'], ['Sold / ', 'المباع / ']], c: ['How many you sold in the last 30 days.', 'كم بعت منه في آخر 30 يومًا.'] },
  ] },
  { id: 'adjust-stock', img: 'adjust', t: ['Adjust stock', 'تعديل المخزون'], s: ['Correct a quantity from anywhere.', 'صحّح الكمية من أي مكان.'], steps: [
    { hl: [['Add', 'إضافة'], ['Count', 'جرد']], exact: true, c: ['Add what arrived, remove what was lost, or enter a count.', 'أضف ما وصل، أو اسحب ما تلف، أو أدخل الجرد.'] },
    { hl: [['How many', 'كم وصل'], ['Afterwards', 'بعد التعديل']], grow: -9, c: ['Type the quantity. You see the new stock before you save.', 'اكتب الكمية، وترى المخزون الجديد قبل الحفظ.'] },
    { hl: [['It is added', 'تُضاف'], ['Save', 'حفظ']], c: ['Save sends it to your shop PC.', 'الحفظ يرسل التعديل إلى جهاز المحل.'] },
  ] },
  { id: 'debts', img: 'debts', t: ['Debts', 'الديون'], s: ['Who owes whom, and how much.', 'من عليه دين، وكم.'], steps: [
    { hl: ['Owed to the shop', 'مستحق للمحل'], c: ['All the money customers owe you.', 'كل ما يدين به الزبائن لك.'] },
    { hl: [['Nadine', 'Nadine'], ['Karim', 'Karim']], c: ['Each customer and their debt. Tap one to open the account.', 'كل زبون ودينه. اضغط اسمه لفتح حسابه.'] },
    { hl: [['The shop owes', 'المحل مدين'], ['Cedar', 'Cedar']], grow: 10, c: ['What you owe your suppliers (Pro plan).', 'ما عليك لمورّديك (خطة Pro).'] },
  ] },
  { id: 'customer', img: 'customer', t: ['Customer', 'الزبون'], s: ['One customer and their account.', 'زبون واحد وحسابه.'], steps: [
    { hl: ['Owes the shop', 'مدين للمحل'], c: ['What they owe now, and all they have bought.', 'ما عليه الآن، وكل ما اشتراه.'] },
    { hl: [['Contact', 'التواصل'], ['03 345', '03 345']], c: ['Their phone and address. Tap Copy to take the number.', 'هاتفه وعنوانه. اضغط نسخ لأخذ الرقم.'] },
    { hl: [['Account history', 'سجل الحساب'], ['Payment / ', 'دفعة / ']], c: ['Every sale on account in red, every payment in green.', 'كل بيع على الحساب بالأحمر، وكل دفعة بالأخضر.'] },
    { hl: [['Purchases', 'المشتريات'], ['#RCP-20261205', '#RCP-20261205']], c: ['Their receipts. Tap one to open it.', 'إيصالاته. اضغط أحدها لفتحه.'] },
  ] },
  { id: 'manage', img: 'manage', t: ['Manage', 'إدارة'], s: ['Add things and set up the app.', 'أضف ما تريد واضبط التطبيق.'], steps: [
    { hl: [['Add a product', 'إضافة منتج'], ['Add a supplier', 'إضافة مورّد']], c: ['Add a product, a customer, or a supplier (Pro plan).', 'أضف منتجًا أو زبونًا أو مورّدًا (خطة Pro).'] },
    { hl: [['Cash drawer', 'صندوق النقد'], ['2 / Changes', '2 / التغييرات']], c: ['Open the cash drawer, or follow what you sent.', 'افتح صندوق النقد، أو تابع ما أرسلته.'] },
    { hl: ['Lock the app', 'قفل التطبيق'], c: ['Lock the app with your fingerprint, face or PIN.', 'اقفل التطبيق ببصمتك أو وجهك أو رمز الهاتف.'] },
    { hl: ['Alerts / ', 'التنبيهات / '], c: ['Get alerts for new sales and low stock, even when the app is closed.', 'تنبيهات بالمبيعات الجديدة والمخزون المنخفض، حتى والتطبيق مغلق.'] },
  ] },
  { id: 'add-product', img: 'addproduct', t: ['Add a product', 'إضافة منتج'], s: ['No need to be in the shop.', 'دون أن تكون في المحل.'], steps: [
    { hl: [['Name', 'الاسم'], ['Supplier / ', 'المورّد / ']], c: ['Its name, barcode and category.', 'اسمه والباركود والفئة.'] },
    { hl: [['Selling price', 'سعر البيع'], ['Margin', 'الهامش']], grow: -9, c: ['Its price and cost. The margin is worked out for you.', 'سعره وتكلفته، والهامش يُحسب لك.'] },
    { hl: [['Stock on hand', 'المخزون الحالي'], ['Warn me', 'نبّهني']], c: ['How many you have, and when to warn you.', 'كم لديك منه، ومتى ننبّهك.'] },
    { hl: [['It is added', 'تُضاف'], ['Save', 'حفظ']], c: ['Save, and it is added at the shop.', 'احفظ، فيُضاف في المحل.'] },
  ] },
  { id: 'cash-drawer', img: 'drawer', t: ['Cash drawer', 'صندوق النقد'], s: ['Know your cash without being there.', 'اعرف نقدك دون أن تكون هناك.'], steps: [
    { hl: ['Should be in', 'يجب أن يكون'], c: ['How much cash should be in the drawer now.', 'كم يجب أن يكون في الصندوق الآن.'] },
    { hl: ['Opening cash', 'النقد الافتتاحي'], c: ['How it adds up: opening cash plus cash sales.', 'كيف حُسب: النقد الافتتاحي زائد المبيعات النقدية.'] },
    { hl: [['Past shifts', 'الورديات السابقة'], ['12 Dec', '١٢ ديسمبر']], c: ['Past shifts: balanced, short or over.', 'الورديات السابقة: متوازنة أو فيها عجز أو زيادة.'] },
  ] },
  { id: 'changes', img: 'changes', t: ['Changes', 'التغييرات'], s: ['What happened to what you sent.', 'ماذا حدث لما أرسلته.'], steps: [
    { hl: ['Stock change / Arabic Bread', 'تعديل مخزون / Arabic Bread'], c: ['Waiting: it is applied when the shop PC is online. You can still withdraw it.', 'بانتظار المحل: يُطبَّق عند اتصال جهاز المحل، ويمكنك سحبه.'] },
    { hl: [['Stock change / Arabic Coffee', 'تعديل مخزون / Arabic Coffee'], ['New customer', 'زبون جديد']], c: ['Done: the shop already has it.', 'تم: أصبح موجودًا في المحل.'] },
    { hl: ['New product', 'منتج جديد'], c: ['Needs a fix: the reason is written in red.', 'يحتاج تعديلًا: السبب مكتوب بالأحمر.'] },
  ] },
]
