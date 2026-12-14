import { useCallback, useEffect, useRef, useState } from 'react'

export type ClientSessionStateName =
  | 'Booting'
  | 'Locked'
  | 'Authenticating'
  | 'Active'
  | 'Paused'
  | 'Expiring'
  | 'Closing'
  | 'Offline'
  | 'Maintenance'

export interface ShellTheme {
  cafeName: string
  logoUrl: string | null
  accentColor: string
}

export interface HostSnapshotPayload {
  state: ClientSessionStateName
  pipeConnected: boolean
  remainingSeconds: number | null
  balanceRupiah: number | null
  memberName: string | null
  theme: ShellTheme
  devMode: boolean
}

export interface TimerUpdatedPayload {
  remainingSeconds: number | null
  balanceRupiah: number | null
  memberName: string | null
}

export interface OperatorMessagePayload {
  text: string
  serverTimeUtc: string | null
}

export interface LoginFeedbackPayload {
  loading: boolean
  errorCode: string | null
  message: string | null
}

export interface AlertWarningPayload {
  threshold: 'ten_minutes' | 'one_minute'
  remainingSeconds: number
}

export type HostToWebMessage =
  | { type: 'HostSnapshot'; payload: HostSnapshotPayload }
  | { type: 'TimerUpdated'; payload: TimerUpdatedPayload }
  | { type: 'OperatorMessage'; payload: OperatorMessagePayload }
  | { type: 'LoginFeedback'; payload: LoginFeedbackPayload }
  | { type: 'AlertWarning'; payload: AlertWarningPayload }

export type WebToHostMessage =
  | { type: 'WebReady'; payload: Record<string, never> }
  | { type: 'SubmitLogin'; payload: { username: string; pin: string } }
  | { type: 'RequestLogout'; payload: Record<string, never> }
  | { type: 'CallOperator'; payload: { message?: string | null } }
  | { type: 'SetOverlayCollapsed'; payload: { collapsed: boolean } }
  | { type: 'ChangeLanguage'; payload: { language: string } }

interface ChromeWebView {
  postMessage: (message: unknown) => void
  addEventListener: (type: 'message', listener: (event: MessageEvent) => void) => void
  removeEventListener: (type: 'message', listener: (event: MessageEvent) => void) => void
}

declare global {
  interface Window {
    chrome?: {
      webview?: ChromeWebView
    }
  }
}

const THEME_STORAGE_KEY = 'cakra.shell.theme.v1'

export const DEFAULT_SHELL_THEME: ShellTheme = {
  cafeName: 'Cakra Net',
  logoUrl: null,
  accentColor: '#2563eb',
}

export function loadCachedShellTheme(): ShellTheme {
  try {
    const raw = window.localStorage.getItem(THEME_STORAGE_KEY)
    if (!raw) return DEFAULT_SHELL_THEME
    const parsed = JSON.parse(raw) as Partial<ShellTheme>
    if (!parsed.cafeName) return DEFAULT_SHELL_THEME
    return {
      cafeName: parsed.cafeName,
      logoUrl: parsed.logoUrl ?? null,
      accentColor: parsed.accentColor ?? DEFAULT_SHELL_THEME.accentColor,
    }
  } catch {
    return DEFAULT_SHELL_THEME
  }
}

export function saveCachedShellTheme(theme: ShellTheme): void {
  try {
    window.localStorage.setItem(THEME_STORAGE_KEY, JSON.stringify(theme))
  } catch {
    // Ignore storage quota errors in restricted WebView contexts.
  }
}

export function formatDurationHms(totalSeconds: number): string {
  const safe = Math.max(0, Math.floor(totalSeconds))
  const hours = Math.floor(safe / 3600)
  const minutes = Math.floor((safe % 3600) / 60)
  const seconds = safe % 60
  return [hours, minutes, seconds].map((n) => String(n).padStart(2, '0')).join(':')
}

export function formatRupiah(rupiah: number): string {
  const whole = Math.trunc(rupiah)
  const sign = whole < 0 ? '-' : ''
  const abs = Math.abs(whole).toLocaleString('id-ID')
  return `${sign}Rp ${abs}`
}

export function postToShellHost(message: WebToHostMessage): boolean {
  const webview = window.chrome?.webview
  if (!webview) {
    return false
  }

  webview.postMessage(message)
  return true
}

export interface ShellBridgeState {
  sessionState: ClientSessionStateName
  pipeConnected: boolean
  isHostedInWebView: boolean
  displaySeconds: number
  isPostpaid: boolean
  balanceRupiah: number | null
  memberName: string | null
  theme: ShellTheme
  devMode: boolean
  operatorMessage: OperatorMessagePayload | null
  loginFeedback: LoginFeedbackPayload
  activeWarning: AlertWarningPayload | null
  dismissOperatorMessage: () => void
  dismissWarning: () => void
  submitLogin: (username: string, pin: string) => void
  requestLogout: () => void
  callOperator: (message?: string) => void
  setOverlayCollapsed: (collapsed: boolean) => void
  changeLanguage: (language: string) => void
}

