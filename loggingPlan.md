---
name: Structured API logging
overview: Background on-device log.txt with error codes; bug/idea send includes that log with the user’s text. Exportovat data opens a checkbox popup listing log.txt and every file that goes into the backup zip; two or more selected files become one .zip, exactly one is saved/shared alone to the location the user chooses.
todos:
  - id: core-logger
    content: Add AppErrorCodes (full catalog), AppLog (background queued writer to log.txt + rotate), LoggedHttp, LogAlertMonitor, global unhandled-exception hook
    status: completed
  - id: wire-failures
    content: Log every existing catch/failure path with an error code (HTTP + SQLite + images + share + UI); wrap all HttpClient calls in LoggedHttp. Backup/export catches are coded in step 4.
    status: completed
  - id: feedback-send
    content: Put recent log.txt into client_payload.logText on bug/idea send; update MobilniKucharka-Feedback send-email.yml body to print it; email fallback attaches the device file
    status: completed
  - id: export-picker
    content: Exportovat data popup (checkbox list like Upravit recepty ve složce) of log.txt and every file that goes into the backup zip, system files first, thin gray separator, images below, tri-state "Vybrat vše" on top; 2+ selected = .zip, exactly 1 = that file alone, delivered to the location the user chooses; same list for Uložit zálohu do zařízení
    status: completed
  - id: dev-banner
    content: Developer-mode non-blocking alert banner on RecipesPage (LegalContent was already updated in feedback-send and export-picker)
    status: completed
  - id: clean-build
    content: dotnet build net10.0-android with 0 errors/warnings/messages; fix any CA/IDE diagnostics
    status: completed
isProject: false
---

# Structured logging, error codes, and auto-sent log.txt

## Architecture mapping (do not invent a backend)

This is a local SQLite MAUI Blazor Hybrid app with **no ASP.NET API routes, no edge functions, and no LLM**.

- **Log generation happens only in the app**, in the background, for the whole session. Failures write a timestamped line + error code into `log.txt` on the device (`FileSystem.AppDataDirectory`). The GitHub Actions workflow **does not create or write logs** — it only emails what the app already put in `client_payload`.
- **“API routes”** → outbound `HttpClient` (DeepL, TheMealDB, Spoonacular, Nutritionix, Open Food Facts, ČSÚ, update check, recipe-link GitHub, feedback dispatch).
- **“LLM calls”** → none. Log DeepL the same way as other externals. Do not add OpenAI/Claude.
- **“User ID”** → no accounts. Use a stable anonymous `AnonymousInstallId` in `Preferences`. Keep [`DeviceInfoCollector`](MobilniKucharka/Services/Feedback/DeviceInfoCollector.cs) free of hardware IDs.

```mermaid
flowchart LR
  fail[anything_that_breaks] --> appLog[AppLog_background]
  appLog --> file[log.txt_on_device]
  http[HttpClient] --> loggedHttp[LoggedHttp]
  loggedHttp --> appLog
  bug[BugReport_or_Idea] --> payload[client_payload_with_logText]
  file --> payload
  payload --> dispatch[repository_dispatch]
  dispatch --> workflow[Send_Feedback_Email]
  workflow --> mail[Gmail_to_dev]
```

## How the email gets the log (automatic, with user text)

The silent send path is: app → `repository_dispatch` → workflow **Send Feedback Email** (`dawidd6/action-send-mail@v3`) in **`MobilniKucharka-Feedback` only** (never the main repo).

1. App keeps writing `log.txt` in the background whenever something fails (and before/after each external HTTP call).
2. On **Odeslat** from [`BugReportPage.razor`](MobilniKucharka/Components/Pages/Feedback/BugReportPage.razor) or [`IdeaPage.razor`](MobilniKucharka/Components/Pages/Feedback/IdeaPage.razor), [`FeedbackDispatchService.SendFeedbackAsync`](MobilniKucharka/Services/Feedback/FeedbackDispatchService.cs) adds `logText` to `client_payload` next to `type`, `title`, `description`, etc. No extra user step.
3. The workflow body template gains one section. It still sends the user’s text; it just also prints the log the app already generated:

```yaml
body: |
  Typ: ${{ github.event.client_payload.type }}
  Verze aplikace: ${{ github.event.client_payload.appVersion }}
  Jazyk aplikace: ${{ github.event.client_payload.language }}
  E-mail uživatele: ${{ github.event.client_payload.userEmail }}

  Název/nadpis: ${{ github.event.client_payload.title }}

  Popis:
  ${{ github.event.client_payload.description }}

  Jak zopakovat:
  ${{ github.event.client_payload.reproSteps }}

  Zařízení a systém:
  ${{ github.event.client_payload.deviceInfo }}

  Diagnostický log (log.txt, nejnovější řádky první):
  ${{ github.event.client_payload.logText }}
```

