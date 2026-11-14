(() => {
  if (window !== window.top || location.href !== 'https://app.helix.local/index.html') return;
  const start = () => {
    let clientSize;
    const size = () => {
      if (!clientSize) return;
      document.documentElement.style.setProperty('--window-client-width', (clientSize.width / devicePixelRatio) + 'px');
      document.documentElement.style.setProperty('--window-client-height', (clientSize.height / devicePixelRatio) + 'px');
    };
    chrome.webview.addEventListener('message', e => { if (e.data.kind === 'client') { clientSize = e.data; size(); } });
    window.addEventListener('resize', size);
    document.addEventListener('submit', e => {
      const action = e.submitter?.getAttribute('formaction') || e.target.getAttribute('action');
      if (action?.startsWith('window/')) {
        e.preventDefault(); chrome.webview.postMessage('window:' + action.slice(7));
      }
    });

  };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, {once:true}); else start();
})();

