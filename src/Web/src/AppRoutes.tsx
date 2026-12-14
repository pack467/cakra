import { lazy, Suspense } from 'react'
import { useTranslation } from 'react-i18next'
import { Route, Routes } from 'react-router'
import { ClientLockPage } from '@/pages/ClientLockPage'
import { ClientOverlayPage } from '@/pages/ClientOverlayPage'

const DashboardRoutes = lazy(() =>
  import('@/DashboardRoutes').then((m) => ({ default: m.DashboardRoutes })),
)

function AppFallback() {
  const { t } = useTranslation()
  return (
    <div className="text-muted-foreground flex min-h-40 items-center justify-center text-sm">
      {t('loading')}
    </div>
  )
}

export function AppRoutes() {
  return (
    <Routes>
      {/* Offline-capable Client.Shell WebView2 routes: intentionally eager & outside AuthProvider (zero /api calls). */}
      <Route path="/client/lock" element={<ClientLockPage />} />
      <Route path="/client/overlay" element={<ClientOverlayPage />} />
      <Route
        path="*"
        element={
          <Suspense fallback={<AppFallback />}>
            <DashboardRoutes />
          </Suspense>
        }
      />
    </Routes>
  )
}
