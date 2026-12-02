import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import '@/core/i18n'
import { App } from '@/app/App'
import '@/styles/global.css'
import { reloadOnStaleBuild } from '@/core/staleBuild'

reloadOnStaleBuild()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
