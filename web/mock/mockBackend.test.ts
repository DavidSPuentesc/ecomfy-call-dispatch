// Checks the mock speaks the contract the UI relies on (ring-all, one winner, losers get call.taken).
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { createMockBackend } from './mockBackend.ts'

function setup() {
  let t = Date.parse('2026-11-28T22:00:00Z')
  const timers: Array<() => void> = []
  const m = createMockBackend({ now: () => t, schedule: fn => { timers.push(fn) } })
  for (const id of ['A1', 'A2', 'A3']) {
    m.handle('POST', '/api/agents', { id, name: id, campaigns: ['C'], products: ['P'] })
    m.handle('PATCH', `/api/agents/${id}/status`, { status: 'AVAILABLE' })
  }
  const ring = (pid = 'SIM-1') => m.handle('POST', '/api/webhooks/telephony/simulated',
    { type: 'call.incoming', providerCallId: pid, from: '+1', campaignId: 'C', product: 'P' }).body as { callId: string; status: string; duplicate: boolean }
  return { m, ring, advance: (ms: number) => { t += ms }, fireTimers: () => timers.splice(0).forEach(f => f()) }
}

test('ring-all: one winner, two ALREADY_TAKEN, losers notified', () => {
  const { m, ring, advance } = setup()
  const seen: string[] = []
  m.subscribe('/api/stream/agents/A2', type => seen.push(type))
  const { callId } = ring()
  advance(120)
  const codes = ['A1', 'A2', 'A3'].map(a => {
    const r = m.handle('POST', `/api/calls/${callId}/accept`, { agentId: a })
    return r.status === 200 ? 'WIN' : (r.body as { error: { code: string } }).error.code
  })
  assert.deepEqual(codes, ['WIN', 'ALREADY_TAKEN', 'ALREADY_TAKEN'])
  assert.deepEqual(seen, ['snapshot', 'offer.created', 'call.taken'])
  assert.equal(m.metrics().assigned, 1)
  assert.equal(m.metrics().avgAssignmentMs, 120)
})

test('duplicate provider event returns the same call', () => {
  const { ring } = setup()
  const a = ring('SIM-9')
  const b = ring('SIM-9')
  assert.equal(b.duplicate, true)
  assert.equal(b.callId, a.callId)
})

test('ring timeout makes the call UNANSWERED and the offer unacceptable', () => {
  const { m, ring, fireTimers } = setup()
  const { callId } = ring()
  fireTimers()
  const r = m.handle('POST', `/api/calls/${callId}/accept`, { agentId: 'A1' })
  assert.equal(r.status, 409)
  assert.equal(m.metrics().unanswered, 1)
})

test('no eligible agent ends the call immediately', () => {
  const { m } = setup()
  const r = m.handle('POST', '/api/webhooks/telephony/simulated',
    { type: 'call.incoming', providerCallId: 'X', from: '+1', campaignId: 'C', product: 'OTHER' })
  assert.equal((r.body as { status: string }).status, 'NO_AGENT_AVAILABLE')
})
