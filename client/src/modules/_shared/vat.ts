import type { TFunction } from 'i18next'
import type { SelectOption } from '@/ui/Select'

/** How VAT applies to a product, as the API spells it. Zero-rated and exempt both charge no VAT; only zero-rated sales count in the VAT return. */
export const VAT_TREATMENTS = ['Standard', 'ZeroRated', 'Exempt'] as const

export type VatTreatment = (typeof VAT_TREATMENTS)[number]

/** Product and category forms: the three choices, labelled in the `common` namespace. */
export function vatOptions(t: TFunction): SelectOption<VatTreatment>[] {
  return VAT_TREATMENTS.map((value) => ({ value, label: vatLabel(t, value) }))
}

export function vatLabel(t: TFunction, treatment: string | null | undefined): string {
  switch (treatment) {
    case 'ZeroRated':
      return t('Vat_ZeroRated', { ns: 'common' })
    case 'Exempt':
      return t('Vat_Exempt', { ns: 'common' })
    default:
      return t('Vat_Standard', { ns: 'common' })
  }
}
