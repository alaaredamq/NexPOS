import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import '@/core/i18n'
import { loadNamespaces, setLanguage } from '@/core/i18n'
import { Permissions } from '@/api/permissions'
import { toast } from '@/ui/toast'
import { fakeApi, json, mountModule, problem, sessionWith, stubMatchMedia, type FakeApi } from '../_shared/testApp'
import { readListParams, writeListParams } from './listParams'
import routes from './routes'

const receipt = (id: number, overrides = {}) => ({
  id,
  receiptNumber: `RCP-20261031-00${id}`,
  orderId: 40 + id,
  receiptDate: '2026-10-31T10:00:00Z',
  customerName: 'Elias Sfeir',
  cashierName: 'Layla Admin',
  paymentMethod: 'Cash',
  totalAmount: 12.5,
  currencyNotation: '$',
  isVoid: false,
  voidDate: null,
  voidReason: null,
  voidedBy: null,
  ...overrides,
})

const voided = receipt(2, { isVoid: true, voidDate: '2026-10-31T11:00:00Z', voidReason: 'Wrong item', voidedBy: 'Layla Admin', customerName: null })
const page = (items: ReturnType<typeof receipt>[]) => ({ items, total: items.length, page: 1, pageSize: 25 })

const stats = {
  from: '2026-10-02',
  to: '2026-11-01',
  validCount: 3,
  voidCount: 1,
  currencies: [
    { currencyId: 1, currencyNotation: '$', totalSales: 100, receiptCount: 2, averageReceipt: 50, daily: [{ date: '2026-10-30', amount: 40 }, { date: '2026-10-31', amount: 60 }] },
    { currencyId: 3, currencyNotation: 'L.L.', totalSales: 900000, receiptCount: 1, averageReceipt: 900000, daily: [{ date: '2026-10-31', amount: 900000 }] },
  ],
  paymentMethods: [{ paymentMethod: 'Cash', count: 2 }, { paymentMethod: 'Card', count: 1 }],
}

const detail = {
  id: 1,
  receiptNumber: 'RCP-20261031-001',
  orderId: 41,
  receiptDate: '2026-10-31T10:00:00Z',
  customerId: 9,
  customerName: 'Elias Sfeir',
  customerPhone: '70123456',
  cashierName: 'Layla Admin',
  paymentMethod: 'Cash',
  currencyCode: 'USD',
  currencyNotation: '$',
  exchangeRate: 1,
  subTotal: 20,
  discountAmount: 2,
  discountPercentage: 10,
  taxAmount: 0,
  adjustment: 0,
  totalAmount: 18,
  amountPaid: 20,
  changeAmount: 2,
  cash: [],
  isFullyPaid: true,
  notes: null,
  isVoid: false,
  voidDate: null,
  voidReason: null,
  voidedBy: null,
  createdAt: '2026-10-31T10:00:00Z',
  printedBy: null,
  printedAt: null,
  lines: [{ productName: 'Batteries AA', barcode: '12345', quantity: 4, unit: 'piece', unitPrice: 5, discountAmount: 0, taxAmount: 0, lineTotal: 20 }],
  payments: [{ paymentMethod: 'Cash', referenceNumber: null, amount: 20, paymentDate: '2026-10-31T10:00:00Z' }],
}

/** What the receipt's returns check answers: four batteries left to return, nothing blocking. */
const returnsOf = (overrides = {}) => ({
  receiptId: 1,
  receiptNumber: 'RCP-20261031-001',
  hasCustomer: true,
  currencyCode: 'USD',
  currencyNotation: '$',
  returnBlocker: null,
  voidBlocker: null,
  filedThrough: null,
  drawerOpen: true,
  hasWhishWallet: false,
  lines: [{ receiptItemId: 7, productId: 3, productName: 'Batteries AA', unit: 'piece', byMeasure: false, sold: 4, returned: 0, left: 4, paid: 18, amountLeft: 18 }],
  creditNotes: [],
  ...overrides,
})

let api: FakeApi