**Hard GitHub limits:** `client_payload` allows at most 10 top-level properties (currently 9: type, title, description, reproSteps, appVersion, language, userEmail, deviceInfo, logText) and ~10 KB in total (the app aims for ~9.5 KB, JSON-escaped length checked after serialization). The app must send **newest lines first**, truncated (`AppLog.ReadRecentText`), leaving room for title/description/deviceInfo. If the local file is larger, only the tail fits in the automatic email. The workflow cannot read the phone’s disk.

**Manual fallback** (“Nebo odeslat manuálně”): attach the real device `log.txt` via `EmailMessage.Attachments` and also append the same recent text to the body (some Android mailers drop attachments).

UI: disclose on both pages that a recent diagnostic log is included automatically. New strings go through `UiTranslator.Tr(...)` and [`ui_translations_en.json`](MobilniKucharka/Resources/Raw/ui_translations_en.json).

## Design principles

- **Log on failure, not on every happy-path SQLite read.** HTTP calls still log before/after (needed for latency/retries).
- **Every failure line has an error code.** No uncoded `catch`.
- **Namespace stays `MobilniKucharka.Services`** even if files live in `Services/Logging/`.
- **Never log secrets.** Redact `Authorization`, `x-app-key`, `apiKey` query params, DeepL auth, GitHub tokens, Open Food Facts password.
- **Truncate payloads** in log lines (search text, char counts — not full recipe JSON).
- **Do not block the UI thread.** Bounded queue + background writer. No `.GetAwaiter().GetResult()`.
- **No new NuGet package.**

## New files (`MobilniKucharka/Services/Logging/`, namespace `MobilniKucharka.Services`)

### `AppErrorCodes.cs`

Public static string constants. Every catch/skip/fail path uses one of these.

**Network / HTTP (shared by LoggedHttp)**

- `MK-NET-TO` timeout, `MK-NET-UN` unreachable/DNS, `MK-NET-EX` other HTTP exception, `MK-NET-CANCEL` cancelled (search)
- `MK-HTTP-429`, `MK-HTTP-4XX`, `MK-HTTP-5XX`, `MK-HTTP-0` empty/invalid body

**Per-service HTTP / API**

- DeepL: `MK-DEEPL-KEY`, `MK-DEEPL-QTA`, `MK-DEEPL-HTTP`, `MK-DEEPL-ECHO`
- Spoonacular: `MK-SPN-QTA` (skip before call), `MK-SPN-HTTP`, `MK-SPN-JSON`
- TheMealDB: `MK-MEAL-HTTP`, `MK-MEAL-JSON`
- Nutritionix: `MK-NIX-KEY`, `MK-NIX-HTTP`, `MK-NIX-JSON`
- Open Food Facts: `MK-OFF-HTTP`, `MK-OFF-JSON`
- ČSÚ: `MK-CSU-HTTP`, `MK-CSU-PARSE`
- Updates: `MK-UPD-HTTP`, `MK-UPD-JSON`
- Recipe link share: `MK-SHARE-HTTP`, `MK-SHARE-JSON`, `MK-SHARE-IO`
- Feedback dispatch: `MK-FB-CFG` token missing, `MK-FB-HTTP`

**Local data / SQLite** (`BudgetPlannerService` and partials)

- `MK-DB-INIT`, `MK-DB-CRUD`, `MK-DB-SEARCH`, `MK-DB-CACHE`, `MK-DB-CLEAN`, `MK-DB-SHOP`, `MK-DB-TRANS`

**Images / files**

- `MK-IMG-PICK`, `MK-IMG-PERM`, `MK-IMG-RESIZE`, `MK-IMG-THUMB`, `MK-IMG-READ`

**Backup / restore / onboarding**

- `MK-BKP-EXPORT`, `MK-BKP-IMPORT`, `MK-ONB-IMPORT`

**Recipe file / JSON**

- `MK-RCP-JSON` (`Recipe` steps, `SharedRecipeData`)

**UI / platform** (existing catch sites on pages)

- `MK-UI-SEARCH`, `MK-UI-DETAIL`, `MK-UI-CREATE`, `MK-UI-SETTINGS`, `MK-UI-BOOKMARK`, `MK-UI-SHOP`, `MK-UI-THEME`, `MK-UI-JS` (inset/theme JS bridge)
- `MK-MAIL-NOSUP` no email app, `MK-MAIL-SEND`
- `MK-LIC-READ` license file
- `MK-TR-UI` `UiTranslator` dictionary load
- `MK-EQ-JSON` equipment translations JSON

