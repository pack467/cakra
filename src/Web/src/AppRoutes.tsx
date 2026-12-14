import { Navigate, Route, Routes } from 'react-router'
import { AuthProvider } from '@/components/AuthProvider'
import { DashboardLayout } from '@/components/DashboardLayout'
import {
  ProtectedRouteGuard,
  PublicAuthGuard,
  SetupRouteGuard,
  TwoFactorSetupGuard,
} from '@/components/RouteGuards'
import { ClientLockPage } from '@/pages/ClientLockPage'
import { ClientOverlayPage } from '@/pages/ClientOverlayPage'
import { DeviceGroupsPage } from '@/pages/DeviceGroupsPage'
import { DevicesPage } from '@/pages/DevicesPage'
import { ForbiddenPage } from '@/pages/ForbiddenPage'
import { HomePage } from '@/pages/HomePage'
import { LoginPage } from '@/pages/LoginPage'
import { SetupPage } from '@/pages/SetupPage'
import { SetupTwoFactorPage } from '@/pages/SetupTwoFactorPage'
import { UsersPage } from '@/pages/UsersPage'

function DashboardRoutes() {
  return (
    <AuthProvider>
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
            <Route path="/" element={<HomePage />} />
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
    </AuthProvider>
  )
}

export function AppRoutes() {
  return (
    <Routes>
      {/* Offline-capable Client.Shell WebView2 routes: intentionally outside AuthProvider (zero /api calls). */}
      <Route path="/client/lock" element={<ClientLockPage />} />
      <Route path="/client/overlay" element={<ClientOverlayPage />} />
      <Route path="*" element={<DashboardRoutes />} />
    </Routes>
  )
}
