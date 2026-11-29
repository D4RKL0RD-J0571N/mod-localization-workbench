export interface LanguageOption {
  code: string;
  label: string;
}

/** Standard localization language catalog used across project setup, AI batches, and UI labels. */
export const COMMON_LANGUAGES: LanguageOption[] = [
  { code: 'en', label: 'English (en)' },
  { code: 'es', label: 'Spanish (es)' },
  { code: 'fr', label: 'French (fr)' },
  { code: 'de', label: 'German (de)' },
  { code: 'it', label: 'Italian (it)' },
  { code: 'pt-BR', label: 'Portuguese - Brazil (pt-BR)' },
  { code: 'pl', label: 'Polish (pl)' },
  { code: 'ru', label: 'Russian (ru)' },
  { code: 'uk', label: 'Ukrainian (uk)' },
  { code: 'ja', label: 'Japanese (ja)' },
  { code: 'zh-CN', label: 'Chinese - Simplified (zh-CN)' },
  { code: 'ko', label: 'Korean (ko)' },
  { code: 'tr', label: 'Turkish (tr)' }
];

/** Formats a locale code cleanly for compact UI badges (e.g. "en" -> "EN", "pt-BR" -> "PT-BR"). */
export function formatLocaleCode(code?: string): string {
  const clean = (code ?? '').trim();
  return clean ? clean.toUpperCase() : 'SRC';
}
