import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import '@/core/i18n'
import { loadNamespaces, setLanguage } from '@/core/i18n'
import { Permissions } from '@/api/permissions'
import { toast } from '@/ui/toast'
import { fakeApi, json, mountModule, problem, sessionWith, stubMatchMedia, type FakeApi } from '../_shared/testApp'
import { readListParams, vatInside, writeListParams } from './api'
import routes from './routes'

const expense = (id: number, overrides = {}) => ({
  id,
  number: `EXP-${String(id).padStart(6, '0')}`,
  expenseDate: '2026-11-20T10:00:00Z',
  category: 'Rent',
  payee: 'Landlord',
  reference: 'B-7',
  notes: null,
  amount: 400,
  currencyId: 1,
  currencyCode: 'USD',
  currencyNotation: '$',
  vatAmount: 0,
  payeeVatNumber: null,
  paidFrom: 'bank',
  status: 'recorded',
  createdBy: 'Layla Admin',
  cancelledAt: null,
  cancelledBy: null,
  cancelReason: null,
  ...overrides,
})

const summary = {
  count: 2,
  cancelledCount: 1,
  totals: [{ currencyCode: 'USD', currencyNotation: '$', total: 450, vat: 0 }],
  categories: [
    { category: 'Rent', currencyNotation: '$', count: 1, total: 400 },
    { category: 'Electricity & generator', currencyNotation: '$', count: 1, total: 50 },
  ],
}

const options = {
  categories: ['Rent', 'Salaries', 'Electricity & generator'],
  currencies: [
    { id: 1, code: 'USD', notation: '$' },
    { id: 3, code: 'LBP', notation: 'ل.ل' },
  ],
  defaultCurrencyId: 1,
  hasWhishWallet: false,
}

const page = <T,>(items: T[]) => ({ items, total: items.length, page: 1, pageSize: 25 })

let api: FakeApi

beforeAll(async () => {
  stubMatchMedia()
  await loadNamespaces('common', 'expenses')
})

beforeEach(async () => {
  localStorage.clear()
  toast.clear()
  await setLanguage('en')
})
afterEach(() => vi.unstubAllGlobals())

const ALL = [Permissions.Expenses_View, Permissions.Expenses_Manage]

function open(path: string, permissions: string[] = ALL, vat = { registered: false, ratePercent: 11 }) {
  api = fakeApi({ ...sessionWith(...permissions), vat })
  api.routes['GET /api/v1/expenses'] = () => json(page([expense(2), expense(1, { category: 'Electricity & generator', amount: 50, paidFrom: 'drawer' })]))
  api.routes['GET /api/v1/expenses/summary'] = () => json(summary)
  api.routes['GET /api/v1/expenses/options'] = () => json(options)
  api.routes['GET /api/v1/expenses/2'] = () => json(expense(2))
  return mountModule(path, routes)
}

describe('url state', () => {
  it('round-trips the filters and leaves the defaults out of the URL', () => {
    const params = readListParams(new URLSearchParams('q=gen&category=Rent&status=cancelled&from=2026-11-01&to=2026-11-30&page=2'))
    expect(params).toMatchObject({ q: 'gen', category: 'Rent', status: 'cancelled', from: '2026-11-01', to: '2026-11-30', page: 2, sort: 'date', dir: 'desc' })
    expect(writeListParams({ ...params, page: 1 }).toString()).toBe('q=gen&status=cancelled&category=Rent&from=2026-11-01&to=2026-11-30')
  })

  it('works out the VAT inside an amount, cent-rounded', () => {
    expect(vatInside(111, 11)).toBe(11)
    expect(vatInside(10, 11)).toBe(0.99)
    expect(vatInside(0, 11)).toBe(0)
  })
})

