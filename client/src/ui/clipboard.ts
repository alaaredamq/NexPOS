/**
 * Clipboard access that works in the desktop app, on localhost and over a plain-http LAN address. `navigator.clipboard` exists only
 * in a secure context, so a tablet opening the shop's server by IP falls back to the old `execCommand` route, which still copies
 * when it runs inside a click.
 */
export async function copyText(text: string): Promise<boolean> {
  try {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(text)
      return true
    }
  } catch {
    // blocked: try the fallback below
  }
  const area = document.createElement('textarea')
  area.value = text
  area.setAttribute('readonly', '')
  area.style.position = 'fixed'
  area.style.opacity = '0'
  area.style.insetBlockStart = '0'
  document.body.appendChild(area)
  const active = document.activeElement as HTMLElement | null
  area.select()
  let ok = false
  try {
    ok = document.execCommand('copy')
  } catch {
    ok = false
  }
  area.remove()
  active?.focus?.()
  return ok
}

/** The clipboard's text, or null when the browser will not hand it over (no secure context, or the person declined). */
export async function readText(): Promise<string | null> {
  try {
    if (navigator.clipboard?.readText) return await navigator.clipboard.readText()
  } catch {
    // declined or unavailable
  }
  return null
}
