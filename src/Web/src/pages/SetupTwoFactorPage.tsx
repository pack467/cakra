import { useMemo, useState } from 'react'
import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery } from '@tanstack/react-query'
import { Check, Copy, LogOut, RefreshCw, ShieldCheck } from 'lucide-react'
import QRCode from 'qrcode'
import { useForm } from 'react-hook-form'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router'
import { z } from 'zod'
import { LanguageSwitcher } from '@/components/LanguageSwitcher'
import { Alert } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import {
  Form,
  FormControl,
  FormField,
  FormItem,
  FormLabel,
  FormMessage,
} from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import { api } from '@/lib/api'
import { useAuth } from '@/lib/auth-context'
import { formatApiError } from '@/lib/error-messages'

const TOTP_REGEX = /^\d{6}$/

export function SetupTwoFactorPage() {
  const { t } = useTranslation()
  const { user, refreshSession, logout } = useAuth()
  const navigate = useNavigate()

  const [regenCount, setRegenCount] = useState(0)
  const [copied, setCopied] = useState(false)
  const [serverError, setServerError] = useState<string | null>(null)

  const setupQuery = useQuery({
    queryKey: ['2fa-setup', regenCount],
    queryFn: () => api.setupTwoFactor(),
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    retry: false,
  })

  const qrQuery = useQuery({
    queryKey: ['2fa-qr', setupQuery.data?.otpAuthUri],
    queryFn: async () => {
      const svg = await QRCode.toString(setupQuery.data!.otpAuthUri, {
        type: 'svg',
        margin: 1,
        width: 192,
      })
      return `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}`
    },
    enabled: Boolean(setupQuery.data?.otpAuthUri),
    staleTime: Infinity,
  })

  const schema = useMemo(
    () =>
      z.object({
        code: z
          .string()
          .transform((value) => value.replace(/\s+/g, ''))
          .pipe(z.string().regex(TOTP_REGEX, t('validation.totpCodeFormat'))),
      }),
    [t],
  )

  type VerifyValues = z.infer<typeof schema>

  const form = useForm<VerifyValues>({
    resolver: zodResolver(schema),
    defaultValues: { code: '' },
  })

  async function onSubmit(values: VerifyValues) {
    setServerError(null)
    try {
      await api.verifyTwoFactor(values.code)
      await refreshSession()
      void navigate('/', { replace: true })
    } catch (error) {
      setServerError(formatApiError(error, t))
    }
  }

  async function copyManualSecret() {
    const secret = setupQuery.data?.manualSecret
    if (!secret || !navigator.clipboard) {
      return
    }
    await navigator.clipboard.writeText(secret)
    setCopied(true)
    setTimeout(() => setCopied(false), 2000)
  }

  const isMandatory = user?.requiresTwoFactorSetup ?? false

  return (
    <div className="bg-muted/30 flex min-h-dvh flex-col items-center justify-center p-4">
      <div className="mb-4 flex w-full max-w-lg items-center justify-between gap-2">
        {!isMandatory ? (
          <Button variant="outline" size="sm" asChild>
            <Link to="/">{t('twoFactor.backToHome')}</Link>
          </Button>
        ) : (
          <span />
        )}
        <div className="flex items-center gap-2">
          <LanguageSwitcher />
          <Button variant="outline" size="sm" onClick={() => void logout()}>
            <LogOut className="size-3.5" />
            <span>{t('nav.logout')}</span>
          </Button>
        </div>
      </div>

      <Card className="w-full max-w-lg">
        <CardHeader>
          <div className="bg-primary text-primary-foreground mb-2 flex size-10 items-center justify-center rounded-lg">
            <ShieldCheck className="size-5" />
          </div>
          <CardTitle className="text-xl">{t('twoFactor.title')}</CardTitle>
          <CardDescription>
            {isMandatory ? t('twoFactor.mandatoryNotice') : t('twoFactor.optionalNotice')}
          </CardDescription>
        </CardHeader>

        <CardContent className="grid gap-6">
          {serverError && <Alert variant="destructive">{serverError}</Alert>}

          {setupQuery.isLoading ? (
            <p className="text-muted-foreground text-sm">{t('loading')}</p>
          ) : setupQuery.isError ? (
            <Alert variant="destructive">{formatApiError(setupQuery.error, t)}</Alert>
          ) : setupQuery.data ? (
            <div className="grid gap-4">
              <h3 className="text-sm font-semibold">{t('twoFactor.stepScanTitle')}</h3>

              <div className="flex flex-col items-center gap-4 sm:flex-row sm:items-start">
                <div className="border-border bg-white flex size-48 shrink-0 items-center justify-center rounded-lg border p-2">
                  {qrQuery.data ? (
                    <img
                      src={qrQuery.data}
                      alt={t('twoFactor.title')}
                      className="size-44 object-contain"
                    />
                  ) : (
                    <span className="text-muted-foreground text-xs">{t('loading')}</span>
                  )}
                </div>

                <div className="grid min-w-0 flex-1 gap-3">
                  <div>
                    <p className="text-muted-foreground mb-1 text-xs font-medium">
                      {t('twoFactor.manualSecretLabel')}
                    </p>
                    <code className="bg-muted block break-all rounded-md px-3 py-2 font-mono text-sm font-semibold tracking-wider">
                      {setupQuery.data.manualSecret}
                    </code>
                  </div>

                  <div>
                    <p className="text-muted-foreground mb-1 text-xs font-medium">
                      {t('twoFactor.otpAuthLabel')}
                    </p>
                    <code className="bg-muted block break-all rounded-md px-2.5 py-1.5 font-mono text-xs">
                      {setupQuery.data.otpAuthUri}
                    </code>
                  </div>

                  <div className="flex flex-wrap gap-2">
                    <Button type="button" variant="outline" size="sm" onClick={() => void copyManualSecret()}>
                      {copied ? <Check className="size-3.5" /> : <Copy className="size-3.5" />}
                      <span>{copied ? t('twoFactor.copied') : t('twoFactor.copySecret')}</span>
                    </Button>
                    <Button
                      type="button"
                      variant="ghost"
                      size="sm"
                      onClick={() => setRegenCount((count) => count + 1)}
                    >
                      <RefreshCw className="size-3.5" />
                      <span>{t('twoFactor.regenerate')}</span>
                    </Button>
                  </div>
                </div>
              </div>

              <div className="border-border border-t pt-4">
                <h3 className="mb-3 text-sm font-semibold">{t('twoFactor.stepVerifyTitle')}</h3>

                <Form {...form}>
                  <form onSubmit={form.handleSubmit(onSubmit)} className="grid gap-3" noValidate>
                    <FormField
                      control={form.control}
                      name="code"
                      render={({ field }) => (
                        <FormItem>
                          <FormLabel>{t('twoFactor.codeLabel')}</FormLabel>
                          <FormControl>
                            <Input
                              inputMode="numeric"
                              autoComplete="one-time-code"
                              maxLength={6}
                              placeholder="000000"
                              {...field}
                            />
                          </FormControl>
                          <FormMessage />
                        </FormItem>
                      )}
                    />

                    <Button type="submit" disabled={form.formState.isSubmitting}>
                      {form.formState.isSubmitting
                        ? t('twoFactor.verifying')
                        : t('twoFactor.verifyButton')}
                    </Button>
                  </form>
                </Form>
              </div>
            </div>
          ) : null}
        </CardContent>
      </Card>
    </div>
  )
}
