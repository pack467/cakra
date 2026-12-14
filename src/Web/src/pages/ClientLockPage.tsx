import { useEffect, useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { BellRing, Delete, Lock, Monitor, ShieldAlert, User, Wifi, WifiOff } from 'lucide-react'
import { Alert } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { useShellHostBridge } from '@/lib/shell-bridge'

const KEYPAD_DIGITS = ['1', '2', '3', '4', '5', '6', '7', '8', '9']

export function ClientLockPage() {
  const { t, i18n } = useTranslation()
  const bridge = useShellHostBridge('Locked')

  const [tab, setTab] = useState<'member' | 'guest'>('member')
  const [username, setUsername] = useState('')
  const [pin, setPin] = useState('')
  const [localError, setLocalError] = useState<string | null>(null)
  const [operatorCalled, setOperatorCalled] = useState(false)
  const [clockText, setClockText] = useState(() => formatWallClock())

  useEffect(() => {
    const id = window.setInterval(() => setClockText(formatWallClock()), 1000)
    return () => window.clearInterval(id)
  }, [])

  const currentLang = i18n.language.startsWith('en') ? 'en' : 'id'

  const handleLanguageChange = (nextLang: 'id' | 'en') => {
    void i18n.changeLanguage(nextLang)
    bridge.changeLanguage(nextLang)
  }

  const handleSubmit = (event: FormEvent) => {
    event.preventDefault()
    if (!username.trim() || !pin.trim()) {
      setLocalError(t('client.loginValidationRequired'))
      return
    }

    setLocalError(null)
    bridge.submitLogin(username.trim(), pin)
  }

  const handleCallOperator = () => {
    bridge.callOperator()
    setOperatorCalled(true)
    window.setTimeout(() => setOperatorCalled(false), 10_000)
  }

  const connectionBadge = !bridge.pipeConnected
    ? { label: t('client.statusConnecting'), variant: 'destructive' as const, offline: true }
    : bridge.sessionState === 'Offline'
      ? { label: t('client.statusOffline'), variant: 'secondary' as const, offline: true }
      : bridge.sessionState === 'Maintenance'
        ? { label: t('client.statusMaintenance'), variant: 'secondary' as const, offline: false }
        : { label: t('client.statusConnected'), variant: 'default' as const, offline: false }

  return (
    <div
      className="flex min-h-screen flex-col justify-between bg-slate-950 p-6 text-slate-50 select-none"
      style={{
        backgroundImage: `radial-gradient(circle at top right, ${bridge.theme.accentColor}33, transparent 55%)`,
      }}
    >
      {/* Top Bar */}
      <header className="flex flex-wrap items-center justify-between gap-4">
        <div className="flex items-center gap-3">
          {bridge.theme.logoUrl ? (
            <img
              src={bridge.theme.logoUrl}
              alt={bridge.theme.cafeName}
              className="h-11 w-11 rounded-xl object-cover"
            />
          ) : (
            <div
              className="flex h-11 w-11 items-center justify-center rounded-xl text-white shadow-lg"
              style={{ backgroundColor: bridge.theme.accentColor }}
            >
              <Monitor className="h-6 w-6" />
            </div>
          )}
          <div>
            <h1 className="text-xl font-bold tracking-tight">{bridge.theme.cafeName}</h1>
            <div className="flex items-center gap-2">
              <Badge variant={connectionBadge.variant} className="gap-1">
                {connectionBadge.offline ? <WifiOff className="h-3 w-3" /> : <Wifi className="h-3 w-3" />}
                {connectionBadge.label}
              </Badge>
              {bridge.devMode && (
                <Badge variant="outline" className="border-amber-400/60 text-amber-300">
                  {t('client.devBadge')}
                </Badge>
              )}
            </div>
          </div>
        </div>

        <div className="flex items-center gap-4">
          <div className="font-mono text-2xl font-semibold tracking-wider text-slate-100" data-testid="lock-clock">
            {clockText}
          </div>
          <div className="flex rounded-lg border border-slate-700 bg-slate-900 p-1">
            <button
              type="button"
              onClick={() => handleLanguageChange('id')}
              className={`rounded-md px-2.5 py-1 text-xs font-medium ${
                currentLang === 'id' ? 'bg-slate-700 text-white' : 'text-slate-400 hover:text-white'
              }`}
            >
              ID
            </button>
            <button
              type="button"
              onClick={() => handleLanguageChange('en')}
              className={`rounded-md px-2.5 py-1 text-xs font-medium ${
                currentLang === 'en' ? 'bg-slate-700 text-white' : 'text-slate-400 hover:text-white'
              }`}
            >
              EN
            </button>
          </div>
        </div>
      </header>

      {/* Center Panel */}
      <main className="mx-auto my-6 flex w-full max-w-2xl flex-col gap-4">
        {bridge.operatorMessage && (
          <Alert className="border-sky-500/60 bg-sky-950/80 text-sky-50">
            <div className="flex items-start justify-between gap-4">
              <div className="flex items-start gap-2.5">
                <ShieldAlert className="mt-0.5 h-4 w-4 shrink-0 text-sky-300" />
                <div>
                  <div className="font-semibold">{t('client.operatorMessageTitle')}</div>
                  <p className="mt-0.5 text-sky-100">{bridge.operatorMessage.text}</p>
                </div>
              </div>
              <Button size="sm" variant="secondary" onClick={bridge.dismissOperatorMessage}>
                {t('client.dismiss')}
              </Button>
            </div>
          </Alert>
        )}

        <Card className="border-slate-800 bg-slate-900/90 text-slate-50 shadow-2xl">
          <CardHeader className="pb-4">
            <div className="grid grid-cols-2 gap-2 rounded-lg bg-slate-950 p-1">
              <button
                type="button"
                onClick={() => setTab('member')}
                className={`flex items-center justify-center gap-2 rounded-md py-2.5 text-sm font-semibold transition ${
                  tab === 'member' ? 'bg-slate-800 text-white shadow' : 'text-slate-400 hover:text-slate-200'
                }`}
              >
                <User className="h-4 w-4" />
                {t('client.tabMember')}
              </button>
              <button
                type="button"
                onClick={() => setTab('guest')}
                className={`flex items-center justify-center gap-2 rounded-md py-2.5 text-sm font-semibold transition ${
                  tab === 'guest' ? 'bg-slate-800 text-white shadow' : 'text-slate-400 hover:text-slate-200'
                }`}
              >
                <Lock className="h-4 w-4" />
                {t('client.tabGuest')}
              </button>
            </div>
          </CardHeader>

          <CardContent>
            {tab === 'member' ? (
              <form onSubmit={handleSubmit} className="grid gap-6 md:grid-cols-2">
                <div className="flex flex-col justify-between gap-4">
                  <div className="space-y-4">
                    <CardDescription className="text-slate-400">
                      {t('client.memberSubtitle')}
                    </CardDescription>

                    <div className="space-y-1.5">
                      <Label htmlFor="member-username" className="text-slate-200">
                        {t('client.usernameLabel')}
                      </Label>
                      <Input
                        id="member-username"
                        value={username}
                        onChange={(e) => setUsername(e.target.value)}
                        placeholder={t('client.usernamePlaceholder')}
                        autoComplete="username"
                        className="border-slate-700 bg-slate-950 text-slate-50 placeholder:text-slate-500"
                      />
                    </div>

                    <div className="space-y-1.5">
                      <Label htmlFor="member-pin" className="text-slate-200">
                        {t('client.pinLabel')}
                      </Label>
                      <Input
                        id="member-pin"
                        type="password"
                        inputMode="numeric"
                        value={pin}
                        onChange={(e) => setPin(e.target.value)}
                        placeholder={t('client.pinPlaceholder')}
                        autoComplete="off"
                        className="border-slate-700 bg-slate-950 font-mono text-lg tracking-widest text-slate-50 placeholder:text-slate-500"
                      />
                    </div>

                    {(localError || bridge.loginFeedback.message) && (
                      <Alert variant="destructive" className="border-red-500/50 bg-red-950/60 text-red-100">
                        <p>{localError ?? bridge.loginFeedback.message}</p>
                      </Alert>
                    )}
                  </div>

                  <Button
                    type="submit"
                    size="lg"
                    disabled={bridge.loginFeedback.loading}
                    className="w-full text-base font-semibold text-white"
                    style={{ backgroundColor: bridge.theme.accentColor }}
                  >
                    {bridge.loginFeedback.loading ? t('client.loginSubmitting') : t('client.loginSubmit')}
                  </Button>
                </div>

                {/* Large touch-friendly PIN keypad */}
                <div className="grid grid-cols-3 gap-2" aria-label="PIN Keypad">
                  {KEYPAD_DIGITS.map((digit) => (
                    <Button
                      key={digit}
                      type="button"
                      variant="secondary"
                      onClick={() => setPin((prev) => (prev.length < 12 ? prev + digit : prev))}
                      className="h-14 bg-slate-800 text-xl font-bold text-slate-50 hover:bg-slate-700"
                    >
                      {digit}
                    </Button>
                  ))}
                  <Button
                    type="button"
                    variant="outline"
                    onClick={() => setPin('')}
                    className="h-14 border-slate-700 bg-slate-950 text-xs font-semibold text-slate-300 hover:bg-slate-800"
                  >
                    {t('client.keypadClear')}
                  </Button>
                  <Button
                    type="button"
                    variant="secondary"
                    onClick={() => setPin((prev) => (prev.length < 12 ? prev + '0' : prev))}
                    className="h-14 bg-slate-800 text-xl font-bold text-slate-50 hover:bg-slate-700"
                  >
                    0
                  </Button>
                  <Button
                    type="button"
                    variant="outline"
                    aria-label={t('client.keypadBackspace')}
                    onClick={() => setPin((prev) => prev.slice(0, -1))}
                    className="h-14 border-slate-700 bg-slate-950 text-slate-300 hover:bg-slate-800"
                  >
                    <Delete className="h-5 w-5" />
                  </Button>
                </div>
              </form>
            ) : (
              <div className="flex flex-col items-center gap-4 py-8 text-center">
                <div
                  className="flex h-16 w-16 items-center justify-center rounded-2xl text-white"
                  style={{ backgroundColor: bridge.theme.accentColor }}
                >
                  <Lock className="h-8 w-8" />
                </div>
                <CardTitle className="text-2xl text-white">{t('client.guestInstruction')}</CardTitle>
                <p className="max-w-md text-sm text-slate-400">{t('client.guestHint')}</p>
              </div>
            )}
          </CardContent>
        </Card>
      </main>

      {/* Bottom Action Bar */}
      <footer className="flex flex-wrap items-center justify-between gap-4">
        <div className="text-xs text-slate-400">
          {operatorCalled && (
            <span className="font-medium text-emerald-400" role="status">
              {t('client.callOperatorSent')}
            </span>
          )}
        </div>
        <Button
          type="button"
          variant="outline"
          disabled={operatorCalled}
          onClick={handleCallOperator}
          className="gap-2 border-slate-700 bg-slate-900 text-slate-100 hover:bg-slate-800"
        >
          <BellRing className="h-4 w-4" />
          {t('client.callOperator')}
        </Button>
      </footer>
    </div>
  )
}

function formatWallClock(): string {
  const now = new Date()
  return now.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false })
}
