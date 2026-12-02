# Quality review (Phase 2, Task 5)

## Responsive layout (T5-03)
`ResponsiveBrowserTests` opens every player page at 360×780 (English and Arabic) and 1280×800 (Arabic) with 40-character names, an unbroken name, a long statement and long errors, and fails if the page scrolls sideways.

## Accessibility (T5-04)
- `AccessibilityBrowserTests` signs in, readies, starts, questions and accuses with the keyboard only and checks the focus outline at each step.
- The same class runs axe (WCAG 2.1 A and AA, colour contrast included) on the core pages in English and Arabic.
- The hub status and a hidden announcer (`Round 1: Questioning`) are polite live regions.

## Coverage (T5-05)
CI fails when line coverage of the `LastClue.Application` assembly drops below 70% (93% today). Test assemblies are excluded by coverlet; Web, Infrastructure and Workers are reported but not gated.

## Security (T5-06)
| Area | Check |
| --- | --- |
| Secrets | `git grep` finds no keys or passwords; only placeholders in docs and CI. Production values live in App Service settings and the GitHub secret. |
| Transport | HTTPS redirect and HSTS outside Development, `--https-only` on App Service, auth and antiforgery cookies `Secure`, `HttpOnly`, `SameSite=Lax`. |
| Hidden data | `GameStateDtoTests` cover every audience; `No_audience_receives_another_players_secrets_over_rest_or_events` checks private scripts, unreleased clues and the solution over REST and the outbox. |
| AI prompt | `ICaseProvider` receives only language and player count (`SemanticKernelGeminiProviderTests`). |
| Logs | `ApiLoggingTests` and `ConfigurationTests` keep passwords, tokens and connection strings out of logs. |
| XSS | Razor encodes output; scripts write with `textContent` (no `innerHTML` or `Html.Raw`). |
| SQL injection | EF Core parameters; the only raw SQL is a constant lock statement. |
| CSRF | Global antiforgery on forms and the `X-CSRF-TOKEN` header on API calls; the hub checks the Origin. |