export function useShellHostBridge(defaultState: ClientSessionStateName = 'Locked'): ShellBridgeState {
  const isHostedInWebView = Boolean(window.chrome?.webview)

  const [sessionState, setSessionState] = useState<ClientSessionStateName>(defaultState)
  const [pipeConnected, setPipeConnected] = useState<boolean>(!isHostedInWebView)
  const [balanceRupiah, setBalanceRupiah] = useState<number | null>(null)
  const [memberName, setMemberName] = useState<string | null>(null)
  const [theme, setTheme] = useState<ShellTheme>(() => loadCachedShellTheme())
  const [devMode, setDevMode] = useState<boolean>(false)
  const [operatorMessage, setOperatorMessage] = useState<OperatorMessagePayload | null>(null)
  const [loginFeedback, setLoginFeedback] = useState<LoginFeedbackPayload>({
    loading: false,
    errorCode: null,
    message: null,
  })
  const [activeWarning, setActiveWarning] = useState<AlertWarningPayload | null>(null)
  const [isPostpaid, setIsPostpaid] = useState<boolean>(false)
  const [displaySeconds, setDisplaySeconds] = useState<number>(0)

  // Monotonic interpolation anchor (performance.now) immune to Windows wall-clock jumps.
  const anchorRef = useRef<{ remaining: number | null; anchoredAtMs: number | null; active: boolean }>({
    remaining: null,
    anchoredAtMs: null,
    active: defaultState === 'Active' || defaultState === 'Expiring',
  })

  const applyTimerPayload = useCallback((remaining: number | null, balance: number | null, member: string | null, isActiveSession: boolean) => {
    setBalanceRupiah(balance)
    setMemberName(member)
    setIsPostpaid(remaining === null)

    anchorRef.current = {
      remaining,
      anchoredAtMs: performance.now(),
      active: isActiveSession,
    }

    if (remaining !== null) {
      setDisplaySeconds(Math.max(0, Math.floor(remaining)))
    }
  }, [])

  useEffect(() => {
    const webview = window.chrome?.webview
    if (!webview) {
      return
    }

    const handleMessage = (event: MessageEvent) => {
      let msg: HostToWebMessage
      try {
        msg = (typeof event.data === 'string' ? JSON.parse(event.data) : event.data) as HostToWebMessage
      } catch {
        return
      }

      if (!msg || typeof msg.type !== 'string') {
        return
      }

      switch (msg.type) {
        case 'HostSnapshot': {
          const snap = msg.payload
          setSessionState(snap.state)
          setPipeConnected(snap.pipeConnected)
          setDevMode(snap.devMode)
          if (snap.theme?.cafeName) {
            setTheme(snap.theme)
            saveCachedShellTheme(snap.theme)
          }
          const isActive = snap.state === 'Active' || snap.state === 'Expiring' || snap.state === 'Paused'
          applyTimerPayload(snap.remainingSeconds, snap.balanceRupiah, snap.memberName, isActive)
          if (snap.state === 'Active' || snap.state === 'Locked') {
            setLoginFeedback({ loading: false, errorCode: null, message: null })
          }
          break
        }
        case 'TimerUpdated': {
          applyTimerPayload(
            msg.payload.remainingSeconds,
            msg.payload.balanceRupiah,
            msg.payload.memberName,
            true,
          )
          break
        }
        case 'OperatorMessage':
          setOperatorMessage(msg.payload)
          break
        case 'LoginFeedback':
          setLoginFeedback(msg.payload)
          break
        case 'AlertWarning':
          setActiveWarning(msg.payload)
          break
      }
    }

    webview.addEventListener('message', handleMessage)
    webview.postMessage({ type: 'WebReady', payload: {} } satisfies WebToHostMessage)

    return () => {
      webview.removeEventListener('message', handleMessage)
    }
  }, [applyTimerPayload])

  // Smooth 1-second local visual interpolation between authoritative TimerUpdate events.
  useEffect(() => {
    const id = window.setInterval(() => {
      const anchor = anchorRef.current
      if (!anchor.active) {
        return
      }

      if (anchor.anchoredAtMs === null) {
        anchor.anchoredAtMs = performance.now()
      }

      const elapsedSec = Math.max(0, Math.floor((performance.now() - anchor.anchoredAtMs) / 1000))
      if (anchor.remaining !== null) {
        setDisplaySeconds(Math.max(0, anchor.remaining - elapsedSec))
      } else {
        setDisplaySeconds(elapsedSec)
      }
    }, 1000)

    return () => window.clearInterval(id)
  }, [])

  const submitLogin = useCallback((username: string, pin: string) => {
    setLoginFeedback({ loading: true, errorCode: null, message: null })
    postToShellHost({ type: 'SubmitLogin', payload: { username, pin } })
  }, [])

  const requestLogout = useCallback(() => {
    postToShellHost({ type: 'RequestLogout', payload: {} })
  }, [])

  const callOperator = useCallback((message?: string) => {
    postToShellHost({ type: 'CallOperator', payload: { message: message ?? null } })
  }, [])

  const setOverlayCollapsed = useCallback((collapsed: boolean) => {
    postToShellHost({ type: 'SetOverlayCollapsed', payload: { collapsed } })
  }, [])

  const changeLanguage = useCallback((language: string) => {
    postToShellHost({ type: 'ChangeLanguage', payload: { language } })
  }, [])

  return {
    sessionState,
    pipeConnected,
    isHostedInWebView,
    displaySeconds,
    isPostpaid,
    balanceRupiah,
    memberName,
    theme,
    devMode,
    operatorMessage,
    loginFeedback,
    activeWarning,
    dismissOperatorMessage: () => setOperatorMessage(null),
    dismissWarning: () => setActiveWarning(null),
    submitLogin,
    requestLogout,
    callOperator,
    setOverlayCollapsed,
    changeLanguage,
  }
}
