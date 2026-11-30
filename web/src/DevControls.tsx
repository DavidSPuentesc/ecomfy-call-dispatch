import { useState } from 'react'
import { api } from './api.ts'
import { conflictMessage, short, summarizeAccepts, type AcceptOutcome } from './logic.ts'

const CAMPAIGN = 'HEALTH_INSURANCE'
const PRODUCT = 'MEDICARE'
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

const incoming = (product: string) => api<{ callId: string; status: string }>('POST', '/api/webhooks/telephony/simulated', {
  type: 'call.incoming', providerCallId: `WEB-${uniq()}`, from: '+13055550100',
  campaignId: CAMPAIGN, product, occurredAt: new Date().toISOString(), providerConnectMs: 150,
})

const accept = (callId: string, agentId: string) => api('POST', `/api/calls/${callId}/accept`, { agentId })
// After the talk time the winner hangs up, so the agent goes back to AVAILABLE for the next round.
const completeLater = (callId: string, agentId: string, seconds: number) =>
  setTimeout(() => void api('POST', `/api/calls/${callId}/complete`, { agentId }), seconds * 1000)

const shuffled = <T,>(xs: T[]) => xs.map(x => [Math.random(), x] as const).sort((a, b) => a[0] - b[0]).map(p => p[1])

/** Dev-only controls. The race demo mirrors `Dispatch.Simulator demo-race`: 3 agents accept one call at once. */
export function DevControls() {
  const [log, setLog] = useState<string[]>([])
  const [agentCount, setAgentCount] = useState(5)
  const [callCount, setCallCount] = useState(3)
  const [autoAccept, setAutoAccept] = useState(true)
  const [talkSeconds, setTalkSeconds] = useState(10)
  const [busy, setBusy] = useState(false)
  const say = (line: string) => setLog(l => [`${new Date().toLocaleTimeString()}  ${line}`, ...l].slice(0, 40))

  async function onCreateAgent() {
    await ensureCampaign()
    const r = await createAvailableAgent([PRODUCT])
    say(r.ok ? `Created agent ${r.data.id} (AVAILABLE)` : `Create agent failed: ${r.code ?? r.status}`)
  }

  async function onIncoming() {
    const r = await incoming(PRODUCT)
    say(r.ok ? `Call ${short(r.data.callId)} → ${r.data.status}` : `Incoming failed: ${r.code ?? r.status}`)
  }

  async function onRace() {
    await ensureCampaign()
    // A product unique to this run, so only these 3 fresh agents are eligible.
    const product = `RACE-${uniq()}`
    const agents = await Promise.all([0, 1, 2].map(() => createAvailableAgent([product])))
    if (agents.some(a => !a.ok)) { say('Race demo: could not create agents'); return }
    const call = await incoming(product)
    if (!call.ok || call.data.status !== 'RINGING') { say(`Race demo: call not ringing (${call.data?.status ?? call.code})`); return }
    const results = await Promise.all(agents.map(a => accept(call.data.callId, a.data.id)))
    const winners = results.filter(r => r.ok).length
    results.forEach((r, i) => {
      say(`  ${agents[i].data.id}: ${r.ok ? '200 WINNER' : `${r.status} ${r.code} — ${conflictMessage(r.code ?? '')}`}`)
      if (r.ok) completeLater(call.data.callId, agents[i].data.id, talkSeconds)
    })
    say(`Race demo on call ${short(call.data.callId)}: ${winners} winner(s) ${winners === 1 ? '✔' : '✖ INVARIANT BROKEN'}`)
  }

  async function onAddAgents() {
    setBusy(true)
    await ensureCampaign()
    const created = await Promise.all(Array.from({ length: agentCount }, () => createAvailableAgent([PRODUCT])))
    say(`Created ${created.filter(r => r.ok).length}/${agentCount} AVAILABLE agents (${PRODUCT})`)
    setBusy(false)
  }

  async function onBurst() {
    setBusy(true)
    const calls = await Promise.all(Array.from({ length: callCount }, () => incoming(PRODUCT)))
    const ringing = calls.filter(c => c.ok && c.data.status === 'RINGING').map(c => c.data.callId)
    const byStatus = calls.reduce<Record<string, number>>((m, c) => {
      const k = c.ok ? c.data.status : `error ${c.code ?? c.status}`
      return { ...m, [k]: (m[k] ?? 0) + 1 }
    }, {})
    say(`${callCount} simultaneous calls → ${Object.entries(byStatus).map(([k, n]) => `${n} ${k}`).join(', ')}`)
    if (autoAccept && ringing.length > 0) {
      // Every kept-alive agent tries to accept every ringing call at once: calls × agents concurrent claims.
      const agents = [...alive]
      const outcomes: AcceptOutcome[] = await Promise.all(ringing.flatMap(callId =>
        shuffled(agents).map(async agentId => {
          const r = await accept(callId, agentId)
          if (r.ok) completeLater(callId, agentId, talkSeconds)
          return { callId, ok: r.ok, code: r.code }
        })))
      const s = summarizeAccepts(outcomes)
      const lost = Object.entries(s.lost).map(([code, n]) => `${n} ${code}`).join(', ') || 'none'
      say(`  ${outcomes.length} accepts on ${s.calls} calls: ${s.oneWinner} with 1 winner, ${s.noWinner} with none, `
        + `${s.manyWinners} with 2+ ${s.manyWinners === 0 ? '✔' : '✖ INVARIANT BROKEN'} · rejected: ${lost}`)
      if (s.noWinner > 0) say(`  calls with no winner keep ringing until the 30 s timeout (UNANSWERED)`)
    } else if (ringing.length > 0) {
      say('  Ringing: open agent panels (Agents table → open) to accept by hand within 30 s')
    }
    setBusy(false)
  }

  async function onReset() {
    if (!window.confirm('Delete every call, agent and campaign?')) return
    const r = await api('POST', '/api/dev/reset')
    if (!r.ok) { say(`Reset failed: ${r.code ?? r.status}`); return }
    alive.clear()
    location.reload() // the dashboard stream re-sends a fresh (empty) snapshot on connect
  }

  return (
    <section aria-label="Dev controls" className="dev">
      <h2>Dev controls</h2>
      <div className="buttons">
        <button onClick={onCreateAgent} aria-label="Create an available agent">+ Agent</button>
        <button onClick={onIncoming} aria-label="Simulate an incoming call">☎ Incoming call</button>
        <button onClick={onRace} aria-label="Run the race demo: three agents accept one call at once">⚡ Race demo</button>
        <button onClick={onReset} aria-label="Delete all data and start over">🗑 Reset</button>
      </div>
      <h3>Simultaneous test</h3>
      <div className="buttons">
        <label>Agents <input type="number" min={1} max={100} value={agentCount}
          onChange={e => setAgentCount(Math.max(1, Number(e.target.value)))} /></label>
        <button disabled={busy} onClick={onAddAgents}>+ Add agents</button>
        <label>Calls <input type="number" min={1} max={100} value={callCount}
          onChange={e => setCallCount(Math.max(1, Number(e.target.value)))} /></label>
        <label><input type="checkbox" checked={autoAccept} onChange={e => setAutoAccept(e.target.checked)} /> agents accept automatically</label>
        <label>Talk time (s) <input type="number" min={1} max={300} value={talkSeconds}
          onChange={e => setTalkSeconds(Math.max(1, Number(e.target.value)))} /></label>
        <button disabled={busy} onClick={onBurst}>☎☎ Launch calls at once</button>
      </div>
      <pre aria-live="polite" className="log">{log.join('\n')}</pre>
    </section>
  )
}
