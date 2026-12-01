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

export type CutoutBackground = 'white' | 'transparent'

/**
 * Turns a cutout (PNG with transparency) into the product picture: trimmed to the product, centred on a 3:2 canvas with a margin, on white or
 * left transparent. The margin is sized for the till's key (wider than 3:2, so the picture is cropped top and bottom there): the product
 * fills at most 84% of the width and 72% of the height, which keeps it whole on the key and in the square thumbnails' middle.
 */
export async function frameCutout(cutout: Blob, background: CutoutBackground): Promise<Blob> {
  const bitmap = await createImageBitmap(cutout)
  try {
    const box = opaqueBox(bitmap)
    if (!box) throw new PictureError('unreadable')

    // As large as the product allows without enlarging it, at most 1200 px wide.
    const width = Math.round(Math.min(1200, Math.max(box.w / 0.84, (box.h / 0.72) * 1.5, 300)))
    const height = Math.round(width / 1.5)
    const scale = Math.min((width * 0.84) / box.w, (height * 0.72) / box.h, 1)
    const w = box.w * scale
    const h = box.h * scale

    const canvas = document.createElement('canvas')
    canvas.width = width
    canvas.height = height
    const context = canvas.getContext('2d')
    if (!context) throw new PictureError('unreadable')
    if (background === 'white') {
      context.fillStyle = '#ffffff'
      context.fillRect(0, 0, width, height)
    }
    context.imageSmoothingQuality = 'high'
    context.drawImage(bitmap, box.x, box.y, box.w, box.h, (width - w) / 2, (height - h) / 2, w, h)
    const blob = (await toBlob(canvas, 'image/webp')) ?? (await toBlob(canvas, 'image/png'))
    if (!blob) throw new PictureError('unreadable')
    return blob
  } finally {
    bitmap.close()
  }
}

/** The smallest box holding every pixel that is more than faintly visible; null when the cutout is empty. */
function opaqueBox(bitmap: ImageBitmap): { x: number; y: number; w: number; h: number } | null {
  const canvas = document.createElement('canvas')
  canvas.width = bitmap.width
  canvas.height = bitmap.height
  const context = canvas.getContext('2d', { willReadFrequently: true })
  if (!context) return null
  context.drawImage(bitmap, 0, 0)
  const { data } = context.getImageData(0, 0, bitmap.width, bitmap.height)
  let minX = bitmap.width
  let minY = bitmap.height
  let maxX = -1
  let maxY = -1
  for (let y = 0; y < bitmap.height; y++) {
    for (let x = 0; x < bitmap.width; x++) {
      if (data[(y * bitmap.width + x) * 4 + 3]! > 12) {
        if (x < minX) minX = x
        if (x > maxX) maxX = x
        if (y < minY) minY = y
        if (y > maxY) maxY = y
      }
    }
  }
  return maxX < 0 ? null : { x: minX, y: minY, w: maxX - minX + 1, h: maxY - minY + 1 }
}