beforeAll(async () => {
  stubMatchMedia()
  await loadNamespaces('common', 'receipts', 'print', 'creditNotes')
})

beforeEach(async () => {
  localStorage.clear()
  toast.clear()
  await setLanguage('en')
})
afterEach(() => vi.unstubAllGlobals())

function open(path: string, ...permissions: string[]) {
  api = fakeApi(sessionWith(...permissions))
  api.routes['GET /api/v1/receipts'] = (_init, url) => json(page(url.includes('status=void') ? [voided] : [receipt(1), voided]))
  api.routes['GET /api/v1/receipts/stats'] = () => json(stats)
  api.routes['GET /api/v1/receipts/1'] = () => json(detail)
  api.routes['GET /api/v1/receipts/1/attachments'] = () => json([])
  api.routes['GET /api/v1/credit-notes/receipt/1'] = () => json(returnsOf())
  return mountModule(path, routes)
}

const ADMIN = [Permissions.Sales_View, Permissions.Sales_Edit, Permissions.Sales_ChangeCustomer]

describe('url state', () => {
  it('round-trips the filters and leaves the defaults out of the URL', () => {
    const params = readListParams(new URLSearchParams('q=rcp&status=void&from=2026-10-01&to=2026-10-31&sort=amount&dir=desc&page=2&size=50&view=analytics'))
    expect(params).toMatchObject({ q: 'rcp', status: 'void', from: '2026-10-01', to: '2026-10-31', sort: 'amount', dir: 'desc', page: 2, pageSize: 50, view: 'analytics' })
    expect(writeListParams(params).toString()).toBe(new URLSearchParams('q=rcp&page=2&size=50&sort=amount&dir=desc&status=void&from=2026-10-01&to=2026-10-31&view=analytics').toString())
    expect(writeListParams(readListParams(new URLSearchParams())).toString()).toBe('')
  })

  it('ignores values it does not know', () => {
    expect(readListParams(new URLSearchParams('status=maybe&sort=password&view=x&from=yesterday'))).toMatchObject({ status: 'all', sort: 'date', dir: 'desc', view: 'list', from: '' })
  })
})

