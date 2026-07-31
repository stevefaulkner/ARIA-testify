# Windows platform accessibility implementation

ARIA Testify Live Monitor uses WPF controls and Windows UI Automation for its own interface. This document describes the implemented support and the checks that should be performed on Windows before release.

## Implemented support

### Keyboard and focus

- Every interactive control is reachable in a logical tab sequence.
- Application menus use Windows access keys.
- Monitoring, clearing, export, compact mode, details-pane visibility and always-on-top commands have keyboard shortcuts.
- The monitoring switch has a visible keyboard focus indicator.
- Hiding the details pane while focus is inside it moves focus to the announcement list.
- No positive `TabIndex` values or custom keyboard-only widgets are used.

### UI Automation

- The monitoring control is a native `ToggleButton` and exposes TogglePattern.
- Compact mode, details pane and always on top use checkable `MenuItem` controls and expose their checked state.
- Filters use native `ComboBox` and `TextBox` controls with associated `Label` controls.
- The captured-event list is a native read-only `DataGrid` with named columns.
- The details splitter has an accessible name and remains keyboard adjustable.
- Read-only detail fields remain focusable so their values can be reviewed and copied.
- Monitoring status is exposed as a polite live setting.

### Display settings

- Foreground, background, border, selection and focus colours use dynamic Windows system resources.
- Switch state is communicated with visible **On** and **Off** text as well as position and colour.
- The window uses the Windows message font family and size resources.
- The application manifest declares per-monitor V2 DPI awareness.
- WPF device-independent units allow the interface to scale with Windows display scaling.
- System-parameter changes trigger a new layout and visual pass.
- Compact mode supports a 560 by 360 device-independent-pixel minimum window while retaining access to hidden details through the View menu.

### Privileges and compatibility

- The application runs `asInvoker`.
- `uiAccess` is false; installation in a trusted location and code signing are not required for the app's own UI.
- Windows 10 and Windows 11 compatibility is declared.

## Release checks

1. Use the complete application with keyboard only, including all menus, filters, the list, splitter, detail fields and dialogs.
2. Inspect the interface with Accessibility Insights for Windows or Inspect and confirm names, control types, Toggle patterns, values and focus order.
3. Test Narrator and at least one commonly used third-party screen reader.
4. Test Windows High Contrast themes and confirm focus and checked states remain visible.
5. Test 100%, 200% and 400% display scaling on the primary display.
6. Move the window between displays with different scaling and confirm it reflows without clipping.
7. Increase the Windows text-size setting and confirm labels and controls remain readable and operable.
8. Test compact mode at its minimum size and confirm that the View menu can restore the details pane.
9. Turn always on top on and off with both the menu and `Ctrl+Shift+T`, and confirm its checked state matches the window behaviour.
10. Confirm that status changes are announced without stealing focus.
