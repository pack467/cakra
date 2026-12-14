import type { TFunction } from 'i18next'
import { ApiError } from './api'

export function formatApiError(error: unknown, t: TFunction): string {
  if (!(error instanceof ApiError)) {
    return t('errors.generic')
  }

  if (error.code === 'account_locked') {
    if (error.retryAfterSeconds && error.retryAfterSeconds > 0) {
      const minutes = Math.max(1, Math.ceil(error.retryAfterSeconds / 60))
      return t('errors.account_locked', { minutes })
    }
    return t('errors.account_locked_generic')
  }

  if (error.code) {
    const key = `errors.${error.code}`
    const translated = t(key)
    if (translated !== key) {
      return translated
    }
  }

  return error.detail || t('errors.generic')
}
