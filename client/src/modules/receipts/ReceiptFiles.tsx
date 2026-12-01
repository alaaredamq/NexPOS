import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { Permissions } from '@/api/permissions'
import { useCan } from '@/core/permissions/permissions'
import { Button } from '@/ui/Button'
import { confirm } from '@/ui/confirm'
import { formatDateTime, formatNumber } from '@/ui/format'
import { Loader } from '@/ui/Loader'
import { Modal, ModalBody } from '@/ui/Modal'
import { toast } from '@/ui/toast'
import { saveDownload } from '../_shared/receiptActions'
import sales from '../_shared/sales.module.css'
import {
  receiptAttachmentFile,
  useAddReceiptAttachment,
  useReceiptAttachments,
  useRemoveReceiptAttachment,
  type ReceiptAttachment,
} from './api'
import styles from './receiptFiles.module.css'

const MAX_BYTES = 5 * 1024 * 1024

function size(bytes: number): string {
  return bytes >= 1024 * 1024 ? `${formatNumber(bytes / 1024 / 1024, 1)} MB` : `${formatNumber(Math.max(1, Math.round(bytes / 1024)), 0)} KB`
}

/**
 * Files kept with the receipt - a photo or scan of the paper the customer signed. Pictures and PDFs up to 5 MB; they live in the shop's
 * database, so every backup keeps them. Anyone who can see sales can add one; removing needs Sales.Edit.
 */
export function ReceiptFiles({ receiptId }: { receiptId: number }) {
  const { t } = useTranslation('receipts')
  const files = useReceiptAttachments(receiptId)
  const add = useAddReceiptAttachment(receiptId)
  const remove = useRemoveReceiptAttachment(receiptId)
  const canRemove = useCan(Permissions.Sales_Edit)
  const input = useRef<HTMLInputElement>(null)
  const [viewing, setViewing] = useState<ReceiptAttachment | null>(null)

  const upload = async (file: File | undefined) => {
    if (!file) return
    if (file.size > MAX_BYTES) {
      toast.error(t('Files_TooBig'))
      return
    }
    try {
      await add.mutateAsync({ file })
      toast.success(t('Files_Added'))
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('Files_AddFailed'))
    } finally {
      if (input.current) input.current.value = ''
    }
  }

  const download = async (a: ReceiptAttachment) => {
    try {
      saveDownload(await receiptAttachmentFile(receiptId, a.id), a.fileName)
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('Files_OpenFailed'))
    }
  }

  const askRemove = async (a: ReceiptAttachment) => {
    const ok = await confirm({ title: t('Files_RemoveTitle'), message: t('Files_RemoveMessage', { name: a.fileName }), confirmLabel: t('Files_Remove'), danger: true })
    if (!ok) return
    try {
      await remove.mutateAsync(a.id)
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('Files_RemoveFailed'))
    }
  }

  return (
    <section className={sales.card} aria-labelledby="receipt-files">
      <div className={styles.head}>
        <h2 className={sales.cardTitle} id="receipt-files">
          {t('Files_Title')}
        </h2>
        <Button onClick={() => input.current?.click()} loading={add.isPending}>
          {t('Files_Add')}
        </Button>
        <input
          ref={input}
          type="file"
          accept="image/jpeg,image/png,image/webp,application/pdf"
          className={styles.hiddenInput}
          aria-label={t('Files_Add')}
          onChange={(e) => void upload(e.target.files?.[0])}
        />
      </div>
      <p className={styles.hint}>{t('Files_Hint')}</p>

      {files.isPending ? (
        <Loader size="sm" tone="muted" />
      ) : files.isError ? (
        <p role="alert" className={styles.hint}>
          {files.error.message}
        </p>
      ) : files.data.length === 0 ? (
        <p className={styles.empty}>{t('Files_None')}</p>
      ) : (
        <ul className={styles.list}>
          {files.data.map((a) => (
            <li key={a.id} className={styles.item}>
              <div className={styles.meta}>
                <strong>
                  <bdi>{a.fileName}</bdi>
                </strong>
                <span>
                  {size(a.sizeBytes)} · {formatDateTime(a.createdAt)}
                  {a.addedBy ? ` · ${a.addedBy}` : ''}
                </span>
              </div>
              <div className={styles.actions}>
                {a.contentType.startsWith('image/') && (
                  <Button variant="ghost" onClick={() => setViewing(a)}>
                    {t('Files_View')}
                  </Button>
                )}
                <Button variant="ghost" onClick={() => void download(a)}>
                  {t('Files_Download')}
                </Button>
                {canRemove && (
                  <Button variant="ghost" onClick={() => void askRemove(a)} disabled={remove.isPending}>
                    {t('Files_Remove')}
                  </Button>
                )}
              </div>
            </li>
          ))}
        </ul>
      )}

      {viewing && <ImageViewer receiptId={receiptId} file={viewing} onClose={() => setViewing(null)} />}
    </section>
  )
}

/** A picture shown in a dialog. It is fetched with the session (a plain <img src> would not carry it) and its object URL is freed on close. */
function ImageViewer({ receiptId, file, onClose }: { receiptId: number; file: ReceiptAttachment; onClose: () => void }) {
  const { t } = useTranslation('receipts')
  const [url, setUrl] = useState<string | null>(null)
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    let created: string | null = null
    let alive = true
    receiptAttachmentFile(receiptId, file.id)
      .then((d) => {
        if (!alive) return
        created = URL.createObjectURL(d.blob)
        setUrl(created)
      })
      .catch(() => alive && setFailed(true))
    return () => {
      alive = false
      if (created) URL.revokeObjectURL(created)
    }
  }, [receiptId, file.id])

  return (
    <Modal onClose={onClose} width={760} title={file.fileName}>
      <ModalBody>
        {failed ? (
          <p role="alert">{t('Files_OpenFailed')}</p>
        ) : url ? (
          <img src={url} alt={file.fileName} className={styles.preview} />
        ) : (
          <Loader size="md" tone="muted" />
        )}
      </ModalBody>
    </Modal>
  )
}
