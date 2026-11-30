import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { http } from '@/api/http'
import type { components } from '@/api/schema'
import { saveDownload } from '../_shared/saveDownload'

type Schemas = components['schemas']

export type Expense = Schemas['ExpenseDto']
export type ExpenseList = Schemas['ExpenseDtoPagedResult']
export type ExpenseSummary = Schemas['ExpenseSummaryDto']
export type ExpenseOptions = Schemas['ExpenseOptionsDto']
export type ExpenseInput = Schemas['ExpenseRequest']

export type ExpensePaidFrom = 'drawer' | 'whish' | 'bank' | 'other'
export type ExpenseStatus = 'recorded' | 'cancelled'
export const PAID_FROM: readonly ExpensePaidFrom[] = ['drawer', 'whish', 'bank', 'other']
export const PAGE_SIZES = [10, 25, 50, 100]
export const DEFAULT_PAGE_SIZE = 25
const SORT_KEYS = ['date', 'amount', 'category', 'payee'] as const

/** The URL-mirrored state of the list. Empty string = no filter. */
export interface ExpenseListParams {
  q: string
  page: number
  pageSize: number
  sort: string
  dir: 'asc' | 'desc'
  status: '' | ExpenseStatus
  category: string
  from: string
  to: string
}

const isDay = (v: string | null): v is string => v !== null && /^\d{4}-\d{2}-\d{2}$/.test(v)

export function readListParams(search: URLSearchParams): ExpenseListParams {
  const page = Number(search.get('page'))
  const size = Number(search.get('size'))
  const sortParam = search.get('sort')
  const sort = SORT_KEYS.includes(sortParam as (typeof SORT_KEYS)[number]) ? (sortParam as string) : 'date'
  const status = search.get('status')
  return {
    q: search.get('q') ?? '',
    page: Number.isInteger(page) && page > 0 ? page : 1,
    pageSize: PAGE_SIZES.includes(size) ? size : DEFAULT_PAGE_SIZE,
    sort,
    dir: search.get('dir') === 'asc' ? 'asc' : search.get('dir') === 'desc' ? 'desc' : sort === 'date' || sort === 'amount' ? 'desc' : 'asc',
    status: status === 'recorded' || status === 'cancelled' ? status : '',
    category: search.get('category') ?? '',
    from: isDay(search.get('from')) ? (search.get('from') as string) : '',
    to: isDay(search.get('to')) ? (search.get('to') as string) : '',
  }
}

/** Only what differs from the defaults goes into the URL. */
export function writeListParams(p: ExpenseListParams): URLSearchParams {
  const out = new URLSearchParams()
  if (p.q) out.set('q', p.q)
  if (p.page > 1) out.set('page', String(p.page))
  if (p.pageSize !== DEFAULT_PAGE_SIZE) out.set('size', String(p.pageSize))
  if (p.sort !== 'date' || p.dir !== 'desc') {
    out.set('sort', p.sort)
    out.set('dir', p.dir)
  }
  if (p.status) out.set('status', p.status)
  if (p.category) out.set('category', p.category)
  if (p.from) out.set('from', p.from)
  if (p.to) out.set('to', p.to)
  return out
}

const filterQuery = (p: ExpenseListParams) => ({
  q: p.q || null,
  status: p.status || null,
  category: p.category || null,
  from: p.from || null,
  to: p.to || null,
})

const root = ['expenses'] as const

export function useExpenseList(params: ExpenseListParams) {
  return useQuery({
    queryKey: [...root, 'list', params],
    queryFn: ({ signal }) =>
      http.get<ExpenseList>('/expenses', { signal, query: { ...filterQuery(params), page: params.page, pageSize: params.pageSize, sort: params.sort, dir: params.dir } }),
    placeholderData: keepPreviousData,
  })
}

/** The tiles follow the search / category / date filters but not the status chip, so cancelled ones are always counted. */
export function useExpenseSummary(params: ExpenseListParams) {
  return useQuery({
    queryKey: [...root, 'summary', { ...filterQuery(params), status: null }],
    queryFn: ({ signal }) => http.get<ExpenseSummary>('/expenses/summary', { signal, query: { ...filterQuery(params), status: null } }),
    placeholderData: keepPreviousData,
  })
}

export function useExpenseOptions() {
  return useQuery({ queryKey: [...root, 'options'], queryFn: ({ signal }) => http.get<ExpenseOptions>('/expenses/options', { signal }) })
}

export function useExpense(id: number) {
  return useQuery({ queryKey: [...root, 'detail', id], queryFn: ({ signal }) => http.get<Expense>(`/expenses/${id}`, { signal }) })
}

/** An expense can move drawer cash or the Whish wallet, so those refetch too. Never optimistic: it is money. */
function useRefreshAfterChange() {
  const client = useQueryClient()
  return () => Promise.all(['expenses', 'cash-drawer', 'wallets', 'reports', 'session'].map((key) => client.invalidateQueries({ queryKey: [key] })))
}

export function useCreateExpense() {
  const refresh = useRefreshAfterChange()
  return useMutation({ mutationFn: (input: ExpenseInput) => http.post<Expense>('/expenses', input), onSuccess: refresh })
}

export function useCancelExpense() {
  const refresh = useRefreshAfterChange()
  return useMutation({
    mutationFn: ({ id, reason }: { id: number; reason: string | null }) => http.post<Expense>(`/expenses/${id}/cancel`, { reason }),
    onSuccess: refresh,
  })
}

export async function downloadExpensesCsv(params: ExpenseListParams): Promise<void> {
  saveDownload(await http.download('/expenses/export', { query: filterQuery(params) }), 'expenses.csv')
}

/** The VAT inside an amount at a rate (percent): what the "VAT {{rate}}%" button fills in. */
export function vatInside(amount: number, ratePercent: number): number {
  if (!(amount > 0) || !(ratePercent > 0)) return 0
  return Math.round(((amount * ratePercent) / (100 + ratePercent) + Number.EPSILON) * 100) / 100
}
