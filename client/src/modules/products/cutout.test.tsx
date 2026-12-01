import { QueryClientProvider } from '@tanstack/react-query'
import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import '@/core/i18n'
import { loadNamespaces, setLanguage } from '@/core/i18n'
import { queryClient } from '@/api/queryClient'
import { RemoveBackgroundDialog } from './RemoveBackgroundDialog'

const status = (state: string, downloadedBytes = 0) => ({ state, downloadedBytes, totalBytes: 191_877_254, error: null, modelFolder: 'C:\\NexPOS\\models' })
const jsonResponse = (body: unknown) => new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })

function open(onUse = vi.fn(), onClose = vi.fn()) {
  render(
    <QueryClientProvider client={queryClient}>
      <RemoveBackgroundDialog source={new Blob(['x'], { type: 'image/png' })} onClose={onClose} onUse={onUse} />
    </QueryClientProvider>,
  )
  return { onUse, onClose }
}

beforeAll(async () => {
  await loadNamespaces('products', 'common')
})

beforeEach(async () => {
  queryClient.clear()
  await setLanguage('en')
  vi.stubGlobal('URL', Object.assign(URL, { createObjectURL: () => 'blob:test', revokeObjectURL: () => {} }))
})

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('remove background', () => {
  it('asks before the one-time download and starts it on request', async () => {
    const calls: string[] = []
    let downloading = false
    vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
      calls.push(`${init?.method ?? 'GET'} ${url}`)
      if (url.endsWith('/prepare')) {
        downloading = true
        return jsonResponse(status('downloading', 1024 * 1024 * 40))
      }
      return jsonResponse(downloading ? status('downloading', 1024 * 1024 * 40) : status('missing'))
    }))

    open()
    const download = await screen.findByRole('button', { name: 'Download (183 MB)' })
    expect(screen.getByText(/never leave the shop/)).toBeInTheDocument()
    expect(screen.getByText('C:\\NexPOS\\models')).toBeInTheDocument()

    fireEvent.click(download)
    expect(await screen.findByRole('progressbar')).toHaveAttribute('aria-valuenow', '22')
    expect(calls).toContain('POST /api/v1/products/background-removal/prepare')
  })

  it('shows the cutout next to the original, warns when it is doubtful, and changes nothing on "Keep original"', async () => {
    vi.stubGlobal('fetch', vi.fn(async (_url: string, init?: RequestInit) => {
      if (init?.method === 'POST') return new Response(new Blob(['png'], { type: 'image/png' }), { status: 200, headers: { 'X-Cutout-Warning': 'middle_removed' } })
      return jsonResponse(status('ready'))
    }))

    const { onUse, onClose } = open()
    expect(await screen.findByRole('img', { name: 'Without background' })).toBeInTheDocument()
    expect(screen.getByRole('status')).toHaveTextContent(/middle of the photo was removed/)
    expect(screen.getByRole('button', { name: 'Use this picture' })).toBeEnabled()

    fireEvent.click(screen.getByRole('radio', { name: 'Transparent' }))
    expect(screen.getByRole('radio', { name: 'Transparent' })).toHaveAttribute('aria-checked', 'true')

    fireEvent.click(screen.getByRole('button', { name: 'Keep original' }))
    await waitFor(() => expect(onClose).toHaveBeenCalled())
    expect(onUse).not.toHaveBeenCalled()
  })

  it('says so when the picture cannot be cut', async () => {
    vi.stubGlobal('fetch', vi.fn(async (_url: string, init?: RequestInit) =>
      init?.method === 'POST'
        ? new Response(JSON.stringify({ code: 'file_unreadable', detail: 'The picture could not be read.' }), { status: 400, headers: { 'Content-Type': 'application/problem+json' } })
        : jsonResponse(status('ready')),
    ))

    open()
    expect(await screen.findByRole('alert')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Try again' })).toBeInTheDocument()
  })
})
