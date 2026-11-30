import { useCallback, useEffect, useReducer, useState } from 'react'
import { api, link, subscribe } from './api.ts'
import { agentStatusIcon, applyAgentEvent, conflictMessage, secondsLeft, short, type AgentState } from './logic.ts'
import type { AgentSnapshotDto, AgentStatus, OfferNotice } from './types.ts'

const HEARTBEAT_EVERY_MS = 5000 // well under the 15 s TTL

export function AgentPanel({ agentId }: { agentId: string }) {
  const [state, dispatch] = useReducer(
    (s: AgentState, a: { type: string; data: unknown }) =>
      a.type === 'notice' ? { ...s, notice: a.data as string } : applyAgentEvent(s, a.type, a.data),
    { agent: null, offers: [], notice: null },
  )
  const setNotice = (text: string) => dispatch({ type: 'notice', data: text })
  const notice = state.notice
  const [connected, setConnected] = useState(false)
  const [now, setNow] = useState(() => Date.now())
  const base = `/api/agents/${encodeURIComponent(agentId)}`

  // Reconnect handling: every (re)open refetches the REST snapshot (offers may have changed while away).
  const loadSnapshot = useCallback(async () => {
    const r = await api<AgentSnapshotDto>('GET', `${base}/snapshot`)
    if (r.ok) dispatch({ type: 'snapshot', data: r.data })
    else setNotice(r.status === 404 ? `Agent ${agentId} does not exist.` : `Snapshot failed: ${r.code ?? r.status}`)
  }, [base, agentId])

  useEffect(() => subscribe(`/api/stream/agents/${encodeURIComponent(agentId)}`, (type, data) => {
    dispatch({ type, data })
    if (type === 'offer.created') void api('POST', `/api/calls/${(data as OfferNotice).callId}/ack`, { agentId })
  }, () => void loadSnapshot(), setConnected), [agentId, loadSnapshot])

  useEffect(() => {
    const beat = setInterval(() => void api('POST', `${base}/heartbeat`), HEARTBEAT_EVERY_MS)
    const tick = setInterval(() => setNow(Date.now()), 250)
    void api('POST', `${base}/heartbeat`)
    return () => { clearInterval(beat); clearInterval(tick) }
  }, [base])

  async function setStatus(status: AgentStatus) {
    const r = await api('PATCH', `${base}/status`, { status })
    if (r.ok) void loadSnapshot()
    else setNotice(conflictMessage(r.code ?? String(r.status)))
  }

  async function respond(callId: string, action: 'accept' | 'reject') {
    const r = await api('POST', `/api/calls/${callId}/${action}`, { agentId })
    if (r.ok) setNotice(action === 'accept' ? `You won call ${short(callId)}.` : `Rejected ${short(callId)}.`)
    else setNotice(conflictMessage(r.code ?? String(r.status)))
    // Either way the offer is gone; the snapshot is the truth (BUSY on win, offers list on loss).
    void loadSnapshot()
  }

  async function complete() {
    const id = state.agent?.currentCallId
    if (!id) return
    const r = await api('POST', `/api/calls/${id}/complete`, { agentId })
    setNotice(r.ok ? `Call ${short(id)} completed.` : conflictMessage(r.code ?? String(r.status)))
    void loadSnapshot()
  }

  const a = state.agent
  return (
    <main>
      <header className="bar">
        <h1>Agent panel — {agentId}</h1>
        <span role="status" className={connected ? 'conn ok' : 'conn bad'}>
          {connected ? '● Live' : '○ Reconnecting…'}
        </span>
        <a href={link('/')}>← Dashboard</a>
      </header>

      {a && (
        <section aria-label="Agent status">
          <p>
            {a.name} · <span className={`badge a-${a.status}`}>{agentStatusIcon[a.status]} {a.status}</span>
            {a.currentCallId && <> · on call <code>{short(a.currentCallId)}</code></>}
          </p>
          <div className="buttons">
            {(['AVAILABLE', 'BUSY', 'OFFLINE'] as const).map(s => (
              <button key={s} onClick={() => setStatus(s)} disabled={a.status === s || a.currentCallId != null}
                aria-label={`Set status ${s}`}>{agentStatusIcon[s]} {s}</button>
            ))}
            {a.currentCallId && <button onClick={complete} aria-label={`Complete call ${a.currentCallId}`}>■ Complete call</button>}
          </div>
        </section>
      )}

      <p aria-live="assertive" className="notice">{notice}</p>

      <section aria-label="Incoming offers">
        <h2>Incoming offers ({state.offers.length})</h2>
        {state.offers.length === 0 && <p>No offers ringing.</p>}
        <ul className="offers">
          {state.offers.map(o => {
            const left = secondsLeft(o.ringExpiresAt, now)
            return (
              <li key={o.callId} className="offer">
                <span>🔔 <code>{short(o.callId)}</code> · {o.campaignId} / {o.product} · from {o.from}</span>
                <span className="countdown" aria-label={`${left} seconds left`}>{left}s</span>
                {/* Not disabled at 0 s: the browser clock may drift, the server decides expiry. */}
                <button onClick={() => respond(o.callId, 'accept')}
                  aria-label={`Accept call ${o.callId}`}>✔ Accept</button>
                <button onClick={() => respond(o.callId, 'reject')}
                  aria-label={`Reject call ${o.callId}`}>✖ Reject</button>
              </li>
            )
          })}
        </ul>
      </section>
    </main>
  )
}
