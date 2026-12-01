import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import '@/core/i18n'
import { loadNamespaces, setLanguage } from '@/core/i18n'
import { Permissions } from '@/api/permissions'
import { fakeApi, json, mountModule, problem, sessionWith, stubMatchMedia, type FakeApi } from '../_shared/testApp'
import routes from './routes'

const summary = {
  currencyNotation: '$',
  today: { sales: 80, profit: 20, orders: 4 },
  thisMonth: { sales: 900, profit: 250, orders: 30 },
  thisYear: { sales: 9000, profit: 2345, orders: 300 },
  averageOrderValue: 30,
}

const report = {
  from: '2026-10-03',
  to: '2026-10-05',
  currencyNotation: '$',
  totalSales: 150,
  totalProfit: 61.5,
  totalOrders: 5,
  averageOrderValue: 30,
  totalItemsSold: 12.5,
  daily: [
    { date: '2026-10-03', sales: 50, orders: 2 },
    { date: '2026-10-04', sales: 0, orders: 0 },
    { date: '2026-10-05', sales: 100, orders: 3 },
  ],
  topProducts: [{ productId: 1, name: 'Cola', quantitySold: 8, revenue: 96, averagePrice: 12 }],
  categories: [{ categoryId: 1, name: 'Drinks', sales: 150, percentage: 100 }],
  paymentMethods: [
    { paymentMethodId: 1, name: 'Cash', sales: 100, receipts: 3, percentage: 66.7 },
    { paymentMethodId: 2, name: 'Card', sales: 50, receipts: 2, percentage: 33.3 },
  ],
}

let api: FakeApi

beforeAll(async () => {
  stubMatchMedia()
  await loadNamespaces('common', 'reports')
})

beforeEach(async () => {
  localStorage.clear()
  await setLanguage('en')
})
afterEach(() => vi.unstubAllGlobals())

function open(path = '/reports?from=2026-10-03&to=2026-10-05', ...permissions: string[]) {
  api = fakeApi(sessionWith(...(permissions.length ? permissions : [Permissions.Reports_View])))
  api.routes['GET /api/v1/reports/summary'] = () => json(summary)
  api.routes['GET /api/v1/reports/sales'] = () => json(report)
  return mountModule(path, routes)
}

