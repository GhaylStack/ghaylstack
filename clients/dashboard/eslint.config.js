import { defineConfig, globalIgnores } from 'eslint/config'
import translations from 'eslint-plugin-i18next'
import defaults from 'eslint-plugin-i18next/lib/options/defaults.js'
import accessibility from 'eslint-plugin-jsx-a11y-x'
import hooks from 'eslint-plugin-react-hooks'
import refresh from 'eslint-plugin-react-refresh'
import globals from 'globals'
import ts from 'typescript-eslint'

// Keep inline suppressions and the recommended rules on the same plugin name.
const recommended = Object.entries(accessibility.configs.recommended.rules)
const a11y = Object.fromEntries(recommended.map(([rule, setting]) => [
  rule.replace(/^jsx-a11y-x\//, 'jsx-a11y/'), setting,
]))

const literalExceptions = [
  ...defaults.words.exclude,
  /^[\p{P}\p{S}\p{N}\s]+$/u,
  /^(?:fullstack|hero|ghaylstack)$/,
  /^v\d+(?:\.\d+)*(?: · dashboard)?$/,
]

export default defineConfig(
  globalIgnores(['dist', 'node_modules', '*.config.js']),
  {
    files: ['**/*.{ts,tsx}'],
    extends: [ts.configs.recommended],
    languageOptions: {
      ecmaVersion: 2020,
      globals: globals.browser,
      parserOptions: { tsconfigRootDir: import.meta.dirname },
    },
    plugins: {
      'jsx-a11y': accessibility,
      'react-hooks': hooks,
      'react-refresh': refresh,
    },
    rules: {
      ...hooks.configs.recommended.rules,
      ...a11y,
      'react-refresh/only-export-components': ['warn', { allowConstantExport: true }],
      'jsx-a11y/no-autofocus': 'off',
      'jsx-a11y/no-noninteractive-element-interactions': ['error', {
        handlers: [
          'onClick', 'onMouseDown', 'onMouseUp', 'onKeyPress', 'onKeyDown', 'onKeyUp',
        ],
      }],
      'jsx-a11y/no-noninteractive-element-to-interactive-role': 'error',
      'jsx-a11y/no-aria-hidden-on-focusable': 'error',
      'jsx-a11y/anchor-has-content': 'error',
    },
  },
  {
    files: ['src/pages/**/*.tsx', 'src/components/**/*.tsx'],
    plugins: { i18next: translations },
    rules: {
      'i18next/no-literal-string': ['error', {
        mode: 'jsx-text-only',
        words: { exclude: literalExceptions },
        'jsx-components': { exclude: [...defaults['jsx-components'].exclude, 'code', 'kbd'] },
      }],
    },
  },
)
