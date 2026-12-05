---
name: add-mobile-screen
description: Add an Expo screen to the experimental optional mobile client with platform-honest verification.
argument-hint: "[Screen]"
---

# Add an optional mobile experience

Read .agents/rules/mobile-experimental.md, localization-and-design.md and security.md.

1. Inspect clients/mobile/app/ and src/ with existing Expo Router patterns, API hooks and authentication state.
2. Define supported roles and permissions in terms of the backend API. No simulated access without server authorization.
3. Build touch-friendly, accessible layouts for Arabic RTL and English, including offline/error/loading states and small screens.
4. Protect sensitive device data with established secure-store and file/document-picker flows; never use public build variables for secrets.
5. Add automated tests and test notification/network behavior if relevant.
6. Run mobile typecheck, lint and test. Record emulator/device model and actual platform steps separately.
7. Keep feature marked experimental until actual platform-specific acceptance. Never infer iOS device success from Android emulator output.

**Exit:** functionality, permission scope, platform coverage, screenshots/simulator evidence and unresolved limits.
