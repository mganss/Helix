(() => {
  // The host's message channel: WebView2's, or the one the Linux host defines before this script runs.
  const host = window.chrome?.webview ? {document: 'https://app.helix.local/index.html', post: m => chrome.webview.postMessage(m),
    postFiles: (m, files) => chrome.webview.postMessageWithAdditionalObjects(m, files), listen: f => chrome.webview.addEventListener('message', e => f(e.data))}
    : window.__helixHost;
  if (!host || window !== window.top || location.href !== host.document) return;
  const start = () => {
    let clientSize;
    const size = () => {
      if (!clientSize) return;
      document.documentElement.style.setProperty('--window-client-width', (clientSize.width / devicePixelRatio) + 'px');
      document.documentElement.style.setProperty('--window-client-height', (clientSize.height / devicePixelRatio) + 'px');
    };
    host.listen(m => { if (m.kind === 'client') { clientSize = m; size(); } });
    window.addEventListener('resize', size);
    document.addEventListener('submit', e => {
      const action = e.submitter?.getAttribute('formaction') || e.target.getAttribute('action');
      if (action?.startsWith('window/')) {
        e.preventDefault(); host.post('window:' + action.slice(7));
      }
    });

  };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, {once:true}); else start();
})();

