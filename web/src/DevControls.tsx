import { useState } from 'react'
import { agentComplete, api, callerHangup } from './api.ts'
import { contenders, judgeHangupRace, short, summarizeAccepts, type AcceptOutcome, type HangupRaceVerdict } from './logic.ts'
import type { AgentSnapshotDto, CallDto } from './types.ts'
import { conflictText, tr, useLang } from './i18n.ts'
import { Icon, SectionHead } from './ui.tsx'

const CAMPAIGN = 'HEALTH_INSURANCE'
const PRODUCT = 'MEDICARE'
const RACERS = 4 // browsers keep ~6 connections per host: 4 racers + heartbeats still fit
let counter = 0
const uniq = () => `${Date.now().toString(36)}-${++counter}`

// Agents created here have no panel open, so nobody would send their heartbeat: after HeartbeatTtlSeconds (15 s)
// the sweeper marks them OFFLINE, and a BUSY one is reaped as FAILED. The dashboard keeps them alive instead.
// shortcut: lives in this tab's memory; reloading the page stops the heartbeats (agents go OFFLINE in 15 s).
const alive = new Set<string>()
setInterval(() => {
  for (const id of alive)
    void api('POST', `/api/agents/${id}/heartbeat`).then(r => { if (r.status === 404) alive.delete(id) })
}, 5000)

const ensureCampaign = () => api('POST', '/api/campaigns', { id: CAMPAIGN, name: 'Health insurance' }) // 409 if it exists: fine

async function createAvailableAgent(products: string[]) {
  const r = await api<{ id: string }>('POST', '/api/agents', { name: `Web ${uniq()}`, campaigns: [CAMPAIGN], products })
  if (r.ok) {
    await api('PATCH', `/api/agents/${r.data.id}/status`, { status: 'AVAILABLE' })
    alive.add(r.data.id)
  }
  return r
}

const incoming = (product: string, providerCallId = `WEB-${uniq()}`) => api<{ callId: string; status: string }>('POST', '/api/webhooks/telephony/simulated', {
  type: 'call.incoming', providerCallId, from: '+13055550100',
  campaignId: CAMPAIGN, product, occurredAt: new Date().toISOString(), providerConnectMs: 150,
})

const accept = (callId: string, agentId: string) => api('POST', `/api/calls/${callId}/accept`, { agentId })
// After the talk time the winner hangs up and goes back to AVAILABLE. The backend then offers it the calls that are
// still ringing; the simulated agent takes the first one it wins, so a queue of ringing calls drains agent by agent.
const completeLater = (callId: string, agentId: string, seconds: number) =>
  setTimeout(async () => {
    const done = await agentComplete(callId, agentId)
    for (const offer of done.data?.lateOffers ?? []) {
      if ((await accept(offer.callId, agentId)).ok) return completeLater(offer.callId, agentId, seconds)
    }
  }, seconds * 1000)

const getCall = (callId: string) => api<CallDto>('GET', `/api/calls/${callId}`)
const agentStatus = async (agentId: string) =>
  (await api<AgentSnapshotDto>('GET', `/api/agents/${agentId}/snapshot`)).data?.agent.status

/** Fresh agents on a product nobody else has, so an edge-case test never touches the other calls on screen. */
async function isolatedAgents(n: number) {
  await ensureCampaign()
  const product = `EDGE-${uniq()}`
  const created = await Promise.all(Array.from({ length: n }, () => createAvailableAgent([product])))
  return created.every(r => r.ok) ? { product, ids: created.map(r => r.data.id) } : null
}

/** Starts a call on the isolated product and returns it only if it is ringing. */
async function ringingCall(product: string) {
  const providerCallId = `WEB-${uniq()}`
  const r = await incoming(product, providerCallId)
  return { ok: r.ok && r.data.status === 'RINGING', callId: r.data?.callId, providerCallId, status: r.data?.status ?? r.code ?? String(r.status) }
}

const shuffled = <T,>(xs: T[]) => xs.map(x => [Math.random(), x] as const).sort((a, b) => a[0] - b[0]).map(p => p[1])

