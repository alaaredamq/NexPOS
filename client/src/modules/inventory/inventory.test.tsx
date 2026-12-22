import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import '@/core/i18n'
import { loadNamespaces, setLanguage } from '@/core/i18n'
import { Permissions } from '@/api/permissions'
import { toast } from '@/ui/toast'
import { fakeApi, json, mountModule, problem, sessionWith, stubMatchMedia, type FakeApi } from '../_shared/testApp'
import productRoutes from '../products/routes'
import inventoryRoutes from './routes'

// The Inventory page is part of the Products page now: its stock tools are tested there, the two reports on their own pages.
const routes = [...productRoutes, ...inventoryRoutes]

const item = (id: number, name: string, overrides = {}) => ({
  id,
  name,
  barcode: `BC${id}`,
  categoryName: 'Drinks',
  currentStock: 10,
  minimumStock: 5,
  maximumStock: 50,
  costPrice: 2,
  sellingPrice: 3,
  currencyNotation: '$',
  stockValue: 20,
  unit: 'piece',
  isActive: true,
  status: 'ok',
  ...overrides,
})

/** A row of the products list (what the merged page shows). */
const product = (id: number, name: string, overrides = {}) => ({
  id,
  name,
  barcode: `BC${id}`,
  categoryId: 1,
  categoryName: 'Drinks',
  effectiveVatTreatment: 'Standard',
  supplierId: 1,
  supplierName: null,
  currencyId: 1,
  currencyNotation: '$',
  purchasePrice: 2,
  sellingPrice: 3,
  stockQuantity: 10,
  unit: 'piece',
  isActive: true,
  isPack: false,
  stockLevel: 'ok',
  ...overrides,
})

const page = <T,>(items: T[]) => ({ items, total: items.length, page: 1, pageSize: 25 })
const summary = { totalProducts: 3, lowStockCount: 2, outOfStockCount: 1, totalStockValue: 1234.5, currencyNotation: '$' }
const noExpiry = { alertDays: 30, expiredBatches: 0, soonBatches: 0, batches: [] }

let api: FakeApi

beforeAll(async () => {
  stubMatchMedia()
  await loadNamespaces('common', 'inventory', 'print', 'products', 'expiry')
})

beforeEach(async () => {
  localStorage.clear()
  toast.clear()
  await setLanguage('en')
})
afterEach(() => vi.unstubAllGlobals())

const VIEW = [Permissions.Products_View, Permissions.Inventory_View]
const EDIT = [Permissions.Products_View, Permissions.Inventory_View, Permissions.Inventory_Edit]

function open(path: string, ...permissions: string[]) {
  return openAs(sessionWith(...permissions), path)
}

function openAs(session: ReturnType<typeof sessionWith>, path: string, expiry: unknown = noExpiry) {
  api = fakeApi(session)
  api.routes['GET /api/v1/products'] = () =>
    json(page([product(1, 'Cola'), product(2, 'Chips', { stockQuantity: 3, stockLevel: 'low' }), product(3, 'Water', { stockQuantity: 0, stockLevel: 'out' })]))
  api.routes['GET /api/v1/products/summary'] = () => json({ total: 3, active: 3, lowStock: 1, outOfStock: 1, lowStockThreshold: 5 })
  api.routes['GET /api/v1/products/lookups'] = () =>
    json({ categories: [{ id: 1, name: 'Drinks' }], suppliers: [], currencies: [], defaultSupplierId: 1, defaultCurrencyId: 1 })
  api.routes['GET /api/v1/expiry'] = () => json(expiry)
  api.routes['GET /api/v1/inventory/summary'] = () => json(summary)
  return mountModule(path, routes)
}

