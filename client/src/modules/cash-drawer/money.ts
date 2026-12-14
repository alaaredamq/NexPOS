import { formatMoney, ltrIsolate } from '@/ui/format'

/** `$ 1,234.50`, `LBP 800,000`: whole thousands drop the `.00`. A negative amount carries its minus inside the left-to-right isolate, so it
 * stays beside the number in Arabic text. */
export const money = (amount: number, notation: string) => formatMoney(amount, notation, Math.abs(amount) >= 1000 && Number.isInteger(amount) ? 0 : 2)

/** Like `money`, with an explicit `+` for a positive amount (differences, adjustments). */
export const signedMoney = (amount: number, notation: string) => (amount > 0 ? ltrIsolate(`+${money(amount, notation)}`) : money(amount, notation))
