import { useMemo, useState } from 'react'
import { useForm } from 'react-hook-form'
import { useTranslation } from 'react-i18next'
import { z } from 'zod'
import { isApiError } from '@/api/http'
import { Button } from '@/ui/Button'
import { confirm } from '@/ui/confirm'
import { formatDateTime } from '@/ui/format'
import { FormError } from '@/ui/form/FormError'
import { SelectField } from '@/ui/form/SelectField'
import { TextField } from '@/ui/form/TextField'
import { Loader } from '@/ui/Loader'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { StatusBadge } from '@/ui/StatusBadge'
import { toast } from '@/ui/toast'
import { zodResolver } from '../_shared/zodResolver'
import {
  useAddPhoneLogin,
  usePhoneLogins,
  useRemovePhoneLogin,
  useSetPhoneLoginPassword,
  useSetPhoneLoginRole,
  type PhoneLogin,
  type PhoneLoginRole,
} from './api'
import styles from './settings.module.css'

/** Refusals with their own sentence (`PhoneLogins_Error_<code>`); anything else shows the server's message. */
const ERROR_CODES = ['sign_in_taken', 'bad_sign_in', 'weak_password', 'bad_role', 'not_found', 'not_connected', 'no_key', 'cloud_unreachable', 'cloud_error']
const ROLES: PhoneLoginRole[] = ['owner', 'manager', 'staff']
const MIN_PASSWORD = 8

function useErrorText() {
  const { t } = useTranslation('settings')
  return (failure: unknown) => {
    const code = isApiError(failure) ? failure.code : ''
    if (ERROR_CODES.includes(code)) return t(`PhoneLogins_Error_${code}`)
    return isApiError(failure) ? failure.message : t('PhoneLogins_Error_cloud_error')
  }
}

/**
 * Settings > Online > Phone logins. Only this PC holds the shop's key, so a login made (or a password set) here gets a password that also
 * unlocks the shop's data on the phone: no recovery code to type. The password is stretched on this PC and never sent anywhere.
 */
export function PhoneLoginsCard() {
  const { t } = useTranslation('settings')
  const logins = usePhoneLogins(true)
  const remove = useRemovePhoneLogin()
  const errorText = useErrorText()
  const [adding, setAdding] = useState(false)
  const [passwordFor, setPasswordFor] = useState<PhoneLogin | null>(null)
  const [roleFor, setRoleFor] = useState<PhoneLogin | null>(null)

  const removeLogin = async (login: PhoneLogin) => {
    const ok = await confirm({
      title: t('PhoneLogins_RemoveTitle'),
      message: t('PhoneLogins_RemoveMessage', { name: login.displayName }),
      confirmLabel: t('PhoneLogins_Remove'),
      danger: true,
    })
    if (!ok) return
    try {
      await remove.mutateAsync(login.id)
      toast.success(t('PhoneLogins_Removed'))
    } catch (failure) {
      toast.error(errorText(failure))
    }
  }

  return (
    <section className={styles.card} aria-label={t('PhoneLogins_Title')}>
      <div className={styles.cardHead}>
        <h2 className={styles.cardTitle}>{t('PhoneLogins_Title')}</h2>
        <Button variant="primary" onClick={() => setAdding(true)}>
          {t('PhoneLogins_Add')}
        </Button>
      </div>
      <p className={styles.cardHelp}>{t('PhoneLogins_Intro')}</p>

      {logins.isPending && <Loader />}
      {logins.isError && (
        <p className={styles.alert} data-tone="warning" role="alert">
          {errorText(logins.error)}
        </p>
      )}
      {logins.data && logins.data.length === 0 && <p className={styles.muted}>{t('PhoneLogins_None')}</p>}
      {logins.data && logins.data.length > 0 && (
        <ul className={styles.loginList}>
          {logins.data.map((login) => (
            <li key={login.id} className={styles.loginRow} data-testid="phone-login">
              <div className={styles.loginWho}>
                <span className={styles.loginName}>
                  <bdi>{login.displayName}</bdi>
                </span>
                <span className={styles.loginSignIn} dir="ltr">
                  {login.signIn}
                </span>
                <span className={styles.loginMeta}>
                  <StatusBadge tone="ink" label={t(`PhoneLogins_Role_${ROLES.includes(login.role as PhoneLoginRole) ? login.role : 'custom'}`)} />
                  {login.unlocksWithPassword ? (
                    <StatusBadge tone="success" label={t('PhoneLogins_UnlocksWithPassword')} />
                  ) : (
                    <StatusBadge tone="warning" label={t('PhoneLogins_NeedsCode')} />
                  )}
                  {!login.isActive && <StatusBadge tone="danger" label={t('PhoneLogins_Disabled')} />}
                  <span className={styles.muted}>
                    {login.lastSignInAtUtc ? t('PhoneLogins_LastSignIn', { when: formatDateTime(login.lastSignInAtUtc) }) : t('PhoneLogins_NeverSignedIn')}
                  </span>
                </span>
                {!login.unlocksWithPassword && <span className={styles.muted}>{t('PhoneLogins_NeedsCodeHint')}</span>}
              </div>
              <div className={styles.loginActions}>
                <Button variant={login.unlocksWithPassword ? 'secondary' : 'primary'} onClick={() => setPasswordFor(login)}>
                  {t('PhoneLogins_SetPassword')}
                </Button>
                <Button variant="secondary" onClick={() => setRoleFor(login)}>
                  {t('PhoneLogins_ChangeRole')}
                </Button>
                <Button variant="ghost" onClick={() => void removeLogin(login)}>
                  {t('PhoneLogins_Remove')}
                </Button>
              </div>
            </li>
          ))}
        </ul>
      )}

      {adding && <AddLoginModal onClose={() => setAdding(false)} />}
      {passwordFor && <PasswordModal login={passwordFor} onClose={() => setPasswordFor(null)} />}
      {roleFor && <RoleModal login={roleFor} onClose={() => setRoleFor(null)} />}
    </section>
  )
}

