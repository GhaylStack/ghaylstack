# Mobile: experimental Expo / React Native

Location: clients/mobile; distributed only when selected. Read clients/mobile/README.md and the current Expo package manifest first.

- The mobile client is experimental in the stable server/web release. Do not assert physical iOS, App Store, or full device validation without actual evidence.
- Keep API and permission semantics consistent with web but use mobile-native navigation and UI practices; avoid pretending web UI screenshot parity is mobile functional parity.
- Support Arabic RTL and English, accessible touch targets, keyboard interaction, dynamic sizing and dark/light theme as implemented.
- Follow existing SecureStore and permission flows for auth tokens. No private keys in EXPO_PUBLIC variables or screenshots.
- For file uploads, notifications and SignalR, handle network changes, refresh, foreground/background state and denied permission gracefully.
- Device-specific push behavior, camera, storage and lifecycle behavior require platform-specific tests; report Android and iOS separately.
- Avoid Expo/React Native version changes without compatibility checks. Preserve app signing and provisioning boundaries.

Verification:

    npm ci --prefix clients/mobile
    npm run typecheck --prefix clients/mobile
    npm test --prefix clients/mobile
    npm run lint --prefix clients/mobile

Tests above do not establish a successful signed production build or real physical-device behavior.
