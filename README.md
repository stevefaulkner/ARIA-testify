# ARIA Testify Live Monitor

ARIA Testify Live Monitor is a free open source Windows desktop application for recording accessibility announcements exposed through Windows UI Automation.

[ARIA Testify exe.zip 93.5 MB](https://github.com/stevefaulkner/ARIA-testify/actions/runs/30641918283/artifacts/8797809426)

It listens for:

- UIA `LiveRegionChanged` events, normally used for `aria-live` and roles with implicit live-region semantics;
- UIA `Notification` events, which supporting Windows browsers can use for `ariaNotify()`;
- recent global keyboard and pointer input, used as a fallback trigger correlation.

An optional Chrome or Microsoft Edge companion enriches a captured platform event with the exact browser-side method, DOM source, selector, page URL, initiating DOM event, and trigger element. Browser observations do not create list entries on their own: a matching UIA event is required.

## What each row contains

- timestamp;
- exposed message, or correlated added/updated DOM text when the UI Automation provider exposes no message;
- message source, identifying whether the displayed text came from UI Automation or the browser companion;
- UIA event type;
- method, such as explicit `aria-live`, implicit `role=status`, HTML `<output>`, or `Element.ariaNotify()`;
- politeness or notification priority when available;
- UIA source element and process;
- DOM source and selector when browser enrichment succeeds;
- initiating DOM event and target when one was recently observed;
- UIA notification kind, processing mode, and activity ID;
- attribution confidence and limitations.

The list can be filtered and exported to CSV or JSON.

## Requirements

For running the compiled package:

- Windows 10 or Windows 11;
- no separately installed .NET runtime is required because the release is self-contained.

For building from source:

- Windows 10 or Windows 11;
- .NET 8 SDK;
- PowerShell 5.1 or later;
- Visual Studio 2022 is optional.

## Build

From PowerShell in the repository root:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\scripts\Build.ps1 -Runtime win-x64
```

A normal build does not modify the Windows registry. To build and immediately register the current-user native host for Chrome and Edge, use:

```powershell
.\scripts\Build.ps1 -Runtime win-x64 -InstallBrowserCompanion
```

For Windows on ARM:

```powershell
.\scripts\Build.ps1 -Runtime win-arm64
```

The script creates a self-contained ZIP in `dist`.

A manual-run GitHub Actions workflow is also included. Run **Build Windows package** from the repository's Actions tab and download the resulting artifact.

## Install and run

1. Extract the built ZIP.
2. Run `App\ARIA Testify Live Monitor.exe`.
3. Monitoring starts automatically. Use the **Monitoring** switch, **Monitor > Stop**, or **Shift+F5** to pause it.
4. Exercise a page or application that raises live-region or notification events.
5. Select a row to inspect its platform source, DOM source, trigger and notification metadata.

The desktop listener works without the browser companion. In this mode it records the actual UIA event and message, but the method remains `UIA live region` or `UIA notification` because UIA does not expose the originating DOM or JavaScript call.

When a UIA live-region event is raised but its provider exposes no text, the app initially receives `[No text exposed by the UI Automation provider]`. The app waits up to 1.5 seconds for a matching browser observation and, when one is available, replaces that placeholder with the text added or updated by the DOM mutation. The details pane and exports identify the message source as browser-derived. If the changed-text summary is empty, the app uses the current full live-region text and labels that fallback separately. A DOM mutation never creates a row without a matching UIA event.

## Install the Chrome or Edge companion

From the extracted package:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\Install-BrowserCompanion.ps1
```

Then load the `BrowserExtension` folder as an unpacked extension:

- Chrome: open `chrome://extensions`, enable Developer mode, then select **Load unpacked**.
- Edge: open `edge://extensions`, enable Developer mode, then select **Load unpacked**.

Restart the browser. The app's status bar changes to **Browser companion: activity received** after the first observed live-region mutation or `ariaNotify()` call reaches the local bridge.

To register only one browser:

```powershell
.\Install-BrowserCompanion.ps1 -Browser Chrome
.\Install-BrowserCompanion.ps1 -Browser Edge
```

To remove the native-host registration:

```powershell
.\Uninstall-BrowserCompanion.ps1
```

Remove the unpacked extension separately from the browser's extensions page.

## Test page

The companion is not normally injected into `file:` URLs. Serve the included test page locally:

```powershell
.\Start-TestServer.ps1
```

Open `http://localhost:8765/live-regions.html`, then activate the controls while the desktop app is monitoring.

The test page now reports whether the MAIN-world page observer and ISOLATED-world extension relay were both injected. The desktop status bar changes as soon as the startup handshake reaches the app; it no longer waits for the first live-region mutation.

Select the browser extension toolbar button for connection diagnostics. Its popup distinguishes page injection, native-host launch, and desktop-pipe delivery. The extension badge reads `OK` after the desktop app accepts a message, `APP` when the native host cannot reach the running app, and `!` when the native host cannot start.

You can also run:

```powershell
.\Test-BrowserCompanion.ps1
```

This validates both 32-bit and 64-bit current-user registry views, the native-host manifest, allowed extension origin, bridge executable path, and whether enterprise policy disables user-level native hosts. Use **Help > Browser companion diagnostics** in the desktop app to inspect its last startup handshake and browser observation.

### “Specified native messaging host not found”

This means page injection and the extension service worker are working, but the native host has not been registered where the browser can find it. From the extracted built package, run:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\Install-BrowserCompanion.ps1 -Browser Both
.\Test-BrowserCompanion.ps1 -Browser Both
```

Close every Chrome and Edge window after registration, reopen the browser, reload the unpacked extension, and reload the test page. The installer writes and verifies the host entry in both Windows registry views on 64-bit Windows. If the test script reports that `NativeMessagingUserLevelHosts` is disabled, an administrator must install the same manifest under `HKEY_LOCAL_MACHINE` or change the browser policy.

## Keyboard commands

- `F5`: start monitoring;
- `Shift+F5`: stop monitoring;
- `Ctrl+L`: clear the list;
- `Ctrl+Shift+C`: export CSV;
- `Ctrl+Shift+J`: export JSON;
- `Ctrl+Shift+M`: turn compact mode on or off;
- `Ctrl+D`: show or hide the selected-announcement details pane;
- `Ctrl+Shift+T`: turn always on top on or off.

## Interface controls

The toolbar uses a switch for the persistent monitoring state. The switch exposes its checked state through the WPF Toggle pattern and includes visible **On** and **Off** text. Commands that perform a single action, such as clearing or exporting the list, remain buttons or menu items.

The **View** menu includes:

- **Compact mode**, which reduces spacing and the minimum window size, narrows the filter controls, hides the details pane, and removes the secondary browser-companion status item;
- **Details pane**, which independently shows or hides the selected record's full details, including while compact mode is active;
- **Always on top**, which keeps the monitor above the application or browser being tested.

These are checkable Windows menu items, so their state is exposed using the standard menu-item Toggle pattern. View preferences are stored locally at:

```text
%LOCALAPPDATA%\ARIA Testify\Live Monitor\settings.json
```

## Windows platform accessibility

The desktop interface is implemented with native WPF controls and exposes its structure and states through Windows UI Automation. Version 0.2.10 includes the following platform-accessibility behaviour:

- logical keyboard navigation and standard menu access keys;
- programmatic names and help text for the monitoring switch, filters, announcement list, status information, splitter and detail fields;
- visible keyboard focus, including a non-colour **On** or **Off** label on the monitoring switch;
- native Toggle patterns for the monitoring switch and checkable View menu items;
- labels associated with their form fields, including all read-only detail fields;
- polite UI Automation live status for monitoring-state changes;
- Windows system colours and dynamic high-contrast resources rather than a fixed application palette;
- Windows system message font resources, allowing platform font-setting changes to be reflected by the interface;
- per-monitor V2 DPI awareness and device-independent WPF layout for Windows display scaling;
- re-layout when Windows system parameters such as colours, fonts or high-contrast settings change;
- no administrator or UIAccess privilege requirement;
- no essential information conveyed only by colour;
- compact mode that preserves menu access to all hidden information and moves focus back to the announcement list before hiding a focused details pane.

The interface should still be tested with the assistive technology and Windows configuration used by the intended audience. Suggested checks include Narrator, NVDA or JAWS navigation; Windows High Contrast themes; 200% and 400% display scaling; Windows text-size changes; keyboard-only operation; and Accessibility Insights for Windows or Inspect for UI Automation names, roles, states and patterns.

## Startup diagnostics

The monitor now starts each capability independently. A blocked global keyboard/pointer hook no longer prevents UIA monitoring, and a failure to subscribe to one UIA event type no longer disables the other event type.

The status bar reports reduced capability. Use **Help > Monitoring diagnostics** to see whether the live-region listener, notification listener, and Windows input correlation are available. Detailed failures are written to:

```text
%LOCALAPPDATA%\ARIA Testify\Live Monitor\live-monitor.log
```

If monitoring cannot start at all, copy the contents of that log when reporting the problem.

## Important interpretation limits

A captured UIA event shows that the browser or application exposed a platform accessibility event. It does not prove that every screen reader announced the message: assistive technology can apply its own settings, queueing, interruption and suppression behaviour.

Without the browser companion, UIA cannot distinguish an explicit `aria-live` attribute from an implicit live role or HTML `<output>`. A UIA notification event is not proof of `ariaNotify()` because native software can raise the same platform event.

With the companion, method and DOM-source attribution is based on a time-and-message correlation between a browser observation and the actual UIA event. The initiating event is exact when captured in the page; otherwise the app shows recent Windows input as an inference or leaves the trigger empty for programmatic changes.

`ariaNotify()` remains an evolving API and can be absent or disabled in a browser. The test page and companion feature-detect it.

## Privacy and security

The desktop app processes UIA events and recent input locally. The companion observes live-region mutations and `ariaNotify()` calls on pages to which it has site access, and sends those observations through a local native-messaging host and named pipe. It makes no network requests and stores nothing unless you export the list.

Because the companion needs to inspect live regions across tested sites, its unpacked manifest requests access to all URLs. Disable or remove it when it is not needed, and do not use it on sensitive sites unless that inspection is intended.

## Project layout

- `src/AriaTestify.LiveMonitor`: WPF desktop app;
- `src/AriaTestify.BrowserBridge`: Chrome/Edge native-messaging bridge;
- `src/AriaTestify.Core`: shared event models and pipe name;
- `browser-extension`: Manifest V3 companion;
- `test-pages`: live-region and `ariaNotify()` test page;
- `scripts`: build, installation and test-server scripts.

## Technical references

- Microsoft UI Automation live-region and notification event documentation;
- WAI-ARIA live-region roles and properties;
- HTML Accessibility API Mappings for `<output>`;
- ARIA Notify explainer;
- Chrome and Microsoft Edge native messaging documentation.

## UI Automation listener isolation

Version 0.2.10 runs the live-region and notification subscriptions in two isolated child processes. Worker startup resolves framework-dependent assemblies from `AppContext.BaseDirectory`, which also avoids relying on `Assembly.Location` in single-file deployments. Windows UI Automation event registration is a synchronous COM operation and a faulty or unresponsive provider can block that operation. Isolation means:

- the main WPF interface remains responsive while listeners start;
- a blocked live-region listener does not prevent notification monitoring;
- a blocked notification listener does not prevent live-region monitoring;
- a slow listener remains in a visible **Starting** state instead of causing a false startup failure;
- the other event type can become available while one listener is still starting;
- stopping monitoring terminates any listener that cannot register or unregister cleanly;
- **Help > Monitoring diagnostics** reports each listener separately.

The child processes are instances of the same published application executable. Do not rename or remove files from the published `App` directory individually.

## Browser-extension reloads

When the unpacked companion is reloaded, updated, disabled and enabled, or reinstalled, reload any tested browser tabs that were already open. Their previously injected content scripts belong to the old extension context and cannot reconnect to the replacement service worker.

Version 0.2.10 catches synchronous `chrome.runtime.sendMessage()` failures, detaches the stale relay and consumes expected native-host disconnect errors. This prevents `Extension context invalidated` and unchecked native-messaging disconnects from polluting the inspected page or extension error consoles. A normal page reload injects the current companion scripts and restores enrichment.
