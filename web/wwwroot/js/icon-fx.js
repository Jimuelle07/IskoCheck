// Icon fx: layered-glass motion for controls that carry an icon.
// One capture listener per event kind survives board fragments, picker redraws and Leaflet.
(() => {
  const controlSelector = 'a[href], button, summary, .chip-row label, input[type="checkbox"], input[type="radio"], .map-pin-wrap, .leaflet-control-zoom a';

  // ---------- Resolving controls and their glyph ----------
  function isDisabled(control) {
    if (control.matches(':disabled') || control.closest('[inert], [aria-disabled="true"], .leaflet-disabled')) return true;
    if (control.matches('.chip-row label')) {
      const input = control.control;
      return !input || input.matches(':disabled, [aria-disabled="true"]');
    }
    return false;
  }

  function glyphFor(control) {
    if (control.matches('.window-card .stretched-link')) {
      return control.parentElement.querySelector(':scope > .card-chevron .ic-icon');
    }
    if (control.matches('.office-toggle')) return control.querySelector('.office-indicator .ic-icon');
    if (control.matches('.map-panel__office')) return control.querySelector('.map-panel__office-chevron .ic-icon');
    return control.querySelector('.ic-icon, .map-pin__svg');
  }

  function resolve(target) {
    const control = target instanceof Element ? target.closest(controlSelector) : null;
    if (!control || isDisabled(control)) return null;
    return { control, glyph: glyphFor(control) };
  }

  const shown = glyph => glyph.getClientRects().length > 0;

  // ---------- Motion ----------
  let hoveredGlyph = null;
  let focusedGlyph = null;
  let pressedGlyph;
  let pressTimer;

  function setRaised(glyph) {
    if (glyph) {
      glyph.classList.toggle('is-raised', glyph === hoveredGlyph || glyph === focusedGlyph);
    }
  }

  function pressGlyph(glyph) {
    clearTimeout(pressTimer);
    pressedGlyph?.classList.remove('is-pressed');
    pressedGlyph = glyph;
    glyph.classList.add('is-pressed');
    pressTimer = setTimeout(() => {
      glyph.classList.remove('is-pressed');
      pressedGlyph = null;
    }, 70);
  }

  // ---------- Hover (mouse and hover-capable pen only) ----------
  let hoverControl = null;

  document.addEventListener('pointerover', event => {
    if (!event.isTrusted || (event.pointerType !== 'mouse' && event.pointerType !== 'pen') || event.buttons !== 0) return;
    const hit = resolve(event.target);
    if (!hit || !hit.glyph || hit.control === hoverControl) return;
    if (!shown(hit.glyph)) return;
    const previous = hoveredGlyph;
    hoverControl = hit.control;
    hoveredGlyph = hit.glyph;
    setRaised(previous);
    setRaised(hit.glyph);
  }, true);

  document.addEventListener('pointerout', event => {
    if (!event.isTrusted || !hoverControl) return;
    const leaving = event.target instanceof Element ? event.target.closest(controlSelector) : null;
    if (leaving !== hoverControl) return;
    const into = event.relatedTarget instanceof Element ? event.relatedTarget.closest(controlSelector) : null;
    if (into === hoverControl) return;
    const glyph = hoveredGlyph;
    hoverControl = null;
    hoveredGlyph = null;
    setRaised(glyph);
  }, true);

  // ---------- Focus (keyboard focus ring only) ----------
  document.addEventListener('focusin', event => {
    const target = event.target;
    const hit = resolve(target.matches('.chip-row input') ? target.labels[0] : target);
    const previous = focusedGlyph;
    focusedGlyph = hit?.glyph && target.matches(':focus-visible') && shown(hit.glyph) ? hit.glyph : null;
    setRaised(previous);
    setRaised(focusedGlyph);
  }, true);

  document.addEventListener('focusout', () => {
    const previous = focusedGlyph;
    focusedGlyph = null;
    setRaised(previous);
  }, true);

  // ---------- Activation ----------
  let downX = 0;
  let downY = 0;
  let keyboardChip = false;

  document.addEventListener('pointerdown', event => {
    if (!event.isTrusted) return;
    keyboardChip = false;
    downX = event.clientX;
    downY = event.clientY;
  }, true);

  document.addEventListener('keydown', event => {
    if (!event.isTrusted) return;
    keyboardChip = event.target.matches('.chip-row input') && (event.key === ' ' || event.key.startsWith('Arrow'));
    if (event.key !== 'Enter' && event.key !== ' ' && !keyboardChip) return;
    // Div markers have no native keyboard click.
    if (event.key === 'Enter' && !event.repeat && event.target.matches('#campus-map .map-pin-wrap')) {
      const pin = resolve(event.target);
      if (pin) activate(pin);
    }
  }, true);

  function activate(hit) {
    if (hit.glyph && shown(hit.glyph)) pressGlyph(hit.glyph);
  }

  document.addEventListener('click', event => {
    if (!event.isTrusted || !(event.target instanceof Element)) return;
    // Radio clicks forwarded from a chip label: the label click already animated.
    if (event.target.matches('.chip-row input')) return;
    const hit = resolve(event.target);
    if (!hit) return;
    // Dragging a pin is not an activation.
    if (hit.control.matches('.leaflet-marker-draggable') && Math.hypot(event.clientX - downX, event.clientY - downY) > 3) return;
    if (hit.control.matches('.chip-row label')) keyboardChip = false;
    activate(hit);
  }, true);

  // Keyboard selection inside the status chips arrives as a change without a label click.
  document.addEventListener('change', event => {
    if (!event.isTrusted || !(event.target instanceof Element) || !event.target.matches('.chip-row input[type="radio"]')) return;
    if (!keyboardChip) return;
    keyboardChip = false;
    const label = event.target.labels && event.target.labels[0];
    const hit = label ? resolve(label) : null;
    if (hit) activate(hit);
  }, true);

})();