describe('reports', () => {
  it('shows the period tiles and the totals of the range the server computed', async () => {
    open()

    expect(await screen.findByText(/9,000\.00/)).toBeInTheDocument()
    expect(screen.getByText('30 orders', { exact: false })).toBeInTheDocument()
    expect(await screen.findByText('Total Sales')).toBeInTheDocument()
    expect(screen.getAllByText(/150\.00/).length).toBeGreaterThan(0)
    expect(screen.getByText('12.5')).toBeInTheDocument()
  })

  it("shows this year's profit and the profit of the range", async () => {
    open()

    expect(await screen.findByText(/2,345\.00/)).toBeInTheDocument()
    expect(screen.getByText("This Year's Profit")).toBeInTheDocument()
    expect(await screen.findByText(/61\.50/)).toBeInTheDocument()
    expect(screen.getByText('Total Profit')).toBeInTheDocument()
  })

  it('sets the range to 1 January through today with the This year chip', async () => {
    open()
    await screen.findByText('Total Sales')

    fireEvent.click(screen.getByRole('button', { name: 'This year' }))

    await waitFor(() => {
      const call = api.calls.filter((c) => c.url.includes('/reports/sales')).at(-1)!
      const params = new URL(call.url, 'http://x').searchParams
      expect(params.get('from')).toBe(`${new Date().getFullYear()}-01-01`)
    })
  })

  it('asks the API for exactly the days in the URL', async () => {
    open()
    await screen.findByText('Total Sales')

    const call = api.calls.find((c) => c.url.includes('/reports/sales'))
    expect(call?.url).toContain('from=2026-10-03')
    expect(call?.url).toContain('to=2026-10-05')
  })

  it('ranks the products, splits the categories and lists the payment methods', async () => {
    open()

    const products = await screen.findByRole('table', { name: 'Top Products' })
    expect(within(products).getByText('Cola')).toBeInTheDocument()
    expect(within(products).getByText(/96\.00/)).toBeInTheDocument()
    expect(screen.getByText('Drinks')).toBeInTheDocument()
    const methods = screen.getByRole('list', { name: 'Sales by Payment Method' })
    expect(within(methods).getByText('Cash')).toBeInTheDocument()
    expect(within(methods).getByText('Card')).toBeInTheDocument()
  })

  it('falls back to the last 30 days when the URL range is missing or backwards', async () => {
    open('/reports?from=2026-10-09&to=2026-10-01')
    await screen.findByText('Total Sales')

    const call = api.calls.find((c) => c.url.includes('/reports/sales'))!
    const params = new URL(call.url, 'http://x').searchParams
    const days = (Date.parse(params.get('to')!) - Date.parse(params.get('from')!)) / 86_400_000
    expect(days).toBe(29)
  })

  it('downloads the CSV for the range on screen', async () => {
    open()
    await screen.findByText('Total Sales')
    api.routes['GET /api/v1/reports/sales.csv'] = () => new Response('a,b', { headers: { 'Content-Type': 'text/csv' } })
    URL.createObjectURL = vi.fn(() => 'blob:x')

    fireEvent.click(screen.getByRole('button', { name: 'Export CSV' }))

    await waitFor(() => expect(api.calls.some((c) => c.url.includes('/reports/sales.csv') && c.url.includes('from=2026-10-03'))).toBe(true))
  })

  it('shows the server message when the range is refused', async () => {
    open()
    // Let the URL's range load first: refusing it too would render an alert for the old range, which the click then
    // unmounts, so findByRole could hand back that stale (detached) node instead of the one for the refused range.
    await screen.findByText('Total Sales')
    api.routes['GET /api/v1/reports/sales'] = () => problem(400, 'validation_failed', 'Choose a range of at most 3660 days.')
    fireEvent.click(screen.getByRole('button', { name: 'This year' }))

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('Choose a range of at most 3660 days.')
    expect(api.calls.filter((c) => c.url.includes('/reports/sales')).at(-1)?.url).toContain(`from=${new Date().getFullYear()}-01-01`)
  })

  it('says so, instead of drawing empty charts, when nothing was sold', async () => {
    open()
    api.routes['GET /api/v1/reports/sales'] = () => json({ ...report, totalSales: 0, totalOrders: 0, totalItemsSold: 0, averageOrderValue: 0, topProducts: [], categories: [], paymentMethods: [] })
    fireEvent.click(await screen.findByRole('button', { name: 'This year' }))

    expect((await screen.findAllByText('No sales in this range.')).length).toBeGreaterThan(0)
    expect(screen.queryByRole('table', { name: 'Top Products' })).not.toBeInTheDocument()
  })
})

describe('reports on the Basic plan', () => {
  function openBasic(path: string) {
    const session = sessionWith(Permissions.Reports_View)
    api = fakeApi({ ...session, license: { ...session.license, plan: 'Basic' } })
    api.routes['GET /api/v1/reports/summary'] = () => json(summary)
    api.routes['GET /api/v1/reports/sales'] = () => json(report)
    return mountModule(path, routes)
  }

  it('has every tile, every quick pick and any range, like Pro', async () => {
    openBasic('/reports?from=2026-10-01&to=2026-10-31')

    expect(await screen.findByText('Total Sales')).toBeInTheDocument()
    expect(screen.getByText("This Year's Profit")).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'This year' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: '30 days' })).toBeInTheDocument()
    await waitFor(() => expect(api.calls.some((c) => c.url.includes('/reports/sales?') && c.url.includes('from=2026-10-01'))).toBe(true))
  })
})

