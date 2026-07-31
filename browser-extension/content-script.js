(() => {
  "use strict";

  const bridgePrefix = "__ariaTestifyBridge:0.2.10:";
  let isListening = true;

  function isExtensionContextAvailable() {
    try {
      return Boolean(globalThis.chrome?.runtime?.id);
    } catch {
      return false;
    }
  }

  function isContextInvalidatedError(error) {
    const message = error instanceof Error ? error.message : String(error ?? "");
    return message.includes("Extension context invalidated");
  }

  function stopListening() {
    if (!isListening) return;
    isListening = false;
    window.removeEventListener("message", handleBridgeMessage);
  }

  function handleSendFailure(error) {
    // A content script that belongs to a reloaded, disabled or replaced
    // extension context cannot reconnect. Reloading the page injects the
    // current content script.
    if (isContextInvalidatedError(error) || !isExtensionContextAvailable()) {
      stopListening();
    }
  }

  function sendObservation(observation) {
    if (!isListening) return;

    if (!isExtensionContextAvailable()) {
      stopListening();
      return;
    }

    try {
      const pendingResponse = chrome.runtime.sendMessage({
        kind: "observation",
        observation
      });

      if (pendingResponse && typeof pendingResponse.catch === "function") {
        pendingResponse.catch(handleSendFailure);
      }
    } catch (error) {
      handleSendFailure(error);
    }
  }

  function statusObservation(status, message) {
    return {
      type: "companion-status",
      status,
      message,
      timestamp: new Date().toISOString(),
      methodLabel: "Browser companion",
      url: location.href,
      frameUrl: location.href,
      title: document.title,
      extensionVersion: "0.2.10"
    };
  }

  function handleBridgeMessage(event) {
    if (event.source !== window || typeof event.data !== "string" ||
        !event.data.startsWith(bridgePrefix)) {
      return;
    }

    try {
      const observation = JSON.parse(event.data.slice(bridgePrefix.length));
      if (!observation || typeof observation !== "object" ||
          typeof observation.type !== "string") {
        return;
      }
      sendObservation(observation);
    } catch {
      // Ignore malformed or page-spoofed bridge messages.
    }
  }

  window.addEventListener("message", handleBridgeMessage);
  const isTopLevel = window === window.top;
  const pingPageObserver = () => window.postMessage("__ariaTestifyControl:0.2.10:ping", "*");
  if (isTopLevel) {
    pingPageObserver();
    setTimeout(pingPageObserver, 250);
  }
  if (location.pathname.endsWith("/live-regions.html")) {
    const mark = () => document.documentElement?.setAttribute("data-aria-testify-relay", "0.2.10");
    if (document.documentElement) mark();
    else addEventListener("DOMContentLoaded", mark, { once: true });
  }
  if (isTopLevel) {
    sendObservation(statusObservation("content-script-ready", "Content script ready"));
  }
})();
