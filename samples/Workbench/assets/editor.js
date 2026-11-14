/* The hook owns the editor DOM; Helix owns document state and the surrounding window. */
(() => {
  const encode = text => text.replace(/[&<>"']/g, char => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[char]));
  const highlight = text => {
    const pattern = /(\/\/[^\n]*|\/\*[\s\S]*?\*\/|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|\b(?:using|namespace|internal|public|private|static|sealed|class|new|var|void|string|int|bool|true|false|return|get|set|init|typeof)\b|\b\d+(?:\.\d+)?\b)/g;
    let html = '', previous = 0;
    for (const match of text.matchAll(pattern)) {
      html += encode(text.slice(previous, match.index));
      const token = match[0], kind = token.startsWith('//') || token.startsWith('/*') ? 'comment' : /^["']/.test(token) ? 'string' : /^\d/.test(token) ? 'number' : 'keyword';
      html += `<span class="syntax-${kind}">${encode(token)}</span>`;
      previous = match.index + token.length;
    }
    return html + encode(text.slice(previous)) + '\n';
  };
  helix.hook('editor', {
    mounted(el, ctx) {
      ctx.state = {};
      el.innerHTML = '<div class="line-numbers" aria-hidden="true"></div><div class="code-area"><pre class="highlight" aria-hidden="true"></pre><textarea id="code-editor" aria-label="Document text" spellcheck="false" autocapitalize="off" autocomplete="off" wrap="off"></textarea></div>';
      const input = el.querySelector('textarea'), pre = el.querySelector('pre'), numbers = el.querySelector('.line-numbers');
      const paint = () => {
        pre.innerHTML = highlight(input.value);
        numbers.textContent = Array.from({length: input.value.split('\n').length}, (_, i) => i + 1).join('\n');
        sync();
      };
      const cursor = () => {
        const before = input.value.slice(0, input.selectionStart), lines = before.split('\n');
        const status = document.querySelector('#cursor-position');
        if (status) status.textContent = `Ln ${lines.length}, Col ${lines.at(-1).length + 1}`;
      };
      const sync = () => {
        pre.scrollTop = input.scrollTop; pre.scrollLeft = input.scrollLeft;
        numbers.scrollTop = input.scrollTop;
      };
      const changed = () => {
        paint(); cursor();
        ctx.invoke('edit', {path: el.dataset.document, text: input.value}).then(cursor);
      };
      input.addEventListener('input', changed);
      input.addEventListener('scroll', sync);
      input.addEventListener('click', cursor);
      input.addEventListener('keyup', cursor);
      input.addEventListener('keydown', event => {
        if (event.key !== 'Tab') return;
        event.preventDefault();
        input.setRangeText('    ', input.selectionStart, input.selectionEnd, 'end');
        changed();
      });
      ctx.state.load = () => {
        if (ctx.state.path !== el.dataset.document) {
          ctx.state.path = el.dataset.document;
          input.value = el.dataset.code;
          input.setSelectionRange(0, 0);
          input.scrollTop = 0; input.scrollLeft = 0;
        }
        paint(); cursor();
      };
      ctx.state.load();
    },
    updated(el, ctx) { ctx.state.load(); }
  });
  const palettes = new WeakSet();
  const menus = new WeakSet();
  const enhance = () => {
    const menu = document.querySelector('#file-menu'), trigger = document.querySelector('#file-menu-button');
    if (menu && trigger && !menus.has(menu)) {
      menus.add(menu);
      const items = () => [...menu.querySelectorAll('[role=menuitem]:not(:disabled)')];
      menu.addEventListener('toggle', () => {
        const open = menu.matches(':popover-open');
        trigger.setAttribute('aria-expanded', String(open));
        if (open) {
          const rect = trigger.getBoundingClientRect();
          menu.style.left = rect.left + 'px'; menu.style.top = rect.bottom + 6 + 'px';
          (menu.focusLast ? items().at(-1) : items()[0])?.focus();
          menu.focusLast = false;
        }
      });
      menu.addEventListener('click', event => {
        if (event.target.closest('[role=menuitem]:not(:disabled)')) menu.hidePopover();
      });
      menu.addEventListener('keydown', event => {
        const buttons = items(), index = buttons.indexOf(document.activeElement);
        if (event.key === 'Enter' || event.key === ' ') {
          event.preventDefault(); buttons[index]?.click();
        } else if (['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) {
          event.preventDefault();
          const next = event.key === 'Home' ? 0 : event.key === 'End' ? buttons.length - 1 : (index + (event.key === 'ArrowDown' ? 1 : -1) + buttons.length) % buttons.length;
          buttons[next]?.focus();
        } else if (event.key === 'Tab') { menu.hidePopover(); trigger.focus(); }
      });
      trigger.addEventListener('keydown', event => {
        if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
          event.preventDefault(); menu.focusLast = event.key === 'ArrowUp'; menu.showPopover();
        }
      });
    }
    const el = document.querySelector('[data-palette]');
    if (el && !palettes.has(el)) {
      palettes.add(el);
      el.addEventListener('keydown', event => {
        const buttons = [...el.querySelectorAll('.palette-result')];
        if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
          event.preventDefault();
          if (!buttons.length) return;
          const index = buttons.indexOf(document.activeElement);
          buttons[(index + (event.key === 'ArrowDown' ? 1 : -1) + buttons.length) % buttons.length].focus();
        } else if (event.key === 'Enter' && event.target.tagName === 'INPUT') {
          event.preventDefault(); buttons[0]?.click();
        } else if (event.key === 'Tab') {
          const focusable = [...el.querySelectorAll('input,button')];
          const index = focusable.indexOf(document.activeElement);
          event.preventDefault();
          focusable[(index + (event.shiftKey ? -1 : 1) + focusable.length) % focusable.length].focus();
        }
      });
    }
  };
  new MutationObserver(enhance).observe(document.body, {childList: true, subtree: true});
  document.addEventListener('keydown', event => {
    if (event.altKey && event.key.toLowerCase() === 'f') {
      event.preventDefault(); document.querySelector('#file-menu').togglePopover();
    }
  });
  enhance();
})();
