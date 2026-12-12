import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { api, type ClientType } from '../api'
import { addMonths, isoToday, span } from '../format'
import { Item, Stagger } from '../fx'
import { Icon, useAction } from '../ui'

const TYPES: [ClientType, string, string][] = [
  ['pos', 'POS only', 'offline: a licence, nothing to connect'],
  ['online', 'POS + Online', 'a licence, plus cloud copy, phone app and online menu'],
  ['menu', 'Online menu only', 'no POS, no licence: just their menu'],
]
export function NewClient() {
  const navigate = useNavigate()
  const { run, busy } = useAction()
  const [f, setF] = useState({ name: '', phone: '', email: '', notes: '' })
  const [type, setType] = useState<ClientType>('online')
  // The last day of Online they paid for; empty is "none yet" (not allowed for the menu, which is offline without paid time).
  const [until, setUntil] = useState('')
  const today = isoToday()
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => setF({ ...f, [k]: e.target.value })
  const pickType = (t: ClientType) => {
    setType(t)
    // The menu is usually sold by the year: suggest a year from today when no day was picked yet. Any day can be picked instead.
    if (t === 'menu' && !until) setUntil(addMonths(today, 12))
  }

  const submit = async (e: React.FormEvent) => {
    e.preventDefault()
    const r = await run(() => api.createClient({ name: f.name.trim(), phone: f.phone || undefined, email: f.email || undefined, notes: f.notes || undefined, type, until: type === 'pos' ? null : until || null }),
      (r) => `${r.client.name} added.`)
    if (!r) return
    if (r.siteId) navigate('/sites/' + r.siteId, { state: { link: r.link ? { url: r.link.url, expiresAtUtc: r.link.expiresAtUtc } : null } })
    else navigate('/clients/' + r.client.id + (type === 'menu' ? '#phone' : '#licences'))
  }

  return (
    <Stagger>
      <Item as="div" className="page-head">
        <div>
          <Link className="crumb" to="/"><Icon id="back" />Clients</Link>
          <h1>New client</h1>
          <p className="sub">One form. For POS + Online you get their first branch and the link to send the owner; for POS only, issue their licence key next; for the online menu only, add their phone login next.</p>
        </div>
      </Item>
      <Item as="form" className="card" style={{ maxWidth: 720 }} onSubmit={submit}>
        <label htmlFor="name" style={{ marginTop: 0 }}>Shop name</label>
        <input id="name" value={f.name} onChange={set('name')} required maxLength={200} autoFocus />
        <div className="fields2">
          <div><label htmlFor="phone">Phone <span className="opt">(optional)</span></label><input id="phone" value={f.phone} onChange={set('phone')} /></div>
          <div><label htmlFor="email">Email <span className="opt">(optional)</span></label><input id="email" type="email" value={f.email} onChange={set('email')} /></div>
        </div>
        <label htmlFor="notes">Notes <span className="opt">(optional)</span></label>
        <textarea id="notes" value={f.notes} onChange={set('notes')} />

        <fieldset className="bare">
          <legend>What they bought</legend>
          <div className="plans three">
            {TYPES.map(([t, label, help]) => (
              <label key={t}><input type="radio" name="type" checked={type === t} onChange={() => pickType(t)} /><span>{label}<small>{help}</small></span></label>
            ))}
          </div>
        </fieldset>

        {type !== 'pos' && (
          <div style={{ marginTop: 14 }}>
            <label htmlFor="until">Online ends on {type !== 'menu' && <span className="opt">(the last day they paid for; empty: none yet)</span>}</label>
            <div className="row" style={{ flexWrap: 'nowrap' }}>
              <input id="until" type="date" value={until} min={today} max={addMonths(today, 60)} required={type === 'menu'} onChange={(e) => setUntil(e.target.value)} style={{ width: 'auto' }} />
              {until && <span className="muted">{until === today ? 'ends today' : span(today, until)}</span>}
              {until && type !== 'menu' && <button type="button" className="btn ghost sm" onClick={() => setUntil('')}>None yet</button>}
            </div>
            <p className="help">One Online subscription covers the cloud copy, the phone app and the online menu. It runs to the end of that day, then a grace week; after that all of it stops, the menu included, until you set a later day on their page. {type === 'menu' ? 'The menu needs a day: without paid time it is offline.' : 'Empty means nothing works yet.'}</p>
          </div>
        )}
        <p style={{ margin: '22px 0 0' }}><button type="submit" className="btn" style={{ minHeight: 44, padding: '0 22px' }} disabled={busy}>Create client</button></p>
      </Item>
    </Stagger>
  )
}
