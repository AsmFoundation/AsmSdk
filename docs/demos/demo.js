// demo.js - the Wasm Demos' only script: it starts each demo module on the page and does nothing
// else that a module could. Everything a demo does (its simulation, its drawing, its colours, what
// the pointer means) is in the module, hand-written WebAssembly built by AsmSdk
// (samples/WasmDemos); a browser can only start WebAssembly from JavaScript and only let
// JavaScript touch a canvas, so this script loads the module, hands it the pointer, the wheel, the
// buttons and the theme, and copies the frame the module drew into the canvas. Every module
// exports the same interface (demo.map):
//   demo_init(width, height) -> frame address   demo_theme(dark)
//   demo_resize(width, height) -> frame address demo_state() -> state address (for check.mjs)
//   demo_pointer(x, y, buttons)                  demo_wheel(x, y, delta)
//   demo_command(command)                        demo_frame() -> work done
// Each demo is a <div class="wasm-demo" data-module="life.wasm" data-unit="cells">, holding a
// canvas (its size is the frame's), controls with data-command (a button sends its data-command
// when pressed; a <select data-command> sends the chosen option's value, as the swarm's particle
// count does), a .wasm-demo-numbers element for the live figures (the work per second the module
// reports, timed around demo_frame alone, on the page's one thread, one core, as AsmFoundation
// states every speed figure), and a row of .wasm-demo-gesture items: the mouse and wheel gestures,
// each with a data-hint sentence.
//
// The page's own chrome round the module, also here (the owner's requests of 2026-12-01, asked
// twice: the second time with "YOU DID NOT DO WHAT I ASKED"):
//   - a first-use hint in the middle of the frame, a drawing built from the gesture row: per
//     gesture a large mouse whose button, wheel or arrows flash, a trail when the gesture drags,
//     and its sentence; it goes at the first press, click, choice or wheel turn anywhere on the
//     demo (the frame or its controls), the Full screen buttons excepted, so a demo opened full
//     screen still shows it, in the middle of the screen;
//   - Full screen, twice: a button on the frame's corner and one in the strip. The demo, frame and
//     strip, fills the screen; Esc (the browser's own key) or either button leaves. Where the
//     browser has no Fullscreen API or refuses it (an iPhone, a frame without allowfullscreen,
//     a headless browser), the demo fills the window instead, and Esc leaves that too. Either
//     way the module then draws at the screen's own size (demo_resize: the canvas's displayed
//     size in device pixels, up to 3840 x 2160), not the page's frame scaled up;
//   - tabs (.wasm-demo-tabs, the overview's six demos): a tab shows its panel and hides the others;
//   - each demo starts the first time it is shown (a hidden tab's waits), and steps only while it
//     is shown, so six demos on one page cost what the one on screen costs.

/**
 * Formats a rate in words: 13.3 billion, 92 million, 840,000.
 * @param {number} perSecond the rate.
 * @returns {string} the rate, rounded to three figures.
 */
function words(perSecond) {
  if (perSecond >= 1e9) return `${(perSecond / 1e9).toPrecision(3)} billion`;
  if (perSecond >= 1e6) return `${(perSecond / 1e6).toPrecision(3)} million`;
  return Math.round(perSecond).toLocaleString('en-US');
}

/**
 * Whether the docs show their dark theme: DocFX's modern template sets data-bs-theme on <html>,
 * from the reader's OS setting ("auto", this site's default) or from its theme switch.
 * @returns {boolean} true for dark.
 */
function isDark() {
  return document.documentElement.getAttribute('data-bs-theme') === 'dark';
}

/**
 * Whether an element is shown: not display:none itself or through an ancestor (a hidden tab's
 * panel). getClientRects is empty exactly then; unlike offsetParent it is not empty for a fixed or
 * full-screen element.
 * @param {Element} element the element.
 * @returns {boolean} true when it has a box on the page.
 */
function shown(element) {
  return element.getClientRects().length > 0;
}

/**
 * Loads a module: streaming when the server sends application/wasm, else from the bytes (some
 * local servers send another type, which instantiateStreaming refuses).
 * @param {string} url the .wasm file, relative to the page.
 * @returns {Promise<WebAssembly.Exports>} the module's exports (it imports nothing).
 * @throws {Error} the file cannot be fetched, or is not a valid module.
 */
