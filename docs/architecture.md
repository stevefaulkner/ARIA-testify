# Architecture

## Event path

1. A browser or native application raises a Windows UI Automation `LiveRegionChanged` or `Notification` event.
2. An isolated child process receives the event through a single MTA listener thread.
3. The worker snapshots the message, live setting, notification metadata, UIA source and process, then sends the record to the desktop process.
4. `InputHookService` in the desktop process supplies the most recent keyboard or pointer action as fallback context.
5. The record waits briefly for browser-side enrichment.
6. If a matching browser observation exists, `BrowserCorrelationService` adds exact DOM method, source, URL, event and trigger target. When UIA exposed no live-region text, it also substitutes the observation's added/updated DOM text and records that provenance.
7. The completed record is inserted into the WPF list and can be exported.

## Browser enrichment path

1. `page-observer.js` runs in the page's main JavaScript world.
2. It observes mutations inside explicit and implicit live regions and wraps `ariaNotify()` when the browser exposes it.
3. It records recent page events in the capture phase.
4. A serialized `window.postMessage` channel transfers observation data to the isolated content script.
5. The service worker forwards the observation to `AriaTestify.BrowserBridge` using Chrome/Edge native messaging.
6. The bridge writes newline-delimited JSON to the desktop app's local named pipe.
7. A browser observation is used only when it correlates with an actual UIA event.

## Correlation

Candidates must be within five seconds of the UIA event. Records with normal UIA text wait briefly for enrichment; live-region records with missing UIA text poll for up to 1.5 seconds so first-use native-host latency is less likely to leave the placeholder unresolved. The score favours:

- matching event families: live mutation to UIA live-region event, or `ariaNotify()` to UIA notification event;
- exact or containing message text;
- token similarity between the UIA message and changed-region text;
- availability of browser-observed DOM text when the UIA live-region message is missing;
- shortest time delta where scores are equal.

Unmatched browser observations expire after twenty seconds and are never displayed as announcements.

## Isolated UI Automation workers

The desktop process starts one child process for `LiveRegionChangedEvent` and one for `NotificationEvent`. Each child owns a single MTA subscription and removes that subscription on the same thread. JSON Lines over redirected standard output carries readiness, errors, and announcement records to the desktop process. Redirected standard input is used for graceful shutdown. Registration has no fixed failure deadline: a slow listener remains in a **Starting** state, while the other listener can become available independently. Turning monitoring off terminates a blocked worker process.
