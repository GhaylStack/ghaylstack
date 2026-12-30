# GhaylStack Mobile

## Mobile verification

On source commit `fa7b60f`, the [Android emulator and iOS Simulator jobs](https://github.com/GhaylStack/ghaylstack/actions/runs/48679308301) built and launched both apps. The [Android backend smoke test](https://github.com/GhaylStack/ghaylstack/actions/runs/48679308533) exercised the app against a running API. Physical secure storage, reconnect, logout and push delivery with the app terminated still require signed builds on physical devices.

بُني التطبيق وشُغّل على محاكيي Android وiOS، واختُبر Android مع خادم فعلي. يتطلب التحقق من التخزين الآمن وإعادة الاتصال وتسجيل الخروج وتسليم الإشعارات بعد إغلاق التطبيق تشغيل بناء موقّع على جهاز فعلي.

## Run locally

Generate with `g new AcmeDesk --mobile`. Add `--no-frontend` for a backend and mobile client without the web apps. Omit `--mobile` for a project with the original defaults.

From `clients/mobile` run `npm ci`, set `EXPO_PUBLIC_API_URL` to your API's HTTPS origin, and run `npm start`. For Android development with a loopback-only API use `adb reverse tcp:15099 tcp:15099` and set the origin to `http://127.0.0.1:15099`. Reverse any local S3 presign port as well. Store no secrets in Expo public variables. Select an organization by entering its tenant identifier on the sign-in screen. Identity validates membership and TOTP.

## Native development builds

Android requires the SDK, a JDK, and an emulator or device. Run `npm run android`. On a Mac with supported Xcode run `npm run ios`. Set `MOBILE_APP_NAME`, `MOBILE_ANDROID_ID`, and `MOBILE_BUNDLE_ID` before compiling. The generated project name supplies the defaults. Replace `assets/brand.png` for the installation icon and default mark. Authorized tenant palettes and logos apply after sign-in. For release signing supply your own Android upload keystore or Apple team, certificates and provisioning profiles outside source control.

## Optional push

The in-app inbox is authoritative. To enable Expo delivery configure the server's `MobilePush:Provider` to `Expo`, set `EXPO_PUBLIC_PUSH_PROJECT_ID`, and provide deployment-owned credentials. Android native builds also need `MOBILE_GOOGLE_SERVICES_FILE` pointing outside the repository. Apple's push entitlement, signing identity and APNs credentials are required for iOS. Build a native client after changing credentials or plugins. Registration is opt-in in Account. Sessions store protected Expo tokens. Delivery checks tenant, user, session expiration and revocation. The provider sends a generic alert. Foreground SignalR and inbox synchronization work independently. Offline sign-out deletes local credentials immediately. Server-side revocation requires connectivity or expiry.

### Check notification taps on a signed device

With push enabled, a default tap opens only the signed-in account's inbox after session restoration and the inbox permission check. The client ignores payload URLs and identifiers. A signed-out or unauthorized tap is discarded. Foreground alerts are visible without sound. Test permission denial, opt-in, foreground and background delivery, then close the app normally and open it from a newly delivered alert. Repeat after switching organizations and revoking the session. Verify that no previous account content appears. Record the app revision, signed build digest, device OS, timestamps and redacted outcomes. Keep provider credentials, notification tokens and signing material outside the repository. A provider receipt alone cannot establish delivery or navigation.

### اختبار فتح الإشعار على جهاز فعلي

بعد تفعيل الإشعارات، يفتح الضغط العادي صندوق الحساب الحالي بعد استعادة الجلسة والتحقق من صلاحية العرض. يتجاهل التطبيق الروابط والمعرّفات المرسلة ويستبعد الطلب عند غياب الجلسة أو الصلاحية. يظهر التنبيه في المقدمة دون صوت. اختبر رفض الإذن ثم تفعيله، والاستقبال في المقدمة والخلفية، ثم أغلق التطبيق إغلاقًا عاديًا وافتحه من إشعار جديد. أعد التجربة بعد تبديل المؤسسة وإبطال الجلسة وتحقق من غياب محتوى الحساب السابق. سجّل نسخة المصدر وبصمة البناء الموقّع والنظام والتوقيت والنتيجة المنقحة. احتفظ بالمفاتيح والرموز خارج المستودع وتحقق من الوصول والفتح على الجهاز نفسه.


## Verification

`npm test` exercises the session boundary. `npm run typecheck` checks the native screens and contracts. Open the project acceptance report for platform-specific evidence and outstanding release gates. Workflows and reporting actions on mobile require separate approval.

### Check session recovery on a device

Sign in to a disposable account, close the app and reopen it offline. Restore connectivity and tap **Retry session restore** once. Verify that the original organization opens without re-entering the password. Repeat with a revoked session while online. The app should ask you to sign in again without offering to retry the revoked session.

سجّل الدخول بحساب تجريبي، ثم أغلق التطبيق وافتحه دون اتصال. بعد عودة الاتصال اضغط **إعادة محاولة استعادة الجلسة** مرة واحدة. تأكّد من فتح المؤسسة نفسها دون إدخال كلمة المرور مجددًا. كرّر التجربة مع جلسة أُلغيَت وأنت متصل بالإنترنت. ينبغي أن يطلب التطبيق تسجيل الدخول مجددًا دون عرض خيار استعادة الجلسة الملغاة.

### Test against a disposable local API

Use Node 22.18+ (or Node 24/26) for the TypeScript-based Node tests. The acceptance API must use a disposable seeded PostgreSQL database and an S3-compatible store with a private bucket. Set `MOBILE_FIXTURE_DISPOSABLE=1`, `MOBILE_FIXTURE_API` (loopback origin) and `MOBILE_FIXTURE_PASSWORD`. Run `node tests/live.mjs` from this client. The test enrolls and removes TOTP, writes synthetic tickets, files and messages, and checks denial from a second tenant. Use `npm run lint` and `npm run typecheck` for static checks.

For the Android UI smoke test, put the SDK platform tools on PATH, set `ANDROID_SERIAL` and `MOBILE_TEST_PACKAGE` to the fixture's device serial and installed application ID. Set `MOBILE_FIXTURE_TENANT`, `MOBILE_FIXTURE_EMAIL` and `MOBILE_FIXTURE_PASSWORD` for a synthetic tenant user. Start the signed-out app in English, then run `python tests/android-smoke.py`. The smoke test exercises the native UI, including foreground restoration. On Windows, keep both the generated project and `GRADLE_USER_HOME` near the drive root when using the NDK.

## Expo fingerprint dependency

Expo SDK 58.1.2 uses `@expo/fingerprint` 0.22.0, which declares a dependency on minimatch 10. The mobile manifest pins minimatch 11.0.31 for that dependency. Check the resolved tree with `npm ls minimatch --all` after every lockfile update. Review the [current advisory](https://github.com/advisories/GHSA-p9q2-3w37-w9wr) alongside the [Expo SDK 58 discussion](https://github.com/expo/expo/issues/52735), [globparts advisory](https://github.com/advisories/GHSA-g3hv-75wg-m249) and [escape advisory](https://github.com/advisories/GHSA-c859-jr93-m5j4).

Keep audit output visible. When an Expo update provides a fixed supported dependency, verify a clean install, fingerprint compatibility, native prebuild and both Hermes exports before removing the pin. Use an isolated builder for approved releases and keep release credentials outside workspaces that build unreviewed contributions.
