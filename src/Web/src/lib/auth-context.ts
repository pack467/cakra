import { createContext, useContext } from 'react'
import type { AuthUser, PublicSystemInfo } from './api'

export interface AuthContextValue {
  publicInfo: PublicSystemInfo | undefined
  user: AuthUser | null
  isLoading: boolean
  setupRequired: boolean
  refreshSession: () => Promise<void>
  logout: () => Promise<void>
}

export const AuthContext = createContext<AuthContextValue | null>(null)

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext)
  if (!ctx) {
    throw new Error('useAuth must be used inside AuthProvider.')
  }
  return ctx
}
