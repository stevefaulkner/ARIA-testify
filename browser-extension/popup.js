"use strict";

const ids = ["version", "stage", "desktop", "url", "updated", "error"];

function setText(id, value) {
  document.getElementById(id).textContent = value || "None";
}

function render(state) {
  const error = state.lastError || "";
  setText("version", state.extensionVersion || chrome.runtime.getManifest().version);
  setText("stage", state.lastStage || "No page activity received");
  setText("desktop", state.desktopDelivery || "unknown");
  setText("url", state.lastUrl || "None");
  setText("updated", state.lastUpdated ? new Date(state.lastUpdated).toLocaleString() : "None");
  setText("error", error || "None");

  const guidance = document.getElementById("guidance");
  if (/native messaging host not found|specified native messaging host not found/i.test(error)) {
    guidance.textContent = "The Windows native host is not registered. Run Install-BrowserCompanion.ps1 from the built package, close every browser window, reopen the browser, reload this extension, and reload the test page.";
  } else if (state.desktopDelivery === "not-received") {
    guidance.textContent = "The native host started, but the desktop app did not accept the pipe message. Start ARIA Testify Live Monitor and turn Monitoring on.";
  } else if (state.desktopDelivery === "received") {
    guidance.textContent = "The browser companion is connected to the desktop app.";
  } else {
    guidance.textContent = "Reload the test page after loading or reloading the extension. Use the local HTTP test server, or enable Allow access to file URLs for this extension.";
  }
}

async function refresh() {
  try {
    const state = await chrome.runtime.sendMessage({ kind: "get-status" });
    if (state) {
      render(state);
      return;
    }
  } catch {
    // Fall back to the last persisted state below.
  }

  try {
    const result = await chrome.storage.local.get("ariaTestifyCompanionStatus");
    render(result.ariaTestifyCompanionStatus || {});
  } catch (error) {
    render({ lastError: error instanceof Error ? error.message : String(error) });
  }
}

document.getElementById("refresh").addEventListener("click", refresh);
refresh();
