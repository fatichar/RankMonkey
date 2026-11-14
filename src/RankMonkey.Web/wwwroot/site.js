// Confirm before destructive form posts.
document.querySelectorAll('form[data-confirm]').forEach(function (form) {
  form.addEventListener('submit', function (e) {
    if (!window.confirm(form.dataset.confirm)) e.preventDefault();
  });
});

// Keep the metric picker within its limit.
document.querySelectorAll('fieldset.picker').forEach(function (picker) {
  var max = parseInt(picker.dataset.max, 10);
  var boxes = picker.querySelectorAll('input[type=checkbox]');
  function sync() {
    var full = picker.querySelectorAll('input:checked').length >= max;
    boxes.forEach(function (b) { b.disabled = full && !b.checked; });
  }
  boxes.forEach(function (b) { b.addEventListener('change', sync); });
  sync();
});

// Share block on the result page.
(function () {
  var share = document.querySelector('section.share');
  if (!share) return;

  var url = share.dataset.url;
  var withRank = document.getElementById('share-rank');
  var preview = document.getElementById('share-preview');
  var wa = document.getElementById('share-wa');
  var copy = document.getElementById('share-copy');
  var native = document.getElementById('share-native');

  function text() {
    return withRank && withRank.checked ? share.dataset.textRank : share.dataset.text;
  }
  function refresh() {
    preview.textContent = text();
    wa.href = 'https://wa.me/?text=' + encodeURIComponent(text() + ' ' + url);
  }
  function track(name) {
    fetch('/e', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ name: name, slug: share.dataset.slug }),
      keepalive: true
    }).catch(function () {});
  }

  if (withRank) withRank.addEventListener('change', refresh);
  wa.addEventListener('click', function () { track('share_whatsapp'); });

  copy.addEventListener('click', function () {
    var label = copy.textContent;
    navigator.clipboard.writeText(url).then(function () {
      copy.textContent = 'Copied';
      setTimeout(function () { copy.textContent = label; }, 1500);
      track('share_copy');
    }).catch(function () {
      window.prompt('Copy this link', url);
    });
  });

  if (navigator.share) {
    native.hidden = false;
    native.addEventListener('click', function () {
      navigator.share({ text: text(), url: url }).then(function () { track('share_native'); }).catch(function () {});
    });
  }
})();
