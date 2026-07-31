# Limitations

- The app records platform accessibility events, not speech output from a particular screen reader.
- UIA-only mode cannot identify HTML or JavaScript provenance.
- A UIA notification can originate from native software as well as `ariaNotify()`.
- Browser enrichment currently supports Chromium-based Chrome and Microsoft Edge.
- Browser-internal pages, extension pages, the Chrome Web Store, and other restricted URLs do not allow ordinary content-script injection.
- Cross-origin frames are observed independently. The frame URL is retained, but a child frame cannot always identify its top-level page.
- A DOM event is recorded only when it occurred within five seconds before the browser observation.
- Asynchronous changes after that window are correctly shown without a page-event trigger.
- Global Windows input is only an inference and can be unrelated if another application receives input near the announcement.
- When UIA exposes no live-region message, the displayed browser-derived text is the observer's approximation of added/updated text using `aria-atomic` and `aria-relevant`; the browser accessibility implementation and assistive technology can calculate or queue output differently.
- An unpacked extension can be restricted by enterprise browser policy.