function roleOptions(t: (key: string) => string) {
  return ROLES.map((role) => ({ value: role, label: t(`PhoneLogins_Role_${role}`), hint: t(`PhoneLogins_RoleHint_${role}`) }))
}

function usePasswordRules() {
  const { t } = useTranslation('settings')
  return useMemo(
    () => ({
      password: z.string().min(MIN_PASSWORD, t('PhoneLogins_PasswordShort', { n: MIN_PASSWORD })).max(100, t('PhoneLogins_PasswordLong')),
      confirm: z.string(),
    }),
    [t],
  )
}

/** The two password boxes must agree; the message goes under the second. */
const matching = <T extends { password: string; confirm: string }>(message: string): [(v: T) => boolean, { message: string; path: string[] }] => [
  (v) => v.password === v.confirm,
  { message, path: ['confirm'] },
]

interface AddValues {
  signIn: string
  displayName: string
  role: PhoneLoginRole
  password: string
  confirm: string
}

function AddLoginModal({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation(['settings', 'common'])
  const add = useAddPhoneLogin()
  const errorText = useErrorText()
  const rules = usePasswordRules()
  const [formErrors, setFormErrors] = useState<string[]>([])

  const schema = useMemo(
    () =>
      z
        .object({
          signIn: z.string().refine((v) => v.trim().length >= 3, t('PhoneLogins_SignInRequired', { ns: 'settings' })),
          displayName: z.string().max(100),
          role: z.enum(['owner', 'manager', 'staff']),
          ...rules,
        })
        .refine(...matching<AddValues>(t('PhoneLogins_PasswordMismatch', { ns: 'settings' }))),
    [t, rules],
  )

  const form = useForm<AddValues>({
    resolver: zodResolver<AddValues>(schema),
    defaultValues: { signIn: '', displayName: '', role: 'owner', password: '', confirm: '' },
  })

  const submit = form.handleSubmit(async (values) => {
    setFormErrors([])
    try {
      const made = await add.mutateAsync({
        signIn: values.signIn.trim(),
        displayName: values.displayName.trim() || null,
        role: values.role,
        password: values.password,
      })
      toast.success(t('PhoneLogins_Added', { ns: 'settings', signIn: made.signIn }))
      onClose()
    } catch (failure) {
      const code = isApiError(failure) ? failure.code : ''
      if (code === 'sign_in_taken' || code === 'bad_sign_in') form.setError('signIn', { type: 'server', message: errorText(failure) })
      else if (code === 'weak_password') form.setError('password', { type: 'server', message: errorText(failure) })
      else setFormErrors([errorText(failure)])
    }
  })

  return (
    <Modal onClose={onClose} width={520} title={t('PhoneLogins_AddTitle', { ns: 'settings' })}>
      <form onSubmit={submit} noValidate>
        <ModalBody>
          <div className={styles.loginForm}>
            <FormError messages={formErrors} />
            <TextField<AddValues>
              control={form.control}
              name="signIn"
              label={t('PhoneLogins_SignIn', { ns: 'settings' })}
              hint={t('PhoneLogins_SignInHint', { ns: 'settings' })}
              required
              autoFocus
              autoComplete="off"
              maxLength={255}
              dir="ltr"
            />
            <TextField<AddValues> control={form.control} name="displayName" label={t('PhoneLogins_DisplayName', { ns: 'settings' })} maxLength={100} />
            <SelectField<AddValues, PhoneLoginRole>
              control={form.control}
              name="role"
              label={t('PhoneLogins_Role', { ns: 'settings' })}
              options={roleOptions((k) => t(k, { ns: 'settings' }))}
              required
            />
            <TextField<AddValues>
              control={form.control}
              name="password"
              type="password"
              label={t('PhoneLogins_Password', { ns: 'settings' })}
              hint={t('PhoneLogins_PasswordHint', { ns: 'settings', n: MIN_PASSWORD })}
              required
              autoComplete="new-password"
              maxLength={100}
            />
            <TextField<AddValues>
              control={form.control}
              name="confirm"
              type="password"
              label={t('PhoneLogins_Confirm', { ns: 'settings' })}
              required
              autoComplete="new-password"
              maxLength={100}
            />
          </div>
        </ModalBody>
        <ModalFooter>
          <Button variant="ghost" onClick={onClose} disabled={add.isPending}>
            {t('Cancel', { ns: 'common' })}
          </Button>
          <Button type="submit" variant="primary" loading={add.isPending}>
            {t('PhoneLogins_Add', { ns: 'settings' })}
          </Button>
        </ModalFooter>
      </form>
    </Modal>
  )
}

interface PasswordValues {
  password: string
  confirm: string
}

function PasswordModal({ login, onClose }: { login: PhoneLogin; onClose: () => void }) {
  const { t } = useTranslation(['settings', 'common'])
  const setPassword = useSetPhoneLoginPassword()
  const errorText = useErrorText()
  const rules = usePasswordRules()
  const [formErrors, setFormErrors] = useState<string[]>([])

  const schema = useMemo(
    () => z.object(rules).refine(...matching<PasswordValues>(t('PhoneLogins_PasswordMismatch', { ns: 'settings' }))),
    [t, rules],
  )
  const form = useForm<PasswordValues>({ resolver: zodResolver<PasswordValues>(schema), defaultValues: { password: '', confirm: '' } })

  const submit = form.handleSubmit(async (values) => {
    setFormErrors([])
    try {
      await setPassword.mutateAsync({ id: login.id, password: values.password })
      toast.success(t('PhoneLogins_PasswordSet', { ns: 'settings' }))
      onClose()
    } catch (failure) {
      setFormErrors([errorText(failure)])
    }
  })

  return (
    <Modal onClose={onClose} width={520} title={t('PhoneLogins_SetPasswordTitle', { ns: 'settings', name: login.displayName })}>
      <form onSubmit={submit} noValidate>
        <ModalBody>
          <div className={styles.loginForm}>
            <p className={styles.cardHelp}>{t('PhoneLogins_SetPasswordHelp', { ns: 'settings' })}</p>
            <FormError messages={formErrors} />
            <TextField<PasswordValues>
              control={form.control}
              name="password"
              type="password"
              label={t('PhoneLogins_NewPassword', { ns: 'settings' })}
              hint={t('PhoneLogins_PasswordHint', { ns: 'settings', n: MIN_PASSWORD })}
              required
              autoFocus
              autoComplete="new-password"
              maxLength={100}
            />
            <TextField<PasswordValues>
              control={form.control}
              name="confirm"
              type="password"
              label={t('PhoneLogins_Confirm', { ns: 'settings' })}
              required
              autoComplete="new-password"
              maxLength={100}
            />
          </div>
        </ModalBody>
        <ModalFooter>
          <Button variant="ghost" onClick={onClose} disabled={setPassword.isPending}>
            {t('Cancel', { ns: 'common' })}
          </Button>
          <Button type="submit" variant="primary" loading={setPassword.isPending}>
            {t('PhoneLogins_SetPassword', { ns: 'settings' })}
          </Button>
        </ModalFooter>
      </form>
    </Modal>
  )
}

interface RoleValues {
  role: PhoneLoginRole
}

function RoleModal({ login, onClose }: { login: PhoneLogin; onClose: () => void }) {
  const { t } = useTranslation(['settings', 'common'])
  const setRole = useSetPhoneLoginRole()
  const errorText = useErrorText()
  const [formErrors, setFormErrors] = useState<string[]>([])
  const schema = useMemo(() => z.object({ role: z.enum(['owner', 'manager', 'staff']) }), [])
  const form = useForm<RoleValues>({
    resolver: zodResolver<RoleValues>(schema),
    defaultValues: { role: ROLES.includes(login.role as PhoneLoginRole) ? (login.role as PhoneLoginRole) : 'staff' },
  })

  const submit = form.handleSubmit(async (values) => {
    setFormErrors([])
    try {
      await setRole.mutateAsync({ id: login.id, role: values.role })
      toast.success(t('PhoneLogins_RoleSet', { ns: 'settings' }))
      onClose()
    } catch (failure) {
      setFormErrors([errorText(failure)])
    }
  })

  return (
    <Modal onClose={onClose} width={480} title={t('PhoneLogins_ChangeRoleTitle', { ns: 'settings', name: login.displayName })}>
      <form onSubmit={submit} noValidate>
        <ModalBody>
          <div className={styles.loginForm}>
            <FormError messages={formErrors} />
            <SelectField<RoleValues, PhoneLoginRole>
              control={form.control}
              name="role"
              label={t('PhoneLogins_Role', { ns: 'settings' })}
              hint={t('PhoneLogins_RoleSignsOut', { ns: 'settings' })}
              options={roleOptions((k) => t(k, { ns: 'settings' }))}
              required
            />
          </div>
        </ModalBody>
        <ModalFooter>
          <Button variant="ghost" onClick={onClose} disabled={setRole.isPending}>
            {t('Cancel', { ns: 'common' })}
          </Button>
          <Button type="submit" variant="primary" loading={setRole.isPending}>
            {t('Save', { ns: 'common' })}
          </Button>
        </ModalFooter>
      </form>
    </Modal>
  )
}
