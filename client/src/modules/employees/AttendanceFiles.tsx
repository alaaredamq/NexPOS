import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { Button } from '@/ui/Button'
import { confirm } from '@/ui/confirm'
import { formatNumber } from '@/ui/format'
import { Loader } from '@/ui/Loader'
import { Modal, ModalBody } from '@/ui/Modal'
import { toast } from '@/ui/toast'
import { saveDownload } from '../_shared/receiptActions'
import { attendanceAttachmentFile, useAttendanceAttachments, useRemoveAttendanceAttachment, type AttendanceAttachment } from './api'
import styles from './employees.module.css'

export const MAX_FILE_BYTES = 5 * 1024 * 1024
export const ACCEPTED_FILES = 'image/jpeg,image/png,image/webp,application/pdf'

export function fileSize(bytes: number): string {
  return bytes >= 1024 * 1024 ? `${formatNumber(bytes / 1024 / 1024, 1)} MB` : `${formatNumber(Math.max(1, Math.round(bytes / 1024)), 0)} KB`
}

interface Props {
  employeeId: number
  day: string
  /** The day is recorded (files can only be kept with a recorded day). */
  recorded: boolean
  canManage: boolean
  /** Files picked in this dialog, sent once the day is saved. */
  pending: File[]
  onPendingChange: (files: File[]) => void
}

/**
 * The documents of an attendance day - a medical report for a sick day, a paper that justifies an absence or a leave: the ones already kept
 * (view, download, remove) and the ones picked now, which are sent when the day is saved.
 */
export function AttendanceFiles({ employeeId, day, recorded, canManage, pending, onPendingChange }: Props) {
  const { t } = useTranslation('employees')
  const files = useAttendanceAttachments(employeeId, day, recorded)
  const remove = useRemoveAttendanceAttachment()
  const input = useRef<HTMLInputElement>(null)
  const [viewing, setViewing] = useState<AttendanceAttachment | null>(null)

  const pick = (list: FileList | null) => {
    const picked = Array.from(list ?? [])
    const tooBig = picked.filter((f) => f.size > MAX_FILE_BYTES)
    if (tooBig[0]) toast.error(t('FileTooBig', { name: tooBig[0].name }))
    onPendingChange([...pending, ...picked.filter((f) => f.size <= MAX_FILE_BYTES)])
    if (input.current) input.current.value = ''
  }

  const download = async (a: AttendanceAttachment) => {
    try {
      saveDownload(await attendanceAttachmentFile(employeeId, day, a.id), a.fileName)
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('FileOpenFailed'))
    }
  }

  const askRemove = async (a: AttendanceAttachment) => {
    const ok = await confirm({ title: t('FileRemoveTitle'), message: t('FileRemoveMessage', { name: a.fileName }), confirmLabel: t('FileRemove'), danger: true })
    if (!ok) return
    try {
      await remove.mutateAsync({ employeeId, day, id: a.id })
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('SaveFailed'))
    }
  }

  const kept = recorded ? (files.data ?? []) : []

  return (
    <div className={styles.files}>
      <div className={styles.head}>
        <span className={styles.filesTitle}>{t('Documents')}</span>
        {canManage && (
          <>
            <Button variant="ghost" onClick={() => input.current?.click()}>
              {t('AttachDocument')}
            </Button>
            <input
              ref={input}
              type="file"
              multiple
              accept={ACCEPTED_FILES}
              className="sr-only"
              aria-label={t('AttachDocument')}
              onChange={(e) => pick(e.target.files)}
            />
          </>
        )}
      </div>
      <p className={styles.hint}>{t('DocumentsHint')}</p>
      {recorded && files.isPending ? (
        <Loader size="sm" tone="muted" />
      ) : files.isError ? (
        <p role="alert" className={styles.hint}>
          {files.error.message}
        </p>
      ) : kept.length === 0 && pending.length === 0 ? (
        <p className={styles.muted}>{t('NoDocuments')}</p>
      ) : (
        <ul className={styles.staff}>
          {kept.map((a) => (
            <li key={a.id}>
              <span>
                <strong>
                  <bdi>{a.fileName}</bdi>
                </strong>{' '}
                <span className={styles.muted}>
                  · {fileSize(a.sizeBytes)}
                  {a.note ? ` · ${a.note}` : ''}
                </span>
              </span>
              <span className={styles.actions}>
                {a.contentType.startsWith('image/') && (
                  <Button variant="ghost" onClick={() => setViewing(a)}>
                    {t('FileView')}
                  </Button>
                )}
                <Button variant="ghost" onClick={() => void download(a)}>
                  {t('FileDownload')}
                </Button>
                {canManage && (
                  <Button variant="ghost" onClick={() => void askRemove(a)} disabled={remove.isPending}>
                    {t('FileRemove')}
                  </Button>
                )}
              </span>
            </li>
          ))}
          {pending.map((f, i) => (
            <li key={`pending-${i}`}>
              <span>
                <strong>
                  <bdi>{f.name}</bdi>
                </strong>{' '}
                <span className={styles.muted}>
                  · {fileSize(f.size)} · {t('FileOnSave')}
                </span>
              </span>
              <Button variant="ghost" onClick={() => onPendingChange(pending.filter((_, j) => j !== i))}>
                {t('FileRemove')}
              </Button>
            </li>
          ))}
        </ul>
      )}
      {viewing && <ImageViewer employeeId={employeeId} day={day} file={viewing} onClose={() => setViewing(null)} />}
    </div>
  )
}

/** A picture in a dialog, fetched with the session; its object URL is freed on close. */
function ImageViewer({ employeeId, day, file, onClose }: { employeeId: number; day: string; file: AttendanceAttachment; onClose: () => void }) {
  const { t } = useTranslation('employees')
  const [url, setUrl] = useState<string | null>(null)
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    let created: string | null = null
    let alive = true
    attendanceAttachmentFile(employeeId, day, file.id)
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
  }, [employeeId, day, file.id])

  return (
    <Modal onClose={onClose} width={760} title={file.fileName}>
      <ModalBody>
        {failed ? <p role="alert">{t('FileOpenFailed')}</p> : url ? <img src={url} alt={file.fileName} className={styles.preview} /> : <Loader size="md" tone="muted" />}
      </ModalBody>
    </Modal>
  )
}
