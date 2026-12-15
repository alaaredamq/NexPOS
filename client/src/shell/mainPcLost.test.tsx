import { act, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import '@/core/i18n'
import { http } from '@/api/http'
import { loadNamespaces, setLanguage } from '@/core/i18n'
import { MainPcLost } from './MainPcLost'

const json = (body: object, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

beforeAll(() => loadNamespaces('common'))
beforeEach(() => setLanguage('en'))
afterEach(() => vi.unstubAllGlobals())

describe('when an extra PC loses the main PC', () => {
  it('a quiet background call is enough to show it, and it goes away by itself once the main PC is back', async () => {
    let up = false
    vi.stubGlobal('fetch', async (url: string) =>
      url === '/_pc/state' ? json({ up, refused: null }) : json({ status: 503, code: 'main_pc_unreachable', title: 'The main PC does not answer.' }, 503),
    )
    render(<MainPcLost />)
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()

    await act(async () => {
      await http.get('/live/version', { quiet: true }).catch(() => undefined)
    })
    expect(screen.getByRole('alertdialog', { name: 'The main PC does not answer' })).toBeInTheDocument()

    up = true
    await waitFor(() => expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument(), { timeout: 4000 })
  })

  it('other failures do not show it', async () => {
    vi.stubGlobal('fetch', async () => json({ status: 500, code: 'internal_error', title: 'x' }, 500))
    render(<MainPcLost />)

    await act(async () => {
      await http.get('/orders').catch(() => undefined)
    })
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
  })
})