**Process-wide**

- `MK-UNHANDLED` `AppDomain` / MAUI unhandled, `MK-TASK-UNOBS` unobserved task
- `MK-ALERT-ERR`, `MK-ALERT-LAT`
- `MK-LOG-IO` log file write failed (must not recurse)
- `MK-DEV-INFO` a device-info field was unavailable (DeviceInfoCollector)

### `AppLog.cs`

- File: `Path.Combine(FileSystem.AppDataDirectory, "log.txt")`, rotate to `log.prev.txt` at **256 KB**.
- Line format: `tsUtc | level | code | reqId | installId | svc | phase | attempt | latencyMs | httpStatus | msg`
- `phase`: `before` | `after` | `retry` | `error` | `alert`
- Background queue; `Debug.WriteLine` the same line.
- API: `WriteInfo`, `WriteDebug` (Output window only, never the file), `WriteWarn`, `WriteError`, `WriteBefore`/`WriteAfter`/`WriteRetry` (HTTP), `WriteAlert`, `WriteFatal` (immediate synchronous write for crashes), `FlushAsync`, `ReadRecentText`/`ReadRecentTextAsync` (newest first), `CreateSnapshotAsync` (copy for the email attachment), `RedactUrl`, `NewRequestId`, `BeginScope`, `HookGlobalHandlers`, `GetLogFilePath`/`GetPreviousLogFilePath`.

Hook once at startup ([`MauiProgram.cs`](MobilniKucharka/MauiProgram.cs) / [`App.xaml.cs`](MobilniKucharka/App.xaml.cs)): `AppDomain.CurrentDomain.UnhandledException` and `TaskScheduler.UnobservedTaskException` → `MK-UNHANDLED` / `MK-TASK-UNOBS`.

### `LoggedHttp.cs`

Wrap every `_httpClient.GetAsync` / `SendAsync` / `PostAsync` / `GetStringAsync` (`LoggedHttp.GetAsync`/`PostAsync`/`SendAsync`; `CancellationToken` is the last parameter; an optional `failureCode` is the per-service code used for failing HTTP statuses). Log before and after. One retry on timeout / `HttpRequestException` / `WebException` / `IOException` / 429 / 5xx, but never when `Connectivity` reports no network (airplane mode must log one `MK-NET-UN` line and return fast). Pass `retry: false` for GitHub Contents PUT/DELETE and quota-costing calls (DeepL translate, Spoonacular, OpenFoodFacts upload, feedback send); other 4xx are never retried. Android reports a missing network through several exception types, so unreachable detection walks the whole exception chain. Exceptions are rethrown after logging and marked so `LoggedHttp.LogUnlessHttp` does not log the same failure again; `ReadJsonAsync`/`ReadStringAsync` log `MK-HTTP-0` for empty or non-JSON bodies. Keep Spoonacular quota skip (`MK-SPN-QTA`, no network). Preserve `CancellationToken`.

### `LogAlertMonitor.cs`

Last 5 minutes of completed HTTP calls. Error rate ≥ 50% with ≥ 4 calls → `MK-ALERT-ERR`. p95 latency ≥ 8s with ≥ 4 calls → `MK-ALERT-LAT`. 10-minute cooldown. Regular users: no UI. Developer Mode: non-blocking banner on [`RecipesPage.razor`](MobilniKucharka/Components/Pages/Recipes/RecipesPage.razor) (not `DialogHost`).

## Wire-up: every existing failure path

Replace empty/`catch` that swallows with `AppLog.WriteError(code, ...)` then the same fallback as today (return `null`, skip, show existing dialog). Do not change user-visible behavior except adding the log line.

HTTP files: [`TranslationService.cs`](MobilniKucharka/Translation/TranslationService.cs), [`TheMealDBService.cs`](MobilniKucharka/Services/API/TheMealDBService.cs), [`SpoonacularService.cs`](MobilniKucharka/Services/API/SpoonacularService.cs) (also remove unused `using static Android.App.DownloadManager` if still there), [`NutritionixService.cs`](MobilniKucharka/Services/API/NutritionixService.cs), [`OpenFoodFactsService.cs`](MobilniKucharka/Services/API/OpenFoodFactsService.cs), [`CsuPriceImportService.cs`](MobilniKucharka/Services/API/CsuPriceImportService.cs), [`UpdateCheckService.cs`](MobilniKucharka/Services/API/UpdateCheckService.cs), [`RecipeLinkShareService.cs`](MobilniKucharka/Classes/Recipe/Sharing/RecipeLinkShareService.cs), [`FeedbackDispatchService.cs`](MobilniKucharka/Services/Feedback/FeedbackDispatchService.cs).

