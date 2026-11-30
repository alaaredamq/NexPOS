import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import '@/core/i18n'
import { loadNamespaces, setLanguage } from '@/core/i18n'
import { Permissions } from '@/api/permissions'
import { fakeApi, json, mountModule, sessionWith, stubMatchMedia, type FakeApi } from '../_shared/testApp'
import routes from './routes'

const employee = { id: 3, firstName: 'Rami', lastName: 'Khoury', name: 'Rami Khoury', phone: null, position: 'Cashier', hireDate: null, monthlySalary: 600, currencyId: 1, currencyNotation: '$', isActive: true, notes: null }
const row = { employeeId: 3, name: 'Rami Khoury', position: 'Cashier', isActive: true, currencyNotation: '$', salary: 600, bonuses: 0, deductions: 0, due: 600, salaryPaid: 0, advances: 100, paid: 100, left: 500 }

let api: FakeApi

beforeAll(async () => {
  stubMatchMedia()
  await loadNamespaces('common', 'employees')
})

beforeEach(async () => {
  localStorage.clear()
  await setLanguage('en')
})
afterEach(() => vi.unstubAllGlobals())

function open(...permissions: string[]) {
  api = fakeApi(sessionWith(...permissions))
  api.routes['GET /api/v1/employees/payroll'] = (_init, url) => json({ month: new URL(url, 'http://x').searchParams.get('month'), rows: [row] })
  api.routes['GET /api/v1/employees'] = () => json([employee])
  api.routes['GET /api/v1/employees/3/payments'] = () =>
    json([{ id: 9, employeeId: 3, type: 'advance', month: '2026-11', amount: 100, paidAt: '2026-11-10T10:00:00Z', expenseId: 40, notes: null, isCancelled: false }])
  api.routes['POST /api/v1/employees/3/payments'] = () => json({ id: 10, employeeId: 3, type: 'salary', month: '2026-11', amount: 500, paidAt: '2026-11-29T10:00:00Z', expenseId: 41, notes: null, isCancelled: false }, 201)
  api.routes['GET /api/v1/pos/currencies'] = () => json([{ id: 1, code: 'USD', name: 'US Dollar', notation: '$', rateToUsd: 1, isDefault: true }])
  return mountModule('/employees', routes)
}

describe('employees', () => {
  it("shows the month's payroll and pays what is left as a salary", async () => {
    open(Permissions.Employees_View, Permissions.Employees_Manage)

    expect((await screen.findAllByText('Rami Khoury')).length).toBeGreaterThan(0)
    expect(screen.getAllByText(/500\.00/).length).toBeGreaterThan(0)

    fireEvent.click(screen.getByRole('button', { name: 'Pay' }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText(/Left to pay this month/)).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Pay' }))

    await waitFor(() => expect(api.calls.some((c) => c.method === 'POST' && c.url === '/api/v1/employees/3/payments')).toBe(true))
    const body = api.calls.find((c) => c.method === 'POST')!.body as Record<string, unknown>
    expect(body).toMatchObject({ type: 'salary', amount: 500, paidFrom: 'drawer' })
    expect(body.month).toMatch(/^\d{4}-\d{2}$/)
  })

  it('shows the pay history, and only the payroll to someone who cannot pay', async () => {
    open(Permissions.Employees_View)

    expect((await screen.findAllByText('Rami Khoury')).length).toBeGreaterThan(0)
    expect(screen.queryByRole('button', { name: 'Pay' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Add employee' })).toBeNull()

    fireEvent.click(screen.getByRole('button', { name: 'History' }))
    const dialog = await screen.findByRole('dialog', { name: 'Pay history: Rami Khoury' })
    expect(await within(dialog).findByText('Advance')).toBeInTheDocument()
    expect(within(dialog).queryByRole('button', { name: 'Cancel' })).toBeNull()
  })
})
