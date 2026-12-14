import { useMemo, useState } from 'react'
import { zodResolver } from '@hookform/resolvers/zod'
import { KeyRound, Monitor } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router'
import { z } from 'zod'
import { LanguageSwitcher } from '@/components/LanguageSwitcher'
import { Alert } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import {
  Form,
  FormControl,
  FormDescription,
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

export function LoginPage() {
  const { t } = useTranslation()
  const { publicInfo, refreshSession } = useAuth()
  const navigate = useNavigate()

  const [step, setStep] = useState<'credentials' | 'totp'>('credentials')
  const [serverError, setServerError] = useState<string | null>(null)

  const schema = useMemo(
    () =>
      z.object({
        username: z.string().trim().min(1, t('validation.usernameRequired')),
        password: z.string().min(1, t('validation.passwordRequired')),
        totpCode: z.string().optional(),
      }),
    [t],
  )

  type LoginValues = z.infer<typeof schema>

  const form = useForm<LoginValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      username: '',
      password: '',
      totpCode: '',
    },
  })

  async function onSubmit(values: LoginValues) {
    setServerError(null)

    const cleanedTotp = (values.totpCode ?? '').replace(/\s+/g, '')
    if (step === 'totp' && !TOTP_REGEX.test(cleanedTotp)) {
      form.setError('totpCode', { message: t('validation.totpCodeFormat') })
      return
    }

    try {
      const result = await api.login({
        username: values.username.trim(),
        password: values.password,
        totpCode: step === 'totp' ? cleanedTotp : undefined,
      })

      if (result.requiresTwoFactor) {
        setStep('totp')
        form.setValue('totpCode', '')
        return
      }

      if (result.authenticated) {
        await refreshSession()
        void navigate(result.requiresTwoFactorSetup ? '/setup-2fa' : '/', { replace: true })
      }
    } catch (error) {
      setServerError(formatApiError(error, t))
    }
  }

  return (
    <div className="bg-muted/30 flex min-h-dvh flex-col items-center justify-center p-4">
      <div className="mb-4 flex w-full max-w-md justify-end">
        <LanguageSwitcher />
      </div>

      <Card className="w-full max-w-md">
        <CardHeader>
          <div className="bg-primary text-primary-foreground mb-2 flex size-10 items-center justify-center rounded-lg">
            {step === 'totp' ? <KeyRound className="size-5" /> : <Monitor className="size-5" />}
          </div>
          <CardTitle className="text-xl">{t('login.title')}</CardTitle>
          <CardDescription>
            {t('login.subtitle', { cafeName: publicInfo?.cafeName ?? t('appTitle') })}
          </CardDescription>
        </CardHeader>

        <CardContent>
          {serverError && (
            <Alert variant="destructive" className="mb-4">
              {serverError}
            </Alert>
          )}

          <Form {...form}>
            <form onSubmit={form.handleSubmit(onSubmit)} className="grid gap-4" noValidate>
              {step === 'credentials' ? (
                <>
                  <FormField
                    control={form.control}
                    name="username"
                    render={({ field }) => (
                      <FormItem>
                        <FormLabel>{t('login.usernameLabel')}</FormLabel>
                        <FormControl>
                          <Input
                            autoComplete="username"
                            placeholder={t('login.usernamePlaceholder')}
                            {...field}
                          />
                        </FormControl>
                        <FormMessage />
                      </FormItem>
                    )}
                  />

                  <FormField
                    control={form.control}
                    name="password"
                    render={({ field }) => (
                      <FormItem>
                        <FormLabel>{t('login.passwordLabel')}</FormLabel>
                        <FormControl>
                          <Input
                            type="password"
                            autoComplete="current-password"
                            placeholder={t('login.passwordPlaceholder')}
                            {...field}
                          />
                        </FormControl>
                        <FormMessage />
                      </FormItem>
                    )}
                  />

                  <Button type="submit" disabled={form.formState.isSubmitting} className="w-full">
                    {form.formState.isSubmitting ? t('login.submitting') : t('login.submit')}
                  </Button>
                </>
              ) : (
                <>
                  <FormField
                    control={form.control}
                    name="totpCode"
                    render={({ field }) => (
                      <FormItem>
                        <FormLabel>{t('login.totpLabel')}</FormLabel>
                        <FormControl>
                          <Input
                            inputMode="numeric"
                            autoComplete="one-time-code"
                            maxLength={6}
                            placeholder={t('login.totpPlaceholder')}
                            {...field}
                            value={field.value ?? ''}
                          />
                        </FormControl>
                        <FormDescription>{t('login.totpHint')}</FormDescription>
                        <FormMessage />
                      </FormItem>
                    )}
                  />

                  <div className="flex gap-2">
                    <Button
                      type="button"
                      variant="outline"
                      onClick={() => {
                        setStep('credentials')
                        setServerError(null)
                        form.setValue('totpCode', '')
                      }}
                    >
                      {t('login.backToCredentials')}
                    </Button>
                    <Button type="submit" disabled={form.formState.isSubmitting} className="flex-1">
                      {form.formState.isSubmitting ? t('login.submitting') : t('login.verifySubmit')}
                    </Button>
                  </div>
                </>
              )}
            </form>
          </Form>
        </CardContent>
      </Card>
    </div>
  )
}
