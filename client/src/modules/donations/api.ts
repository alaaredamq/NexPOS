import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { components } from '@/api/schema'
import { http } from '@/api/http'

type Schemas = components['schemas']
export type Donation = Schemas['DonationDto']
export type DonationRequest = Schemas['DonationRequest']

const root = ['donations'] as const

export function useDonations() {
  return useQuery({ queryKey: [...root, 'list'], queryFn: ({ signal }) => http.get<Donation[]>('/donations', { signal }) })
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
