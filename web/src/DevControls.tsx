import { useState } from 'react'
import { api } from './api.ts'
import { conflictMessage, short } from './logic.ts'

const CAMPAIGN = 'HEALTH_INSURANCE'
const PRODUCT = 'MEDICARE'
let counter = 0
const uniq = () => `${Date.now().toString(36)}-${++counter}`

const ensureCampaign = () => api('POST', '/api/campaigns', { id: CAMPAIGN, name: 'Health insurance' }) // 409 if it exists: fine

async function createAvailableAgent(products: string[]) {
  const r = await api<{ id: string }>('POST', '/api/agents', { name: `Web ${uniq()}`, campaigns: [CAMPAIGN], products })
  if (r.ok) await api('PATCH', `/api/agents/${r.data.id}/status`, { status: 'AVAILABLE' })
  return r
}

const incoming = (product: string) => api<{ callId: string; status: string }>('POST', '/api/webhooks/telephony/simulated', {
  type: 'call.incoming', providerCallId: `WEB-${uniq()}`, from: '+13055550100',
  campaignId: CAMPAIGN, product, occurredAt: new Date().toISOString(), providerConnectMs: 150,
})

/** Dev-only buttons. The race demo mirrors `Dispatch.Simulator demo-race`: 3 agents accept one call at once. */
export function DevControls() {
  const [log, setLog] = useState<string[]>([])
  const say = (line: string) => setLog(l => [`${new Date().toLocaleTimeString()}  ${line}`, ...l].slice(0, 20))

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
    const results = await Promise.all(agents.map(a =>
      api('POST', `/api/calls/${call.data.callId}/accept`, { agentId: a.data.id })))
    const winners = results.filter(r => r.ok).length
    results.forEach((r, i) => say(`  ${agents[i].data.id}: ${r.ok ? '200 WINNER' : `${r.status} ${r.code} — ${conflictMessage(r.code ?? '')}`}`))
    say(`Race demo on call ${short(call.data.callId)}: ${winners} winner(s) ${winners === 1 ? '✔' : '✖ INVARIANT BROKEN'}`)
  }

  return (
    <section aria-label="Dev controls" className="dev">
      <h2>Dev controls</h2>
      <div className="buttons">
        <button onClick={onCreateAgent} aria-label="Create an available agent">+ Agent</button>
        <button onClick={onIncoming} aria-label="Simulate an incoming call">☎ Incoming call</button>
        <button onClick={onRace} aria-label="Run the race demo: three agents accept one call at once">⚡ Race demo</button>
      </div>
      <pre aria-live="polite" className="log">{log.join('\n')}</pre>
    </section>
  )
}
