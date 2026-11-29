import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { components } from '@/api/schema'
import { http } from '@/api/http'

type Schemas = components['schemas']
export type ExpiryBatch = Schemas['ExpiryBatchDto']
export type ExpiryOverview = Schemas['ExpiryOverviewDto']
export type ProductExpiry = Schemas['ProductExpiryDto']

const keys = {
  all: ['expiry'] as const,
  overview: (withinDays: number | null, q: string) => ['expiry', 'overview', withinDays, q] as const,
  product: (id: number) => ['expiry', 'product', id] as const,
}

/** Batches with units left, earliest date first; `withinDays` null lists every date. */
export function useExpiryOverview(withinDays: number | null, q: string) {
  return useQuery({
    queryKey: keys.overview(withinDays, q),
    queryFn: ({ signal }) => http.get<ExpiryOverview>('/expiry', { query: { withinDays, q: q || null }, signal }),
    placeholderData: keepPreviousData,
  })
}

export function useProductExpiry(productId: number) {
  return useQuery({
    queryKey: keys.product(productId),
    queryFn: ({ signal }) => http.get<ProductExpiry>(`/expiry/products/${productId}`, { signal }),
  })
}

/** Gives a date to units already in stock that have none. */
export function useAddExpiryBatch(productId: number) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (body: { expiryDate: string; quantity: number; note?: string | null }) => http.post<ProductExpiry>(`/expiry/products/${productId}/batches`, body),
    onSuccess: () => client.invalidateQueries({ queryKey: keys.all }),
  })
}

/** Corrects how many units are left in a batch (0 empties it). */
export function useSetBatchQuantity() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ batchId, quantity }: { batchId: number; quantity: number }) => http.put<void>(`/expiry/batches/${batchId}`, { quantity }),
    onSuccess: () => client.invalidateQueries({ queryKey: keys.all }),
  })
}

export function useSetAlertDays() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (alertDays: number) => http.put<{ alertDays: number }>('/expiry/settings', { alertDays }),
    onSuccess: () => client.invalidateQueries({ queryKey: keys.all }),
  })
}

export const expiryApi = {
  csv: (withinDays: number | null, q: string) => http.download('/expiry/export', { query: { withinDays, q: q || null } }),
}
