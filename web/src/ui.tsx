// Presentation pieces shared by the dashboard and the agent panel (design: "Call Dispatch - Ecomfy").
import type { ReactNode } from 'react'
import { link } from './api.ts'
import { AGENT, CALL, type Tone } from './status.ts'
import { setLang, tr, useLang, type Lang } from './i18n.ts'
import type { AgentStatus, CallStatus } from './types.ts'

// Lucide-style line icons, encoded as kind:data (p=path, c=circle, l=line, pl=polyline, pg=polygon, r=rect).
const PH = 'p:M22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6 19.79 19.79 0 0 1-3.07-8.67A2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72 12.84 12.84 0 0 0 .7 2.81 2 2 0 0 1-.45 2.11L8.09 9.91a16 16 0 0 0 6 6l1.27-1.27a2 2 0 0 1 2.11-.45 12.84 12.84 0 0 0 2.81.7A2 2 0 0 1 22 16.92z'
const USR = 'p:M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2'
const ICONS = {
  phone: [PH],
  phoneIn: ['pl:16 2 16 8 22 8', 'l:22 2 16 8', PH],
  phoneCall: [PH, 'p:M14.05 2a9 9 0 0 1 8 7.94', 'p:M14.05 6A5 5 0 0 1 18 10'],
  phoneMissed: ['l:22 2 16 8', 'l:16 2 22 8', PH],
  phoneOff: ['p:M10.68 13.31a16 16 0 0 0 3.41 2.6l1.27-1.27a2 2 0 0 1 2.11-.45 12.84 12.84 0 0 0 2.81.7 2 2 0 0 1 1.72 2v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.42 19.42 0 0 1-3.33-2.67m-2.67-3.34a19.79 19.79 0 0 1-3.07-8.63A2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72 12.84 12.84 0 0 0 .7 2.81 2 2 0 0 1-.45 2.11L8.09 9.91', 'l:22 2 2 22'],
  userCheck: [USR, 'c:9 7 4', 'pl:16 11 18 13 22 9'],
  userPlus: [USR, 'c:9 7 4', 'l:19 8 19 14', 'l:22 11 16 11'],
  userX: [USR, 'c:9 7 4', 'l:17 8 22 13', 'l:22 8 17 13'],
  users: [USR, 'c:9 7 4', 'p:M22 21v-2a4 4 0 0 0-3-3.87', 'p:M16 3.13a4 4 0 0 1 0 7.75'],
  headphones: ['p:M3 14h3a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a9 9 0 0 1 18 0v7a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2h3'],
  timer: ['l:10 2 14 2', 'l:12 14 15 11', 'c:12 14 8'],
  clock: ['c:12 12 10', 'pl:12 6 12 12 16 14'],
  gauge: ['p:m12 14 4-4', 'p:M3.34 19a10 10 0 1 1 17.32 0'],
  share: ['c:18 5 3', 'c:6 12 3', 'c:18 19 3', 'l:8.59 13.51 15.42 17.49', 'l:15.41 6.51 8.59 10.49'],
  shield: ['p:M20 13c0 5-3.5 7.5-7.66 8.95a1 1 0 0 1-.67-.01C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.24-2.72a1.17 1.17 0 0 1 1.52 0C14.51 3.81 17 5 19 5a1 1 0 0 1 1 1z', 'p:m9 12 2 2 4-4'],
  activity: ['pl:22 12 18 12 15 21 9 3 6 12 2 12'],
  refresh: ['p:M3 12a9 9 0 0 1 9-9 9.75 9.75 0 0 1 6.74 2.74L21 8', 'p:M21 3v5h-5', 'p:M21 12a9 9 0 0 1-9 9 9.75 9.75 0 0 1-6.74-2.74L3 16', 'p:M8 16H3v5'],
  zap: ['pg:13 2 3 14 12 14 11 22 21 10 12 10 13 2'],
  reset: ['p:M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8', 'p:M3 3v5h5'],
  check: ['pl:20 6 9 17 4 12'],
  checkCircle: ['p:M22 11.08V12a10 10 0 1 1-5.93-9.14', 'pl:22 4 12 14.01 9 11.01'],
  alert: ['p:m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3', 'l:12 9 12 13', 'l:12 17 12.01 17'],
  hourglass: ['p:M5 22h14', 'p:M5 2h14', 'p:M17 22v-4.17a2 2 0 0 0-.59-1.42L12 12l-4.41 4.41A2 2 0 0 0 7 17.83V22', 'p:M7 2v4.17a2 2 0 0 0 .59 1.42L12 12l4.41-4.41A2 2 0 0 0 17 6.17V2'],
  power: ['p:M12 2v10', 'p:M18.4 6.6a9 9 0 1 1-12.79.01'],
  square: ['r:5 5 14 14 2'],
  arrowL: ['p:m12 19-7-7 7-7', 'p:M19 12H5'],
  arrowR: ['p:M5 12h14', 'p:m12 5 7 7-7 7'],
  arrowUR: ['p:M7 7h10v10', 'p:M7 17 17 7'],
  terminal: ['pl:4 17 10 11 4 5', 'l:12 19 20 19'],
  inbox: ['pl:22 12 16 12 14 15 10 15 8 12 2 12', 'p:M5.45 5.11 2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11z'],
  dash: ['r:3 3 7 9 1', 'r:14 3 7 5 1', 'r:14 12 7 9 1', 'r:3 16 7 5 1'],
  x: ['p:M18 6 6 18', 'p:m6 6 12 12'],
} satisfies Record<string, string[]>
export type IconName = keyof typeof ICONS

