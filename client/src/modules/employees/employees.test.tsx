import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import '@/core/i18n'
import { loadNamespaces, setLanguage } from '@/core/i18n'
import { Permissions } from '@/api/permissions'
import { fakeApi, json, mountModule, sessionWith, stubMatchMedia, type FakeApi } from '../_shared/testApp'
import routes from './routes'

const employee = { id: 3, firstName: 'Rami', lastName: 'Khoury', name: 'Rami Khoury', phone: null, position: 'Cashier', hireDate: null, monthlySalary: 600, currencyId: 1, currencyNotation: '$', isActive: true, notes: null }
const row = { employeeId: 3, name: 'Rami Khoury', position: 'Cashier', isActive: true, currencyNotation: '$', salary: 600, bonuses: 0, deductions: 0, due: 600, salaryPaid: 0, advances: 100, paid: 100, left: 500, absentDays: 2 }
const morning = { id: 5, name: 'Morning', start: '08:00', end: '16:00', lengthMinutes: 480, isActive: true }
const todayText = () => {
  const d = new Date()
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}
const shiftToday = () => ({ employeeId: 3, day: todayText(), shiftId: 5, shiftName: 'Morning', start: '08:00', end: '16:00' })
const boardRow = (over: Record<string, unknown> = {}) => ({
  employeeId: 3, name: 'Rami Khoury', position: 'Cashier', day: todayText(), shift: shiftToday(), status: null, clockIn: null, clockOut: null,
  clockOutNextDay: false, notes: null, lateMinutes: null, workedMinutes: null, atWork: false, attachmentCount: 0, ...over,
})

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

function openAt(path: string, ...permissions: string[]) {
  api = fakeApi(sessionWith(...permissions))
  api.routes['GET /api/v1/employees/payroll'] = (_init, url) => json({ month: new URL(url, 'http://x').searchParams.get('month'), rows: [row] })
  api.routes['GET /api/v1/employees'] = () => json([employee])
  api.routes['GET /api/v1/employees/3/payments'] = () =>
    json([{ id: 9, employeeId: 3, type: 'advance', month: '2026-11', amount: 100, paidAt: '2026-11-10T10:00:00Z', expenseId: 40, notes: null, isCancelled: false }])
  api.routes['POST /api/v1/employees/3/payments'] = () => json({ id: 10, employeeId: 3, type: 'salary', month: '2026-11', amount: 500, paidAt: '2026-11-29T10:00:00Z', expenseId: 41, notes: null, isCancelled: false }, 201)
  api.routes['GET /api/v1/pos/currencies'] = () => json([{ id: 1, code: 'USD', name: 'US Dollar', notation: '$', rateToUsd: 1, isDefault: true }])
  api.routes['GET /api/v1/employees/user-options'] = () =>
    json([
      { id: 2, username: 'sara', name: 'Sara Nasr', role: 'Cashier', isActive: true, employeeId: null, employeeName: null },
      { id: 4, username: 'omar', name: 'Omar Fares', role: 'Cashier', isActive: true, employeeId: 8, employeeName: 'Omar Fares' },
    ])
  api.routes['PUT /api/v1/employees/3'] = () => json({ ...employee, userId: 2, username: 'sara', userRole: 'Cashier' })
  api.routes['GET /api/v1/employees/shifts'] = () => json([morning])
  api.routes['GET /api/v1/employees/rota'] = () => json([shiftToday()])
  api.routes['PUT /api/v1/employees/3/rota/' + todayText()] = () => json(shiftToday())
  api.routes['POST /api/v1/employees/rota/copy-week'] = () => json({ added: 4 })
  api.routes['GET /api/v1/employees/attendance'] = () => json({ day: todayText(), isToday: true, rows: [boardRow()] })
  api.routes['GET /api/v1/employees/attendance/month'] = (_init, url) =>
    json({
      month: new URL(url, 'http://x').searchParams.get('month'),
      rows: [{ employeeId: 3, name: 'Rami Khoury', position: 'Cashier', isActive: true, scheduledDays: 20, presentDays: 17, absentDays: 2, leaveDays: 1, sickDays: 0, missingDays: 0, lateDays: 3, lateMinutes: 45, workedMinutes: 8100, scheduledMinutes: 9600 }],
    })
  api.routes['POST /api/v1/employees/3/clock-in'] = () => json(boardRow({ status: 'present', clockIn: '08:05', lateMinutes: 5, atWork: true }))
  api.routes['PUT /api/v1/employees/3/attendance/' + todayText()] = () => json(boardRow({ status: 'absent' }))
  api.routes['POST /api/v1/employees/3/attendance/' + todayText() + '/attachments'] = () =>
    json({ id: 21, fileName: 'report.pdf', contentType: 'application/pdf', sizeBytes: 2048, note: null, addedBy: 'layla', createdAt: '2026-11-30T09:00:00Z', url: '' }, 201)
  api.routes['GET /api/v1/employees/3/attendance/' + todayText() + '/attachments'] = () =>
    json([{ id: 20, fileName: 'sick-note.pdf', contentType: 'application/pdf', sizeBytes: 4096, note: null, addedBy: 'layla', createdAt: '2026-11-30T09:00:00Z', url: '' }])
  api.routes['DELETE /api/v1/employees/3/attendance/' + todayText() + '/attachments/20'] = () => new Response(null, { status: 204 })
  return mountModule(path, routes)
}

