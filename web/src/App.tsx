import { AgentPanel } from './AgentPanel.tsx'
import { Dashboard } from './Dashboard.tsx'
import './App.css'

// Two routes only, so no router dependency: `/` and `/agent/:id`.
export default function App() {
  const m = location.pathname.match(/^\/agent\/([^/]+)\/?$/)
  return m ? <AgentPanel agentId={decodeURIComponent(m[1])} /> : <Dashboard />
}
