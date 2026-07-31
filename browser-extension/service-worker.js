"use strict";

const extensionVersion = chrome.runtime.getManifest().version;
const stateKey = "ariaTestifyCompanionStatus";
let nativePort = null;
const awaitingAcknowledgement = [];
let statusState = {
  extensionVersion,
  lastStage: "Extension service worker ready",
  desktopDelivery: "unknown",
  lastError: "",
  lastUrl: "",
  lastUpdated: new Date().toISOString()
};

function persistState() {
  try {
    const result = chrome.storage.local.set({ [stateKey]: statusState });
    if (result && typeof result.catch === "function") result.catch(() => {});
  } catch {
    // Diagnostics must not interrupt observation delivery.
  }
}

function updateAction() {
  const delivery = statusState.desktopDelivery;
  const text = delivery === "received" ? "OK" :
    delivery === "not-received" ? "APP" :
    delivery === "host-error" ? "!" : "";
  const title = delivery === "received"
    ? "ARIA Testify: desktop app received browser activity"
    : delivery === "not-received"
      ? "ARIA Testify: desktop app is not receiving the native message"
      : delivery === "host-error"
        ? `ARIA Testify: ${statusState.lastError || "native host error"}`
        : "ARIA Testify browser companion: waiting for page activity";

  try {
    const badge = chrome.action.setBadgeText({ text });
    if (badge && typeof badge.catch === "function") badge.catch(() => {});
    const titleResult = chrome.action.setTitle({ title });
    if (titleResult && typeof titleResult.catch === "function") titleResult.catch(() => {});
  } catch {
    // The service worker may be shutting down.
  }
}

function updateState(patch) {
  statusState = {
    ...statusState,
    ...patch,
    extensionVersion,
    lastUpdated: new Date().toISOString()
  };
  persistState();
  updateAction();
}

try {
  const loaded = chrome.storage.local.get(stateKey);
  if (loaded && typeof loaded.then === "function") {
    loaded.then((value) => {
      if (value?.[stateKey]) statusState = { ...statusState, ...value[stateKey], extensionVersion };
      updateAction();
    }).catch(() => updateAction());
  }
} catch {
  updateAction();
}

function runtimeErrorMessage() {
  try {
    return chrome.runtime.lastError?.message ?? "";
  } catch {
    return "Extension service worker context closed";
  }
}

function clearPort(port) {
  if (nativePort === port) nativePort = null;
}

function getPort() {
  if (nativePort) return nativePort;

  try {
    const port = chrome.runtime.connectNative("com.ariatestify.live_monitor");
    nativePort = port;

    port.onDisconnect.addListener(() => {
      const error = runtimeErrorMessage();
      clearPort(port);
      awaitingAcknowledgement.length = 0;
      updateState({
        desktopDelivery: "host-error",
        lastError: error || "Native messaging host disconnected"
      });
    });

    port.onMessage.addListener((response) => {
      awaitingAcknowledgement.shift();
      if (response?.ok === true) {
        updateState({ desktopDelivery: "received", lastError: "" });
      } else {
        updateState({
          desktopDelivery: "not-received",
          lastError: "Native host ran, but the desktop app pipe was unavailable"
        });
      }
    });

    return port;
  } catch (error) {
    nativePort = null;
    updateState({
      desktopDelivery: "host-error",
      lastError: error instanceof Error ? error.message : String(error ?? "Unable to start native host")
    });
    return null;
  }
}

function postObservation(observation) {
  updateState({
    lastStage: observation.status || observation.type || "Browser observation",
    lastUrl: observation.url || observation.frameUrl || statusState.lastUrl
  });

  const port = getPort();
  if (!port) return;

  try {
    awaitingAcknowledgement.push(observation);
    port.postMessage({ ...observation, extensionVersion });
  } catch (error) {
    awaitingAcknowledgement.pop();
    clearPort(port);
    try {
      port.disconnect();
    } catch {
      // The port is already disconnected.
    }
    updateState({
      desktopDelivery: "host-error",
      lastError: error instanceof Error ? error.message : String(error ?? "Native message failed")
    });
  }
}

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  if (message?.kind === "get-status") {
    sendResponse(statusState);
    return;
  }

  if (!message || message.kind !== "observation" || !message.observation) return;
  postObservation({
    ...message.observation,
    tabId: sender.tab?.id,
    frameId: sender.frameId
  });
  sendResponse({ accepted: true });
});

chrome.runtime.onInstalled.addListener(() => {
  updateState({
    lastStage: "Extension installed or updated",
    desktopDelivery: "unknown",
    lastError: ""
  });
});
