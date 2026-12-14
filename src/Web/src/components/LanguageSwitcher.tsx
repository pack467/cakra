import { useEffect } from 'react'
import { useTranslation } from 'react-i18next'

export function LanguageSwitcher() {
  const { t, i18n } = useTranslation()
  const language = i18n.resolvedLanguage ?? 'id'

  useEffect(() => {
    document.documentElement.lang = language
  }, [language])

  return (
    <select
      aria-label={t('languageLabel')}
      className="bg-background border-input focus-visible:outline-ring h-8 rounded-md border px-2.5 text-xs font-medium focus-visible:outline-2 focus-visible:outline-offset-2"
      value={language}
      onChange={(event) => void i18n.changeLanguage(event.currentTarget.value)}
    >
      <option value="id">{t('languages.id')}</option>
      <option value="en">{t('languages.en')}</option>
    </select>
  )
}
