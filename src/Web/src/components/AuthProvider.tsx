import { useCallback, useEffect, useMemo, type ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router'
import { api, clearCsrfToken, setUnauthorizedHandler } from '@/lib/api'
import { AuthContext, type AuthContextValue } from '@/lib/auth-context'

export function AuthProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient()
  const navigate = useNavigate()

  const publicInfoQuery = useQuery({
    queryKey: ['public-info'],
    queryFn: () => api.getPublicInfo(),
    staleTime: 30_000,
  })

  const setupRequired = publicInfoQuery.data?.setupRequired ?? false

  const meQuery = useQuery({
    queryKey: ['auth-me'],
    queryFn: () => api.getMe(),
    enabled: publicInfoQuery.isSuccess && !setupRequired,
    staleTime: 15_000,
    retry: false,
  })

  useEffect(() => {
    setUnauthorizedHandler(() => {
      queryClient.setQueryData(['auth-me'], null)
      void navigate('/login', { replace: true })
    })
    return () => setUnauthorizedHandler(null)
  }, [navigate, queryClient])

  const refreshSession = useCallback(async () => {
    await queryClient.invalidateQueries({ queryKey: ['public-info'] })
    await queryClient.refetchQueries({ queryKey: ['public-info'] })
    await queryClient.invalidateQueries({ queryKey: ['auth-me'] })
    await queryClient.refetchQueries({ queryKey: ['auth-me'] })
  }, [queryClient])

  const logout = useCallback(async () => {
    try {
      await api.logout()
    } finally {
      clearCsrfToken()
      queryClient.setQueryData(['auth-me'], null)
      queryClient.removeQueries({ queryKey: ['users'] })
      void navigate('/login', { replace: true })
    }
  }, [navigate, queryClient])

  const isLoading =
    publicInfoQuery.isLoading || (publicInfoQuery.isSuccess && !setupRequired && meQuery.isLoading)

  const value = useMemo<AuthContextValue>(
    () => ({
      publicInfo: publicInfoQuery.data,
      user: setupRequired ? null : (meQuery.data ?? null),
      isLoading,
      setupRequired,
      refreshSession,
      logout,
    }),
    [publicInfoQuery.data, setupRequired, meQuery.data, isLoading, refreshSession, logout],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
