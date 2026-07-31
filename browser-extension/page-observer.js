(() => {
  "use strict";

  const BRIDGE_PREFIX = "__ariaTestifyBridge:0.2.10:";
  const implicitLiveRoles = new Map([
    ["alert", { politeness: "assertive", atomic: true }],
    ["log", { politeness: "polite", atomic: false }],
    ["marquee", { politeness: "off", atomic: false }],
    ["status", { politeness: "polite", atomic: true }],
    ["timer", { politeness: "off", atomic: false }]
  ]);
  const pending = new Map();
  function markTestPage(attributeName) {
    if (!location.pathname.endsWith("/live-regions.html")) return;
    const apply = () => document.documentElement?.setAttribute(attributeName, "0.2.10");
    if (document.documentElement) apply();
    else addEventListener("DOMContentLoaded", apply, { once: true });
  }
  markTestPage("data-aria-testify-observer");
  let lastTrigger = null;
  let activeTrigger = null;

  function nowIso() {
    return new Date().toISOString();
  }

  function normalise(value) {
    return String(value ?? "").replace(/\s+/g, " ").trim();
  }

  function truncate(value, limit = 700) {
    const text = normalise(value);
    return text.length <= limit ? text : `${text.slice(0, limit - 1)}…`;
  }

  function cssEscape(value) {
    if (globalThis.CSS?.escape) return CSS.escape(value);
    return String(value).replace(/[^a-zA-Z0-9_-]/g, (character) => `\\${character}`);
  }

  function selectorFor(node) {
    if (node instanceof Document) return "document";
    if (!(node instanceof Element)) return "";
    if (node.id) return `#${cssEscape(node.id)}`;

    const parts = [];
    let current = node;
    for (let depth = 0; current && depth < 7; depth += 1) {
      let part = current.localName;
      const role = current.getAttribute("role");
      if (role) part += `[role="${cssEscape(role)}"]`;

      const parent = current.parentElement;
      if (parent) {
        const peers = [...parent.children].filter((child) => child.localName === current.localName);
        if (peers.length > 1) part += `:nth-of-type(${peers.indexOf(current) + 1})`;
      }

      parts.unshift(part);
      current = parent;
    }
    return parts.join(" > ");
  }

  function htmlFor(node) {
    if (node instanceof Document) return "document";
    if (!(node instanceof Element)) return "";
    return truncate(node.cloneNode(false).outerHTML);
  }

  function triggerSnapshot(event) {
    const target = event.target instanceof Element ? event.target : document.activeElement;
    const detail = event instanceof KeyboardEvent && event.key
      ? `${event.type} (${event.key})`
      : event.type;
    return {
      timestamp: Date.now(),
      event: detail,
      selector: selectorFor(target),
      html: htmlFor(target)
    };
  }

  ["pointerdown", "click", "keydown", "beforeinput", "input", "change", "submit", "focusin"].forEach((type) => {
    addEventListener(type, (event) => {
      const snapshot = triggerSnapshot(event);
      lastTrigger = snapshot;
      activeTrigger = snapshot;
      setTimeout(() => {
        if (activeTrigger === snapshot) activeTrigger = null;
      }, 0);
    }, true);
  });

  function triggerContext() {
    if (activeTrigger) {
      return {
        snapshot: activeTrigger,
        confidence: "DOM change or ariaNotify call occurred in the same event task"
      };
    }
    if (lastTrigger && Date.now() - lastTrigger.timestamp <= 5000) {
      return {
        snapshot: lastTrigger,
        confidence: "Most recent page event within five seconds; causal link inferred"
      };
    }
    return { snapshot: null, confidence: "No recent page event was observed" };
  }

  function postPayload(payload) {
    try {
      // MAIN-world and isolated-world scripts do not share JavaScript values.
      // A serialized window message provides an explicit, clone-safe bridge.
      window.postMessage(`${BRIDGE_PREFIX}${JSON.stringify(payload)}`, "*");
    } catch {
      // Browser-side enrichment is optional; never affect the tested page.
    }
  }

  function emit(observation, context = triggerContext()) {
    const trigger = context.snapshot;
    postPayload({
      ...observation,
      timestamp: nowIso(),
      triggerEvent: trigger?.event ?? "",
      triggerSelector: trigger?.selector ?? "",
      triggerHtml: trigger?.html ?? "",
      triggerConfidence: context.confidence,
      url: location.href,
      frameUrl: location.href,
      title: document.title,
      extensionVersion: "0.2.10"
    });
  }

  function emitStatus(status, message) {
    if (window !== window.top) return;
    postPayload({
      type: "companion-status",
      status,
      message,
      timestamp: nowIso(),
      methodLabel: "Browser companion",
      url: location.href,
      frameUrl: location.href,
      title: document.title,
      extensionVersion: "0.2.10"
    });
  }

  addEventListener("message", (event) => {
    if (event.source === window && event.data === "__ariaTestifyControl:0.2.10:ping") {
      emitStatus("page-observer-ready", "Page observer ready");
    }
  });

  function serialiseOptions(options) {
    try {
      return JSON.stringify(options ?? null);
    } catch {
      return String(options ?? "");
    }
  }

  function findPropertyOwner(prototype, propertyName) {
    let current = prototype;
    while (current) {
      if (Object.prototype.hasOwnProperty.call(current, propertyName)) return current;
      current = Object.getPrototypeOf(current);
    }
    return null;
  }

  function wrapAriaNotify(prototype) {
    const owner = findPropertyOwner(prototype, "ariaNotify");
    if (!owner) return;

    const descriptor = Object.getOwnPropertyDescriptor(owner, "ariaNotify");
    if (!descriptor || typeof descriptor.value !== "function" || descriptor.value.__ariaTestifyWrapped) return;

    const original = descriptor.value;
    const wrapped = function(message, options) {
      const result = Reflect.apply(original, this, arguments);
      const source = this instanceof Element ? this : document;
      const priority = options && typeof options === "object"
        ? normalise(options.priority ?? options.notificationPriority).toLowerCase()
        : normalise(options).toLowerCase();

      emit({
        type: "ariaNotify",
        message: normalise(message),
        regionText: "",
        methodLabel: source instanceof Element ? "Element.ariaNotify()" : "Document.ariaNotify()",
        politeness: priority === "high" || priority === "normal" ? priority : "",
        sourceSelector: selectorFor(source),
        sourceHtml: htmlFor(source),
        sourceRole: source instanceof Element ? source.getAttribute("role") ?? "" : "document",
        sourceTag: source instanceof Element ? source.localName : "document",
        optionsJson: serialiseOptions(options)
      });
      return result;
    };

    Object.defineProperty(wrapped, "__ariaTestifyWrapped", { value: true });
    try {
      Object.defineProperty(owner, "ariaNotify", { ...descriptor, value: wrapped });
    } catch {
      // UIA monitoring still captures the platform notification if the API cannot be wrapped.
    }
  }

  wrapAriaNotify(globalThis.Document?.prototype);
  wrapAriaNotify(globalThis.Element?.prototype);

  function firstImplicitLiveRole(element) {
    const tokens = normalise(element.getAttribute("role")).toLowerCase().split(" ").filter(Boolean);
    return tokens.find((token) => implicitLiveRoles.has(token)) ?? "";
  }

  function effectiveAtomic(element, implicitValue) {
    const value = normalise(element.getAttribute("aria-atomic")).toLowerCase();
    if (value === "true") return true;
    if (value === "false") return false;
    return implicitValue;
  }

  function liveInfo(start) {
    let element = start instanceof Element ? start : start?.parentElement;
    while (element) {
      const role = firstImplicitLiveRole(element);
      const roleDefaults = role ? implicitLiveRoles.get(role) : null;

      if (element.hasAttribute("aria-live")) {
        const explicit = normalise(element.getAttribute("aria-live")).toLowerCase();
        if (explicit === "polite" || explicit === "assertive") {
          return {
            root: element,
            methodLabel: "aria-live (explicit)",
            politeness: explicit,
            atomic: effectiveAtomic(element, roleDefaults?.atomic ?? false)
          };
        }
        if (explicit === "off") {
          element = element.parentElement;
          continue;
        }
      }

      if (role && roleDefaults) {
        return {
          root: element,
          methodLabel: `implicit ARIA live role: ${role}`,
          politeness: roleDefaults.politeness,
          atomic: effectiveAtomic(element, roleDefaults.atomic)
        };
      }

      if (element.localName === "output" && !element.hasAttribute("role")) {
        return {
          root: element,
          methodLabel: "HTML <output> (implicit role=status)",
          politeness: "polite",
          atomic: effectiveAtomic(element, true)
        };
      }

      element = element.parentElement;
    }
    return null;
  }

  function mutationText(mutations, root, info) {
    if (info.atomic) {
      return normalise(root.textContent);
    }

    const relevant = normalise(root.getAttribute("aria-relevant") || "additions text").toLowerCase();
    const chunks = [];
    for (const mutation of mutations) {
      if (mutation.type === "characterData" && (relevant.includes("text") || relevant.includes("all"))) {
        chunks.push(mutation.target.data);
      }
      if (mutation.type === "childList") {
        if (relevant.includes("additions") || relevant.includes("all")) {
          for (const node of mutation.addedNodes) chunks.push(node.textContent ?? "");
        }
        if (relevant.includes("removals") || relevant.includes("all")) {
          for (const node of mutation.removedNodes) chunks.push(node.textContent ?? "");
        }
      }
    }
    return normalise(chunks.join(" ")) || normalise(root.textContent);
  }

  function flush(root) {
    const entry = pending.get(root);
    if (!entry) return;
    pending.delete(root);
    if (!root.isConnected) return;

    if (normalise(root.getAttribute("aria-busy")).toLowerCase() === "true") {
      return;
    }

    emit({
      type: "live-region",
      message: mutationText(entry.mutations, root, entry.info),
      regionText: normalise(root.textContent),
      methodLabel: entry.info.methodLabel,
      politeness: entry.info.politeness,
      sourceSelector: selectorFor(root),
      sourceHtml: htmlFor(root),
      sourceRole: root.getAttribute("role") ?? "",
      sourceTag: root.localName,
      optionsJson: JSON.stringify({
        ariaAtomic: root.getAttribute("aria-atomic"),
        ariaRelevant: root.getAttribute("aria-relevant"),
        ariaBusy: root.getAttribute("aria-busy")
      })
    }, entry.triggerContext);
  }

  function queue(info, mutation) {
    let entry = pending.get(info.root);
    if (!entry) {
      entry = { info, mutations: [], timer: 0, triggerContext: triggerContext() };
      pending.set(info.root, entry);
    }
    entry.info = info;
    const context = triggerContext();
    if (context.snapshot && context.confidence.startsWith("DOM change")) {
      entry.triggerContext = context;
    }
    entry.mutations.push(mutation);
    clearTimeout(entry.timer);
    entry.timer = setTimeout(() => flush(info.root), 80);
  }

  const observer = new MutationObserver((mutations) => {
    for (const mutation of mutations) {
      if (mutation.type === "attributes") {
        if (mutation.attributeName !== "aria-busy" ||
            normalise(mutation.target.getAttribute("aria-busy")).toLowerCase() === "true") {
          continue;
        }
      }

      let info = liveInfo(mutation.target);
      if (!info && mutation.type === "childList") {
        for (const node of mutation.addedNodes) {
          info = liveInfo(node);
          if (info) break;
        }
      }
      if (info) queue(info, mutation);
    }
  });

  observer.observe(document, {
    subtree: true,
    childList: true,
    characterData: true,
    attributes: true,
    attributeFilter: ["aria-busy"]
  });

  setTimeout(() => emitStatus("page-observer-ready", "Page observer ready"), 0);
})();
