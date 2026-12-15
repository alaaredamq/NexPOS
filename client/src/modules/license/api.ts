import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { components } from '@/api/schema'
import { http } from '@/api/http'
import { queryKeys } from '@/api/queryClient'

export type LicenseDetails = components['schemas']['LicenseDto']
export type TillSeats = components['schemas']['TillSeatsDto']
export type TillDevice = components['schemas']['TillDeviceDto']
export type PairingCode = components['schemas']['PairingCodeDto']
export type DeviceStatus = components['schemas']['DeviceStatusDto']
export type ShopNetwork = components['schemas']['ShopNetworkDto']

export const licenseKeys = { all: ['license'] as const, tills: ['license', 'tills'] as const, device: ['license', 'device'] as const, network: ['license', 'network'] as const }

export function useLicenseDetails() {
  return useQuery({ queryKey: licenseKeys.all, queryFn: ({ signal }) => http.get<LicenseDetails>('/license', { signal }) })
}

/**
 * Installs a pasted key. A refused key is a 400 `validation_failed` with the reason on `licenseKey`. On success the shell's banner and
 * the sales routes must follow at once, so the session (which carries the short licence summary) is refreshed with this page's copy.
 */
export function useActivateLicense() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (licenseKey: string) => http.post<LicenseDetails>('/license/activate', { licenseKey }),
    onSuccess: async (license) => {
      client.setQueryData(licenseKeys.all, license)
      await client.invalidateQueries({ queryKey: queryKeys.session })
    },
  })
}

// ---- the PCs of a multi-seat package -----------------------------------------------------------------------------------------------

/** The package and its tills (administrators). Refreshed while open so a pairing code turning into an active till shows up on its own. */
export function useTillSeats(enabled: boolean) {
  return useQuery({
    queryKey: licenseKeys.tills,
    queryFn: ({ signal }) => http.get<TillSeats>('/devices', { signal }),
    enabled,
    refetchInterval: 10_000,
  })
}

/** Reserves a seat and returns the one-time code to type on the till (409 `seats_full` when the package is used up). */
export function useCreatePairingCode() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (name: string) => http.post<PairingCode>('/devices/pairing-codes', { name }),
    onSuccess: () => client.invalidateQueries({ queryKey: licenseKeys.tills }),
  })
}

/** Removes a till, or cancels an unused code, and frees the seat. */
export function useRemoveTill() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (id: number) => http.delete<void>(`/devices/${id}`),
    onSuccess: () => client.invalidateQueries({ queryKey: licenseKeys.tills }),
  })
}

/** Which of the shop's PCs this is: the main one, or an extra one with its name. */
export function useDeviceStatus() {
  return useQuery({ queryKey: licenseKeys.device, queryFn: ({ signal }) => http.get<DeviceStatus>('/devices/me', { signal }) })
}

/** Whether the shop's other PCs may connect to the main PC, and what to type on them. */
export function useShopNetwork() {
  return useQuery({ queryKey: licenseKeys.network, queryFn: ({ signal }) => http.get<ShopNetwork>('/shop-network', { signal }) })
}

/** Main PC only (403 `main_pc_only`). Turning it on waits for Windows' permission question: 409 `firewall_refused` when it is answered No. */
export function useSetShopNetwork() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (enabled: boolean) => http.put<ShopNetwork>('/shop-network', { enabled }),
    onSuccess: (network) => client.setQueryData(licenseKeys.network, network),
  })
}

/** Makes this PC an extra one. The desktop app then starts again on the "connect to the main PC" screen. */
export function useBecomeExtraPc() {
  return useMutation({ mutationFn: () => http.post<void>('/shop-network/become-extra') })
}
