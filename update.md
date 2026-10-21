# CODEX ADDENDUM — AUTHENTICATION, CAPTCHA & RELIABLE BULK DOWNLOAD

## OBJECTIVE

Upgrade VN E-Invoice Manager (.NET 10 WPF) with production-grade session management, supported CAPTCHA handling, resilient HTTP requests and persistent batch downloads.

The software serves accounting agencies managing multiple companies and thousands of electronic invoices.

**Primary requirements:**
- Minimize unnecessary login prompts.
- Recover automatically from transient failures.
- Never mix sessions across companies.
- Never lose completed downloads.
- Never silently skip an invoice.
- Provide precise progress and failure information.
- Respect portal authentication and rate-limiting controls.

Implement the services, integrate them into the existing WPF InvoiceWorkspace and create tests. Do not stop after designing interfaces.

---

## 1. SMART AUTHENTICATION & SESSION MANAGER

Create:

- `IAuthenticationService`
- `ISessionManager`
- `SessionManager`
- `AuthenticationCoordinator`
- `SessionState`

A session must be scoped by:

`AccountId + PortalId`

Do not maintain a single global authentication token for all companies.

Session states:

- Disconnected
- Authenticating
- Authenticated
- Refreshing
- HumanVerificationRequired
- Expired
- Failed

### Session Lifecycle

Before every authenticated operation:

1. Obtain the correct account session.
2. Check whether the session is still usable.
3. Refresh proactively only when supported and expiry information is reliable.
4. Attach authorization credentials to that specific HTTP request.
5. Send the request.
6. Handle authentication errors centrally.

When HTTP 401 occurs:

1. Verify the failed request used the current token.
2. If another task already refreshed the token, reuse the newer token.
3. Otherwise acquire a per-account authentication lock.
4. Attempt the portal-supported token refresh mechanism, if available.
5. If no refresh mechanism exists, attempt only an authorized reauthentication flow.
6. If a new CAPTCHA or other interactive challenge is required, pause affected work and request user verification.
7. After successful authentication, retry the original safe request once.
8. If authentication still fails, stop retrying that request and report the issue.

Use `SemaphoreSlim` or an equivalent async synchronization primitive to prevent simultaneous refresh attempts for the same account.

Do not use global locking across all companies.

Do not assume every token is JWT.

Do not hardcode token lifetime to 15 or 30 minutes.

Do not invent a refresh endpoint or assume refresh tokens exist.

### Security

- Never log passwords, cookies or Bearer tokens.
- Protect stored credentials with Windows DPAPI.
- Keep runtime session secrets in memory where practical.
- Do not copy session tokens to SQLite jobs.
- Avoid global `HttpClient.DefaultRequestHeaders.Authorization` for multi-account usage.
- Isolate cookies and authorization by account and portal.
- Dispose or invalidate sessions securely on logout.

---

## 2. CAPTCHA HANDLING

Create:

- `ICaptchaChallengeProvider`
- `ICaptchaVerificationService`
- `CaptchaChallenge`
- `CaptchaVerificationResult`
- `ManualCaptchaVerificationService`
- `CaptchaDialog.xaml`
- `CaptchaDialogViewModel`

### Supported Workflow

1. Request a challenge using a verified portal integration.
2. Display the CAPTCHA image in WPF.
3. Let the authorized user enter the solution.
4. Submit the solution through the supported authentication flow.
5. Preserve the authenticated session.
6. Avoid unnecessary reauthentication until the session actually requires it.

Implement a CAPTCHA handler abstraction so a provider-approved automated verification service can be integrated later, but do not implement unapproved challenge bypassing.

Do not use proxy rotation, stealth automation, security challenge disabling or undocumented CAPTCHA bypass techniques.

### CAPTCHA Error Handling

Handle:
- Incorrect solution.
- Expired challenge.
- Network timeout.
- Challenge fetch failure.
- Missing or invalid challenge key.
- Provider unavailable.
- User cancellation.

On incorrect CAPTCHA, display a new challenge if required.

Do not send unlimited guesses.

Never log or persist CAPTCHA image content or user solutions unnecessarily.

### Session Restoration

When a download batch requires interactive verification:

- Pause affected company jobs.
- Preserve completed files.
- Show a verification dialog.
- Resume remaining jobs after successful authentication.

Other company jobs must remain unaffected.

