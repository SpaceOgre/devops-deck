# Rate limits: being slowed down

What the app does when Azure DevOps holds the user's requests back, or refuses them for their number. How the waits of
the lists work is in [Sync](platform.md#sync), the retries in [Errors](platform.md#errors).

## Slowed down

Azure DevOps holds a user's requests back before it refuses any, and says how long in `X-RateLimit-Delay` (seconds, with
decimals). `AdoRateLimitStatus.Delay` has it. `AdoHttpOptions.OnRateLimit` is called with every answer that has a
rate-limit header or is a 429, retried ones too. An answer with only the delay does **not** replace `LastRateLimit`: it
says nothing about what is left or how long to wait, and would end a `Retry-After` that `AvatarSource` still keeps. The
phone app sets no `OnRateLimit`.

The desktop app's `Shared/Connection/Slowdown` (`AppServices.Slowdown`) gets them. It sends nothing and changes no wait.

- **Log** (area `ratelimit`): a line when requests begin to be held back (this one's delay, limit, remaining); while it
  goes on at most one a minute, with how many since the line before, the longest and the total; one with the totals when
  none has been for five minutes (`Slowdown.Quiet`). One line for each 429, or 503 with `Retry-After`, with the wait asked
  for. The lines say how many requests the app sent in the last five minutes (`AdoRequestCount`, counted in the
  transport, retries too; not in the window). Never `X-RateLimit-Resource`: it is free text of the service.
- **The window**: `IsSlowed` while a request was held back one second or more (`Noticeable`) or refused in the last five
  minutes, or for as long as a longer `Retry-After`, an hour at most. The footer says it, left of Ctrl+K, with a tooltip that says what it means: no toast, no dialog, no
  focus. It gives way after every key and trims, never goes. The window sets it (`PaneFooter.SetSlowdown`), so every
  footer has it, the main area's too; Settings shows its footer for it also with nothing beside. The Connect page has no
  footer and does not say it.
  A change of connection leaves it until it runs out.

`fixtures/slowed-down` answers with the headers ([running](running-and-screenshots.md#another-teams-fixtures)). What must
change together: a header read: `AdoHttp.RecordRateLimit`, `AdoRateLimitStatus`, `RateLimitTests`; a rule or a line:
`Slowdown`, `SlowdownTests`, `LogSafetyTests`; the line's place: `PaneFooter`'s theme, `SlowdownWindowTests`,
`SettingsViewModel.ShowsFooter`.

## What is assumed

[Rate and usage limits](https://learn.microsoft.com/en-us/azure/devops/integrate/concepts/rate-limits) documents
`X-RateLimit-Delay`, seconds with decimals, on a request that was delayed. **Nothing here is tried against Azure
DevOps**: no real answer with the header has been seen, so neither is when it comes, with which other headers, nor
whether only on a successful answer. The app reads 0 to 3600.