async function load(url) {
  try {
    return (await WebAssembly.instantiateStreaming(fetch(url), {})).instance.exports;
  } catch {
    const response = await fetch(url);
    if (!response.ok) throw new Error(`${url}: ${response.status}`);
    return (await WebAssembly.instantiate(await response.arrayBuffer(), {})).instance.exports;
  }
}

/**
 * The first-use hint's mouse, drawn once for every gesture (viewBox 120 x 120, the mouse 52 x 88
 * in its middle): the body, its two buttons and its wheel, then the marks a gesture adds round it,
 * the scroll chevrons, the move arrows and the drag trail. All parts are always in the drawing;
 * main.css shows the ones a gesture uses (data-mouse, data-drag on its item) and flashes the part
 * it presses. The lit buttons come before the lines and the outline, which stay on top of them.
 * The quarter arcs share the body's corner centres, (60, 40), so a lit button fills its corner.
 */
const MOUSE = `<svg class="wasm-demo-mouse" viewBox="0 0 120 120" aria-hidden="true" focusable="false">
<g class="wasm-demo-mouse-move"><path d="M25 58H7M13 52L7 58L13 64"/><path d="M95 58H113M107 52L113 58L107 64"/><path d="M60 11V1M54 7L60 1L66 7"/></g>
<rect class="wasm-demo-mouse-body" x="34" y="14" width="52" height="88" rx="26"/>
<path class="wasm-demo-mouse-left" d="M60 14A26 26 0 0 0 34 40V50H60Z"/>
<path class="wasm-demo-mouse-right" d="M60 14A26 26 0 0 1 86 40V50H60Z"/>
<rect class="wasm-demo-mouse-wheel" x="55" y="22" width="10" height="18" rx="5"/>
<path class="wasm-demo-mouse-lines" d="M34 50H86M60 14V22M60 40V50"/>
<rect class="wasm-demo-mouse-outline" x="34" y="14" width="52" height="88" rx="26"/>
<g class="wasm-demo-mouse-scroll"><path d="M97 41L105 33L113 41"/><path d="M97 55L105 63L113 55"/></g>
<g class="wasm-demo-mouse-drag"><path d="M90 103Q111 100 112 77"/><path d="M106 83L112 75L118 83"/></g>
</svg>`;

/**
 * Wraps the canvas in a stage and lays the first-use hint in its middle: a drawing with one item
 * per gesture of the demo's row, the large mouse (MOUSE) with the part the gesture uses flashing
 * (its data-mouse; data-drag adds the moving trail) over the gesture's data-hint sentence. Up to
 * three items a row (four make two rows of two). Gestures without a hint are left out; a row
 * without any adds no hint. The hint is a copy of the row, so it is hidden from screen readers
 * (aria-hidden), and it lets the pointer through to the canvas: start() dismisses it at the first
 * use of the demo.
 * @param {HTMLElement} root the demo's .wasm-demo element.
 * @param {HTMLCanvasElement} canvas its canvas.
 * @returns {function(): void} the dismissal (nothing once dismissed, or when there is no hint).
 */
function addHint(root, canvas) {
  const stage = document.createElement('div');
  stage.className = 'wasm-demo-stage';
  canvas.replaceWith(stage);
  stage.append(canvas);
  const gestures = [...root.querySelectorAll('.wasm-demo-gesture[data-hint]')];
  if (gestures.length === 0) return () => {};
  const hint = document.createElement('div');
  hint.className = 'wasm-demo-hint';
  hint.setAttribute('aria-hidden', 'true');
  // The fewest rows of at most three, as even as they go: 4 -> 2 + 2, 5 -> 3 + 2, 6 -> 3 + 3.
  const rows = Math.ceil(gestures.length / 3);
  hint.style.setProperty('--wasm-demo-hint-columns', String(Math.ceil(gestures.length / rows)));
  for (const gesture of gestures) {
    const item = document.createElement('div');
    item.className = 'wasm-demo-hint-item';
    item.dataset.mouse = gesture.dataset.mouse;
    if (gesture.dataset.drag !== undefined) item.dataset.drag = '';
    item.innerHTML = MOUSE;
    const sentence = document.createElement('span');
    sentence.textContent = gesture.dataset.hint;
    item.append(sentence);
    hint.append(item);
  }
  stage.append(hint);
  let done = false;
  return () => {
    if (done) return;
    done = true;
    hint.classList.add('wasm-demo-hint-gone');
    // The fade is CSS's; the element goes once it ends (or at once when motion is reduced).
    setTimeout(() => hint.remove(), 400);
  };
}