---

## 3. ADAPTIVE REQUEST RATE LIMITING

Create:

`IRequestRateLimiter`

`AdaptiveRequestRateLimiter`

The limiter must be shared by all relevant requests to the same provider to prevent independent modules from collectively overloading it.

Start with:

- Minimum configurable interval: 300ms.
- Default concurrency: 1 per portal/account.
- Conservative global concurrency.
- Configurable rate limits.
- Optional additional delay and jitter.

The 300ms interval is an initial pacing value, not a guarantee of compliance with provider limits.

Respect:
- HTTP 429.
- `Retry-After`.
- Explicit provider quotas.
- Service-unavailable responses.
- CancellationToken.

When repeated rate-limit responses occur:
- Reduce request frequency.
- Delay queued requests.
- Display throttled status.
- Recover gradually only after successful responses.

Do not implement aggressive rate-limit evasion.

---

## 4. HTTP RETRY POLICY

Use a supported .NET resilience library or a carefully tested equivalent.

Create:

`HttpRetryPolicy`

Retry transient conditions:

- HTTP 408
- HTTP 500, when appropriate for the operation
- HTTP 502
- HTTP 503
- HTTP 504
- Network failures
- Request timeouts not caused by user cancellation

Default retry policy:

- Maximum 3 retries after the initial attempt.
- Exponential backoff: approximately 2s, 4s and 8s.
- Add random jitter.
- Respect the server's Retry-After guidance.
- Support CancellationToken.

Do not blindly retry:
- HTTP 400
- HTTP 401
- HTTP 403
- Invalid credentials
- Invalid CAPTCHA
- Non-idempotent operations without an explicit safety strategy

Authentication recovery must be handled separately from transient HTTP retries.

Distinguish a real request timeout from a user-requested cancellation.

When all retries fail:
- Mark only that invoice as Failed.
- Persist the sanitized error.
- Continue with the remaining invoices.
- Allow explicit retry of failed invoices.

---

## 5. PERSISTENT DOWNLOAD QUEUE

Create:

- `IBatchDownloadService`
- `BatchDownloadService`
- `DownloadQueueRepository`
- `DownloadJob`
- `DownloadJobItem`
- `DownloadProgress`
- `DownloadWorker`

### Download Queue

Every invoice must have a stable identity associated with its company and invoice direction.

Never use only the invoice number as the unique identifier.

Store:
- AccountId.
- Invoice identity.
- Direction.
- JobId.
- Status.
- Attempt count.
- File path.
- SHA-256.
- Error code.
- UpdatedAt.

Queue statuses:

- Pending
- Downloading
- Completed
- SkippedExisting
- RetryPending
- AwaitingAuthentication
- Failed
- Cancelled

### Reliable File Saving

1. Create temporary file.
2. Download XML bytes.
3. Validate HTTP response.
4. Reject login pages or error HTML returned instead of XML.
5. Check XML well-formedness with secure parser settings.
6. Compute SHA-256.
7. Flush file.
8. Atomically move to final destination when possible.
9. Save success status in SQLite.

Never mark success simply because HTTP returned 200.

Avoid overwriting valid existing documents.

On application restart, reconcile files and SQLite state.

A file already verified as complete must not be downloaded again unnecessarily.

### Crash Recovery

When restarting:

- Find incomplete jobs.
- Reconcile interrupted Downloading items.
- Preserve completed items.
- Requeue eligible unfinished items.
- Request authentication again when necessary.
- Provide Resume and Retry Failed actions.

A crash must not cause completed files to disappear or duplicate.

---

## 6. WPF PROGRESS & ERROR EXPERIENCE

Create a collapsible download panel inside InvoiceWorkspace.

Display:

- Total queued.
- Downloaded.
- Already existing.
- Currently downloading.
- Failed.
- Remaining.
- Current invoice.
- Progress percentage.
- Elapsed time.
- Estimated remaining time only when sufficient data exists.

Commands:

- Start.
- Pause.
- Resume.
- Cancel.
- Retry Failed.
- Open Folder.
- Export Error Report.

Use Dispatcher-safe data binding and IProgress.

Never update WPF UI directly from background worker threads.

The application must remain responsive throughout the batch.

### Error Categories

Classify errors into:

