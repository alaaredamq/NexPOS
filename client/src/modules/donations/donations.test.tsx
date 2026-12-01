import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import '@/core/i18n'
import { loadNamespaces, setLanguage } from '@/core/i18n'
import { Permissions } from '@/api/permissions'
import { fakeApi, json, mountModule, sessionWith, stubMatchMedia, type FakeApi } from '../_shared/testApp'
import routes from './routes'

const donation = {
  id: 4,
  number: 'DON-000004',
  kind: 'goods',
  date: '2026-11-28T10:00:00Z',
  recipient: 'Saint Joseph association',
  notes: null,
  totalCost: 12,
  status: 'recorded',
  cancelReason: null,
  lines: [{ productId: 7, productName: 'Rice 1kg', barcode: '111', unit: 'piece', quantity: 6, unitCost: 2 }],
}

let api: FakeApi

beforeAll(async () => {
  stubMatchMedia()
  await loadNamespaces('common', 'donations')
})

beforeEach(async () => {
  localStorage.clear()
  await setLanguage('en')
})
afterEach(() => vi.unstubAllGlobals())

function open(...permissions: string[]) {
  api = fakeApi(sessionWith(...permissions))
  api.routes['GET /api/v1/donations'] = () => json([donation])
  api.routes['POST /api/v1/donations/4/cancel'] = () => json({ ...donation, status: 'cancelled' })
  return mountModule('/donations', routes)
}

describe('donations', () => {
  it('lists the donations with their goods and cancels one after asking', async () => {
    open(Permissions.Products_View, Permissions.Products_Edit)

    expect(await screen.findByText('DON-000004')).toBeInTheDocument()
    expect(screen.getByText('Saint Joseph association')).toBeInTheDocument()
    expect(screen.getByText(/Rice 1kg × 6/)).toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: 'Cancel donation' }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText('Its goods go back into stock.')).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Yes, cancel it' }))
    await waitFor(() => expect(api.calls.some((c) => c.method === 'POST' && c.url === '/api/v1/donations/4/cancel')).toBe(true))
  })

  it('offers no giving or cancelling without Products.Edit', async () => {
    open(Permissions.Products_View)

    expect(await screen.findByText('DON-000004')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'New donation' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Cancel donation' })).toBeNull()
  })

  it('refuses an empty donation before asking the server', async () => {
    open(Permissions.Products_View, Permissions.Products_Edit)

    fireEvent.click(await screen.findByRole('button', { name: 'New donation' }))
    const dialog = await screen.findByRole('dialog', { name: 'New donation' })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Give away' }))

    expect(await within(dialog).findByText('Add at least one product.')).toBeInTheDocument()
    expect(api.calls.some((c) => c.method === 'POST' && c.url === '/api/v1/donations')).toBe(false)
  })

  it('gives an amount of money with no products, from the open drawer by default', async () => {
    open(Permissions.Products_View, Permissions.Products_Edit)
    api.routes['GET /api/v1/donations/options'] = () => json({ currencies: [{ id: 1, code: 'USD', notation: '$' }], defaultCurrencyId: 1, hasWhishWallet: false })
    api.routes['POST /api/v1/donations'] = () =>
      json({ ...donation, id: 5, number: 'DON-000005', kind: 'money', amount: 50, currencyId: 1, currencyNotation: '$', paidFrom: 'drawer', lines: [] }, 201)

    fireEvent.click(await screen.findByRole('button', { name: 'New donation' }))
    const dialog = await screen.findByRole('dialog', { name: 'New donation' })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Money' }))
    expect(within(dialog).queryByText('Add a product')).toBeNull()
    expect(within(dialog).getByRole('button', { name: 'Cash drawer' })).toHaveAttribute('aria-pressed', 'true')

    fireEvent.click(within(dialog).getByRole('button', { name: 'Give away' }))
    expect(await within(dialog).findByText('Type an amount above zero.')).toBeInTheDocument()

    fireEvent.change(within(dialog).getByLabelText(/^Amount/), { target: { value: '50' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Give away' }))
    await waitFor(() =>
      expect(api.calls.find((c) => c.method === 'POST' && c.url === '/api/v1/donations')?.body).toMatchObject({
        kind: 'money',
        amount: 50,
        currencyId: 1,
        paidFrom: 'drawer',
      }),
    )
    expect(await screen.findByText('Donation DON-000005 saved')).toBeInTheDocument()
  })
})
