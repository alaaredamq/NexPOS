import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { Button } from '@/ui/Button'
import { Icon } from '@/ui/Icon'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { useObjectUrl } from '@/ui/hooks/useObjectUrl'
import { productsApi, type BackgroundRemovalStatus, type CutoutWarning } from './api'
import { frameCutout, type CutoutBackground } from './picture'
import styles from './RemoveBackgroundDialog.module.css'

interface RemoveBackgroundDialogProps {
  /** The photo to work on (the original file when there is one, so the edges are cut at full detail). */
  source: Blob
  onClose: () => void
  /** The framed result the owner accepted. */
  onUse: (picture: Blob) => void
}

type Phase =
  | { kind: 'checking' }
  | { kind: 'needsModel'; status: BackgroundRemovalStatus }
  | { kind: 'downloading'; status: BackgroundRemovalStatus }
  | { kind: 'working' }
  | { kind: 'done'; cutout: Blob; url: string; warning: CutoutWarning | null }
  | { kind: 'error'; message: string }

const MB = 1024 * 1024

/**
 * Remove the background from a product photo, on this shop's own computer. Nothing changes until the owner presses "Use this picture":
 * the original and the result are shown side by side, and a result the server doubts (almost nothing kept, nothing removed, the middle
 * emptied) says so plainly, so a product is never lost to an over-eager cut.
 */