export function Icon({ name, size = 16, stroke = 2 }: { name: IconName; size?: number; stroke?: number }) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={stroke}
      strokeLinecap="round" strokeLinejoin="round" aria-hidden="true" className="icon">
      {ICONS[name].map((s, i) => {
        const kind = s.slice(0, s.indexOf(':')), v = s.slice(s.indexOf(':') + 1), n = v.split(' ').map(Number)
        switch (kind) {
          case 'p': return <path key={i} d={v} />
          case 'c': return <circle key={i} cx={n[0]} cy={n[1]} r={n[2]} />
          case 'l': return <line key={i} x1={n[0]} y1={n[1]} x2={n[2]} y2={n[3]} />
          case 'pl': return <polyline key={i} points={v} />
          case 'pg': return <polygon key={i} points={v} />
          default: return <rect key={i} x={n[0]} y={n[1]} width={n[2]} height={n[3]} rx={n[4]} />
        }
      })}
    </svg>
  )
}

export function Pill({ tone, icon, children, title }: { tone: Tone; icon: IconName; children: ReactNode; title?: string }) {
  return <span className={`pill t-${tone}`} title={title}><Icon name={icon} size={13} stroke={2.25} />{children}</span>
}
export const CallPill = ({ status }: { status: CallStatus }) => {
  const [tone, icon] = CALL[status]
  return <Pill tone={tone} icon={icon} title={status}>{tr(`call.${status}`)}</Pill>
}
export const AgentPill = ({ status }: { status: AgentStatus }) => {
  const [tone, icon] = AGENT[status]
  return <Pill tone={tone} icon={icon} title={status}>{tr(`agent.${status}`)}</Pill>
}

export function SectionHead({ n, title, note }: { n: string; title: string; note?: string }) {
  return (
    <div className="section-head">
      <span className="section-n">{n}</span>
      <h2>{title}</h2>
      {note && <span className="muted small">{note}</span>}
    </div>
  )
}

/** Page frame: brand, the two screens as tabs, and the live-connection badge. */
export function Shell({ screen, agentHref, connected, children }: {
  screen: 'dashboard' | 'agent'; agentHref: string; connected?: boolean; children: ReactNode
}) {
  const lang = useLang()
  return (
    <div className="app">
      <div className="dots" aria-hidden="true" />
      <header className="top">
        <div className="brand">
          <span className="logo">ecomfy<span>lead</span></span>
          <span className="divider" />
          <span className="eyebrow">{tr('brand.sub')}</span>
        </div>
        <nav className="tabs">
          <a href={link('/')} aria-current={screen === 'dashboard' ? 'page' : undefined}><Icon name="dash" />{tr('nav.dashboard')}</a>
          <a href={agentHref} aria-current={screen === 'agent' ? 'page' : undefined}><Icon name="headphones" />{tr('nav.agent')}</a>
        </nav>
        <div role="group" aria-label={tr('lang.label')} className="lang">
          {(['en', 'es'] as Lang[]).map(l => (
            <button key={l} type="button" aria-pressed={lang === l} onClick={() => setLang(l)}>{l.toUpperCase()}</button>
          ))}
        </div>
        {/* No badge on pages without a live stream (connected undefined). */}
        {connected !== undefined && (
          <span role="status" className={connected ? 'live' : 'live off'}>
            <span className="live-dot" />{connected ? tr('live') : tr('reconnecting')}
          </span>
        )}
      </header>
      <main className="page">{children}</main>
    </div>
  )
}
