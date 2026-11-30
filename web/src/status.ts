// Status -> tone, icon and human label for pills and buttons.
import type { IconName } from './ui.tsx'
import type { AgentStatus, CallStatus } from './types.ts'

export type Tone = 'ok' | 'bad' | 'warn' | 'info' | 'mute'

// Icon + text on every pill, so status never relies on color alone.
export const CALL: Record<CallStatus, [Tone, IconName, string]> = {
  RECEIVED: ['mute', 'phoneIn', 'Received'],
  RINGING: ['warn', 'phoneCall', 'Ringing'],
  ASSIGNED: ['info', 'phone', 'Assigned'],
  COMPLETED: ['ok', 'checkCircle', 'Completed'],
  UNANSWERED: ['bad', 'phoneMissed', 'Unanswered'],
  NO_AGENT_AVAILABLE: ['bad', 'userX', 'No agent available'],
  ABANDONED: ['bad', 'phoneOff', 'Abandoned'],
  FAILED: ['bad', 'alert', 'Failed'],
}
export const AGENT: Record<AgentStatus, [Tone, IconName, string]> = {
  AVAILABLE: ['ok', 'check', 'Available'],
  BUSY: ['info', 'headphones', 'Busy'],
  OFFLINE: ['mute', 'power', 'Offline'],
}
