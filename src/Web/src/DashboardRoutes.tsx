import { lazy, Suspense } from 'react'
import { useTranslation } from 'react-i18next'
import { Navigate, Route, Routes } from 'react-router'
import { AuthProvider } from '@/components/AuthProvider'
import { DashboardLayout } from '@/components/DashboardLayout'
import {
  ProtectedRouteGuard,
  PublicAuthGuard,
  SetupRouteGuard,
  TwoFactorSetupGuard,
} from '@/components/RouteGuards'

const OperatorDashboardPage = lazy(() =>
  import('@/pages/OperatorDashboardPage').then((m) => ({ default: m.OperatorDashboardPage })),
)
const DevicesPage = lazy(() =>
  import('@/pages/DevicesPage').then((m) => ({ default: m.DevicesPage })),
)
const DeviceGroupsPage = lazy(() =>
  import('@/pages/DeviceGroupsPage').then((m) => ({ default: m.DeviceGroupsPage })),
)
const UsersPage = lazy(() =>
  import('@/pages/UsersPage').then((m) => ({ default: m.UsersPage })),
)
const LoginPage = lazy(() =>
  import('@/pages/LoginPage').then((m) => ({ default: m.LoginPage })),
)
const SetupPage = lazy(() =>
  import('@/pages/SetupPage').then((m) => ({ default: m.SetupPage })),
)
const SetupTwoFactorPage = lazy(() =>
  import('@/pages/SetupTwoFactorPage').then((m) => ({ default: m.SetupTwoFactorPage })),
)
const ForbiddenPage = lazy(() =>
  import('@/pages/ForbiddenPage').then((m) => ({ default: m.ForbiddenPage })),
)

function RouteLoadingFallback() {
  const { t } = useTranslation()
  return (
    <div className="text-muted-foreground flex min-h-40 items-center justify-center text-sm">
      {t('loading')}
    </div>
  )
}

export function DashboardRoutes() {
  return (
    <AuthProvider>
      <Suspense fallback={<RouteLoadingFallback />}>
        <Routes>
          <Route element={<SetupRouteGuard />}>
            <Route path="/setup" element={<SetupPage />} />
          </Route>

          <Route element={<PublicAuthGuard />}>
            <Route path="/login" element={<LoginPage />} />
          </Route>

          <Route element={<TwoFactorSetupGuard />}>
            <Route path="/setup-2fa" element={<SetupTwoFactorPage />} />
          </Route>

          <Route element={<ProtectedRouteGuard />}>
            <Route element={<DashboardLayout />}>
              <Route path="/" element={<OperatorDashboardPage />} />
              <Route element={<ProtectedRouteGuard allowedRoles={['Admin', 'Owner']} />}>
                <Route path="/devices" element={<DevicesPage />} />
                <Route path="/device-groups" element={<DeviceGroupsPage />} />
                <Route path="/users" element={<UsersPage />} />
              </Route>
            </Route>
          </Route>

          <Route path="/forbidden" element={<ForbiddenPage />} />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Routes>
      </Suspense>
    </AuthProvider>
  )
}
