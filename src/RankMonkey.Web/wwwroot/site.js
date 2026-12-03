(function () {
  'use strict';

  function store(key, value) {
    try {
      if (value === undefined) return localStorage.getItem(key);
      if (value === null) localStorage.removeItem(key); else localStorage.setItem(key, value);
    } catch (e) { return null; }
  }

  function track(name, extra) {
    var body = { name: name };
    if (extra) { body.slug = extra.slug || null; body.statId = extra.statId ? parseInt(extra.statId, 10) : null; }
    fetch('/e', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
      keepalive: true
    }).catch(function () {});
  }

  // Confirm before destructive form posts.
  document.querySelectorAll('form[data-confirm]').forEach(function (form) {
    form.addEventListener('submit', function (e) {
      if (!window.confirm(form.dataset.confirm)) e.preventDefault();
    });
  });

  // Theme toggle. Night is the default.
  var themeBtn = document.getElementById('theme-toggle');
  function applyTheme(theme) {
    document.documentElement.dataset.theme = theme;
    var meta = document.querySelector('meta[name=theme-color]');
    if (meta) meta.content = theme === 'day' ? '#F5F7FA' : '#0B0F14';
    if (themeBtn) themeBtn.setAttribute('aria-label', theme === 'day' ? 'Switch to night theme' : 'Switch to day theme');
  }
  applyTheme(document.documentElement.dataset.theme || 'night');
  if (themeBtn) {
    themeBtn.addEventListener('click', function () {
      var next = document.documentElement.dataset.theme === 'day' ? 'night' : 'day';
      applyTheme(next);
      store('rm-theme', next === 'day' ? 'day' : null);
    });
  }

  // A yes/no select that shows a section only when it's "true" (the section stays visible without JavaScript).
  document.querySelectorAll('select[data-reveals]').forEach(function (select) {
    var target = document.getElementById(select.dataset.reveals);
    if (!target) return;
    function show() { target.hidden = select.value !== 'true'; }
    select.addEventListener('change', show);
    show();
  });

  // Custom stat: list only the units of the chosen measurement. Options are rebuilt rather than hidden,
  // because phones ignore hidden options in their pickers.
  document.querySelectorAll('select[data-measure]').forEach(function (measure) {
    var unit = measure.closest('details, form').querySelector('select[data-unit]');
    if (!unit) return;
    var groups = Array.prototype.map.call(unit.querySelectorAll('optgroup'), function (g) {
      return { key: g.dataset.measure, options: Array.prototype.slice.call(g.children) };
    });
    function show() {
      var group = groups.find(function (g) { return g.key === measure.value; }) || groups[0];
      var keep = group.options.some(function (o) { return o.value === unit.value; }) ? unit.value : group.options[0].value;
      unit.replaceChildren.apply(unit, group.options);
      unit.value = keep;
    }
    measure.addEventListener('change', show);
    show();
  });

  // Stat picker: stay within the group's limit, and "Add all" per category.
  document.querySelectorAll('fieldset.picker').forEach(function (picker) {
    var max = parseInt(picker.dataset.max, 10);
    var boxes = Array.prototype.slice.call(picker.querySelectorAll('input[type=checkbox]:not([data-locked="1"])'));
    var total = picker.querySelector('[data-picked-total]');
    function sync() {
      var full = boxes.filter(function (b) { return b.checked; }).length >= max;
      boxes.forEach(function (b) { b.disabled = full && !b.checked; });
      // Closed categories still say how many of their stats are picked.
      var all = 0;
      picker.querySelectorAll('.pack').forEach(function (pack) {
        var inPack = pack.querySelectorAll('input[type=checkbox]');
        var n = Array.prototype.filter.call(inPack, function (b) { return b.checked; }).length;
        all += n;
        var count = pack.querySelector('[data-pack-count]');
        if (count) count.textContent = n > 0 ? n + ' picked' : inPack.length + ' stats';
      });
      if (total) total.textContent = all > 0 ? '· ' + all + ' picked' : '';
    }
    boxes.forEach(function (b) { b.addEventListener('change', sync); });
    picker.querySelectorAll('.pack').forEach(function (pack) {
      var btn = pack.querySelector('.pack-all');
      if (!btn) return;
      btn.addEventListener('click', function () {
        pack.querySelectorAll('input[type=checkbox]:not([data-locked="1"])').forEach(function (b) {
          if (!b.disabled) b.checked = true;
          sync();
        });
      });
    });
    sync();
  });

  // Share blocks.
  document.querySelectorAll('section.share').forEach(function (share) {
    var url = share.dataset.url;
    var ctx = { slug: share.dataset.slug, statId: share.dataset.stat };
    var withRank = share.querySelector('.share-rank');
    var preview = share.querySelector('.preview');
    var wa = share.querySelector('.share-wa');
    var copy = share.querySelector('.share-copy');
    var native = share.querySelector('.share-native');

    function text() {
      return withRank && withRank.checked ? share.dataset.textRank : share.dataset.text;
    }
    function refresh() {
      preview.textContent = text();
      wa.href = 'https://wa.me/?text=' + encodeURIComponent(text() + ' ' + url);
    }

    if (withRank) withRank.addEventListener('change', refresh);
    wa.addEventListener('click', function () { track('share_whatsapp', ctx); });

    copy.addEventListener('click', function () {
      var label = copy.textContent;
      navigator.clipboard.writeText(url).then(function () {
        copy.textContent = 'Copied';
        setTimeout(function () { copy.textContent = label; }, 1500);
        track('share_copy', ctx);
      }).catch(function () {
        window.prompt('Copy this link', url);
      });
    });

    if (navigator.share) {
      native.hidden = false;
      native.addEventListener('click', function () {
        navigator.share({ text: text(), url: url }).then(function () { track('share_native', ctx); }).catch(function () {});
      });
    }
  });

  // Offline support and installability.
  if ('serviceWorker' in navigator) {
    window.addEventListener('load', function () {
      navigator.serviceWorker.register('/sw.js').catch(function () {});
    });
  }

  // Install prompt: offered to signed-in people who aren't already using the installed app.
  var banner = document.getElementById('install');
  if (!banner) return;

  var standalone = window.matchMedia('(display-mode: standalone)').matches || window.navigator.standalone === true;
  var signedIn = document.body.dataset.signedIn === '1';
  var dismissedAt = parseInt(store('rm-install-dismissed') || '0', 10);
  var snoozed = Date.now() - dismissedAt < 14 * 24 * 3600 * 1000;
  var ua = navigator.userAgent;
  var isIos = /iPhone|iPad|iPod/.test(ua) || (/Macintosh/.test(ua) && navigator.maxTouchPoints > 1);
  var isIosSafari = isIos && /Safari/.test(ua) && !/CriOS|FxiOS|EdgiOS/.test(ua);
  var yes = document.getElementById('install-yes');
  var no = document.getElementById('install-no');
  var bodyText = document.getElementById('install-body');
  var deferred = null;

  function show() {
    if (!banner.hidden) return;
    banner.hidden = false;
    track('install_prompt_shown');
  }
  function hide() { banner.hidden = true; }

  no.addEventListener('click', function () {
    store('rm-install-dismissed', String(Date.now()));
    track('install_dismissed');
    hide();
  });

  window.addEventListener('appinstalled', function () {
    track('installed');
    store('rm-install-dismissed', String(Date.now()));
    hide();
  });

  if (standalone || !signedIn || snoozed) return;

  if (isIosSafari) {
    // iOS has no install event: explain the two taps instead.
    bodyText.textContent = 'Tap the Share button, then "Add to Home Screen".';
    yes.hidden = true;
    no.textContent = 'Got it';
    setTimeout(show, 1500);
    return;
  }

  // Chrome, Edge and Android browsers: hold the browser's own prompt and offer ours.
  window.addEventListener('beforeinstallprompt', function (e) {
    e.preventDefault();
    deferred = e;
    setTimeout(show, 1500);
  });

  yes.addEventListener('click', function () {
    if (!deferred) { hide(); return; }
    deferred.prompt();
    deferred.userChoice.then(function (choice) {
      track(choice.outcome === 'accepted' ? 'install_accepted' : 'install_dismissed');
      if (choice.outcome !== 'accepted') store('rm-install-dismissed', String(Date.now()));
      deferred = null;
      hide();
    });
  });
})();
