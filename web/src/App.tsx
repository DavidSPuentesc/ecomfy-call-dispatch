import { AgentPanel, NoAgent } from './AgentPanel.tsx'
import { Dashboard } from './Dashboard.tsx'
import './App.css'

// Three routes only, so no router dependency: `/`, `/agent/:id` and `/agent` (no agent yet).
export default function App() {
  const m = location.pathname.match(/^\/agent\/([^/]+)\/?$/)
  if (m) return <AgentPanel agentId={decodeURIComponent(m[1])} />
  return /^\/agent\/?$/.test(location.pathname) ? <NoAgent /> : <Dashboard />
}
