import { useCallback, useId, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/ui/Button'
import { formatMoney } from '@/ui/format'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { Select, type SelectOption } from '@/ui/Select'
import { useVoucherCurrencies } from '../../_shared/vouchers/api'
import { VoucherDialog } from '../../_shared/vouchers/VoucherDialog'
import { searchCustomers, type PosCustomer } from '../checkout/api'
import styles from '../checkout/checkout.module.css'

/**
 * "Collect payment" at the till: a customer comes in to pay off their account, with no sale. The cashier finds the customer, then the
 * shared payment dialog takes the money (cash into the open drawer, Whish into the wallet) and offers the receipt voucher. The cart is
 * left as it was.
 */
export function CollectPaymentDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation(['pos', 'vouchers'])
  const inputId = useId()
  const [found, setFound] = useState<Map<number, PosCustomer>>(new Map())
  const [picked, setPicked] = useState<PosCustomer | null>(null)
  const [paying, setPaying] = useState<PosCustomer | null>(null)
  // Balances are kept in the shop's main currency.
  const notation = useVoucherCurrencies().data?.find((c) => c.isDefault)?.notation ?? ''

  const load = useCallback(
    async (query: string) => {
      const customers = await searchCustomers(query.trim())
      setFound((before) => new Map([...before, ...customers.map((c) => [c.id, c] as const)]))
      // Who owes comes first: they are the ones who come to pay.
      return [...customers]
        .sort((a, b) => Number(b.balance > 0) - Number(a.balance > 0))
        .map<SelectOption<number>>((c) => ({
          value: c.id,
          label: c.name,
          hint: c.balance > 0 ? t('customerOwes') + ' ' + formatMoney(c.balance, notation) : c.balance < 0 ? t('customerCredit') + ' ' + formatMoney(-c.balance, notation) : undefined,
        }))
    },
    [t, notation],
  )

  if (paying) return <VoucherDialog account={{ kind: 'customers', id: paying.id }} name={paying.name} balance={paying.balance} onClose={onClose} />

  return (
    <Modal onClose={onClose} width={460} title={t('CollectTitle', { ns: 'vouchers' })}>
      <ModalBody>
        <div className={styles.fieldGroup}>
          <label htmlFor={inputId} className={styles.fieldLabel}>
            {t('collectWho')}
          </label>
          <Select<number>
            id={inputId}
            value={picked ? { value: picked.id, label: picked.name } : null}
            onChange={(option) => setPicked(option ? (found.get(option.value) ?? null) : null)}
            loadOptions={load}
            placeholder={t('collectSearch')}
          />
        </div>
      </ModalBody>
      <ModalFooter>
        <Button variant="ghost" onClick={onClose}>
          {t('Cancel', { ns: 'common' })}
        </Button>
        <Button variant="primary" disabled={!picked} onClick={() => setPaying(picked)}>
          {t('collectNext')}
        </Button>
      </ModalFooter>
    </Modal>
  )
}
