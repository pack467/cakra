export type UserRole = 'Operator' | 'Admin' | 'Owner'
export type PcClass = 'Regular' | 'VIP' | 'Console'
export type DeviceStatus = 'Offline' | 'Locked' | 'InUse' | 'Expiring' | 'Maintenance' | 'Tamper'
export type SessionType = 'PrepaidGuest' | 'PostpaidGuest' | 'Member'
export type SessionStatus = 'Active' | 'Paused' | 'Recovering' | 'Closed'
export type SessionEndReason = 'Logout' | 'Expired' | 'OperatorClosed' | 'PowerLoss'
export type PostpaidBillingStatus = 'NotApplicable' | 'PendingPayment' | 'Paid' | 'Waived'
export type SessionSegmentKind = 'Active' | 'Paused' | 'RecoveryGap'

export interface SessionSegmentItem {
  id: string
  sequence: number
  deviceId: string
  pcClass: PcClass
  pricingProfileId: string | null
  startedAtUtc: string
  endedAtUtc: string | null
  isBillable: boolean
  kind: SessionSegmentKind
  charged: number
  notes: string | null
}

export interface SessionItem {
  id: string
  deviceId: string
  deviceName: string
  memberId: string | null
  memberName: string | null
  type: SessionType
  status: SessionStatus
  startedAtUtc: string
  endedAtUtc: string | null
  lastSeenAtUtc: string
  prepaidCredit: number
  charged: number
  estimatedTotal: number
  remainingSeconds: number | null
  walletBalance: number | null
  endReason: SessionEndReason | null
  postpaidStatus: PostpaidBillingStatus
  pricingAnomalyFlagged: boolean
  version: number
  segments: SessionSegmentItem[]
}

export interface StartSessionPayload {
  deviceId: string
  type: SessionType
  memberId?: string | null
  prepaidAmount?: number | null
  durationMinutes?: number | null
}

export interface ExtendSessionPayload {
  additionalAmount?: number | null
  additionalMinutes?: number | null
}

export interface MemberItem {
  id: string
  username: string
  name: string
  phone: string | null
  levelId: string | null
  levelName: string | null
  discountPercent: number
  isActive: boolean
  balance: number
  createdAtUtc: string
}

export type DeviceCommandKind = 'lock' | 'unlock' | 'message' | 'restart' | 'shutdown'

export interface DeviceCommandDeliveryResult {
  commandId: string
  deviceId: string
  type: string
  status: 'Pending' | 'Acked' | 'Failed' | 'Expired'
  attempts: number
  issuedAtUtc: string
  ackedAtUtc: string | null
  error: string | null
  wasIdempotentReplay: boolean
}

export interface LookupOption {
  id: string
  name: string
}

export interface DeviceGroupItem {
  id: string
  name: string
  pcClass: PcClass
  pricingProfileId: string | null
  pricingProfileName: string | null
  policyId: string | null
  policyName: string | null
  deviceCount: number
}

export interface DeviceGroupPayload {
  name: string
  pcClass: PcClass
  pricingProfileId: string | null
  policyId: string | null
}

export interface DeviceItem {
  id: string
  name: string
  hostname: string | null
  mac: string
  ip: string | null
  groupId: string | null
  groupName: string | null
  pcClass: PcClass | null
  status: DeviceStatus
  clientVersion: string | null
  lastSeenAt: string | null
  createdAt: string
  revokedAt: string | null
  isPaired: boolean
  isRevoked: boolean
}

export interface PairingTokenItem {
  id: string
  label: string | null
  maxUses: number
  usedCount: number
  defaultGroupId: string | null
  defaultGroupName: string | null
  createdBy: string | null
  createdAt: string
  expiresAt: string
  usedAt: string | null
  revokedAt: string | null
  status: 'Active' | 'Exhausted' | 'Expired' | 'Revoked'
}

export interface CreatePairingTokenPayload {
  maxUses: number
  expiresInHours: number
  label: string | null
  defaultGroupId: string | null
}

