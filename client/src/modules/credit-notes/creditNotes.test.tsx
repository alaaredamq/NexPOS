import { fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import '@/core/i18n'
import { loadNamespaces, setLanguage } from '@/core/i18n'
import { Permissions } from '@/api/permissions'
import { toast } from '@/ui/toast'
import { fakeApi, json, mountModule, sessionWith, stubMatchMedia, type FakeApi } from '../_shared/testApp'
import { refundOf } from './ReturnItemsDialog'
import routes from './routes'

const note = {
  id: 5,
  number: 'CN-000005',
  date: '2026-12-04T09:00:00Z',
  receiptId: 1,
  receiptNumber: 'RCP-20261130-002',
  customerId: null,
  customerName: null,
  currencyCode: 'USD',
  currencyNotation: '$',
  total: 22.2,
  taxAmount: 2.2,
  taxAmountLbp: 196_900,
  refundMethod: 'cash',
  reason: 'Leaking bottle',
  userName: 'Layla Haddad',
  items: [{ receiptItemId: 7, productId: 3, productName: 'Olive oil 1L', quantity: 2, amount: 22.2, vatTreatment: 'Standard', taxAmount: 2.2, restocked: true }],
}

let api: FakeApi

beforeAll(async () => {
  stubMatchMedia()
  await loadNamespaces('common', 'creditNotes', 'print')
})

beforeEach(async () => {
  localStorage.clear()
  toast.clear()
  await setLanguage('en')
})
afterEach(() => vi.unstubAllGlobals())

function open(path: string) {
  api = fakeApi(sessionWith(Permissions.Sales_View, Permissions.Sales_Edit))
  api.routes['GET /api/v1/credit-notes'] = () => json({ items: [{ ...note, items: [] }], total: 1, page: 1, pageSize: 25 })
  api.routes['GET /api/v1/credit-notes/5'] = () => json(note)
  return mountModule(path, routes)
}

describe('refund of a line', () => {
  const line = { receiptItemId: 7, productId: 3, productName: 'Olive oil 1L', unit: 'piece', byMeasure: false, sold: 3, returned: 0, left: 3, paid: 33.3, amountLeft: 33.3 }

  it('is the share of what was paid, and exactly what is left on the last return', () => {
    expect(refundOf(line, 0)).toBe(0)
    expect(refundOf(line, 1)).toBe(11.1)
    expect(refundOf({ ...line, returned: 2, left: 1, amountLeft: 11.11 }, 1)).toBe(11.11)
  })
})

describe('credit note paper', () => {
  it('prints the return on the receipt printer from its page', async () => {
    open('/credit-notes/5')
    api.routes['POST /api/v1/credit-notes/5/print'] = () => json({ printed: true, message: 'Sent to the receipt printer', pdfUrl: '/api/v1/credit-notes/5/pdf' })

    expect(await screen.findByRole('heading', { name: 'CN-000005' })).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Print' }))

    await waitFor(() => expect(api.calls.some((c) => c.method === 'POST' && c.url === '/api/v1/credit-notes/5/print')).toBe(true))
    expect(await screen.findByText('Sent to the receipt printer')).toBeInTheDocument()
  })

  it('downloads the A4 PDF from its page', async () => {
    open('/credit-notes/5')
    api.routes['GET /api/v1/credit-notes/5/pdf'] = () => new Response(new Blob(['%PDF-1.4']), { headers: { 'Content-Type': 'application/pdf' } })

    fireEvent.click(await screen.findByRole('button', { name: 'Download PDF' }))

    await waitFor(() => expect(api.calls.some((c) => c.method === 'GET' && c.url === '/api/v1/credit-notes/5/pdf')).toBe(true))
  })

  it('each row of the returns list has its own print button', async () => {
    open('/credit-notes')
    api.routes['POST /api/v1/credit-notes/5/print'] = () => json({ printed: true, message: 'Sent to the receipt printer', pdfUrl: '/api/v1/credit-notes/5/pdf' })

    fireEvent.click(await screen.findByRole('button', { name: 'Print CN-000005' }))

    await waitFor(() => expect(api.calls.some((c) => c.method === 'POST' && c.url === '/api/v1/credit-notes/5/print')).toBe(true))
  })
})
