// Draws 1080x1920 pictures for WhatsApp status or an Instagram story, then hands them to the phone's
// share sheet, or offers them as a download on desktop. Two kinds: your rank in one stat (stat page)
// and an invitation with your numbers in the group (group page). Both carry your photo in a circle.
(function () {
  'use strict';

  var W = 1080, H = 1920;
  var C = { bg: '#0B0F14', card: '#151B23', line: '#263040', ink: '#F4F7FA', muted: '#8E9BAD', lime: '#C6FF3D', hot: '#FF5C39' };
  var DISPLAY = '"Barlow Condensed", "Arial Narrow", sans-serif';
  var BODY = 'Inter, system-ui, sans-serif';

  function track(section, name) {
    fetch('/e', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ name: name, slug: section.dataset.slug, statId: parseInt(section.dataset.stat, 10) || null }),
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

  // Loads a same-origin picture; resolves to null when there is none or it fails, so the card still draws.
  function loadImage(url) {
    if (!url) return Promise.resolve(null);
    return new Promise(function (resolve) {
      var image = new Image();
      image.onload = function () { resolve(image); };
      image.onerror = function () { resolve(null); };
      image.src = url;
    });
  }

  function initials(name) {
    var parts = String(name).split(/\s+/).filter(Boolean);
    if (!parts.length) return '?';
    var first = parts[0].charAt(0).toUpperCase();
    return parts.length > 1 ? first + parts[parts.length - 1].charAt(0).toUpperCase() : first;
  }

  // The person's photo cropped to a circle, keeping the point they chose in view (like CSS object-position).
  // Without a photo it falls back to their initials, so the card never looks empty.
  function drawAvatar(ctx, image, card, cx, cy, r) {
    ctx.save();
    ctx.beginPath(); ctx.arc(cx, cy, r, 0, Math.PI * 2); ctx.closePath(); ctx.clip();
    if (image) {
      var d = r * 2;
      var scale = Math.max(d / image.naturalWidth, d / image.naturalHeight);
      var w = image.naturalWidth * scale, h = image.naturalHeight * scale;
      var fx = (card.photoX == null ? 50 : card.photoX) / 100, fy = (card.photoY == null ? 50 : card.photoY) / 100;
      ctx.drawImage(image, cx - r + (d - w) * fx, cy - r + (d - h) * fy, w, h);
    } else {
      ctx.fillStyle = C.lime; ctx.fillRect(cx - r, cy - r, r * 2, r * 2);
      ctx.fillStyle = '#0B0F14'; ctx.textAlign = 'center'; ctx.textBaseline = 'alphabetic';
      ctx.font = '700 ' + Math.round(r * 0.9) + 'px ' + DISPLAY;
      ctx.fillText(initials(card.name), cx, cy + r * 0.3);
    }
    ctx.restore();
    ctx.lineWidth = Math.max(4, r * 0.05);
    ctx.strokeStyle = C.lime;
    ctx.beginPath(); ctx.arc(cx, cy, r + ctx.lineWidth / 2, 0, Math.PI * 2); ctx.stroke();
  }

  function background(ctx, glowY) {
    ctx.fillStyle = C.bg;
    ctx.fillRect(0, 0, W, H);
    var glow = ctx.createRadialGradient(540, glowY, 60, 540, glowY, 760);
    glow.addColorStop(0, 'rgba(198,255,61,0.20)');
    glow.addColorStop(1, 'rgba(198,255,61,0)');
    ctx.fillStyle = glow;
    ctx.fillRect(0, 0, W, H);
  }

  // Brand mark: three podium bars and the name.
  function brand(ctx) {
    ctx.fillStyle = 'rgba(198,255,61,0.55)'; ctx.beginPath(); ctx.roundRect(80, 128, 22, 40, 5); ctx.fill();
    ctx.fillStyle = C.lime; ctx.beginPath(); ctx.roundRect(108, 104, 22, 64, 5); ctx.fill();
    ctx.fillStyle = 'rgba(198,255,61,0.3)'; ctx.beginPath(); ctx.roundRect(136, 140, 22, 28, 5); ctx.fill();
    ctx.fillStyle = C.ink; ctx.textBaseline = 'alphabetic'; ctx.textAlign = 'left';
    ctx.font = '700 56px ' + DISPLAY;
    ctx.fillText('RankMonkey', 176, 166);
  }

  // Challenge panel with the link, at the bottom of both pictures.
  function challenge(ctx, title, link) {
    var cx = 540;
    ctx.save();
    ctx.shadowColor = 'rgba(198,255,61,0.45)'; ctx.shadowBlur = 36;
    ctx.fillStyle = C.card; ctx.beginPath(); ctx.roundRect(80, 1620, 920, 210, 36); ctx.fill();
    ctx.restore();
    ctx.lineWidth = 3; ctx.strokeStyle = C.lime; ctx.beginPath(); ctx.roundRect(80, 1620, 920, 210, 36); ctx.stroke();
    ctx.textAlign = 'center';
    ctx.fillStyle = C.ink;
    var ch = fitText(ctx, title, 840, 76, '700', DISPLAY, 1);
    ctx.font = '700 ' + ch.size + 'px ' + DISPLAY;
    ctx.fillText(ch.lines[0], cx, 1718);
    ctx.fillStyle = C.lime;
    var l = fitText(ctx, link, 840, 40, '600', BODY, 1);
    ctx.font = '600 ' + l.size + 'px ' + BODY;
    ctx.fillText(l.lines[0], cx, 1784);
  }

  // Your rank in one stat.
  function drawStory(card, photo) {
    var canvas = document.createElement('canvas');
    canvas.width = W; canvas.height = H;
    var ctx = canvas.getContext('2d');

    background(ctx, 930);
    brand(ctx);
    if (photo) drawAvatar(ctx, photo, card, 916, 140, 84);

    // Group and stat.
    ctx.fillStyle = C.lime; ctx.textAlign = 'left';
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

    challenge(ctx, card.challenge, card.link);
    return canvas;
  }

  // An invitation: who is inviting, to which group, and where they stand in each stat there.
  function drawInvite(card, photo) {
    var canvas = document.createElement('canvas');
    canvas.width = W; canvas.height = H;
    var ctx = canvas.getContext('2d');
    var cx = 540;

    background(ctx, 520);
    brand(ctx);
    drawAvatar(ctx, photo, card, cx, 390, 140);

    ctx.textAlign = 'center';
    ctx.fillStyle = C.ink;
    var name = fitText(ctx, card.name, 900, 104, '700', DISPLAY, 1);
    ctx.font = '700 ' + name.size + 'px ' + DISPLAY;
    ctx.fillText(name.lines[0], cx, 640);
    ctx.fillStyle = C.muted;
    ctx.font = '400 44px ' + BODY;
    ctx.fillText('invites you to join', cx, 704);

    ctx.fillStyle = C.lime;
    var group = fitText(ctx, card.group, 920, 104, '700', DISPLAY, 2);
    ctx.font = '700 ' + group.size + 'px ' + DISPLAY;
    var y = 806;
    group.lines.forEach(function (l) { ctx.fillText(l, cx, y); y += group.size * 0.95; });
    if (card.members > 1) {
      ctx.fillStyle = C.muted;
      ctx.font = '400 38px ' + BODY;
      ctx.fillText(card.members + ' members so far', cx, y + 4);
      y += 44;
    }

    // Compact list of the inviter's numbers.
    var step = 58, top = y + 36, bottom = 1590;
    var fits = Math.floor((bottom - top - 96) / step);
    var rows = card.rows, more = 0;
    if (rows.length > fits) { more = rows.length - (fits - 1); rows = rows.slice(0, Math.max(0, fits - 1)); }
    var height = 84 + rows.length * step + (more ? 52 : 0) + 22;
    ctx.fillStyle = C.card; ctx.beginPath(); ctx.roundRect(80, top, 920, height, 32); ctx.fill();
    ctx.lineWidth = 2; ctx.strokeStyle = C.line; ctx.beginPath(); ctx.roundRect(80, top, 920, height, 32); ctx.stroke();

    ctx.textAlign = 'left'; ctx.fillStyle = C.muted;
    ctx.font = '600 28px ' + BODY;
    ctx.fillText('WHERE I STAND', 116, top + 56);
    rows.forEach(function (row, i) {
      var base = top + 84 + (i + 1) * step - 16;
      if (i > 0) { ctx.fillStyle = C.line; ctx.fillRect(116, base - 38, 848, 1); }
      ctx.textAlign = 'left'; ctx.fillStyle = C.ink;
      var stat = fitText(ctx, row.stat, 440, 34, '600', BODY, 1);
      ctx.font = '600 ' + stat.size + 'px ' + BODY;
      ctx.fillText(stat.lines[0], 116, base);
      ctx.textAlign = 'right'; ctx.fillStyle = C.lime;
      var value = fitText(ctx, row.value, 200, 44, '700', DISPLAY, 1);
      ctx.font = '700 ' + value.size + 'px ' + DISPLAY;
      ctx.fillText(value.lines[0], 800, base);
      if (row.rank) {
        ctx.fillStyle = C.muted;
        var rank = fitText(ctx, row.rank + ' of ' + row.total, 160, 30, '600', BODY, 1);
        ctx.font = '600 ' + rank.size + 'px ' + BODY;
        ctx.fillText(rank.lines[0], 964, base);
      }
    });
    if (more) {
      ctx.textAlign = 'center'; ctx.fillStyle = C.muted;
      ctx.font = '400 30px ' + BODY;
      ctx.fillText('+ ' + more + ' more stat' + (more === 1 ? '' : 's'), cx, top + height - 26);
    }

    challenge(ctx, card.challenge, card.link);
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

  function canShareFile(f) {
    try { return !!(navigator.canShare && navigator.canShare({ files: [f] })); } catch (e) { return false; }
  }

  function setup(section, draw) {
    var card = JSON.parse(section.dataset.card);
    var make = section.querySelector('.story-make');
    var save = section.querySelector('.story-save');
    var hint = section.querySelector('.story-hint');
    var preview = section.querySelector('.story-preview');
    var img = preview.querySelector('img');
    var file = null;

    function render() {
      return Promise.all([fontsReady(), loadImage(card.photo)]).then(function (loaded) {
        return new Promise(function (resolve) {
          draw(card, loaded[1]).toBlob(function (blob) { resolve(blob); }, 'image/png');
        });
      }).then(function (blob) {
        file = new File([blob], section.dataset.file, { type: 'image/png' });
        var url = URL.createObjectURL(blob);
        img.src = url;
        save.href = url;
        preview.hidden = false;
        return file;
      });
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
            .then(function () { track(section, section.dataset.shareEvent); })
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

    save.addEventListener('click', function () { track(section, section.dataset.saveEvent); });
  }

  document.querySelectorAll('[data-picture]').forEach(function (section) {
    setup(section, section.dataset.picture === 'invite' ? drawInvite : drawStory);
  });
})();