export interface CreatedPairingToken {
  token: PairingTokenItem
  plaintextToken: string
}

export interface PublicSystemInfo {
  cafeName: string
  version: string
  setupRequired: boolean
}

export interface AuthUser {
  id: string
  username: string
  role: UserRole
  isActive: boolean
  twoFactorEnabled: boolean
  requiresTwoFactorSetup: boolean
  createdAt: string
}

export interface LoginPayload {
  username: string
  password: string
  totpCode?: string | null
}

export interface LoginResponse {
  authenticated: boolean
  requiresTwoFactor: boolean
  requiresTwoFactorSetup: boolean
  user: AuthUser | null
}

export interface TwoFactorSetupResponse {
  manualSecret: string
  otpAuthUri: string
  issuer: string
  accountName: string
}

export interface CreateUserPayload {
  username: string
  password: string
  role: UserRole
}

interface ProblemDetailsPayload {
  status?: number
  title?: string
  detail?: string
  code?: string
  retryAfterSeconds?: number
  setupRequired?: boolean
  twoFactorSetupRequired?: boolean
  errors?: Record<string, string[]>
}

export class ApiError extends Error {
  status: number
  code?: string
  title?: string
  detail?: string
  retryAfterSeconds?: number
  setupRequired?: boolean
  twoFactorSetupRequired?: boolean
  errors?: Record<string, string[]>

  constructor(
    status: number,
    code?: string,
    title?: string,
    detail?: string,
    retryAfterSeconds?: number,
    setupRequired?: boolean,
    twoFactorSetupRequired?: boolean,
    errors?: Record<string, string[]>,
  ) {
    super(detail || title || `HTTP ${status}`)
    this.name = 'ApiError'
    this.status = status
    this.code = code
    this.title = title
    this.detail = detail
    this.retryAfterSeconds = retryAfterSeconds
    this.setupRequired = setupRequired
    this.twoFactorSetupRequired = twoFactorSetupRequired
    this.errors = errors
  }
}

let cachedCsrfToken: string | null = null
let unauthorizedHandler: (() => void) | null = null

export function setUnauthorizedHandler(handler: (() => void) | null): void {
  unauthorizedHandler = handler
}

export function clearCsrfToken(): void {
  cachedCsrfToken = null
}

async function ensureCsrfToken(): Promise<string> {
  if (cachedCsrfToken) {
    return cachedCsrfToken
  }

  const res = await fetch('/api/auth/antiforgery', {
    method: 'GET',
    credentials: 'include',
    headers: { Accept: 'application/json' },
  })

  if (!res.ok) {
    throw new ApiError(res.status, 'csrf_fetch_failed', 'Failed to obtain antiforgery token.')
  }

  const body = (await res.json()) as { token?: string }
  if (!body.token) {
    throw new ApiError(500, 'csrf_missing', 'Antiforgery token missing from response.')
  }

  cachedCsrfToken = body.token
  return cachedCsrfToken
}

async function parseErrorResponse(res: Response): Promise<ApiError> {
  try {
    const data = (await res.json()) as ProblemDetailsPayload
    return new ApiError(
      res.status,
      data.code,
      data.title,
      data.detail,
      data.retryAfterSeconds,
      data.setupRequired,
      data.twoFactorSetupRequired,
      data.errors,
    )
  } catch {
    return new ApiError(res.status)
  }
}

interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE'
  body?: unknown
  skipUnauthorizedRedirect?: boolean
}

async function apiRequest<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const method = options.method ?? 'GET'
  const isMutation = method !== 'GET'
  const headers: Record<string, string> = {
    Accept: 'application/json',
  }

  if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json'
  }

  if (isMutation) {
    headers['X-XSRF-TOKEN'] = await ensureCsrfToken()
  }

  const response = await fetch(path, {
    method,
    credentials: 'include',
    headers,
    body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
  })

  if (!response.ok) {
    const error = await parseErrorResponse(response)
    if (error.code === 'invalid_antiforgery_token') {
      clearCsrfToken()
    }

    if (response.status === 401 && !options.skipUnauthorizedRedirect && unauthorizedHandler) {
      clearCsrfToken()
      unauthorizedHandler()
    }

    throw error
  }

  if (response.status === 204) {
    return undefined as T
  }

  return (await response.json()) as T
}