/** The corner button's drawings (24 x 24, stroked): four corners pointing out, to enter full screen. */
const EXPAND = 'M3 9V3H9M15 3H21V9M21 15V21H15M9 21H3V15';
/** The same corners pointing in, to leave it. */
const COLLAPSE = 'M9 3V9H3M15 3V9H21M21 15H15V21M3 15H9V21';

/**
 * Adds full screen to the demo, as two buttons: one on the frame's top right corner (where a video
 * player has it, so it is found without reading the strip) and "Full screen" at the end of the
 * strip. Either one fills the screen with the whole demo, frame and strip, and leaves it again;
 * Esc leaves too. The browser's Fullscreen API comes first (unprefixed, else Safari's
 * webkit-prefixed one, which answers by events instead of a promise). Where it is missing (an
 * iPhone's Safari has it for video only) or refuses (a frame without allowfullscreen, a headless
 * browser), the demo fills the browser's window instead: a fixed box over the page, the page's own
 * scrolling stopped, left by Esc or either button like the real thing. Both buttons always name
 * the way they go ("Exit full screen (Esc)" while on).
 * @param {HTMLElement} root the demo's .wasm-demo element.
 * @param {HTMLElement} stage the stage addHint wrapped round the canvas: the corner button's place.
 */
function addFullScreen(root, stage) {
  const enter = root.requestFullscreen || root.webkitRequestFullscreen;
  const leave = document.exitFullscreen || document.webkitExitFullscreen;
  /**
   * The element shown full screen now, prefixed or not.
   * @returns {Element|null} it, or null.
   */
  const current = () => document.fullscreenElement || document.webkitFullscreenElement || null;
  /**
   * Whether this demo fills the screen (the browser's full screen) or the window (the stand-in).
   * @returns {boolean} true while either is on.
   */
  const isOn = () => current() === root || root.classList.contains('wasm-demo-full');
  const corner = document.createElement('button');
  corner.type = 'button';
  corner.className = 'wasm-demo-fs wasm-demo-fs-corner';
  corner.innerHTML = `<svg viewBox="0 0 24 24" aria-hidden="true" focusable="false"><path d="${EXPAND}"/></svg>`;
  const strip = document.createElement('button');
  strip.type = 'button';
  strip.className = 'wasm-demo-fs';
  /**
   * Puts both buttons' words and the corner's drawing in step with the demo, however it changed
   * (a button, Esc, the browser). The words name the action, so the buttons carry no aria-pressed:
   * a toggle's name must not change with its state (WAI-ARIA's button pattern), and these do.
   */
  const sync = () => {
    const on = isOn();
    const label = on ? 'Exit full screen (Esc)' : 'Full screen';
    strip.textContent = label;
    corner.setAttribute('aria-label', label);
    corner.title = label;
    corner.querySelector('path').setAttribute('d', on ? COLLAPSE : EXPAND);
  };
  /**
   * The stand-in for a browser without full screen: the demo as a fixed box over the whole window.
   * @param {boolean} on true to fill the window, false to put the demo back into the page.
   */
  const fillWindow = (on) => {
    root.classList.toggle('wasm-demo-full', on);
    document.documentElement.classList.toggle('wasm-demo-full-open', on);
    sync();
  };
  // Safari's prefixed request returns nothing; its refusal arrives as webkitfullscreenerror, which
  // must turn into the stand-in only for a request this demo made.
  let prefixedAsk = false;
  /** One press of either button: leave whichever full screen is on, else ask for the browser's. */
  const toggle = () => {
    if (root.classList.contains('wasm-demo-full')) {
      fillWindow(false);
      return;
    }
    if (current() === root) {
      const result = leave.call(document);
      // Leaving is not refused in practice; the promise is still caught, never left unhandled.
      if (result && typeof result.catch === 'function') result.catch(() => {});
      return;
    }
    if (!enter) {
      fillWindow(true);
      return;
    }
    const result = enter.call(root);
    if (result && typeof result.catch === 'function') {
      result.catch(() => fillWindow(true));
    } else {
      prefixedAsk = true;
    }
  };
  corner.addEventListener('click', toggle);
  strip.addEventListener('click', toggle);
  document.addEventListener('fullscreenchange', sync);
  document.addEventListener('webkitfullscreenchange', () => {
    prefixedAsk = false;
    sync();
  });
  document.addEventListener('webkitfullscreenerror', () => {
    if (!prefixedAsk) return;
    prefixedAsk = false;
    fillWindow(true);
  });
  // The browser leaves its own full screen at Esc; the stand-in is this script's, so this does.
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && root.classList.contains('wasm-demo-full')) fillWindow(false);
  });
  sync();
  stage.append(corner);
  root.querySelector('.wasm-demo-controls')?.append(strip);
}

