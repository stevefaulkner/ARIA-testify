# Browser companion

Extension ID: `eejpigfhlmimbmfhflgimdmkdpphcffl`

The companion enriches actual Windows UI Automation events with browser-side details:

- explicit `aria-live` and its politeness value;
- implicit live-region roles: `alert`, `log`, `marquee`, `status`, and `timer`;
- HTML `<output>` and its implicit `status` role;
- `Document.ariaNotify()` or `Element.ariaNotify()` calls, when the API exists;
- the DOM source selector and start tag;
- the most recent page event and its target, when one exists.

The extension does not create rows by itself. Its observations are correlated with UIA live-region or notification events captured by the desktop app.

## Load in Chrome

1. Run `Install-BrowserCompanion.ps1` from the built package.
2. Open `chrome://extensions`.
3. Enable **Developer mode**.
4. Select **Load unpacked**.
5. Select the `BrowserExtension` folder from the built package.
6. Restart Chrome.

## Load in Microsoft Edge

1. Run `Install-BrowserCompanion.ps1` from the built package.
2. Open `edge://extensions`.
3. Enable **Developer mode**.
4. Select **Load unpacked**.
5. Select the `BrowserExtension` folder from the built package.
6. Restart Edge.

The manifest contains a fixed public key so that an unpacked installation retains the extension ID expected by the native-host manifest.

## Reloading or updating the extension

After selecting **Reload** on the browser extensions page, updating the unpacked extension, disabling and enabling it, or removing and reinstalling it, reload any already-open page being tested.

A content script that was injected before the extension changed belongs to the old extension context. Version 0.2.10 detects that invalid context, stops its stale page relay and prevents `Extension context invalidated` from becoming an uncaught page-console error. Reloading the tested page injects the current content script and resumes browser enrichment.


## Connection diagnostics

Version 0.2.10 replaces the previous cross-world `CustomEvent.detail` object relay with a serialized `window.postMessage` channel. Chrome runs the page observer in the page's MAIN world and the extension relay in an ISOLATED world, so the serialized channel avoids relying on JavaScript object identity across those environments.

After reloading the extension and the tested page, select the extension toolbar button. The popup reports:

- whether a content script or page observer contacted the service worker;
- the last page URL;
- whether the native host delivered the message to the desktop app;
- the native-host error when delivery failed.

The badge reads `OK` after successful desktop delivery, `APP` when the native host ran but the desktop app pipe was unavailable, and `!` for native-host registration or launch errors.

## Native host not found

`Specified native messaging host not found` means the extension has reached its service worker but Windows native-host registration is missing or unavailable to the browser. Run `Install-BrowserCompanion.ps1` from the built package, then run `Test-BrowserCompanion.ps1`. Close all browser windows before retesting. Version 0.2.10 registers and verifies both current-user Windows registry views on 64-bit Windows and reports when enterprise policy disables user-level native hosts.

## UIA text fallback

For each live-region mutation, the companion sends both the changed-text summary and the current full region text. The desktop app uses the changed-text summary only when Windows UI Automation raised a matching live-region event but exposed no message. If the changed-text summary is empty, the current region text is used and labelled separately. Browser observations never create announcement rows by themselves.

