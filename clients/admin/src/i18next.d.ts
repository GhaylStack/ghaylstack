import "i18next"
import type { Catalogs } from "./i18n"

declare module "i18next" {
  interface CustomTypeOptions {
    defaultNS: "common"
    resources: Catalogs
    keySeparator: false
  }
}
