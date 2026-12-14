import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import type { components } from '@/api/schema'
import { http } from '@/api/http'
import { queryKeys } from '@/api/queryClient'

type Schemas = components['schemas']
export type StoreSettings = Schemas['StoreSettingsDto']
export type StoreSettingsInput = Schemas['StoreSettingsRequest']
export type PrintingSettings = Schemas['PrintingSettingsDto']
export type PrintingSettingsInput = Schemas['PrintingSettingsRequest']
export type PrinterTestResult = Schemas['PrinterTestResultDto']
export type BrandingSettings = Schemas['BrandingSettingsDto']

const root = ['settings'] as const
export const settingsKeys = {
  store: [...root, 'store'] as const,
  printing: [...root, 'printing'] as const,
  printers: [...root, 'printers'] as const,
  branding: [...root, 'branding'] as const,
  online: [...root, 'online'] as const,
}

export function useStoreSettings() {
  return useQuery({ queryKey: settingsKeys.store, queryFn: ({ signal }) => http.get<StoreSettings>('/settings/store', { signal }) })
}

export function useSaveStoreSettings() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (input: StoreSettingsInput) => http.put<StoreSettings>('/settings/store', input),
    onSuccess: (saved) => client.setQueryData(settingsKeys.store, saved),
  })
}

export function useResetStoreSettings() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: () => http.post<StoreSettings>('/settings/store/reset'),
    onSuccess: (saved) => client.setQueryData(settingsKeys.store, saved),
  })
}

/**
 * A picture of a sample receipt with these details and style, saved or not. A value the server refuses (a rate over 100 while typing) keeps
 * the last good picture; the field itself says what is wrong.
 */
export function useReceiptPreview(draft: StoreSettingsInput) {
  const { i18n } = useTranslation('settings')
  // The name is required when saving, but the preview should not go blank while it is being retyped.
  const body: StoreSettingsInput = { ...draft, storeName: draft.storeName.trim() || i18n.t('StoreName', { ns: 'settings' }) }
  return useQuery<Blob>({
    queryKey: [...settingsKeys.store, 'receipt-preview', i18n.language, body],
    queryFn: ({ signal }) => http.downloadPost('/settings/store/receipt-preview', body, { signal, quiet: true }).then((file) => file.blob),
    placeholderData: keepPreviousData,
    staleTime: Infinity,
    gcTime: 60_000,
    retry: false,
    refetchOnWindowFocus: false,
  })
}

export function usePrintingSettings() {
  return useQuery({ queryKey: settingsKeys.printing, queryFn: ({ signal }) => http.get<PrintingSettings>('/settings/printing', { signal }) })
}

export function useSavePrintingSettings() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (input: PrintingSettingsInput) => http.put<PrintingSettings>('/settings/printing', input),
    onSuccess: (saved) => client.setQueryData(settingsKeys.printing, saved),
  })
}

/** Printers installed on the machine that runs the server. Re-read on demand (`refetch`), not on every focus: listing them can take a moment. */
export function useInstalledPrinters() {
  return useQuery({
    queryKey: settingsKeys.printers,
    queryFn: ({ signal }) => http.get<{ items: string[] }>('/settings/printers', { signal }).then((r) => r.items),
    refetchOnWindowFocus: false,
    staleTime: 60_000,
  })
}

/** Records the mode a 2-in-1 printer is set to ("receipt" / "label"; null forgets it). Saved at once. */
export function useSetPrinterMode() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (input: { printerName: string; mode: 'receipt' | 'label' | null }) => http.put<PrintingSettings>('/settings/printers/mode', input),
    onSuccess: (saved) => client.setQueryData(settingsKeys.printing, saved),
  })
}

export function useTestPrinter() {
  return useMutation({ mutationFn: (printerName: string) => http.post<PrinterTestResult>('/settings/printers/test', { printerName }) })
}

/** Opens the cash drawer plugged into this receipt printer. */
export function useTestDrawer() {
  return useMutation({ mutationFn: (printerName: string) => http.post<PrinterTestResult>('/settings/printers/test-drawer', { printerName }) })
}