const open = (...permissions: string[]) => openAt('/employees', ...permissions)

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

  it('shows absent days on the payroll and in the deduction dialog', async () => {
    open(Permissions.Employees_View, Permissions.Employees_Manage)

    expect((await screen.findAllByText('Rami Khoury')).length).toBeGreaterThan(0)
    fireEvent.click(screen.getByRole('button', { name: 'Pay' }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.click(within(dialog).getByRole('button', { name: 'Deduction' }))
    expect(within(dialog).getByText('Days absent this month: 2')).toBeInTheDocument()
  })
})

describe('app login', () => {
  it("links an employee to a user who is not another employee's login", async () => {
    open(Permissions.Employees_View, Permissions.Employees_Manage)

    fireEvent.click(await screen.findByRole('button', { name: 'Edit' }))
    const dialog = await screen.findByRole('dialog')
    const select = within(dialog).getByLabelText('App login') as HTMLSelectElement
    await waitFor(() => expect(select.options).toHaveLength(3))
    expect(within(select).getByRole('option', { name: /omar.*linked to Omar Fares/ })).toBeDisabled()

    fireEvent.change(select, { target: { value: '2' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save' }))
    await waitFor(() => expect(api.calls.some((c) => c.method === 'PUT' && c.url === '/api/v1/employees/3')).toBe(true))
    expect(api.calls.find((c) => c.method === 'PUT')!.body).toMatchObject({ userId: 2 })
  })
})

describe('attendance', () => {
  it("clocks someone in from today's board and adds up the month", async () => {
    openAt('/employees/attendance', Permissions.Employees_View, Permissions.Employees_Manage)

    expect((await screen.findAllByText('Rami Khoury')).length).toBeGreaterThan(0)
    expect(screen.getAllByText('Morning').length).toBeGreaterThan(0)
    expect(await screen.findByText('3× (45 min)')).toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: 'Clock in' }))
    await waitFor(() => expect(api.calls.some((c) => c.method === 'POST' && c.url === '/api/v1/employees/3/clock-in')).toBe(true))
  })

  it('records a day as absent', async () => {
    openAt('/employees/attendance', Permissions.Employees_View, Permissions.Employees_Manage)

    expect((await screen.findAllByText('Rami Khoury')).length).toBeGreaterThan(0)
    fireEvent.click(screen.getByRole('button', { name: 'Edit' }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.click(within(dialog).getByRole('button', { name: 'Absent' }))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(api.calls.some((c) => c.method === 'PUT' && c.url === `/api/v1/employees/3/attendance/${todayText()}`)).toBe(true))
    const body = api.calls.find((c) => c.method === 'PUT')!.body as Record<string, unknown>
    expect(body).toMatchObject({ status: 'absent', clockIn: null, clockOut: null })
  })

  it('keeps a medical report with a sick day, sent once the day is saved', async () => {
    openAt('/employees/attendance', Permissions.Employees_View, Permissions.Employees_Manage)

    expect((await screen.findAllByText('Rami Khoury')).length).toBeGreaterThan(0)
    fireEvent.click(screen.getByRole('button', { name: 'Edit' }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.click(within(dialog).getByRole('button', { name: 'Sick' }))
    const report = new File(['%PDF-1.4'], 'report.pdf', { type: 'application/pdf' })
    fireEvent.change(within(dialog).getByLabelText('Attach file'), { target: { files: [report] } })
    expect(within(dialog).getByText('report.pdf')).toBeInTheDocument()
    expect(within(dialog).getByText(/added when you save/)).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save' }))

    const url = `/api/v1/employees/3/attendance/${todayText()}/attachments`
    await waitFor(() => expect(api.calls.some((c) => c.method === 'POST' && c.url === url)).toBe(true))
    const put = api.calls.findIndex((c) => c.method === 'PUT')
    const post = api.calls.findIndex((c) => c.method === 'POST' && c.url === url)
    expect(put).toBeGreaterThanOrEqual(0)
    expect(post).toBeGreaterThan(put) // the day first, then its file
  })

  it("lists and removes the documents of a day that has them", async () => {
    openAt('/employees/attendance', Permissions.Employees_View, Permissions.Employees_Manage)
    api.routes['GET /api/v1/employees/attendance'] = () => json({ day: todayText(), isToday: true, rows: [boardRow({ status: 'sick', attachmentCount: 1 })] })

    expect(await screen.findByText('Files: 1')).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Edit' }))
    const dialog = await screen.findByRole('dialog')
    expect(await within(dialog).findByText('sick-note.pdf')).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Remove' }))
    const ask = await screen.findByRole('dialog', { name: 'Remove this file?' })
    fireEvent.click(within(ask).getByRole('button', { name: 'Remove' }))
    await waitFor(() => expect(api.calls.some((c) => c.method === 'DELETE' && c.url.endsWith('/attachments/20'))).toBe(true))
  })

  it('shows the board without clock buttons to someone who cannot manage staff', async () => {
    openAt('/employees/attendance', Permissions.Employees_View)

    expect((await screen.findAllByText('Rami Khoury')).length).toBeGreaterThan(0)
    expect(screen.queryByRole('button', { name: 'Clock in' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Edit' })).toBeNull()
  })
})

describe('shifts and rota', () => {
  it("puts someone on a shift for a day and copies last week's rota", async () => {
    openAt('/employees/shifts', Permissions.Employees_View, Permissions.Employees_Manage)

    expect(await screen.findByText('08:00–16:00')).toBeInTheDocument()
    const cells = await screen.findAllByRole('combobox')
    expect(cells).toHaveLength(7)

    const today = cells.find((c) => (c as HTMLSelectElement).value === '5')!
    fireEvent.change(today, { target: { value: '' } })
    await waitFor(() => expect(api.calls.some((c) => c.method === 'PUT' && c.url === `/api/v1/employees/3/rota/${todayText()}`)).toBe(true))
    expect(api.calls.find((c) => c.method === 'PUT')!.body).toEqual({ shiftId: null })

    fireEvent.click(screen.getByRole('button', { name: 'Copy last week' }))
    await waitFor(() => expect(api.calls.some((c) => c.method === 'POST' && c.url === '/api/v1/employees/rota/copy-week')).toBe(true))
  })

  it('adds a night shift', async () => {
    openAt('/employees/shifts', Permissions.Employees_View, Permissions.Employees_Manage)
    api.routes['POST /api/v1/employees/shifts'] = () => json({ id: 6, name: 'Night', start: '22:00', end: '06:00', lengthMinutes: 480, isActive: true }, 201)

    fireEvent.click(await screen.findByRole('button', { name: 'Add shift' }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByLabelText('Name'), { target: { value: 'Night' } })
    fireEvent.change(within(dialog).getByLabelText('Starts'), { target: { value: '22:00' } })
    fireEvent.change(within(dialog).getByLabelText('Ends'), { target: { value: '06:00' } })
    expect(within(dialog).getByText(/Ends the next day/)).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(api.calls.some((c) => c.method === 'POST' && c.url === '/api/v1/employees/shifts')).toBe(true))
    expect(api.calls.find((c) => c.method === 'POST')!.body).toMatchObject({ name: 'Night', start: '22:00', end: '06:00' })
  })
})