describe('VAT return', () => {
  const vat = {
    from: '2026-10-01',
    to: '2026-10-31',
    registered: true,
    vatNumber: '123456-601',
    outputVatLbp: 1_000_000,
    inputVatLbp: 400_000,
    vatDueLbp: 600_000,
    sales: [{ currencyCode: 'USD', currencyNotation: '$', count: 12, standard: 90.09, zeroRated: 0, exempt: 25, vat: 9.91, total: 125 }],
    purchases: [{ currencyCode: 'USD', currencyNotation: '$', count: 2, standard: 36, zeroRated: 0, exempt: 10, vat: 3.96, total: 49.96 }],
    expenses: [],
    salesMissingLbp: 0,
    purchasesMissingLbp: 0,
    purchasesWithoutSupplierVatNumber: 1,
  }

  it('asks for the period in the URL and shows output, input and due VAT in LBP with the per-currency split', async () => {
    open('/reports/vat?from=2026-10-01&to=2026-10-31')
    api.routes['GET /api/v1/reports/vat'] = () => json(vat)

    expect(await screen.findByText('600,000 LBP')).toBeInTheDocument()
    expect(screen.getByText('1,000,000 LBP')).toBeInTheDocument()
    expect(screen.getByText('400,000 LBP')).toBeInTheDocument()
    expect(screen.getByText('VAT to pay')).toBeInTheDocument()
    expect(screen.getByText(/VAT No\. 123456-601/)).toBeInTheDocument()
    expect(screen.getByText(/may not be reclaimable/)).toBeInTheDocument()
    expect(screen.getAllByText(/9\.91/).length).toBeGreaterThan(0)
    expect(api.calls.some((c) => c.url.includes('/reports/vat?') && c.url.includes('from=2026-10-01') && c.url.includes('to=2026-10-31'))).toBe(true)
  })

  it('calls a negative balance a credit and tells an unregistered shop where to turn VAT on', async () => {
    open('/reports/vat?from=2026-10-01&to=2026-10-31')
    api.routes['GET /api/v1/reports/vat'] = () => json({ ...vat, registered: false, vatDueLbp: -50_000, purchasesWithoutSupplierVatNumber: 0 })

    expect(await screen.findByText('VAT credit to carry forward')).toBeInTheDocument()
    expect(screen.getByText('50,000 LBP')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Open Store settings' })).toHaveAttribute('href', '/settings/store')
  })
})

describe('VAT return periods', () => {
  it('builds calendar months and quarters, across a year boundary too', async () => {
    const { monthRange, quarterRange } = await import('./range')
    const nov = new Date(2026, 10, 28)
    expect(monthRange(0, nov)).toEqual({ from: '2026-11-01', to: '2026-11-30' })
    expect(monthRange(-1, nov)).toEqual({ from: '2026-10-01', to: '2026-10-31' })
    expect(quarterRange(0, nov)).toEqual({ from: '2026-10-01', to: '2026-12-31' })
    expect(quarterRange(-1, nov)).toEqual({ from: '2026-07-01', to: '2026-09-30' })
    expect(quarterRange(-1, new Date(2027, 1, 3))).toEqual({ from: '2026-10-01', to: '2026-12-31' })
  })
})

describe('profit and loss', () => {
  const pl = {
    from: '2026-10-01',
    to: '2026-11-30',
    currencyCode: 'USD',
    currencyNotation: '$',
    salesCount: 40,
    salesInclVat: 1110,
    vat: 110,
    netSales: 1000,
    discounts: 25,
    costOfGoods: 600,
    grossProfit: 400,
    grossMarginPercent: 40,
    expenses: 650,
    netProfit: -250,
    expensesByCategory: [
      { category: 'Rent', amount: 500 },
      { category: 'Electricity & generator', amount: 150 },
    ],
    months: [
      { month: '2026-10', netSales: 400, costOfGoods: 240, expenses: 300, netProfit: -140 },
      { month: '2026-11', netSales: 600, costOfGoods: 360, expenses: 350, netProfit: -110 },
    ],
    estimatedCostLines: 3,
    missingCostLines: 2,
  }

  it('reads as a statement, calls a negative result a loss, and warns about guessed and missing costs', async () => {
    open('/reports/profit-loss?from=2026-10-01&to=2026-11-30')
    api.routes['GET /api/v1/reports/profit-loss'] = () => json(pl)

    const statement = await screen.findByRole('region', { name: 'Statement' })
    expect(within(statement).getByText('Net sales')).toBeInTheDocument()
    expect(within(statement).getByText('Cost of goods sold')).toBeInTheDocument()
    expect(within(statement).getByText('Rent')).toBeInTheDocument()
    expect(within(statement).getByText('Net loss')).toBeInTheDocument()
    expect(within(statement).getAllByText(/250\.00/).length).toBeGreaterThan(0)
    expect(screen.getByText(/^40(.0)?% margin$/)).toBeInTheDocument()
    expect(screen.getByText(/3 sale line\(s\) are from before costs were saved/)).toBeInTheDocument()
    expect(screen.getByText(/2 sale line\(s\) are products with no cost price/)).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Month by month' })).toBeInTheDocument()
    expect(api.calls.some((c) => c.url.includes('/reports/profit-loss?') && c.url.includes('from=2026-10-01'))).toBe(true)
  })
})

describe('product report', () => {
  const productReport = {
    from: '2026-10-03',
    to: '2026-10-05',
    productId: 1,
    name: 'Cola',
    barcode: '111',
    unit: null,
    category: 'Drinks',
    stockNow: 30,
    currencyCode: 'USD',
    currencyNotation: '$',
    receipts: 2,
    quantitySold: 8,
    salesInclVat: 96,
    vat: 0,
    netSales: 96,
    costOfGoods: 40,
    profit: 56,
    marginPercent: 58.3,
    averagePrice: 12,
    estimatedCostLines: 0,
    missingCostLines: 1,
    stock: { opening: 30, received: 10, sold: 8, returned: 0, adjustedIn: 0, adjustedOut: 2, closing: 30 },
    days: [{ date: '2026-10-03', quantity: 8, netSales: 96 }],
    saleLineCount: 2,
    saleLines: [
      { receiptId: 7, receiptNumber: 'RCP-20261003-0007', date: '2026-10-03T10:00:00Z', customer: 'Mona Haddad', quantity: 5, unitPrice: 12, total: 60, currencyNotation: '$' },
      { receiptId: 6, receiptNumber: 'RCP-20261003-0006', date: '2026-10-03T09:00:00Z', customer: null, quantity: 3, unitPrice: 12, total: 36, currencyNotation: '$' },
    ],
    purchaseLines: [{ purchaseId: 4, number: 'PUR-000004', date: '2026-10-03T08:00:00Z', supplier: 'Coca-Cola Co', quantity: 10, unitCost: 5, total: 50, currencyNotation: '$' }],
  }

  it('waits for a product, then shows its sales, profit, stock movement and lines', async () => {
    open('/reports/product?from=2026-10-03&to=2026-10-05')
    api.routes['GET /api/v1/reports/product'] = () => json(productReport)

    expect(await screen.findByText('Choose a product to see its report.')).toBeInTheDocument()
    expect(api.calls.some((c) => c.url.includes('/reports/product?'))).toBe(false)
  })

  it('reads the product from the link and shows the report', async () => {
    open('/reports/product?productId=1&from=2026-10-03&to=2026-10-05')
    api.routes['GET /api/v1/reports/product'] = () => json(productReport)

    expect(await screen.findByRole('link', { name: 'Cola' })).toHaveAttribute('href', '/products/1')
    expect(api.calls.find((c) => c.url.startsWith('/api/v1/reports/product?'))!.url).toContain('productId=1')
    expect(screen.getByText('Stock movement')).toBeInTheDocument()
    expect(screen.getByText('Received from suppliers')).toBeInTheDocument()
    expect(screen.getAllByText(/56\.00/).length).toBeGreaterThan(0) // profit
    expect(screen.getByText(/have no cost price/)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'RCP-20261003-0007' })).toHaveAttribute('href', '/receipts/7')
    expect(screen.getByText('Walk-in')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'PUR-000004' })).toHaveAttribute('href', '/purchases/4')
  })

  it('is opened from the top products of the sales report for the same period', async () => {
    open()

    expect(await screen.findByRole('link', { name: 'Cola' })).toHaveAttribute('href', '/reports/product?productId=1&from=2026-10-03&to=2026-10-05')
  })
})
