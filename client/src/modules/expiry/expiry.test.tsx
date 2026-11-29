import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClientProvider } from '@tanstack/react-query'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import '@/core/i18n'
import { loadNamespaces, setLanguage } from '@/core/i18n'
import { Permissions } from '@/api/permissions'
import { queryClient, queryKeys } from '@/api/queryClient'
import { makeSession } from '@/test/sessionFixture'
import { UiHost } from '@/ui/UiHost'
import { fakeApi, json, mountModule, sessionWith, stubMatchMedia, type FakeApi } from '../_shared/testApp'
import { ProductExpiryCard } from './ProductExpiryCard'
import routes from './routes'

const batch = (id: number, expiryDate: string, quantity: number, daysLeft: number, status: string) => ({
  id,
  productId: 7,
  productName: 'Laziza',
  barcode: '528',
  unit: 'piece',
  expiryDate,
  quantity,
  initialQuantity: quantity,
  purchaseId: null,
  note: null,
  daysLeft,
  status,
})

const overview = {
  alertDays: 30,
  expiredBatches: 1,
  soonBatches: 1,
  batches: [batch(1, '2026-11-27', 4, -2, 'expired'), batch(2, '2026-12-09', 20, 10, 'soon')],
}

let api: FakeApi

beforeAll(async () => {
  stubMatchMedia()
  await loadNamespaces('common', 'expiry')
})

beforeEach(async () => {
  localStorage.clear()
  await setLanguage('en')
})
afterEach(() => vi.unstubAllGlobals())

describe('expiry page', () => {
  function open(...permissions: string[]) {
    api = fakeApi(sessionWith(...permissions))
    api.routes['GET /api/v1/expiry'] = () => json(overview)
    api.routes['PUT /api/v1/expiry/settings'] = () => json({ alertDays: 15 })
    return mountModule('/expiry', routes)
  }

  it('lists each batch on its own row with when it expires, and asks for the alert period by default', async () => {
    open(Permissions.Products_View, Permissions.Settings_Edit)

    expect((await screen.findAllByRole('link', { name: 'Laziza' })).length).toBe(2)
    expect(screen.getByText('Expired 2 day(s) ago')).toBeInTheDocument()
    expect(screen.getByText('In 10 day(s)')).toBeInTheDocument()
    await waitFor(() => expect(api.calls.some((c) => c.url.startsWith('/api/v1/expiry?withinDays=30'))).toBe(true))

    fireEvent.click(screen.getByRole('radio', { name: 'All dates' }))
    await waitFor(() => expect(api.calls.some((c) => c.url === '/api/v1/expiry')).toBe(true))
  })

  it('saves the alert period', async () => {
    open(Permissions.Products_View, Permissions.Settings_Edit)

    const days = await screen.findByLabelText('Days before the expiry date')
    fireEvent.change(days, { target: { value: '15' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(api.calls.find((c) => c.method === 'PUT')?.body).toEqual({ alertDays: 15 }))
  })

  it('only tells the period to someone who cannot change settings', async () => {
    open(Permissions.Products_View)

    expect(await screen.findByText('You are alerted 30 days before an expiry date.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Save' })).toBeNull()
  })
})

describe('product expiry card', () => {
  function renderCard(...permissions: string[]) {
    api = fakeApi()
    api.routes['GET /api/v1/expiry/products/7'] = () =>
      json({ productId: 7, stock: 30, undated: 6, alertDays: 30, batches: [batch(2, '2026-12-09', 20, 10, 'soon'), batch(3, '2027-01-08', 4, 40, 'ok')] })
    api.routes['POST /api/v1/expiry/products/7/batches'] = () => json({ productId: 7, stock: 30, undated: 2, alertDays: 30, batches: [] })
    queryClient.clear()
    queryClient.setQueryData(queryKeys.session, makeSession({ permissions }))
    render(
      <QueryClientProvider client={queryClient}>
        <ProductExpiryCard productId={7} />
        <UiHost />
      </QueryClientProvider>,
    )
  }

  it('shows each date with its units and the undated rest, and dates undated units', async () => {
    renderCard(Permissions.Products_View, Permissions.Products_Edit)

    expect(await screen.findByText('20 unit(s)')).toBeInTheDocument()
    expect(screen.getByText('4 unit(s)')).toBeInTheDocument()
    expect(screen.getByText('Without a date: 6')).toBeInTheDocument()

    fireEvent.change(screen.getByLabelText('Expiry date'), { target: { value: '2027-02-01' } })
    fireEvent.change(screen.getAllByLabelText('Units').at(-1)!, { target: { value: '4' } })
    fireEvent.click(screen.getByRole('button', { name: 'Give a date' }))

    await waitFor(() => expect(api.calls.find((c) => c.method === 'POST')?.body).toEqual({ expiryDate: '2027-02-01', quantity: 4 }))
  })

  it('has no editing for someone who cannot edit products', async () => {
    renderCard(Permissions.Products_View)

    expect(await screen.findByText('20 unit(s)')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Correct' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Give a date' })).toBeNull()
    expect(within(document.body).queryByLabelText('Expiry date')).toBeNull()
  })
})