export const api = {
  getPublicInfo(): Promise<PublicSystemInfo> {
    return apiRequest<PublicSystemInfo>('/api/system/public-info', {
      skipUnauthorizedRedirect: true,
    })
  },

  async getMe(): Promise<AuthUser | null> {
    try {
      return await apiRequest<AuthUser>('/api/auth/me', {
        skipUnauthorizedRedirect: true,
      })
    } catch (error) {
      if (error instanceof ApiError && (error.status === 401 || error.status === 409)) {
        return null
      }
      throw error
    }
  },

  async setupOwner(payload: { username: string; password: string }): Promise<AuthUser> {
    const user = await apiRequest<AuthUser>('/api/setup/owner', {
      method: 'POST',
      body: payload,
      skipUnauthorizedRedirect: true,
    })
    clearCsrfToken()
    return user
  },

  async login(payload: LoginPayload): Promise<LoginResponse> {
    const result = await apiRequest<LoginResponse>('/api/auth/login', {
      method: 'POST',
      body: payload,
      skipUnauthorizedRedirect: true,
    })
    if (result.authenticated) {
      clearCsrfToken()
    }
    return result
  },

  async logout(): Promise<void> {
    await apiRequest<void>('/api/auth/logout', {
      method: 'POST',
      body: {},
      skipUnauthorizedRedirect: true,
    })
    clearCsrfToken()
  },

  setupTwoFactor(): Promise<TwoFactorSetupResponse> {
    return apiRequest<TwoFactorSetupResponse>('/api/auth/2fa/setup', {
      method: 'POST',
      body: {},
    })
  },

  async verifyTwoFactor(code: string): Promise<AuthUser> {
    const user = await apiRequest<AuthUser>('/api/auth/2fa/verify', {
      method: 'POST',
      body: { code },
    })
    clearCsrfToken()
    return user
  },

  listUsers(): Promise<AuthUser[]> {
    return apiRequest<AuthUser[]>('/api/users')
  },

  createUser(payload: CreateUserPayload): Promise<AuthUser> {
    return apiRequest<AuthUser>('/api/users', {
      method: 'POST',
      body: payload,
    })
  },

  deactivateUser(userId: string): Promise<void> {
    return apiRequest<void>(`/api/users/${userId}`, {
      method: 'DELETE',
    })
  },

  listPricingProfiles(): Promise<LookupOption[]> {
    return apiRequest<LookupOption[]>('/api/pricing/profiles')
  },

  listPolicies(): Promise<LookupOption[]> {
    return apiRequest<LookupOption[]>('/api/policies')
  },

  listDeviceGroups(): Promise<DeviceGroupItem[]> {
    return apiRequest<DeviceGroupItem[]>('/api/device-groups')
  },

  createDeviceGroup(payload: DeviceGroupPayload): Promise<DeviceGroupItem> {
    return apiRequest<DeviceGroupItem>('/api/device-groups', {
      method: 'POST',
      body: payload,
    })
  },

  updateDeviceGroup(id: string, payload: DeviceGroupPayload): Promise<DeviceGroupItem> {
    return apiRequest<DeviceGroupItem>(`/api/device-groups/${id}`, {
      method: 'PUT',
      body: payload,
    })
  },

  deleteDeviceGroup(id: string): Promise<void> {
    return apiRequest<void>(`/api/device-groups/${id}`, {
      method: 'DELETE',
    })
  },

  listDevices(): Promise<DeviceItem[]> {
    return apiRequest<DeviceItem[]>('/api/devices')
  },

  updateDevice(id: string, payload: { name: string; groupId: string | null }): Promise<DeviceItem> {
    return apiRequest<DeviceItem>(`/api/devices/${id}`, {
      method: 'PUT',
      body: payload,
    })
  },

  revokeDevice(id: string): Promise<DeviceItem> {
    return apiRequest<DeviceItem>(`/api/devices/${id}/revoke`, {
      method: 'POST',
      body: {},
    })
  },

  listPairingTokens(): Promise<PairingTokenItem[]> {
    return apiRequest<PairingTokenItem[]>('/api/pairing-tokens')
  },

  createPairingToken(payload: CreatePairingTokenPayload): Promise<CreatedPairingToken> {
    return apiRequest<CreatedPairingToken>('/api/pairing-tokens', {
      method: 'POST',
      body: payload,
    })
  },

  revokePairingToken(id: string): Promise<PairingTokenItem> {
    return apiRequest<PairingTokenItem>(`/api/pairing-tokens/${id}/revoke`, {
      method: 'POST',
      body: {},
    })
  },

  listSessions(params?: {
    activeOnly?: boolean
    deviceId?: string
    memberId?: string
  }): Promise<SessionItem[]> {
    const query = new URLSearchParams()
    if (params?.activeOnly) query.set('activeOnly', 'true')
    if (params?.deviceId) query.set('deviceId', params.deviceId)
    if (params?.memberId) query.set('memberId', params.memberId)
    const qs = query.toString()
    return apiRequest<SessionItem[]>(`/api/sessions${qs ? `?${qs}` : ''}`)
  },

  getSession(sessionId: string): Promise<SessionItem> {
    return apiRequest<SessionItem>(`/api/sessions/${sessionId}`)
  },

  startSession(payload: StartSessionPayload): Promise<SessionItem> {
    return apiRequest<SessionItem>('/api/sessions/start', {
      method: 'POST',
      body: payload,
    })
  },

  extendSession(sessionId: string, payload: ExtendSessionPayload): Promise<SessionItem> {
    return apiRequest<SessionItem>(`/api/sessions/${sessionId}/extend`, {
      method: 'POST',
      body: payload,
    })
  },

  moveSession(sessionId: string, targetDeviceId: string): Promise<SessionItem> {
    return apiRequest<SessionItem>(`/api/sessions/${sessionId}/move`, {
      method: 'POST',
      body: { targetDeviceId },
    })
  },

  pauseSession(sessionId: string): Promise<SessionItem> {
    return apiRequest<SessionItem>(`/api/sessions/${sessionId}/pause`, {
      method: 'POST',
      body: {},
    })
  },

  resumeSession(sessionId: string): Promise<SessionItem> {
    return apiRequest<SessionItem>(`/api/sessions/${sessionId}/resume`, {
      method: 'POST',
      body: {},
    })
  },

  endSession(
    sessionId: string,
    reason: SessionEndReason = 'OperatorClosed',
  ): Promise<SessionItem> {
    return apiRequest<SessionItem>(`/api/sessions/${sessionId}/end`, {
      method: 'POST',
      body: { reason },
    })
  },

  listMembers(): Promise<MemberItem[]> {
    return apiRequest<MemberItem[]>('/api/members')
  },

  sendDeviceCommand(
    deviceId: string,
    kind: DeviceCommandKind,
    payload: { commandId?: string; text?: string; delaySeconds?: number } = {},
  ): Promise<DeviceCommandDeliveryResult> {
    const commandId =
      payload.commandId ??
      (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
        ? crypto.randomUUID()
        : `${Date.now()}-${Math.random().toString(16).slice(2)}`)
    const body: Record<string, unknown> = { commandId }
    if (kind === 'message') {
      body.text = payload.text ?? ''
    }
    if (kind === 'restart' || kind === 'shutdown') {
      body.delaySeconds = payload.delaySeconds ?? 10
    }
    return apiRequest<DeviceCommandDeliveryResult>(`/api/devices/${deviceId}/commands/${kind}`, {
      method: 'POST',
      body,
    })
  },
}