describe('receipts list', () => {
  it('shows the rows, a void badge and the tiles totalled per currency', async () => {
    open('/receipts', ...ADMIN)

    expect(await screen.findByText('RCP-20261031-001')).toBeInTheDocument()
    expect(screen.getByText('Walk-in Customer')).toBeInTheDocument()
    expect(screen.getAllByText('Void').length).toBeGreaterThan(0)
    expect(await screen.findByText(/\$ 100\.00.*L\.L\. 900,000\.00/)).toBeInTheDocument() // never added together
    expect(screen.getByText(/\$ 50\.00.*L\.L\. 900,000\.00/)).toBeInTheDocument()
  })

  it('the Void filter asks for void receipts and swaps in the reason columns', async () => {
    const router = open('/receipts', ...ADMIN)
    await screen.findByText('RCP-20261031-001')

    fireEvent.click(screen.getByRole('button', { name: 'Void Receipts' }))

    await waitFor(() => expect(router.state.location.search).toBe('?status=void'))
    expect(await screen.findByText('Wrong item')).toBeInTheDocument()
    // The void rows can land a render before the columns swap and the old rows leave, so wait for the settled table.
    await waitFor(() => expect(screen.getByRole('columnheader', { name: 'Void Date' })).toBeInTheDocument())
    await waitFor(() => expect(screen.queryByText('RCP-20261031-001')).not.toBeInTheDocument())
  })

  it('a viewer sees no void button', async () => {
    open('/receipts', Permissions.Sales_View)

    await screen.findByText('RCP-20261031-001')

    expect(screen.queryByRole('button', { name: 'Void Receipt' })).not.toBeInTheDocument()
    expect(screen.getAllByRole('button', { name: 'Print Receipt' }).length).toBeGreaterThan(0)
  })

  it('offers no void on a sale in a filed VAT period or one with returns: those are returned instead', async () => {
    open('/receipts', ...ADMIN)
    const rows = [receipt(1, { voidBlocker: 'period_filed' }), receipt(3, { receiptNumber: 'RCP-20261031-003', voidBlocker: 'sale_has_returns' }), receipt(4, { receiptNumber: 'RCP-20261031-004' })]
    api.routes['GET /api/v1/receipts'] = () => json(page(rows))

    await screen.findByText('RCP-20261031-004')

    expect(screen.getAllByRole('button', { name: 'Print Receipt' })).toHaveLength(3)
    expect(screen.getAllByRole('button', { name: 'Void Receipt' })).toHaveLength(1)
  })

  it('the cashier\'s Orders.View alone does not open the receipts', async () => {
    const router = open('/receipts', Permissions.Orders_View)

    await waitFor(() => expect(router.state.location.pathname).toBe('/forbidden'))
  })

  it('the analytics view shows the payment methods and the daily sales, with a currency switch', async () => {
    open('/receipts?view=analytics', ...ADMIN)

    expect(await screen.findByText('Daily Sales Trend')).toBeInTheDocument()
    expect(screen.getByText('Card')).toBeInTheDocument()
    expect(screen.getByText(/best day/)).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'L.L.' }))
    expect(await screen.findByText(/best day.*900,000\.00/)).toBeInTheDocument()
  })

  it('a reprint goes to the receipt endpoint', async () => {
    open('/receipts', ...ADMIN)
    api.routes['POST /api/v1/receipts/1/print'] = () => json({ printed: true, message: 'Sent to the receipt printer', pdfUrl: '/x' })
    await screen.findByText('RCP-20261031-001')

    fireEvent.click(screen.getAllByRole('button', { name: 'Print Receipt' })[0]!)

    await waitFor(() => expect(api.calls.some((c) => c.method === 'POST' && c.url === '/api/v1/receipts/1/print')).toBe(true))
    expect(await screen.findByText('Sent to the receipt printer')).toBeInTheDocument()
  })
})

