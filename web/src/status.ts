// Status -> tone and icon for pills and buttons (labels: `call.<STATUS>` / `agent.<STATUS>` in i18n.ts).
import type { IconName } from './ui.tsx'
import type { AgentStatus, CallStatus } from './types.ts'

export type Tone = 'ok' | 'bad' | 'warn' | 'info' | 'mute'

// Icon + text on every pill, so status never relies on color alone.
export const CALL: Record<CallStatus, [Tone, IconName]> = {
  RECEIVED: ['mute', 'phoneIn'],
  RINGING: ['warn', 'phoneCall'],
  ASSIGNED: ['info', 'phone'],
  COMPLETED: ['ok', 'checkCircle'],
  UNANSWERED: ['bad', 'phoneMissed'],
  NO_AGENT_AVAILABLE: ['bad', 'userX'],
  ABANDONED: ['bad', 'phoneOff'],
  FAILED: ['bad', 'alert'],
}
export const AGENT: Record<AgentStatus, [Tone, IconName]> = {
  AVAILABLE: ['ok', 'check'],
  BUSY: ['info', 'headphones'],
  OFFLINE: ['mute', 'power'],
}
