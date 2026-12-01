import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { components } from '@/api/schema'
import { http } from '@/api/http'

type Schemas = components['schemas']
export type Donation = Schemas['DonationDto']
export type DonationRequest = Schemas['DonationRequest']
export type DonationOptions = Schemas['DonationOptionsDto']
export type DonationKind = 'goods' | 'money'
export type DonationPaidFrom = 'drawer' | 'whish' | 'bank' | 'other'
export const PAID_FROM: readonly DonationPaidFrom[] = ['drawer', 'whish', 'bank', 'other']

const root = ['donations'] as const

export function useDonations() {
  return useQuery({ queryKey: [...root, 'list'], queryFn: ({ signal }) => http.get<Donation[]>('/donations', { signal }) })
}

/** Currencies and whether a Whish wallet is set up, for the money form. */
export function useDonationOptions(enabled = true) {
  return useQuery({ queryKey: [...root, 'options'], queryFn: ({ signal }) => http.get<DonationOptions>('/donations/options', { signal }), enabled })
}

export function useCreateDonation() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (body: DonationRequest) => http.post<Donation>('/donations', body),
    onSuccess: () => client.invalidateQueries({ queryKey: root }),
  })
}

export function useCancelDonation() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ id, reason }: { id: number; reason: string | null }) => http.post<Donation>(`/donations/${id}/cancel`, { reason }),
    onSuccess: () => client.invalidateQueries({ queryKey: root }),
  })
}
