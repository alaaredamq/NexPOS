// Walks the phone app page by page for capture-guide.mjs.
export default async function ({ page, tap, fill, find, shot, back, tab, T, wait, mode, shooting, nodes }) {
  const L = {
    search: T('Product name or barcode', 'اسم المنتج أو الباركود'), save: T('Save', 'حفظ'), adjust: T('Adjust stock', 'تعديل المخزون'),
    edit: T('Edit', 'تعديل'), price: T('Selling price', 'سعر البيع'), cost: T('Cost', 'التكلفة'), name: T('Name', 'الاسم'), barcode: T('Barcode', 'الباركود'),
  }
  const openProduct = async (name) => {
    await tab('stock'); await tap(T('All products', 'كل المنتجات'), { role: 'checkbox' })
    await fill(L.search, name); await wait(500); await tap(name, { role: 'button' })
  }
  const save = async () => { await tap(L.save, { role: 'button', then: 4500 }) }
  const pick = async (field, option) => { await tap(field, { role: 'button', then: 900 }); await tap(option, { then: 900 }) }

  if (mode === 'offline') { // the shop PC is stopped: this one waits
    await openProduct('Arabic Bread'); await tap(L.adjust, { role: 'button' }); await tap(T('Count', 'جرد'))
    await fill(T('What you counted', 'ما عددته'), '42'); await save(); return
  }
  if (mode === 'setup') {
    await tab('manage'); await tap('Add a product', { role: 'button' })
    await fill(L.name, 'Olive Oil 750ml'); await fill(L.barcode, '6001000000050') // a barcode the shop already has: refused
    await pick('Category', process.env.CATEGORY ?? 'Beverages'); await pick('Supplier', process.env.SUPPLIER ?? 'Golden Wheat')
    await fill(L.price, '8.5'); await fill(L.cost, '6'); await save()
    await tap('Add a customer', { role: 'button' })
    await fill('First name', 'Maya'); await fill('Last name', 'Haddad'); await fill('Phone', '+961 71 222 333'); await save()
    await openProduct('Arabic Coffee'); await tap(L.edit, { role: 'button' }); await fill(L.price, '6.25'); await save()
    await tap(L.adjust, { role: 'button' }); await fill('How many arrived', '24'); await save()
    await back(); await tab('manage'); await tap('Changes', { role: 'button' }); await wait(8000)
    console.log((await nodes()).map((n) => `${n.role} | ${n.label}`).join('\n')); await page.screenshot({ path: 'out/guide-setup.png' })
    return
  }

  await tab('today'); await shot('today', { nav: true })
  await tab('sales'); await shot('sales', { nav: true, h: 1000 })
  await tap(process.env.SALE ?? '1212-020', { role: 'button' }); await shot('sale', { top: 56 }); await back()
  await tap(T('Reports', 'التقارير'), { role: 'button', then: 2500 }); await shot('reports', { nav: true })
  await tab('stock'); await shot('stock', { nav: true })
  await openProduct('Arabic Coffee'); await shot('product', { top: 56 })
  await tap(L.adjust, { role: 'button' }); await fill(T('How many arrived', 'كم وصل'), '24'); await fill(T('Reason', 'السبب'), T('Delivery', 'توريد')); await shot('adjust', { fixed: true }); await back(); await back()
  await tab('debts'); await shot('debts', { nav: true })
  await tap(process.env.CUSTOMER ?? 'Nadine', { role: 'button' }); await shot('customer', { top: 56, h: 1500 }); await back()
  await tab('manage'); await shot('manage', { nav: true })
  await tap(T('Add a product', 'إضافة منتج'), { role: 'button' })
  await fill(L.name, T('Olive Oil 750ml', 'زيت زيتون 750 مل')); await fill(L.barcode, '6001000000821')
  await pick(T('Category', 'الفئة'), process.env.CATEGORY ?? 'Beverages'); await pick(T('Supplier', 'المورّد'), process.env.SUPPLIER ?? 'Golden Wheat')
  await fill(L.price, '8.5'); await fill(L.cost, '6'); await fill(T('Stock on hand now', 'المخزون الحالي'), '24'); await fill(T('Warn me below', 'نبّهني عند أقل من'), '6')
  await shot('addproduct', { fixed: true }); await back()
  await tap(T('Cash drawer', 'صندوق النقد'), { role: 'button' }); await shot('drawer', { top: 56, h: 1000 }); await back()
  await tap(T('Changes', 'التغييرات'), { role: 'button' }); await wait(2500); await shot('changes', { top: 56 }); await back()
}
