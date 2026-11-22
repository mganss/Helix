// The info panel: describes the control under the pointer or the focused field. The descriptions come from C#
// (Features.cs, served at /api/features.json by MapResources); data-info="key" on an element picks one. Renders never
// touch a hook element's children, so this script owns the panel's contents. data-props is the current section.
// Controls of features this system lacks carry aria-disabled="true": they still explain themselves, but take no clicks.
helix.hook('info', {
  mounted(el, ctx) {
    const title = el.querySelector('.info-title'), text = el.querySelector('.info-text'), platform = el.querySelector('.info-platform'),
      api = el.querySelector('.info-api'), hint = el.querySelector('.info-hint');
    ctx.state = { features: {}, key: null };
    ctx.state.show = key => {
      const feature = ctx.state.features[key];
      if (!feature || key === ctx.state.key) return;
      ctx.state.key = key;
      title.textContent = feature.title;
      text.textContent = feature.text;
      platform.hidden = !feature.works;
      platform.classList.toggle('missing', !feature.available);
      platform.textContent = feature.available ? 'Works on ' + feature.works : 'Not on this system. Works on ' + feature.works;
      api.textContent = feature.api;
      api.hidden = !feature.api;
      hint.hidden = true;
      el.classList.remove('flash');
      void el.offsetWidth;   // restart the animation
      el.classList.add('flash');
    };
    const pick = e => {
      const target = e.target instanceof Element ? e.target.closest('[data-info]') : null;
      if (target) ctx.state.show(target.dataset.info);
    };
    document.addEventListener('pointerover', pick, { signal: ctx.signal });
    document.addEventListener('focusin', pick, { signal: ctx.signal });
    // Before the bridge, which listens on the document as events bubble.
    document.addEventListener('click', e => {
      if (e.target instanceof Element && e.target.closest('[aria-disabled="true"]')) { e.preventDefault(); e.stopPropagation(); }
    }, { capture: true, signal: ctx.signal });
    fetch('/api/features.json', { signal: ctx.signal })
      .then(response => response.json())
      .then(features => {
        ctx.state.features = features;
        const focused = document.activeElement?.closest?.('[data-info]');
        ctx.state.show(focused ? focused.dataset.info : 'section:' + ctx.props);
        hint.hidden = false;
      })
      .catch(error => { if (!ctx.signal.aborted) throw error; });
  },
  // Another section: introduce it.
  updated(el, ctx) { ctx.state.show('section:' + ctx.props); }
});