/** Dev-only controls. The race demo mirrors `Dispatch.Simulator demo-race`: 3 agents accept one call at once. */
export function DevControls() {
  useLang()
  const [log, setLog] = useState<[string, string][]>([])
  const [agentCount, setAgentCount] = useState(5)
  const [callCount, setCallCount] = useState(3)
  const [autoAccept, setAutoAccept] = useState(true)
  const [talkSeconds, setTalkSeconds] = useState(10)
  const [busy, setBusy] = useState(false)
  const [rounds, setRounds] = useState(10)
  const say = (line: string) => setLog(l => [[new Date().toLocaleTimeString(), line] as [string, string], ...l].slice(0, 60))

  async function onCreateAgent() {
    await ensureCampaign()
    const r = await createAvailableAgent([PRODUCT])
    say(r.ok ? tr('log.created', { id: r.data.id }) : tr('log.createFailed', { code: r.code ?? r.status }))
  }

  async function onRace() {
    await ensureCampaign()
    // A product unique to this run, so only these 3 fresh agents are eligible.
    const product = `RACE-${uniq()}`
    const agents = await Promise.all([0, 1, 2].map(() => createAvailableAgent([product])))
    if (agents.some(a => !a.ok)) { say(tr('log.race.noAgents')); return }
    const call = await incoming(product)
    if (!call.ok || call.data.status !== 'RINGING') { say(tr('log.race.notRinging', { status: call.data?.status ?? call.code ?? '' })); return }
    const results = await Promise.all(agents.map(a => accept(call.data.callId, a.data.id)))
    const winners = results.filter(r => r.ok).length
    results.forEach((r, i) => {
      say(r.ok ? tr('log.race.winner', { id: agents[i].data.id }) : `  ${agents[i].data.id}: ${r.status} ${r.code} — ${conflictText(r.code ?? '')}`)
      if (r.ok) completeLater(call.data.callId, agents[i].data.id, talkSeconds)
    })
    say(tr('log.race.summary', { call: short(call.data.callId), n: winners, mark: winners === 1 ? '✔' : tr('log.broken') }))
  }

  async function onAddAgents() {
    setBusy(true)
    await ensureCampaign()
    const created = await Promise.all(Array.from({ length: agentCount }, () => createAvailableAgent([PRODUCT])))
    say(tr('log.createdMany', { ok: created.filter(r => r.ok).length, n: agentCount, product: PRODUCT }))
    setBusy(false)
  }

  // The single call and the burst share one path, so "accept automatically" applies to both.
  async function onBurst(count: number) {
    setBusy(true)
    const calls = await Promise.all(Array.from({ length: count }, () => incoming(PRODUCT)))
    const ringing = calls.filter(c => c.ok && c.data.status === 'RINGING').map(c => c.data.callId)
    const byStatus = calls.reduce<Record<string, number>>((m, c) => {
      const k = c.ok ? c.data.status : `error ${c.code ?? c.status}`
      return { ...m, [k]: (m[k] ?? 0) + 1 }
    }, {})
    say(tr('log.burst', { n: count, summary: Object.entries(byStatus).map(([k, n]) => `${n} ${k}`).join(', ') }))
    if (autoAccept && ringing.length > 0) {
      // Each call is raced by RACERS agents at the same instant, call after call. Firing every agent at every call
      // (200 × 100 = 20,000 requests) overflowed the browser (NETWORK_ERROR) and starved the heartbeats.
      const agents = shuffled([...alive])
      const outcomes: AcceptOutcome[] = []
      for (const [i, callId] of ringing.entries()) {
        outcomes.push(...await Promise.all(contenders(agents, i, RACERS).map(async agentId => {
          const r = await accept(callId, agentId)
          if (r.ok) completeLater(callId, agentId, talkSeconds)
          return { callId, ok: r.ok, code: r.code }
        })))
      }
      const s = summarizeAccepts(outcomes)
      const lost = Object.entries(s.lost).map(([code, n]) => `${n} ${code}`).join(', ') || tr('log.none')
      say(tr('log.accepts', {
        accepts: outcomes.length, calls: s.calls, one: s.oneWinner, none: s.noWinner, many: s.manyWinners,
        mark: s.manyWinners === 0 ? '✔' : tr('log.broken'), lost,
      }))
      if (s.noWinner > 0) say(tr('log.noWinner'))
    } else if (ringing.length > 0) {
      say(tr('log.manual'))
    }
    setBusy(false)
  }

  // Caller hangs up while the call rings: ABANDONED, offers cancelled, and a late accept must be refused.
  async function onHangupRinging() {
    setBusy(true)
    const name = tr('edge.ringing')
    const s = await isolatedAgents(2)
    const call = s && await ringingCall(s.product)
    if (!s || !call || !call.ok) { say(tr('edge.setupFailed', { test: name, status: call?.status ?? '-' })); setBusy(false); return }
    await callerHangup(call.providerCallId)
    const late = await accept(call.callId, s.ids[0])
    const status = (await getCall(call.callId)).data?.status
    const ok = status === 'ABANDONED' && !late.ok
    say(tr('edge.ringing.result', { status: status ?? '?', code: late.ok ? '200' : `${late.status} ${late.code}`, mark: ok ? '✔' : tr('log.broken') }))
    setBusy(false)
  }

  // Agent accepts, then the caller hangs up: COMPLETED by caller_hangup and the agent is free again.
  async function onHangupAfterAccept() {
    setBusy(true)
    const name = tr('edge.afterAccept')
    const s = await isolatedAgents(2)
    const call = s && await ringingCall(s.product)
    if (!s || !call || !call.ok) { say(tr('edge.setupFailed', { test: name, status: call?.status ?? '-' })); setBusy(false); return }
    const won = await accept(call.callId, s.ids[0])
    await callerHangup(call.providerCallId)
    const final = (await getCall(call.callId)).data
    const agent = await agentStatus(s.ids[0])
    const ok = won.ok && final?.status === 'COMPLETED' && final.endReason === 'caller_hangup' && agent === 'AVAILABLE'
    say(tr('edge.after.result', {
      accept: won.ok ? '200' : `${won.status} ${won.code}`, status: final?.status ?? '?', reason: final?.endReason ?? '-',
      agent: agent ?? '?', mark: ok ? '✔' : tr('log.broken'),
    }))
    setBusy(false)
  }

  // N rounds of 3 accepts + the caller's hang-up fired at the same moment; every round must end in a legal state.
  async function onHangupRace() {
    setBusy(true)
    const name = tr('edge.race')
    const s = await isolatedAgents(3)
    if (!s) { say(tr('edge.setupFailed', { test: name, status: '-' })); setBusy(false); return }
    const tally: Record<HangupRaceVerdict, number> = { hangup: 0, accept: 0, violation: 0 }
    for (let n = 1; n <= rounds; n++) {
      const call = await ringingCall(s.product)
      if (!call.ok) { say(tr('edge.setupFailed', { test: name, status: call.status })); break }
      // Without jitter the request sent first always wins; a random 0-6 ms start per request lets both outcomes show up.
      const jitter = <T,>(send: () => Promise<T>) => new Promise<void>(r => setTimeout(r, Math.random() * 6)).then(send)
      const [hang, ...accepts] = await Promise.all([
        jitter(() => callerHangup(call.providerCallId)), ...s.ids.map(id => jitter(() => accept(call.callId, id))),
      ])
      const winners = accepts.map((r, i) => (r.ok ? s.ids[i] : null)).filter((id): id is string => id !== null)
      const final = (await getCall(call.callId)).data
      const freed = winners.length === 0 || (await agentStatus(winners[0])) === 'AVAILABLE'
      const verdict = hang.ok ? judgeHangupRace(final?.status ?? '?', final?.endReason ?? null, winners.length, freed) : 'violation'
      tally[verdict]++
      if (verdict === 'violation')
        say(tr('edge.race.round', { n, status: final?.status ?? '?', winners: winners.length }))
    }
    say(tr('edge.race.result', {
      rounds, hangup: tally.hangup, accept: tally.accept, bad: tally.violation, mark: tally.violation === 0 ? '✔' : tr('log.broken'),
    }))
    setBusy(false)
  }

  async function onReset() {
    if (!window.confirm(tr('dev.reset.confirm'))) return
    const r = await api('POST', '/api/dev/reset')
    if (!r.ok) { say(tr('log.resetFailed', { code: r.code ?? r.status })); return }
    alive.clear()
    location.reload() // the dashboard stream re-sends a fresh (empty) snapshot on connect
  }

  const num = (set: (n: number) => void) => (e: { target: { value: string } }) => set(Math.max(1, Number(e.target.value) || 1))
  return (
    <section aria-label={tr('sec.dev')} className="section">
      <SectionHead n="03" title={tr('sec.dev')} />
      <div className="dev-grid">
        <div className="card pad stack">
          <div className="buttons">
            <button className="btn" onClick={onCreateAgent} aria-label={tr('dev.agent.aria')}><Icon name="userPlus" />{tr('dev.agent')}</button>
            <button className="btn" disabled={busy} onClick={() => onBurst(1)} aria-label={tr('dev.incoming.aria')}><Icon name="phoneIn" />{tr('dev.incoming')}</button>
            <button className="btn" onClick={onRace} aria-label={tr('dev.race.aria')}><Icon name="zap" />{tr('dev.race')}</button>
            <button className="btn danger" onClick={onReset} aria-label={tr('dev.reset.aria')}><Icon name="reset" />{tr('dev.reset')}</button>
          </div>
          <div className="rule" />
          <span className="eyebrow">{tr('dev.sim')}</span>
          <div className="fields">
            <label>{tr('dev.agents')}<input type="number" min={1} max={100} value={agentCount} onChange={num(setAgentCount)} /></label>
            <label>{tr('dev.calls')}<input type="number" min={1} max={100} value={callCount} onChange={num(setCallCount)} /></label>
            <label>{tr('dev.talk')}<input type="number" min={1} max={300} value={talkSeconds} onChange={num(setTalkSeconds)} /></label>
          </div>
          <label className="check">
            <input type="checkbox" checked={autoAccept} onChange={e => setAutoAccept(e.target.checked)} />{tr('dev.auto')}
          </label>
          <p className="muted small">
            {tr(autoAccept ? 'dev.auto.on' : 'dev.auto.off')}
          </p>
          <div className="buttons">
            <button className="btn" disabled={busy} onClick={onAddAgents}><Icon name="users" />{tr('dev.addAgents')}</button>
            <button className="btn primary" disabled={busy} onClick={() => onBurst(callCount)}>{tr('dev.launch')}<Icon name="arrowR" /></button>
          </div>
        </div>
        <div className="card pad stack">
          <span className="eyebrow">{tr('edge.title')}</span>
          <p className="muted small">{tr('edge.help')}</p>
          <div className="buttons">
            <button className="btn" disabled={busy} onClick={onHangupRinging}><Icon name="phoneOff" />{tr('edge.ringing')}</button>
            <button className="btn" disabled={busy} onClick={onHangupAfterAccept}><Icon name="phoneMissed" />{tr('edge.afterAccept')}</button>
          </div>
          <div className="fields">
            <label>{tr('edge.rounds')}<input type="number" min={1} max={200} value={rounds} onChange={num(setRounds)} /></label>
          </div>
          <div className="buttons">
            <button className="btn primary" disabled={busy} onClick={onHangupRace}><Icon name="zap" />{tr('edge.race')}</button>
          </div>
          <p className="muted small">{tr('edge.race.help')}</p>
        </div>
        <div className="card log-card">
          <div className="eyebrow row"><Icon name="terminal" />{tr('dev.log')}</div>
          <div aria-live="polite" className="log">
            {log.map(([t, msg], i) => <div key={i} className="log-line"><span className="log-t">{t}</span><span>{msg}</span></div>)}
            {log.length === 0 && <span className="muted">{tr('dev.log.empty')}</span>}
          </div>
        </div>
      </div>
    </section>
  )
}
