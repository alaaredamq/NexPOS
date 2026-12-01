/** Longest side sent to the server. A till key is under 300 px wide even at 2x; the server keeps at most 640. */
export const PICTURE_MAX_SIDE = 800

/** Files larger than this are refused before any work (the server's own limit is 8 MB, applied after shrinking). */
export const PICTURE_MAX_INPUT_BYTES = 25 * 1024 * 1024

const ACCEPTED = ['image/jpeg', 'image/png', 'image/webp']
export const PICTURE_ACCEPT = ACCEPTED.join(',')

export type PictureProblem = 'type' | 'size' | 'unreadable'

export class PictureError extends Error {
  readonly problem: PictureProblem

  constructor(problem: PictureProblem) {
    super(problem)
    this.problem = problem
  }
}

/**
 * Shrinks a chosen photo in the browser before it is sent: a phone photo of 4-8 MB becomes ~60 KB, so the upload is instant over a shop's
 * Wi-Fi. Turned upright from its camera note (`imageOrientation: 'from-image'`), longest side at most {@link PICTURE_MAX_SIDE}, encoded as
 * WebP (JPEG where the browser cannot). Where the browser cannot decode it at all the file goes as it is and the server does the work.
 */
export async function shrinkPicture(file: File): Promise<Blob> {
  if (!ACCEPTED.includes(file.type)) throw new PictureError('type')
  if (file.size > PICTURE_MAX_INPUT_BYTES) throw new PictureError('size')
  if (typeof createImageBitmap !== 'function' || typeof document === 'undefined') return file

  let bitmap: ImageBitmap
  try {
    bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' })
  } catch {
    throw new PictureError('unreadable')
  }

  try {
    const scale = Math.min(1, PICTURE_MAX_SIDE / Math.max(bitmap.width, bitmap.height))
    const canvas = document.createElement('canvas')
    canvas.width = Math.max(1, Math.round(bitmap.width * scale))
    canvas.height = Math.max(1, Math.round(bitmap.height * scale))
    const context = canvas.getContext('2d')
    if (!context) return file
    context.imageSmoothingQuality = 'high'
    context.drawImage(bitmap, 0, 0, canvas.width, canvas.height)
    const blob = (await toBlob(canvas, 'image/webp')) ?? (await toBlob(canvas, 'image/jpeg'))
    return blob && blob.size < file.size ? blob : file
  } finally {
    bitmap.close()
  }
}

function toBlob(canvas: HTMLCanvasElement, type: string): Promise<Blob | null> {
  return new Promise((resolve) => canvas.toBlob((blob) => resolve(blob?.type === type ? blob : null), type, 0.86))
}
