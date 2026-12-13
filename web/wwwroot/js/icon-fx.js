// Icon fx: layered-glass motion for controls that carry an icon, and optional click sounds for every control.
// Quiet by default. Audio starts only inside a real activation while the user has sounds on;
// one capture listener per event kind survives board fragments, picker redraws and Leaflet.
(() => {
  const storageKey = 'ic-icon-sound';
  const AudioCtor = window.AudioContext || window.webkitAudioContext;
  const controlSelector = 'a[href], button, summary, .chip-row label, input[type="checkbox"], input[type="radio"], .map-pin-wrap, .leaflet-control-zoom a';
  // D5 campus places, E5 look-ups, A5 map and contact, B5 confirmations, F#5 everything else.
  const pitchByIcon = {
    grid: 587, building: 587, window: 587,
    search: 659, info: 659, clock: 659, settings: 659, 'filter-sliders': 659, refresh: 659,
    'map-pin': 880, 'campus-map': 880, external: 880, phone: 880,
    check: 988, 'status-open': 988, plus: 988,
  };
  const defaultPitch = 740;
  const mapPitch = 880;
  // Harmonic partials keep the note round: frequency ratio, level and decay relative to the fundamental.
  const partials = [[1, 1, 1], [2, 0.22, 0.7], [3, 0.06, 0.4]];
  const note = { peak: 0.026, attack: 0.007, duration: 0.17 };
  // A plain tap settles from just above its note, like a struck object. Opening and forward actions
  // rise a whole tone into the note; closing and backward ones fall away from it.
  const tone = 2 ** (-2 / 12);
  const gestures = {
    hold: { from: 1.03, to: 1, time: 0.03 },
    rise: { from: tone, to: 1, time: 0.08 },
    fall: { from: 1, to: tone, time: 0.08 },
    // The sound switch answers with a second note a fifth above (D5, then A5).
    confirm: { from: 1.03, to: 1, time: 0.03, then: 1.5 },
  };
  const confirmPitch = 587;
  const airLevel = 0.25;
  const riseIcons = new Set(['arrow-right', 'arrow-up', 'chevron-right', 'sign-in', 'zoom-in', 'external', 'check', 'plus']);
  const fallIcons = new Set(['arrow-left', 'close', 'sign-out', 'zoom-out', 'trash']);

  let enabled = false;
  try {
    enabled = !!AudioCtor && localStorage.getItem(storageKey) === '1';
  } catch {
    // The in-memory switch still works when storage is blocked.
  }

  // ---------- Audio ----------
  let ctx = null;
  let master = null;
  let input = null;
  const voices = new Set();

  let generation = 0;

  function unlock(pitch, bend) {
    if (!enabled || document.hidden) return;
    try {
      if (!ctx) {
        ctx = new AudioCtor();
        master = ctx.createGain();
        master.connect(ctx.destination);
        input = ctx.createGain();
        input.connect(master);
        addAir();
      }
      if (ctx.state === 'running') {
        if (pitch) playPress(pitch, bend);
        return;
      }
      const request = generation;
      const at = performance.now();
      ctx.resume().then(() => {
        if (pitch && request === generation && performance.now() - at < 150) playPress(pitch, bend);
      }).catch(() => {});
    } catch {
      // A browser may deny audio even on a user gesture.
    }
  }

  function canPlay() {
    return enabled && ctx !== null && ctx.state === 'running' && !document.hidden;
  }

  function envelope(param, start, peak, attack, duration) {
    param.setValueAtTime(0.0001, start);
    param.linearRampToValueAtTime(peak, start + attack);
    param.exponentialRampToValueAtTime(0.0001, start + duration);
  }

  function voice(source, nodes, start, duration) {
    voices.add(source);
    source.onended = () => {
      voices.delete(source);
      nodes.forEach(node => node.disconnect());
    };
    source.start(start);
    source.stop(start + duration + 0.01);
  }

  // A quiet, dark, diffuse tail, about 30 dB under the note. It reaches the speakers through `master`, so muting cuts it too.
  function addAir() {
    const length = Math.round(ctx.sampleRate * 0.8);
    const impulse = ctx.createBuffer(2, length, ctx.sampleRate);
    for (let channel = 0; channel < 2; channel++) {
      const data = impulse.getChannelData(channel);
      // Seeded noise, so the tail sounds the same on every load; one seed per ear keeps it wide.
      let seed = channel ? 0x51ed270b : 0x2545f491;
      let smooth = 0;
      let energy = 0;
      for (let i = 0; i < length; i++) {
        seed = Math.imul(seed, 1664525) + 1013904223 | 0;
        smooth += (seed / 2147483648 - smooth) * 0.25;
        // Falls 60 dB over the length of the tail.
        data[i] = smooth * Math.exp(-6.9 * i / length);
        energy += data[i] * data[i];
      }
      // Unit energy, so `airLevel` means the same thing at every sample rate.
      const scale = 1 / Math.sqrt(energy);
      for (let i = 0; i < length; i++) data[i] *= scale;
    }
    const air = ctx.createConvolver();
    air.normalize = false;
    air.buffer = impulse;
    const wet = ctx.createGain();
    wet.gain.value = airLevel;
    input.connect(air).connect(wet).connect(master);
  }

  // One soft note; `bend` glides every partial by the same ratio.
  function chime(start, frequency, bend) {
    for (const [ratio, level, decay] of partials) {
      const length = note.duration * decay;
      const osc = ctx.createOscillator();
      osc.frequency.setValueAtTime(frequency * ratio * bend.from, start);
      osc.frequency.exponentialRampToValueAtTime(frequency * ratio * bend.to, start + bend.time);
      const gain = ctx.createGain();
      envelope(gain.gain, start, note.peak * level, note.attack, length);
      osc.connect(gain).connect(input);
      voice(osc, [osc, gain], start, length);
    }
  }

  // The full note with its upper partials; a gesture may answer with a second note.
  function playPress(pitch, bend) {
    if (!canPlay()) return;
    try {
      const now = ctx.currentTime;
      chime(now, pitch, bend);
      if (bend.then) chime(now + 0.085, pitch * bend.then, gestures.hold);
    } catch {
      // Audio failures never block the interaction.
    }
  }

  function silence() {
    generation++;
    if (!master) return;
    const now = ctx.currentTime;
    master.gain.cancelScheduledValues(now);
    master.gain.setValueAtTime(0, now);
    voices.forEach(source => {
      try {
        source.stop();
      } catch {
        // Already stopped.
      }
    });
  }

  // ---------- Sound switches ----------
  function syncToggles() {
    document.querySelectorAll('[data-icon-sound]').forEach(toggle => {
      toggle.hidden = !AudioCtor;
      toggle.setAttribute('aria-pressed', String(enabled));
      toggle.title = `Plays a short sound when you tap status icons. Off by default. ${enabled ? 'Turn off icon sounds.' : 'Turn on icon sounds.'}`;
    });
  }

  function setEnabled(on) {
    enabled = on;
    syncToggles();
    if (!on) silence();
    else if (master) master.gain.setValueAtTime(1, ctx.currentTime);
  }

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
    if (control.matches('[data-icon-sound]')) {
      return control.querySelector(control.getAttribute('aria-pressed') === 'true' ? '.icon-sound__on .ic-icon' : '.icon-sound__off .ic-icon');
    }
    if (control.matches('.window-card .stretched-link')) {
      return control.parentElement.querySelector(':scope > .card-chevron .ic-icon');
    }
    if (control.matches('.office-toggle')) return control.querySelector('.office-indicator .ic-icon');
    if (control.matches('.map-panel__office')) return control.querySelector('.map-panel__office-chevron .ic-icon');
    return control.querySelector('.ic-icon, .map-pin__svg');
  }

  // Every control can sound; only controls with a glyph also move.
  function resolve(target) {
    const control = target instanceof Element ? target.closest(controlSelector) : null;
    if (!control || isDisabled(control)) return null;
    return { control, glyph: glyphFor(control) };
  }

  function pitchFor(hit) {
    if (hit.control.matches('.map-pin-wrap') || hit.glyph?.closest('.map-pin__svg')) return mapPitch;
    if (hit.control.matches('input')) return pitchByIcon.check;
    return pitchByIcon[hit.glyph?.dataset.icon] ?? defaultPitch;
  }

  // Read before the click is handled: a disclosure still reports the state it is leaving.
  function bendFor(hit) {
    const control = hit.control;
    if (control.matches('summary')) return control.parentElement.open ? gestures.fall : gestures.rise;
    const expanded = control.getAttribute('aria-expanded');
    if (expanded) return expanded === 'true' ? gestures.fall : gestures.rise;
    // A box's click arrives after it has toggled.
    if (control.matches('input')) return control.checked ? gestures.rise : gestures.fall;
    const icon = hit.glyph?.dataset.icon;
    if (riseIcons.has(icon)) return gestures.rise;
    return fallIcons.has(icon) ? gestures.fall : gestures.hold;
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

  // ---------- Hover (mouse and hover-capable pen only; motion, never sound) ----------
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
    unlock();
  }, true);

  document.addEventListener('keydown', event => {
    if (!event.isTrusted) return;
    keyboardChip = event.target.matches('.chip-row input') && (event.key === ' ' || event.key.startsWith('Arrow'));
    if (event.key !== 'Enter' && event.key !== ' ' && !keyboardChip) return;
    // Div markers have no native keyboard click.
    if (event.key === 'Enter' && !event.repeat && event.target.matches('#campus-map .map-pin-wrap')) {
      const pin = resolve(event.target);
      if (pin) activate(pin);
    } else {
      unlock();
    }
  }, true);

  function activate(hit) {
    if (hit.glyph) pressGlyph(hit.glyph);
    if (shown(hit.control)) unlock(pitchFor(hit), bendFor(hit));
  }

  document.addEventListener('click', event => {
    if (!event.isTrusted || !(event.target instanceof Element)) return;
    const toggle = event.target.closest('[data-icon-sound]');
    if (toggle) {
      if (isDisabled(toggle) || !AudioCtor) return;
      setEnabled(!enabled);
      try {
        localStorage.setItem(storageKey, enabled ? '1' : '0');
      } catch {
        // Keep the page-local preference.
      }
      pressGlyph(glyphFor(toggle));
      if (enabled) unlock(confirmPitch, gestures.confirm);
      return;
    }
    // Radio clicks forwarded from a chip label: the label click already played.
    if (event.target.matches('.chip-row input')) return;
    const hit = resolve(event.target);
    if (!hit) return;
    // Dragging a pin is silent.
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

  // Other tabs share the preference; hidden tabs stay quiet.
  window.addEventListener('storage', event => {
    if (event.key !== storageKey || !AudioCtor) return;
    setEnabled(event.newValue === '1');
  });

  document.addEventListener('visibilitychange', () => {
    if (document.hidden) silence();
    else if (enabled && master) master.gain.setValueAtTime(1, ctx.currentTime);
  });

  syncToggles();
})();