describe('expenses list', () => {
  it('shows the rows, the totals and the categories, and filters by a category', async () => {
    const router = open('/expenses')

    expect(await screen.findByText('EXP-000002')).toBeInTheDocument()
    expect(screen.getAllByText(/450\.00/).length).toBeGreaterThan(0)
    const byCategory = screen.getByRole('region', { name: 'By category' })
    fireEvent.click(within(byCategory).getByRole('button', { name: /Electricity & generator/ }))

    await waitFor(() => expect(router.state.location.search).toContain('category=Electricity'))
    await waitFor(() => expect(api.calls.some((c) => c.url.includes('/expenses?') && c.url.includes('category=Electricity'))).toBe(true))
  })

  it('offers no "new expense" to someone who may only look', async () => {
    open('/expenses', [Permissions.Expenses_View])

    await screen.findByText('EXP-000002')
    expect(screen.queryByRole('button', { name: 'New expense' })).not.toBeInTheDocument()
  })

  it('records an expense paid from the open drawer, sending exactly what was typed', async () => {
    open('/expenses')
    api.routes['POST /api/v1/expenses'] = () => json(expense(3, { number: 'EXP-000003', paidFrom: 'drawer' }), 201)
    fireEvent.click(await screen.findByRole('button', { name: 'New expense' }))
    const dialog = await screen.findByRole('dialog')

    fireEvent.change(within(dialog).getByLabelText(/^Category/), { target: { value: 'Electricity & generator' } })
    fireEvent.change(within(dialog).getByLabelText(/^Amount/), { target: { value: '75' } })
    fireEvent.change(within(dialog).getByLabelText(/^Paid to/), { target: { value: ' Abu Ali generator ' } })
    // The session's drawer is open, so the cash drawer is the default way it was paid.
    expect(within(dialog).getByRole('button', { name: 'Cash drawer' })).toHaveAttribute('aria-pressed', 'true')
    // Not VAT-registered: no VAT field.
    expect(within(dialog).queryByLabelText(/VAT on the bill/)).not.toBeInTheDocument()

    fireEvent.click(within(dialog).getByRole('button', { name: 'Save expense' }))

    await waitFor(() =>
      expect(api.calls.find((c) => c.method === 'POST')?.body).toMatchObject({
        category: 'Electricity & generator',
        amount: 75,
        currencyId: 1,
        paidFrom: 'drawer',
        payee: 'Abu Ali generator',
        vatAmount: 0,
      }),
    )
    expect(await screen.findByText('Expense EXP-000003 saved')).toBeInTheDocument()
  })

  it('for a VAT-registered shop, fills in the VAT inside the amount and refuses Whish without a wallet', async () => {
    open('/expenses', ALL, { registered: true, ratePercent: 11 })
    fireEvent.click(await screen.findByRole('button', { name: 'New expense' }))
    const dialog = await screen.findByRole('dialog')

    fireEvent.change(within(dialog).getByLabelText(/^Category/), { target: { value: 'Rent' } })
    fireEvent.change(within(dialog).getByLabelText(/^Amount/), { target: { value: '111' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'VAT 11%' }))
    expect(within(dialog).getByLabelText(/VAT on the bill/)).toHaveValue('11')

    fireEvent.click(within(dialog).getByRole('button', { name: 'Whish' }))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save expense' }))

    expect(await within(dialog).findByText(/no Whish wallet set up/)).toBeInTheDocument()
    expect(api.calls.some((c) => c.method === 'POST')).toBe(false)
  })
})

describe('expense details', () => {
  it('cancels with a reason and says the money movement stays', async () => {
    open('/expenses/2')
    api.routes['GET /api/v1/expenses/2'] = () => json(expense(2, { paidFrom: 'drawer' }))
    api.routes['POST /api/v1/expenses/2/cancel'] = () => json(expense(2, { status: 'cancelled', cancelReason: 'typed twice', cancelledBy: 'Layla Admin', cancelledAt: '2026-11-21T10:00:00Z' }))

    fireEvent.click(await screen.findByRole('button', { name: 'Cancel expense' }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText(/cash drop it made stays/)).toBeInTheDocument()
    fireEvent.change(within(dialog).getByLabelText(/Reason/), { target: { value: 'typed twice' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel expense' }))

    await waitFor(() => expect(api.calls.find((c) => c.method === 'POST')?.body).toEqual({ reason: 'typed twice' }))
  })

  it('shows the server refusal in the dialog', async () => {
    open('/expenses/2')
    api.routes['POST /api/v1/expenses/2/cancel'] = () => problem(409, 'already_cancelled', 'This expense is already cancelled.')

    fireEvent.click(await screen.findByRole('button', { name: 'Cancel expense' }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel expense' }))

    expect(await within(dialog).findByText('This expense is already cancelled.')).toBeInTheDocument()
  })
})