/**
 * Starts one demo: instantiates its module, wires the canvas, the controls and the theme to it,
 * and runs it, one demo_frame per animation frame, while the page is visible and the demo shown.
 * @param {HTMLElement} root the demo's .wasm-demo element.
 * @returns {Promise<void>} once it runs; a failure is shown in the numbers line, not thrown.
 */
async function start(root) {
  const canvas = root.querySelector('canvas');
  const numbers = root.querySelector('.wasm-demo-numbers');
  const unit = root.dataset.unit || 'steps';
  const dismiss = addHint(root, canvas);
  addFullScreen(root, canvas.parentElement);
  // The hint stays until the reader first uses the demo: a press anywhere on it (the frame or a
  // control), a click (a key's too: Enter or Space on a button), a choice, or (below) a wheel turn
  // on a frame that takes the wheel. Capture, so a handler that stops the event cannot keep the
  // hint up. The Full screen buttons are not a use: a demo opened full screen still shows it.
  /**
   * Dismisses the hint unless the event came from a Full screen button.
   * @param {Event} event a pointerdown, click or change inside the demo.
   */
  const used = (event) => {
    if (!(event.target instanceof Element) || !event.target.closest('.wasm-demo-fs')) dismiss();
  };
  for (const type of ['pointerdown', 'click', 'change']) root.addEventListener(type, used, true);
  let m;
  try {
    m = await load(root.dataset.module);
  } catch (error) {
    numbers.textContent = `The demo could not start: ${error.message}`;
    return;
  }
  // The page's size (the canvas's own, 960 x 540) is the module's from demo_init on; full screen
  // draws at another (resize below), so the frame's size and address change.
  const pageW = canvas.width, pageH = canvas.height;
  let w = pageW, h = pageH;
  let frame = m.demo_init(w, h);
  if (frame === 0) {
    numbers.textContent = `The demo refused a ${w} x ${h} frame.`;
    return;
  }
  m.demo_theme(isDark() ? 1 : 0);
  new MutationObserver(() => m.demo_theme(isDark() ? 1 : 0))
    .observe(document.documentElement, { attributes: true, attributeFilter: ['data-bs-theme'] });

  const context = canvas.getContext('2d');
  /**
   * Maps a pointer or wheel event to frame pixels: the canvas is scaled by CSS to the page's width,
   * and in full screen the frame has the screen's own size (each module brings these back to its
   * own units).
   * @param {MouseEvent} event the event.
   * @returns {number[]} x and y in the frame.
   */
  const at = (event) => {
    const box = canvas.getBoundingClientRect();
    return [(event.clientX - box.left) * w / box.width, (event.clientY - box.top) * h / box.height];
  };

  // Full screen draws at the screen's own size (the owner's request of 2026-12-01, "Full screen
  // should increase the render size to full screen and not just upscale"): while the demo fills
  // the screen (the browser's full screen or demo.js's stand-in), the module draws as many device
  // pixels as main.css gives the frame there (down to a multiple of 32), and the stage and the
  // strip take exactly that size, so one frame pixel is one screen pixel; on the page, it draws
  // the page's 960 x 540 again. A ResizeObserver on the demo and the window's resize event see
  // every change: entering, leaving, a window resized or moved to another screen while full.
  /**
   * Whether the demo fills the screen or the window.
   * @returns {boolean} true while full.
   */
  const isFull = () => (document.fullscreenElement || document.webkitFullscreenElement) === root
    || root.classList.contains('wasm-demo-full');
  /**
   * Draws the demo at a new size: the module's demo_resize (its simulation kept, its memory grown
   * when the size needs more), then the canvas's own size. Nothing changes when the module refuses
   * the size (more memory than it can grow to): the frame is then scaled, as before.
   * @param {number} width the new width: a multiple of 32 (every module takes it), up to 3840.
   * @param {number} height the new height, up to 2160.
   */
  const resize = (width, height) => {
    if (width === w && height === h) return;
    const address = m.demo_resize(width, height);
    if (address === 0) return;
    frame = address;
    w = width;
    h = height;
    canvas.width = w;
    canvas.height = h;
  };
  const stage = canvas.parentElement, bar = root.querySelector('.wasm-demo-bar');
  /**
   * The frame's size in full screen, in device pixels: as wide as main.css lets the frame be there
   * (min(the demo's inner width, (100vh - 9rem) x 16 / 9): the same rule, read in CSS pixels), times
   * the device pixel ratio, down to a multiple of 32 (the ray marcher's blocks; the others take 4),
   * at most 3840; 16:9 as the frame is shown.
   * @returns {number[]} the width and the height.
   */
  const fullSize = () => {
    const style = getComputedStyle(root);
    const inner = root.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize);
    const css = Math.min(inner, (window.innerHeight - 9 * rem) * 16 / 9);
    const width = Math.max(32, Math.min(3840, Math.floor(css * (window.devicePixelRatio || 1) / 32) * 32));
    return [width, width * 9 / 16];
  };
  /**
   * Sizes the frame for where the demo is. Full: the screen's own pixels (fullSize), and the stage
   * and the strip exactly the frame's size in CSS pixels, so the browser shows each frame pixel on
   * one screen pixel rather than scaling it. On the page: the page's size, the stylesheet's widths.
   */
  const fit = () => {
    if (isFull()) {
      const [width, height] = fullSize();
      resize(width, height);
      const cssWidth = `${w / (window.devicePixelRatio || 1)}px`;
      stage.style.width = cssWidth;
      if (bar) bar.style.width = cssWidth;
    } else {
      stage.style.width = '';
      if (bar) bar.style.width = '';
      resize(pageW, pageH);
    }
  };
  let fitting = false;
  /** Fits the frame once the current frame is done: a window being dragged reports every step. */
  const refit = () => {
    if (fitting) return;
    fitting = true;
    requestAnimationFrame(() => {
      fitting = false;
      fit();
    });
  };
  new ResizeObserver(refit).observe(root);
  window.addEventListener('resize', refit);
  for (const type of ['pointerdown', 'pointermove', 'pointerup']) {
    canvas.addEventListener(type, (event) => {
      // A press on the frame has already dismissed the hint (the demo's capture listener above).
      if (type === 'pointerdown') canvas.setPointerCapture(event.pointerId);
      const [x, y] = at(event);
      m.demo_pointer(x, y, event.buttons);
    });
  }
  canvas.addEventListener('pointerleave', () => m.demo_pointer(-1, -1, 0));
  canvas.addEventListener('contextmenu', (event) => event.preventDefault());
  if (root.dataset.wheel !== undefined) {
    // Only the demos whose wheel does something take it from the page's scrolling; on the others
    // the wheel scrolls the page past the demo, which is not a use, so it leaves the hint up.
    canvas.addEventListener('wheel', (event) => {
      event.preventDefault();
      dismiss();
      const [x, y] = at(event);
      m.demo_wheel(x, y, event.deltaY);
    }, { passive: false });
  }
  for (const control of root.querySelectorAll('[data-command]')) {
    if (control instanceof HTMLSelectElement) {
      // A choice: the chosen option's value is the command. It is sent once now as well, because
      // a browser can restore the last choice on a reload, and the module starts at its default.
      const choose = () => m.demo_command(Number(control.value));
      control.addEventListener('change', choose);
      choose();
    } else {
      control.addEventListener('click', () => m.demo_command(Number(control.dataset.command)));
    }
  }

  let work = 0, busy = 0, frames = 0, shownAt = performance.now(), last = '';
  /**
   * One animation frame: the module's step and drawing, timed; the frame copied to the canvas;
   * the figures refreshed twice a second. Skipped while the page is hidden or the demo is not
   * shown (another tab): a demo nobody sees costs nothing.
   */
  const tick = () => {
    if (!document.hidden && shown(root)) {
      const before = performance.now();
      const done = m.demo_frame();
      busy += performance.now() - before;
      work += done;
      frames++;
      // The memory grows when full screen needs more, which detaches the old buffer: a view is made
      // from the current one each frame.
      context.putImageData(new ImageData(new Uint8ClampedArray(m.memory.buffer, frame, w * h * 4), w, h), 0, 0);
      const now = performance.now();
      if (now - shownAt > 500) {
        if (work > 0) {
          // Away from the page's size (full screen), the figures say the size they were drawn at.
          const size = w === pageW && h === pageH ? '' : ` at ${w} x ${h}`;
          last = `One core: ${words(work / busy * 1000)} ${unit} a second, ${(busy / frames).toFixed(1)} ms a frame${size}.`;
          numbers.textContent = last;
        } else if (last) {
          numbers.textContent = `${last} ${root.dataset.idle || 'Paused.'}`;
        }
        work = 0; busy = 0; frames = 0; shownAt = now;
      }
    }
    requestAnimationFrame(tick);
  };
  requestAnimationFrame(tick);
}