export function RemoveBackgroundDialog({ source, onClose, onUse }: RemoveBackgroundDialogProps) {
  const { t } = useTranslation('products')
  const [background, setBackground] = useState<CutoutBackground>('white')
  const [applying, setApplying] = useState(false)
  const [applyFailed, setApplyFailed] = useState(false)
  const sourceUrl = useObjectUrl(source) ?? undefined
  // One key per opening of the dialog: a cutout is never served from an earlier photo.
  const [runId] = useState(() => Math.random().toString(36).slice(2))

  // Is the model on this computer? Followed every 0.8 s while it downloads; the cut starts by itself once it is ready.
  const status = useQuery({
    queryKey: ['products', 'background-removal', 'status'],
    queryFn: ({ signal }) => productsApi.backgroundRemovalStatus(signal),
    refetchInterval: (query) => (query.state.data?.state === 'downloading' ? 800 : false),
    staleTime: 0,
    retry: false,
  })
  const ready = status.data?.state === 'ready'
  const cut = useQuery({
    queryKey: ['products', 'background-removal', 'cut', runId],
    queryFn: ({ signal }) => productsApi.removeBackground(source, signal),
    enabled: ready,
    staleTime: Infinity,
    gcTime: 0,
    retry: false,
  })
  const prepare = useMutation({
    mutationFn: () => productsApi.prepareBackgroundRemoval(),
    onSuccess: () => void status.refetch(),
  })

  const cutoutUrl = useObjectUrl(cut.data?.cutout)

  const failure = status.error ?? cut.error ?? prepare.error
  const phase: Phase = applyFailed || failure
    ? { kind: 'error', message: isApiError(failure) ? failure.message : t('cutout.failed') }
    : !status.data
      ? { kind: 'checking' }
      : status.data.state === 'downloading'
        ? { kind: 'downloading', status: status.data }
        : !ready
          ? { kind: 'needsModel', status: status.data }
          : cut.data && cutoutUrl
            ? { kind: 'done', cutout: cut.data.cutout, url: cutoutUrl, warning: cut.data.warning }
            : { kind: 'working' }

  const retry = () => {
    setApplyFailed(false)
    prepare.reset()
    void status.refetch()
    if (ready) void cut.refetch()
  }

  const use = async () => {
    if (phase.kind !== 'done') return
    setApplying(true)
    try {
      onUse(await frameCutout(phase.cutout, background))
    } catch {
      setApplyFailed(true)
    } finally {
      setApplying(false)
    }
  }

  return (
    <Modal onClose={onClose} width={760} title={t('cutout.title')}>
      <ModalBody>
        {phase.kind === 'needsModel' && <ModelNeeded status={phase.status} />}
        {phase.kind === 'downloading' && <Downloading status={phase.status} />}
        {phase.kind === 'error' && (
          <p className={styles.problem} role="alert">
            <Icon name="error" size={16} />
            <span>{phase.message}</span>
          </p>
        )}

        {(phase.kind === 'checking' || phase.kind === 'working' || phase.kind === 'done') && (
          <>
            {phase.kind === 'done' && phase.warning && (
              <p className={styles.warning} role="status">
                <Icon name="warning" size={16} />
                <span>{t(`cutout.warning.${phase.warning}`)}</span>
              </p>
            )}
            <div className={styles.compare}>
              <figure className={styles.panel}>
                <div className={styles.frame}>
                  <img src={sourceUrl} alt="" />
                </div>
                <figcaption>{t('cutout.before')}</figcaption>
              </figure>
              <figure className={styles.panel}>
                <div className={styles.frame} data-background={background} data-busy={phase.kind !== 'done'}>
                  {phase.kind === 'done' ? (
                    <img src={phase.url} alt={t('cutout.after')} />
                  ) : (
                    <>
                      <img src={sourceUrl} alt="" className={styles.ghost} />
                      <span className={styles.scan} aria-hidden="true" />
                      <span className={styles.busyLabel} role="status">
                        {t('cutout.working')}
                      </span>
                    </>
                  )}
                </div>
                <figcaption>{t('cutout.after')}</figcaption>
              </figure>
            </div>

            <div className={styles.options} role="radiogroup" aria-label={t('cutout.backgroundLabel')}>
              <span className={styles.optionsLabel}>{t('cutout.backgroundLabel')}</span>
              {(['white', 'transparent'] as const).map((value) => (
                <button
                  key={value}
                  type="button"
                  role="radio"
                  aria-checked={background === value}
                  className={styles.option}
                  onClick={() => setBackground(value)}
                >
                  <span className={styles.swatch} data-background={value} aria-hidden="true" />
                  {t(`cutout.background.${value}`)}
                </button>
              ))}
            </div>
          </>
        )}
      </ModalBody>
      <ModalFooter>
        <Button onClick={onClose}>{t('cutout.keepOriginal')}</Button>
        {phase.kind === 'needsModel' && (
          <Button variant="primary" loading={prepare.isPending} onClick={() => prepare.mutate()}>
            {t('cutout.download', { size: Math.round(phase.status.totalBytes / MB) })}
          </Button>
        )}
        {phase.kind === 'error' && <Button onClick={retry}>{t('cutout.retry')}</Button>}
        {(phase.kind === 'checking' || phase.kind === 'working' || phase.kind === 'done') && (
          <Button variant="primary" disabled={phase.kind !== 'done'} loading={applying} onClick={() => void use()} data-autofocus>
            {t('cutout.use')}
          </Button>
        )}
      </ModalFooter>
    </Modal>
  )
}

function ModelNeeded({ status }: { status: BackgroundRemovalStatus }) {
  const { t } = useTranslation('products')
  return (
    <div className={styles.setup}>
      <p>{t('cutout.setupIntro', { size: Math.round(status.totalBytes / MB) })}</p>
      {status.state === 'failed' && (
        <p className={styles.problem} role="alert">
          <Icon name="error" size={16} />
          <span>
            {t('cutout.downloadFailed')} {status.error}
          </span>
        </p>
      )}
      <p className={styles.fine}>
        {t('cutout.offline')} <code dir="ltr">{status.modelFolder}</code>
      </p>
    </div>
  )
}

function Downloading({ status }: { status: BackgroundRemovalStatus }) {
  const { t } = useTranslation('products')
  const share = status.totalBytes > 0 ? Math.min(1, status.downloadedBytes / status.totalBytes) : 0
  return (
    <div className={styles.setup}>
      <p>{t('cutout.downloading')}</p>
      <div className={styles.progress} role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.round(share * 100)}>
        <span style={{ inlineSize: `${share * 100}%` }} />
      </div>
      <p className={styles.fine}>
        {t('cutout.downloaded', { done: Math.round(status.downloadedBytes / MB), total: Math.round(status.totalBytes / MB) })}
      </p>
    </div>
  )
}