- AuthenticationRequired
- CaptchaRequired
- RateLimited
- NetworkTimeout
- ServerUnavailable
- InvoiceNotFound
- InvalidXml
- DiskWriteFailed
- PermissionDenied
- Unknown

User-facing messages must be Vietnamese and actionable.

Avoid showing raw stack traces to users.

Provide a detailed sanitized diagnostic log for technical support.

---

## 7. CONNECTION HEALTH & CIRCUIT BREAKER

Add a circuit breaker to prevent repeated requests when the portal is persistently unavailable.

When configured transient failure thresholds are reached:

- Stop sending new requests temporarily.
- Mark the provider connection as Degraded/Unavailable.
- Keep queue items pending.
- Display an appropriate warning.
- Probe recovery conservatively.
- Resume when connectivity returns.

Do not treat invalid credentials as a server outage.

Do not clear authenticated sessions unnecessarily after an unrelated network error.

---

## 8. DOWNLOAD INTEGRITY & RECONCILIATION

After each batch:

- Total requested = Completed + SkippedExisting + Failed + Cancelled + Pending, accounting for any remaining states.
- Verify successful entries have corresponding valid saved files.
- Ensure company association is correct.
- Report partial completion honestly.
- Allow CSV export of all failures.
- Preserve XML source and file hash.
- Never silently omit an invoice.

If the portal reports an unknown total, do not claim the batch is complete until enumeration is verified.

Ensure paginated searches reach the end of the result set using the portal-supported pagination mechanism.

Detect duplicate or inconsistent pages.

---

## 9. TESTING REQUIREMENTS

Add automated tests:

1. Expired session with supported refresh.
2. Concurrent 401 responses cause only one refresh.
3. Expired session requiring CAPTCHA pauses work.
4. Successful verification resumes the queue.
5. Failed authentication does not loop infinitely.
6. Session of company A never leaks to B.
7. 502 fails twice then succeeds.
8. Timeout exhausts retry budget.
9. HTTP 429 respects Retry-After.
10. User cancellation does not trigger retries.
11. One failed invoice does not stop the batch.
12. Completed XML is not downloaded twice.
13. Corrupt XML is rejected.
14. HTML login response is rejected as XML.
15. Application restart restores unfinished jobs.
16. Circuit breaker stops repeated transient failures.
17. Valid output path remains inside configured storage root.
18. XML output preserves original document bytes.

Tests must use local fake HTTP handlers or test-only adapters.

Do not simulate successful production tax-portal integrations.

---

## 10. ACCEPTANCE CRITERIA

### Scenario A: 1,000 Invoices

Given a verified, authorized portal adapter and 1,000 invoices:

- Search obtains the complete result set.
- Queue contains 1,000 unique identities.
- User can download all.
- Progress updates correctly.
- Individual failures are isolated.
- Final status reconciles every item.

### Scenario B: Session Expires

During a batch:
- Server returns 401.
- Software tries a supported session refresh.
- If refresh succeeds, the current request is retried safely.
- If interactive CAPTCHA is required, queue pauses.
- User completes verification.
- Download resumes at the unfinished item.
- Previously downloaded XML is preserved.

### Scenario C: Server Temporarily Unavailable

During a batch:
- Server returns 502/503.
- The retry policy backs off.
- Exhausted requests become Failed.
- Other eligible invoices continue unless the circuit breaker opens.
- Failed invoices can be retried later.

### Scenario D: Computer or Application Restart

During a batch:
- Some files are already downloaded.
- Application terminates unexpectedly.
- User restarts the application.
- Download history remains visible.
- Completed XML files are verified and preserved.
- Unfinished files can resume without restarting the entire batch.

---

## EXECUTION RULES

1. Audit existing Core and WPF code.
2. Reuse current HttpService and IInvoicePortalAdapter.
3. Implement authentication coordinator.
4. Implement supported CAPTCHA UI.
5. Implement rate limiter and retry policy.
6. Implement SQLite-backed download queue.
7. Integrate queue progress into InvoiceWorkspace.
8. Implement tests.
9. Build and run tests on Windows with .NET 10.
10. Fix compile, runtime and test failures.

Do not declare features complete until verified.

If portal authentication or CAPTCHA contracts are undocumented or unverified, implement the interfaces, UI, offline workflows and tests, then report exactly which integration information is missing.

**Do not stop after generating classes. Deliver an integrated, tested WPF implementation.**