Non-HTTP catch sites to code (from the current tree): [`BudgetPlannerService.cs`](MobilniKucharka/Services/Data/BudgetPlannerService.cs) + SearchCache/Translation/Shopping/ProductCleanup partials, [`ImageHelper.cs`](MobilniKucharka/Services/Images/ImageHelper.cs), [`ThumbnailService.cs`](MobilniKucharka/Services/Images/ThumbnailService.cs), [`SharedRecipeData.cs`](MobilniKucharka/Classes/Recipe/Sharing/SharedRecipeData.cs), [`Recipe.cs`](MobilniKucharka/Classes/Recipe/Recipe.cs), [`UiTranslator.cs`](MobilniKucharka/Translation/UI/UiTranslator.cs), [`EquipmentTranslationService.cs`](MobilniKucharka/Translation/Content/EquipmentTranslationService.cs), Recipes/Search/Create/Detail pages, Settings, Onboarding, Bookmarks, Shopping list, License, layouts JS bridges, DialogHost, TapToRename, DeviceInfoCollector inner `catch`.

Do **not** log `TaskCanceledException` on intentional navigation cancel as an error (or use `MK-NET-CANCEL` at debug level only).

## Exportovat data: checkbox picker, zip vs single file

> Requirement: log.txt and every other file that is compressed into the .zip by Exportovat data are selectable. Clicking Exportovat data opens a popup list with checkboxes (like Upravit recepty ve složce) and the user decides what to export. More than one selected file = one .zip; exactly one = that single file alone, delivered to the location the user chooses (share sheet for Exportovat data, save dialog for Uložit zálohu do zařízení).

Today [`OnExportDataClickedAsync`](MobilniKucharka/Components/Pages/Settings/SettingsPage.razor) always calls [`DataBackupService.ExportAsync`](MobilniKucharka/Services/Backup/DataBackupService.cs), which zips **all** of `AppDataDirectory` plus synthetic `preferences_backup.json`, then opens the Share sheet. `log.txt` will live in that folder once logging exists, so a full zip would include it — but the user must be able to **choose**.

### Overlay (same UI as Upravit recepty ve složce)

On **Exportovat data**, do **not** export immediately. Open a `modal-overlay` + `modal-card modal-large` with `modal-checkbox-row` checkboxes, copied from [`BookmarksPage.razor`](MobilniKucharka/Components/Pages/Bookmarks/BookmarksPage.razor) (`_showEditRecipesOverlay`). Not `DialogHost` / `ShowActionSheetAsync` (queued dialogs deadlock; grouped menus are for actions, not multi-select).

- Title: `Tr("Co exportovat")` (or similar).
- List every file `ExportAsync` would include today (`Directory.GetFiles` + same `IsExcludedPath` skip for `.__override__` and hidden tooling folders), **plus** `log.txt` / `log.prev.txt` when they exist, **plus** a virtual row for `preferences_backup.json` (that JSON is not a disk file until zip time).
- Labels: relative path under AppData (e.g. `kucharka.db3`, `log.txt`, photo names), with the file size next to each.
- Order: system files first (db, `preferences_backup.json`, `log.txt`/`log.prev.txt`, other data), then a thin gray separator line, then images (`.jpg/.jpeg/.png/.webp/.gif/.bmp/.heic`).
- Top row "Vybrat vše" replaces the old text button: a checkbox in the same column as the rows, above them. All selected = checked, none = unchecked, partial = indeterminate "-" (set via `window.mkSetIndeterminate`). Clicking it when fully checked clears everything; otherwise it selects everything.
- Order: system files first (db, `preferences_backup.json`, `log.txt`/`log.prev.txt`, other data), then a thin gray separator line, then images (`.jpg/.jpeg/.png/.webp/.gif/.bmp/.heic`).
- Top row "Vybrat vše" replaces the old text button: a checkbox in the same column as the rows, above them. All selected = checked, none = unchecked, partial = indeterminate "-". Clicking it when fully checked clears everything; otherwise it selects everything.
- Default: **all checked** (one extra tap still equals today’s full backup).
- Buttons: `Tr("Zrušit")` (close), `Tr("Exportovat")` (run). Zero checked → in-app alert, stay on overlay.
- Do not use native `<select>`.

**Uložit zálohu do zařízení** uses the **same overlay**, then `FileSaver` as today. Same selection rules. Destination differs by which button opened the overlay:

- Exportovat data → `Share.Default.RequestAsync` (current)
- Uložit zálohu do zařízení → `FileSaver.Default.SaveAsync` (current; this is the explicit “location the user wants” path)