describe('products page as the stock page', () => {
  it('adds the stock value tile and both report links on Pro with Inventory.View', async () => {
    open('/products', ...VIEW)

    expect(await screen.findByText('Cola')).toBeInTheDocument()
    expect(await screen.findByText(/1,234.50/)).toBeInTheDocument()
    expect(screen.getByText('Total Stock Value')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Low Stock Report' })).toHaveAttribute('href', '/inventory/low-stock')
    expect(screen.getByRole('link', { name: 'Stock Value Report' })).toHaveAttribute('href', '/inventory/stock-value')
  })

  it('the old /inventory address opens the products page, and its low-stock link the filtered list', async () => {
    let router = open('/inventory', ...VIEW)
    await waitFor(() => expect(router.state.location.pathname).toBe('/products'))
    expect(await screen.findByText('Cola')).toBeInTheDocument()

    router = open('/inventory?filter=lowstock', ...VIEW)
    await waitFor(() => expect(router.state.location.search).toBe('?stock=low'))
  })

  it('a viewer sees no adjust or minimum buttons', async () => {
    open('/products', ...VIEW)
    await screen.findByText('Cola')

    expect(screen.queryByRole('button', { name: 'Adjust Stock' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Set Minimum Stock' })).not.toBeInTheDocument()
  })

  it('without Inventory.View the list still works, with no stock tools, and the reports bounce to forbidden', async () => {
    let router = open('/products', Permissions.Products_View, Permissions.Inventory_Edit)
    await screen.findByText('Cola')
    expect(screen.queryByText('Total Stock Value')).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Low Stock Report' })).not.toBeInTheDocument()
    expect(api.calls.some((c) => c.url.includes('/inventory/summary'))).toBe(false)

    router = open('/inventory/low-stock', Permissions.Products_View)
    await waitFor(() => expect(router.state.location.pathname).toBe('/forbidden'))
  })

  it('on Basic there are no stock tools, even with every permission', async () => {
    const basic = sessionWith(...EDIT)
    openAs({ ...basic, license: { ...basic.license, plan: 'Basic' } }, '/products')
    await screen.findByText('Cola')

    expect(screen.queryByRole('button', { name: 'Adjust Stock' })).not.toBeInTheDocument()
    expect(screen.queryByText('Total Stock Value')).not.toBeInTheDocument()
    expect(api.calls.some((c) => c.url.includes('/inventory/'))).toBe(false)
  })
})

describe('alerts above the list', () => {
  it('shows low and out of stock, and "Show them" filters the list', async () => {
    const router = open('/products', Permissions.Products_View)

    const alert = (await screen.findByText('Low on stock: 1')).closest('[role="status"]') as HTMLElement
    expect(within(alert).getByText('Out of stock: 1')).toBeInTheDocument()
    fireEvent.click(within(alert).getByRole('button', { name: 'Show them' }))

    await waitFor(() => expect(router.state.location.search).toBe('?stock=low'))
    expect(await within(alert).findByRole('button', { name: 'Show all products' })).toBeInTheDocument()
  })

  it('shows expired and soon-to-expire stock with the product names and a link to the expiry page', async () => {
    const batch = (id: number, productName: string, status: string) => ({
      id, productId: id, productName, barcode: null, expiryDate: '2026-12-20', daysLeft: 2, status, quantity: 1, initialQuantity: 1, unit: null,
    })
    openAs(sessionWith(Permissions.Products_View), '/products', {
      alertDays: 14,
      expiredBatches: 1,
      soonBatches: 4,
      batches: [batch(1, 'Milk', 'expired'), batch(2, 'Yogurt', 'soon'), batch(3, 'Cheese', 'soon'), batch(4, 'Labneh', 'soon'), batch(5, 'Milk', 'soon'), batch(6, 'Rice', 'ok')],
    })

    const alert = (await screen.findByText('Expired batches: 1')).closest('[role="status"]') as HTMLElement
    expect(within(alert).getByText('Expiring within 14 days: 4')).toBeInTheDocument()
    expect(within(alert).getByText('Milk, Yogurt, Cheese')).toBeInTheDocument()
    expect(alert).toHaveTextContent('and 1 more')
    expect(alert).not.toHaveTextContent('Rice')
    expect(within(alert).getByRole('link', { name: 'Open expiry dates' })).toHaveAttribute('href', '/expiry')
  })

  it('shows nothing when stock and dates are fine', async () => {
    openAs(sessionWith(Permissions.Products_View), '/products')
    api.routes['GET /api/v1/products/summary'] = () => json({ total: 3, active: 3, lowStock: 0, outOfStock: 0, lowStockThreshold: 5 })
    await screen.findByText('Cola')

    expect(screen.queryByText(/Low on stock/)).not.toBeInTheDocument()
    expect(screen.queryByText(/Expired batches/)).not.toBeInTheDocument()
  })
})

describe('adjust stock', () => {
  const openAdjust = async () => {
    open('/products', ...EDIT)
    await screen.findByText('Cola')
    fireEvent.click(screen.getAllByRole('button', { name: 'Adjust Stock' })[0]!)
    return screen.findByRole('dialog', { name: 'Adjust Stock' })
  }

  it('previews the new level and posts an add with the reason', async () => {
    const dialog = await openAdjust()
    api.routes['POST /api/v1/inventory/1/adjust'] = () => json({ previousStock: 10, newStock: 14.5, item: item(1, 'Cola', { currentStock: 14.5 }) })

    fireEvent.change(within(dialog).getByLabelText(/Quantity/), { target: { value: '4.5' } })
    expect(within(dialog).getByRole('status')).toHaveTextContent('14.5')
    fireEvent.change(within(dialog).getByLabelText('Reason for Adjustment'), { target: { value: ' delivery ' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(api.calls.find((c) => c.method === 'POST')?.body).toEqual({ type: 'add', quantity: 4.5, reason: 'delivery', expiryDate: null }))
    expect(await screen.findByText('Stock adjusted. New level: 14.5')).toBeInTheDocument()
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  })

  it('will not remove more than is in stock and never calls the API', async () => {
    const dialog = await openAdjust()

    fireEvent.click(within(dialog).getByRole('button', { name: 'Remove Stock' }))
    fireEvent.change(within(dialog).getByLabelText(/Quantity/), { target: { value: '11' } })

    expect(within(dialog).getByRole('status')).toHaveTextContent('Only 10 in stock')
    expect(within(dialog).getByRole('button', { name: 'Save' })).toBeDisabled()
    expect(api.calls.some((c) => c.method === 'POST')).toBe(false)
  })

  it('refuses a missing quantity without calling the API', async () => {
    const dialog = await openAdjust()

    fireEvent.click(within(dialog).getByRole('button', { name: 'Save' }))

    expect(await within(dialog).findByText('Enter a quantity greater than zero.')).toBeInTheDocument()
    expect(api.calls.some((c) => c.method === 'POST')).toBe(false)
  })

  it('shows the server error on the quantity field and keeps the dialog open', async () => {
    const dialog = await openAdjust()
    api.routes['POST /api/v1/inventory/1/adjust'] = () =>
      new Response(JSON.stringify({ status: 400, code: 'validation_failed', title: 'Invalid', errors: { quantity: ['Only 10 in stock'] } }), {
        status: 400,
        headers: { 'Content-Type': 'application/problem+json' },
      })

    fireEvent.change(within(dialog).getByLabelText(/Quantity/), { target: { value: '2' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save' }))

    expect(await within(dialog).findByText('Only 10 in stock')).toBeInTheDocument()
    expect(screen.getByRole('dialog', { name: 'Adjust Stock' })).toBeInTheDocument()
  })
})

describe('minimum stock', () => {
  it('puts the current minimum in the box and saves the new one', async () => {
    open('/products', ...EDIT)
    api.routes['GET /api/v1/products/1'] = () => json({ id: 1, name: 'Cola', minStockLevel: 5 })
    api.routes['PUT /api/v1/inventory/1/minimum-stock'] = () => json(item(1, 'Cola', { minimumStock: 8 }))
    await screen.findByText('Cola')

    fireEvent.click(screen.getAllByRole('button', { name: 'Set Minimum Stock' })[0]!)
    const dialog = await screen.findByRole('dialog', { name: 'Set Minimum Stock' })
    const box = within(dialog).getByLabelText(/Minimum Stock Level/)
    expect(box).toHaveValue('5')
    fireEvent.change(box, { target: { value: '8' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(api.calls.find((c) => c.method === 'PUT')?.body).toEqual({ minimumStock: 8 }))
    expect(await screen.findByText('Minimum stock level updated successfully')).toBeInTheDocument()
  })
})

describe('low stock report', () => {
  const report = {
    summary: { products: 2, outOfStock: 1, totalUnits: 3 },
    items: page([
      { id: 3, name: 'Water', description: 'Still', barcode: 'BC3', categoryName: null, currentStock: 0, minimumStock: 10, deficit: 10, unit: 'piece', priority: 'critical' },
      { id: 2, name: 'Chips', description: null, barcode: 'BC2', categoryName: 'Snacks', currentStock: 3, minimumStock: 10, deficit: 7, unit: null, priority: 'high' },
    ]),
  }

  it('lists the products with deficit and priority, from the server', async () => {
    open('/inventory/low-stock', ...EDIT)
    api.routes['GET /api/v1/inventory/reports/low-stock'] = () => json(report)

    expect(await screen.findByText('Water')).toBeInTheDocument()
    const table = screen.getByRole('table')
    expect(within(table).getByText('Critical')).toBeInTheDocument()
    expect(within(table).getByText('High')).toBeInTheDocument()
    expect(within(table).getByText('No Category')).toBeInTheDocument()
    expect(screen.getByText('Products with Low Stock')).toBeInTheDocument()
  })

  it('shows the printer message and a PDF fallback when the receipt printer is unavailable', async () => {
    open('/inventory/low-stock', ...EDIT)
    api.routes['GET /api/v1/inventory/reports/low-stock'] = () => json(report)
    api.routes['POST /api/v1/inventory/reports/low-stock/print'] = () => json({ printed: false, message: 'Printer is not connected', pdfUrl: '/api/v1/inventory/reports/low-stock.pdf' })
    await screen.findByText('Water')

    fireEvent.click(screen.getByRole('button', { name: 'Print on receipt printer' }))

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('Printer is not connected')
    expect(within(alert).getByRole('button', { name: 'Download PDF instead' })).toBeInTheDocument()
  })

  it('toasts when the printer accepted the job', async () => {
    open('/inventory/low-stock', ...EDIT)
    api.routes['GET /api/v1/inventory/reports/low-stock'] = () => json(report)
    api.routes['POST /api/v1/inventory/reports/low-stock/print'] = () => json({ printed: true, message: 'ok', pdfUrl: '/x.pdf' })
    await screen.findByText('Water')

    fireEvent.click(screen.getByRole('button', { name: 'Print on receipt printer' }))

    expect(await screen.findByText('Sent to the receipt printer')).toBeInTheDocument()
  })

  it('shows the all-clear when nothing is low', async () => {
    open('/inventory/low-stock', ...EDIT)
    api.routes['GET /api/v1/inventory/reports/low-stock'] = () => json({ summary: { products: 0, outOfStock: 0, totalUnits: 0 }, items: page([]) })

    expect(await screen.findByText('Great News!')).toBeInTheDocument()
  })
})

describe('stock value report', () => {
  it('shows the totals, both ranked lists and the share of each product', async () => {
    open('/inventory/stock-value', ...VIEW)
    api.routes['GET /api/v1/inventory/reports/stock-value'] = () =>
      json({
        totalProducts: 2,
        totalUnits: 15,
        totalValue: 300,
        averageValue: 150,
        currencyNotation: '$',
        byCategory: [{ label: 'Drinks', value: 200 }, { label: '', value: 100 }],
        topProducts: [{ label: 'Cola', value: 200 }],
        items: page([
          { id: 1, name: 'Cola', categoryName: 'Drinks', stockQuantity: 10, unit: 'piece', unitCost: 20, stockValue: 200, currencyNotation: '$', valuePercent: 66.7 },
          { id: 2, name: 'Chips', categoryName: null, stockQuantity: 5, unit: null, unitCost: 20, stockValue: 100, currencyNotation: '$', valuePercent: 33.3 },
        ]),
      })

    expect(await screen.findByRole('table')).toBeInTheDocument()
    expect(await screen.findByText(/66.7%/)).toBeInTheDocument()
    expect(screen.getByText(/300.00/, { selector: '.tabular-nums' })).toBeInTheDocument()
    // The category with an empty label is the "no category" bucket.
    const byCategory = screen.getByRole('region', { name: 'Stock Value by Category' })
    expect(within(byCategory).getByText('No Category')).toBeInTheDocument()
    expect(within(byCategory).getByText(/200.00/)).toBeInTheDocument()
  })

  it('surfaces an API failure with a retry', async () => {
    open('/inventory/stock-value', ...VIEW)
    api.routes['GET /api/v1/inventory/reports/stock-value'] = () => problem(400, 'bad_request', 'It broke')

    expect(await screen.findByText('It broke')).toBeInTheDocument()
  })
})
