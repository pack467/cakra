import { useTranslation } from 'react-i18next'
import { Navigate, Outlet } from 'react-router'
import type { UserRole } from '@/lib/api'
import { useAuth } from '@/lib/auth-context'

function FullPageLoader() {
  const { t } = useTranslation()
  return (
    <div className="bg-background text-muted-foreground grid min-h-dvh place-items-center text-sm">
      {t('loading')}
    </div>
  )
}

export function SetupRouteGuard() {
  const { isLoading, setupRequired, user } = useAuth()

  if (isLoading) {
    return <FullPageLoader />
  }

  if (!setupRequired) {
    if (user?.requiresTwoFactorSetup) {
      return <Navigate to="/setup-2fa" replace />
    }
    return <Navigate to={user ? '/' : '/login'} replace />
  }

  return <Outlet />
}

export function PublicAuthGuard() {
  const { isLoading, setupRequired, user } = useAuth()

  if (isLoading) {
    return <FullPageLoader />
  }

  if (setupRequired) {
    return <Navigate to="/setup" replace />
  }

  if (user) {
    return <Navigate to={user.requiresTwoFactorSetup ? '/setup-2fa' : '/'} replace />
  }

  return <Outlet />
}

export function TwoFactorSetupGuard() {
  const { isLoading, setupRequired, user } = useAuth()

  if (isLoading) {
    return <FullPageLoader />
  }

  if (setupRequired) {
    return <Navigate to="/setup" replace />
  }

  if (!user) {
    return <Navigate to="/login" replace />
  }

  return <Outlet />
}

export function ProtectedRouteGuard({ allowedRoles }: { allowedRoles?: UserRole[] }) {
  const { isLoading, setupRequired, user } = useAuth()

  if (isLoading) {
    return <FullPageLoader />
  }

  if (setupRequired) {
    return <Navigate to="/setup" replace />
  }

  if (!user) {
    return <Navigate to="/login" replace />
  }

  if (user.requiresTwoFactorSetup) {
    return <Navigate to="/setup-2fa" replace />
  }

  if (allowedRoles && !allowedRoles.includes(user.role)) {
    return <Navigate to="/forbidden" replace />
  }

  return <Outlet />
}