### Zip vs single file

Add `DataBackupService.ExportSelectedAsync(IReadOnlyList<ExportItem> selected, IProgress<double>? progress)` (keep `ExportAsync` as “export all” for any leftover caller, or make it call selected-all).

- **Flush `AppLog`** before copying `log.txt` so the background queue is on disk.
- **1 selected item:** copy/write that one file to CacheDirectory with a stable name (`log.txt`, `kucharka.db3`, or temp `preferences_backup.json` from `PreferencesBackupService.CaptureAsJson()`). Return that path. **No zip.**
- **2+ selected items:** build a zip of only those entries (same zip-slip-safe relative paths as today; prefs as zip entry `preferences_backup.json`). Return the zip path.
- Locked file skip stays, but log `MK-BKP-EXPORT` with the path.
- **Restore (`ImportAsync`) skips `log.txt` and `log.prev.txt` entries**, so restoring a full backup never overwrites the current device log.

Import (**Načíst data ze zálohy**) stays **zip-only**. A lone `log.txt` or `kucharka.db3` is for sharing/debugging, not a full restore. Do not teach `ImportAsync` to ingest a bare log file.

### Copy / legal

Update the Settings helper line under Záloha dat so it is no longer “always one zip of everything”. Privacy Policy already covers backups; mention that an exported `log.txt` contains diagnostic lines (same contents as a bug report log).

Update [`LegalContent.cs`](MobilniKucharka/Classes/Legal/LegalContent.cs) Privacy Policy bug/idea bullet: reports include technical device details (model, Android version, screen size, WebView version, network type, no unique device identifiers) and a recent diagnostic log kept on the device (timestamps, error codes, an anonymous random installation id, names of the online services contacted, request addresses with keys and passwords removed - they can contain search terms the user typed - and short error messages). The Overview section also says that an exported log contains the same kind of lines and that the user chooses exactly which files to export. No hardware IDs, no API keys. Legal text stays English, never `Tr()`/DeepL.

Update [`LegalContent.cs`](MobilniKucharka/Classes/Legal/LegalContent.cs) Privacy Policy bug/idea bullet: reports include a recent local diagnostic log (timestamps, anonymous install id, error codes, redacted URLs, truncated query text). No hardware IDs, no API keys. Legal text stays English, never `Tr()`/DeepL.

## Visual Studio Error List: 0 errors, 0 warnings, 0 messages

- Match each file’s namespace style.
- Do not convert instance API clients to `static` (CS0176 cascade). New helpers that touch no instance state **are** `static` (CA1822).
- No unused usings/fields; `catch (Exception ex)` must use `ex` in the log line.
- No `async void`. No `.GetAwaiter().GetResult()` on the log writer.
- Public types inside a namespace (CA1050).
- No `ILogger<T>` at call sites (avoids CA1848).
- `.editorconfig` turns IDE0130 (namespace vs folder) off on purpose.
- `CancellationToken` is the last parameter of public async methods (CA1068); use `Windows[0]`-style indexing instead of `FirstOrDefault()` on indexable collections (CA1826).
- `dotnet build -f net10.0-android` clean, then VS Error List empty.

## Build order (step by step)

1. **core-logger** (done) - AppErrorCodes, AppLog, LoggedHttp, LogAlertMonitor, global hooks. Done = build clean and a `session start` line in the VS Output window.
2. **wire-failures** (done) - 2a: HTTP services through LoggedHttp (done); 2b-1: services/data catches (done); 2b-2: pages, layouts, components (done); `DataBackupService`/`PreferencesBackupService` and the Export buttons are coded in step 4.
3. **feedback-send** (done) - logText in client_payload (newest lines first, fitted to the ~10 KB payload), workflow body, manual email fallback with attachment, UI disclosure, LegalContent privacy update.
4. **export-picker** (done) - Exportovat data / Uložit zálohu popup, ExportSelectedAsync, restore skips log files, backup catches coded.
5. **dev-banner** (done) - Developer-mode strip (`DevLogStrip`, in MainLayout/OnboardingLayout/ModalEntry): 2 newest ERROR/ALERT lines above the header, tap = fullscreen log read from log.txt + log.prev.txt (WARN toggle, copy, hide old); toggled live through `DevMode`.
6. **clean-build** (done) - 0 errors / 0 warnings / 0 messages after steps 1-5. All six steps are complete.

## Out of scope

- Remote crash analytics / Sentry
- User-facing alerts for non-dev users
- Adding LLM providers
- Pointing `DispatchUrl` at the main `MobilniKucharka` repo
- Workflow *generating* logs (it only forwards `logText`)
