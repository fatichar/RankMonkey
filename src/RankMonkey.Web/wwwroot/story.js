// Draws a 1080x1920 picture of your rank for WhatsApp status or an Instagram story,
// then hands it to the phone's share sheet, or offers it as a download on desktop.
(function () {
  'use strict';

  var section = document.querySelector('section.story');
  if (!section) return;

  var card = JSON.parse(section.dataset.card);
  var make = section.querySelector('.story-make');
  var save = section.querySelector('.story-save');
  var hint = section.querySelector('.story-hint');
  var preview = section.querySelector('.story-preview');
  var img = preview.querySelector('img');
  var file = null;

  var W = 1080, H = 1920;
  var C = { bg: '#0B0F14', card: '#151B23', line: '#263040', ink: '#F4F7FA', muted: '#8E9BAD', lime: '#C6FF3D', hot: '#FF5C39' };
  var DISPLAY = '"Barlow Condensed", "Arial Narrow", sans-serif';
  var BODY = 'Inter, system-ui, sans-serif';

  function track(name) {
    fetch('/e', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ name: name, slug: section.dataset.slug, statId: parseInt(section.dataset.stat, 10) }),
      keepalive: true
    }).catch(function () {});
  }

  // Shrinks the font until the text fits, then wraps onto at most `lines` lines.
  function fitText(ctx, text, maxWidth, size, weight, family, lines) {
    var words = String(text).split(/\s+/);
    for (; size > 24; size -= 4) {
      ctx.font = weight + ' ' + size + 'px ' + family;
      var out = [], line = '';
      for (var i = 0; i < words.length; i++) {
        var test = line ? line + ' ' + words[i] : words[i];
        if (ctx.measureText(test).width > maxWidth && line) { out.push(line); line = words[i]; } else { line = test; }
      }
      out.push(line);
      var widest = Math.max.apply(null, out.map(function (l) { return ctx.measureText(l).width; }));
      if (out.length <= lines && widest <= maxWidth) return { lines: out, size: size };
    }
    return { lines: [String(text)], size: size };
  }

  function draw() {
    var canvas = document.createElement('canvas');
    canvas.width = W; canvas.height = H;
    var ctx = canvas.getContext('2d');

    ctx.fillStyle = C.bg;
    ctx.fillRect(0, 0, W, H);
    var glow = ctx.createRadialGradient(540, 930, 60, 540, 930, 760);
    glow.addColorStop(0, 'rgba(198,255,61,0.20)');
    glow.addColorStop(1, 'rgba(198,255,61,0)');
    ctx.fillStyle = glow;
    ctx.fillRect(0, 0, W, H);

    // Brand mark: three podium bars and the name.
    ctx.fillStyle = 'rgba(198,255,61,0.55)'; ctx.beginPath(); ctx.roundRect(80, 128, 22, 40, 5); ctx.fill();
    ctx.fillStyle = C.lime; ctx.beginPath(); ctx.roundRect(108, 104, 22, 64, 5); ctx.fill();
    ctx.fillStyle = 'rgba(198,255,61,0.3)'; ctx.beginPath(); ctx.roundRect(136, 140, 22, 28, 5); ctx.fill();
    ctx.fillStyle = C.ink; ctx.textBaseline = 'alphabetic'; ctx.textAlign = 'left';
    ctx.font = '700 56px ' + DISPLAY;
    ctx.fillText('RankMonkey', 176, 166);

    // Group and stat.
    ctx.fillStyle = C.lime;
    var group = fitText(ctx, card.group.toUpperCase(), 920, 40, '600', BODY, 1);
    ctx.font = '600 ' + group.size + 'px ' + BODY;
    ctx.fillText(group.lines[0], 80, 300);
    ctx.fillStyle = C.ink;
    var stat = fitText(ctx, card.stat, 920, 120, '700', DISPLAY, 2);
    ctx.font = '700 ' + stat.size + 'px ' + DISPLAY;
    stat.lines.forEach(function (l, i) { ctx.fillText(l, 80, 420 + i * stat.size * 0.95); });

    // Ring.
    var cx = 540, cy = 960, r = 290;
    ctx.lineWidth = 46; ctx.lineCap = 'round';
    ctx.strokeStyle = C.line; ctx.beginPath(); ctx.arc(cx, cy, r, 0, Math.PI * 2); ctx.stroke();
    var share = Math.max(0.02, Math.min(1, card.share));
    ctx.save();
    ctx.shadowColor = 'rgba(198,255,61,0.8)'; ctx.shadowBlur = 48;
    ctx.strokeStyle = C.lime; ctx.beginPath();
    ctx.arc(cx, cy, r, -Math.PI / 2, -Math.PI / 2 + Math.PI * 2 * share); ctx.stroke();
    ctx.restore();

    ctx.textAlign = 'center';
    if (card.neutral) {
      ctx.fillStyle = C.ink;
      var v = fitText(ctx, card.value, 420, 170, '700', DISPLAY, 1);
      ctx.font = '700 ' + v.size + 'px ' + DISPLAY;
      ctx.fillText(v.lines[0], cx, cy + v.size * 0.32);
    } else {
      ctx.fillStyle = C.ink;
      ctx.font = '700 230px ' + DISPLAY;
      ctx.fillText(card.rank, cx, cy + 50);
      ctx.fillStyle = C.muted;
      ctx.font = '600 52px ' + BODY;
      ctx.fillText('of ' + card.total, cx, cy + 130);
    }

    // Headline under the ring.
    ctx.fillStyle = card.neutral ? C.ink : C.lime;
    var head = fitText(ctx, card.neutral ? card.sub : card.headline, 940, 104, '700', DISPLAY, 1);
    ctx.font = '700 ' + head.size + 'px ' + DISPLAY;
    ctx.fillText(head.lines[0], cx, 1400);
    ctx.fillStyle = C.muted;
    var sub = fitText(ctx, card.neutral ? card.name : card.sub, 940, 44, '400', BODY, 1);
    ctx.font = '400 ' + sub.size + 'px ' + BODY;
    ctx.fillText(sub.lines[0], cx, 1470);
    if (!card.neutral) {
      ctx.fillStyle = C.ink;
      var who = fitText(ctx, card.name + '  ·  ' + card.value, 940, 44, '600', BODY, 1);
      ctx.font = '600 ' + who.size + 'px ' + BODY;
      ctx.fillText(who.lines[0], cx, 1536);
    }

    // Challenge panel.
    ctx.save();
    ctx.shadowColor = 'rgba(198,255,61,0.45)'; ctx.shadowBlur = 36;
    ctx.fillStyle = C.card; ctx.beginPath(); ctx.roundRect(80, 1620, 920, 210, 36); ctx.fill();
    ctx.restore();
    ctx.lineWidth = 3; ctx.strokeStyle = C.lime; ctx.beginPath(); ctx.roundRect(80, 1620, 920, 210, 36); ctx.stroke();
    ctx.fillStyle = C.ink;
    var ch = fitText(ctx, card.challenge, 840, 76, '700', DISPLAY, 1);
    ctx.font = '700 ' + ch.size + 'px ' + DISPLAY;
    ctx.fillText(ch.lines[0], cx, 1718);
    ctx.fillStyle = C.lime;
    var link = fitText(ctx, card.link, 840, 40, '600', BODY, 1);
    ctx.font = '600 ' + link.size + 'px ' + BODY;
    ctx.fillText(link.lines[0], cx, 1784);

    return canvas;
  }

  function fontsReady() {
    if (!document.fonts || !document.fonts.load) return Promise.resolve();
    return Promise.all([
      document.fonts.load('700 100px "Barlow Condensed"'),
      document.fonts.load('600 40px Inter'),
      document.fonts.load('400 40px Inter')
    ]).catch(function () {});
  }

  function render() {
    return fontsReady().then(function () {
      return new Promise(function (resolve) {
        draw().toBlob(function (blob) { resolve(blob); }, 'image/png');
      });
    }).then(function (blob) {
      file = new File([blob], 'rankmonkey-' + section.dataset.stat + '.png', { type: 'image/png' });
      var url = URL.createObjectURL(blob);
      img.src = url;
      save.href = url;
      preview.hidden = false;
      return file;
    });
  }

  function canShareFile(f) {
    try { return !!(navigator.canShare && navigator.canShare({ files: [f] })); } catch (e) { return false; }
  }

  make.addEventListener('click', function () {
    var label = make.textContent;
    make.disabled = true;
    make.textContent = 'Making…';
    (file ? Promise.resolve(file) : render()).then(function (f) {
      make.disabled = false;
      if (canShareFile(f)) {
        make.textContent = 'Share picture';
        hint.textContent = 'In the share menu, pick WhatsApp then My status, or Instagram then Story.';
        hint.hidden = false;
        return navigator.share({ files: [f], text: card.shareText })
          .then(function () { track('share_status'); })
          .catch(function () {});
      }
      // Desktop browsers can't share pictures to apps: offer the file instead.
      make.textContent = label;
      make.hidden = true;
      save.hidden = false;
      hint.textContent = 'Save it, then post it from your phone. Statuses and stories need the picture on your phone.';
      hint.hidden = false;
    });
  });

  save.addEventListener('click', function () { track('story_saved'); });
})();