describe('voiding', () => {
  const openDialog = async () => {
    open('/receipts', ...ADMIN)
    await screen.findByText('RCP-20261031-001')
    fireEvent.click(screen.getAllByRole('button', { name: 'Void Receipt' })[0]!)
    return await screen.findByRole('dialog')
  }

  it('will not void without a reason and does not call the API', async () => {
    const dialog = await openDialog()

    fireEvent.click(within(dialog).getByRole('button', { name: 'Void Receipt' }))

    expect(await within(dialog).findByText('Please enter a reason for voiding')).toBeInTheDocument()
    expect(api.calls.some((c) => c.method === 'POST')).toBe(false)
  })

  it('sends the trimmed reason, then says the sale was reversed and refreshes the list', async () => {
    const dialog = await openDialog()
    api.routes['POST /api/v1/receipts/1/void'] = () => json({ orderCancelled: true, receiptsVoided: 1, stockLinesRestored: 1, debtReversed: 0 })

    fireEvent.change(within(dialog).getByLabelText(/Reason for Voiding/), { target: { value: '  Wrong item  ' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Void Receipt' }))

    await waitFor(() => expect(api.calls.find((c) => c.method === 'POST')?.body).toEqual({ reason: 'Wrong item' }))
    expect(await screen.findByText('Receipt voided, order cancelled and items returned to stock')).toBeInTheDocument()
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  })

  it('shows the server\'s refusal in the dialog and keeps it open', async () => {
    const dialog = await openDialog()
    api.routes['POST /api/v1/receipts/1/void'] = () => problem(409, 'receipt_already_void', 'Receipt RCP-20261031-001 is already void.')

    fireEvent.change(within(dialog).getByLabelText(/Reason for Voiding/), { target: { value: 'again' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Void Receipt' }))

    expect(await within(dialog).findByText('Receipt RCP-20261031-001 is already void.')).toBeInTheDocument()
    expect(screen.getByRole('dialog')).toBeInTheDocument()
  })
})

describe('receipt details', () => {
  it('shows the lines, the discount, the payments and the order link', async () => {
    open('/receipts/1', ...ADMIN)

    expect(await screen.findByRole('heading', { name: 'RCP-20261031-001' })).toBeInTheDocument()
    expect(screen.getByText('Batteries AA')).toBeInTheDocument()
    expect(screen.getByText(/Discount \(.*10%.*\)/)).toBeInTheDocument()
    expect(screen.getByText('Payment Details')).toBeInTheDocument()
    expect(screen.getByText('Paid')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'ORD-000041' })).toHaveAttribute('href', '/orders/41')
    expect(await screen.findByRole('button', { name: 'Void Receipt' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Return items' })).toBeInTheDocument()
  })

  it('asks the server for the A4 invoice and shows its refusal', async () => {
    open('/receipts/1', ...ADMIN)
    api.routes['GET /api/v1/receipts/1/invoice/pdf'] = () => problem(409, 'receipt_already_void', 'Receipt RCP-20261031-001 is already void.')
    fireEvent.click(await screen.findByRole('button', { name: 'Invoice (A4)' }))
    await waitFor(() => expect(api.calls.some((c) => c.url === '/api/v1/receipts/1/invoice/pdf')).toBe(true))
    expect(await screen.findByText('Receipt RCP-20261031-001 is already void.')).toBeInTheDocument() // voided on another PC meanwhile
  })

  it('has no invoice button on a voided sale', async () => {
    open('/receipts/1', ...ADMIN)
    api.routes['GET /api/v1/receipts/1'] = () => json({ ...detail, isVoid: true, voidReason: 'Wrong customer' })
    expect(await screen.findByRole('button', { name: 'Delivery note' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Invoice (A4)' })).not.toBeInTheDocument()
  })

  it('a sale in a filed VAT period cannot be voided, only returned, and lists its returns', async () => {
    open('/receipts/1', ...ADMIN)
    api.routes['GET /api/v1/credit-notes/receipt/1'] = () =>
      json(
        returnsOf({
          voidBlocker: 'period_filed',
          filedThrough: '2026-12-31',
          creditNotes: [{ id: 5, number: 'CN-000005', date: '2027-01-04T09:00:00Z', receiptId: 1, receiptNumber: 'RCP-20261031-001', currencyCode: 'USD', currencyNotation: '$', total: 4.5, taxAmount: 0, refundMethod: 'cash', reason: 'Faulty', items: [] }],
        }),
      )

    expect(await screen.findByText(/already filed/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Return items' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Void Receipt' })).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'CN-000005' })).toHaveAttribute('href', '/credit-notes/5')
  })

  it('returns two batteries back on the shelf, refunded in cash from the drawer', async () => {
    open('/receipts/1', ...ADMIN)
    api.routes['POST /api/v1/credit-notes'] = () => json({ id: 6, number: 'CN-000006', total: 9 }, 201)

    fireEvent.click(await screen.findByRole('button', { name: 'Return items' }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByRole('button', { name: /Return and give back/ })).toBeDisabled() // nothing picked yet

    fireEvent.change(within(dialog).getByLabelText('How many Batteries AA came back'), { target: { value: '2' } })
    expect(within(dialog).getByText(/To give back: .\$ 9\.00/)).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: /Return and give back .\$ 9\.00/ }))
    expect(await within(dialog).findByText('Say why the items came back.')).toBeInTheDocument()
    expect(api.calls.some((c) => c.method === 'POST')).toBe(false)

    fireEvent.change(within(dialog).getByLabelText(/Reason/), { target: { value: ' Faulty ' } })
    fireEvent.click(within(dialog).getByRole('button', { name: /Return and give back .\$ 9\.00/ }))

    await waitFor(() =>
      expect(api.calls.find((c) => c.method === 'POST')?.body).toEqual({
        receiptId: 1,
        refundMethod: 'cash',
        reason: 'Faulty',
        lines: [{ receiptItemId: 7, quantity: 2, restock: true }],
      }),
    )
    expect(await screen.findByText(/Return CN-000006 made: .\$ 9\.00. given back/)).toBeInTheDocument()
  })

  it('a VAT receipt shows the VAT inside the total, in LBP too, with the exempt mark and no tax added on top', async () => {
    open('/receipts/1', ...ADMIN)
    api.routes['GET /api/v1/receipts/1'] = () =>
      json({
        ...detail,
        taxAmount: 1.6,
        lines: [
          { ...detail.lines[0], taxAmount: 1.6, vatMark: null },
          { productName: 'Bread', barcode: null, quantity: 1, unit: 'piece', unitPrice: 2, discountAmount: 0, taxAmount: 0, lineTotal: 2, vatMark: 'E' },
        ],
        vat: { ratePercent: 11, vat: 1.6, totalExcludingVat: 16.4, vatLbp: 143200, vatNumber: '123456-601', hasZeroRated: false, hasExempt: true },
      })

    expect(await screen.findByText('Total excl. VAT')).toBeInTheDocument()
    expect(screen.getByText(/16.40/)).toBeInTheDocument()
    expect(screen.getByText(/^VAT .*11/)).toBeInTheDocument()
    expect(screen.getByText(/143,200 LBP/)).toBeInTheDocument()
    expect(screen.getByText('123456-601')).toBeInTheDocument()
    expect(screen.getByText('E')).toHaveAttribute('title', 'E = no VAT')
    expect(screen.getByText(/Prices include VAT/)).toBeInTheDocument()
    expect(screen.queryByText('Tax')).not.toBeInTheDocument()
  })

  it('a void receipt shows why, and offers no second void', async () => {
    open('/receipts/1', ...ADMIN)
    api.routes['GET /api/v1/receipts/1'] = () => json({ ...detail, isVoid: true, voidReason: 'Wrong item', voidDate: '2026-10-31T11:00:00Z', voidedBy: 'Layla Admin' })

    expect(await screen.findByText('This receipt has been voided.')).toBeInTheDocument()
    expect(screen.getByText(/Wrong item/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Void Receipt' })).not.toBeInTheDocument()
  })

  it('a viewer cannot void from the details', async () => {
    open('/receipts/1', Permissions.Sales_View)

    await screen.findByRole('heading', { name: 'RCP-20261031-001' })

    expect(screen.queryByRole('button', { name: 'Void Receipt' })).not.toBeInTheDocument()
  })

  it('offers to change the customer only on a live receipt, and only to someone allowed to change customers', async () => {
    open('/receipts/1', Permissions.Sales_View)
    await screen.findByRole('heading', { name: 'RCP-20261031-001' })
    expect(screen.queryByRole('button', { name: 'Change customer' })).not.toBeInTheDocument()

    // Editing sales (voiding) is not enough: changing the customer is its own permission.
    open('/receipts/1', Permissions.Sales_View, Permissions.Sales_Edit)
    await screen.findByRole('heading', { name: 'RCP-20261031-001' })
    expect(screen.queryByRole('button', { name: 'Change customer' })).not.toBeInTheDocument()

    open('/receipts/1', ...ADMIN)
    api.routes['GET /api/v1/receipts/1'] = () => json({ ...detail, isVoid: true, voidReason: 'Wrong item', voidDate: '2026-10-31T11:00:00Z', voidedBy: 'Layla Admin' })
    await screen.findByText('This receipt has been voided.')
    expect(screen.queryByRole('button', { name: 'Change customer' })).not.toBeInTheDocument()
  })

  it('moves the sale to the customer picked in the dialog', async () => {
    open('/receipts/1', ...ADMIN)
    api.routes['GET /api/v1/pos/customers'] = () => json({ items: [{ id: 3, name: 'Rana Haddad', email: null, balance: 12 }], page: 1, pageSize: 30, hasMore: false })
    api.routes['PUT /api/v1/receipts/1/customer'] = () => json({ orderId: 41, orderNumber: 'ORD-000041', customerId: 3, changed: true, receiptsUpdated: 1, debtMoved: 0 })
    fireEvent.click(await screen.findByRole('button', { name: 'Change customer' }))
    const dialog = await screen.findByRole('dialog')
    const submit = within(dialog).getByRole('button', { name: 'Change customer' })
    expect(submit).toBeDisabled() // still Elias Sfeir

    fireEvent.click(within(dialog).getByRole('combobox', { name: 'New customer' }))
    fireEvent.click(await screen.findByRole('option', { name: /Rana Haddad/ })) // the list is portalled out of the dialog
    fireEvent.click(submit)

    await waitFor(() => expect(api.calls.find((c) => c.method === 'PUT')?.body).toEqual({ customerId: 3 }))
    expect(await screen.findByText('The customer was changed.')).toBeInTheDocument()
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  })

  it('clearing the customer sends walk-in, and a refusal stays in the dialog', async () => {
    open('/receipts/1', ...ADMIN)
    api.routes['PUT /api/v1/receipts/1/customer'] = () => problem(400, 'debt_requires_customer', 'Order ORD-000041 is on a customer\'s account, so it needs a customer.')
    fireEvent.click(await screen.findByRole('button', { name: 'Change customer' }))
    const dialog = await screen.findByRole('dialog')

    fireEvent.click(within(dialog).getByRole('button', { name: 'Clear selection' }))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Change customer' }))

    await waitFor(() => expect(api.calls.find((c) => c.method === 'PUT')?.body).toEqual({ customerId: null }))
    expect(await within(dialog).findByText(/so it needs a customer/)).toBeInTheDocument()
    expect(screen.getByRole('dialog')).toBeInTheDocument()
  })

  it('shows the not-found card for a receipt that does not exist', async () => {
    open('/receipts/99', ...ADMIN)
    api.routes['GET /api/v1/receipts/99'] = () => problem(404, 'receipt_not_found')

    expect(await screen.findByText('That receipt was not found.')).toBeInTheDocument()
  })
})

describe('receipt files', () => {
  const file = { id: 5, fileName: 'signed.jpg', contentType: 'image/jpeg', sizeBytes: 230_000, note: null, addedBy: 'layla', createdAt: '2026-10-31T10:05:00Z', url: '/api/v1/receipts/1/attachments/5' }

  it('lists the files kept with the receipt and sends a new one as a form', async () => {
    open('/receipts/1', ...ADMIN)
    let kept = [file]
    api.routes['GET /api/v1/receipts/1/attachments'] = () => json(kept)
    api.routes['POST /api/v1/receipts/1/attachments'] = () => {
      kept = [file, { ...file, id: 6, fileName: 'scan.pdf', contentType: 'application/pdf' }]
      return json(kept[1], 201)
    }

    expect(await screen.findByText('signed.jpg')).toBeInTheDocument()
    expect(screen.getByText(/225 KB/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'View' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Remove' })).toBeInTheDocument()

    const input = screen.getByLabelText('Add a file', { selector: 'input' })
    fireEvent.change(input, { target: { files: [new File(['%PDF-1.4'], 'scan.pdf', { type: 'application/pdf' })] } })

    expect(await screen.findByText('scan.pdf')).toBeInTheDocument()
    const sent = api.calls.find((c) => c.method === 'POST' && c.url === '/api/v1/receipts/1/attachments')
    expect(sent).toBeDefined()
  })

  it('hides Remove without Sales.Edit and refuses a file over 5 MB before sending it', async () => {
    open('/receipts/1', Permissions.Sales_View)
    api.routes['GET /api/v1/receipts/1/attachments'] = () => json([file])

    expect(await screen.findByText('signed.jpg')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Remove' })).toBeNull()

    const big = new File([new Uint8Array(5 * 1024 * 1024 + 1)], 'huge.jpg', { type: 'image/jpeg' })
    fireEvent.change(screen.getByLabelText('Add a file', { selector: 'input' }), { target: { files: [big] } })
    expect(await screen.findByText(/bigger than 5 MB/)).toBeInTheDocument()
    expect(api.calls.some((c) => c.method === 'POST' && c.url.endsWith('/attachments'))).toBe(false)
  })
})
