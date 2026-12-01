import { useEffect, useMemo } from 'react'

/** Revokes waiting for the next tick, by URL: a remount in the same tick (React's development double-run) takes its URL back. */
const pending = new Map<string, ReturnType<typeof setTimeout>>()

/**
 * A `blob:` URL for showing a file that is not on the server (a picture just chosen, a cutout), freed when the blob changes or the
 * component goes away. Revoking straight in the effect's cleanup would break the image after React's development remount, which runs the
 * cleanup and then the effect again on the same URL; so the revoke waits a tick and is called off if the URL is used again.
 */
export function useObjectUrl(blob: Blob | null | undefined): string | null {
  const url = useMemo(() => (blob ? URL.createObjectURL(blob) : null), [blob])
  useEffect(() => {
    if (!url) return
    clearTimeout(pending.get(url))
    pending.delete(url)
    return () => {
      pending.set(
        url,
        setTimeout(() => {
          pending.delete(url)
          URL.revokeObjectURL(url)
        }, 0),
      )
    }
  }, [url])
  return url
}