export function useBrandingSettings() {
  return useQuery({ queryKey: settingsKeys.branding, queryFn: ({ signal }) => http.get<BrandingSettings>('/settings/branding', { signal }) })
}

export interface BrandingInput {
  appName: string
  logo: File | null
  favicon: File | null
  removeLogo: boolean
  removeFavicon: boolean
}

/** The shell reads the app name, logo and favicon from the session, so a save refreshes it too. */
export function useSaveBranding() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (input: BrandingInput) => {
      const form = new FormData()
      form.set('appName', input.appName)
      if (input.logo) form.set('logo', input.logo)
      if (input.favicon) form.set('favicon', input.favicon)
      form.set('removeLogo', String(input.removeLogo))
      form.set('removeFavicon', String(input.removeFavicon))
      return http.put<BrandingSettings>('/settings/branding', form)
    },
    onSuccess: (saved) => {
      client.setQueryData(settingsKeys.branding, saved)
      return client.invalidateQueries({ queryKey: queryKeys.session })
    },
  })
}

// ---- Online (cloud mirror) ----

export type OnlineStatus = Schemas['OnlineStatusDto']

export function useOnlineStatus() {
  return useQuery({
    queryKey: settingsKeys.online,
    queryFn: ({ signal }) => http.get<OnlineStatus>('/online', { signal }),
    // The background sync reports its progress here; checking every few seconds keeps "last synced" honest without a manual refresh.
    refetchInterval: 10_000,
  })
}

export function useConnectOnline() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (link: string) => http.post<OnlineStatus>('/online/connect', { link }),
    onSuccess: (status) => client.setQueryData(settingsKeys.online, status),
  })
}

export function useDisconnectOnline() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: () => http.post<OnlineStatus>('/online/disconnect'),
    onSuccess: (status) => client.setQueryData(settingsKeys.online, status),
  })
}

export function useSyncOnlineNow() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: () => http.post<OnlineStatus>('/online/sync-now'),
    onSuccess: (status) => client.setQueryData(settingsKeys.online, status),
    // The push happens in the background; look again shortly for its result.
    onSettled: () => window.setTimeout(() => void client.invalidateQueries({ queryKey: settingsKeys.online }), 2500),
  })
}

/**
 * The recovery code for the shop's end-to-end encryption key. A mutation, not a query: it is a secret, so it is fetched only when the
 * owner asks and is never kept in the query cache.
 */
export function useRecoveryCode() {
  return useMutation({
    mutationFn: () => http.get<{ code: string }>('/online/recovery-code'),
  })
}

// ---- Phone logins (made here so their password also unlocks the shop's data on the phone) ----

export type PhoneLogin = Schemas['PhoneLoginDto']
export type AddPhoneLoginInput = Schemas['AddPhoneLoginRequest']
export type PhoneLoginRole = 'owner' | 'manager' | 'staff'

const phoneLoginsKey = [...settingsKeys.online, 'phone-logins'] as const

export function usePhoneLogins(enabled: boolean) {
  return useQuery({
    queryKey: phoneLoginsKey,
    queryFn: ({ signal }) => http.get<PhoneLogin[]>('/online/phone-logins', { signal }),
    enabled,
    retry: false,
  })
}

function usePhoneLoginMutation<V, R>(run: (input: V) => Promise<R>) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: run,
    onSettled: () => client.invalidateQueries({ queryKey: phoneLoginsKey }),
  })
}

export const useAddPhoneLogin = () =>
  usePhoneLoginMutation((input: AddPhoneLoginInput) => http.post<PhoneLogin>('/online/phone-logins', input))

export const useSetPhoneLoginPassword = () =>
  usePhoneLoginMutation(({ id, password }: { id: number; password: string }) =>
    http.put<PhoneLogin>(`/online/phone-logins/${id}/password`, { password }),
  )

export const useSetPhoneLoginRole = () =>
  usePhoneLoginMutation(({ id, role }: { id: number; role: PhoneLoginRole }) => http.put<PhoneLogin>(`/online/phone-logins/${id}/role`, { role }))

export const useRemovePhoneLogin = () => usePhoneLoginMutation((id: number) => http.delete<void>(`/online/phone-logins/${id}`))
