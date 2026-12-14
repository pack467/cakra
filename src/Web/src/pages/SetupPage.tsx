import { useMemo, useState } from 'react'
import { zodResolver } from '@hookform/resolvers/zod'
import { Shield } from 'lucide-react'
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

const USERNAME_REGEX = /^[a-zA-Z0-9._-]+$/

export function SetupPage() {
  const { t } = useTranslation()
  const { publicInfo, refreshSession } = useAuth()
  const navigate = useNavigate()
  const [serverError, setServerError] = useState<string | null>(null)

  const schema = useMemo(
    () =>
      z
        .object({
          username: z
            .string()
            .trim()
            .min(1, t('validation.usernameRequired'))
            .min(3, t('validation.usernameMin'))
            .max(64, t('validation.usernameMax'))
            .regex(USERNAME_REGEX, t('validation.usernamePattern')),
          password: z
            .string()
            .min(1, t('validation.passwordRequired'))
            .min(8, t('validation.passwordMin')),
          confirmPassword: z.string().min(1, t('validation.passwordRequired')),
        })
        .refine((data) => data.password === data.confirmPassword, {
          path: ['confirmPassword'],
          message: t('validation.confirmPasswordMismatch'),
        }),
    [t],
  )

  type SetupValues = z.infer<typeof schema>

  const form = useForm<SetupValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      username: '',
      password: '',
      confirmPassword: '',
    },
  })

  async function onSubmit(values: SetupValues) {
    setServerError(null)
    try {
      await api.setupOwner({
        username: values.username.trim(),
        password: values.password,
      })
      await refreshSession()
      void navigate('/setup-2fa', { replace: true })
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
            <Shield className="size-5" />
          </div>
          <CardTitle className="text-xl">{t('setup.title')}</CardTitle>
          <CardDescription>
            {t('setup.subtitle', { cafeName: publicInfo?.cafeName ?? t('appTitle') })}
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
              <FormField
                control={form.control}
                name="username"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('setup.usernameLabel')}</FormLabel>
                    <FormControl>
                      <Input
                        autoComplete="username"
                        placeholder={t('setup.usernamePlaceholder')}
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
                    <FormLabel>{t('setup.passwordLabel')}</FormLabel>
                    <FormControl>
                      <Input type="password" autoComplete="new-password" {...field} />
                    </FormControl>
                    <FormDescription>{t('setup.passwordHint')}</FormDescription>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <FormField
                control={form.control}
                name="confirmPassword"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('setup.confirmPasswordLabel')}</FormLabel>
                    <FormControl>
                      <Input type="password" autoComplete="new-password" {...field} />
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <Button type="submit" disabled={form.formState.isSubmitting} className="w-full">
                {form.formState.isSubmitting ? t('setup.submitting') : t('setup.submit')}
              </Button>
            </form>
          </Form>
        </CardContent>
      </Card>
    </div>
  )
}
