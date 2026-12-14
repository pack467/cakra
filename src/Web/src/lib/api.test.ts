import { afterEach, describe, expect, it, vi } from 'vitest'
import { api, ApiError, clearCsrfToken, setUnauthorizedHandler } from './api'

describe('api client', () => {
  afterEach(() => {
    clearCsrfToken()
    setUnauthorizedHandler(null)
    vi.restoreAllMocks()
  })

  it('sends cookies and X-XSRF-TOKEN header on state-changing requests', async () => {
    const fetchMock = vi
      .spyOn(globalThis, 'fetch')
      .mockResolvedValueOnce(
        new Response(JSON.stringify({ token: 'csrf-abc-123' }), {
          status: 200,
          headers: { 'Content-Type': 'application/json' },
        }),
      )
      .mockResolvedValueOnce(
        new Response(
          JSON.stringify({
            id: '01900000-0000-7000-8000-000000000001',
            username: 'op1',
            role: 'Operator',
            isActive: true,
            twoFactorEnabled: false,
            requiresTwoFactorSetup: false,
            createdAt: '2026-12-14T14:00:00Z',
          }),
          {
            status: 201,
            headers: { 'Content-Type': 'application/json' },
          },
        ),
      )

    const created = await api.createUser({
      username: 'op1',
      password: 'Password!123',
      role: 'Operator',
    })

    expect(created.username).toBe('op1')
    expect(fetchMock).toHaveBeenCalledTimes(2)
    expect(fetchMock).toHaveBeenNthCalledWith(
      1,
      '/api/auth/antiforgery',
      expect.objectContaining({ credentials: 'include' }),
    )
    expect(fetchMock).toHaveBeenNthCalledWith(
      2,
      '/api/users',
      expect.objectContaining({
        method: 'POST',
        credentials: 'include',
        headers: expect.objectContaining({
          'X-XSRF-TOKEN': 'csrf-abc-123',
        }),
      }),
    )
  })

  it('invokes global 401 handler when protected API returns Unauthorized', async () => {
    const onUnauthorized = vi.fn()
    setUnauthorizedHandler(onUnauthorized)

    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
      new Response(
        JSON.stringify({ status: 401, code: 'unauthorized', title: 'Authentication required.' }),
        { status: 401, headers: { 'Content-Type': 'application/json' } },
      ),
    )

    await expect(api.listUsers()).rejects.toBeInstanceOf(ApiError)
    expect(onUnauthorized).toHaveBeenCalledTimes(1)
  })
})
