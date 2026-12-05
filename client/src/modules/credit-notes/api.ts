import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { http } from '@/api/http'
import type { components } from '@/api/schema'

type Schemas = components['schemas']

export type CreditNote = Schemas['CreditNoteDto']
export type CreditNoteList = Schemas['CreditNoteDtoPagedResult']
export type ReceiptReturns = Schemas['ReceiptReturnsDto']
export type ReturnableLine = Schemas['ReturnableLineDto']
export type CreditNoteInput = Schemas['CreditNoteRequest']

/** The print and PDF addresses of a credit note, and the name its PDF is saved under. */
export const creditNotePaper = (n: Pick<CreditNote, 'id' | 'number'>) => ({
  print: `/credit-notes/${n.id}/print`,
  pdf: `/credit-notes/${n.id}/pdf`,
  fileName: `CreditNote-${n.number}.pdf`,
})

export type RefundMethod = 'cash' | 'account' | 'whish' | 'other'
export const REFUND_METHODS: readonly RefundMethod[] = ['cash', 'account', 'whish', 'other']
export const PAGE_SIZES = [10, 25, 50, 100]
export const DEFAULT_PAGE_SIZE = 25

/** The URL-mirrored state of the list. Empty string = no filter. */
export interface CreditNoteListParams {
  q: string
  page: number
  pageSize: number
  from: string
  to: string
}

const isDay = (v: string | null): v is string => v !== null && /^\d{4}-\d{2}-\d{2}$/.test(v)

export function readListParams(search: URLSearchParams): CreditNoteListParams {
  const page = Number(search.get('page'))
  const size = Number(search.get('size'))
  return {
    q: search.get('q') ?? '',
    page: Number.isInteger(page) && page > 0 ? page : 1,
    pageSize: PAGE_SIZES.includes(size) ? size : DEFAULT_PAGE_SIZE,
    from: isDay(search.get('from')) ? (search.get('from') as string) : '',
    to: isDay(search.get('to')) ? (search.get('to') as string) : '',
  }
}

/** Only what differs from the defaults goes into the URL. */
export function writeListParams(p: CreditNoteListParams): URLSearchParams {
  const out = new URLSearchParams()
  if (p.q) out.set('q', p.q)
  if (p.page > 1) out.set('page', String(p.page))
  if (p.pageSize !== DEFAULT_PAGE_SIZE) out.set('size', String(p.pageSize))
  if (p.from) out.set('from', p.from)
  if (p.to) out.set('to', p.to)
  return out
}

const root = ['credit-notes'] as const

export const creditNoteKeys = {
  all: root,
  list: (p: CreditNoteListParams) => [...root, 'list', p] as const,
  detail: (id: number) => [...root, 'detail', id] as const,
  receipt: (receiptId: number) => [...root, 'receipt', receiptId] as const,
}

export function useCreditNoteList(p: CreditNoteListParams) {
  return useQuery({
    queryKey: creditNoteKeys.list(p),
    queryFn: ({ signal }) =>
      http.get<CreditNoteList>('/credit-notes', {
        signal,
        query: { search: p.q || null, page: p.page, pageSize: p.pageSize, from: p.from || null, to: p.to || null },
      }),
    placeholderData: keepPreviousData,
  })
}

export function useCreditNote(id: number) {
  return useQuery({
    queryKey: creditNoteKeys.detail(id),
    queryFn: ({ signal }) => http.get<CreditNote>(`/credit-notes/${id}`, { signal }),
    enabled: Number.isInteger(id) && id > 0,
  })
}

/** What is left to return on a receipt, its returns, and whether it can still be voided. */
export function useReceiptReturns(receiptId: number) {
  return useQuery({
    queryKey: creditNoteKeys.receipt(receiptId),
    queryFn: ({ signal }) => http.get<ReceiptReturns>(`/credit-notes/receipt/${receiptId}`, { signal }),
  })
}

/** A return moves stock, the drawer, the customer's account or the wallet: all of those go stale. */
export function useCreateCreditNote() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (input: CreditNoteInput) => http.post<CreditNote>('/credit-notes', input),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: root })
      void client.invalidateQueries({ queryKey: ['receipts'] })
      void client.invalidateQueries({ queryKey: ['products'] })
      void client.invalidateQueries({ queryKey: ['cash-drawer'] })
      void client.invalidateQueries({ queryKey: ['customers'] })
      void client.invalidateQueries({ queryKey: ['wallet'] })
      void client.invalidateQueries({ queryKey: ['reports'] })
    },
  })
}
