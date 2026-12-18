(() => {
  'use strict';
  // The host's message channel: WebView2's, or the one the Linux host defines before this script runs.
  const host = window.chrome?.webview ? {document: 'https://app.helix.local/index.html', post: m => chrome.webview.postMessage(m),
    postFiles: (m, files) => chrome.webview.postMessageWithAdditionalObjects(m, files), listen: f => chrome.webview.addEventListener('message', e => f(e.data))}
    : window.__helixHost;
  if (!host || window !== window.top || location.href !== host.document) return;
  const hooks = new Map();
  let api = null, mountHooks = null;
  const notReady = () => Promise.reject(new Error('Helix is not ready; call it after DOMContentLoaded.'));
  // Optional standard JS API; Razor/form users never need to call it.
  Object.defineProperty(window, 'helix', { value: Object.freeze({
    invoke: (name, value = null) => api ? api.request('invoke', name, value) : notReady(),
    send: (name, value = null) => api ? api.request('event', name, value) : notReady(),
    // Wiring mistakes found so far, by the page and the host: [{code, severity, message, action, region, element}].
    diagnostics: () => api ? api.diagnostics() : [],
    // Opt-in timings: after startTrace(), trace() returns the latest 500 entries, as DesktopWindow.Trace reports them, with
    // durations in milliseconds: {kind: action|binding|render|effects, id, name, outcome, queue, handler, render, renderWait,
    // markup, bytes, page, effects}. Until the page reloads.
    startTrace: () => api ? api.startTrace() : notReady(),
    trace: () => api ? api.trace() : [],
    // A hook owns the DOM inside <element data-hook="name">: { mounted(el, ctx), updated(el, ctx), unmounted(el, ctx),
    // signals: ['name'], signal(el, name, value, ctx) }. ctx: { props, signal, send(action, value), invoke(action, value) };
    // ctx.signal aborts when the hook unmounts.
    hook: (name, definition) => { hooks.set(name, definition); mountHooks?.(); }
  })});
  const start = () => {
  const pending = new Map();
  let next = 0, revision = 0, windowState, themeState, clientSize, bound = null, changeBound = new Set(), errors = 0;
  let actionNames = null, debug = false, loaded = document.readyState === 'complete';
  // Per field: the value the host knows (last rendered, bound, submitted or sent with an on: event), and how many of the
  // field's own requests are unacknowledged. A render applies a field's value only when the model changed it.
  const known = new WeakMap(), inflight = new WeakMap();
  // Fields with an IME composition in progress: their text is not a value yet, and renders leave it alone.
  const composing = new WeakSet();
  const kindOf = el => el instanceof HTMLTextAreaElement ? 'text' : el instanceof HTMLSelectElement ? 'select'
    : !(el instanceof HTMLInputElement) || /^(file|button|submit|reset|image)$/.test(el.type) ? null
    : el.type === 'checkbox' || el.type === 'radio' ? 'check' : 'text';
  const valueOf = (el, kind) => kind === 'check' ? el.checked
    : kind === 'select' && el.multiple ? JSON.stringify([...el.selectedOptions].map(o => o.value)) : el.value;
  // Checking one radio unchecks the others in its group without events, so the group is known and pending together.
  const group = el => el.type === 'radio' && el.name && el.isConnected
    ? [...el.getRootNode().querySelectorAll('input[type=radio][name="' + CSS.escape(el.name) + '"]')].filter(r => r.form === el.form) : [el];
  // A number field reports partial input ("-", "1e") as empty, which number bindings skip; the model's number stays known.
  const remember = field => {
    for (const el of group(field)) { const kind = kindOf(el); if (kind && !(el.type === 'number' && el.value === '')) known.set(el, valueOf(el, kind)); }
  };
  const adoptFields = () => {
    for (const el of document.querySelectorAll('input,textarea,select')) { const kind = kindOf(el); if (kind && !known.has(el)) known.set(el, valueOf(el, kind)); }
  };
  const track = (field, promise) => {
    if (!field) return promise;
    const fields = group(field);
    for (const el of fields) inflight.set(el, (inflight.get(el) ?? 0) + 1);
    return promise.finally(() => { for (const el of fields) inflight.set(el, inflight.get(el) - 1); });
  };
  // No timeout: actions may legitimately run for minutes and report progress through renders.
  const request = (kind, name, value, event = null, files = null) => new Promise((resolve, reject) => {
    const id = ++next;
    pending.set(id, {resolve, reject});
    const message = {id, kind, name, value, event, revision};
    // Attached File objects reach the host, which reads their real paths. A drop always goes this way: WebKitGTK may give the
    // page no File objects for a drop whose paths the host has.
    if (files?.length || event?.type === 'drop') host.postFiles(message, files ?? []); else host.post(message);
  });
  // Diagnostics: each mistake is listed and reported once (the key matches HelixDiagnostic.Key), at most 200 of them.
  const diagnostics = [], reported = new Set();
  const describeElement = el => '<' + el.localName + (el.id ? '#' + el.id : '') + '>';
  const showDiagnostic = d => overlay('Helix ' + d.severity + ' ' + d.code + ': ' + d.message);
  const record = d => {
    const key = d.code + '\n' + (d.action == null && d.region == null ? d.message : (d.action ?? '') + '\n' + (d.region ?? ''));
    if (reported.has(key) || reported.size >= 200) return false;
    reported.add(key);
    diagnostics.push(d);
    if (debug) showDiagnostic(d);
    return true;
  };
  const diagnose = (code, message, el, action = null) => {
    const d = {code, severity: code === 'unknown-action' ? 'error' : 'warning', message, action, region: null, element: el?.id || null};
    if (record(d)) host.post({id: 0, kind: 'diagnostic', name: '', value: d, event: null, revision});
  };
  // Tracing: the host marks the render and effects messages it measures, and the page reports its own time for them.
  const traced = [];
  const reportTime = (key, id, started) =>
    host.post({id: 0, kind: 'trace', name: '', value: {[key]: id, time: performance.now() - started}, event: null, revision});
  api = {request, diagnostics: () => diagnostics.map(d => ({...d})), trace: () => traced.map(e => ({...e})),
    startTrace: () => { host.post({id: 0, kind: 'trace', name: '', value: {start: true}, event: null, revision}); return Promise.resolve(); }};
  // Uncaught page errors reach the C# UnhandledException event (capped so a failing animation loop cannot flood it).
  const forward = (message, stack) => {
    if (++errors <= 50) host.post({id: 0, kind: 'error', name: '', value: {message: String(message), stack: stack ? String(stack) : null}});
  };
  window.addEventListener('error', e => forward(e.message, e.error?.stack));
  window.addEventListener('unhandledrejection', e => { if (!e.reason?.fromHost) forward(e.reason?.message ?? e.reason, e.reason?.stack); });
  const report = (error, context = '') => {
    window.dispatchEvent(new CustomEvent('helixerror', {detail: error}));
    if (!error?.fromHost) forward(context + (error?.message ?? error), error?.stack);
  };
  // Messages arrive at the host in posting order, so field values are applied before a later submit without queueing here.
  // A binding sends on every input, or with BindingUpdate.Change when the field commits (the change event), before its form
  // submits and before an on: event from the field itself.
  const binds = (field, update) => !!field?.name && field.matches?.('input,textarea,select') && (!bound || bound.has(field.name))
    && changeBound.has(field.name) === (update === 'change');
  // A Change field the host does not know the value of yet. Of a radio group, the checked radio sends the group's value.
  const unsent = field => {
    const kind = kindOf(field);
    return !!kind && !composing.has(field) && (field.type === 'radio' ? field.checked && known.get(field) !== true : valueOf(field, kind) !== known.get(field));
  };
  const sendBind = field => {
    const value = field.type === 'checkbox' ? field.checked : field.multiple && field.options ? [...field.selectedOptions].map(o => o.value) : field.value;
    remember(field);
    track(field, request('bind', field.name, value)).catch(report);
  };
  document.addEventListener('input', e => {
    const field = e.target;
    if (!binds(field, 'input')) return;
    // Unfinished IME text is not a value yet; compositionend sends the committed text.
    if (e.isComposing || composing.has(field)) return;
    if (e.inputType === 'insertCompositionText' && valueOf(field, kindOf(field)) === known.get(field)) return;
    sendBind(field);
  });
  document.addEventListener('change', e => { if (binds(e.target, 'change') && unsent(e.target)) sendBind(e.target); });
  // A submit during composition waits until it commits or is cancelled; flushing never invents a commit.
  const waiting = [];
  // A cancelled composition leaves the text the host already knows, so it sends nothing.
  document.addEventListener('compositionstart', e => composing.add(e.target), true);
  document.addEventListener('compositionend', e => {
    const field = e.target;
    composing.delete(field);
    if (binds(field, 'input') && kindOf(field) === 'text' && valueOf(field, 'text') !== known.get(field)) sendBind(field);
    for (const resume of waiting.splice(0)) resume();
  }, true);
  const submit = (form, submitter, name) => {
    if ([...form.elements].some(el => composing.has(el))) { waiting.push(() => submit(form, submitter, name)); return; }
    for (const el of form.elements) if (!el.disabled && binds(el, 'change') && unsent(el)) sendBind(el);
    // Several fields with one name become an array; File objects travel separately so the host can read their paths.
    const fields = {}, files = [];
    for (const [key, value] of new FormData(form, submitter?.form === form ? submitter : null)) {
      if (value instanceof File) { if (value.name) files.push(value); continue; }
      fields[key] = key in fields ? [].concat(fields[key], value) : value;
    }
    // The host now knows every field of the form (an unchecked box by its absence), so the view decides what they show next.
    for (const el of form.elements) if (el.name && !el.disabled) remember(el);
    request('invoke', name, fields, {type: 'submit'}, files).catch(report);
  };
  document.addEventListener('submit', e => {
    const form = e.target;
    e.preventDefault();
    const name = e.submitter?.getAttribute('formaction') || form.getAttribute('action');
    if (name) submit(form, e.submitter, name);
  });
  // Declarative events: on:<event>[.modifiers]="action". Delegated from the document, so they survive re-renders.
  // Modifiers: stop, prevent, self, debounce[.ms], throttle[.ms], ctrl, shift, alt, meta, and key names for key events.
  // On macOS ctrl is ⌘ (Command) and meta is ⌃ (Control), as in menus and hotkeys: Mac apps put on Command the shortcuts
  // Windows apps put on Ctrl.
  const flags = new Set(['stop', 'prevent', 'self', 'debounce', 'throttle', 'ctrl', 'shift', 'alt', 'meta']);
  const mac = navigator.platform.startsWith('Mac');
  const modifierKey = mac ? {ctrl: 'metaKey', shift: 'shiftKey', alt: 'altKey', meta: 'ctrlKey'} : {ctrl: 'ctrlKey', shift: 'shiftKey', alt: 'altKey', meta: 'metaKey'};
  const keyAliases = {esc: 'escape', space: ' ', up: 'arrowup', down: 'arrowdown', left: 'arrowleft', right: 'arrowright', del: 'delete'};
  const timers = new WeakMap();
  const values = el => {
    const result = {};
    for (const [key, value] of Object.entries(el.dataset))
      if (key.length > 5 && key.startsWith('value')) result[key[5].toLowerCase() + key.slice(6)] = value;
    return result;
  };
  const source = (e, el) => el.matches('input,select,textarea') ? el : e.target.matches?.('input,select,textarea') ? e.target : null;
  const describe = (e, el) => {
    const field = source(e, el);
    return {type: e.type === 'focusin' ? 'focus' : e.type === 'focusout' ? 'blur' : e.type,
      key: e.key ?? null, code: e.code ?? null, ctrl: !!e[modifierKey.ctrl], shift: !!e.shiftKey, alt: !!e.altKey, meta: !!e[modifierKey.meta],
      button: e.button ?? 0, clientX: e.clientX ?? 0, clientY: e.clientY ?? 0, screenX: e.screenX ?? 0, screenY: e.screenY ?? 0,
      value: field ? field.value : null, checked: field?.type === 'checkbox' || field?.type === 'radio' ? field.checked : null,
      open: 'open' in e.target ? !!e.target.open : null};
  };
  const matches = (e, el, modifiers) => {
    if (modifiers.includes('self') && e.target !== el) return false;
    for (const flag of ['ctrl', 'shift', 'alt', 'meta']) if (modifiers.includes(flag) && !e[modifierKey[flag]]) return false;
    if (!(e instanceof KeyboardEvent)) return true;
    const keys = modifiers.filter(m => !flags.has(m) && !/^\d+$/.test(m));
    return keys.length === 0 || keys.some(k => (keyAliases[k] ?? k) === e.key.toLowerCase());
  };
  const schedule = (el, attribute, modifiers, fire) => {
    const index = modifiers.findIndex(m => m === 'debounce' || m === 'throttle');
    if (index < 0) return fire();
    const delay = /^\d+$/.test(modifiers[index + 1] ?? '') ? Number(modifiers[index + 1]) : 250;
    let state = timers.get(el);
    if (!state) timers.set(el, state = new Map());
    const entry = state.get(attribute) ?? {};
    state.set(attribute, entry);
    if (modifiers[index] === 'debounce') {
      clearTimeout(entry.timer);
      entry.timer = setTimeout(fire, delay);
    } else if (!entry.timer) {
      fire();
      entry.timer = setTimeout(() => { entry.timer = 0; if (entry.trailing) { entry.trailing(); entry.trailing = null; } }, delay);
    } else entry.trailing = fire;
  };
  const dispatch = e => {
    const type = e.type === 'focusin' ? 'focus' : e.type === 'focusout' ? 'blur' : e.type;
    const prefix = 'on:' + type;
    for (let el = e.target instanceof Element ? e.target : e.target?.parentElement; el; el = el.parentElement) {
      let stopped = false;
      for (const attribute of el.attributes) {
        if (attribute.name !== prefix && !attribute.name.startsWith(prefix + '.')) continue;
        const modifiers = attribute.name.slice(prefix.length + 1).split('.').filter(Boolean);
        if (!attribute.value || !matches(e, el, modifiers)) continue;
        // dragstart: the page's own drag is replaced by the native one the handler starts (DesktopWindow.StartDragAsync).
        if (modifiers.includes('prevent') || type === 'contextmenu' || type === 'drop' || type === 'dragstart') e.preventDefault();
        if (modifiers.includes('stop')) stopped = true;
        const action = attribute.value, payload = values(el), detail = describe(e, el);
        // Only events that carry newly typed text hold back model updates of the field (see the reconciler).
        const field = source(e, el), typed = e.type === 'input' || e.type === 'change' ? field : null;
        const files = type === 'drop' ? e.dataTransfer?.files : e.target instanceof HTMLInputElement && e.target.type === 'file' ? e.target.files : null;
        schedule(el, attribute.name, modifiers, () => {
          // The invocation carries the field's value (of a multi-select only the first choice), so the host knows it.
          if (binds(field, 'change') && unsent(field)) sendBind(field);
          if (field && !field.multiple) remember(field);
          track(typed, request('invoke', action, payload, detail, files)).catch(report);
        });
      }
      if (stopped) break;
    }
  };
  for (const type of ['click', 'dblclick', 'auxclick', 'contextmenu', 'keydown', 'keyup', 'input', 'change', 'focusin', 'focusout', 'pointerdown', 'pointerup'])
    document.addEventListener(type, dispatch);
  document.addEventListener('drop', dispatch);
  document.addEventListener('dragstart', dispatch);
  // An element with on:drop accepts drops, and carries data-dragover while something is dragged over it.
  const dropZone = e => (e.target instanceof Element ? e.target : e.target?.parentElement)?.closest(String.raw`[on\:drop]`);
  let hovered = null;
  const hover = zone => {
    if (hovered === zone) return;
    hovered?.removeAttribute('data-dragover');
    hovered = zone;
    zone?.setAttribute('data-dragover', '');
  };
  // The effect a zone takes: copy when the source allows it, else move or link (some sources, such as the desktop, permit
  // only those). Outside a zone the effect is 'none', so the cursor shows that nothing can be dropped there.
  const effectFor = allowed => {
    allowed = (allowed || 'all').toLowerCase();
    return allowed === 'all' || allowed === 'uninitialized' || allowed.includes('copy') ? 'copy'
      : allowed.includes('move') ? 'move' : allowed.includes('link') ? 'link' : 'none';
  };
  document.addEventListener('dragover', e => {
    const zone = dropZone(e);
    hover(zone);
    // Handled everywhere, so a drop outside a zone is refused instead of opening the file.
    e.preventDefault();
    if (e.dataTransfer) e.dataTransfer.dropEffect = zone ? effectFor(e.dataTransfer.effectAllowed) : 'none';
  });
  document.addEventListener('dragleave', e => { if (!e.relatedTarget || !hovered?.contains(e.relatedTarget)) hover(null); });
  document.addEventListener('drop', () => hover(null), true);
  document.addEventListener('drop', e => e.preventDefault());
  // toggle (details, popovers), close and cancel (dialogs) do not bubble; the capture phase still sees them.
  for (const type of ['toggle', 'close', 'cancel']) document.addEventListener(type, dispatch, true);
  // Markup audit: on: attributes, form actions and formactions must name registered actions, events and modifiers.
  const eventTypes = ['click', 'dblclick', 'auxclick', 'contextmenu', 'keydown', 'keyup', 'input', 'change', 'focus', 'blur',
    'pointerdown', 'pointerup', 'drop', 'dragstart', 'toggle', 'close', 'cancel'];
  const namedKeys = new Set([...Object.keys(keyAliases), ...Object.values(keyAliases), 'enter', 'tab', 'backspace', 'insert', 'home', 'end',
    'pageup', 'pagedown', 'capslock', 'numlock', 'scrolllock', 'pause', 'printscreen', 'contextmenu']);
  const knownModifier = (type, modifiers, i) => {
    const m = modifiers[i];
    if (flags.has(m)) return true;
    if (/^\d+$/.test(m)) return modifiers[i - 1] === 'debounce' || modifiers[i - 1] === 'throttle';
    return (type === 'keydown' || type === 'keyup') && (m.length === 1 || namedKeys.has(m) || /^f([1-9]|1\d|2[0-4])$/.test(m));
  };
  const checkAction = (name, el, where) => {
    if (!name || actionNames.has(name)) return;
    const target = name.startsWith('cancel/') ? name.slice(7) : null;
    if (target && actionNames.has(target) && !target.startsWith('window/')) return;
    diagnose('unknown-action', (target !== null ? `'${name}' cancels an action that is not registered` : `Unknown action '${name}'`)
      + ` (${where} on ${describeElement(el)}).`, el, name);
  };
  const audit = () => {
    if (!actionNames) return;
    for (const el of document.querySelectorAll('*'))
      for (const attribute of el.attributes) {
        if (!attribute.name.startsWith('on:')) continue;
        const [type, ...modifiers] = attribute.name.slice(3).split('.').filter(Boolean);
        if (!eventTypes.includes(type))
          diagnose('unknown-event', `${attribute.name} on ${describeElement(el)}: Helix does not handle '${type}' events. Use ${eventTypes.join(', ')}.`, el);
        else if (type === 'dragstart' && !el.draggable)
          diagnose('not-draggable', `${attribute.name} on ${describeElement(el)}: the element cannot be dragged. Add draggable="true".`, el);
        if (eventTypes.includes(type)) modifiers.forEach((m, i) => {
          if (!knownModifier(type, modifiers, i)) diagnose('unknown-modifier', `${attribute.name} on ${describeElement(el)}: unknown modifier '${m}'.`, el);
        });
        checkAction(attribute.value, el, attribute.name);
      }
    for (const form of document.forms) checkAction(form.getAttribute('action'), form, 'action');
    for (const el of document.querySelectorAll('button[formaction], input[formaction]')) checkAction(el.getAttribute('formaction'), el, 'formaction');
    if (!debug) return;
    const ids = new Set(), keys = new Map();
    for (const el of document.querySelectorAll('[id]')) {
      if (el.id && ids.has(el.id)) diagnose('duplicate-id', `Several elements have id '${el.id}'.`, el);
      ids.add(el.id);
    }
    for (const el of document.querySelectorAll('[data-key]')) {
      let siblings = keys.get(el.parentNode);
      if (!siblings) keys.set(el.parentNode, siblings = new Set());
      const key = el.getAttribute('data-key');
      if (siblings.has(key + '\n' + el.nodeName)) duplicateKey(el.parentNode, key); else siblings.add(key + '\n' + el.nodeName);
    }
  };
  const duplicateKey = (parent, key) =>
    diagnose('duplicate-key', `Siblings in ${parent.nodeType === 1 ? describeElement(parent) : 'the document'} share the key '${key}'; the reconciler can keep only one of them.`, parent);
  // Hot reload: app files changed on disk, by lowercase path. Their href and src values carry a version, in the live DOM and in
  // every later render, so the reconciler keeps the reloaded file instead of reverting to the URL the markup names.
  const assetVersions = new Map();
  const assetUrl = value => {
    let url;
    try { url = new URL(value, location.href); } catch { return null; }
    return url.origin === location.origin ? url : null;
  };
  const assetPath = url => decodeURIComponent(url.pathname.slice(1)).toLowerCase();
  const versioned = (name, value) => {
    if (!assetVersions.size || (name !== 'href' && name !== 'src')) return value;
    const url = assetUrl(value), version = url && assetVersions.get(assetPath(url));
    if (!version) return value;
    url.searchParams.set('helix-v', version);
    return url.pathname + url.search + url.hash;
  };
  // Stylesheets are swapped once the new copy has loaded, so nothing shows unstyled. A changed image or font may be used by
  // a stylesheet, so those are reloaded too. A changed script reloads the page; the host then renders it from its state.
  const reloadAssets = paths => {
    paths = paths.map(p => p.toLowerCase());
    if (paths.some(p => /\.m?js$/.test(p))) { location.reload(); return; }
    const sheets = [...document.querySelectorAll('link[rel~="stylesheet"][href]')];
    if (paths.some(p => !p.endsWith('.css')))
      for (const link of sheets) { const url = assetUrl(link.getAttribute('href')); if (url) paths.push(assetPath(url)); }
    const changed = new Set(paths);
    for (const p of changed) assetVersions.set(p, (assetVersions.get(p) || 0) + 1);
    for (const el of document.querySelectorAll('[href], [src]')) {
      const name = el.hasAttribute('src') ? 'src' : 'href', url = assetUrl(el.getAttribute(name));
      if (!url || !changed.has(assetPath(url))) continue;
      const next = versioned(name, el.getAttribute(name));
      if (!sheets.includes(el)) { el.setAttribute(name, next); continue; }
      const copy = el.cloneNode();
      copy.setAttribute('href', next);
      const done = () => el.remove();
      copy.addEventListener('load', done, {once: true});
      copy.addEventListener('error', done, {once: true});
      el.after(copy);
    }
    window.dispatchEvent(new CustomEvent('helixassets', {detail: paths}));
  };
  // Reconcile rendered markup into the live DOM, reusing keyed (id / data-key) elements to preserve focus, selection and scroll.
  const keyOf = x => x.nodeType === 1 ? (x.getAttribute('id') || x.getAttribute('data-key')) : null;
  const sync = (old, incoming) => {
    if (old.nodeType !== incoming.nodeType || old.nodeName !== incoming.nodeName) {
      old.replaceWith(incoming.cloneNode(true)); return;
    }
    if (old.nodeType === Node.TEXT_NODE || old.nodeType === Node.COMMENT_NODE) {
      if (old.data !== incoming.data) old.data = incoming.data;
      return;
    }
    if (old.nodeType !== Node.ELEMENT_NODE) return;
    // data-ignore: once rendered, page scripts own the element, its attributes and its children.
    if (old.hasAttribute('data-ignore') && incoming.hasAttribute('data-ignore')) return;
    // <details> and <dialog> keep the open state the user gave them, until the model renders a different one.
    const toggles = old instanceof HTMLDetailsElement || old instanceof HTMLDialogElement;
    let open = null;
    if (toggles) {
      const wanted = incoming.hasAttribute('open'), previous = renderedOpen.get(old);
      renderedOpen.set(old, wanted);
      open = previous === undefined || previous === wanted ? old.open : wanted;
    }
    const hook = old.getAttribute('data-hook');
    for (const a of [...old.attributes]) if (!incoming.hasAttribute(a.name) && !(toggles && a.name === 'open')) old.removeAttribute(a.name);
    for (const a of incoming.attributes) {
      const value = versioned(a.name, a.value);
      if (old.getAttribute(a.name) !== value && !(toggles && a.name === 'open')) old.setAttribute(a.name, value);
    }
    if (toggles) setOpen(old, open);
    // A field, focused or not, keeps what the user entered unless the model changed it (e.g. cleared after a submit) while
    // none of the field's own input is still on its way to the host; that input's value stays the known one until then.
    // Setting the value would end an IME composition, so a composing field waits for the model's next change.
    const kind = kindOf(old);
    if (kind && !inflight.get(old) && !composing.has(old)) {
      const wanted = valueOf(incoming, kind), changed = !known.has(old) || known.get(old) !== wanted;
      known.set(old, wanted);
      if (changed && kind === 'text' && old.value !== incoming.value) old.value = incoming.value;
      else if (changed && kind === 'check') old.checked = incoming.checked;
      else if (changed && kind === 'select') {
        // After the options below are reconciled.
        const chosen = new Set([...incoming.selectedOptions].map(o => o.value));
        queueMicrotask(() => { if (!old.multiple) old.value = incoming.value; else for (const o of old.options) o.selected = chosen.has(o.value); });
      }
    }
    // A hook's children belong to its script; only the element's attributes (including data-props) follow the model.
    // Another hook name (or data-hook="", no hook) starts again from the rendered children.
    if (hook && incoming.getAttribute('data-hook') === hook) return;
    // Keyed children are looked up once per parent, so long keyed lists reconcile in linear time.
    let keyed = null, used = null, cursor = old.firstChild;
    for (const child of [...incoming.childNodes]) {
      const key = keyOf(child);
      if (key) {
        if (!used) used = new Set();
        if (used.has(key + '\n' + child.nodeName)) duplicateKey(old, key); else used.add(key + '\n' + child.nodeName);
        if (!keyed) {
          keyed = new Map();
          for (const x of old.children) { const k = keyOf(x); if (k && !keyed.has(k + '\n' + x.nodeName)) keyed.set(k + '\n' + x.nodeName, x); }
        }
        const match = keyed.get(key + '\n' + child.nodeName);
        if (!match) { old.insertBefore(child.cloneNode(true), cursor); continue; }
        keyed.delete(key + '\n' + child.nodeName);
        if (match !== cursor) old.insertBefore(match, cursor);
        cursor = match;
      } else if (cursor && keyOf(cursor)) {
        // Never reuse a keyed element for different content; it may be matched by a later sibling.
        old.insertBefore(child.cloneNode(true), cursor); continue;
      }
      if (!cursor) old.appendChild(child.cloneNode(true));
      else { const after = cursor.nextSibling; sync(cursor, child); cursor = after; }
    }
    while (cursor) { const after = cursor.nextSibling; cursor.remove(); cursor = after; }
  };

  // Signals: values pushed from C# without a render, applied at most once per frame to
  // data-signal-text="name", data-signal-attr="attr:name, ...", data-signal-style="--prop:name, ..." and data-signal-class="class:name, ...".
  const signals = new Map();
  let signalFrame = 0;
  const pairs = spec => spec.split(',').map(p => p.trim()).filter(Boolean)
    .map(p => { const i = p.lastIndexOf(':'); return i < 0 ? [p, p] : [p.slice(0, i).trim(), p.slice(i + 1).trim()]; });
  const applySignals = () => {
    signalFrame = 0;
    if (signals.size === 0) return;
    for (const el of document.querySelectorAll('[data-signal-text]')) {
      const name = el.dataset.signalText;
      if (!signals.has(name)) continue;
      const value = signals.get(name), shown = value == null ? '' : String(value);
      if (el.textContent !== shown) el.textContent = shown;
    }
    for (const el of document.querySelectorAll('[data-signal-attr]'))
      for (const [attribute, name] of pairs(el.dataset.signalAttr)) {
        if (!signals.has(name)) continue;
        const value = signals.get(name);
        if (value == null || value === false) el.removeAttribute(attribute);
        else el.setAttribute(attribute, value === true ? '' : String(value));
      }
    for (const el of document.querySelectorAll('[data-signal-style]'))
      for (const [property, name] of pairs(el.dataset.signalStyle)) {
        if (!signals.has(name)) continue;
        const value = signals.get(name);
        if (value == null) el.style.removeProperty(property); else el.style.setProperty(property, String(value));
      }
    for (const el of document.querySelectorAll('[data-signal-class]'))
      for (const [className, name] of pairs(el.dataset.signalClass))
        if (signals.has(name)) el.classList.toggle(className, !!signals.get(name));
  };

  // Virtual lists: when scrolling passes the rendered rows, ask the host for the rows around the visible range.
  const scrollers = new WeakSet(), requested = new WeakMap();
  let virtualFrame = 0;
  const scroller = el => {
    for (let p = el.parentElement; p && p !== document.body; p = p.parentElement) {
      const overflow = getComputedStyle(p).overflowY;
      if (overflow === 'auto' || overflow === 'scroll') return p;
    }
    return document.scrollingElement;
  };
  const checkVirtual = () => {
    virtualFrame = 0;
    for (const list of document.querySelectorAll('[data-virtual-count]')) {
      const box = scroller(list), bounds = list.getBoundingClientRect();
      if (bounds.height === 0) continue;
      const count = +list.dataset.virtualCount, height = +list.dataset.rowHeight, first = +list.dataset.first, shown = +list.dataset.rendered;
      const view = box === document.scrollingElement ? {top: 0, height: innerHeight}
        : {top: box.getBoundingClientRect().top + box.clientTop, height: box.clientHeight};
      const start = Math.max(0, Math.floor((view.top - bounds.top) / height));
      const end = Math.min(count, Math.ceil((view.top + view.height - bounds.top) / height));
      if (end <= start || (start >= first && end <= first + shown)) continue;
      const visible = end - start, overscan = Math.max(10, visible);
      const next = {first: Math.max(0, start - overscan), count: visible + 2 * overscan};
      const key = next.first + ':' + next.count;
      if (requested.get(list) === key) continue;
      requested.set(list, key);
      host.post({id: 0, kind: 'viewport', name: list.dataset.region, value: next, event: null, revision});
    }
  };
  const scheduleVirtual = () => { if (!virtualFrame) virtualFrame = requestAnimationFrame(checkVirtual); };
  const setupVirtual = () => {
    for (const list of document.querySelectorAll('[data-virtual-count]')) {
      for (const spacer of list.querySelectorAll(':scope > [data-spacer]')) {
        spacer.style.height = spacer.dataset.spacer + 'px';
        spacer.style.padding = spacer.style.border = '0';
        spacer.style.overflowAnchor = 'none';
      }
      const box = scroller(list);
      if (scrollers.has(box)) continue;
      scrollers.add(box);
      (box === document.scrollingElement ? window : box).addEventListener('scroll', scheduleVirtual, {passive: true});
      new ResizeObserver(scheduleVirtual).observe(box === document.scrollingElement ? document.documentElement : box);
    }
    scheduleVirtual();
  };
  // Host-owned state on <html>, put back after every render because the page's markup does not carry it.
  const applyRoot = () => {
    const root = document.documentElement;
    root.dataset.platform = mac ? 'macos' : navigator.platform.startsWith('Linux') ? 'linux' : 'windows';
    // macOS keeps its window buttons in a custom frame, over the left of the page's title bar: the space they take.
    if (windowState?.controls != null) root.style.setProperty('--window-controls-left', windowState.controls + 'px');
    if (clientSize) {
      root.style.setProperty('--window-client-width', (clientSize.width / devicePixelRatio) + 'px');
      root.style.setProperty('--window-client-height', (clientSize.height / devicePixelRatio) + 'px');
    }
    if (windowState) { root.dataset.windowState = windowState.state; root.dataset.windowActive = String(windowState.active); }
    if (themeState) {
      root.dataset.systemTheme = themeState.name;
      root.dataset.highContrast = String(themeState.highContrast);
      root.style.setProperty('--system-accent', themeState.accent);
    }
  };
  window.addEventListener('resize', applyRoot);
  // Open state: data-modal dialogs open with showModal (backdrop, focus trap, Escape); others use the attribute.
  const renderedOpen = new WeakMap();
  const setOpen = (el, open) => {
    if (!(el instanceof HTMLDialogElement)) { el.open = open; return; }
    const modal = el.hasAttribute('data-modal');
    if (open && modal && !el.matches(':modal')) {
      // Markup can insert an already open dialog. close() would queue a spurious dismissal.
      el.removeAttribute('open');
      el.showModal();
    } else if (open && !el.open) el.show();
    else if (!open && el.open) el.close();
  };
  const adoptOpen = () => {
    for (const el of document.querySelectorAll('details, dialog')) {
      if (renderedOpen.has(el)) continue;
      renderedOpen.set(el, el.hasAttribute('open'));
      if (el instanceof HTMLDialogElement && el.hasAttribute('data-modal') && el.open && !el.matches(':modal')) setOpen(el, true);
    }
  };

  // Hooks: mounted when their element appears, updated when data-props changes, unmounted when it leaves the page.
  const mounted = new Map();
  const parse = text => { try { return text == null ? null : JSON.parse(text); } catch { return text; } };
  const hookContext = (el, name, signal) => {
    const payload = value => ({...values(el), ...(value !== null && typeof value === 'object' && !Array.isArray(value) ? value : {value})});
    return {props: parse(el.dataset.props), signal,
      send: (action, value = null) => request('event', action, payload(value), {type: 'hook', hook: name}).catch(report),
      invoke: (action, value = null) => request('invoke', action, payload(value), {type: 'hook', hook: name})};
  };
  // A failing callback, or the promise an async one returns, is reported with the hook's name.
  const call = (state, method, ...args) => {
    const failed = error => report(error, `Hook '${state.name}' ${method}: `);
    try { const result = state.definition[method]?.(...args); if (typeof result?.then === 'function') result.then(null, failed); } catch (error) { failed(error); }
  };
  // Unmounting aborts ctx.signal, which removes listeners added with it and tells late async work to stop.
  const unmount = (el, state) => {
    mounted.delete(el);
    call(state, 'unmounted', el, state.ctx);
    state.lifetime.abort();
  };
  mountHooks = () => {
    // An element that left the page, or whose data-hook names another hook now, unmounts the hook it had.
    for (const [el, state] of mounted) if (!el.isConnected || el.dataset.hook !== state.name) unmount(el, state);
    for (const el of document.querySelectorAll('[data-hook]:not([data-hook=""])')) {
      const name = el.dataset.hook, definition = hooks.get(name), state = mounted.get(el);
      if (!definition) {
        // Page scripts register hooks while the page loads; one still missing after that is probably misspelled.
        if (loaded) diagnose('unknown-hook', `No hook named '${name}' is registered (data-hook on ${describeElement(el)}). Register it with helix.hook.`, el);
        continue;
      }
      if (!state) {
        const lifetime = new AbortController(), ctx = hookContext(el, name, lifetime.signal);
        const added = {name, definition, ctx, lifetime, props: el.dataset.props, delivered: new Map()};
        mounted.set(el, added);
        call(added, 'mounted', el, ctx);
      } else if (state.props !== el.dataset.props) {
        state.props = el.dataset.props;
        state.ctx.props = parse(el.dataset.props);
        call(state, 'updated', el, state.ctx);
      }
    }
    signalHooks();
  };
  const signalHooks = () => {
    for (const [el, state] of mounted)
      for (const name of state.definition.signals ?? [])
        if (signals.has(name) && state.delivered.get(name) !== signals.get(name)) {
          state.delivered.set(name, signals.get(name));
          call(state, 'signal', el, name, signals.get(name), state.ctx);
        }
  };
  // Debug mode: page console output goes to the host's stderr (or its ConsoleMessage event).
  const consoleText = a => {
    if (typeof a === 'string') return a;
    if (a instanceof Error) return a.stack || a.message;
    try { return JSON.stringify(a); } catch { return String(a); }
  };
  const forwardConsole = () => {
    for (const level of ['log', 'info', 'warn', 'error', 'debug']) {
      const original = console[level];
      console[level] = (...args) => {
        original.apply(console, args);
        const text = args.map(consoleText).join(' ');
        host.post({id: 0, kind: 'console', name: '', value: {level, text: text.slice(0, 10000)}, event: null, revision});
      };
    }
  };
  // Debug mode: a C# exception appears over the page until clicked. Styles are set through the CSSOM, which CSP allows.
  const overlay = text => {
    let box = document.getElementById('helix-error-overlay');
    if (!box) {
      box = document.createElement('pre');
      box.id = 'helix-error-overlay';
      box.setAttribute('data-ignore', '');
      Object.assign(box.style, {position: 'fixed', inset: 'auto 12px 12px 12px', maxHeight: '45vh', overflow: 'auto', margin: '0', padding: '12px 14px',
        background: '#2b0d10', color: '#ffd7d7', border: '1px solid #ff6b6b', font: '12px/1.45 Consolas, monospace', zIndex: '2147483647', whiteSpace: 'pre-wrap', cursor: 'pointer'});
      box.title = 'Click to dismiss';
      box.addEventListener('click', () => box.remove());
      document.body.appendChild(box);
    }
    box.textContent = box.textContent ? (box.textContent + '\n\n' + text).slice(-20000) : text;
  };
  const afterRender = () => {
    applyRoot(); adoptOpen(); adoptFields(); applySignals(); mountHooks(); setupVirtual();
    if (debug) audit();
    window.dispatchEvent(new Event('helixrender'));
  };

  host.listen(m => {
    const started = m.trace ? performance.now() : 0;
    if (m.kind === 'render') {
      revision = m.revision;
      sync(document.documentElement, new DOMParser().parseFromString(m.html, 'text/html').documentElement);
      afterRender();
      if (m.trace) reportTime('render', m.revision, started);
    } else if (m.kind === 'region') {
      revision = m.revision;
      const target = document.querySelector('[data-region="' + CSS.escape(m.name) + '"]');
      const template = document.createElement('template');
      template.innerHTML = m.html;
      if (target && template.content.firstElementChild) sync(target, template.content.firstElementChild);
      afterRender();
      if (m.trace) reportTime('render', m.revision, started);
    } else if (m.kind === 'effects') {
      // AfterRender: posted after the render it follows, which has already been reconciled and its hooks mounted.
      for (const {kind, element} of m.effects) {
        const el = document.getElementById(element);
        if (!el) { diagnose('missing-element', `AfterRender.${kind}('${element}'): no element has that id after the render.`, {id: element}); continue; }
        if (kind === 'Focus') el.focus();
        else if (kind === 'ScrollIntoView') el.scrollIntoView({block: 'nearest', inline: 'nearest'});
        else el.scrollTop = el.scrollHeight;
      }
      if (m.trace) reportTime('effects', m.trace, started);
    } else if (m.kind === 'trace') {
      traced.push(m.entry);
      if (traced.length > 500) traced.shift();
    } else if (m.kind === 'signals') {
      for (const [name, value] of Object.entries(m.values)) signals.set(name, value);
      if (!signalFrame) signalFrame = requestAnimationFrame(() => { applySignals(); signalHooks(); });
      window.dispatchEvent(new CustomEvent('helixsignal', {detail: m.values}));
    } else if (m.kind === 'reply') {
      const item = pending.get(m.id);
      if (!item) return;
      pending.delete(m.id);
      // The host already reported its own failure; marking it keeps report() from echoing it back.
      if (m.error) item.reject(Object.assign(new Error(m.error), {fromHost: true})); else item.resolve(m.value);
    } else if (m.kind === 'client') {
      clientSize = m;
      applyRoot();
    } else if (m.kind === 'window') {
      windowState = m;
      applyRoot();
      window.dispatchEvent(new CustomEvent('windowstatechange', {detail:m}));
    } else if (m.kind === 'overlay') {
      overlay(m.text);
    } else if (m.kind === 'diagnostic') {
      record(m.diagnostic);
    } else if (m.kind === 'theme') {
      themeState = m;
      applyRoot();
      window.dispatchEvent(new CustomEvent('helixtheme', {detail: m}));
    } else if (m.kind === 'assets') {
      reloadAssets(m.paths);
    } else if (m.kind === 'event') window.dispatchEvent(new CustomEvent(m.name, {detail: m.value}));
  });
  adoptOpen();
  adoptFields();
  mountHooks();
  setupVirtual();
  applyRoot();
  window.addEventListener('load', () => { loaded = true; mountHooks(); });
  request('ready', '', null).then(info => {
    bound = new Set(info.bindings);
    changeBound = new Set(info.change);
    actionNames = new Set(info.actions);
    debug = !!info.debug;
    if (debug) { forwardConsole(); diagnostics.forEach(showDiagnostic); }
    audit();
  }).catch(report);
  };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, {once:true});
  else start();
})();

