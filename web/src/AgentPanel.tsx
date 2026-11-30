import { useCallback, useEffect, useReducer, useState } from 'react'
import { api, link, subscribe } from './api.ts'
import { applyAgentEvent, conflictMessage, emptyAgent, secondsLeft, short, type AgentState } from './logic.ts'
import { AGENT } from './status.ts'
import { AgentPill, Icon, Shell } from './ui.tsx'
import type { AgentSnapshotDto, AgentStatus, OfferNotice } from './types.ts'

const HEARTBEAT_EVERY_MS = 5000 // well under the 15 s TTL

export function AgentPanel({ agentId }: { agentId: string }) {
  const [state, dispatch] = useReducer(
    (s: AgentState, a: { type: string; data: unknown }) =>
      a.type === 'notice' ? { ...s, notice: a.data as string } : applyAgentEvent(s, a.type, a.data),
    emptyAgent,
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
  const here = link(`/agent/${encodeURIComponent(agentId)}`)
  return (
    <Shell screen="agent" connected={connected} agentHref={here}>
      <div className="panel">
        <a className="btn back" href={link('/')}><Icon name="arrowL" />Dashboard</a>

        <section className="card pad hero-card" aria-label="Agent status">
          <span className="ghost" aria-hidden="true"><Icon name="headphones" size={180} stroke={1.5} /></span>
          <div className="agent-head">
            <div className="stack-sm grow">
              <span className="eyebrow">Agent panel</span>
              <h1 className="agent-id">{agentId}</h1>
              {a && <div className="row soft">{a.name}<AgentPill status={a.status} /></div>}
            </div>
            {a && (
              <div className="stats">
                <div className="stat"><span className="eyebrow">Received</span><strong>{a.offersReceived}</strong></div>
                <div className="stat"><span className="eyebrow">Accepted</span><strong>{a.callsAccepted}</strong></div>
              </div>
            )}
          </div>
          {a && (
            <div className="stack-sm">
              <span className="eyebrow">Set status</span>
              <div role="group" aria-label="Agent status" className="buttons">
                {(['AVAILABLE', 'BUSY', 'OFFLINE'] as const).map(s => (
                  <button key={s} className={a.status === s ? 'btn big on' : 'btn big'} aria-pressed={a.status === s}
                    onClick={() => setStatus(s)} disabled={a.currentCallId != null}
                    aria-label={`Set status ${s}`}><Icon name={AGENT[s][1]} />{AGENT[s][2]}</button>
                ))}
              </div>
              {a.currentCallId && (
                <div className="on-call">
                  <span>On call <span className="mono">{short(a.currentCallId)}</span>: finish it to take new calls.</span>
                  <button className="btn primary" onClick={complete} aria-label={`Complete call ${a.currentCallId}`}>
                    <Icon name="square" />Complete call
                  </button>
                </div>
              )}
            </div>
          )}
        </section>

        <p aria-live="assertive" className="notice">{notice}</p>

        <section aria-label="Incoming offers" className="stack">
          <div className="row">
            <h2 className="h2">Incoming offers</h2>
            <span className="count">{state.offers.length}</span>
          </div>
          {state.offers.map(o => {
            const left = secondsLeft(o.ringExpiresAt, now)
            return (
              <div key={o.callId} className="offer">
                <span className="offer-icon"><Icon name="phoneCall" size={20} /></span>
                <div className="grow stack-xs">
                  <strong>{o.campaignId} · {o.product}</strong>
                  <span className="soft small">Call <span className="mono">{short(o.callId)}</span> · from {o.from}</span>
                </div>
                <span className="countdown" aria-label={`${left} seconds left`}>{left}s</span>
                {/* Not disabled at 0 s: the browser clock may drift, the server decides expiry. */}
                <button className="btn" onClick={() => respond(o.callId, 'reject')} aria-label={`Reject call ${o.callId}`}>
                  <Icon name="x" />Decline
                </button>
                <button className="btn primary" onClick={() => respond(o.callId, 'accept')} aria-label={`Accept call ${o.callId}`}>
                  <Icon name="check" />Accept
                </button>
              </div>
            )
          })}
          {state.offers.length === 0 && (
            <div className="empty-card">
              <span className="ghost" aria-hidden="true"><Icon name="inbox" size={120} stroke={1.5} /></span>
              <span className="empty-icon"><Icon name="inbox" size={22} /></span>
              <div className="stack-xs">
                <strong>No offers ringing</strong>
                <span className="muted">
                  {a?.status === 'AVAILABLE' ? 'Waiting for calls — offers ring here as they arrive.'
                    : a?.status === 'BUSY' ? 'You are on a call; new offers arrive when you are Available again.'
                    : 'Set yourself Available to start receiving calls.'}
                </span>
              </div>
            </div>
          )}
        </section>
      </div>
    </Shell>
  )
}

/** `/agent` without an id: the "Agent panel" tab when no agent exists yet. */
export function NoAgent() {
  return (
    <Shell screen="agent" connected={false} agentHref={link('/agent')}>
      <div className="card pad stack narrow">
        <h2 className="h2">No agents yet</h2>
        <p className="soft">Create an agent from Dev controls to open its panel.</p>
        <a className="btn primary self-start" href={link('/')}><Icon name="arrowL" />Back to dashboard</a>
      </div>
    </Shell>
  )
}