/**
 * Wires one set of tabs (the ARIA tabs pattern): a [role=tab] button shows the [role=tabpanel] its
 * aria-controls names and hides the rest; Left and Right (wrapping), Home and End move between the
 * tabs. The page's address keeps the shown tab (#swarm), and an address naming a tab shows it.
 * @param {HTMLElement} container the .wasm-demo-tabs element.
 */
function wireTabs(container) {
  const tabs = [...container.querySelectorAll('[role="tab"]')];
  /**
   * Shows one tab's panel.
   * @param {HTMLElement} tab the tab.
   * @param {boolean} focus whether to move the keyboard focus to it (keyboard moves do).
   * @param {boolean} remember whether to put its name in the page's address.
   */
  const select = (tab, focus, remember) => {
    for (const other of tabs) {
      const on = other === tab;
      other.setAttribute('aria-selected', String(on));
      other.tabIndex = on ? 0 : -1;
      document.getElementById(other.getAttribute('aria-controls')).hidden = !on;
    }
    if (focus) tab.focus();
    if (remember) history.replaceState(null, '', `#${tab.dataset.name}`);
  };
  for (const tab of tabs) {
    tab.addEventListener('click', () => select(tab, false, true));
    tab.addEventListener('keydown', (event) => {
      const i = tabs.indexOf(tab);
      const next = { ArrowRight: tabs[(i + 1) % tabs.length], ArrowLeft: tabs[(i + tabs.length - 1) % tabs.length],
        Home: tabs[0], End: tabs[tabs.length - 1] }[event.key];
      if (!next) return;
      event.preventDefault();
      select(next, true, true);
    });
  }
  const named = tabs.find((tab) => `#${tab.dataset.name}` === location.hash);
  select(named || tabs.find((tab) => tab.getAttribute('aria-selected') === 'true') || tabs[0], false, false);
  // A link to another tab of the page already open changes only the address's hash (no reload).
  window.addEventListener('hashchange', () => {
    const tab = tabs.find((t) => `#${t.dataset.name}` === location.hash);
    if (tab) select(tab, false, false);
  });
}

for (const container of document.querySelectorAll('.wasm-demo-tabs')) wireTabs(container);
// Each demo starts the first time it comes into view: at once for a page's own demo, and for a
// tab's when the tab is chosen (a hidden panel has no box, so it never intersects).
const appear = new IntersectionObserver((entries) => {
  for (const entry of entries) {
    if (!entry.isIntersecting) continue;
    appear.unobserve(entry.target);
    start(entry.target);
  }
}, { rootMargin: '200px' });
for (const root of document.querySelectorAll('.wasm-demo')) appear.observe(root);
