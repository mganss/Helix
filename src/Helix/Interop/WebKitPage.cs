namespace Helix.Interop;

/// <summary>What the WebKit hosts (WebKitGTK on Linux, WKWebView on macOS) share: both carry page messages through
/// window.webkit.messageHandlers.helix and drop app-region when they parse CSS.</summary>
internal static class WebKitPage
{
    // The page side of the message channel, before the bridge, which uses it as WebView2's. Drag areas (app-region) of a page
    // without the system frame move the window: the window system moves it (the compositor's move on Wayland).
    internal const string Prologue = """
(() => {
  if (window !== window.top) return;
  const listeners = [], channel = window.webkit.messageHandlers.helix;
  const post = m => channel.postMessage(typeof m === 'string' ? m : JSON.stringify(m));
  // Attached files travel as their names, which the host matches to the paths it read from the drop or the file dialog.
  const postFiles = (m, files) => post('files:' + (m.event && m.event.type === 'drop' ? 'drop' : 'pick') + ':'
    + Array.from(files, f => encodeURIComponent(f.name)).join('/') + '\n' + JSON.stringify(m));
  Object.defineProperty(window, '__helixHost', {value: Object.freeze({document: 'helix://app/index.html', post,
    postFiles, listen: f => { listeners.push(f); }})});
  Object.defineProperty(window, '__helixReceive', {value: m => { for (const f of listeners) f(m); }});
  // WebKit drops app-region when it parses CSS, so the declarations are read from the style sheets' text: the host reports
  // those of the sheets it serves, and <style> elements and style attributes are read here. The nearest element with a
  // declaration decides, a later rule over an earlier.
  let served = [], rules = [];
  const scan = () => {
    const found = [];
    for (const sheet of document.querySelectorAll('style'))
      for (const m of sheet.textContent.replace(/\/\*[\s\S]*?\*\//g, '').matchAll(/([^{}@;]+)\{[^{}]*?(?:-webkit-)?app-region\s*:\s*(no-drag|drag)/g)) found.push([m[1].trim(), m[2]]);
    rules = served.concat(found);
  };
  Object.defineProperty(window, '__helixRegions', {value: r => { served = served.concat(r); scan(); }});
  document.addEventListener('DOMContentLoaded', scan);
  window.addEventListener('helixrender', scan);
  const region = el => {
    for (; el && el.nodeType === 1; el = el.parentElement) {
      const inline = /(?:^|;)\s*(?:-webkit-)?app-region\s*:\s*(no-drag|drag)/.exec(el.getAttribute('style') || '');
      if (inline) return inline[1];
      const attribute = el.getAttribute('data-window-drag');
      if (attribute === 'drag' || attribute === 'no-drag') return attribute;
      for (let i = rules.length - 1; i >= 0; i--) { try { if (el.matches(rules[i][0])) return rules[i][1]; } catch { } }
    }
    return null;
  };
  Object.defineProperty(window, '__helixRegion', {value: region});
  window.addEventListener('mousedown', e => {
    if (e.button !== 0 || e.defaultPrevented || region(e.target) !== 'drag') return;
    e.preventDefault();
    post('window:' + (e.detail === 2 ? 'maximize' : 'drag:' + Math.round(e.clientX) + ':' + Math.round(e.clientY)));
  }, true);
  window.addEventListener('contextmenu', e => { if (region(e.target) === 'drag') { e.preventDefault(); post('window:menu'); } }, true);
})();
""";

    /// <summary>The selectors of the rules that declare app-region (or -webkit-app-region) drag or no-drag, in order.</summary>
    internal static List<(string Selector, string Value)> AppRegions(string css)
    {
        var rules = new List<(string, string)>();
        for (var at = css.IndexOf("app-region", StringComparison.Ordinal); at >= 0; at = css.IndexOf("app-region", at + 10, StringComparison.Ordinal))
        {
            var colon = at + 10;
            while (colon < css.Length && char.IsWhiteSpace(css[colon])) colon++;
            if (colon >= css.Length || css[colon] != ':') continue;
            var value = css.AsSpan(colon + 1).TrimStart();
            var kind = value.StartsWith("no-drag") ? "no-drag" : value.StartsWith("drag") ? "drag" : null;
            var open = css.LastIndexOf('{', at);
            if (kind is null || open < 0 || css.LastIndexOf('}', at) > open) continue;
            var start = Math.Max(css.LastIndexOf('}', open), css.LastIndexOf(';', open)) + 1;
            var selector = css[start..open];
            var comment = selector.LastIndexOf("*/", StringComparison.Ordinal);
            if (comment >= 0) selector = selector[(comment + 2)..];
            selector = selector.Trim();
            if (selector.Length > 0 && selector[0] != '@') rules.Add((selector, kind));
        }
        return rules;
    }
}
